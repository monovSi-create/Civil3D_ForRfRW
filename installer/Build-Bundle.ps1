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
$bundle = Join-Path $dist $bundleName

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
if (Test-Path $bundle) { Remove-Item $bundle -Recurse -Force }
New-Item -ItemType Directory -Force (Join-Path $bundle 'Contents\Resources') | Out-Null

$built = @()

foreach ($t in $targets) {
    $dir = Find-AcadDir $t.Year $t.Override
    if (-not $dir) {
        Write-Warning "AutoCAD/Civil 3D $($t.Year) not found - version skipped (set -AcadDir$($t.Year))."
        continue
    }

    Write-Host "== $($t.Year): building against $dir" -ForegroundColor Cyan
    # Путь передаётся переменной окружения: завершающий слеш в аргументе командной
    # строки PowerShell экранирует кавычку и портит значение.
    $env:AcadDir = $dir
    try {
        if ($t.Kind -eq 'net48') {
            $msbuild = Find-MSBuild
            $proj = Join-Path $root 'Civil3D_commands\Civil3D_commands.csproj'
            & $msbuild $proj /t:Rebuild "/p:Configuration=$Configuration" /nologo /v:minimal /clp:ErrorsOnly
            if ($LASTEXITCODE -ne 0) { throw "Build for $($t.Year) failed." }
            $dll = Join-Path $root "Civil3D_commands\bin\$Configuration\Civil3D_commands.dll"
        }
        else {
            $proj = Join-Path $root 'Civil3D_commands.Net8\Civil3D_commands.Net8.csproj'
            & dotnet build $proj -c $Configuration --no-incremental --nologo -v minimal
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
        $edDir = Join-Path $target 'SectionEditor'
        $cliProj = Join-Path $sb 'MseSa.Cli\MseSa.Cli.csproj'
        & dotnet build $cliProj -c Release --nologo -v minimal
        if ($LASTEXITCODE -ne 0) { throw 'MseSa.Cli build failed.' }
        $edTfm = if ($t.Year -eq 2024) { 'net48' } else { 'net8.0-windows' }
        $edProj = Join-Path $sb 'MseSa.Editor\MseSa.Editor.csproj'
        & dotnet build $edProj -c Release -f $edTfm --nologo -v minimal
        if ($LASTEXITCODE -ne 0) { throw "MseSa.Editor ($edTfm) build failed." }
        New-Item -ItemType Directory -Force $edDir | Out-Null
        Copy-Item (Join-Path $sb 'MseSa.Cli\bin\Release\net48\*') $edDir -Recurse -Force
        Copy-Item (Join-Path $sb "MseSa.Editor\bin\Release\$edTfm\*") $edDir -Recurse -Force
        Get-ChildItem $edDir -Filter *.pdb | Remove-Item -Force
    }
    $built += $t
}

if ($built.Count -eq 0) { throw 'No version could be built: no Civil 3D 2024-2026 installation found.' }

# --- значки магазина ---------------------------------------------------------------
# Рисуются тем же кодом, что и значки ленты: из собранной net48-сборки (PowerShell 5.1
# net8-сборку не загрузит). Нет net48-сборки — берётся готовый installer\assets\MSE_Icon.png.
$iconDst = Join-Path $bundle 'Contents\Resources\MSE_Icon.png'
$net48 = Join-Path $bundle 'Contents\2024\Civil3D_commands.dll'
try {
    Add-Type -AssemblyName System.Drawing
    if (Test-Path $net48) {
        $asm = [Reflection.Assembly]::LoadFrom($net48)
        $icons = $asm.GetType('Civil3D_commands.Ui.MseIcons')
        $glyph = [Enum]::Parse($asm.GetType('Civil3D_commands.Ui.MseGlyph'), 'Wall')
        $badge = [Enum]::Parse($asm.GetType('Civil3D_commands.Ui.MseBadge'), 'None')
        $accent = $icons.GetField('Facing').GetValue($null)
        [void]$icons.GetMethod('SavePng').Invoke($null, [object[]]@([string]$iconDst, $glyph, $badge, $accent, [int]256))
    }
}
catch { Write-Warning "Icon not drawn: $($_.Exception.Message)" }
if (-not (Test-Path $iconDst)) {
    $asset = Join-Path $PSScriptRoot 'assets\MSE_Icon.png'
    if (Test-Path $asset) { Copy-Item $asset $iconDst }
}

# --- PackageContents.xml -------------------------------------------------------------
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
Copy-Item (Join-Path $PSScriptRoot 'README.txt') (Join-Path $bundle 'Contents\Resources\README.txt')
$license = Join-Path $root 'LICENSE'
if (Test-Path $license) { Copy-Item $license (Join-Path $bundle 'Contents\Resources\LICENSE.txt') }

# --- архив: бандл + установщик ----------------------------------------------------------------
$stage = Join-Path $dist '_zip'
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item $bundle $stage -Recurse
foreach ($f in 'Install.cmd', 'Uninstall.cmd', 'Install-MseTools.ps1', 'Uninstall-MseTools.ps1', 'README.txt') {
    Copy-Item (Join-Path $PSScriptRoot $f) $stage
}

$zip = Join-Path $dist "MSE_Civil3D_Tools_v$Version.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
# Архив пишется вручную: ZipFile.CreateFromDirectory в Windows PowerShell 5.1 кладёт в имена
# записей обратные слеши, а стандарт zip требует прямые — иначе распаковщики и проверки
# магазина видят одни файлы со странными именами вместо папок.
$archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
try {
    $prefix = (Resolve-Path $stage).Path.TrimEnd('\') + '\'
    foreach ($file in Get-ChildItem $stage -Recurse -File) {
        $entry = $file.FullName.Substring($prefix.Length).Replace('\', '/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $entry)
    }
}
finally { $archive.Dispose() }
Remove-Item $stage -Recurse -Force

Write-Host ''
Write-Host "Done. Versions in the package: $(($built | ForEach-Object { $_.Year }) -join ', ')" -ForegroundColor Green
Write-Host "  bundle : $bundle"
Write-Host "  archive: $zip"
