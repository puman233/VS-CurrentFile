param([Parameter(Mandatory=$true)][string]$AssemblyPath)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

# Validate command identity and placements before checking the compiled resource.
[xml]$table = Get-Content -LiteralPath (Join-Path $root 'extension/Commands.vsct') -Raw -Encoding UTF8
$ns = New-Object Xml.XmlNamespaceManager($table.NameTable)
$ns.AddNamespace('v', 'http://schemas.microsoft.com/VisualStudio/2005-10-18/CommandTable')
$commands = @($table.SelectNodes('/v:CommandTable/v:Symbols/v:GuidSymbol', $ns) | Where-Object {
    $_.GetAttribute('value').Trim('{}') -ieq 'd9487cc5-8f34-4b13-af4e-4d17fdf9c981'
})
if ($commands.Count -ne 1) { throw 'The stable command GUID is missing or duplicated.' }
$commandGuid = $commands[0].GetAttribute('name')
$ids = @{}
foreach ($symbol in $commands[0].SelectNodes('v:IDSymbol', $ns)) {
    $name = $symbol.GetAttribute('name')
    $value = $symbol.GetAttribute('value')
    if ($ids.ContainsKey($name)) { throw 'Duplicate command symbol.' }
    $ids[$name] = if ($value.StartsWith('0x', [StringComparison]::OrdinalIgnoreCase)) {
        [Convert]::ToInt32($value.Substring(2), 16)
    } else { [Convert]::ToInt32($value, 10) }
}
function Has-Identity($node, [int]$id) {
    return $node.GetAttribute('guid') -ceq $commandGuid -and $ids.ContainsKey($node.GetAttribute('id')) -and $ids[$node.GetAttribute('id')] -eq $id
}
$toolsGroups = @($table.SelectNodes('/v:CommandTable/v:Commands/v:Groups/v:Group', $ns) | Where-Object { Has-Identity $_ 0x1020 })
if ($toolsGroups.Count -ne 1) { throw 'The existing Tools group is missing or duplicated.' }
$toolsParent = $toolsGroups[0].SelectSingleNode('v:Parent', $ns)
if (!$toolsParent -or $toolsParent.GetAttribute('guid') -cne 'guidSHLMainMenu' -or $toolsParent.GetAttribute('id') -cne 'IDM_VS_MENU_TOOLS') {
    throw 'The command group must remain under the Tools menu.'
}
$toolbars = @($table.SelectNodes('/v:CommandTable/v:Commands/v:Menus/v:Menu', $ns) | Where-Object { Has-Identity $_ 0x1030 })
if ($toolbars.Count -ne 1 -or $toolbars[0].GetAttribute('type') -cne 'Toolbar') { throw 'The Current File toolbar identity or type is incorrect.' }
$toolbarGroups = @($table.SelectNodes('/v:CommandTable/v:Commands/v:Groups/v:Group', $ns) | Where-Object { Has-Identity $_ 0x1031 })
if ($toolbarGroups.Count -ne 1) { throw 'The toolbar group is missing or duplicated.' }
$toolbarParent = $toolbarGroups[0].SelectSingleNode('v:Parent', $ns)
if (!$toolbarParent -or !(Has-Identity $toolbarParent 0x1030)) { throw 'The toolbar group must belong to the Current File toolbar.' }

foreach ($expected in @(
    @{ Id = 0x0100; Name = 'VSCurrentFile.ToggleMode'; Toolbar = $false },
    @{ Id = 0x0101; Name = 'VSCurrentFile.Settings'; Toolbar = $false },
    @{ Id = 0x0102; Name = 'VSCurrentFile.Doctor'; Toolbar = $false },
    @{ Id = 0x0110; Name = 'VSCurrentFile.DebugCurrentFile'; Toolbar = $true },
    @{ Id = 0x0111; Name = 'VSCurrentFile.RunCurrentFile'; Toolbar = $true }
)) {
    $buttons = @($table.SelectNodes('/v:CommandTable/v:Commands/v:Buttons/v:Button', $ns) | Where-Object { Has-Identity $_ $expected.Id })
    if ($buttons.Count -ne 1) { throw ('Missing or duplicate command: ' + $expected.Name) }
    $commandName = $buttons[0].SelectSingleNode('v:Strings/v:CommandName', $ns)
    if (!$commandName -or $commandName.InnerText -cne $expected.Name) { throw ('Incorrect canonical command name: ' + $expected.Name) }
    $parents = @($buttons[0].SelectNodes('v:Parent', $ns))
    foreach ($placement in $table.SelectNodes('/v:CommandTable/v:CommandPlacements/v:CommandPlacement', $ns)) {
        if (Has-Identity $placement $expected.Id) { $parents += @($placement.SelectNodes('v:Parent', $ns)) }
    }
    if (@($parents | Where-Object { Has-Identity $_ 0x1020 }).Count -eq 0) { throw ('Command is missing from Tools: ' + $expected.Name) }
    if ($expected.Toolbar -and @($parents | Where-Object { Has-Identity $_ 0x1031 }).Count -eq 0) { throw ('Command is missing from the toolbar: ' + $expected.Name) }
}
if ($table.SelectNodes('//v:KeyBinding', $ns).Count -ne 0) { throw 'Current File commands must not introduce keyboard bindings.' }
$packageSource = Get-Content -LiteralPath (Join-Path $root 'extension/CurrentFilePackage.cs') -Raw -Encoding UTF8
if ([regex]::Matches($packageSource, '\[ProvideMenuResource\(\s*"Menus\.ctmenu"\s*,\s*5\s*\)\]').Count -ne 1) { throw 'ProvideMenuResource must register Menus.ctmenu version 5.' }
$pkgdef = Get-Content -LiteralPath (Join-Path $root 'extension/CLearn.CurrentFile.pkgdef') -Raw -Encoding UTF8
$menuRegistration = '(?m)^"\{a36efc52-bacd-4bd5-adc2-68a95dd5e0aa\}"\s*=\s*",\s*Menus\.ctmenu,\s*5"\s*$'
if ([regex]::Matches($pkgdef, $menuRegistration).Count -ne 1) { throw 'pkgdef must register Menus.ctmenu version 5.' }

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
Write-Output 'Toolbar and Tools command identities, placements, registration version, and managed menu resource verified.'
