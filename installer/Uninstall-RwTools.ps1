<#
.SYNOPSIS
  Удаляет плагин «RW Civil 3D Tools» для текущего пользователя.
#>
$ErrorActionPreference = 'Stop'

$dest = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins\RW_Civil3D_Tools.bundle'

if (-not (Test-Path $dest)) {
    Write-Host 'Плагин не установлен — удалять нечего.'
    return
}

if (Get-Process acad -ErrorAction SilentlyContinue) {
    Write-Warning 'Civil 3D сейчас запущен. Закройте его и повторите: пока он держит сборку, удалить её нельзя.'
    return
}

Remove-Item $dest -Recurse -Force
Write-Host 'Плагин удалён.' -ForegroundColor Green
Write-Host 'Данные в чертежах (маркеры, связи, облицовка) остались: без плагина они просто не обрабатываются.'
Write-Host 'Журнал и настройки пользователя: %APPDATA%\RW (при желании удалите вручную).'
