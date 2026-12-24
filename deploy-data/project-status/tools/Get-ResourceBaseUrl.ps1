<#
.SYNOPSIS
Detect the HTTPS resource origin used by a capture.
.DESCRIPTION
Reads the first lines of cache-index.jsonl or resource-download-index.jsonl,
keeps URLs whose path starts with /h32/, and returns the most common
scheme://authority. Exits with code 1 when no resource origin is found.
#>
[CmdletBinding()]
param(
    [string] $CacheIndex = '',
    [string] $Manifest = ''
)

$ErrorActionPreference = 'Stop'
$path = $null
if (-not [string]::IsNullOrWhiteSpace($CacheIndex) -and (Test-Path -LiteralPath $CacheIndex -PathType Leaf)) {
    $path = $CacheIndex
}
elseif (-not [string]::IsNullOrWhiteSpace($Manifest) -and (Test-Path -LiteralPath $Manifest -PathType Leaf)) {
    $path = $Manifest
}
if ($null -eq $path) {
    exit 1
}

$origins = [Collections.Generic.List[string]]::new()
# Sampling the first 5000 lines is enough to identify the capture resource host.
foreach ($line in Get-Content -LiteralPath $path -TotalCount 5000) {
    # Only JSONL lines with an absolute url are relevant.
    if ($line -notmatch '"url"\s*:\s*"([^"]+)"') {
        continue
    }
    $uri = $null
    if (-not [Uri]::TryCreate($Matches[1], [UriKind]::Absolute, [ref]$uri)) {
        continue
    }
    # Keep HTTPS URLs under the game h32 resource directory.
    if ($uri.Scheme -ne 'https' -or [string]::IsNullOrWhiteSpace($uri.Host) -or -not $uri.AbsolutePath.StartsWith('/h32/', [StringComparison]::Ordinal)) {
        continue
    }
    $origins.Add("$($uri.Scheme)://$($uri.Authority)")
}
if ($origins.Count -eq 0) {
    exit 1
}
$best = $origins | Group-Object | Sort-Object Count -Descending | Select-Object -First 1
if ($null -eq $best) {
    exit 1
}
Write-Output $best.Name
