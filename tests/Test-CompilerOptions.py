"""Verify structured include/macro options through the built helper and real MSVC."""
from pathlib import Path
import hashlib
import json
import os
import subprocess
import tempfile
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'out/compiler-options-tests'
HELPER = ROOT / 'out/extension/VSCurrentFile.Build.exe'
PS = Path(os.environ['SystemRoot']) / 'System32/WindowsPowerShell/v1.0/powershell.exe'
CREATE_NO_WINDOW = 0x08000000


def quote(value):
    return "'" + str(value).replace("'", "''") + "'"


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    passed = []
    report = OUT / 'results.json'
    report.write_text(json.dumps({'success': False, 'passed': []}), encoding='utf-8')

    def record(name):
        passed.append(name)
        print('PASS:', name, flush=True)

    def execute(arguments, **kwargs):
        return subprocess.run(list(map(str, arguments)), capture_output=True,
                              creationflags=CREATE_NO_WINDOW, **kwargs)

    try:
        expected_version = ET.parse(ROOT / 'extension/source.extension.vsixmanifest').find('{*}Metadata/{*}Identity').get('Version')
        version = execute([HELPER, '--version'], timeout=5)
        assert version.returncode == 0 and version.stdout.decode('utf-8').strip() == expected_version, 'Build the current helper before running this test'
        with tempfile.TemporaryDirectory(prefix='case-', dir=OUT) as temporary:
            temp = Path(temporary)
            project = temp / '项目 & space'
            source_dir = project / 'src'; source_dir.mkdir(parents=True)
            include = project / '中文 头文件 & include'; include.mkdir()
            second = project / 'second include'; second.mkdir()
            source = source_dir / '配置.c'
            prefix = "$ErrorActionPreference='Stop'; [void][Reflection.Assembly]::LoadFrom(" + quote(HELPER) + "); $source=" + quote(source) + "; $include=" + quote(include) + "; $second=" + quote(second) + "; "
            script = r'''
if (![VSCurrentFile.CompilerOptions]) {throw 'CompilerOptions module missing; rebuild current helper'}
$lines=[VSCurrentFile.CompilerOptions]::ParseLines("  alpha  `r`n`r`n beta`n  gamma `n")
if ($lines.Count -ne 3 -or ($lines -join '|') -ne 'alpha|beta|gamma') {throw 'Line parsing changed values'}
if ([VSCurrentFile.CompilerOptions]::ParseLines($null).Length -ne 0) {throw 'Empty line parser failed'}
$drive=[IO.Path]::GetPathRoot($source)
$includes=[string[]]@('../中文 头文件 & include',$include,$include.ToUpperInvariant(),$second,$drive,($drive+'.'))
$definitions=[string[]]@('FLAG','VALUE=1','TEXT="hello world"','EMPTY=','VALUE=1','Value=1','VALUE=2','TRAIL=  keep spaces  ')
$options=[VSCurrentFile.CompilerOptions]::Resolve($source,$includes,$definitions)
if ($options.IncludeDirectories.Length -ne 3 -or $options.IncludeDirectories[0] -ne $include -or $options.IncludeDirectories[1] -ne $second -or $options.IncludeDirectories[2] -cne $drive) {throw 'Relative/case/root include normalization failed'}
if ($options.Definitions.Length -ne 7 -or ($options.Definitions -join '|') -cne 'FLAG|VALUE=1|TEXT="hello world"|EMPTY=|Value=1|VALUE=2|TRAIL=  keep spaces  ') {throw 'Definition values or exact deduplication changed'}
foreach ($bad in @('9BAD=1','A-B=1','A B=1','中文=1','=empty','/DARG',"GOOD=1`nOTHER=2",('NUL='+[char]0))) {
    $failed=$false
    try {[void][VSCurrentFile.CompilerOptions]::Resolve($source,[string[]]@(),[string[]]@($bad))} catch {
        $actual=$_.Exception; while ($actual.InnerException) {$actual=$actual.InnerException}
        if ($actual -isnot [VSCurrentFile.SettingsValidationException] -or $actual.Field -ne 'PreprocessorDefinitions') {throw 'Wrong macro error field'}
        $failed=$true
    }
    if (!$failed) {throw 'Invalid macro accepted'}
}
foreach ($bad in @('../missing',"first`nsecond",('dir'+[char]0),'C:relative','/Iraw')) {
    $failed=$false
    try {[void][VSCurrentFile.CompilerOptions]::Resolve($source,[string[]]@($bad),[string[]]@())} catch {
        $actual=$_.Exception; while ($actual.InnerException) {$actual=$actual.InnerException}
        if ($actual -isnot [VSCurrentFile.SettingsValidationException] -or $actual.Field -ne 'IncludeDirectories') {throw 'Wrong include error field'}
        $failed=$true
    }
    if (!$failed) {throw 'Invalid or missing include accepted'}
}
foreach ($bad in @(('A'+[char]0),"A`rB")) {
    $failed=$false; try {[void][VSCurrentFile.CompilerOptions]::ParseLines($bad)} catch {$failed=$true}
    if (!$failed) {throw 'Invalid multiline input accepted'}
}
'''
            probe = execute([PS, '-NoProfile', '-NonInteractive', '-Command', prefix + script], timeout=20)
            assert probe.returncode == 0, probe.stderr.decode('utf-8', errors='replace')
            record('built module parses CRLF/LF; resolves relative/Unicode/space/root paths; deduplicates with preserved order and macro values')
            record('built module rejects invalid macro names, NUL, embedded line breaks and missing include directories with field errors')

            vswhere = Path(os.environ['ProgramFiles(x86)']) / 'Microsoft Visual Studio/Installer/vswhere.exe'
            discovery = execute([vswhere, '-latest', '-products', '*', '-version', '[18.0,19.0)', '-property', 'installationPath'], timeout=10)
            vs = discovery.stdout.decode('utf-8').strip()
            assert discovery.returncode == 0 and vs, 'Visual Studio 2026 with MSVC is required'
            state = temp / 'isolated state'

            def build(extra=(), success=True):
                result = state / 'Requests' / (os.urandom(8).hex() + '.json')
                process = execute([HELPER, 'build', '--source', source, '--configuration', 'Debug', '--vs', vs,
                                   '--result', result, '--state', state, *extra], cwd=temp, timeout=90)
                assert result.exists(), 'Helper must report a structured build result'
                data = json.loads(result.read_text('utf-8-sig'))
                assert (process.returncode == 0) == success and data['success'] == success, process.stdout.decode('utf-8', errors='replace')
                if not success:
                    assert not data.get('executable'), 'Failed build exposed an executable'
                return data

            (include / 'marker.h').write_text('#define HEADER_VALUE 42\n', encoding='utf-8')
            (second / 'marker.h').write_text('#define HEADER_VALUE 99\n', encoding='utf-8')
            source.write_text(r'''#include <stdio.h>
#include <marker.h>
#define STRINGIFY_VALUE(x) #x
#define STRINGIFY(x) STRINGIFY_VALUE(x)
int main(void){printf("%d|%d|%s|%s|%s|%d|%d|%d",HEADER_VALUE,COUNT,TEXT,STRINGIFY(EMPTY),STRINGIFY(SWITCH),Case,CASE,FLAG);return 0;}
''', encoding='utf-8')
            options = ['--include', '../中文 头文件 & include', '--include', str(include),
                       '--include', str(include).upper(), '--include', '../second include']
            for value in ['FLAG', 'COUNT=37', 'TEXT="中文 hello & space"', 'EMPTY=', 'SWITCH', 'Case=5', 'CASE=6', 'COUNT=37']:
                options.extend(['--define', value])
            built = build(options)
            output = execute([built['executable']], cwd=built['workingDirectory'], timeout=5)
            assert output.returncode == 0 and output.stdout.decode('utf-8').strip() == '42|37|中文 hello & space||1|5|6|1', 'Structured options did not reach real MSVC unchanged'
            record('real MSVC accepts repeated include/define flags, source-relative Unicode directories, first-header priority and numeric/string/empty/case-sensitive macros')

            old_executable = Path(built['executable'])
            old_hash = hashlib.sha256(old_executable.read_bytes()).hexdigest()
            for invalid in (['--define', '9BAD=1'], ['--define', 'A-B=1'], ['--define', 'A=1\nEXTRA=2'],
                            ['--include', '../missing'], ['--include', '../中文 头文件 & include\n../second include']):
                build([*options, *invalid], success=False)
                assert old_executable.exists() and hashlib.sha256(old_executable.read_bytes()).hexdigest() == old_hash, 'Failed request changed the previous successful artifact'
            record('invalid macros and missing/embedded-newline directories fail without handing off or modifying an old executable')
    except Exception:
        report.write_text(json.dumps({'success': False, 'passed': passed}, ensure_ascii=False, indent=2), encoding='utf-8')
        raise
    report.write_text(json.dumps({'success': True, 'passed': passed}, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    print(f'{len(passed)} compiler-option integration groups passed.', flush=True)


if __name__ == '__main__':
    main()
