param(
    [Parameter(Mandatory)][string]$Baseline,
    [Parameter(Mandatory)][string]$Current,
    [ValidateRange(0, 60000)][double]$MaxP50IncreaseMs = 60000,
    [ValidateRange(0, 60000)][double]$MaxP99IncreaseMs = 60000
)

$previous = @{}
foreach ($row in (Import-Csv -LiteralPath $Baseline)) {
    $previous["$($row.capture)/$($row.effect)/$($row.workload)"] = $row
}
$matchesFound = 0
$regressions = 0
foreach ($row in (Import-Csv -LiteralPath $Current)) {
    $old = $previous["$($row.capture)/$($row.effect)/$($row.workload)"]
    if ($null -eq $old) { continue }
    $matchesFound++
    $p50 = [double]$row.p50_ms - [double]$old.p50_ms
    $p99 = [double]$row.p99_ms - [double]$old.p99_ms
    if ($p50 -gt $MaxP50IncreaseMs -or $p99 -gt $MaxP99IncreaseMs) { $regressions++ }
    [pscustomobject]@{
        Effect = $row.effect
        Workload = $row.workload
        Capture = $row.capture
        P50ChangeMs = [math]::Round($p50, 2)
        P99ChangeMs = [math]::Round($p99, 2)
    }
}
if (!$matchesFound) { throw 'The reports share no scenarios with the same capture method.' }
if ($regressions) { throw "$regressions scenarios exceeded the requested latency budget." }
