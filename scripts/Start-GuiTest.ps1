# Prepare a separate VS hive and process-local Debug state. Does not replace daily extensions.
param([switch]$PrepareOnly)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$qa = Join-Path $root 'out\gui-test'
$sessionFile = Join-Path $qa 'session.json'
$package = Join-Path $root 'out\debug\CLearn.CurrentFile.Debug.vsix'
if (!(Test-Path -LiteralPath $package)) { throw 'Run Build.ps1 and Build-Debug.ps1 first.' }
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$instance = @(& $vswhere -latest -products * -version '[18.0,19.0)' -format json | ConvertFrom-Json)[0]
$vs = $instance.installationPath
[IO.Directory]::CreateDirectory($qa) | Out-Null
if (Test-Path -LiteralPath $sessionFile) {
    $session = Get-Content -LiteralPath $sessionFile -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($session.owner -ne 'VSCurrentFile.GuiTest' -or $session.suffix -notmatch '^CurrentFileQA[0-9a-f]+$') { throw 'Unrecognized test session; refusing to target a VS hive.' }
    if ($session.instance -ne $instance.instanceId -or $session.state -ne (Join-Path $qa 'state')) { throw 'Test session belongs to a different VS instance or checkout.' }
} else {
    $suffix = 'CurrentFileQA' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
    & (Join-Path $vs 'VSSDK\VisualStudioIntegration\Tools\Bin\CreateExpInstance.exe') /Create "/VSInstance=18.0_$($instance.instanceId)" "/RootSuffix=$suffix"
    if ($LASTEXITCODE -ne 0) { throw 'Could not create isolated VS hive.' }
    $session = [pscustomobject]@{ owner='VSCurrentFile.GuiTest'; suffix=$suffix; instance=$instance.instanceId; state=(Join-Path $qa 'state'); processId=0 }
    $session | ConvertTo-Json | Set-Content -LiteralPath $sessionFile -Encoding UTF8
}
if ($session.processId -and (Get-Process -Id $session.processId -ErrorAction SilentlyContinue)) { throw 'The recorded QA VS is already running; close it before preparing or launching again.' }
$hash = (Get-FileHash -LiteralPath $package -Algorithm SHA256).Hash
$installed = $session.PSObject.Properties['packageHash']
if (!$installed -or $installed.Value -ne $hash) {
    $installer = Join-Path $vs 'Common7\IDE\VSIXInstaller.exe'
    # Uninstall only our extension in the recorded QA hive, allowing same-version rebuilds.
    $extensionRoot = Join-Path $env:LOCALAPPDATA ('Microsoft\VisualStudio\18.0_' + $instance.instanceId + $session.suffix + '\Extensions')
    $existing = @(Get-ChildItem -LiteralPath $extensionRoot -Filter extension.vsixmanifest -Recurse -File -ErrorAction SilentlyContinue | Where-Object {
        (Get-Content -LiteralPath $_.FullName -Raw) -match 'Id="CLearn\.CurrentFile\.a36efc52-bacd-4bd5-adc2-68a95dd5e0aa"'
    })
    if ($existing.Count -gt 0) {
        $remove = Start-Process -FilePath $installer -ArgumentList @('/quiet', ('/rootSuffix:' + $session.suffix), ('/instanceIds:' + $instance.instanceId), '/uninstall:CLearn.CurrentFile.a36efc52-bacd-4bd5-adc2-68a95dd5e0aa') -WindowStyle Hidden -PassThru
        if (!$remove.WaitForExit(120000)) { throw 'QA uninstall is still running; no new installation was attempted.' }
        if ($remove.ExitCode -ne 0) { throw ('QA uninstall failed: ' + $remove.ExitCode) }
    }
    $start = New-Object Diagnostics.ProcessStartInfo
    $start.FileName = $installer
    $start.Arguments = '/quiet /rootSuffix:' + $session.suffix + ' /instanceIds:' + $instance.instanceId + ' /logFile:"' + (Join-Path $qa 'install.log') + '" "' + $package + '"'
    $start.UseShellExecute = $false; $start.CreateNoWindow = $true; $start.WindowStyle = 'Hidden'
    $install = [Diagnostics.Process]::Start($start)
    if (!$install.WaitForExit(120000)) { throw 'Installer is still running; inspect the isolated install log.' }
    if ($install.ExitCode -ne 0) { throw ('Isolated install failed: ' + $install.ExitCode) }
    $session | Add-Member -NotePropertyName packageHash -NotePropertyValue $hash -Force
    $session | ConvertTo-Json | Set-Content -LiteralPath $sessionFile -Encoding UTF8
}
# Refresh registration before launch; VSIX installation alone may leave a fresh hive's menu cache stale.
$refresh = New-Object Diagnostics.ProcessStartInfo
$refresh.FileName = Join-Path $vs 'Common7\IDE\devenv.exe'
$refresh.Arguments = '/RootSuffix ' + $session.suffix + ' /UpdateConfiguration /Log "' + (Join-Path $qa 'registration.xml') + '"'
$refresh.UseShellExecute = $false; $refresh.CreateNoWindow = $true; $refresh.WindowStyle = 'Hidden'
$refresh.EnvironmentVariables['VS_CURRENT_FILE_TEST_STATE'] = $session.state
$registration = [Diagnostics.Process]::Start($refresh)
if (!$registration.WaitForExit(120000)) { throw 'QA registration is still running; wait for it to exit before launching.' }
if ($registration.ExitCode -ne 0) { throw ('QA registration failed: ' + $registration.ExitCode) }
if (!$PrepareOnly) {
    $start = New-Object Diagnostics.ProcessStartInfo
    $start.FileName = Join-Path $vs 'Common7\IDE\devenv.exe'
    $start.Arguments = '/RootSuffix ' + $session.suffix + ' /Log "' + (Join-Path $qa 'ActivityLog.xml') + '"'
    $start.UseShellExecute = $false
    $start.EnvironmentVariables['VS_CURRENT_FILE_TEST_STATE'] = $session.state
    $process = [Diagnostics.Process]::Start($start)
    $session.processId = $process.Id
    $session | ConvertTo-Json | Set-Content -LiteralPath $sessionFile -Encoding UTF8
    Write-Output ('QA Visual Studio started: ' + $process.Id)
}
