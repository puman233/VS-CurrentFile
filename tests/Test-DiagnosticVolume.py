"""Real compiler output must not overflow result transport or hide late errors."""
from pathlib import Path
import json
import os
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'out/diagnostic-volume-tests'
FLAGS = subprocess.CREATE_NO_WINDOW


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    report = OUT / 'results.json'
    report.write_text(json.dumps({'success': False}), encoding='utf-8')
    locator = Path(os.environ['ProgramFiles(x86)']) / 'Microsoft Visual Studio/Installer/vswhere.exe'
    vs = subprocess.check_output([str(locator), '-latest', '-products', '*', '-version', '[18.0,19.0)',
                                  '-property', 'installationPath', '-utf8'], creationflags=FLAGS).decode('utf-8-sig').strip()
    assert vs, 'Visual Studio 2026 is required.'
    probe = r'''
$ErrorActionPreference = 'Stop'
$assembly=[Reflection.Assembly]::LoadFrom($env:VS_CURRENT_FILE_VOLUME_HELPER)
$type=$assembly.GetType('VSCurrentFile.DiagnosticBuffer',$true)
$flags=[Reflection.BindingFlags]'Instance,NonPublic'
$ctor=$type.GetConstructors($flags)[0]
$add=$type.GetMethod('Add',$flags)
$complete=$type.GetMethod('Complete',$flags)
function Add-Diagnostic($buffer,$diagnostic) { $null=$add.Invoke($buffer.PSObject.BaseObject,[object[]]@($diagnostic.PSObject.BaseObject)) }
$r=New-Object VSCurrentFile.BuildResult
$buffer=$ctor.Invoke([object[]]@($r.PSObject.BaseObject))
foreach ($i in 1..249) {Add-Diagnostic $buffer ([VSCurrentFile.BuildDiagnostic]@{severity='message';message='note'})}
foreach ($i in 1..251) {Add-Diagnostic $buffer ([VSCurrentFile.BuildDiagnostic]@{severity='warning';message='warning'})}
Add-Diagnostic $buffer ([VSCurrentFile.BuildDiagnostic]@{severity='error';message='late error'})
$null=$complete.Invoke($buffer.PSObject.BaseObject,[object[]]@())
if ($r.diagnostics.Count -ne 500 -or $r.diagnosticsOmitted -ne 1 -or @($r.diagnostics|Where-Object severity -eq 'warning').Count -ne 251 -or @($r.diagnostics|Where-Object severity -eq 'error').Count -ne 1) {throw 'A note displaced a higher priority warning or error'}
$r=New-Object VSCurrentFile.BuildResult; $buffer=$ctor.Invoke([object[]]@($r.PSObject.BaseObject))
foreach ($i in 1..100) {Add-Diagnostic $buffer ([VSCurrentFile.BuildDiagnostic]@{severity='warning';message=([string][char]0x9519)*3000})}
$serializer=New-Object Web.Script.Serialization.JavaScriptSerializer
if ([Text.Encoding]::UTF8.GetByteCount($serializer.Serialize($r.diagnostics)) -gt 524290 -or $r.diagnosticsOmitted -eq 0) {throw 'UTF-8 byte budget was exceeded'}
$r=New-Object VSCurrentFile.BuildResult; $buffer=$ctor.Invoke([object[]]@($r.PSObject.BaseObject))
Add-Diagnostic $buffer ([VSCurrentFile.BuildDiagnostic]@{severity='warning';message=(('x'*4095)+[char]::ConvertFromUtf32(128640)+'z')})
$utf8=New-Object Text.UTF8Encoding($false,$true)
$null=$utf8.GetBytes($r.diagnostics[0].message)
Write-Output 'PASS: diagnostic priorities, UTF-8 byte budget and surrogate boundary'
'''
    environment = dict(os.environ, VS_CURRENT_FILE_VOLUME_HELPER=str(ROOT / 'out/extension/VSCurrentFile.Build.exe'))
    probe_path = OUT / 'buffer-probe.ps1'
    probe_path.write_text(probe, encoding='utf-8')
    powershell = Path(os.environ['SystemRoot']) / 'System32/WindowsPowerShell/v1.0/powershell.exe'
    checked = subprocess.run([str(powershell), '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', str(probe_path)],
                             capture_output=True, timeout=30, env=environment, creationflags=FLAGS)
    assert checked.returncode == 0, checked.stderr.decode('utf-8', errors='replace')
    print('PASS: diagnostic priorities, UTF-8 byte budget and surrogate boundary', flush=True)
    with tempfile.TemporaryDirectory(prefix='case-', dir=OUT) as temporary:
        root = Path(temporary)
        definitions = '\n'.join('[[deprecated("MARKER_' + str(i) + '_' + 'x' * (10000 if i == 0 else 800) +
                                  '_END")]] void old_' + str(i) + '() {}' for i in range(2601))
        calls = '\n'.join('old_' + str(i) + '();' for i in range(2601))
        for name, suffix, expected in [('warnings', '', True),
                                        ('late-error', 'static_assert(false, "VOLUME_LATE_ERROR");', False)]:
            source = root / (name + '.cpp')
            source.write_text(definitions + '\nint main() {\n' + calls + '\n' + suffix + '\nreturn 0; }\n', encoding='utf-8')
            state = root / name
            result = state / 'Requests/result.json'
            raw_path = root / (name + '.log')
            with raw_path.open('wb') as output:
                process = subprocess.run([str(ROOT / 'out/extension/VSCurrentFile.Build.exe'), 'build',
                                          '--source', str(source), '--configuration', 'Debug', '--vs', vs,
                                          '--state', str(state), '--result', str(result)], stdout=output,
                                         stderr=subprocess.STDOUT, timeout=90, creationflags=FLAGS)
            assert (process.returncode == 0) is expected, 'Unexpected compiler/build status.'
            data = json.loads(result.read_text('utf-8'))
            assert data['success'] is expected and bool(data['executable']) is expected
            assert 0 < len(data['diagnostics']) <= 500 and data['diagnosticsOmitted'] > 0
            assert 'omitted' in data['diagnosticSummary'] and 'shortened' in data['diagnosticSummary']
            assert result.stat().st_size < 1024 * 1024, 'Diagnostic transport exceeded its bounded budget.'
            raw = raw_path.read_text('utf-8')
            assert 'MARKER_0_' + 'x' * 10000 + '_END' in raw and 'MARKER_2600_' in raw
            if not expected:
                assert any(item['severity'] == 'error' and 'VOLUME_LATE_ERROR' in item['message'] for item in data['diagnostics']), 'Late error was displaced by warnings.'
                assert any(item['code'] == 'VSCF_COMPILE' for item in data['diagnostics'])
            print('PASS: ' + name + ' preserves full output, bounded result and priority errors', flush=True)
    report.write_text(json.dumps({'success': True, 'groups': 3}, indent=2), encoding='utf-8')


if __name__ == '__main__':
    main()
