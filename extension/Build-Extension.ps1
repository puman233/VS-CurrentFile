# Compatibility entry point; standalone build logic lives in scripts/Build.ps1.
param([string]$VisualStudioRoot, [string]$BuildToolsPackage)
& (Join-Path $PSScriptRoot '..\scripts\Build.ps1') @PSBoundParameters
if ($LASTEXITCODE) { exit $LASTEXITCODE }