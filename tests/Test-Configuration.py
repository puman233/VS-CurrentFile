"""Compile real language modes and exercise Windows arguments/working directories."""
from pathlib import Path
import json
import os
import subprocess

CREATE_NO_WINDOW = getattr(subprocess, "CREATE_NO_WINDOW", 0)
import tempfile
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'out/config-tests'
HELPER = ROOT / 'out/extension/VSCurrentFile.Build.exe'


def quote(value):
    return "'" + str(value).replace("'", "''") + "'"


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    passed = []
    report = OUT / 'results.json'
    report.write_text(json.dumps({'success': False, 'passed': []}), encoding='utf-8')
    vswhere = Path(os.environ['ProgramFiles(x86)']) / 'Microsoft Visual Studio/Installer/vswhere.exe'
    vs = subprocess.check_output([str(vswhere), '-latest', '-products', '*', '-version', '[18.0,19.0)', '-property', 'installationPath'], encoding='utf-8', creationflags=CREATE_NO_WINDOW).strip()

    def record(name):
        passed.append(name); print('PASS:', name, flush=True)

    try:
        with tempfile.TemporaryDirectory(prefix='case-', dir=OUT) as temporary:
            temp = Path(temporary); state = temp / 's'
            workspace = temp / '工作区 & space'; source_dir = workspace / 'src'; source_dir.mkdir(parents=True)
            custom = temp / '自定义 & cwd'; custom.mkdir()
            expected_version = ET.parse(ROOT / 'extension/source.extension.vsixmanifest').find('{*}Metadata/{*}Identity').get('Version')
            version = subprocess.run([str(HELPER), '--version'], cwd=temp, capture_output=True, timeout=5, creationflags=CREATE_NO_WINDOW)
            assert version.returncode == 0 and version.stdout.decode('utf-8').strip() == expected_version
            record('stateless helper version matches VSIX manifest')

            def build(source, extra=(), success=True):
                result = state / 'Requests' / (os.urandom(8).hex() + '.json')
                p = subprocess.run([str(HELPER), 'build', '--source', str(source), '--configuration', 'Debug',
                                    '--vs', vs, '--result', str(result), '--state', str(state), *map(str, extra)],
                                   capture_output=True, timeout=90, creationflags=CREATE_NO_WINDOW)
                data = json.loads(result.read_text('utf-8-sig'))
                assert (p.returncode == 0) == success and data['success'] == success, 'Unexpected build outcome'
                if not success:
                    assert not data['executable']
                return data

            c = source_dir / 'standard.c'
            c.write_text('#include <stdio.h>\nint main(void){printf("%ld",(long)__STDC_VERSION__);return 0;}\n', encoding='utf-8')
            for standard, expected in [('c11', '201112'), ('c17', '201710')]:
                data = build(c, ['--c-standard', standard])
                output = subprocess.check_output([data['executable']], cwd=data['workingDirectory'], timeout=5, creationflags=CREATE_NO_WINDOW).decode().strip()
                assert output == expected, 'C standard switch did not reach MSVC'
                record('real MSVC ' + standard)
            cpp = source_dir / 'standard.cpp'
            cpp.write_text('#include <iostream>\nint main(){std::cout<<_MSVC_LANG;return 0;}\n', encoding='utf-8')
            for standard, expected in [('c++14', '201402'), ('c++17', '201703'), ('c++20', '202002')]:
                data = build(cpp, ['--cpp-standard', standard])
                output = subprocess.check_output([data['executable']], cwd=data['workingDirectory'], timeout=5, creationflags=CREATE_NO_WINDOW).decode().strip()
                assert output == expected, 'C++ standard switch did not reach MSVC'
                record('real MSVC ' + standard)
            default = build(c)
            assert default['workingDirectory'] == str(source_dir)
            for folder in [workspace, custom]:
                data = build(c, ['--working-directory', folder])
                assert data['workingDirectory'] == str(folder)
            record('source default and explicit workspace/custom working directories')
            build(c, ['--c-standard', 'unsupported'], success=False)
            build(cpp, ['--cpp-standard', 'unsupported'], success=False)
            build(c, ['--working-directory', temp / 'missing'], success=False)
            record('unsupported standards and missing working directories fail without executable handoff')

            echo = source_dir / 'arguments.cpp'
            echo.write_text(r'''#include <windows.h>
#include <iostream>
#include <string>
static void print(const wchar_t* text){int size=WideCharToMultiByte(CP_UTF8,0,text,-1,0,0,0,0);std::string utf8(size,'\0');WideCharToMultiByte(CP_UTF8,0,text,-1,&utf8[0],size,0,0);std::cout<<utf8.c_str()<<"\n";}
int wmain(int argc,wchar_t** argv){wchar_t cwd[32768];GetCurrentDirectoryW(32768,cwd);print(cwd);for(int i=1;i<argc;i++)print(argv[i]);return 0;}
''', encoding='utf-8')
            data = build(echo, ['--working-directory', custom])
            raw_arguments = r'plain "中文 空格" "quote\"value" "" "%PATH%" "&"'
            ps = Path(os.environ['SystemRoot']) / 'System32/WindowsPowerShell/v1.0/powershell.exe'
            script = "[Console]::OutputEncoding=New-Object Text.UTF8Encoding($false); $s=New-Object Diagnostics.ProcessStartInfo; $s.FileName=" + quote(data['executable']) + "; $s.Arguments=" + quote(raw_arguments) + "; $s.WorkingDirectory=" + quote(custom) + "; $s.UseShellExecute=$false; $s.CreateNoWindow=$true; $s.RedirectStandardOutput=$true; $s.StandardOutputEncoding=[Text.Encoding]::UTF8; $p=[Diagnostics.Process]::Start($s); $text=$p.StandardOutput.ReadToEnd(); $p.WaitForExit(); [Console]::Write($text); exit $p.ExitCode"
            p = subprocess.run([str(ps), '-NoProfile', '-NonInteractive', '-Command', script], capture_output=True, timeout=15, creationflags=CREATE_NO_WINDOW)
            assert p.returncode == 0
            lines = p.stdout.decode('utf-8').splitlines()
            assert lines == [str(custom), 'plain', '中文 空格', 'quote"value', '', '%PATH%', '&'], 'Windows raw argument transport changed values'
            record('native Windows process preserves Unicode, spaces, escaped quotes, empty and shell-like arguments')
    except Exception:
        report.write_text(json.dumps({'success': False, 'passed': passed}, indent=2), encoding='utf-8')
        raise
    report.write_text(json.dumps({'success': True, 'passed': passed}, indent=2) + '\n', encoding='utf-8')
    print(f'{len(passed)} configuration integration groups passed.', flush=True)


if __name__ == '__main__':
    main()
