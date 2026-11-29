"""Regression checks through the real .NET settings module and helper CLI."""
from pathlib import Path
import argparse
import json
import os
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'out/runtime-tests'
HELPER = ROOT / 'out/extension/VSCurrentFile.Build.exe'
PS = Path(os.environ['SystemRoot']) / 'System32/WindowsPowerShell/v1.0/powershell.exe'
CREATE_NO_WINDOW = 0x08000000


def quote(value):
    return "'" + str(value).replace("'", "''") + "'"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--case', choices=['cleanup', 'settings', 'all'], default='all')
    parser.add_argument('--helper', type=Path, default=HELPER, help='Use an isolated compiled payload for targeted auditing.')
    parser.add_argument('--out', type=Path, default=OUT, help='Directory for isolated fixtures and results.')
    args = parser.parse_args()
    helper = args.helper.resolve()
    output = args.out.resolve()
    output.mkdir(parents=True, exist_ok=True)
    passed = []
    report = output / 'results.json'
    report.write_text(json.dumps({'success': False, 'passed': []}), encoding='utf-8')

    def record(name):
        passed.append(name)
        print('PASS:', name, flush=True)

    def command(*arguments):
        return subprocess.run([str(helper), *map(str, arguments)], capture_output=True, timeout=15,
                              creationflags=CREATE_NO_WINDOW)

    def settings(state, script):
        prefix = "$ErrorActionPreference='Stop'; [void][Reflection.Assembly]::LoadFrom(" + quote(helper) + "); $root=" + quote(state) + "; "
        p = subprocess.run([str(PS), '-NoProfile', '-NonInteractive', '-Command', prefix + script],
                           capture_output=True, timeout=20, creationflags=CREATE_NO_WINDOW)
        assert p.returncode == 0, 'Settings regression failed in isolated fixture: ' + p.stderr.decode('utf-8', errors='replace')

    try:
        with tempfile.TemporaryDirectory(prefix='case-', dir=output) as temporary:
            temp = Path(temporary)
            if args.case in ('cleanup', 'all'):
                state = temp / 'cleanup'
                bad = state / 'Cache/test/00bad/Debug/run'
                good = state / 'Cache/test/zzgood/Debug/run'
                bad.mkdir(parents=True); good.mkdir(parents=True)
                (bad / 'run.json').write_text('{', encoding='utf-8')
                exe = good / 'program.exe'; exe.write_bytes(b'NOT EXECUTABLE - TEST FIXTURE')
                (good / 'program.obj').write_bytes(b'OBJECT FIXTURE')
                (good / 'run.json').write_text(json.dumps({'Id': 'run', 'Executable': str(exe), 'Phase': 'exited', 'DeleteExe': True}), encoding='utf-8')
                p = command('clear', '--state', state)
                assert p.returncode == 0 and not exe.exists(), 'One corrupt manifest must not stop unrelated cleanup'
                assert p.stdout.strip() == b'1', 'A changed run is counted once'
                assert (bad / 'run.json').read_text('utf-8') == '{', 'Corrupt manifest must be retained'
                again = command('clear', '--state', state)
                assert again.returncode == 0 and again.stdout.strip() == b'0', 'An empty clear must count zero runs'
                record('corrupt run isolated; one changed run counted once; empty clear returns zero')
            if args.case in ('settings', 'all'):
                for name, raw in [('truncated', '{'), ('null', 'null'), ('invalid_enum', '{"SchemaVersion":3,"Defaults":{"Configuration":"Unsupported"}}')]:
                    state = temp / name; state.mkdir()
                    (state / 'settings.json').write_text(raw, encoding='utf-8')
                    settings(state, "$s=[VSCurrentFile.UserSettings]::Load($root); if ($s.CurrentFile($null)) { throw 'Recovery must use native mode' }; if (!(Get-ChildItem (Join-Path $root 'Backups') -File)) { throw 'Original missing' }")
                    backups = list((state / 'Backups').glob('*.json'))
                    assert len(backups) == 1 and backups[0].read_text('utf-8') == raw
                record('invalid and null settings backed up and recovered into native mode')
                invalid_types = [
                    ('arguments-number', {'SchemaVersion': 3, 'Defaults': {'Arguments': 123}}),
                    ('arguments-boolean', {'SchemaVersion': 3, 'Defaults': {'Arguments': True}}),
                    ('lowercase-arguments-number', {'SchemaVersion': 3, 'defaults': {'arguments': 123}}),
                    ('include-number', {'SchemaVersion': 3, 'Defaults': {'IncludeDirectories': 0}}),
                    ('definition-boolean', {'SchemaVersion': 3, 'Defaults': {'PreprocessorDefinitions': True}}),
                    ('delete-string', {'SchemaVersion': 3, 'Defaults': {'DeleteExeOnExit': 'false'}}),
                    ('workspace-arguments-number', {'SchemaVersion': 3, 'WorkspaceOverrides': {str(temp / 'typed-workspace'): {'Arguments': 123}}}),
                    ('directory-path-number', {'SchemaVersion': 3, 'Defaults': {'WorkingDirectory': {'Kind': 'Source', 'CustomPath': 123}}}),
                    ('version-two-arguments-number', {'SchemaVersion': 2, 'Defaults': {'Arguments': 123}}),
                    ('legacy-delete-string', {'DeleteExeOnExit': 'false'}),
                    ('legacy-workspace-string', {'Workspaces': {str(temp / 'typed-workspace'): 'true'}}),
                    ('ambiguous-schema-identical', {'SchemaVersion': 3, 'schemaversion': 3}),
                    ('ambiguous-schema-versions', {'SchemaVersion': 2, 'SCHEMAVERSION': 3}),
                    ('missing-schema-lowercase-defaults', {'defaults': {'Mode': 'CurrentFile'}}),
                    ('missing-schema-lowercase-workspaces', {'workspaceoverrides': {str(temp / 'typed-workspace'): {'Mode': 'CurrentFile'}}}),
                ]
                for name, data in invalid_types:
                    state = temp / name; state.mkdir()
                    raw = json.dumps(data)
                    (state / 'settings.json').write_text(raw, encoding='utf-8')
                    settings(state, "$s=[VSCurrentFile.UserSettings]::Load($root); if ($s.CurrentFile($null) -or !$s.Warning) {throw 'Invalid JSON field type was silently coerced'}; [void][VSCurrentFile.UserSettings]::Load($root)")
                    backups = list((state / 'Backups').glob('*.json'))
                    assert len(backups) == 1 and backups[0].read_text('utf-8') == raw, 'Type recovery must back up the exact original once'
                record('wrong JSON field types and ambiguous/missing schema keys recover safely without silently enabling altered settings')
                state = temp / 'legacy'; state.mkdir()
                workspace = str(temp / 'workspace-one')
                raw = json.dumps({'Configuration': 'Release', 'DeleteExeOnExit': False,
                                  'DefaultCurrentFile': False, 'Workspaces': {workspace: True}})
                (state / 'settings.json').write_text(raw, encoding='utf-8')
                settings(state, "$s=[VSCurrentFile.UserSettings]::Load($root); $v=$s.Resolve(" + quote(workspace) + "); if ($s.SchemaVersion -ne 3 -or $v.Mode -ne 'CurrentFile' -or $v.Configuration -ne 'Release' -or $v.DeleteExeOnExit -or $v.IncludeDirectories -ne '' -or $v.PreprocessorDefinitions -ne '') {throw 'Migration changed existing settings'}; [void][VSCurrentFile.UserSettings]::Load($root)")
                backups = list((state / 'Backups').glob('*.json'))
                assert len(backups) == 1 and backups[0].read_text('utf-8') == raw
                record('legacy migration preserves global values and workspace mode; backs up exactly once')

                state = temp / 'version-two'; state.mkdir()
                second_workspace = str(temp / 'workspace-two')
                defaults = {'Mode': 'NativeProject', 'Configuration': 'Release', 'CStandard': 'c11',
                            'CppStandard': 'c++17', 'Arguments': '--old "value space"',
                            'WorkingDirectory': {'Kind': 'Custom', 'CustomPath': str(temp)}, 'DeleteExeOnExit': False}
                overrides = {workspace: {'Mode': 'CurrentFile', 'Arguments': '', 'CStandard': 'c17'},
                             second_workspace: {'Configuration': 'Debug', 'CppStandard': 'c++14',
                                                'WorkingDirectory': {'Kind': 'Source', 'CustomPath': ''}, 'DeleteExeOnExit': True}}
                raw = json.dumps({'SchemaVersion': 2, 'Defaults': defaults, 'WorkspaceOverrides': overrides})
                (state / 'settings.json').write_text(raw, encoding='utf-8')
                settings(state, "$s=[VSCurrentFile.UserSettings]::Load($root); if ($s.SchemaVersion -ne 3 -or $s.Defaults.IncludeDirectories -ne '' -or $s.Defaults.PreprocessorDefinitions -ne '') {throw 'Version-two migration failed'}; [void][VSCurrentFile.UserSettings]::Load($root)")
                migrated = json.loads((state / 'settings.json').read_text('utf-8-sig'))
                assert migrated['SchemaVersion'] == 3
                assert all(migrated['Defaults'][key] == value for key, value in defaults.items())
                for name, values in overrides.items():
                    stored = migrated['WorkspaceOverrides'][name.upper()]
                    assert all(stored[key] == value for key, value in values.items())
                    assert stored['IncludeDirectories'] is None and stored['PreprocessorDefinitions'] is None
                backups = list((state / 'Backups').glob('*.json'))
                assert len(backups) == 1 and backups[0].read_text('utf-8') == raw
                record('schema two migrates every existing field and workspace override once; new global fields empty and local fields inherit')

                state = temp / 'schema-case'; state.mkdir()
                raw = json.dumps({'sChEmAvErSiOn': 3, 'dEfAuLtS': {'Mode': 'NativeProject', 'Arguments': 'GLOBAL'},
                                  'wOrKsPaCeOvErRiDeS': {workspace: {'Mode': 'CurrentFile', 'Arguments': ''}}})
                (state / 'settings.json').write_text(raw, encoding='utf-8')
                settings(state, "$s=[VSCurrentFile.UserSettings]::Load($root); if ($s.SchemaVersion -ne 3 -or $s.Warning -or $s.Resolve($null).Mode -ne 'NativeProject' -or !$s.CurrentFile(" + quote(workspace) + ") -or $s.Resolve(" + quote(workspace) + ").Arguments -ne '') {throw 'Case-insensitive schema binding changed settings'}")
                assert (state / 'settings.json').read_text('utf-8') == raw and not (state / 'Backups').exists()
                record('single case-variant schema and structure keys bind without backup or rewriting')

                state = temp / 'inheritance'
                settings(state, r'''
$w = Join-Path $root 'workspace'
$s = New-Object VSCurrentFile.SettingsSession($root, $w)
$s.Draft.Defaults.Arguments = 'GLOBAL ARGUMENT'
$s.Draft.Defaults.Configuration = 'Release'
$s.Draft.Defaults.IncludeDirectories = "../global include`r`n../shared"
$s.Draft.Defaults.PreprocessorDefinitions = "GLOBAL=1`nTEXT=`"space value`""
$s.Local().Arguments = ''
$s.Local().IncludeDirectories = ''
$s.Local().PreprocessorDefinitions = ''
$s.Local().CStandard = 'c11'
$s.Apply()
$v = [VSCurrentFile.UserSettings]::Load($root).Resolve($w)
if ($v.Arguments -ne '' -or $v.Configuration -ne 'Release' -or $v.CStandard -ne 'c11' -or $v.IncludeDirectories -ne '' -or $v.PreprocessorDefinitions -ne '') {throw 'Inheritance failed'}
$local=$s.Local()
[VSCurrentFile.SettingsValues].GetProperty('IncludeDirectories').SetValue($local,$null,$null)
[VSCurrentFile.SettingsValues].GetProperty('PreprocessorDefinitions').SetValue($local,$null,$null)
$s.Apply()
$v = [VSCurrentFile.UserSettings]::Load($root).Resolve($w)
if ($v.IncludeDirectories -ne "../global include`r`n../shared" -or $v.PreprocessorDefinitions -ne "GLOBAL=1`nTEXT=`"space value`"") {throw 'Null compiler fields did not inherit'}
$s.ResetWorkspace(); $s.Apply()
$v = [VSCurrentFile.UserSettings]::Load($root).Resolve($w)
if ($v.Arguments -ne 'GLOBAL ARGUMENT' -or $v.CStandard -ne 'c17') {throw 'Reset inheritance failed'}
$s.ResetGlobal(); $s.Apply()
$v = [VSCurrentFile.UserSettings]::Load($root).Resolve($w)
if ($v.Configuration -ne 'Debug' -or $v.IncludeDirectories -ne '' -or $v.PreprocessorDefinitions -ne '') {throw 'Reset defaults failed'}
''')
                record('field inheritance, null and explicit empty compiler lists, empty arguments and both reset operations')

                state = temp / 'sessions'
                settings(state, r'''
$w = Join-Path $root 'workspace'
$a = New-Object VSCurrentFile.SettingsSession($root, $w)
$b = New-Object VSCurrentFile.SettingsSession($root, $w)
$a.Draft.Defaults.CStandard = 'c11'; $a.Local().Arguments = 'FIRST'
$b.Draft.Defaults.Configuration = 'Release'; $b.Local().CppStandard = 'c++17'
$a.Draft.Defaults.IncludeDirectories = '../global'; $a.Local().PreprocessorDefinitions = 'FIRST=1'
$b.Draft.Defaults.PreprocessorDefinitions = 'GLOBAL=2'; $b.Local().IncludeDirectories = '../local'
$a.Apply(); $b.Apply()
$v = [VSCurrentFile.UserSettings]::Load($root).Resolve($w)
if ($v.CStandard -ne 'c11' -or $v.Configuration -ne 'Release' -or $v.Arguments -ne 'FIRST' -or $v.CppStandard -ne 'c++17' -or $v.IncludeDirectories -ne '../local' -or $v.PreprocessorDefinitions -ne 'FIRST=1') {throw 'Lost concurrent edits'}
$cancelled = New-Object VSCurrentFile.SettingsSession($root, $w)
$cancelled.Local().Arguments = 'NOT APPLIED'
$cancelled.Draft.Defaults.IncludeDirectories = '../cancelled'; $cancelled.Local().IncludeDirectories = '../cancelled'
$cancelled.Draft.Defaults.PreprocessorDefinitions = 'CANCELLED'; $cancelled.Local().PreprocessorDefinitions = 'CANCELLED'
if ([VSCurrentFile.UserSettings]::Load($root).Resolve($w).Arguments -ne 'FIRST') {throw 'Draft wrote before Apply'}
$saved = [VSCurrentFile.UserSettings]::Load($root)
if ($saved.Defaults.IncludeDirectories -ne '../global' -or $saved.Defaults.PreprocessorDefinitions -ne 'GLOBAL=2' -or $saved.Resolve($w).IncludeDirectories -ne '../local' -or $saved.Resolve($w).PreprocessorDefinitions -ne 'FIRST=1') {throw 'Compiler draft wrote before Apply'}
$captured = [VSCurrentFile.UserSettings]::Load($root).Resolve($w)
$next = New-Object VSCurrentFile.SettingsSession($root, $w); $next.Local().Arguments='NEXT'; $next.Local().IncludeDirectories='../next'; $next.Local().PreprocessorDefinitions='NEXT=3'; $next.Apply()
if ($captured.Arguments -ne 'FIRST' -or $captured.IncludeDirectories -ne '../local' -or $captured.PreprocessorDefinitions -ne 'FIRST=1') {throw 'Launch snapshot mutated'}
$other = New-Object VSCurrentFile.SettingsSession($root, (Join-Path $root 'other-workspace'))
$other.Local().Mode='NativeProject'; $other.Apply()
if (![VSCurrentFile.UserSettings]::Load($root).CurrentFile($w)) {throw 'Workspace leaked'}
''')
                record('interleaved sessions merge fields; drafts do not save; launch snapshots and workspaces isolated')

                future_documents = [{'SchemaVersion': version, 'Untouched': True}
                                    for version in (4, 999, 2147483648, 9223372036854775808, 1e30)]
                future_documents.extend([
                    {'schemaversion': 2147483648, 'defaults': {'Mode': 'NativeProject'}},
                    {'SchemaVersion': 3, 'SCHEMAVERSION': 999},
                    {'SchemaVersion': 'invalid', 'schemaVersion': 2147483648},
                ])
                for index, document in enumerate(future_documents):
                    state = temp / f'future-{index}'; state.mkdir()
                    raw = json.dumps(document)
                    (state / 'settings.json').write_text(raw, encoding='utf-8')
                    settings(state, "$blocked=$false; try {[void][VSCurrentFile.UserSettings]::Load($root)} catch {$blocked=$true}; if (!$blocked) {throw 'Future schema accepted'}; $blocked=$false; try {[void][VSCurrentFile.SettingsStore]::Update($root,[Action[VSCurrentFile.UserSettings]]{param($d) $d.Defaults.IncludeDirectories='../new'})} catch {$blocked=$true}; if (!$blocked) {throw 'Future schema overwritten'}")
                    assert (state / 'settings.json').read_text('utf-8') == raw and not (state / 'Backups').exists()
                state = temp / 'io'; state.mkdir()
                settings(state, r'''
$s=New-Object VSCurrentFile.SettingsSession($root, $null); $s.Draft.Defaults.Arguments='ORIGINAL'; $s.Apply()
$path=Join-Path $root 'settings.json'; $original=[IO.File]::ReadAllBytes($path)
$s.Draft.Defaults.Arguments='RETRY'
$lock=[IO.File]::Open($path, 'Open', 'ReadWrite', 'None')
try { $blocked=$false; try {$s.Apply()} catch {$blocked=$true}; if (!$blocked) {throw 'Locked write accepted'} }
finally {$lock.Dispose()}
if ([Convert]::ToBase64String($original) -ne [Convert]::ToBase64String([IO.File]::ReadAllBytes($path))) {throw 'I/O error overwrote original'}
if ($s.Draft.Defaults.Arguments -ne 'RETRY') {throw 'Failed Apply lost draft'}
$s.Apply()
if ([VSCurrentFile.UserSettings]::Load($root).Resolve($null).Arguments -ne 'RETRY') {throw 'Retry failed'}
''')
                record('future schemas untouched; write failure retains original and draft; retry succeeds')
                state = temp / 'processes'; state.mkdir()
                prefix = "$ErrorActionPreference='Stop'; [void][Reflection.Assembly]::LoadFrom(" + quote(helper) + "); $root=" + quote(state) + "; "
                processes = []
                for name, assignment in [('a', "$s.Draft.Defaults.CStandard='c11'; $s.Draft.Defaults.IncludeDirectories='../a'; $s.Local().IncludeDirectories=''"), ('b', "$s.Draft.Defaults.Configuration='Release'; $s.Draft.Defaults.PreprocessorDefinitions='MERGED=1'; $s.Local().PreprocessorDefinitions='LOCAL=2'")]:
                    body = "$s=New-Object VSCurrentFile.SettingsSession($root,(Join-Path $root 'workspace')); " + assignment + "; [IO.File]::WriteAllText((Join-Path $root 'ready-" + name + "'),'ready'); $deadline=[DateTime]::UtcNow.AddSeconds(10); while (!(Test-Path (Join-Path $root 'ready-a')) -or !(Test-Path (Join-Path $root 'ready-b'))) {if ([DateTime]::UtcNow -gt $deadline) {throw 'Barrier timeout'}; Start-Sleep -Milliseconds 20}; $s.Apply()"
                    processes.append(subprocess.Popen([str(PS), '-NoProfile', '-NonInteractive', '-Command', prefix + body], stdout=subprocess.PIPE, stderr=subprocess.PIPE, creationflags=CREATE_NO_WINDOW))
                try:
                    for process in processes:
                        process.communicate(timeout=20)
                        assert process.returncode == 0, 'Cross-process settings update failed'
                finally:
                    for process in processes:
                        if process.poll() is None:
                            process.kill(); process.wait()
                settings(state, "$d=[VSCurrentFile.UserSettings]::Load($root); $v=$d.Resolve((Join-Path $root 'workspace')); if ($v.CStandard -ne 'c11' -or $v.Configuration -ne 'Release' -or $d.Defaults.IncludeDirectories -ne '../a' -or $d.Defaults.PreprocessorDefinitions -ne 'MERGED=1' -or $v.IncludeDirectories -ne '' -or $v.PreprocessorDefinitions -ne 'LOCAL=2') {throw 'Cross-process update lost fields'}")
                record('two real processes merge stale-session global and workspace compiler fields without lost updates')

                state = temp / 'validation'
                settings(state, r'''
$w=Join-Path $root 'workspace'; $s=New-Object VSCurrentFile.SettingsSession($root,$w)
$s.Local().WorkingDirectory=New-Object VSCurrentFile.DirectorySettings
$s.Local().WorkingDirectory.Kind='Custom'; $s.Local().WorkingDirectory.CustomPath=Join-Path $root 'missing'
$failed=$false; try {$s.Apply()} catch {$failed=$true}
if (!$failed -or (Test-Path (Join-Path $root 'settings.json'))) {throw 'Invalid directory was persisted'}
if ($s.Local().WorkingDirectory.Kind -ne 'Custom') {throw 'Validation discarded input'}
$source=Join-Path $root 'source.c'; [IO.Directory]::CreateDirectory($root) | Out-Null; [IO.File]::WriteAllText($source,'')
$value=[VSCurrentFile.SettingsValues]::Factory(); $value.WorkingDirectory.Kind='Workspace'
if ($value.ResolveWorkingDirectory($source,$null) -ne $root) {throw 'Standalone workspace fallback failed'}
$value.WorkingDirectory.Kind='Source'
if ($value.ResolveWorkingDirectory($source,$w) -ne $root) {throw 'Source directory resolution failed'}
$solution=Join-Path $root 'test.slnx'; [IO.File]::WriteAllText($solution,'')
$value.WorkingDirectory.Kind='Workspace'
if ($value.ResolveWorkingDirectory($source,$solution) -ne $root) {throw 'Solution directory resolution failed'}
$value=[VSCurrentFile.SettingsValues]::Factory(); $value.IncludeDirectories='../missing relative directory'
[VSCurrentFile.SettingsValues]::Validate($value,$true)
foreach ($field in @('IncludeDirectories','PreprocessorDefinitions')) {
    $invalid=[VSCurrentFile.SettingsValues]::Factory(); $invalid.$field='bad'+[char]0+'item'
    $failed=$false
    try {[VSCurrentFile.SettingsValues]::Validate($invalid,$false)} catch {
        $actual=$_.Exception; while ($actual.InnerException) {$actual=$actual.InnerException}
        if ($actual -isnot [VSCurrentFile.SettingsValidationException] -or $actual.Field -ne $field) {throw 'Incorrect compiler validation field'}
        $failed=$true
    }
    if (!$failed) {throw 'Invalid compiler input accepted'}
}
$invalid=[VSCurrentFile.SettingsValues]::Factory(); $invalid.PreprocessorDefinitions='9BAD=1'
$failed=$false; try {[VSCurrentFile.SettingsValues]::Validate($invalid,$false)} catch {$failed=$true}
if (!$failed) {throw 'Invalid macro name accepted'}
''')
                record('working-directory resolution; compiler validation identifies fields and accepts unresolved relative includes in UI')
    except Exception:
        report.write_text(json.dumps({'success': False, 'passed': passed}, indent=2), encoding='utf-8')
        raise
    report.write_text(json.dumps({'success': True, 'passed': passed}, indent=2) + '\n', encoding='utf-8')
    print(f'{len(passed)} runtime regression groups passed.', flush=True)


if __name__ == '__main__':
    main()
