<#
.SYNOPSIS
  Устанавливает плагин «MSE Civil 3D Tools» для текущего пользователя.

.DESCRIPTION
  Копирует папку MSE_Civil3D_Tools.bundle в %APPDATA%\Autodesk\ApplicationPlugins.
  Права администратора не нужны. Civil 3D подхватывает бандл при следующем запуске
  (NETLOAD не требуется) и показывает вкладку ленты «MSE Стена».
  Работает и для обновления: прежняя версия заменяется.
#>
[CmdletBinding()]
param(
    [string]$Source
)

$ErrorActionPreference = 'Stop'

# Где искать бандл: рядом со скриптом (распакованный архив), а при запуске из папки
# installer репозитория — в ..\dist (туда его кладёт Build-Bundle.ps1).
if (-not $Source) {
    foreach ($candidate in @(
            (Join-Path $PSScriptRoot 'MSE_Civil3D_Tools.bundle'),
            (Join-Path $PSScriptRoot '..\dist\MSE_Civil3D_Tools.bundle'))) {
        if (Test-Path (Join-Path $candidate 'PackageContents.xml')) { $Source = (Resolve-Path $candidate).Path; break }
    }
}

if (-not $Source -or -not (Test-Path (Join-Path $Source 'PackageContents.xml'))) {
    Write-Host ''
    Write-Host 'ОШИБКА: не найдена папка MSE_Civil3D_Tools.bundle.' -ForegroundColor Red
    Write-Host 'Если вы скачали архив — сначала распакуйте его ЦЕЛИКОМ (правый щелчок -> «Извлечь всё»)'
    Write-Host 'и запускайте Install.cmd из распакованной папки, а не из окна архива.'
    Write-Host 'Если вы работаете из исходников — сначала соберите пакет: installer\Build-Bundle.ps1.'
    Write-Host ''
    Write-Host "Искали рядом со скриптом: $PSScriptRoot"
    throw 'бандл не найден'
}

Write-Host "Источник: $Source"

$running = Get-Process acad -ErrorAction SilentlyContinue
if ($running) {
    Write-Warning 'Civil 3D сейчас запущен. Закройте его: пока он держит сборку, заменить её нельзя.'
    $answer = Read-Host 'Закрыли? Продолжить установку (Y/N)'
    if ($answer -notmatch '^[YyДд]') { return }
}

$plugins = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins'
$dest = Join-Path $plugins 'MSE_Civil3D_Tools.bundle'

New-Item -ItemType Directory -Force $plugins | Out-Null

# До 28 ноября 2026 пакет назывался RW_Civil3D_Tools. Оставленный рядом, он загрузился бы
# вместе с новым, и каждая команда оказалась бы определена дважды — старый убираем.
$legacy = Join-Path $plugins 'RW_Civil3D_Tools.bundle'
if (Test-Path $legacy) {
    Remove-Item $legacy -Recurse -Force
    Write-Host 'Удалён прежний пакет RW_Civil3D_Tools (заменён на MSE_Civil3D_Tools).'
}

if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
Copy-Item $Source $dest -Recurse

# Файлы, скачанные из сети, помечены Windows как «из интернета» — снимаем метку,
# иначе .NET может отказаться загружать сборку.
Get-ChildItem $dest -Recurse -File | Unblock-File -ErrorAction SilentlyContinue

Write-Host ''
Write-Host 'Плагин установлен:' -ForegroundColor Green
Write-Host "  $dest"
Write-Host ''
Write-Host 'Запустите Civil 3D — появится вкладка ленты «MSE Стена».'
Write-Host 'Если вкладки нет, введите в командной строке MSE_RIBBON.'
