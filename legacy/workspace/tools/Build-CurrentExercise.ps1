param(
    [Parameter(Mandatory=$true)][string]$WorkspaceRoot,
    [Parameter(Mandatory=$true)][string]$SourcePath,
    [ValidateSet('x64-debug','x64-release')][string]$Preset = 'x64-debug',
    [Parameter(Mandatory=$true)][string]$VisualStudioRoot,
    [Parameter(Mandatory=$true)][string]$ResultPath
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)
[Console]::OutputEncoding = $utf8
$OutputEncoding = $utf8
$buildLock = $null
$root = ''
$resultPathFull = $null
$exitCode = 1
$result = [ordered]@{ success = $false; source = $SourcePath; error = '' }
function Invoke-CMake([string[]]$Arguments) {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { & $script:cmake @Arguments 2>&1 | Out-Host; $code = $LASTEXITCODE }
    finally { $ErrorActionPreference = $previous }
    if ($code -ne 0) { throw "CMake failed (exit $code). No executable was started." }
}
try {
    $root = [IO.Path]::GetFullPath($WorkspaceRoot).TrimEnd('\', '/')
    $source = [IO.Path]::GetFullPath($SourcePath)
    $resultPathFull = [IO.Path]::GetFullPath($ResultPath)
    if (!$resultPathFull.StartsWith($root + '\out\', [StringComparison]::OrdinalIgnoreCase)) {
        throw 'ResultPath must be inside this workspace out directory.'
    }
    if (!(Test-Path -LiteralPath (Join-Path $root 'clearn.current-file.json'))) { throw 'Not a C_Learn current-file workspace.' }
    if (!$source.StartsWith($root + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Source is outside the workspace.' }
    if (![IO.File]::Exists($source)) { throw 'Save the source file before building.' }
    if ([IO.Path]::GetExtension($source) -notin '.c','.cpp') { throw 'Only .c and .cpp exercises can be launched.' }
    $item = Get-Item -LiteralPath $source
    while ($item.FullName -ne $root) {
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'Linked files/directories are not supported for current-file launching.' }
        $item = if ($item -is [IO.FileInfo]) { $item.Directory } else { $item.Parent }
        if ($null -eq $item) { throw 'Source directory could not be resolved.' }
    }
    $state = Join-Path $root 'out\current-file'
    [IO.Directory]::CreateDirectory($state) | Out-Null
    $buildLock = [IO.File]::Open((Join-Path $state 'build.lock'), [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
    $relative = $source.Substring($root.Length + 1).Replace('\','/')
    $vsRoot = [IO.Path]::GetFullPath($VisualStudioRoot).TrimEnd('\','/')
    $devCommand = Join-Path $vsRoot 'Common7\Tools\VsDevCmd.bat'
    if (!(Test-Path -LiteralPath $devCommand)) { throw 'Visual Studio C++ developer environment was not found.' }
    # Only the trusted VS installation path enters cmd.exe. User source paths are never shell code.
    $environmentCommand = 'call "' + $devCommand + '" -no_logo -arch=x64 -host_arch=x64 >nul && set'
    $environmentLines = & $env:ComSpec /d /c $environmentCommand
    if ($LASTEXITCODE -ne 0) { throw 'Unable to initialize the VS x64 compiler environment.' }
    foreach ($line in $environmentLines) {
        $separator = $line.IndexOf('=')
        if ($separator -gt 0) { [Environment]::SetEnvironmentVariable($line.Substring(0,$separator), $line.Substring($separator+1), 'Process') }
    }
    $cmakeBase = Join-Path $vsRoot 'Common7\IDE\CommonExtensions\Microsoft\CMake'
    $script:cmake = Join-Path $cmakeBase 'CMake\bin\cmake.exe'
    $ninja = Join-Path $cmakeBase 'Ninja\ninja.exe'
    if (!(Test-Path -LiteralPath $cmake) -or !(Test-Path -LiteralPath $ninja)) { throw 'Install the Visual Studio C++ CMake tools component.' }
    # A separate cache prevents external configure calls invalidating the IDE File API model.
    $build = Join-Path $state ('build\' + $Preset)
    Push-Location -LiteralPath $root
    try {
        Invoke-CMake @('--preset', $Preset, '-B', $build, ('-DCMAKE_MAKE_PROGRAM=' + $ninja), '-DCLEARN_GENERATE_LAUNCH_SETTINGS=OFF')
        $rows = @(Import-Csv -LiteralPath (Join-Path $build 'exercise-targets.tsv') -Delimiter "`t" -Encoding UTF8 |
            Where-Object { [string]::Equals($_.source, $relative, [StringComparison]::OrdinalIgnoreCase) })
        if ($rows.Count -ne 1) { throw 'This file has no independent target. Check the exercise exception list or source group.' }
        $target = $rows[0].target
        Write-Host ('[Build target] ' + $target)
        Invoke-CMake @('--build', $build, '--target', $target, '--parallel', '4')
        $executable = Join-Path $build ('bin\' + $target + '.exe')
        if (!(Test-Path -LiteralPath $executable)) { throw 'Build finished without the expected executable.' }
        if ([IO.File]::GetLastWriteTimeUtc($executable) -lt [IO.File]::GetLastWriteTimeUtc($source)) {
            throw 'Executable is older than the source. Launch refused; reconfigure the CMake cache.'
        }
        $result = [ordered]@{ success = $true; source = $source; target = $target; preset = $Preset;
            executable = $executable; workingDirectory = [IO.Path]::GetDirectoryName($source) }
        $exitCode = 0
    }
    finally { Pop-Location }
}
catch {
    $result['error'] = $_.Exception.Message
    Write-Host ('[C_Learn] ' + $_.Exception.Message)
}
finally {
    if ($null -ne $buildLock) { $buildLock.Dispose() }
    # Never overwrite an arbitrary path when parameter validation itself failed.
    if ($null -ne $resultPathFull -and $resultPathFull.StartsWith($root + '\out\', [StringComparison]::OrdinalIgnoreCase)) {
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($resultPathFull)) | Out-Null
        [IO.File]::WriteAllText($resultPathFull, (($result | ConvertTo-Json -Depth 8) + "`n"), $utf8)
    }
}
exit $exitCode
