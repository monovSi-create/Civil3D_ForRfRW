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

# Палитра элементов конструкции, которую ставил Install-MseTools: строка в AcTpCatalog.atc и файл.
# Сами подсборки (ProgramData\Autodesk\C3D <год>\<язык>\Imported Tools\ReinforcementSoilRetainWalls)
# остаются: на эту DLL ссылаются коридоры в чертежах.
$paletteId = '{12956591-3F4F-4810-B8FA-10F61ED725BA}'
$c3dRoot = Join-Path $env:APPDATA 'Autodesk'
foreach ($acTp in @(Get-ChildItem $c3dRoot -Directory -Filter 'C3D *' -ErrorAction SilentlyContinue |
        ForEach-Object { Get-ChildItem $_.FullName -Directory -ErrorAction SilentlyContinue } |
        ForEach-Object { Join-Path $_.FullName 'Support\ToolPalette\AcTpCatalog.atc' } |
        Where-Object { Test-Path $_ })) {
    try {
        $text = [IO.File]::ReadAllText($acTp, [Text.Encoding]::UTF8)
        $m = [regex]::Match($text, '<Palette\b[^>]*><ItemID idValue="' + [regex]::Escape($paletteId) + '"/><Url href="([^"]+)".*?</Palette>',
            [Text.RegularExpressions.RegexOptions]::IgnoreCase)
        if (-not $m.Success) { continue }
        $newText = $text.Remove($m.Index, $m.Length)
        [xml]$newText | Out-Null
        [IO.File]::WriteAllText($acTp, $newText, (New-Object Text.UTF8Encoding($false)))
        $palette = Join-Path (Split-Path $acTp) ([Net.WebUtility]::HtmlDecode($m.Groups[1].Value))
        if (Test-Path $palette) { Remove-Item $palette -Force }
        Write-Host "Subassembly palette removed: $palette"
    }
    catch { Write-Warning "Palette not removed from $acTp : $($_.Exception.Message)" }
}
Write-Host 'Subassemblies are left in ProgramData\Autodesk\C3D <year>\<language>\Imported Tools\ReinforcementSoilRetainWalls: drawings refer to them.'
Write-Host 'Data in drawings (markers, links, facing) is left in place: without the plugin it is simply not processed.'
Write-Host 'User log and settings: %APPDATA%\MSE (delete manually if you wish).'
