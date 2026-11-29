# Private debugging payload. Never publish or install this into a daily-use VS instance.
param([string]$VisualStudioRoot)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$tools = Join-Path $root 'out\tooling\vssdk-buildtools'
if (!(Test-Path -LiteralPath (Join-Path $tools 'tools\VSSDK\bin\VsixUtil.exe')) -or !(Test-Path -LiteralPath (Join-Path $root 'out\extension\Menus.resources'))) {
    throw 'Run scripts/Build.ps1 first to prepare tooling and menu resources.'
}
if (!$VisualStudioRoot) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $VisualStudioRoot = & $vswhere -latest -products * -version '[18.0,19.0)' -property installationPath
}
if (!$VisualStudioRoot) { throw 'Visual Studio 2026 not found.' }
$msbuild = Join-Path $VisualStudioRoot 'MSBuild\Current\Bin\amd64\MSBuild.exe'
$payload = Join-Path $root 'out\debug\extension\'
& $msbuild (Join-Path $root 'extension\CLearn.CurrentFile.csproj') /nologo /verbosity:minimal /p:Configuration=Debug "/p:VsRoot=$VisualStudioRoot"
if ($LASTEXITCODE -ne 0) { throw 'Debug compilation failed.' }
& $msbuild (Join-Path $root 'extension\Package-Extension.proj') /nologo /verbosity:minimal "/p:BuildTools=$tools" "/p:PayloadDirectory=$payload" /p:IncludeDebugSymbols=true
if ($LASTEXITCODE -ne 0) { throw 'Debug file manifest generation failed.' }
$vsix = Join-Path $root 'out\debug\CLearn.CurrentFile.Debug.vsix'
& (Join-Path $tools 'tools\VSSDK\bin\VsixUtil.exe') package -outputPath $vsix `
    -sourceManifest (Join-Path $root 'extension\source.extension.vsixmanifest') `
    -files (Join-Path $payload 'files.json') -is64BitBuild -setupProductArch amd64 `
    -targetSdkVersion 18.12.1606 -vsixSchemaPath (Join-Path $tools 'tools\VSSDK\schemas')
if ($LASTEXITCODE -ne 0) { throw 'Debug VSIX packaging failed.' }
Write-Output "PRIVATE debug VSIX: $vsix"
Write-Output 'Contains local debug symbols. Do not publish; use Start-GuiTest.ps1 or a separate test account/VM.'
