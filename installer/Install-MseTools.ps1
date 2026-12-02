<#
.SYNOPSIS
  Installs the "MSE Civil 3D Tools" plugin for the current user.

.DESCRIPTION
  Copies the MSE_Civil3D_Tools.bundle folder to %APPDATA%\Autodesk\ApplicationPlugins.
  No administrator rights needed. Civil 3D picks the bundle up on its next start
  (NETLOAD is not required) and shows the "MSE Wall" ribbon tab.
  Also works for updating: the previous version is replaced.
#>
[CmdletBinding()]
param(
    [string]$Source
)

$ErrorActionPreference = 'Stop'

# Журнал установки - чтобы было видно, где искали бандл и на чём остановились.
$logPath = Join-Path $env:TEMP 'MSE_Install.log'
try { Stop-Transcript | Out-Null } catch { }
Start-Transcript -Path $logPath -Force | Out-Null
trap {
    Write-Host ''
    Write-Host "INSTALL FAILED: $($_.Exception.Message)" -ForegroundColor Red
    Write-Host "Log: $logPath"
    try { Stop-Transcript | Out-Null } catch { }
    break
}

# Где искать бандл: рядом со скриптом (распакованный архив), а при запуске из папки
# installer репозитория — в ..\dist (туда его кладёт Build-Bundle.ps1). Кроме того -
# на два уровня вглубь: «Извлечь все» в Проводнике кладёт архив в папку с его именем,
# и пользователь нередко оказывается уровнем выше.
$looked = @()
if (-not $Source) {
    $candidates = @(
        (Join-Path $PSScriptRoot 'MSE_Civil3D_Tools.bundle'),
        (Join-Path $PSScriptRoot '..\dist\MSE_Civil3D_Tools.bundle'))
    $candidates += @(Get-ChildItem $PSScriptRoot -Directory -Recurse -Depth 2 -Filter 'MSE_Civil3D_Tools.bundle' -ErrorAction SilentlyContinue |
        ForEach-Object FullName)
    foreach ($candidate in $candidates) {
        $looked += $candidate
        if (Test-Path (Join-Path $candidate 'PackageContents.xml')) { $Source = (Resolve-Path $candidate).Path; break }
    }
}

if (-not $Source -or -not (Test-Path (Join-Path $Source 'PackageContents.xml'))) {
    Write-Host ''
    Write-Host 'ERROR: the MSE_Civil3D_Tools.bundle folder was not found.' -ForegroundColor Red
    Write-Host 'If you downloaded an archive, extract it COMPLETELY first (right-click -> "Extract All")'
    Write-Host 'and run Install.cmd from the extracted folder, not from the archive window.'
    Write-Host 'If you work from the sources, build the package first: installer\Build-Bundle.cmd.'
    Write-Host ''
    Write-Host 'Looked for PackageContents.xml in:'
    foreach ($l in $looked) { Write-Host "  $l  (folder exists: $(Test-Path $l))" }
    if ($Source) { Write-Host "  $Source  (given as -Source)" }
    Write-Host "Contents of $PSScriptRoot :"
    Get-ChildItem $PSScriptRoot | ForEach-Object { Write-Host "  $($_.Name)" }
    throw 'bundle not found'
}

Write-Host "Source: $Source"

$running = Get-Process acad -ErrorAction SilentlyContinue
if ($running) {
    Write-Warning 'Civil 3D is running. Close it: the assembly cannot be replaced while it is loaded.'
    $answer = Read-Host 'Closed it? Continue the installation (Y/N)'
    if ($answer -notmatch '^[Yy]') { return }
}

$plugins = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins'
$dest = Join-Path $plugins 'MSE_Civil3D_Tools.bundle'

New-Item -ItemType Directory -Force $plugins | Out-Null

# До 28 ноября 2026 пакет назывался RW_Civil3D_Tools. Оставленный рядом, он загрузился бы
# вместе с новым, и каждая команда оказалась бы определена дважды — старый убираем.
$legacy = Join-Path $plugins 'RW_Civil3D_Tools.bundle'
if (Test-Path $legacy) {
    Remove-Item $legacy -Recurse -Force
    Write-Host 'Removed the old RW_Civil3D_Tools package (replaced by MSE_Civil3D_Tools).'
}

if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
Copy-Item $Source $dest -Recurse

# Файлы, скачанные из сети, помечены Windows как «из интернета» — снимаем метку,
# иначе .NET может отказаться загружать сборку.
Get-ChildItem $dest -Recurse -File | Unblock-File -ErrorAction SilentlyContinue

Write-Host ''
Write-Host 'Plugin installed:' -ForegroundColor Green
Write-Host "  $dest"
Write-Host ''
Write-Host 'Start Civil 3D - the "MSE Wall" ribbon tab will appear.'
Write-Host 'If the tab is missing, type MSE_RIBBON on the command line.'
Stop-Transcript | Out-Null
