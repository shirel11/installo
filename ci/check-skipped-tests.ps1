<#
.SYNOPSIS
  Fails when a test was skipped for a reason that is not expected on the CI runner.
.DESCRIPTION
  Tests that need a native binary report themselves as skipped when it is missing, so a broken native
  build would otherwise look green. This reads every .trx file under -ResultsDirectory and compares each
  skip reason with the allow-list below. Add a pattern only for something the hosted runner cannot provide.
#>
param([Parameter(Mandatory)] [string] $ResultsDirectory)

$ErrorActionPreference = 'Stop'

$allowed = @(
    'PatchWiz\.dll was not found'              # optional Windows SDK component
    'Visual Studio MSBuild\.exe not found'     # the tests look for the Community edition of Visual Studio 18
    'Windows Sandbox'                          # not available on hosted runners
)

$files = @(Get-ChildItem $ResultsDirectory -Recurse -Filter *.trx)
if ($files.Count -eq 0) { throw "No .trx files under '$ResultsDirectory'." }

$skipped = 0
$unexpected = @()
foreach ($file in $files) {
    [xml] $trx = Get-Content -LiteralPath $file.FullName -Raw -Encoding UTF8
    foreach ($result in $trx.TestRun.Results.UnitTestResult) {
        if (-not $result -or $result.outcome -ne 'NotExecuted') { continue }
        $skipped++
        $reason = if ($result.Output) { $result.Output.InnerText } else { '' }
        if (-not ($allowed | Where-Object { $reason -match $_ })) { $unexpected += "$($result.testName): $reason" }
    }
}

Write-Host "$skipped skipped test(s) in $($files.Count) result file(s), $($unexpected.Count) unexpected."
if ($unexpected.Count -gt 0) {
    $unexpected | ForEach-Object { Write-Host "::error::Unexpected skip: $_" }
    exit 1
}
