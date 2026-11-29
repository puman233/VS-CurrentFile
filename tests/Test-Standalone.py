"""Build real exercises using only this project's legacy adapter and VS installation."""
from pathlib import Path
import argparse
import hashlib
import json
import os
import shutil
import subprocess

CREATE_NO_WINDOW = getattr(subprocess, "CREATE_NO_WINDOW", 0)
import tempfile
import zipfile
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'out/tests'
PS = Path(os.environ['SystemRoot']) / 'System32/WindowsPowerShell/v1.0/powershell.exe'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--visual-studio-root', type=Path)
    args = parser.parse_args()
    vs = args.visual_studio_root
    if vs is None:
        vswhere = Path(os.environ['ProgramFiles(x86)']) / 'Microsoft Visual Studio/Installer/vswhere.exe'
        found = subprocess.check_output([str(vswhere), '-latest', '-products', '*', '-version', '[18.0,19.0)',
                                         '-property', 'installationPath'], encoding='utf-8', creationflags=CREATE_NO_WINDOW).strip()
        if not found:
            raise RuntimeError('VS 2026 not found; pass --visual-studio-root')
        vs = Path(found)
    OUT.mkdir(parents=True, exist_ok=True)
    passed = []
    report = OUT / 'results.json'
    report.write_text(json.dumps({'success': False, 'passed': []}), encoding='utf-8')

    def record(name):
        passed.append(name)
        print('PASS:', name, flush=True)
        report.write_text(json.dumps({'success': False, 'passed': passed}, ensure_ascii=False, indent=2), encoding='utf-8')

    package = ROOT / 'out/extension/CLearn.CurrentFile.vsix'
    with zipfile.ZipFile(package) as archive:
        names = set(archive.namelist())
        assert {'CLearn.CurrentFile.dll', 'CLearn.CurrentFile.pkgdef', 'extension.vsixmanifest', 'manifest.json'} <= names, names
        manifest = ET.fromstring(archive.read('extension.vsixmanifest'))
        ns = {'v': 'http://schemas.microsoft.com/developer/vsx-schema/2011'}
        identity = manifest.find('v:Metadata/v:Identity', ns)
        assert identity is not None and identity.attrib['Version'] == ET.parse(ROOT / 'extension/source.extension.vsixmanifest').find('{*}Metadata/{*}Identity').get('Version')
        assert identity.attrib['Id'] == 'CLearn.CurrentFile.a36efc52-bacd-4bd5-adc2-68a95dd5e0aa'
        assert len(archive.read('CLearn.CurrentFile.dll')) > 1000
    record('standalone VSIX has official package metadata and preserves upgrade identity')

    with tempfile.TemporaryDirectory(prefix='workspace-', dir=OUT) as temp:
        root = Path(temp).resolve()
        assert root.is_relative_to(OUT.resolve())
        shutil.copytree(ROOT / 'legacy/workspace', root, dirs_exist_ok=True)
        (root / 'Day01').mkdir()
        (root / 'Day02').mkdir()

        def build(source, expected=True, preset='x64-debug'):
            result = root / 'out/result.json'
            if result.exists():
                result.unlink()
            process = subprocess.run([str(PS), '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File',
                str(root / 'tools/Build-CurrentExercise.ps1'), '-WorkspaceRoot', str(root),
                '-SourcePath', str(source), '-Preset', preset, '-VisualStudioRoot', str(vs),
                '-ResultPath', str(result)], stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=120, creationflags=CREATE_NO_WINDOW)
            data = json.loads(result.read_text(encoding='utf-8-sig'))
            assert (process.returncode == 0) == expected and data['success'] == expected, process.stdout.decode('utf-8', errors='replace')
            if not expected:
                assert 'executable' not in data, data
            return data

        def run(data):
            return subprocess.check_output([data['executable']], cwd=data['workingDirectory'], timeout=5, creationflags=CREATE_NO_WINDOW).decode('utf-8').strip()

        header = root / 'Day01/value.h'
        header.write_text('#define VALUE 1\n', encoding='utf-8')
        first = root / 'Day01/中文 & 空格.c'
        first.write_text('#include <stdio.h>\n#include "value.h"\nint main(void){printf("中文:%d\\n",VALUE);return 0;}\n', encoding='utf-8')
        a = build(first)
        assert a['workingDirectory'] == str(first.parent) and run(a) == '中文:1'
        record('C / UTF-8 / Chinese, space and ampersand path / source working directory')
        header.write_text('#define VALUE 2\n', encoding='utf-8')
        a = build(first)
        assert run(a) == '中文:2'
        record('header-only change rebuilds the original executable')
        second = root / 'Day02/中文 & 空格.cpp'
        second.write_text('#include <iostream>\nint main(){std::cout << "CPP_OK";return 0;}\n', encoding='utf-8')
        b = build(second)
        assert a['target'] != b['target'] and run(b) == 'CPP_OK'
        record('new C++ file is discovered and same-name targets remain distinct')
        old_hash = hashlib.sha256(Path(a['executable']).read_bytes()).hexdigest()
        first.write_text('int main(void){this is a syntax error}\n', encoding='utf-8')
        build(first, expected=False)
        assert hashlib.sha256(Path(a['executable']).read_bytes()).hexdigest() == old_hash
        assert run(build(second)) == 'CPP_OK'
        record('failed rebuild cannot hand off stale exe; another target still runs')
        incomplete = root / 'Day01/functions-only.c'
        incomplete.write_text('int helper(void){return 1;}\n', encoding='utf-8')
        build(incomplete, expected=False)
        build(root / 'Day01/missing.c', expected=False)
        record('missing entry point and missing source fail without executable handoff')
        assert run(build(second, preset='x64-release')) == 'CPP_OK'
        record('independent Release configuration builds and runs')
    report.write_text(json.dumps({'success': True, 'passed': passed}, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    print(f'{len(passed)} standalone checks passed; {report}', flush=True)


if __name__ == '__main__':
    main()
