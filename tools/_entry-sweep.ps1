$ErrorActionPreference = 'Stop'
$src = 'J:\TZCQ_H5_WebGame\src\WebGame.Server'
$files = Get-ChildItem $src -Recurse -Filter *.cs | Where-Object { $_.FullName -notmatch '\\bin\\|\\obj\\' }

$totalReplaced = 0
$totalSkipped = 0
$skipped = New-Object System.Collections.Generic.List[string]
$report = New-Object System.Collections.Generic.List[string]

function Find-Close([string]$s, [int]$openIndex) {
    $depth = 0
    $inStr = $false
    $i = $openIndex
    while ($i -lt $s.Length) {
        $c = $s[$i]
        if ($inStr) {
            if ($c -eq '\') { $i += 2; continue }
            if ($c -eq '"') { $inStr = $false }
        }
        else {
            if ($c -eq '"') { $inStr = $true }
            elseif ($c -eq '(') { $depth++ }
            elseif ($c -eq ')') { $depth--; if ($depth -eq 0) { return $i } }
        }
        $i++
    }
    return -1
}

function Split-TopComma([string]$s) {
    $depth = 0; $inStr = $false
    for ($i = 0; $i -lt $s.Length; $i++) {
        $c = $s[$i]
        if ($inStr) {
            if ($c -eq '\') { $i++; continue }
            if ($c -eq '"') { $inStr = $false }
        }
        else {
            if ($c -eq '"') { $inStr = $true }
            elseif ($c -eq '(' -or $c -eq '[' -or $c -eq '{') { $depth++ }
            elseif ($c -eq ')' -or $c -eq ']' -or $c -eq '}') { $depth-- }
            elseif ($c -eq ',' -and $depth -eq 0) { return @($s.Substring(0, $i), $s.Substring($i)) }
        }
    }
    return @($s, '')
}

function Convert-KeyToId([string]$key) {
    $k = $key.Trim()
    if ($k -match '^"(\d+)"$') { return $Matches[1] }
    $m = [regex]::Match($k, '^(?<e>.+?)\.ToString\(\s*(?:System\.Globalization\.)?CultureInfo\.InvariantCulture\s*\)$')
    if ($m.Success) { return $m.Groups['e'].Value.Trim() }
    $m = [regex]::Match($k, '^(?<e>.+?)\.ToString\(\s*\)$')
    if ($m.Success) { return $m.Groups['e'].Value.Trim() }
    return $null
}

foreach ($f in $files) {
    $text = [IO.File]::ReadAllText($f.FullName)
    if ($text.IndexOf('Table("') -lt 0) { continue }
    $sb = New-Object System.Text.StringBuilder
    $pos = 0
    $changed = 0
    while ($true) {
        $idx = $text.IndexOf('Table("', $pos)
        if ($idx -lt 0) { break }
        # 必须是 config.Table("..." ) 形式，前面不能是标识符字符
        if ($idx -gt 0 -and [char]::IsLetterOrDigit($text[$idx - 1])) { [void]$sb.Append($text.Substring($pos, $idx + 7 - $pos)); $pos = $idx + 7; continue }
        $nameEnd = $text.IndexOf('"', $idx + 7)
        if ($nameEnd -lt 0) { break }
        $name = $text.Substring($idx + 7, $nameEnd - $idx - 7)
        $cursor = $nameEnd + 1
        # 跳过空白，期望 )  .  GetProperty(
        $tail = [regex]::Match($text.Substring($cursor), '^\s*\)\s*\.\s*(?<m>GetProperty|TryGetProperty)\s*\(')
        if (-not $tail.Success) { [void]$sb.Append($text.Substring($pos, $nameEnd + 1 - $pos)); $pos = $nameEnd + 1; continue }
        $openParen = $cursor + $tail.Length - 1
        $close = Find-Close $text $openParen
        if ($close -lt 0) { [void]$sb.Append($text.Substring($pos, $close + 1 - $pos)); $pos = $close + 1; continue }
        $inner = $text.Substring($openParen + 1, $close - $openParen - 1)
        $method = $tail.Groups['m'].Value
        $replacement = $null
        if ($method -eq 'GetProperty') {
            $id = Convert-KeyToId $inner
            if ($id) { $replacement = 'Entry("' + $name + '", ' + $id + ')' }
        }
        else {
            $parts = Split-TopComma $inner
            $id = Convert-KeyToId $parts[0]
            if ($id -and $parts[1].Trim().Length -gt 0) { $replacement = 'TryEntry("' + $name + '", ' + $id + $parts[1] + ')' }
        }
        if ($replacement) {
            [void]$sb.Append($text.Substring($pos, $idx - $pos))
            [void]$sb.Append($replacement)
            $pos = $close + 1
            $changed++
            $line = ($text.Substring(0, $idx) -split "`n").Count
            $report.Add(('{0}:{1}  {2}' -f $f.Name, $line, $replacement))
        }
        else {
            [void]$sb.Append($text.Substring($pos, $close + 1 - $pos))
            $pos = $close + 1
            $totalSkipped++
            $line = ($text.Substring(0, $idx) -split "`n").Count
            $skipped.Add(('{0}:{1}  {2} -> {3}' -f $f.Name, $line, $method, ($inner -replace '\s+', ' ')))
        }
    }
    if ($changed -gt 0) {
        [void]$sb.Append($text.Substring($pos))
        [IO.File]::WriteAllText($f.FullName, $sb.ToString())
        $totalReplaced += $changed
    }
}

"replaced=$totalReplaced skipped=$totalSkipped"
"---- skipped detail ----"
$skipped | ForEach-Object { "  $_" }
$report | Set-Content -LiteralPath 'J:\TZCQ_H5_WebGame\output\entry-sweep-report.txt' -Encoding utf8
"report lines=$($report.Count)"
