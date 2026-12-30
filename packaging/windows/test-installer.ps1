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

# The detector must run after Install is clicked and before any progress or file changes.
$detect = 'Wix4CloseApplications_X64'
$interactive = 'NOT Installed AND NOT (REMOVE~="ALL") AND UILevel = 5'
$expected = @('StudioWelcome', $detect, 'StudioClose', 'StudioProgress', 'ExecuteAction')
$view = $db.OpenView('SELECT Action FROM InstallUISequence ORDER BY Sequence')
try {
    $view.Execute()
    $actual = while ($row = $view.Fetch()) {
        if ($row.StringData(1) -in $expected) { $row.StringData(1) }
    }
    if (($actual -join ',') -cne ($expected -join ',')) { throw "Unexpected setup sequence: $actual" }
} finally { $view.Close() }
Assert-MsiValue "SELECT Condition FROM InstallUISequence WHERE Action = '$detect'" $interactive
Assert-MsiValue "SELECT Condition FROM InstallUISequence WHERE Action = 'StudioClose'" 'StudioRunning'
Assert-MsiValue "SELECT Target FROM Wix4CloseApplication WHERE Property = 'StudioRunning' AND Attributes = 0" 'Watt-Studio.exe'
Assert-MsiValue "SELECT Value FROM Property WHERE Property = 'MSIRESTARTMANAGERCONTROL'" 'DisableShutdown'

# WiX leaves the previous count in place when no processes match. Retry must clear it before checking.
$retry = "FROM ControlEvent WHERE Dialog_ = 'StudioClose' AND Control_ = 'Retry'"
Assert-MsiValue "SELECT Argument $retry AND Event = '[StudioRunning]' AND Ordering = 1" '{}'
Assert-MsiValue "SELECT Argument $retry AND Event = 'DoAction' AND Ordering = 2" $detect
Assert-MsiValue "SELECT Condition $retry AND Event = '[StudioRetried]' AND Ordering = 3" 'StudioRunning'
Assert-MsiValue "SELECT Condition $retry AND Event = 'EndDialog' AND Argument = 'Return' AND Ordering = 4" 'NOT StudioRunning'
foreach ($dialog in @('StudioClose', 'FilesInUse')) {
    Assert-MsiValue "SELECT Argument FROM ControlEvent WHERE Dialog_ = '$dialog' AND Control_ = 'Cancel' AND Event = 'EndDialog'" 'Exit'
}
Assert-MsiValue "SELECT Argument FROM ControlEvent WHERE Dialog_ = 'FilesInUse' AND Control_ = 'Retry' AND Event = 'EndDialog'" 'Retry'
Assert-MsiValue "SELECT Action FROM ActionText WHERE Action = 'InstallValidate' AND Description IS NOT NULL" 'InstallValidate'
Assert-MsiValue "SELECT Action FROM ActionText WHERE Action = 'InstallFiles' AND Description IS NOT NULL" 'InstallFiles'

Assert-MsiValue "SELECT Dialog FROM Dialog WHERE Dialog = 'StudioFinish'" 'StudioFinish'
Assert-MsiValue "SELECT Sequence FROM InstallUISequence WHERE Action = 'StudioFinish'" '-1'
Assert-MsiValue "SELECT Condition FROM InstallUISequence WHERE Action = 'StudioFinish'" $interactive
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
Write-Host 'MSI running-app checks, progress text and finish actions passed.'
