param([string]$Root = (Split-Path -Parent $PSScriptRoot))
$ErrorActionPreference = 'Stop'
$sumFile = Join-Path $PSScriptRoot 'SHA256SUMS.txt'
$lines = Get-Content -LiteralPath $sumFile -Encoding UTF8
$ok = 0; $bad = 0
foreach ($line in $lines) {
    if ([string]::IsNullOrWhiteSpace($line)) { continue }
    $hash = $line.Substring(0, 64).ToLowerInvariant()
    $rel = $line.Substring(66)
    $p = Join-Path $Root ($rel -replace '/', '\')
    if (-not (Test-Path -LiteralPath $p -PathType Leaf)) {
        Write-Output "MISSING $rel"
        $bad++; continue
    }
    $actual = (Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actual -eq $hash) { $ok++ } else { Write-Output "MISMATCH $rel"; $bad++ }
}
Write-Output "CHECKSUM_RESULT ok=$ok bad=$bad total=$($ok + $bad)"
if ($bad -gt 0) { exit 1 }
