param([Parameter(Mandatory=$true)][string]$AssemblyPath)
$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom([IO.Path]::GetFullPath($AssemblyPath))
$stream = $assembly.GetManifestResourceStream('_EmptyResource.resources')
if (!$stream) { throw 'VS managed resource table is missing.' }
$reader = New-Object System.Resources.ResourceReader($stream)
$found = $false
try {
    foreach ($entry in $reader) {
        if ($entry.Key -eq 'Menus.ctmenu' -and $entry.Value -is [byte[]] -and $entry.Value.Length -gt 0) { $found = $true }
    }
} finally { $reader.Dispose() }
if (!$found) { throw 'Menus.ctmenu is missing or is not a CTO byte array.' }
Write-Output 'Managed menu resource verified.'
