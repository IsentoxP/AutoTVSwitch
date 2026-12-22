# Regenerates every image in docs/ from the current UI (needs Microsoft Edge for the banner).
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot\..\..").Path
dotnet run --project $PSScriptRoot -c Release -- "$root\docs\images"
if ($LASTEXITCODE) { throw 'Rendering the app window failed.' }

$edge = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"
$page = ([Uri]"$PSScriptRoot\banner.html").AbsoluteUri
$profileDir = Join-Path ([IO.Path]::GetTempPath()) "AutoTVSwitch_Edge_$PID"
foreach ($image in @(@('banner.png', '1600,900', ''), @('social-preview.png', '1280,640', '#social'))) {
    $arguments = '--headless', '--disable-gpu', '--hide-scrollbars', '--no-first-run', "--user-data-dir=`"$profileDir`"",
        "--window-size=$($image[1])", "--screenshot=`"$root\docs\$($image[0])`"", "`"$page$($image[2])`""
    Start-Process $edge $arguments -Wait
}
