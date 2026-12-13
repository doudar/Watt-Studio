#requires -Version 7
param([Parameter(Mandatory)][string]$Path)
$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'Inspect the MSI on a Windows runner.' }
$installer = New-Object -ComObject WindowsInstaller.Installer
$db = $installer.OpenDatabase((Resolve-Path -LiteralPath $Path).Path, 0) # Read-only

function Assert-MsiValue([string]$query, [string]$expected) {
    $view = $db.OpenView($query)
    try {
        $view.Execute()
        $row = $view.Fetch()
        if (!$row -or $row.StringData(1) -cne $expected -or $view.Fetch()) {
            throw "Expected one result equal to '$expected' for $query"
        }
    } finally { $view.Close() }
}

Assert-MsiValue "SELECT Dialog FROM Dialog WHERE Dialog = 'StudioFinish'" 'StudioFinish'
Assert-MsiValue "SELECT Sequence FROM InstallUISequence WHERE Action = 'StudioFinish'" '-1'
Assert-MsiValue "SELECT Condition FROM InstallUISequence WHERE Action = 'StudioFinish'" 'NOT Installed AND NOT (REMOVE~="ALL") AND UILevel = 5'
Assert-MsiValue "SELECT File FROM File WHERE File = 'WattStudioReadme'" 'WattStudioReadme'
$finish = "FROM ControlEvent WHERE Dialog_ = 'StudioFinish' AND Control_ = 'Finish'"
foreach ($option in @(
    @{ Control = 'LaunchCheck'; Property = 'LaunchStudio'; Action = 'StartWattStudio' }
    @{ Control = 'ReadmeCheck'; Property = 'ViewReadme'; Action = 'OpenReadme' }
)) {
    $property = $option.Property
    $action = $option.Action
    Assert-MsiValue "SELECT Property FROM Control WHERE Dialog_ = 'StudioFinish' AND Control = '$($option.Control)' AND Type = 'CheckBox'" $property
    Assert-MsiValue "SELECT Value FROM CheckBox WHERE Property = '$property'" '1'
    Assert-MsiValue "SELECT Action FROM CustomAction WHERE Action = '$action'" $action
    Assert-MsiValue "SELECT Condition $finish AND Event = 'DoAction' AND Argument = '$action'" ($property + ' = "1"')
}
Assert-MsiValue "SELECT Argument $finish AND Event = 'EndDialog'" 'Return'
Write-Host 'MSI finish dialog and conditional actions passed.'
