param([Parameter(Mandatory=$true)][string]$Root,
      [Parameter(Mandatory=$true)][string]$Manifest)
$ErrorActionPreference = 'Stop'
$launchPath = Join-Path $Root '.vs\launch.vs.json'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$rows = Import-Csv -LiteralPath $Manifest -Delimiter "`t" -Encoding UTF8
$doc = [ordered]@{ version = '0.2.1'; configurations = @() }
if (Test-Path -LiteralPath $launchPath) {
    # Preserve existing settings and non-generated configurations. Invalid JSON fails safely.
    $old = Get-Content -LiteralPath $launchPath -Raw -Encoding UTF8 | ConvertFrom-Json
    foreach ($property in $old.PSObject.Properties) { $doc[$property.Name] = $property.Value }
}
$preserved = @($doc.configurations | Where-Object { $_ -and $_.name -notlike '[[]C_Learn[]] *' })
$generated = @($rows | ForEach-Object {
    $relativeDir = Split-Path -Path $_.source -Parent
    [ordered]@{
        type = 'default'
        project = 'CMakeLists.txt'
        projectTarget = "$($_.target).exe (bin\$($_.target).exe)"
        name = "[C_Learn] $($_.source)"
        currentDir = ('${workspaceRoot}\' + $relativeDir.Replace('/', '\'))
        debugType = 'native'
    }
})
$doc.configurations = @($preserved) + @($generated)
[System.IO.Directory]::CreateDirectory((Split-Path -Path $launchPath -Parent)) | Out-Null
$content = ($doc | ConvertTo-Json -Depth 30) + "`n"
if (!(Test-Path -LiteralPath $launchPath) -or [System.IO.File]::ReadAllText($launchPath) -ne $content) {
    [System.IO.File]::WriteAllText($launchPath, $content, $utf8)
}
