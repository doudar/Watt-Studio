#requires -Version 7
param([Parameter(Mandatory)][string]$OutputPath)
$ErrorActionPreference = 'Stop'

$root = (Get-Item -LiteralPath "$PSScriptRoot/../..").FullName
$body = (ConvertFrom-Markdown -LiteralPath "$root/README.md").Html

# Keep section anchors and external links intact. Repository links should work
# even when the user opens the guide outside the installation directory.
$body = $body -replace 'href="(?!#|//|[a-z][a-z0-9+.-]*:)(?:\./|/)?([^"]+)"', {
    $target = $_.Groups[1].Value
    $path = [uri]::UnescapeDataString(($target -split '[?#]', 2)[0])
    $view = if (Test-Path -LiteralPath "$root/$path" -PathType Container) { 'tree' } else { 'blob' }
    'href="https://github.com/doudar/Watt-Studio/{0}/main/{1}"' -f $view, $target
}
$body = $body -replace 'src="(?:\./)?(docs/[\w.-]+\.png)"', {
    $data = [IO.File]::ReadAllBytes("$root/$($_.Groups[1].Value)")
    'src="data:image/png;base64,' + [Convert]::ToBase64String($data) + '"'
}

$sections = [ordered]@{
    'first-ride' = 'First ride'
    'receivers' = 'Receivers'
    'configure-the-dashboard' = 'Dashboard'
    'reading-the-chart' = 'Charts'
    'compare-fit-gpx-and-watt-studio-recordings' = 'Compare files'
    'gps-comparison' = 'GPS'
    'files' = 'Recordings'
}
$links = foreach ($id in $sections.Keys) {
    if ($body.Contains('id="' + $id + '"')) { '<a href="#{0}">{1}</a>' -f $id, $sections[$id] }
}

$page = @"
<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; img-src data:">
<title>Watt-Studio | User guide</title>
<style>
* {box-sizing:border-box}
body {margin:0;background:#f8f7f4;color:#20201e;font:17px/1.62 "Segoe UI",system-ui,sans-serif}
nav,main,footer {max-width:56rem;margin:auto;padding:0 clamp(1rem,4vw,2.5rem)}
nav {display:flex;flex-wrap:wrap;gap:.45rem 1.25rem;padding-block:1rem;border-bottom:1px solid #c9c8c2;
     background:#f8f7f4;font-size:.92rem;font-weight:600}
a {color:#a93600;text-underline-offset:.18em}
nav a {color:#365c70;text-decoration:none}
a:hover,a:focus-visible {color:#842b00;text-decoration:underline}
h1,h2,h3 {color:#191917;line-height:1.25;letter-spacing:-.025em}
h1 {font-size:clamp(2rem,6vw,3rem);margin:2rem 0 .5rem}
h1::before {content:"";display:inline-block;width:.46em;height:.46em;margin-right:.32em;border-radius:25%;background:#ff5405}
h1+p {margin-top:0;color:#595953}
h2 {font-size:1.55rem;margin-top:2.6rem;padding-top:1.3rem;border-top:1px solid #c9c8c2}
h3 {font-size:1.2rem;margin-top:2rem}
:target {color:#a93600}
li {padding-left:.25rem;margin:.55rem 0}
li::marker {color:#a93600;font-weight:700}
img {display:block;max-width:100%;height:auto;margin:1.5rem auto;border:1px solid #c9c8c2;border-radius:7px}
table {border-collapse:collapse;width:100%;font-size:.94rem;line-height:1.45}
td,th {padding:.75rem;text-align:left;vertical-align:top;border-bottom:1px solid #d4d3ce}
th {background:#e1e0da}
tr:nth-child(even) {background:#f0efeb}
code,pre {font: .93em/1.55 Consolas,monospace;background:#edece7;border-radius:4px;overflow-wrap:anywhere}
code {padding:.1em .22em}
pre {padding:1rem;overflow:auto;border-left:3px solid #ff5405}
footer {padding-block:1.5rem 3rem}
@media screen and (min-width:48rem) {nav {position:sticky;top:0} html {scroll-padding-top:5rem}}
@media (max-width:40rem) {table {display:block;overflow-x:auto} td,th {min-width:9rem}}
@media print {body {background:white;font-size:11pt} nav,footer {display:none} h1,h2,h3 {break-after:avoid}
              img,tr,pre {break-inside:avoid} pre {white-space:pre-wrap}}
</style>
</head>
<body id="top">
<nav aria-label="Quick links">$($links -join ' ')</nav>
<main>
$body
</main>
<footer><a href="#top">Back to top</a></footer>
</body>
</html>
"@

$path = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
[IO.File]::WriteAllText($path, $page)
