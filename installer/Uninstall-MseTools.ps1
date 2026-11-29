<#
.SYNOPSIS
  Removes the "MSE Civil 3D Tools" plugin for the current user.
#>
$ErrorActionPreference = 'Stop'

$dest = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins\MSE_Civil3D_Tools.bundle'

if (-not (Test-Path $dest)) {
    Write-Host 'The plugin is not installed - nothing to remove.'
    return
}

if (Get-Process acad -ErrorAction SilentlyContinue) {
    Write-Warning 'Civil 3D is running. Close it and try again: the assembly cannot be deleted while it is loaded.'
    return
}

Remove-Item $dest -Recurse -Force
Write-Host 'Plugin removed.' -ForegroundColor Green
Write-Host 'Data in drawings (markers, links, facing) is left in place: without the plugin it is simply not processed.'
Write-Host 'User log and settings: %APPDATA%\MSE (delete manually if you wish).'
