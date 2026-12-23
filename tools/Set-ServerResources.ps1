<#
.SYNOPSIS
Update the [Resources] section of the server config.ini.
.DESCRIPTION
Replaces AutoDownloadMissing, CaptureRoot, ConfigRoot, ResourceIndexPath and ClientSnapshotPath.
When -ResourceBaseUrl is supplied, it also updates ResourceBaseUrl.
Other sections and keys are preserved. The original file is backed up to config.ini.bak.
The file is written as UTF-8 without BOM.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string] $ConfigPath,
    [Parameter(Mandatory = $true)][string] $CaptureRoot,
    [Parameter(Mandatory = $true)][string] $ConfigRoot,
    [Parameter(Mandatory = $true)][string] $ResourceIndexPath,
    [string] $ResourceBaseUrl = '',
    [string] $ClientSnapshotPath = ''
)

$ErrorActionPreference = 'Stop'

# Load Chinese console messages from a UTF-8 file so this script stays ASCII.
$messagesFile = Join-Path $PSScriptRoot 'messages.zh.txt'
$messages = @{}
if (Test-Path -LiteralPath $messagesFile -PathType Leaf) {
    foreach ($line in [IO.File]::ReadAllLines($messagesFile, [Text.Encoding]::UTF8)) {
        $separator = $line.IndexOf('=')
        if ($separator -gt 0) {
            $messages[$line.Substring(0, $separator)] = $line.Substring($separator + 1)
        }
    }
}
function Get-Message([string] $key) {
    if ($messages.ContainsKey($key)) {
        return $messages[$key]
    }
    return "[$key]"
}

$configFile = [IO.Path]::GetFullPath($ConfigPath)
# Fail clearly when the server config does not exist yet.
if (-not (Test-Path -LiteralPath $configFile -PathType Leaf)) {
    throw ((Get-Message 'ERR_CONFIG_NOT_FOUND') + $configFile)
}

$resourceBase = $ResourceBaseUrl.Trim().TrimEnd('/')
if ($resourceBase.Length -gt 0) {
    $baseUri = $null
    # Only an HTTPS site root is accepted for the resource downloader.
    if (-not [Uri]::TryCreate($resourceBase, [UriKind]::Absolute, [ref]$baseUri) -or $baseUri.Scheme -ne 'https' -or [string]::IsNullOrWhiteSpace($baseUri.Host) -or $baseUri.UserInfo.Length -ne 0 -or $baseUri.Query.Length -ne 0 -or $baseUri.Fragment.Length -ne 0 -or $baseUri.AbsolutePath -ne '/') {
        throw ((Get-Message 'ERR_RESOURCE_URL') + $resourceBase)
    }
}

$repoRoot = Split-Path $PSScriptRoot -Parent
$runtimeRelativeBase = '..\..\..\..\..'
function Convert-ToConfigPath([string] $path) {
    $full = [IO.Path]::GetFullPath($path)
    # Write repository files relative to the runtime bin directory to keep config.ini portable.
    $prefix = $repoRoot.TrimEnd('\') + '\'
    if ($full.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
        $relative = $full.Substring($prefix.Length)
        return ($runtimeRelativeBase + '\' + $relative)
    }
    return $full
}

$values = [ordered]@{
    AutoDownloadMissing = '1'
    CaptureRoot = (Convert-ToConfigPath $CaptureRoot)
    ConfigRoot = (Convert-ToConfigPath $ConfigRoot)
    ResourceIndexPath = (Convert-ToConfigPath $ResourceIndexPath)
}
# The snapshot defaults to the resource index directory; the server refuses to start without it.
$snapshotFile = $ClientSnapshotPath
if ([string]::IsNullOrWhiteSpace($snapshotFile)) {
    $snapshotFile = Join-Path ([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($ResourceIndexPath))) 'client-snapshot.json'
}
$snapshotFile = [IO.Path]::GetFullPath($snapshotFile)
# Fail clearly when the import did not generate a snapshot.
if (-not (Test-Path -LiteralPath $snapshotFile -PathType Leaf)) {
    throw ((Get-Message 'ERR_SNAPSHOT_FILE') + $snapshotFile)
}
$values['ClientSnapshotPath'] = (Convert-ToConfigPath $snapshotFile)
# Only replace ResourceBaseUrl when a capture origin was detected.
if ($resourceBase.Length -gt 0) {
    $values['ResourceBaseUrl'] = $resourceBase
}
$lines = [IO.File]::ReadAllLines($configFile)
$output = [Collections.Generic.List[string]]::new()
$section = ''
$resourcesFound = $false
$seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)

# Append any missing Resources keys at the end of the current section.
function Add-MissingResourcesKeys {
    foreach ($key in $values.Keys) {
        # Add only keys that were not present in the original section.
        if (-not $seen.Contains($key)) {
            $output.Add("$key=$($values[$key])")
            [void]$seen.Add($key)
        }
    }
}

foreach ($line in $lines) {
    # Close the previous Resources section before a new section starts.
    if ($line -match '^\s*\[([^\]]+)\]\s*$') {
        if ($section -ieq 'Resources') {
            Add-MissingResourcesKeys
        }
        $section = $Matches[1]
        # Remember whether the file actually contains the [Resources] section.
        if ($section -ieq 'Resources') {
            $resourcesFound = $true
        }
        $output.Add($line)
        continue
    }
    # Replace only target keys under [Resources]; keep every other line unchanged.
    if ($section -ieq 'Resources' -and $line -match '^\s*([^;#=]+?)\s*=') {
        $key = $Matches[1].Trim()
        if ($values.Contains($key)) {
            $output.Add("$key=$($values[$key])")
            [void]$seen.Add($key)
            continue
        }
    }
    $output.Add($line)
}

# Fill missing keys when [Resources] is the last section in the file.
if ($section -ieq 'Resources') {
    Add-MissingResourcesKeys
}

# Fail when the section or one of the required keys is missing.
if (-not $resourcesFound -or -not $seen.Contains('CaptureRoot') -or -not $seen.Contains('ConfigRoot') -or
    -not $seen.Contains('ResourceIndexPath') -or -not $seen.Contains('ClientSnapshotPath')) {
    throw ((Get-Message 'ERR_RESOURCES_KEYS') + $configFile)
}

$backup = "$configFile.bak"
Copy-Item -LiteralPath $configFile -Destination $backup -Force
[IO.File]::WriteAllLines($configFile, $output, [Text.UTF8Encoding]::new($false))
Write-Host (Get-Message 'UPDATED')
Write-Host "  AutoDownloadMissing=$($values.AutoDownloadMissing)"
Write-Host "  CaptureRoot=$($values.CaptureRoot)"
Write-Host "  ConfigRoot=$($values.ConfigRoot)"
Write-Host "  ResourceIndexPath=$($values.ResourceIndexPath)"
Write-Host "  ClientSnapshotPath=$($values.ClientSnapshotPath)"
if ($values.Contains('ResourceBaseUrl')) {
    Write-Host "  ResourceBaseUrl=$($values.ResourceBaseUrl)"
}
Write-Host ((Get-Message 'LABEL_BACKUP') + $backup)
