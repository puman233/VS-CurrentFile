"""Integration checks for the installed-payload builder and per-run exit cleanup."""
from pathlib import Path
import ctypes
from ctypes import wintypes
import hashlib
import json
import os
import shutil
import subprocess
import sys
import tempfile
import time
import zipfile
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'out/universal-tests'
HELPER = ROOT / 'out/extension/VSCurrentFile.Build.exe'
CREATE_NO_WINDOW = 0x08000000
kernel = ctypes.WinDLL('kernel32', use_last_error=True)
kernel.GetProcessTimes.argtypes = [wintypes.HANDLE] + [ctypes.POINTER(wintypes.FILETIME)] * 4
kernel.GetProcessTimes.restype = wintypes.BOOL
kernel.CreateFileW.argtypes = [wintypes.LPCWSTR, wintypes.DWORD, wintypes.DWORD, ctypes.c_void_p, wintypes.DWORD, wintypes.DWORD, wintypes.HANDLE]
kernel.CreateFileW.restype = wintypes.HANDLE
kernel.ReadFile.argtypes = [wintypes.HANDLE, ctypes.c_void_p, wintypes.DWORD, ctypes.POINTER(wintypes.DWORD), ctypes.c_void_p]
kernel.ReadFile.restype = wintypes.BOOL
kernel.CloseHandle.argtypes = [wintypes.HANDLE]


def manifest_snapshot(path):
    # Atomic replacement needs DELETE sharing; Python's ordinary open() can block the writer.
    handle = kernel.CreateFileW(str(path), 0x80000000, 1 | 2 | 4, None, 3, 0x80, None)
    if handle == wintypes.HANDLE(-1).value:
        raise ctypes.WinError(ctypes.get_last_error())
    try:
        parts = []
        buffer = ctypes.create_string_buffer(4096)
        size = wintypes.DWORD()
        while True:
            if not kernel.ReadFile(handle, buffer, len(buffer), ctypes.byref(size), None):
                raise ctypes.WinError(ctypes.get_last_error())
            if size.value == 0:
                return json.loads(b''.join(parts).decode('utf-8-sig'))
            parts.append(buffer.raw[:size.value])
    finally:
        kernel.CloseHandle(handle)


def wait_running_manifest(path, watcher, timeout=2.0):
    deadline = time.monotonic() + timeout
    phase = None
    transient = {}
    while True:
        if watcher.poll() is not None:
            _, error = watcher.communicate(timeout=1)
            raise AssertionError('Watcher exited before running was observed: ' + (error or b'').decode('utf-8', errors='replace'))
        try:
            snapshot = manifest_snapshot(path)
            phase = snapshot['Phase']
            if phase == 'running':
                return snapshot
        except OSError as error:
            # Only these two replacement states were reproduced. JSON errors and other I/O failures stay fatal.
            if error.winerror not in (2, 32):
                raise
            transient[error.winerror] = transient.get(error.winerror, 0) + 1
        remaining = deadline - time.monotonic()
        assert remaining > 0, f'Watcher did not publish running; phase={phase}, transient={transient}'
        time.sleep(min(.02, remaining))


def runtime_safety_checks(helper, fixture):
    """Exercise malformed process identities and failed record writes using non-executable cache fixtures."""
    state = fixture / 'runtime-safety-state'

    def entry(name, phase='ready', pid=0, created=0):
        run = state / 'Cache/test/source/Debug' / name
        run.mkdir(parents=True)
        executable = run / 'program.exe'
        executable.write_bytes(b'ISOLATED NONEXECUTABLE MARKER')
        manifest = run / 'run.json'
        manifest.write_text(json.dumps({'Id': name, 'Executable': str(executable), 'Phase': phase,
                                       'ProcessId': pid, 'CreationFileTime': created, 'DeleteExe': True}), encoding='utf-8')
        return executable, manifest

    def invoke(*arguments):
        result = subprocess.run([str(helper), *map(str, arguments), '--state', str(state)], capture_output=True,
                                timeout=10, creationflags=CREATE_NO_WINDOW)
        assert result.returncode == 0, result.stderr.decode('utf-8', errors='replace')
        return result

    executable, manifest = entry('identity-unknown')
    original = manifest.read_bytes()
    for pid, created in [(2147483647, 0), (0, 1)]:
        invoke('watch', '--manifest', manifest, '--pid', pid, '--created', created, '--delete', 'True')
        assert executable.exists() and manifest.read_bytes() == original, 'Unknown process identity must retain ready artifacts and metadata.'

    unknown, unknown_manifest = entry('00inaccessible', 'running', 0, 1)
    completed, _ = entry('zzcompleted', 'exited')
    result = invoke('clear')
    assert result.stdout.strip() == b'1' and unknown.exists() and not completed.exists()
    assert json.loads(unknown_manifest.read_text('utf-8-sig'))['Phase'] == 'running'

    script = fixture / 'record-write.ps1'
    script.write_text(r"""param($Assembly, $Root)
$ErrorActionPreference='Stop'
[Console]::OutputEncoding=New-Object Text.UTF8Encoding($false)
[void][Reflection.Assembly]::LoadFrom($Assembly)
[IO.Directory]::CreateDirectory($Root) | Out-Null
$file=Join-Path $Root 'record.json'; [IO.File]::WriteAllText($file,'{"original":true}')
$lock=[IO.File]::Open($file,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
$blocked=$false
try { try { [VSCurrentFile.Store]::Write($file,@{replacement=$true}) } catch {$blocked=$true} }
finally {$lock.Dispose()}
if (!$blocked -or [IO.File]::ReadAllText($file) -ne '{"original":true}') { throw 'Failed atomic write changed the original.' }
if (@(Get-ChildItem -LiteralPath $Root -Filter '*.tmp').Count -ne 0) { throw 'Failed atomic write left a temporary snapshot.' }
[VSCurrentFile.Store]::Write($file,@{replacement=$true})
if (!(ConvertFrom-Json ([IO.File]::ReadAllText($file))).replacement) { throw 'Retry did not write a record.' }
""", encoding='utf-8-sig')
    ps = Path(os.environ['SystemRoot']) / 'System32/WindowsPowerShell/v1.0/powershell.exe'
    result = subprocess.run([str(ps), '-NoProfile', '-NonInteractive', '-File', str(script), str(helper), str(fixture / 'write-safety-state')],
                            capture_output=True, timeout=20, creationflags=CREATE_NO_WINDOW)
    assert result.returncode == 0, result.stderr.decode('utf-8', errors='replace')
    return ['unknown watch identities retain ready artifacts', 'unverifiable running metadata does not stop unrelated cache cleanup',
            'failed atomic record replacement preserves original, removes its temporary snapshot and allows retry']


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    vswhere = Path(os.environ['ProgramFiles(x86)']) / 'Microsoft Visual Studio/Installer/vswhere.exe'
    vs = subprocess.check_output([str(vswhere), '-latest', '-products', '*', '-version', '[18.0,19.0)', '-property', 'installationPath'], encoding='utf-8', creationflags=CREATE_NO_WINDOW).strip()
    passed = []

    def record(name):
        passed.append(name)
        print('PASS:', name, flush=True)

    report = OUT / 'results.json'
    report.write_text(json.dumps({'success': False, 'passed': []}), encoding='utf-8')
    try:
        with zipfile.ZipFile(ROOT / 'out/extension/CLearn.CurrentFile.vsix') as archive:
            names = set(archive.namelist())
            assert {'VSCurrentFile.Build.exe', 'ConsoleUtf8.c', 'CLearn.CurrentFile.dll', 'manifest.json'} <= names
            identity = ET.fromstring(archive.read('extension.vsixmanifest')).find('{*}Metadata/{*}Identity')
            assert identity.attrib['Version'] == ET.parse(ROOT / 'extension/source.extension.vsixmanifest').find('{*}Metadata/{*}Identity').get('Version') and identity.attrib['Id'] == 'CLearn.CurrentFile.a36efc52-bacd-4bd5-adc2-68a95dd5e0aa'
        record('current VSIX contains self-contained build payload and keeps upgrade identity')
        ps = Path(os.environ['SystemRoot']) / 'System32/WindowsPowerShell/v1.0/powershell.exe'
        subprocess.run([str(ps), '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', str(ROOT / 'tests/Test-Menu.ps1'),
                        '-AssemblyPath', str(ROOT / 'out/extension/CLearn.CurrentFile.dll')], check=True, timeout=20,
                       stdout=subprocess.PIPE, stderr=subprocess.STDOUT, creationflags=CREATE_NO_WINDOW)
        record('menu commands use the managed resource table format consumed by Visual Studio')
        with tempfile.TemporaryDirectory(prefix='isolated-', dir=OUT) as temp:
            temp = Path(temp).resolve()
            for name in runtime_safety_checks(HELPER, temp): record(name)
            state = temp / '用户缓存 & state'
            source_dir = temp / '新项目 & 空格'
            source_dir.mkdir()

            def command(args, expected=0):
                p = subprocess.run([str(HELPER), *map(str, args), '--state', str(state)], stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=90, creationflags=CREATE_NO_WINDOW)
                assert (p.returncode == 0) == (expected == 0), p.stdout.decode('utf-8', errors='replace')
                return p

            def build(source, config='Debug', success=True):
                result = state / 'Requests' / (os.urandom(8).hex() + '.json')
                command(['build', '--source', source, '--configuration', config, '--vs', vs, '--result', result], 0 if success else 1)
                data = json.loads(result.read_text(encoding='utf-8-sig'))
                assert data['success'] == success
                if not success:
                    assert not data['executable']
                return data

            def run(built, data=b''):
                p = subprocess.run([built['executable']], cwd=built['workingDirectory'], input=data, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=5, creationflags=CREATE_NO_WINDOW)
                assert p.returncode == 0, p.stdout
                return p.stdout.decode('utf-8').strip()

            source = source_dir / '同名.c'
            header = source_dir / 'value.h'
            header.write_text('#define VALUE 1\n', encoding='utf-8')
            source.write_text('#include <stdio.h>\n#include "value.h"\nint main(void){printf("中文:%d\\n",VALUE);return 0;}\n', encoding='utf-8')
            a = build(source)
            assert run(a) == '中文:1' and a['workingDirectory'] == str(source_dir)
            assert not (source_dir / 'CMakeLists.txt').exists()
            record('standalone C / UTF-8 / special source and cache paths / no workspace configuration')
            header.write_text('#define VALUE 2\n', encoding='utf-8')
            updated = build(source)
            assert run(updated) == '中文:2' and updated['executable'] != a['executable']
            record('header-only modification rebuilds into a separate run identity')
            cpp = source_dir / '同名.cpp'
            cpp.write_text('#include <iostream>\nint main(){std::cout<<"CPP_OK";return 0;}\n', encoding='utf-8')
            b = build(cpp)
            assert run(b) == 'CPP_OK' and run(build(source)) == '中文:2'
            record('C to C++ to C with two mains isolates the active source')
            broken = source_dir / 'broken.cpp'
            broken.write_text('int main(){ syntax error }\n', encoding='utf-8')
            build(broken, success=False)
            assert run(build(cpp, config='Release')) == 'CPP_OK'
            build(source_dir / 'missing.c', success=False)
            fragment = source_dir / 'fragment.c'
            fragment.write_text('int helper(void){return 1;}\n', encoding='utf-8')
            build(fragment, success=False)
            record('syntax error / no main / missing file refuse handoff; unrelated Release target runs')
            before = hashlib.sha256(Path(b['executable']).read_bytes()).hexdigest()
            cpp.write_text('int main(){ syntax error }\n', encoding='utf-8')
            build(cpp, success=False)
            assert hashlib.sha256(Path(b['executable']).read_bytes()).hexdigest() == before
            record('failed rebuild never returns an existing executable')

            wait = source_dir / '等待输入.c'
            wait.write_text('#include <stdio.h>\nint main(void){puts("READY");fflush(stdout);getchar();puts("DONE");return 0;}\n', encoding='utf-8')
            active = build(wait)
            p = subprocess.Popen([active['executable']], stdin=subprocess.PIPE, stdout=subprocess.PIPE, creationflags=CREATE_NO_WINDOW)
            watcher = None
            try:
                assert p.stdout.readline().strip() == b'READY'
                times = [wintypes.FILETIME() for _ in range(4)]
                assert kernel.GetProcessTimes(int(p._handle), *[ctypes.byref(t) for t in times])
                created = (times[0].dwHighDateTime << 32) | times[0].dwLowDateTime
                args = ['watch', '--manifest', active['manifest'], '--pid', str(p.pid), '--created', str(created), '--delete', 'True', '--state', str(state)]
                wrong = args.copy(); wrong[6] = str(created + 1)
                subprocess.run([str(HELPER), *wrong], check=True, timeout=5, creationflags=CREATE_NO_WINDOW)
                assert Path(active['executable']).exists() and json.loads(Path(active['manifest']).read_text(encoding='utf-8'))['Phase'] == 'ready'
                watcher = subprocess.Popen([str(HELPER), *args], stdout=subprocess.PIPE, stderr=subprocess.PIPE, creationflags=CREATE_NO_WINDOW)
                running = wait_running_manifest(Path(active['manifest']), watcher)
                assert running['ProcessId'] == p.pid and running['CreationFileTime'] == created
                assert Path(active['executable']).exists()
                command(['clear'])
                assert Path(active['executable']).exists()
                p.communicate(b'\n', timeout=5)
                _, watcher_error = watcher.communicate(timeout=10)
                assert watcher.returncode == 0, watcher_error.decode('utf-8', errors='replace')
                assert not Path(active['executable']).exists()
                assert Path(active['executable']).with_name('program.obj').exists()
                record('PID identity checked / running exe protected / exit removes only exe and retains object cache')
            finally:
                failed = sys.exc_info()[0] is not None
                cleanup_errors = []
                try:
                    if p.poll() is None: p.kill()
                    p.communicate(timeout=5)
                except Exception as error: cleanup_errors.append(str(error))
                if watcher is not None:
                    try:
                        try:
                            watcher.communicate(timeout=10)
                        except subprocess.TimeoutExpired:
                            watcher.kill(); watcher.communicate(timeout=5)
                            cleanup_errors.append('Watcher needed termination after the fixture process exited.')
                    except Exception as error:
                        cleanup_errors.append('Watcher cleanup: ' + str(error))
                if cleanup_errors:
                    if not failed: raise AssertionError('; '.join(cleanup_errors))
                    print('[Fixture cleanup] ' + '; '.join(cleanup_errors), file=sys.stderr)


            # The older manifest must not point at a subsequent build, even for the same source.
            next_run = build(wait)
            command(['sweep'])
            assert Path(next_run['executable']).exists()
            victim = source_dir / 'keep.exe'; victim.write_bytes(b'USER FILE')
            forged = state / ('Cache/' + identity.attrib['Version'] + '/fake/Debug/run/run.json')
            forged.parent.mkdir(parents=True)
            forged.write_text(json.dumps({'Id': 'run', 'Executable': str(victim), 'Phase': 'exited', 'DeleteExe': True}), encoding='utf-8')
            command(['sweep']); assert victim.read_bytes() == b'USER FILE'
            record('old cleanup cannot delete a new run or any source-directory executable')
            # Simulate debugger/antivirus retaining a non-delete-sharing file handle after exit.
            record_file = Path(next_run['manifest'])
            info = json.loads(record_file.read_text(encoding='utf-8')); info['Phase'] = 'exited'; info['DeleteExe'] = True
            record_file.write_text(json.dumps(info), encoding='utf-8')
            handle = kernel.CreateFileW(next_run['executable'], 0x80000000, 1, None, 3, 0x80, None)
            assert handle != wintypes.HANDLE(-1).value
            try:
                command(['sweep']); assert Path(next_run['executable']).exists()
            finally:
                kernel.CloseHandle(handle)
            command(['sweep']); assert not Path(next_run['executable']).exists()
            command(['clear']); assert not Path(next_run['executable']).with_name('program.obj').exists()
            record('occupied exe is deferred then retried; explicit cache cleanup removes finished artifacts')
            assert {p.name for p in source_dir.iterdir()} == {'同名.c', '同名.cpp', 'value.h', 'broken.cpp', 'fragment.c', '等待输入.c', 'keep.exe'}
            record('build and cleanup leave the source directory free of generated files')
    except Exception:
        report.write_text(json.dumps({'success': False, 'passed': passed}, ensure_ascii=False, indent=2), encoding='utf-8')
        raise
    report.write_text(json.dumps({'success': True, 'passed': passed}, ensure_ascii=False, indent=2), encoding='utf-8')
    print(f'{len(passed)} universal checks passed.', flush=True)


if __name__ == '__main__':
    main()
