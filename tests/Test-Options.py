"""Exercise real OptionsControl bindings, command eligibility and ErrorTask projection without a visible window or VS instance."""
from pathlib import Path
import json
import os
import subprocess

CREATE_NO_WINDOW = getattr(subprocess, "CREATE_NO_WINDOW", 0)
import tempfile

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'out/options-tests'


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    report = OUT / 'results.json'
    report.write_text(json.dumps({'success': False, 'scope': 'nonvisual binding, command eligibility, menu registration and diagnostic projection'}), encoding='utf-8')
    vswhere = Path(os.environ['ProgramFiles(x86)']) / 'Microsoft Visual Studio/Installer/vswhere.exe'
    vs = Path(subprocess.check_output([str(vswhere), '-latest', '-products', '*', '-version', '[18.0,19.0)',
                                       '-property', 'installationPath'], encoding='utf-8', creationflags=CREATE_NO_WINDOW).strip())
    compiler = vs / 'MSBuild/Current/Bin/Roslyn/csc.exe'
    extension = ROOT / 'out/extension/CLearn.CurrentFile.dll'
    helper = ROOT / 'out/extension/VSCurrentFile.Build.exe'
    assert compiler.is_file() and extension.is_file() and helper.is_file(), 'Build the extension before this test.'
    with tempfile.TemporaryDirectory(prefix='case-', dir=OUT) as temporary:
        temp = Path(temporary)
        fixture = temp / 'OptionsBindingFixture.exe'
        compile_result = subprocess.run([str(compiler), '/nologo', '/target:exe', '/platform:x64', '/out:' + str(fixture),
                                         '/reference:' + str(helper), '/reference:System.Windows.Forms.dll',
                                         '/reference:System.Drawing.dll', str(ROOT / 'tests/fixtures/OptionsBindingFixture.cs')],
                                        capture_output=True, text=True, timeout=60, creationflags=CREATE_NO_WINDOW)
        assert compile_result.returncode == 0, compile_result.stdout + compile_result.stderr
        # The runtime is resolved from the extension folder before entering typed test methods.
        import shutil
        shutil.copy2(helper, temp / helper.name)
        result = subprocess.run([str(fixture), str(vs), str(extension), str(temp / 'isolated-state')],
                                capture_output=True, text=True, timeout=60, creationflags=CREATE_NO_WINDOW)
        assert result.returncode == 0, result.stdout + result.stderr
        print(result.stdout.strip(), flush=True)
    report.write_text(json.dumps({'success': True, 'scope': 'nonvisual binding, command eligibility, menu registration and diagnostic projection',
                                  'visualOrClickAcceptance': False}, indent=2) + '\n', encoding='utf-8')


if __name__ == '__main__':
    main()
