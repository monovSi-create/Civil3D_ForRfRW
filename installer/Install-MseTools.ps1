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

# --- элементы конструкции (подсборки) ----------------------------------------------------
# DLL одна на все языки (язык подписей она берёт у запущенной Civil 3D), каталог и палитра -
# свои для каждого языка: в папку rus идёт русский каталог, во все остальные - английский.
# Папка ReinforcementSoilRetainWalls та же, куда её клал импорт .pkt: чертежи хранят полный
# путь к DLL, и уже собранные коридоры должны найти её на прежнем месте.
$saRoot = Join-Path $dest 'Contents\Subassemblies'
$saFolder = 'ReinforcementSoilRetainWalls'
$saDllName = 'RfRW_elements_kit_v0.1.dll'
$saCatalogName = 'ReinforcementSoilRetainWalls.atc'
# Постоянный ID палитры: повторная установка обновляет её, а не плодит копии.
$paletteId = '{12956591-3F4F-4810-B8FA-10F61ED725BA}'
$paletteNames = @{ ru = 'Стены MSE'; en = 'MSE Walls' }

function Write-Utf8NoBom([string]$path, [string]$text) {
    [IO.File]::WriteAllText($path, $text, (New-Object Text.UTF8Encoding($false)))
}

# Палитра инструментов: те же инструменты, что в каталоге, но с полным путём к DLL (так их
# пишет сама Civil 3D), и строка о ней в AcTpCatalog.atc - без неё файл палитры не виден.
function Register-MsePalette([string]$toolPaletteDir, [string]$catalogPath, [string]$dllPath, [string]$lang) {
    $acTp = Join-Path $toolPaletteDir 'AcTpCatalog.atc'
    $catalogText = [IO.File]::ReadAllText($acTp, [Text.Encoding]::UTF8)
    $name = $paletteNames[$lang]

    $tools = New-Object Text.StringBuilder
    $catalog = [xml](Get-Content $catalogPath -Raw -Encoding UTF8)
    foreach ($tool in $catalog.Category.Tools.Tool) {
        $id = $tool.ItemID.idValue.ToUpperInvariant()
        $toolName = [Security.SecurityElement]::Escape($tool.Properties.ItemName)
        $tool.Data.SelectSingleNode('AeccDbSubassembly/DotNetClass').SetAttribute('Assembly', $dllPath)
        [void]$tools.Append("<Tool Revision=`"24.3.1`" option=`"0`"><ItemID idValue=`"$id`"/><Properties><ItemName>$toolName</ItemName><Images option=`"0`"/></Properties><Source/><ToolType>1</ToolType><StockToolRef idValue=`"{7F55AAC0-0256-48D7-BFA5-914702663FDE}`"/><Data>$($tool.Data.InnerXml)</Data></Tool>")
    }
    $escName = [Security.SecurityElement]::Escape($name)
    $palette = "<Palette FileRevision=`"24.3.0`" Revision=`"24.3.1`" option=`"0`"><ItemID idValue=`"$paletteId`"/><Properties><ItemName>$escName</ItemName><Images option=`"0`"/></Properties><Tools>$tools</Tools></Palette>"
    [xml]$palette | Out-Null

    # Палитра уже зарегистрирована (прошлая установка или созданная вручную с тем же ID) -
    # обновляем её файл по прежнему пути; нет - дописываем строку в каталог палитр.
    $entry = [regex]::Match($catalogText, '<Palette\b[^>]*><ItemID idValue="' + [regex]::Escape($paletteId) + '"/><Url href="([^"]+)"',
        [Text.RegularExpressions.RegexOptions]::IgnoreCase)
    if ($entry.Success) {
        $href = [Net.WebUtility]::HtmlDecode($entry.Groups[1].Value)
    }
    else {
        $href = "Palettes\$($name)_$($paletteId.Trim('{}')).atc"
        $line = "<Palette Revision=`"24.3.1`" option=`"0`"><ItemID idValue=`"$paletteId`"/><Url href=`"$([Security.SecurityElement]::Escape($href))`"/><Properties><ItemName>$escName</ItemName><Images option=`"0`"/></Properties></Palette>"
        $at = $catalogText.LastIndexOf('</Palettes>')
        if ($at -lt 0) { throw "no </Palettes> in $acTp" }
        $newText = $catalogText.Insert($at, $line)
        [xml]$newText | Out-Null
        $backup = "$acTp.mse-backup"
        if (-not (Test-Path $backup)) { Copy-Item $acTp $backup }
        Write-Utf8NoBom $acTp $newText
    }
    $palettePath = Join-Path $toolPaletteDir $href
    New-Item -ItemType Directory -Force (Split-Path $palettePath) | Out-Null
    Write-Utf8NoBom $palettePath $palette
    return $palettePath
}

$saInstalled = @()
if (Test-Path $saRoot) {
    foreach ($yearDir in @(Get-ChildItem $saRoot -Directory | Where-Object { $_.Name -match '^\d{4}$' })) {
        $year = $yearDir.Name
        $dataRoot = Join-Path $env:ProgramData "Autodesk\C3D $year"
        if (-not (Test-Path $dataRoot)) {
            Write-Host "Civil 3D $year not found ($dataRoot) - subassemblies for it skipped."
            continue
        }
        # Папки языков Civil 3D: enu, rus, deu... - в каждой свои стандартные подсборки.
        $langDirs = @(Get-ChildItem $dataRoot -Directory | Where-Object {
            $_.Name -match '^[a-z]{3}$' -and (Test-Path (Join-Path $_.FullName 'Subassemblies'))
        })
        foreach ($langDir in $langDirs) {
            $lang = if ($langDir.Name -eq 'rus') { 'ru' } else { 'en' }
            $target = Join-Path $langDir.FullName "Imported Tools\$saFolder"
            try {
                New-Item -ItemType Directory -Force $target | Out-Null
                Copy-Item (Join-Path $yearDir.FullName $saDllName) $target -Force
                Copy-Item (Join-Path $saRoot "Catalog\$lang\$saCatalogName") $target -Force
                Get-ChildItem $target -File | Unblock-File -ErrorAction SilentlyContinue
            }
            catch {
                Write-Warning "Subassemblies were not copied to $target : $($_.Exception.Message)"
                Write-Warning 'Close Civil 3D, or run Install.cmd as administrator if access is denied.'
                continue
            }
            $line = "  Civil 3D $year ($($langDir.Name)): $target"

            $tpDir = Join-Path $env:APPDATA "Autodesk\C3D $year\$($langDir.Name)\Support\ToolPalette"
            if (Test-Path (Join-Path $tpDir 'AcTpCatalog.atc')) {
                try {
                    [void](Register-MsePalette $tpDir (Join-Path $target $saCatalogName) (Join-Path $target $saDllName) $lang)
                    $line += "  + palette '$($paletteNames[$lang])'"
                }
                catch { Write-Warning "Palette for Civil 3D $year ($($langDir.Name)) not registered: $($_.Exception.Message)" }
            }
            else {
                $line += '  (no palette: start this Civil 3D language once, then run Install.cmd again)'
            }
            $saInstalled += $line
        }
    }
}

Write-Host ''
Write-Host 'Plugin installed:' -ForegroundColor Green
Write-Host "  $dest"
if ($saInstalled.Count -gt 0) {
    Write-Host ''
    Write-Host 'Subassemblies (one assembly; catalog and palette in the language of each Civil 3D):' -ForegroundColor Green
    foreach ($l in $saInstalled) { Write-Host $l }
}
Write-Host ''
Write-Host 'Start Civil 3D - the "MSE Wall" ribbon tab will appear.'
Write-Host 'If the tab is missing, type MSE_RIBBON on the command line.'
Stop-Transcript | Out-Null
