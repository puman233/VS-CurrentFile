"""Structured MSVC diagnostics, stage timings, and read-only doctor checks against the real .NET payload."""
from pathlib import Path
import argparse
import json
import os
import subprocess
import tempfile
import time
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'out/diagnostics-tests'
HELPER = ROOT / 'out/extension/VSCurrentFile.Build.exe'
PS = Path(os.environ['SystemRoot']) / 'System32/WindowsPowerShell/v1.0/powershell.exe'
CREATE_NO_WINDOW = 0x08000000


def command(arguments, timeout=90, environment=None):
    return subprocess.run(list(map(str, arguments)), stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                          timeout=timeout, creationflags=CREATE_NO_WINDOW, env=environment)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--case', choices=['parser', 'build', 'doctor', 'all'], default='all')
    args = parser.parse_args()
    OUT.mkdir(parents=True, exist_ok=True)
    passed = []
    report = OUT / 'results.json'
    report.write_text(json.dumps({'success': False, 'passed': []}), encoding='utf-8')

    def record(name):
        passed.append(name)
        print('PASS:', name, flush=True)

    try:
        with tempfile.TemporaryDirectory(prefix='case-', dir=OUT) as temporary:
            fixture = Path(temporary).resolve()
            if args.case in ('parser', 'all'):
                path = str(fixture / '练习 (版本 2)' / '嵌套 (draft (old))' / 'test file.cpp')
                binary = str(fixture / 'build (draft)' / 'program.exe')
                cases = [
                    (path + '(12,7): error C2143: syntax error: missing ;',
                     dict(severity='error', code='C2143', message='syntax error: missing ;', file=path, line=12, column=7)),
                    (path + '(5,3): error C2338: see example.cpp(20,9): error C9999: documentation',
                     dict(severity='error', code='C2338', message='see example.cpp(20,9): error C9999: documentation', file=path, line=5, column=3)),
                    (path + '(3): warning C4101: unreferenced local variable',
                     dict(severity='warning', code='C4101', message='unreferenced local variable', file=path, line=3, column=0)),
                    (path + "(2,4): note: see declaration of 'value'",
                     dict(severity='message', code='', message="see declaration of 'value'", file=path, line=2, column=4)),
                    ('LINK : fatal error LNK1561: entry point must be defined',
                     dict(severity='error', code='LNK1561', message='entry point must be defined', file=None, line=0, column=0)),
                    ('program.obj : error LNK2019: unresolved external symbol main',
                     dict(severity='error', code='LNK2019', message='program.obj : unresolved external symbol main', file=None, line=0, column=0)),
                    (binary + ' : fatal error LNK1120: 1 unresolved externals',
                     dict(severity='error', code='LNK1120', message=binary + ' : 1 unresolved externals', file=None, line=0, column=0)),
                    (path + '(1): message : compile marker',
                     dict(severity='message', code='', message='compile marker', file=path, line=1, column=0)),
                    ('cl : Command line warning D9002 : ignoring unknown option',
                     dict(severity='warning', code='D9002', message='ignoring unknown option', file=None, line=0, column=0)),
                    ('fatal error C1083: Cannot open source file',
                     dict(severity='error', code='C1083', message='Cannot open source file', file=None, line=0, column=0)),
                    (path + '(9,1): 错误 C2065: 未声明的标识符',
                     dict(severity='error', code='C2065', message='未声明的标识符', file=path, line=9, column=1)),
                    ('1>' + path + '(1,2): warning C4005: macro redefinition',
                     dict(severity='warning', code='C4005', message='macro redefinition', file=path, line=1, column=2)),
                    ('Microsoft (R) C/C++ Optimizing Compiler Version 19.50 for x64', None),
                    ('[Compile] ' + path, None),
                    ('Generating Code...', None),
                    ('Build : error LNK1561: ordinary application output', None),
                    ('LINK : error: ordinary application output', None),
                    ('text containing warning C4101 without a diagnostic prefix', None),
                    ('', None),
                ]
                inputs = fixture / 'parser-input.json'
                inputs.write_text(json.dumps([line for line, _ in cases], ensure_ascii=False), encoding='utf-8')
                script = fixture / 'parser.ps1'
                script.write_text(r"""param([string]$Assembly, [string]$InputFile)
$ErrorActionPreference='Stop'
[Console]::OutputEncoding=New-Object Text.UTF8Encoding($false)
[void][Reflection.Assembly]::LoadFrom($Assembly)
$items=ConvertFrom-Json ([IO.File]::ReadAllText($InputFile))
$parsed=New-Object 'System.Collections.Generic.List[object]'
foreach ($item in $items) { $parsed.Add([VSCurrentFile.DiagnosticParser]::Parse([string]$item)) }
[Console]::WriteLine((ConvertTo-Json -InputObject $parsed.ToArray() -Depth 6 -Compress))
""", encoding='utf-8-sig')
                parsed = command([PS, '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', script, HELPER, inputs], timeout=20)
                assert parsed.returncode == 0, parsed.stderr.decode('utf-8', errors='replace')
                actual = json.loads(parsed.stdout.decode('utf-8-sig'))
                assert len(actual) == len(cases)
                for value, (line, expected) in zip(actual, cases):
                    assert value == expected, (line, value, expected)
                record('real .NET parser: Unicode/space/parentheses, columns, notes, compiler/linker errors and non-diagnostics')

            if args.case != 'parser':
                vswhere = Path(os.environ['ProgramFiles(x86)']) / 'Microsoft Visual Studio/Installer/vswhere.exe'
                located = command([vswhere, '-latest', '-products', '*', '-version', '[18.0,19.0)', '-property', 'installationPath', '-utf8'])
                assert located.returncode == 0
                vs = located.stdout.decode('utf-8-sig').strip()
                assert vs, 'Visual Studio 2026 is required for these integration checks.'

            if args.case in ('build', 'all'):
                source_dir = fixture / '源码 (含 空格 😀_한글)'
                source_dir.mkdir()
                state = fixture / 'build-state (缓存 😀_한글)'

                def build(name, text, expected, environment=None):
                    source = source_dir / name
                    source.write_text(text, encoding='utf-8')
                    result_path = state / 'Requests' / (name + '.json')
                    started = time.monotonic()
                    response = command([HELPER, 'build', '--source', source, '--configuration', 'Debug', '--vs', vs,
                                        '--result', result_path, '--state', state], environment=environment)
                    elapsed_ms = (time.monotonic() - started) * 1000
                    data = json.loads(result_path.read_text(encoding='utf-8-sig'))
                    assert data['success'] is expected and (response.returncode == 0) is expected, response.stdout.decode('utf-8', errors='replace')
                    assert isinstance(data['diagnostics'], list)
                    assert expected or not data['executable'], 'Failure must never hand off an executable.'
                    times = data['timings']
                    assert set(times) == {'environmentMs', 'compileMs', 'linkMs', 'totalMs'}
                    assert all(isinstance(value, (int, float)) and value >= 0 for value in times.values())
                    assert times['environmentMs'] > 0 and times['compileMs'] > 0
                    assert 0 < times['totalMs'] <= elapsed_ms + 500
                    assert times['totalMs'] >= sum(times[key] for key in ('environmentMs', 'compileMs', 'linkMs'))
                    return data, response.stdout.decode('utf-8'), source

                header_directory = source_dir / '头文件 (😀_한글)'
                header_directory.mkdir()
                header = header_directory / 'diagnostic.hpp'
                header_text = 'inline int header_probe() { return header_unknown_identifier; }\n'
                header.write_text(header_text, encoding='utf-8')
                marker = 'UNICODE_DIAGNOSTIC_中文_😀_한글'
                text = '#pragma message("' + marker + '")\n#include "' + header_directory.name + '/diagnostic.hpp"\nint main() {\n    return source_unknown_identifier;\n}\nstatic_assert(false, \"example.cpp(20,9): error C9999: documentation\");\n'
                data, raw, source = build('错误 (定位😀_한글).cpp', text, False)
                located_errors = [d for d in data['diagnostics'] if d['severity'] == 'error' and d['file']]
                for identifier, expected_file, row, column in [('source_unknown_identifier', source, 4, 12),
                                                              ('header_unknown_identifier', header, 1, header_text.index('header_unknown_identifier') + 1)]:
                    assert any(Path(d['file']) == expected_file and d['line'] == row and d['column'] == column and d['code'] == 'C2065' and identifier in d['message'] for d in located_errors), located_errors
                    raw_lines = [line for line in raw.splitlines() if 'C2065' in line and identifier in line]
                    assert raw_lines and all(str(expected_file) in line for line in raw_lines), raw_lines
                assert any(d['code'] == 'C2338' and Path(d['file']) == source and d['line'] == 6 and 'example.cpp(20,9): error C9999:' in d['message'] for d in located_errors), located_errors
                assert not any(d['code'] == 'C9999' for d in data['diagnostics'])
                assert marker in raw, 'Original Unicode compiler messages must remain visible.'
                assert data['timings']['linkMs'] == 0
                assert any(d['code'] == 'VSCF_COMPILE' and d['file'] is None for d in data['diagnostics'])
                record('real MSVC preserves source/header paths outside ANSI codepages, exact locations and original Unicode messages')

                poisoned = dict(os.environ)
                for variable in ('CL', '_CL_'):
                    poisoned[variable] = '/DHOST_POISON=1 /FI' + str(fixture / 'missing (😀).h')
                for variable in ('LINK', '_LINK_'):
                    poisoned[variable] = '/DEF:' + str(fixture / 'missing (😀).def')
                poisoned['VS_UNICODE_OUTPUT'] = '2147483647'
                poisoned['SARIF_OUTPUT_PIPE'] = '2147483647'
                data, raw, source = build('warning.c', '#ifdef HOST_POISON\n#error Host compiler options leaked\n#endif\n#pragma message("DIAGNOSTIC_RAW_MARKER")\nint main(void) {\n    int unused;\n    return 0;\n}\n', True, poisoned)
                assert any(d['severity'] == 'warning' and d['code'] == 'C4101' and Path(d['file']) == source and d['line'] == 6 and d['column'] > 0 for d in data['diagnostics']), data['diagnostics']
                assert 'DIAGNOSTIC_RAW_MARKER' in raw
                assert data['timings']['linkMs'] > 0
                assert Path(data['executable']).is_file()
                record('real MSVC warning survives a successful build; all stages have measured elapsed times')

                data, raw, _ = build('missing-entry.c', 'int helper(void) { return 1; }\n', False)
                link_errors = [d for d in data['diagnostics'] if d['severity'] == 'error' and d['code'].startswith('LNK')]
                codes = {d['code'] for d in link_errors}
                assert 'LNK1561' in codes or {'LNK2019', 'LNK1120'} <= codes, data['diagnostics']
                assert all(d['file'] is None and d['line'] == 0 and d['column'] == 0 for d in link_errors)
                assert all(code in raw for code in codes) and data['timings']['linkMs'] > 0
                manifests = list((state / 'Cache').rglob('run.json'))
                runs = [json.loads(path.read_text(encoding='utf-8-sig')) for path in manifests]
                expected_exe = next(run['Executable'] for run in runs if run['Source'] == str(source_dir / 'missing-entry.c'))
                assert all(expected_exe in d['message'] for d in link_errors if d['code'] == 'LNK1120')
                assert all(expected_exe in line for line in raw.splitlines() if 'LNK1120' in line)
                assert '\ufffd' not in raw and all('\ufffd' not in d['message'] for d in link_errors)
                assert any(d['code'] == 'VSCF_LINK' for d in data['diagnostics'])
                record('real LINK missing-entry diagnostic is fileless; link failure and timings are retained')

                missing_result = state / 'Requests/missing-source.json'
                response = command([HELPER, 'build', '--source', source_dir / 'not-saved.c', '--configuration', 'Debug', '--vs', vs,
                                    '--result', missing_result, '--state', state])
                data = json.loads(missing_result.read_text(encoding='utf-8-sig'))
                assert response.returncode != 0 and not data['success'] and not data['executable']
                assert any(d['severity'] == 'error' and d['code'] == 'VSCF_PREPARE' and d['file'] is None for d in data['diagnostics'])
                assert data['timings']['totalMs'] > 0
                record('preparation failures also return a helpful structured diagnostic and elapsed time')

                environment_state = fixture / 'missing-toolchain-state'
                environment_result = environment_state / 'Requests/environment.json'
                response = command([HELPER, 'build', '--source', source, '--configuration', 'Debug', '--vs', fixture / 'missing-vs',
                                    '--result', environment_result, '--state', environment_state])
                data = json.loads(environment_result.read_text(encoding='utf-8-sig'))
                assert response.returncode != 0 and not data['success'] and not data['executable']
                assert any(d['severity'] == 'error' and d['code'] == 'VSCF_ENVIRONMENT' and d['file'] is None for d in data['diagnostics'])
                assert data['timings']['environmentMs'] > 0 and data['timings']['compileMs'] == data['timings']['linkMs'] == 0
                assert not (environment_state / 'Cache').exists()
                record('missing build toolchain returns a structured error before allocating source cache')

            if args.case in ('doctor', 'all'):
                expected_version = ET.parse(ROOT / 'extension/source.extension.vsixmanifest').find('{*}Metadata/{*}Identity').get('Version')
                assert expected_version, 'The VSIX manifest must declare a product version.'
                doctor_environment = dict(os.environ)
                doctor_environment['VS_UNICODE_OUTPUT'] = '2147483647'
                doctor_environment['SARIF_OUTPUT_PIPE'] = '2147483647'
                fake_vs = fixture / 'fake-vs'
                (fake_vs / 'Common7/Tools').mkdir(parents=True)
                marker = fixture / 'untrusted-script-ran.txt'
                (fake_vs / 'Common7/Tools/VsDevCmd.bat').write_text('@echo off\necho unsafe > "' + str(marker) + '"\n', encoding='utf-8')
                for name, selected, expected in [('normal', vs, True), ('missing', fixture / 'missing-vs', False), ('untrusted', fake_vs, False)]:
                    state = fixture / ('doctor-state-' + name)
                    result_path = state / 'Requests/health.json'
                    response = command([HELPER, 'doctor', '--vs', selected, '--result', result_path, '--state', state], environment=doctor_environment)
                    data = json.loads(response.stdout.decode('utf-8-sig'))
                    assert (response.returncode == 0) is expected and data['success'] is expected
                    assert data == json.loads(result_path.read_text(encoding='utf-8-sig'))
                    assert data['version'] == expected_version and data['checks']
                    assert not (state / 'Cache').exists() and not (state / 'settings.json').exists()
                    if expected:
                        assert data['compilerVersion'] and all(c['success'] for c in data['checks'])
                        assert {'vs.devcmd', 'msvc.compiler', 'msvc.linker', 'sdk.stdio', 'sdk.windows', 'sdk.kernel32'} <= {c['code'] for c in data['checks']}
                    else:
                        assert any(not c['success'] and ('Installer' in c['message'] or 'installation' in c['message']) for c in data['checks'])
                assert not marker.exists(), 'An unregistered VsDevCmd script must never execute.'
                record('doctor reports healthy/missing/untrusted installations as JSON without creating cache or user settings')
    except Exception:
        report.write_text(json.dumps({'success': False, 'passed': passed}, indent=2) + '\n', encoding='utf-8')
        raise
    report.write_text(json.dumps({'success': True, 'passed': passed}, indent=2) + '\n', encoding='utf-8')
    print(f'{len(passed)} diagnostics regression groups passed.', flush=True)


if __name__ == '__main__':
    main()
