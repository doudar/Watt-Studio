$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/version.ps1"
function Assert-Version([string]$Expected, [string[]]$Tags, [string[]]$Current = @()) {
    $actual = Get-ReleaseVersion -ProjectVersion '2.1.0' -Tags $Tags -TagsAtHead $Current
    if ($actual -ne $Expected) { throw "Expected $Expected, got $actual" }
}
Assert-Version '2.1.0' @()
Assert-Version '2.1.0' @('v1.99.20', 'v2.0.9', 'v3.0.0-rc.1', 'not-a-release')
Assert-Version '2.1.1' @('v2.1.0')
Assert-Version '2.1.11' @('v2.1.9', 'v2.1.10')
Assert-Version '2.1.9' @('v2.1.9', 'v2.1.10') @('v2.1.9')
Write-Host 'Version checks passed.'
