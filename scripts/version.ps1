# Pure version calculation so release decisions can be checked without creating tags.
function Get-ReleaseVersion {
    param(
        [Parameter(Mandatory)][version]$ProjectVersion,
        [string[]]$Tags = @(),
        [string[]]$TagsAtHead = @()
    )
    $pattern = '^v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$'
    function Get-HighestVersion([string[]]$Names) {
        $Names | Where-Object { $_ -cmatch $pattern } |
            ForEach-Object { [version]$_.Substring(1) } |
            Sort-Object -Descending | Select-Object -First 1
    }
    $current = Get-HighestVersion $TagsAtHead
    if ($current) { return $current.ToString(3) }

    $latest = Get-HighestVersion $Tags
    $next = $ProjectVersion
    if ($latest -and $latest -ge $next) {
        $next = [version]::new($latest.Major, $latest.Minor, $latest.Build + 1)
    }
    if ($next.Major -gt 255 -or $next.Minor -gt 255 -or $next.Build -gt 65534) {
        throw 'Increase the project minor or major version within the installer and assembly version limits.'
    }
    return $next.ToString(3)
}

if ($MyInvocation.InvocationName -ne '.') {
    $ErrorActionPreference = 'Stop'
    $project = [xml](Get-Content -Raw "$PSScriptRoot/../Watt-Studio.csproj")
    $tags = @(git tag --list 'v*')
    if ($LASTEXITCODE) { throw 'Cannot enumerate tags.' }
    $headTags = @(git tag --points-at HEAD)
    if ($LASTEXITCODE) { throw 'Cannot inspect current commit.' }
    Get-ReleaseVersion -ProjectVersion $project.Project.PropertyGroup.Version -Tags $tags -TagsAtHead $headTags
}
