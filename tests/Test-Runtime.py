"""Regression checks through the real .NET settings module and helper CLI."""
from pathlib import Path
import argparse
import json
import os
import subprocess
import tempfile
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'out/runtime-tests'
HELPER = ROOT / 'out/extension/VSCurrentFile.Build.exe'
PS = Path(os.environ['SystemRoot']) / 'System32/WindowsPowerShell/v1.0/powershell.exe'


def quote(value):
    return "'" + str(value).replace("'", "''") + "'"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--case', choices=['cleanup', 'settings', 'all'], default='all')
    args = parser.parse_args()
    OUT.mkdir(parents=True, exist_ok=True)
    passed = []
    report = OUT / 'results.json'
    report.write_text(json.dumps({'success': False, 'passed': []}), encoding='utf-8')

    def record(name):
        passed.append(name)
        print('PASS:', name, flush=True)

    def command(*arguments):
        return subprocess.run([str(HELPER), *map(str, arguments)], capture_output=True, timeout=15)

    def settings(state, script):
        prefix = "$ErrorActionPreference='Stop'; [void][Reflection.Assembly]::LoadFrom(" + quote(HELPER) + "); $root=" + quote(state) + "; "
        p = subprocess.run([str(PS), '-NoProfile', '-NonInteractive', '-Command', prefix + script],
                           capture_output=True, timeout=20)
        assert p.returncode == 0, 'Settings regression failed; inspect the isolated fixture, not user state.'

    try:
        with tempfile.TemporaryDirectory(prefix='case-', dir=OUT) as temporary:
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
                for name, raw in [('truncated', '{'), ('null', 'null'), ('invalid_enum', '{"SchemaVersion":2,"Defaults":{"Configuration":"Unsupported"}}')]:
                    state = temp / name; state.mkdir()
                    (state / 'settings.json').write_text(raw, encoding='utf-8')
                    settings(state, "$s=[VSCurrentFile.UserSettings]::Load($root); if ($s.CurrentFile($null)) { throw 'Recovery must use native mode' }; if (!(Get-ChildItem (Join-Path $root 'Backups') -File)) { throw 'Original missing' }")
                    backups = list((state / 'Backups').glob('*.json'))
                    assert len(backups) == 1 and backups[0].read_text('utf-8') == raw
                record('invalid and null settings backed up and recovered into native mode')
                state = temp / 'legacy'; state.mkdir()
                workspace = str(temp / 'workspace-one')
                raw = json.dumps({'Configuration': 'Release', 'DeleteExeOnExit': False,
                                  'DefaultCurrentFile': False, 'Workspaces': {workspace: True}})
                (state / 'settings.json').write_text(raw, encoding='utf-8')
                settings(state, "$s=[VSCurrentFile.UserSettings]::Load($root); $v=$s.Resolve(" + quote(workspace) + "); if ($s.SchemaVersion -ne 2 -or $v.Mode -ne 'CurrentFile' -or $v.Configuration -ne 'Release' -or $v.DeleteExeOnExit) {throw 'Migration changed existing settings'}; [void][VSCurrentFile.UserSettings]::Load($root)")
                backups = list((state / 'Backups').glob('*.json'))
                assert len(backups) == 1 and backups[0].read_text('utf-8') == raw
                record('legacy migration preserves global values and workspace mode; backs up exactly once')

                state = temp / 'inheritance'
                settings(state, r'''
$w = Join-Path $root 'workspace'
$s = New-Object VSCurrentFile.SettingsSession($root, $w)
$s.Draft.Defaults.Arguments = 'GLOBAL ARGUMENT'
$s.Draft.Defaults.Configuration = 'Release'
$s.Local().Arguments = ''
$s.Local().CStandard = 'c11'
$s.Apply()
$v = [VSCurrentFile.UserSettings]::Load($root).Resolve($w)
if ($v.Arguments -ne '' -or $v.Configuration -ne 'Release' -or $v.CStandard -ne 'c11') {throw 'Inheritance failed'}
$s.ResetWorkspace(); $s.Apply()
$v = [VSCurrentFile.UserSettings]::Load($root).Resolve($w)
if ($v.Arguments -ne 'GLOBAL ARGUMENT' -or $v.CStandard -ne 'c17') {throw 'Reset inheritance failed'}
$s.ResetGlobal(); $s.Apply()
if ([VSCurrentFile.UserSettings]::Load($root).Resolve($w).Configuration -ne 'Debug') {throw 'Reset defaults failed'}
''')
                record('field inheritance, explicit empty arguments and both reset operations')

                state = temp / 'sessions'
                settings(state, r'''
$w = Join-Path $root 'workspace'
$a = New-Object VSCurrentFile.SettingsSession($root, $w)
$b = New-Object VSCurrentFile.SettingsSession($root, $w)
$a.Draft.Defaults.CStandard = 'c11'; $a.Local().Arguments = 'FIRST'
$b.Draft.Defaults.Configuration = 'Release'; $b.Local().CppStandard = 'c++17'
$a.Apply(); $b.Apply()
$v = [VSCurrentFile.UserSettings]::Load($root).Resolve($w)
if ($v.CStandard -ne 'c11' -or $v.Configuration -ne 'Release' -or $v.Arguments -ne 'FIRST' -or $v.CppStandard -ne 'c++17') {throw 'Lost concurrent edits'}
$cancelled = New-Object VSCurrentFile.SettingsSession($root, $w)
$cancelled.Local().Arguments = 'NOT APPLIED'
if ([VSCurrentFile.UserSettings]::Load($root).Resolve($w).Arguments -ne 'FIRST') {throw 'Draft wrote before Apply'}
$captured = [VSCurrentFile.UserSettings]::Load($root).Resolve($w)
$next = New-Object VSCurrentFile.SettingsSession($root, $w); $next.Local().Arguments='NEXT'; $next.Apply()
if ($captured.Arguments -ne 'FIRST') {throw 'Launch snapshot mutated'}
$other = New-Object VSCurrentFile.SettingsSession($root, (Join-Path $root 'other-workspace'))
$other.Local().Mode='NativeProject'; $other.Apply()
if (![VSCurrentFile.UserSettings]::Load($root).CurrentFile($w)) {throw 'Workspace leaked'}
''')
                record('interleaved sessions merge fields; drafts do not save; launch snapshots and workspaces isolated')

                state = temp / 'future'; state.mkdir()
                raw = '{"SchemaVersion":999,"Untouched":true}'
                (state / 'settings.json').write_text(raw, encoding='utf-8')
                settings(state, "$blocked=$false; try {[void][VSCurrentFile.UserSettings]::Load($root)} catch {$blocked=$true}; if (!$blocked) {throw 'Future schema accepted'}")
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
                prefix = "$ErrorActionPreference='Stop'; [void][Reflection.Assembly]::LoadFrom(" + quote(HELPER) + "); $root=" + quote(state) + "; "
                processes = []
                for name, assignment in [('a', "$d.Defaults.CStandard='c11'"), ('b', "$d.Defaults.Configuration='Release'")]:
                    body = "[IO.File]::WriteAllText((Join-Path $root 'ready-" + name + "'),'ready'); $deadline=[DateTime]::UtcNow.AddSeconds(10); while (!(Test-Path (Join-Path $root 'ready-a')) -or !(Test-Path (Join-Path $root 'ready-b'))) {if ([DateTime]::UtcNow -gt $deadline) {throw 'Barrier timeout'}; Start-Sleep -Milliseconds 20}; [void][VSCurrentFile.SettingsStore]::Update($root,[Action[VSCurrentFile.UserSettings]]{param($d) Start-Sleep -Milliseconds 200; " + assignment + "})"
                    processes.append(subprocess.Popen([str(PS), '-NoProfile', '-NonInteractive', '-Command', prefix + body], stdout=subprocess.PIPE, stderr=subprocess.PIPE))
                try:
                    for process in processes:
                        process.communicate(timeout=20)
                        assert process.returncode == 0, 'Cross-process settings update failed'
                finally:
                    for process in processes:
                        if process.poll() is None:
                            process.kill(); process.wait()
                settings(state, "$v=[VSCurrentFile.UserSettings]::Load($root).Resolve($null); if ($v.CStandard -ne 'c11' -or $v.Configuration -ne 'Release') {throw 'Cross-process update lost fields'}")
                record('two real processes serialize read/modify/write without lost updates')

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
''')
                record('invalid directory retains draft; source, solution and standalone directory resolution')
    except Exception:
        report.write_text(json.dumps({'success': False, 'passed': passed}, indent=2), encoding='utf-8')
        raise
    report.write_text(json.dumps({'success': True, 'passed': passed}, indent=2) + '\n', encoding='utf-8')
    print(f'{len(passed)} runtime regression groups passed.', flush=True)


if __name__ == '__main__':
    main()
