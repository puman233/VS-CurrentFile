param([string]$VisualStudioRoot, [string]$BuildToolsPackage)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (!$VisualStudioRoot) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (!(Test-Path -LiteralPath $vswhere)) { throw 'VS Installer/vswhere not found. Pass -VisualStudioRoot.' }
    $VisualStudioRoot = & $vswhere -latest -products * -version '[18.0,19.0)' -property installationPath
    if (!$VisualStudioRoot) { throw 'Visual Studio 2026 not found. Pass -VisualStudioRoot.' }
}
$VisualStudioRoot = [IO.Path]::GetFullPath($VisualStudioRoot).TrimEnd('\')
$msbuild = Join-Path $VisualStudioRoot 'MSBuild\Current\Bin\amd64\MSBuild.exe'
if (!(Test-Path -LiteralPath $msbuild)) { throw 'The selected VS instance has no x64 MSBuild.' }
$output = Join-Path $root 'out\extension'
$tools = Join-Path $root 'out\tooling\vssdk-buildtools'
$version = '18.12.1606'
if (!(Test-Path -LiteralPath (Join-Path $tools 'tools\VSSDK\bin\VsixUtil.exe'))) {
    $package = Join-Path $root 'out\tooling\vssdk-buildtools.nupkg'
    [IO.Directory]::CreateDirectory((Split-Path $package -Parent)) | Out-Null
    if ($BuildToolsPackage) {
        $inputPackage = [IO.Path]::GetFullPath($BuildToolsPackage)
        if (!(Test-Path -LiteralPath $inputPackage -PathType Leaf)) { throw 'BuildToolsPackage not found.' }
        if (![string]::Equals($inputPackage, $package, [StringComparison]::OrdinalIgnoreCase)) {
            Copy-Item -LiteralPath $inputPackage -Destination $package
        }
    } else {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest -UseBasicParsing -Uri "https://api.nuget.org/v3-flatcontainer/microsoft.vssdk.buildtools/$version/microsoft.vssdk.buildtools.$version.nupkg" -OutFile $package
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $extract = Join-Path (Split-Path $tools -Parent) ('extract-' + [guid]::NewGuid().ToString('N'))
    [IO.Compression.ZipFile]::ExtractToDirectory($package, $extract)
    if (!(Test-Path -LiteralPath (Join-Path $extract 'tools\VSSDK\bin\VsixUtil.exe'))) {
        throw 'The package does not contain the required VSIX packaging tool.'
    }
    if (Test-Path -LiteralPath $tools) { throw 'Incomplete tooling directory exists; remove only out/tooling/vssdk-buildtools and retry.' }
    Move-Item -LiteralPath $extract -Destination $tools
}
[IO.Directory]::CreateDirectory($output) | Out-Null
& (Join-Path $tools 'tools\VSSDK\bin\VSCT.exe') (Join-Path $root 'extension\Commands.vsct') (Join-Path $output 'Commands.cto') -nologo ('-I' + (Join-Path $tools 'tools\VSSDK\inc'))
if ($LASTEXITCODE -ne 0) { throw 'Menu command compilation failed.' }
# VS consumes a managed resource table containing the CTO as a byte[] named Menus.ctmenu.
$menuWriter = New-Object System.Resources.ResourceWriter((Join-Path $output 'Menus.resources'))
try { $menuWriter.AddResource('Menus.ctmenu', [byte[]][IO.File]::ReadAllBytes((Join-Path $output 'Commands.cto'))) }
finally { $menuWriter.Dispose() }
& $msbuild (Join-Path $root 'extension\CLearn.CurrentFile.csproj') /nologo /verbosity:minimal /p:Configuration=Release "/p:VsRoot=$VisualStudioRoot"
if ($LASTEXITCODE -ne 0) { throw 'Extension compilation failed.' }
& $msbuild (Join-Path $root 'extension\Package-Extension.proj') /nologo /verbosity:minimal "/p:BuildTools=$tools"
if ($LASTEXITCODE -ne 0) { throw 'VSIX file manifest generation failed.' }
$vsix = Join-Path $output 'CLearn.CurrentFile.vsix'
& (Join-Path $tools 'tools\VSSDK\bin\VsixUtil.exe') package -outputPath $vsix `
    -sourceManifest (Join-Path $root 'extension\source.extension.vsixmanifest') `
    -files (Join-Path $output 'files.json') -is64BitBuild -setupProductArch amd64 `
    -targetSdkVersion $version -vsixSchemaPath (Join-Path $tools 'tools\VSSDK\schemas')
if ($LASTEXITCODE -ne 0) { throw 'Official VSIX packaging validation failed.' }
# Release metadata and payload are checked separately by Test-Repository.py.
$sha256 = (Get-FileHash -LiteralPath $vsix -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText(($vsix + '.sha256'), ($sha256 + '  ' + [IO.Path]::GetFileName($vsix) + "`n"), (New-Object Text.UTF8Encoding($false)))
Write-Output "VSIX: $vsix"
Write-Output "SHA256: $sha256"
