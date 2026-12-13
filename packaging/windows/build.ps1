#requires -Version 7
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^(0|[1-9][0-9]{0,2})\.(0|[1-9][0-9]{0,2})\.(0|[1-9][0-9]{0,4})$')]
    [string]$Version,
    [Parameter(Mandatory)][string]$PublishDir,
    [Parameter(Mandatory)][string]$OutputDir
)

$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'Build the MSI on a Windows runner.' }
$v = [version]$Version
if ($v.Major -gt 255 -or $v.Minor -gt 255 -or $v.Build -gt 65535) {
    throw 'Windows Installer versions cannot exceed 255.255.65535.'
}
$root = (Get-Item -LiteralPath "$PSScriptRoot/../..").FullName
$exe = (Get-Item -LiteralPath (Join-Path $PublishDir 'Watt-Studio.exe')).FullName
$output = (New-Item -ItemType Directory -Force -Path $OutputDir).FullName
$target = Join-Path $output "Watt-Studio-$Version-win-x64.msi"

# Keep the pinned tool and all compiler intermediates outside the release directory.
$pin = '5.0.2'
$build = Join-Path $root 'obj/installer'
$tools = Join-Path $build "wix-$pin"
$wix = Join-Path $tools 'wix.exe'
if (-not (Test-Path -LiteralPath $wix)) {
    dotnet tool install wix --version $pin --tool-path $tools --allow-roll-forward --source https://api.nuget.org/v3/index.json
    if ($LASTEXITCODE) { throw 'Unable to install the private WiX build tool.' }
}
$util = "$build/.wix/extensions/WixToolset.Util.wixext/$pin/wixext5/WixToolset.Util.wixext.dll"
if (-not (Test-Path -LiteralPath $util)) {
    Push-Location -LiteralPath $build
    try {
        & $wix extension add "WixToolset.Util.wixext/$pin"
        if ($LASTEXITCODE) { throw 'Unable to install the WiX shell extension.' }
    } finally { Pop-Location }
}
$readme = Join-Path $build 'README.html'
& "$PSScriptRoot/make-readme.ps1" -OutputPath $readme

# MSI falls back to the smallest frame of the PNG-compressed application icon.
# Use a standard bitmap for the wizard and keep the full icon for shortcuts.
Add-Type -AssemblyName System.Drawing
$logo = Join-Path $build 'Setup.bmp'
$image = [Drawing.Image]::FromFile("$root/Brand.png")
$bitmap = [Drawing.Bitmap]::new(48, 48, [Drawing.Imaging.PixelFormat]::Format24bppRgb)
$canvas = [Drawing.Graphics]::FromImage($bitmap)
try {
    $canvas.Clear([Drawing.SystemColors]::Control)
    $canvas.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $canvas.DrawImage($image, 0, 0, 48, 48)
    $bitmap.Save($logo, [Drawing.Imaging.ImageFormat]::Bmp)
} finally { $canvas.Dispose(); $bitmap.Dispose(); $image.Dispose() }

# Keep the installer in sync with the same notice files shipped on macOS and Linux.
$notices = @(Get-ChildItem -LiteralPath "$root/Notices" -File | Sort-Object Name)
if (!$notices.Count) { throw 'Missing third-party notices.' }
$fragment = Join-Path $build 'Notices.wxi'
$files = foreach ($file in $notices) {
    '<File Source="' + [System.Security.SecurityElement]::Escape($file.FullName) + '" />'
}
@('<Include xmlns="http://wixtoolset.org/schemas/v4/wxs">', $files, '</Include>') |
    Set-Content -LiteralPath $fragment -Encoding utf8
& $wix build "$PSScriptRoot/Product.wxs" -arch x64 -pdbtype none -intermediatefolder "$build/intermediate" `
    -ext $util -d "Readme=$readme" -d "Logo=$logo" `
    -d "Version=$Version" -d "Executable=$exe" -d "Root=$root" -d "NoticeFragment=$fragment" -out $target
if ($LASTEXITCODE) { throw 'WiX failed to build the Windows installer.' }
& "$PSScriptRoot/test-installer.ps1" -Path $target
Get-Item -LiteralPath $target
