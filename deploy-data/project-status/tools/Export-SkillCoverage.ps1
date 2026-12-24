<#
.SYNOPSIS
Export a static skill inventory from the pinned client tables without starting the server.
.DESCRIPTION
Source references are candidates, not grants. Registration and runtime execution are separate
coverage states. Existing local business rules are preserved when this inventory is refreshed.
#>
[CmdletBinding()]
param(
    [string] $RepositoryRoot = (Split-Path -Parent $PSScriptRoot),
    [string] $OutputDirectory = ''
)

$ErrorActionPreference = 'Stop'
$tableDirectory = Join-Path $RepositoryRoot 'analysis/baidu-121549018/decoded-config/tables'
if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $RepositoryRoot 'src/WebGame.Server/Data'
}

<# Read one pinned JSON table; missing inputs are an explicit export failure. #>
function Read-Table([string] $Name) {
    Get-Content -LiteralPath (Join-Path $tableDirectory ($Name + '.json')) -Raw |
        ConvertFrom-Json -AsHashtable
}

$skills = Read-Table 'SkillsConfig'
$effects = Read-Table 'EffectsConfig'
$descriptions = Read-Table 'SkillsDescConfig'
$levels = Read-Table 'SkillLevelConfig'
$sourcePaths = @{}
$sourceTables = [ordered]@{}
$playerRoots = [Collections.Generic.HashSet[int]]::new()
$aiRoots = [Collections.Generic.HashSet[int]]::new()
$excludedTables = @('SkillsConfig', 'SkillsDescConfig', 'SkillShowEffectConfig', 'ActivityShowConfig')

<# Retain the exact JSON path for numeric references that resolve to a real skill. #>
function Add-SourceNumbers($Node, [string] $Table, [string] $Path, $Found) {
    if ($Node -is [System.Collections.IDictionary]) {
        foreach ($key in $Node.Keys) {
            Add-SourceNumbers $Node[$key] $Table "$Path/$key" $Found
        }
    } elseif ($Node -is [array]) {
        for ($index = 0; $index -lt $Node.Count; $index++) {
            Add-SourceNumbers $Node[$index] $Table "$Path/$index" $Found
        }
    } elseif ($Node -is [ValueType] -and $skills.Contains("$Node")) {
        $id = [int]$Node
        [void]$Found.Add($id)
        if (-not $sourcePaths.ContainsKey($id)) {
            $sourcePaths[$id] = [Collections.Generic.List[string]]::new()
        }
        $sourcePaths[$id].Add("$Table$Path")
    }
}

<# Examine named grant fields without interpreting arbitrary numeric configuration as skills. #>
function Find-SourceFields($Node, [string] $Table, [string] $Path, $Found) {
    if ($Node -is [System.Collections.IDictionary]) {
        foreach ($key in $Node.Keys) {
            if ($key -cmatch '^(skills|skill|godskill|skillId|skillIds|initSkill|transSkillId)$') {
                Add-SourceNumbers $Node[$key] $Table "$Path/$key" $Found
            } else {
                Find-SourceFields $Node[$key] $Table "$Path/$key" $Found
            }
        }
    } elseif ($Node -is [array]) {
        for ($index = 0; $index -lt $Node.Count; $index++) {
            Find-SourceFields $Node[$index] $Table "$Path/$index" $Found
        }
    }
}

# Use filename-only filtering; compressed JSON must never be printed as search output.
$pattern = '"(skills|skill|godskill|skillId|skillIds|initSkill|transSkillId)"\s*:'
if (Get-Command rg -ErrorAction SilentlyContinue) {
    $paths = @(rg -l $pattern $tableDirectory -g '*.json')
} else {
    $paths = @(Get-ChildItem -LiteralPath $tableDirectory -Filter '*.json' |
        Where-Object { Select-String -LiteralPath $_.FullName -Pattern $pattern -Quiet } |
        ForEach-Object FullName)
}
foreach ($path in ($paths | Sort-Object)) {
    $name = [IO.Path]::GetFileNameWithoutExtension($path)
    if ($name -in $excludedTables) { continue }
    $found = [Collections.Generic.HashSet[int]]::new()
    Find-SourceFields (Read-Table $name) $name '' $found
    $sourceTables[$name] = [ordered]@{
        count = $found.Count
        classification = $(if ($name -eq 'AiCfgClient') { 'ai-reference-candidate' }
            elseif ($name -eq 'SkillLevelConfig') { 'role-learning' }
            elseif ($name -eq 'SkillBaseConfig') { 'client-initial-or-transform-candidate' }
            else { 'grant-candidate-requires-source-system' })
    }
    $target = if ($name -eq 'AiCfgClient') { ,$aiRoots } else { ,$playerRoots }
    foreach ($id in $found) { [void]$target.Add($id) }
}

<# Extract integer links from explicit array fields, without guessing the meaning of args. #>
function Integer-Array($Node) {
    @($Node | Where-Object { $_ -is [ValueType] } | ForEach-Object { [int]$_ })
}

$skillLinks = @{}
$effectLinks = @{}
foreach ($key in $skills.Keys) {
    $row = $skills[$key]
    $skillLinks[[int]$key] = [ordered]@{
        skills = @(Integer-Array (@($row.otherSkills) + @($row.passsiveSkills)) | Sort-Object -Unique)
        effects = @(Integer-Array (@($row.selfEff) + @($row.tarEff) + @($row.otarEff)) | Sort-Object -Unique)
    }
}
foreach ($key in $effects.Keys) {
    $row = $effects[$key]
    $emitted = @(Integer-Array $row.setAreaSkill)
    # These typed fields refer to a skill; other numeric args remain visible, unclassified evidence.
    if ([int]$row.type -in @(19, 22) -and $row.args -is [System.Collections.IDictionary] -and
        $skills.Contains("$($row.args.a)")) {
        $emitted += [int]$row.args.a
    }
    $effectLinks[[int]$key] = [ordered]@{
        skills = @($emitted | Sort-Object -Unique)
        effects = @(Integer-Array (@($row.otherBuffs) + @($row.unionBuff)) | Sort-Object -Unique)
    }
}
$reachableSkills = [Collections.Generic.HashSet[int]]::new()
$reachableEffects = [Collections.Generic.HashSet[int]]::new()
$queue = [Collections.Generic.Queue[string]]::new()
foreach ($id in $playerRoots) { $queue.Enqueue("s:$id") }
while ($queue.Count -gt 0) {
    $parts = $queue.Dequeue().Split(':')
    $id = [int]$parts[1]
    $isSkill = $parts[0] -eq 's'
    if ($isSkill) {
        if (-not $skills.Contains("$id") -or -not $reachableSkills.Add($id)) { continue }
        $links = $skillLinks[$id]
    } else {
        if (-not $effects.Contains("$id") -or -not $reachableEffects.Add($id)) { continue }
        $links = $effectLinks[$id]
    }
    foreach ($next in $links.skills) { $queue.Enqueue("s:$next") }
    foreach ($next in $links.effects) { $queue.Enqueue("e:$next") }
}

$levelRows = [Collections.Generic.List[object]]::new()
foreach ($slot in ($levels.Keys | Sort-Object { [int]$_ })) {
    foreach ($level in ($levels[$slot].Keys | Sort-Object { [int]$_ })) {
        foreach ($job in ($levels[$slot][$level].Keys | Sort-Object { [int]$_ })) {
            foreach ($branch in ($levels[$slot][$level][$job].Keys | Sort-Object { [int]$_ })) {
                $row = $levels[$slot][$level][$job][$branch]
                $levelRows.Add([ordered]@{
                    key = "$slot/$level/$job/$branch"; name = $row.skillName
                    skills = @(Integer-Array $row.skill); godSkills = @(Integer-Array $row.godskill)
                    cost = $row.cost; godCost = $row.godcost; sourceHint = $row.studyStr
                    ordinaryUi = $row.skillDesc; godUi = $row.godDesc
                    attributes = $row.attr; godAttributes = $row.godAttr
                    permanentStatus = 'current-ui-merged-by-SkillPermanentAttributeHelper'
                    deferredUi = [ordered]@{ evolve = $row.evolveDesc; awaken = $row.wareDesc }
                    revisions = [ordered]@{ normal = $row.revSkill; god = $row.godrevSkill }
                })
            }
        }
    }
}

$inventory = foreach ($id in ($skills.Keys | Sort-Object { [int]$_ })) {
    $row = $skills[$id]
    $description = $descriptions["$($row.desc)"]
    $number = [int]$id
    $scope = if ($playerRoots.Contains($number)) { 'grant-candidate' }
        elseif ($reachableSkills.Contains($number)) { 'dependency-candidate' }
        elseif ($aiRoots.Contains($number)) { 'ai-candidate' } else { 'unclassified' }
    [ordered]@{
        id = $number; name = $description.name; ui = $description.desc
        scope = $scope
        sources = @(if ($sourcePaths.ContainsKey($number)) { $sourcePaths[$number] })
        calcType = $(if ($row.Contains('calcType')) { $row.calcType } else { $null })
        castType = $row.castType; targetType = $row.targetType
        args = $row.args; passive = $row.passive; rev = $row.rev
        teleport = $row.teleport; castCost = $row.castCost
        children = $skillLinks[$number].skills; effects = $skillLinks[$number].effects
        catalogStatus = 'registered-from-pinned-json'
        executionStatus = 'requires-runtime-audit'
        wireStatus = 'requires-handler-evidence'
    }
}
$effectInventory = foreach ($id in ($effects.Keys | Sort-Object { [int]$_ })) {
    $row = $effects[$id]
    [ordered]@{
        id = [int]$id; type = $row.type; args = $row.args; states = $row.states
        duration = $row.duration; interval = $row.interval; overlayType = $row.overlayType
        group = $row.group; isBuff = $row.isBuff
        skills = $effectLinks[[int]$id].skills; effects = $effectLinks[[int]$id].effects
        reachableCandidate = $reachableEffects.Contains([int]$id)
        executionStatus = 'requires-runtime-audit'
    }
}
$coverage = [ordered]@{
    schemaVersion = 1
    source = 'pinned-client-json'
    mainBundle = 'captures/objects/95/9589ea2b96a06fcff0190e214b810ad210505ecf9a4909e9cb911628e846cf03.js'
    scopeNote = 'Candidate references are not grants; unexplored args, summon templates and source systems remain dependencies.'
    coverageNote = 'Registration never implies execution, wire support or runtime verification.'
    counts = [ordered]@{
        skills = $skills.Count; effects = $effects.Count; skillSlots = $levels.Count
        roleLevelRows = $levelRows.Count; grantCandidateRoots = $playerRoots.Count
        aiCandidateRoots = $aiRoots.Count; reachableCandidateSkills = $reachableSkills.Count
        reachableCandidateEffects = $reachableEffects.Count
    }
    sourceTables = $sourceTables
    roleLearning = @($levelRows)
    skills = @($inventory)
    effects = @($effectInventory)
}
$rulePath = Join-Path $OutputDirectory 'skill-rules.json'
$rules = if (Test-Path -LiteralPath $rulePath) {
    Get-Content -LiteralPath $rulePath -Raw | ConvertFrom-Json -AsHashtable
} else { [ordered]@{ schemaVersion = 1 } }
# Keep runtime business rules owned by their implementing modules during subsequent exports.
$rules['permanentAttributes'] = [ordered]@{
    status = 'implemented-from-current-role-ui'
    implementation = 'Game/Skill/SkillPermanentAttributeHelper.cs'
    source = 'SkillLevelConfig/index/level/job/subJob'
    activeFields = @('skillDesc', 'godDesc')
    deferredFields = @('evolveDesc', 'wareDesc')
    ordinary = 'Apply attr, then replace the same skill attribute with explicit permanent UI values.'
    god = 'Add godAttr, then replace ordinary permanent UI values with current god UI values.'
    percentage = 'Basis points, preserved per source for RoleAttrHelper; never combined or multiplied here.'
    excluded = @('temporary-skill-cutting', 'summon-inherited-cutting', 'unearned-evolution', 'unearned-awakening')
    sponsor = 'Only tiers 1/2 retain capture-proven cutting gated by sponsorship and learning; later slots use the common UI path.'
}
$rules['catalog'] = [ordered]@{
    tool = 'tools/Export-SkillCoverage.ps1'
    coverage = 'Data/skill-coverage.json'
    runtimeAudit = 'requires separate handler capability evidence; this export does not start or test the server'
}
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$rules | ConvertTo-Json -Depth 30 | Set-Content -LiteralPath $rulePath -Encoding utf8
$coverage | ConvertTo-Json -Depth 40 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'skill-coverage.json') -Encoding utf8
[pscustomobject]$coverage.counts
