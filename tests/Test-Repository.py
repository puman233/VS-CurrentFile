"""Check publishable sources and the VSIX without printing sensitive values."""
from pathlib import Path
import argparse
import hashlib
import json
import re
import struct
import subprocess

CREATE_NO_WINDOW = getattr(subprocess, "CREATE_NO_WINDOW", 0)
import sys
from urllib.parse import unquote, urlsplit
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]
REPORT = ROOT / 'out/repository-checks/results.json'
MACHINE_PATH = re.compile(r'(?<![A-Za-z0-9_])[A-Za-z]:[\\/]|/(?:Users|home)/[^/\s]+/')
LINK = re.compile(r'!?\[[^\]\n]*\]\(([^\s)]+)(?:\s+"[^"]*")?\)')
PUBLIC_SOURCES = frozenset({
    '.github/workflows/ci.yml',
    '.gitignore',
    'CHANGELOG.md',
    'LICENSE',
    'README.md',
    'SECURITY.md',
    'THIRD_PARTY_NOTICES.md',
    'docs/BUILDING.md',
    'docs/USAGE.md',
    'docs/releases/v1.2.2.md',
    'docs/releases/v1.3.0.md',
    'extension/CLearn.CurrentFile.csproj',
    'extension/CLearn.CurrentFile.pkgdef',
    'extension/Commands.vsct',
    'extension/CurrentFileOptions.cs',
    'extension/CurrentFilePackage.cs',
    'extension/Package-Extension.proj',
    'extension/source.extension.vsixmanifest',
    'runtime/CompilerOptions.cs',
    'runtime/ConsoleUtf8.c',
    'runtime/DiagnosticBuffer.cs',
    'runtime/Diagnostics.cs',
    'runtime/Program.cs',
    'runtime/Runtime.cs',
    'runtime/Settings.cs',
    'runtime/Toolchain.cs',
    'runtime/VSCurrentFile.Build.csproj',
    'scripts/Build.ps1',
    'tests/Test-CompilerOptions.py',
    'tests/Test-Configuration.py',
    'tests/Test-DiagnosticVolume.py',
    'tests/Test-Diagnostics.py',
    'tests/Test-Menu.ps1',
    'tests/Test-Options.py',
    'tests/Test-Repository.py',
    'tests/Test-Runtime.py',
    'tests/Test-Universal.py',
    'tests/fixtures/OptionsBindingFixture.cs',
})

PAYLOAD = {
    'extension.vsixmanifest', 'CLearn.CurrentFile.dll', 'CLearn.CurrentFile.pkgdef',
    'VSCurrentFile.Build.exe', 'ConsoleUtf8.c', 'LICENSE', 'THIRD_PARTY_NOTICES.md',
    '[Content_Types].xml', 'manifest.json', 'catalog.json',
}


def source_files():
    result = subprocess.run(['git', 'ls-files', '-z', '--cached', '--others', '--exclude-standard'],
                            cwd=ROOT, stdout=subprocess.PIPE, check=True, creationflags=CREATE_NO_WINDOW)
    return sorted({name.decode('utf-8') for name in result.stdout.split(b'\0') if name})


def codeview_records(data):
    """Read PE debug directories; never treat arbitrary RSDS text as a record."""
    if data[:2] != b'MZ':
        raise ValueError('Not a PE image')
    nt = struct.unpack_from('<I', data, 0x3c)[0]
    if data[nt:nt + 4] != b'PE\0\0':
        raise ValueError('Missing PE signature')
    sections = struct.unpack_from('<H', data, nt + 6)[0]
    optional_size = struct.unpack_from('<H', data, nt + 20)[0]
    optional = nt + 24
    magic = struct.unpack_from('<H', data, optional)[0]
    if magic not in (0x10b, 0x20b):
        raise ValueError('Unsupported PE optional header')
    directory = optional + (96 if magic == 0x10b else 112)
    debug_rva, debug_size = struct.unpack_from('<II', data, directory + 6 * 8)
    if not debug_rva:
        return []
    for index in range(sections):
        section = optional + optional_size + index * 40
        virtual_size, rva, raw_size, raw_offset = struct.unpack_from('<IIII', data, section + 8)
        if rva <= debug_rva < rva + max(virtual_size, raw_size):
            offset = raw_offset + debug_rva - rva
            records = []
            for entry in range(offset, offset + debug_size, 28):
                fields = struct.unpack_from('<IIHHIIII', data, entry)
                if fields[4] == 2:
                    records.append(data[fields[7]:fields[7] + fields[5]])
            return records
    raise ValueError('PE debug directory has no backing section')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--package', action='store_true', help='also inspect the Release VSIX')
    parser.add_argument('--export-source', type=Path,
                        help='export only checked source files into a new directory for secret scanning')
    args = parser.parse_args()
    passed, failures = [], []
    REPORT.parent.mkdir(parents=True, exist_ok=True)
    REPORT.write_text(json.dumps({'success': False, 'passed': []}), encoding='utf-8')

    def fail(message):
        failures.append(message)
        print('FAIL:', message)

    try:
        names = source_files()
        if not names:
            fail('No Git source files found')
        unexpected = set(names) - PUBLIC_SOURCES
        missing = PUBLIC_SOURCES - set(names)
        if unexpected:
            fail(f'Public source allowlist rejects {len(unexpected)} unreviewed file(s)')
        if missing:
            fail(f'Public source allowlist is missing {len(missing)} required file(s)')
        selected_ignored = subprocess.run(
            ['git', 'check-ignore', '--no-index', '-z', '--stdin'], cwd=ROOT,
            input=('\0'.join(names) + '\0').encode('utf-8'), stdout=subprocess.PIPE, creationflags=CREATE_NO_WINDOW)
        if selected_ignored.returncode not in (0, 1):
            raise RuntimeError('Could not check publishable file selection')
        for name in selected_ignored.stdout.split(b'\0'):
            if name:
                fail('Ignored local file is tracked: ' + name.decode('utf-8'))
        for name in names:
            path = ROOT / name
            if not path.is_file():
                fail(f'Missing source: {name}')
                continue
            if path.is_symlink():
                fail(f'Source links are not supported: {name}')
                continue
            if name.lower().endswith(('.exe', '.dll', '.pdb', '.vsix', '.nupkg', '.pfx', '.pem', '.key')):
                fail(f'Non-source artifact in publishable files: {name}')
            try:
                content = path.read_text(encoding='utf-8-sig')
            except UnicodeError:
                fail(f'Unreviewed binary source: {name}')
                continue
            for line, text in enumerate(content.splitlines(), 1):
                if MACHINE_PATH.search(text):
                    fail(f'Machine-specific absolute path: {name}:{line}')
            if path.suffix.lower() == '.md':
                for target in LINK.findall(content):
                    url = urlsplit(target)
                    if url.scheme or url.netloc or not url.path:
                        continue
                    linked = (path.parent / unquote(url.path)).resolve()
                    if not linked.is_relative_to(ROOT.resolve()) or not linked.exists():
                        fail(f'Broken or external local link: {name}')
        passed.append(f'Scanned {len(names)} publishable files and Markdown file links')

        probes = [
            'out/probe.json',
            '.vs/probe',
            'nested/bin/probe',
            '.env',
            '.env.local',
            '.aws/credentials',
            '.ssh/id_rsa',
            'Backups/probe.json',
            'settings.json',
            'launch-events.jsonl',
            'probe.pfx',
            'probe.log',
            '.agents/probe',
            '.currentfile-maintenance/probe.json',
            'CMakeUserPresets.json',
            'launch.vs.json',
            'tasks.vs.json',
            '.gitattributes',
            '.github/ISSUE_TEMPLATE/bug_report.yml',
            '.github/ISSUE_TEMPLATE/config.yml',
            '.github/ISSUE_TEMPLATE/feature_request.yml',
            '.github/PULL_REQUEST_TEMPLATE.md',
            'AGENTS.md',
            'CONTRIBUTING.md',
            'ROADMAP.md',
            'VS-CurrentFile.slnx',
            'docs/ARCHITECTURE.md',
            'docs/MAINTAINING.md',
            'docs/ORIGIN.json',
            'docs/releases/TEMPLATE.md',
            'extension/Build-Extension.ps1',
            'legacy/workspace/CMakeLists.txt',
            'legacy/workspace/CMakePresets.json',
            'legacy/workspace/clearn.current-file.json',
            'legacy/workspace/cmake/ExerciseExceptions.cmake',
            'legacy/workspace/tools/Build-CurrentExercise.ps1',
            'legacy/workspace/tools/CompilerLauncher.cs',
            'legacy/workspace/tools/ConsoleUtf8.c',
            'legacy/workspace/tools/Update-Launch.ps1',
            'scripts/Build-Debug.ps1',
            'scripts/Start-GuiTest.ps1',
            'tests/Test-Standalone.py',
            '.env.example',
        ]
        ignored = subprocess.run(['git', 'check-ignore', '--no-index', '-z', '--stdin'], cwd=ROOT,
                                 input=('\0'.join(probes) + '\0').encode('utf-8'),
                                 stdout=subprocess.PIPE, check=False, creationflags=CREATE_NO_WINDOW)
        if ignored.returncode not in (0, 1):
            raise RuntimeError('git check-ignore failed')
        actual = {name.decode('utf-8') for name in ignored.stdout.split(b'\0') if name}
        if actual != set(probes[:-1]):
            fail('Ignore rules must exclude local state and retain .env.example')
        passed.append('Repository policies and ignore rules checked')

        if args.package:
            package = ROOT / 'out/extension/CLearn.CurrentFile.vsix'
            with zipfile.ZipFile(package) as archive:
                entries = archive.namelist()
                if len(entries) != len(set(entries)) or set(entries) != PAYLOAD:
                    fail('VSIX entries do not match the exact public payload allowlist')
                for name in ['LICENSE', 'THIRD_PARTY_NOTICES.md']:
                    if archive.read(name) != (ROOT / name).read_bytes():
                        fail(f'Packaged notice differs from source: {name}')
                for name in entries:
                    data = archive.read(name)
                    if name.endswith(('.dll', '.exe')) and codeview_records(data):
                        fail(f'Release contains CodeView/PDB metadata: {name}')
                    for encoding in ['utf-8', 'utf-16-le']:
                        if MACHINE_PATH.search(data.decode(encoding, errors='ignore')):
                            fail(f'Packaged machine-specific path: {name}')
                            break
                identity = ET.fromstring(archive.read('extension.vsixmanifest')).find('{*}Metadata/{*}Identity')
                if identity is None or identity.get('Id') != 'CLearn.CurrentFile.a36efc52-bacd-4bd5-adc2-68a95dd5e0aa':
                    fail('VSIX upgrade identity changed')
                elif identity.get('Version') != ET.parse(ROOT / 'extension/source.extension.vsixmanifest').find('{*}Metadata/{*}Identity').get('Version'):
                    fail('VSIX version differs from the documented source baseline')
            checksum = package.with_suffix('.vsix.sha256').read_text(encoding='utf-8').strip()
            expected = hashlib.sha256(package.read_bytes()).hexdigest() + '  ' + package.name
            if checksum != expected:
                fail('VSIX checksum file does not match the package')
            passed.append('VSIX allowlist, notices, PE debug metadata, paths, identity and checksum checked')

        if args.export_source and not failures:
            destination = args.export_source.resolve()
            if destination.exists() or destination == ROOT.resolve() or ROOT.resolve().is_relative_to(destination):
                raise ValueError('Source export must use a new directory, separate from the checkout root')
            destination.mkdir(parents=True)
            for name in names:
                target = destination / name
                target.parent.mkdir(parents=True, exist_ok=True)
                target.write_bytes((ROOT / name).read_bytes())
            passed.append('Exported checked source snapshot for secret scanning')
    except Exception as error:
        # Error strings may contain source contents or machine paths: print only the type.
        fail(f'Check aborted ({type(error).__name__}); verify inputs and build output')
    REPORT.write_text(json.dumps({'success': not failures, 'passed': passed, 'failures': failures},
                                 ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    for message in passed:
        print('CHECK:', message)
    return 1 if failures else 0


if __name__ == '__main__':
    sys.exit(main())
