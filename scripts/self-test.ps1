# Run on each native runner with a fresh, writable working directory.
param([Parameter(Mandatory)][string]$PublishDir)
$ErrorActionPreference = 'Stop'
$name = if ($IsWindows) { 'Watt-Studio.exe' } else { 'Watt-Studio' }
$exe = (Get-Item -LiteralPath (Join-Path $PublishDir $name)).FullName
$folder = (New-Item -ItemType Directory -Force -Path "artifacts/tests/$([guid]::NewGuid())").FullName
$report = Join-Path $folder 'test-result.txt'
$test = Start-Process -FilePath $exe -ArgumentList '--self-test' -WorkingDirectory $folder -PassThru
if (-not $test.WaitForExit(120000)) {
    $test.Kill($true)
    throw 'Self-test timed out.'
}
if (-not (Test-Path -LiteralPath $report)) { throw "Self-test exited with code $($test.ExitCode) before reporting." }
$result = (Get-Content -Raw -LiteralPath $report).Trim()
Write-Host $result
if ($test.ExitCode -ne 0 -or $result -ne 'Passed') { throw 'Watt-Studio self-test failed.' }
