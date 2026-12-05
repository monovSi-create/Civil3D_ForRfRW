<#
.SYNOPSIS
  Builds the plugin installation package for Civil 3D 2024-2026.

.DESCRIPTION
  The result is the folder  dist\MSE_Civil3D_Tools.bundle  (Autodesk Application Package format,
  picked up by Civil 3D itself, no NETLOAD) and the archive  dist\MSE_Civil3D_Tools_v<version>.zip
  with the bundle and the install scripts.

  A SEPARATE assembly is built for each version:
    2024        -> .NET Framework 4.8  (проект Civil3D_commands\Civil3D_commands.csproj)
    2025, 2026  -> .NET 8              (проект Civil3D_commands.Net8\Civil3D_commands.Net8.csproj)
  It must be built against the Autodesk libraries of THAT version, so a version goes into the package
  only if its installation is found on this machine (or the path is given as a parameter).
  Versions that are not found are skipped with a warning; at least one is required.

.EXAMPLE
  .\Build-Bundle.ps1
  .\Build-Bundle.ps1 -Version 1.1.0 -AcadDir2025 'C:\Program Files\Autodesk\AutoCAD 2025'
#>
[CmdletBinding()]
param(
    [string]$Version = '1.0.0',
    [string]$Configuration = 'Release',
    [string]$AcadDir2024,
    [string]$AcadDir2025,
    [string]$AcadDir2026
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root 'dist'
$bundleName = 'MSE_Civil3D_Tools.bundle'
# Бандл собирается во временной папке и подменяет готовый dist\<bundle> только в самом конце,
# когда всё удалось. Раньше готовый бандл стирался первым делом, и любая ошибка дальше
# оставляла его без PackageContents.xml - установщик потом отвечал «bundle not found».
$work = Join-Path $dist '_build'
$bundle = Join-Path $work $bundleName
$finalBundle = Join-Path $dist $bundleName

# Журнал: окно, запущенное двойным щелчком, закрывается сразу после ошибки,
# и без журнала не узнать, на каком шаге упало. Последний шаг «== STEP» - место падения.
New-Item -ItemType Directory -Force $dist | Out-Null
$logPath = Join-Path $dist 'Build-Bundle.log'
try { Stop-Transcript | Out-Null } catch { }
Start-Transcript -Path $logPath -Force | Out-Null
$script:step = 'start'
function Step([string]$name) {
    $script:step = $name
    Write-Host ''
    Write-Host "== STEP: $name" -ForegroundColor Cyan
}
trap {
    Write-Host ''
    Write-Host "BUILD FAILED at step: $script:step" -ForegroundColor Red
    Write-Host "  $($_.Exception.Message)" -ForegroundColor Red
    Write-Host "  $($_.InvocationInfo.PositionMessage)"
    Write-Host "Full log: $logPath"
    try { Stop-Transcript | Out-Null } catch { }
    break
}

# Версии AutoCAD/Civil 3D и их внутренние номера (для PackageContents.xml).
$targets = @(
    @{ Year = '2024'; Series = 'R24.3'; Override = $AcadDir2024; Kind = 'net48' },
    @{ Year = '2025'; Series = 'R25.0'; Override = $AcadDir2025; Kind = 'net8'  },
    @{ Year = '2026'; Series = 'R25.1'; Override = $AcadDir2026; Kind = 'net8'  }
)

function Find-AcadDir([string]$year, [string]$override) {
    $candidates = @()
    if ($override) { $candidates += $override }
    $candidates += "C:\Program Files\Autodesk\AutoCAD $year"
    foreach ($drive in (Get-PSDrive -PSProvider FileSystem).Root) {
        $candidates += (Join-Path $drive "Apps\AutoCAD\AutoCAD $year")
        $candidates += (Join-Path $drive "Program Files\Autodesk\AutoCAD $year")
    }
    foreach ($c in $candidates) {
        if ($c -and (Test-Path (Join-Path $c 'acdbmgd.dll'))) { return $c.TrimEnd('\') + '\' }
    }
    return $null
}

function Find-MSBuild {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path $vswhere) {
        $p = & $vswhere -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
        if ($p) { return $p }
    }
    $fallback = 'C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe'
    if (Test-Path $fallback) { return $fallback }
    throw 'MSBuild not found (Visual Studio 2019/2022 with the MSBuild component is required).'
}

# --- чистая папка бандла ---------------------------------------------------------
Step 'prepare work folder'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Force (Join-Path $bundle 'Contents\Resources') | Out-Null

$built = @()

foreach ($t in $targets) {
    $dir = Find-AcadDir $t.Year $t.Override
    if (-not $dir) {
        Write-Warning "AutoCAD/Civil 3D $($t.Year) not found - version skipped (set -AcadDir$($t.Year))."
        continue
    }

    Step "build plugin $($t.Year) against $dir"
    # Путь передаётся переменной окружения: завершающий слеш в аргументе командной
    # строки PowerShell экранирует кавычку и портит значение.
    $env:AcadDir = $dir
    try {
        if ($t.Kind -eq 'net48') {
            $msbuild = Find-MSBuild
            $proj = Join-Path $root 'Civil3D_commands\Civil3D_commands.csproj'
            # | Out-Host - чтобы вывод компилятора попал в журнал (Start-Transcript в PowerShell 5.1
            # не видит вывод внешней программы, идущий мимо конвейера).
            & $msbuild $proj /t:Rebuild "/p:Configuration=$Configuration" /nologo /v:minimal /clp:ErrorsOnly | Out-Host
            if ($LASTEXITCODE -ne 0) { throw "Build for $($t.Year) failed." }
            $dll = Join-Path $root "Civil3D_commands\bin\$Configuration\Civil3D_commands.dll"
        }
        else {
            $proj = Join-Path $root 'Civil3D_commands.Net8\Civil3D_commands.Net8.csproj'
            & dotnet build $proj -c $Configuration --no-incremental --nologo -v minimal | Out-Host
            if ($LASTEXITCODE -ne 0) { throw "Build for $($t.Year) failed." }
            $dll = Join-Path $root "Civil3D_commands.Net8\bin\$Configuration\net8.0-windows\Civil3D_commands.dll"
        }
    }
    finally { Remove-Item Env:\AcadDir -ErrorAction SilentlyContinue }

    $target = Join-Path $bundle "Contents\$($t.Year)"
    New-Item -ItemType Directory -Force $target | Out-Null
    Copy-Item $dll $target

    # Редактор сечений (MSE_SECTIONEDITOR) - в папку SectionEditor рядом с плагином. Окно и ядро:
    # net48 для 2024 и net8.0-windows для 2025-2026; генератор пакетов (MseSa.Cli.exe, net48 с Roslyn)
    # запускается отдельным процессом и поэтому один и тот же для всех версий.
    $sb = Join-Path $root 'SectionBuilder'
    if (Test-Path $sb) {
        Step "build section editor for $($t.Year)"
        if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
            throw 'dotnet SDK not found: it is needed to build the section editor (SectionBuilder). Install the .NET 8 SDK.'
        }
        $edDir = Join-Path $target 'SectionEditor'
        $cliProj = Join-Path $sb 'MseSa.Cli\MseSa.Cli.csproj'
        & dotnet build $cliProj -c Release --nologo -v minimal | Out-Host
        if ($LASTEXITCODE -ne 0) { throw 'MseSa.Cli build failed.' }
        $edTfm = if ($t.Year -eq 2024) { 'net48' } else { 'net8.0-windows' }
        $edProj = Join-Path $sb 'MseSa.Editor\MseSa.Editor.csproj'
        & dotnet build $edProj -c Release -f $edTfm --nologo -v minimal | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "MseSa.Editor ($edTfm) build failed." }
        New-Item -ItemType Directory -Force $edDir | Out-Null
        Copy-Item (Join-Path $sb 'MseSa.Cli\bin\Release\net48\*') $edDir -Recurse -Force
        Copy-Item (Join-Path $sb "MseSa.Editor\bin\Release\$edTfm\*") $edDir -Recurse -Force
        Get-ChildItem $edDir -Filter *.pdb | Remove-Item -Force
    }

    # Элементы конструкции (VB-подсборки): одна DLL на все языки - язык подписей и кодов она
    # выбирает сама по запущенной Civil 3D (SaLoc). Языковые только каталоги: Catalog\ru и
    # Catalog\en. Install-MseTools раскладывает их по папкам языков Civil 3D. Проект под .NET
    # Framework 4.8, поэтому только для 2024; для 2025-2026 нужна отдельная сборка под .NET 8.
    if ($t.Kind -eq 'net48') {
        $kitDir = Join-Path $root 'RfRW_elements_kit_v0.4\RfRW_elements_kit_v0.1'
        $kitProj = Join-Path $kitDir 'RfRW_elements_kit_v0.1\RfRW_elements_kit_v0.1.vbproj'
        if (Test-Path $kitProj) {
            Step "build subassemblies for $($t.Year)"
            $env:AcadDir = $dir
            try {
                & (Find-MSBuild) $kitProj /t:Rebuild /p:Configuration=Release /nologo /v:minimal /clp:ErrorsOnly | Out-Host
                if ($LASTEXITCODE -ne 0) { throw "Subassembly build for $($t.Year) failed." }
            }
            finally { Remove-Item Env:\AcadDir -ErrorAction SilentlyContinue }
            $saRoot = Join-Path $bundle 'Contents\Subassemblies'
            $saDir = Join-Path $saRoot $t.Year
            New-Item -ItemType Directory -Force $saDir | Out-Null
            Copy-Item (Join-Path $kitDir 'RfRW_elements_kit_v0.1\bin\Release\RfRW_elements_kit_v0.1.dll') $saDir
            foreach ($lang in 'ru', 'en') {
                $catDst = Join-Path $saRoot "Catalog\$lang"
                New-Item -ItemType Directory -Force $catDst | Out-Null
                $catSrc = Join-Path $kitDir "Catalog\$lang\ReinforcementSoilRetainWalls.atc"
                [xml](Get-Content $catSrc -Raw -Encoding UTF8) | Out-Null   # каталог обязан быть корректным XML
                Copy-Item $catSrc $catDst
            }
        }
    }
    $built += $t
}

if ($built.Count -eq 0) { throw 'No version could be built: no Civil 3D 2024-2026 installation found.' }

# --- значки магазина ---------------------------------------------------------------
# Рисуются тем же кодом, что и значки ленты: из собранной net48-сборки (PowerShell 5.1
# net8-сборку не загрузит). Нет net48-сборки — берётся готовый installer\assets\MSE_Icon.png.
# Сборка грузится в ОТДЕЛЬНЫЙ процесс powershell: загруженную .NET-сборку из процесса не выгрузить,
# и при запуске в этом же окне DLL в бандле оставалась занятой до его закрытия - повторная сборка
# падала на удалении бандла.
Step 'draw store icon'
$iconDst = Join-Path $bundle 'Contents\Resources\MSE_Icon.png'
$net48 = Join-Path $bundle 'Contents\2024\Civil3D_commands.dll'
if (Test-Path $net48) {
    $iconScript = @'
param($dll, $png)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$asm = [Reflection.Assembly]::LoadFrom($dll)
$icons = $asm.GetType('Civil3D_commands.Ui.MseIcons')
$glyph = [Enum]::Parse($asm.GetType('Civil3D_commands.Ui.MseGlyph'), 'Wall')
$badge = [Enum]::Parse($asm.GetType('Civil3D_commands.Ui.MseBadge'), 'None')
$accent = $icons.GetField('Facing').GetValue($null)
[void]$icons.GetMethod('SavePng').Invoke($null, [object[]]@([string]$png, $glyph, $badge, $accent, [int]256))
'@
    $iconPs1 = Join-Path $work 'draw-icon.ps1'
    [IO.File]::WriteAllText($iconPs1, $iconScript, (New-Object Text.UTF8Encoding($true)))
    & powershell -NoProfile -ExecutionPolicy Bypass -File $iconPs1 $net48 $iconDst | Out-Host
    if ($LASTEXITCODE -ne 0) { Write-Warning 'Icon not drawn by code - the ready-made one from installer\assets is used.' }
    Remove-Item $iconPs1 -Force -ErrorAction SilentlyContinue
}
if (-not (Test-Path $iconDst)) {
    $asset = Join-Path $PSScriptRoot 'assets\MSE_Icon.png'
    if (Test-Path $asset) { Copy-Item $asset $iconDst }
}

# --- PackageContents.xml -------------------------------------------------------------
Step 'write PackageContents.xml'
$components = ($built | ForEach-Object {
@"
  <Components>
    <RuntimeRequirements OS="Win64" Platform="Civil3D" SeriesMin="$($_.Series)" SeriesMax="$($_.Series)" />
    <ComponentEntry AppName="MSE.Civil3D.Tools" Version="$Version"
                    ModuleName="./Contents/$($_.Year)/Civil3D_commands.dll"
                    AppDescription="Civil 3D tools for designing MSE (reinforced soil) retaining walls"
                    AppType=".NET" PerDocument="False" LoadOnAutoCADStartup="True" LoadOnCommandInvocation="False" />
  </Components>
"@
}) -join "`r`n"

$xml = @"
<?xml version="1.0" encoding="utf-8"?>
<ApplicationPackage SchemaVersion="1.0"
                    ProductType="Application"
                    Name="MSE Civil 3D Tools"
                    Description="Wall facing, associative breaks and elevation change of the corridor, section marks, corridor surfaces. Own ribbon tab &quot;MSE Wall&quot;."
                    AppVersion="$Version"
                    Author="Andrew"
                    HelpFile="./Contents/Resources/README.txt"
                    Icon="./Contents/Resources/MSE_Icon.png"
                    ProductCode="{6E5B8A41-2C0D-4F7A-9B13-7D2E4A9C5F10}"
                    UpgradeCode="{B3A97F52-8D14-4C6E-A0E7-1F5C28D96B34}">
  <CompanyDetails Name="RW" Url="https://github.com/monovSi-create/Civil3D_ForRfRW" />
$components
</ApplicationPackage>
"@
$xmlPath = Join-Path $bundle 'PackageContents.xml'
[IO.File]::WriteAllText($xmlPath, $xml, (New-Object Text.UTF8Encoding($true)))

# Проверка: файл обязан быть корректным XML.
[xml](Get-Content $xmlPath -Raw -Encoding UTF8) | Out-Null

# --- справка и лицензия -------------------------------------------------------------------
Step 'copy README and LICENSE'
Copy-Item (Join-Path $PSScriptRoot 'README.txt') (Join-Path $bundle 'Contents\Resources\README.txt')
$license = Join-Path $root 'LICENSE'
if (Test-Path $license) { Copy-Item $license (Join-Path $bundle 'Contents\Resources\LICENSE.txt') }

# --- готовый бандл на место ---------------------------------------------------------------
# Только теперь, когда новый бандл полностью собран, старый заменяется.
Step 'replace dist bundle'
if (Test-Path $finalBundle) { Remove-Item $finalBundle -Recurse -Force }
Move-Item $bundle $finalBundle
$bundle = $finalBundle

# --- архив: бандл + установщик ----------------------------------------------------------------
Step 'write zip archive'
$stage = Join-Path $work '_zip'
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item $bundle $stage -Recurse
foreach ($f in 'Install.cmd', 'Uninstall.cmd', 'Install-MseTools.ps1', 'Uninstall-MseTools.ps1', 'README.txt') {
    Copy-Item (Join-Path $PSScriptRoot $f) $stage
}

$zip = Join-Path $dist "MSE_Civil3D_Tools_v$Version.zip"
# Пишется во временный файл и подменяет архив только после проверки: 29 ноября 2026 запись
# оборвалась на середине, и в dist остался архив без оглавления (End of Central Directory) -
# из него не распаковывался бандл, и Install.cmd отвечал «bundle not found».
$zipTmp = Join-Path $work 'archive.zip'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
# Архив пишется вручную: ZipFile.CreateFromDirectory в Windows PowerShell 5.1 кладёт в имена
# записей обратные слеши, а стандарт zip требует прямые — иначе распаковщики и проверки
# магазина видят одни файлы со странными именами вместо папок.
$files = @(Get-ChildItem $stage -Recurse -File)
$archive = [IO.Compression.ZipFile]::Open($zipTmp, [IO.Compression.ZipArchiveMode]::Create)
try {
    $prefix = (Resolve-Path $stage).Path.TrimEnd('\') + '\'
    foreach ($file in $files) {
        $entry = $file.FullName.Substring($prefix.Length).Replace('\', '/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $entry)
    }
}
finally { $archive.Dispose() }

Step 'verify zip archive'
$check = [IO.Compression.ZipFile]::OpenRead($zipTmp)
try {
    $count = $check.Entries.Count
    $hasXml = @($check.Entries | Where-Object { $_.FullName -eq "$bundleName/PackageContents.xml" }).Count -eq 1
}
finally { $check.Dispose() }
if ($count -ne $files.Count -or -not $hasXml) {
    throw "Archive check failed: $count entries of $($files.Count), PackageContents.xml inside: $hasXml."
}
if (Test-Path $zip) { Remove-Item $zip -Force }
Move-Item $zipTmp $zip
Remove-Item $work -Recurse -Force
# Остатки прежней схемы сборки (до 2 декабря 2026 временная папка архива лежала прямо в dist).
$oldStage = Join-Path $dist '_zip'
if (Test-Path $oldStage) { Remove-Item $oldStage -Recurse -Force }

Write-Host ''
Write-Host "Done. Versions in the package: $(($built | ForEach-Object { $_.Year }) -join ', ')" -ForegroundColor Green
Write-Host "  bundle : $bundle"
Write-Host "  archive: $zip"
Write-Host "  log    : $logPath"
Stop-Transcript | Out-Null
