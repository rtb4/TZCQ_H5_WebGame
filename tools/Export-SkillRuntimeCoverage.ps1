<#
.SYNOPSIS
Export static player skill closure capability without compiling or running the server.
.DESCRIPTION
Mirrors the current registry, effect and summon prechecks. Acceptance is not runtime proof.
#>
[CmdletBinding()]
param([string] $RepositoryRoot = (Split-Path -Parent $PSScriptRoot))

$ErrorActionPreference = 'Stop'
$tableDirectory = Join-Path $RepositoryRoot 'analysis/baidu-121549018/decoded-config/tables'

<# Load only pinned local tables; never contact the game service. #>
function Read-Table([string] $Name) {
    Get-Content -Raw -LiteralPath (Join-Path $tableDirectory "$Name.json") | ConvertFrom-Json -AsHashtable
}

<# Match the runtime integer helper's absent-field fallback. #>
function Number($Node, [string] $Name, [int] $Fallback = 0) {
    if ($Node -is [Collections.IDictionary] -and $Node.Contains($Name)) { return [int]$Node[$Name] }
    return $Fallback
}

<# Ignore missing arrays instead of treating a PowerShell null as effect zero. #>
function Numbers($Node) {
    foreach ($value in $Node) { if ($value -is [ValueType]) { [int]$value } }
}

$skills = Read-Table 'SkillsConfig'
$effects = Read-Table 'EffectsConfig'
$monsters = Read-Table 'MonstersConfig'
$ais = Read-Table 'AiCfgClient'
$levels = Read-Table 'SkillLevelConfig'
$composites = @(81130000,185130000,86010000,86020000,85020000,88010000,185050000,
    87050000,184090000,88090000,186110000,185140000,50054000,50055000)
$specials = @(84130000,184130000,1995000,20150000,20150001,20150002)
$normalTypes = @(0,1,2,3,4,6,8,9,10,14,15,16,17,21,22,23,24,25,26,27,28,29,30,31,32,33)
$checkingFields = [Collections.Generic.HashSet[int]]::new()

<# Mirror LinkedCombatEffects, including controller application/removal effects. #>
function Linked-Effects($Definition) {
    # 冰脉的移速附属项沿运行时准确白名单展开，不能把所有效果passive当成联合效果。
    $id = Number $Definition 'id'
    if ($id -eq 86050000) { 86050001 }
    if ($id -eq 186050000) { 186050001 }
    Numbers $Definition.unionBuff
    Numbers $Definition.otherBuffs
    if ((Number $Definition 'type') -eq 15) {
        foreach ($field in @('c','d')) {
            $child = Number $Definition.args $field
            if ($child -gt 0) { $child }
        }
    }
}

<# Inspect a summon-free AI candidate before recursively checking its execution closure. #>
function Contains-Summon([int] $SkillId, [int[]] $Path = @()) {
    if ($Path.Count -ge 8 -or $Path -contains $SkillId -or -not $skills.Contains("$SkillId")) { return $true }
    $definition = $skills["$SkillId"]
    if ((Number $definition 'calcType' -1) -eq 8) { return $true }
    foreach ($field in @('selfEff','tarEff','otarEff')) {
        foreach ($effectId in (Numbers $definition[$field])) {
            if ($effects.Contains("$effectId") -and (Effect-Contains-Summon $effectId @())) { return $true }
        }
    }
    foreach ($field in @('otherSkills','passsiveSkills')) {
        foreach ($child in (Numbers $definition[$field])) {
            if (Contains-Summon $child ($Path + $SkillId)) { return $true }
        }
    }
    return $false
}

<# Follow only the same linked effect paths used by the runtime summon guard. #>
function Effect-Contains-Summon([int] $EffectId, [int[]] $Path) {
    if ($Path.Count -ge 32 -or $Path -contains $EffectId -or -not $effects.Contains("$EffectId")) { return $true }
    $definition = $effects["$EffectId"]
    if (@(5,13) -contains (Number $definition 'type')) { return $true }
    foreach ($child in (Linked-Effects $definition)) {
        if (Effect-Contains-Summon $child ($Path + $EffectId)) { return $true }
    }
    return $false
}

<# Require a real template and at least one supported, nonrecursive AI skill. #>
function Check-Summon([int] $TemplateId) {
    if (-not $monsters.Contains("$TemplateId")) { return "missing-summon-template:$TemplateId" }
    $template = $monsters["$TemplateId"]
    if ($template.attrs -isnot [array]) { return "invalid-summon-attrs:$TemplateId" }
    $aiId = Number $template 'ai'
    if (-not $ais.Contains("$aiId") -or $ais["$aiId"].skills -isnot [array]) { return "missing-summon-ai:$TemplateId/$aiId" }
    foreach ($baseSkill in (Numbers $ais["$aiId"].skills)) {
        $candidate = $baseSkill + (Number $template 'skillLevel')
        if (-not (Contains-Summon $candidate @()) -and (Check-Skill $candidate @()) -eq '') { return '' }
    }
    return "no-executable-summon-ai:$TemplateId"
}

<# Mirror ordinary effect rejection reasons, preserving the shared 32-item visited set. #>
function Check-OrdinaryEffect([int] $EffectId, $Visited) {
    if (-not $Visited.Add($EffectId)) { return '' }
    if ($Visited.Count -gt 32) { return "effect-depth:$EffectId" }
    if (-not $effects.Contains("$EffectId")) { return "missing-effect:$EffectId" }
    $definition = $effects["$EffectId"]
    if (-not $definition.Contains('args') -or (Number $definition 'duration') -lt 0 -or
        (Number $definition 'interval') -lt 0) { return "invalid-effect:$EffectId" }
    $effectType = Number $definition 'type'
    if ($definition.args -isnot [Collections.IDictionary] -and
        -not (@(0,14) -contains $effectType -and $definition.args -is [array])) { return "invalid-effect-args:$EffectId" }
    if ($normalTypes -notcontains $effectType) { return "unsupported-effect-type:$effectType(id=$EffectId)" }
    if ($effectType -eq 22 -and -not $skills.Contains("$(Number $definition.args 'a')")) { return "missing-replacement-skill:$EffectId" }
    $children = @(Linked-Effects $definition)
    if ($effectType -eq 24 -and (Number $definition.args 'a') -gt 0) { $children += Number $definition.args 'a' }
    foreach ($child in $children) {
        $reason = Check-OrdinaryEffect $child $Visited
        if ($reason -ne '') { return "$EffectId>$reason" }
    }
    return ''
}

<# Mirror field checks with a separate recursion path, matching the runtime thread-local guard. #>
function Check-Field([int] $EffectId) {
    if ($checkingFields.Count -ge 8 -or -not $checkingFields.Add($EffectId)) { return "field-cycle-or-depth:$EffectId" }
    try {
        $definition = $effects["$EffectId"]
        if ($definition.args -isnot [Collections.IDictionary] -or
            (Number $definition 'duration') -lt 0 -or (Number $definition 'interval') -lt 0) {
            return "invalid-field:$EffectId"
        }
        $fieldType = Number $definition 'type'
        if ($fieldType -eq 7) {
            if ((Number $definition 'duration') -gt 0) { return '' }
            return "invalid-area-duration:$EffectId"
        }
        if ($fieldType -eq 19) {
            if ((Number $definition 'duration') -le 0 -or (Number $definition 'interval') -le 0) {
                return "invalid-field-timer:$EffectId"
            }
            return (Check-Skill (Number $definition.args 'a') @())
        }
        $rate = 1.0
        if ($definition.args.Contains('f')) { $rate = [double]$definition.args.f }
        $templateId = Number $definition.args 'a'
        if (-not [double]::IsFinite($rate) -or $rate -lt 0 -or
            ((Number $definition 'duration') -le 0 -and [double]$definition.args.b -le 0) -or
            -not $monsters.Contains("$templateId") -or
            (Number $monsters["$templateId"] 'type') -ne 6) { return "invalid-field-template:$EffectId" }
        $template = $monsters["$templateId"]
        $aiId = Number $template 'ai'
        if (-not $ais.Contains("$aiId") -or $ais["$aiId"].skills -isnot [array] -or
            $ais["$aiId"].skills.Count -eq 0) { return "missing-field-ai:$EffectId" }
        foreach ($baseSkill in (Numbers $ais["$aiId"].skills)) {
            $reason = Check-Skill ($baseSkill + (Number $template 'skillLevel')) @()
            if ($reason -ne '') { return "$EffectId>$reason" }
        }
        return ''
    }
    finally {
        [void]$checkingFields.Remove($EffectId)
    }
}

<# Match the runtime's special summon and field entries before ordinary effects. #>
function Check-Effect([int] $EffectId) {
    if (-not $effects.Contains("$EffectId")) { return "missing-effect:$EffectId" }
    $definition = $effects["$EffectId"]
    if (@(7,13,19) -contains (Number $definition 'type')) { return (Check-Field $EffectId) }
    if ((Number $definition 'type') -eq 5) { return (Check-Summon (Number $definition.args 'b')) }
    return (Check-OrdinaryEffect $EffectId ([Collections.Generic.HashSet[int]]::new()))
}

<# Check registry, cost, rev and self/target dependencies using the actual player root IDs. #>
function Check-Skill([int] $SkillId, [int[]] $Path) {
    if ($Path.Count -ge 8 -or $Path -contains $SkillId) { return "skill-cycle-or-depth:$SkillId" }
    if (-not $skills.Contains("$SkillId")) { return "missing-skill:$SkillId" }
    $definition = $skills["$SkillId"]
    $calc = Number $definition 'calcType' 1
    $supported = @(0,1,5,9,11) -contains $calc -or
        ($calc -eq 2 -and @(82051000,87080000) -contains $SkillId) -or
        ($calc -eq 12 -and $SkillId -eq 84141000) -or $specials -contains $SkillId
    if ($calc -eq 6) { $supported = $composites -contains $SkillId }
    if (@(83160000,82160000,81160000,10090000) -contains $SkillId) { $supported = @(0,1) -contains $calc }
    if (-not $supported) { return "unsupported-calc:$calc(skill=$SkillId)" }
    if ($definition.Contains('castCost')) {
        $cost = $definition.castCost
        if ($cost -isnot [Collections.IDictionary] -or [double]$cost.value -lt 0 -or
            ([double]$cost.value -ne 0 -and @(1,2,3,4) -notcontains (Number $cost 'type'))) { return "unsupported-cost:$SkillId" }
    }
    if ($definition.Contains('rev')) {
        $rev = $definition.rev
        if ($rev -isnot [Collections.IDictionary] -or -not $rev.Contains('rate') -or
            $rev.rate -lt 0 -or $rev.rate -gt 10000 -or $rev.attrs -isnot [array]) { return "invalid-rev:$SkillId" }
        $mp = 0L
        foreach ($attribute in $rev.attrs) {
            $attributeType = Number $attribute 'type'
            if (@(1,197) -notcontains $attributeType -or -not $attribute.Contains('value') -or
                [double]$attribute.value -lt 0) { return "unsupported-rev:$SkillId" }
            if ($attributeType -eq 1) {
                $mp += [long]$attribute.value
                if ($mp -gt [int]::MaxValue -or [double]$attribute.value -ne [long]$attribute.value) { return "invalid-rev-mp:$SkillId" }
            }
        }
    }
    foreach ($field in @('selfEff','tarEff','otarEff')) {
        if ($definition.Contains($field) -and $definition[$field] -isnot [array]) { return "invalid-effect-list:$SkillId/$field" }
        foreach ($effectId in (Numbers $definition[$field])) {
            $reason = Check-Effect $effectId
            if ($reason -ne '') { return "$SkillId>$reason" }
        }
    }
    # 神话炽焰连击从准确UI规则补充灼烧，亦须检查真实效果能力而不能只查主技能。
    if ($SkillId -eq 85010000) {
        $reason = Check-Effect 185060000
        if ($reason -ne '') { return "$SkillId>$reason" }
    }
    # 固定客户端使用拼写为passsiveSkills的定向被动依赖，需与运行时闭包保持同口径。
    foreach ($field in @('otherSkills','passsiveSkills')) {
        if ($definition.Contains($field) -and $definition[$field] -isnot [array]) { return "invalid-children:$SkillId/$field" }
        foreach ($child in (Numbers $definition[$field])) {
            $reason = Check-Skill $child ($Path + $SkillId)
            if ($reason -ne '') { return "$SkillId>$reason" }
        }
    }
    return ''
}

$sources = @{}
$mechanismReferences = [Collections.Generic.List[object]]::new()
$uiRuleAudit = [Collections.Generic.List[object]]::new()
# 所有叶项都保留原文，不再仅导出带rev引用的111项；调用存在仍不代表实机验收。
$ruleMethods = @{
    '7/3/3'=@('OutgoingDamageBonus','CooldownMilliseconds')
    '7/2/1'=@('ChargeProbability')
    '7/2/3'=@('EffectProbability')
    '8/2/2'=@('CriticalTargetEffect'); '8/2/3'=@('OutgoingDamageBonus')
    '8/3/2'=@('AttackCoefficient'); '8/3/3'=@('PurplePoisonHealthReduction')
    '9/3/3'=@('PoisonMaxStacks','EffectDuration')
    '9/3/1'=@('SummonDurationMilliseconds')
    '10/1/2'=@('RepeatCriticalFire'); '10/2/3'=@('ShieldDefenseBonus')
    '12/2/2'=@('CombustionCriticalDamageBonus'); '12/3/3'=@('RedPoisonDamageBonus')
    '13/2/1'=@('CooldownMilliseconds'); '13/2/2'=@('CriticalRateBonus')
    '13/3/1'=@('SummonAttributeValue'); '13/3/2'=@('DispelCount','CleansingDamageBonus')
    '13/3/3'=@('OutgoingDamageBonus','IncomingPoisonReduction')
    '14/2/1'=@('ChargeProbability'); '14/2/2'=@('NearDeathProtection','PhoenixCriticalRateBonus')
    '15/3/1'=@('SummonAttributeValue','SummonDamageBonus'); '15/3/2'=@('EffectDuration','EffectProbability')
    '15/3/3'=@('OutgoingDamageBonus','EffectProbability'); '16/1/1'=@('DragonAttributeMultiplier')
    '16/1/3'=@('CurrentHpExecutionRate'); '16/2/2'=@('OutgoingDamageBonus')
    '16/2/3'=@('ResetsCooldowns'); '16/3/1'=@('CooldownMilliseconds')
    '16/3/2'=@('AfterCastProtection'); '110/0/0'=@('CooldownMilliseconds')
    '113/0/0'=@('CloneCount')
}
# 附属机制有独立处理器时列出真实入口，不能仅记录数值助手就宣称已接执行链。
$mechanismHandlers = @{
    '10/2/3'=@('Game/Combat/CombatShieldSlowHandler.cs:RegisterMagicShieldSlowAsync')
    '10/3/3'=@('Game/Skill/Effects/CombatEffectUiHandler.cs:ApplyPoisonSpreadMovementAsync')
    '11/3/1'=@('Game/Skill/SkillSummonHandler.cs:SummonSnapshot','Game/Skill/SkillThreatHandler.cs:RefreshMonsterThreat')
    '11/3/2'=@('Game/Combat/CombatEffectUiRules.cs:RecoveryAmount')
    '12/1/3'=@('Game/Skill/SkillThreatHandler.cs:ConsumeHiddenStrikeAsync','Game/Skill/SkillThreatHandler.cs:RefreshMonsterThreat')
    '13/1/1'=@('Game/Skill/SkillMovementHandler.cs:PullSkillTargetAsync')
    '15/3/3'=@('Game/Skill/SkillControlHandler.cs:AdvanceRoleSkillFearOwnedAsync',
        'Game/Skill/SkillControlHandler.cs:AdvanceMonsterSkillFearOwnedAsync',
        'Game/Skill/SkillControlHandler.cs:AdvanceSummonSkillFearOwnedAsync')
    '16/3/1'=@('Game/Skill/SkillSummonHandler.cs:AdvanceSkillSummonOwnedAsync')
    '113/0/0'=@('Game/Skill/Scripts/LightningCloneSkillScript.cs:Start','Game/Skill/Scripts/Common/CM_20150000.cs:Start')
}
$ruleGaps = @{
    '10/3/1'='神话召唤攻击大幅提高未给数值。'
    '11/3/1'='神话反伤未给数值；嘲讽、切割与减伤须按召唤实际行为验收。'
    '12/1/3'='普通破隐与仇恨已接；神话三印引爆未找到明确子技能参数，群攻首次必暴范围仍需证据。'
    '12/3/2'='神圣火符群体伤害和治疗说明明确，但未找到godrev264对应范围、数量及友方目标资格参数。'
    '13/2/1'='神话速度大幅提高未给数值。'
    '14/1/2'='神话免死减伤持续时间未给出。'
    '14/2/1'='魔爆术真实技能号未确认；仅雷电术10%充能已按明确技能号接入。'
    '15/1/2'='神话旋风暴率未给具体数值。'
    '15/1/3'='神话降低目标对己伤害的概率和时长未给出。'
    '15/3/2'='神话大幅伤害未给具体倍率。'
    '16/2/2'='以准确效果185060000识别灼烧；其他火雨或持续伤害是否属于灼烧须有独立依据。'
    '16/3/1'='神话五连已分段，弹射顺序与是否去重未确认。'
}
# 基础神话没有准确战斗参数，保留该缺口而不从闭包accepted反推触发已实现。
foreach ($basicSlot in 1..4) {
    foreach ($basicJob in 1..3) {
        $ruleGaps["$basicSlot/$basicJob/0"]='基础神话godrevSkill缺少明确战斗参数和客户端消费者，当前只接入学习事实及永久属性。'
    }
}
$localRules = @{
    '10/2/3'='神话攻速反制绑定被攻击时的真实盾实例，换盾、破盾、离场或死亡即失效；多个来源不叠加。'
    '15/3/3'='恐惧每五次本实体100ms回调随机走一合法邻格，期间禁止主动攻击；节奏属于本地规则。'
}
$serverRoot = Join-Path $RepositoryRoot 'src/WebGame.Server'
$helperPath = Join-Path $serverRoot 'Game/Skill/SkillUiRuleHelper.cs'
$helperText = Get-Content -Raw -LiteralPath $helperPath
$codeFiles = @(Get-ChildItem -LiteralPath (Join-Path $serverRoot 'Game') -Recurse -Filter '*.cs')
$callerRows = @(foreach ($match in [regex]::Matches($helperText, 'public static \w+ (\w+)\(')) {
    $method = $match.Groups[1].Value
    $calls = @(Select-String -LiteralPath $codeFiles.FullName -Pattern "SkillUiRuleHelper\.$method\(" |
        ForEach-Object { "$([IO.Path]::GetRelativePath($serverRoot, $_.Path).Replace('\','/')):$($_.LineNumber)" })
    [ordered]@{ method=$method; status=$(if ($calls.Count -gt 0) {'has-caller'} else {'no-external-caller'}); callers=$calls }
})
$leafCount = 0
foreach ($slot in $levels.Keys) {
    foreach ($level in $levels[$slot].Keys) {
        foreach ($job in $levels[$slot][$level].Keys) {
            foreach ($branch in $levels[$slot][$level][$job].Keys) {
                $leafCount++
                $leaf = $levels[$slot][$level][$job][$branch]
                $ruleKey = "$slot/$job/$branch"
                $uiRuleAudit.Add([ordered]@{
                    source="$slot/$level/$job/$branch"
                    skill=@(Numbers $leaf.skill); godskill=@(Numbers $leaf.godskill)
                    attr=$leaf.attr; godAttr=$leaf.godAttr
                    skillDesc=$leaf.skillDesc; godDesc=$leaf.godDesc
                    revSkill=$leaf.revSkill; godrevSkill=$leaf.godrevSkill
                    permanentRule='SkillPermanentAttributeHelper: structured attrs and explicit permanent descriptions'
                    supplementalMethods=@($ruleMethods[$ruleKey] | Where-Object { $_ })
                    mechanismHandlers=@($mechanismHandlers[$ruleKey] | Where-Object { $_ })
                    executionRule='SkillRegistry + skill/effect/summon/field closure; inspect roots and caller audit'
                    unresolved=$ruleGaps[$ruleKey]
                    localRule=$localRules[$ruleKey]
                    auditStatus='static-directory-and-caller-audit-only; gameplay-unverified'
                })
                # These references are not skill IDs and are not proven by execution closure acceptance.
                if ($leaf.Contains('revSkill') -or $leaf.Contains('godrevSkill')) {
                    $mechanismReferences.Add([ordered]@{
                        source="$slot/$level/$job/$branch"
                        revSkill=$leaf.revSkill
                        godrevSkill=$leaf.godrevSkill
                        skill=@(Numbers $leaf.skill)
                        godskill=@(Numbers $leaf.godskill)
                        skillDesc=$leaf.skillDesc
                        godDesc=$leaf.godDesc
                        auditStatus='requires-ui-rule-and-caller-audit'
                    })
                }
                foreach ($field in @('skill','godskill')) {
                    foreach ($skillId in (Numbers $leaf[$field])) {
                        if (-not $sources.ContainsKey($skillId)) { $sources[$skillId] = [Collections.Generic.List[string]]::new() }
                        $sources[$skillId].Add("$slot/$level/$job/$branch/$field")
                    }
                }
            }
        }
    }
}
$rows = @(foreach ($skillId in ($sources.Keys | Sort-Object)) {
    $reason = Check-Skill $skillId @()
    [ordered]@{ id=$skillId; status=$(if ($reason -eq '') {'accepted'} else {'rejected'})
        reason=$reason; sources=@($sources[$skillId] | Sort-Object) }
})
$rejected = @($rows | Where-Object { $_.status -eq 'rejected' })
$report = [ordered]@{
    schemaVersion=2; source='SkillLevelConfig/slot/level/job/subJob/skill+godskill'
    scope='Static capability precheck only. No build, server execution, packet or gameplay verification.'
    counts=[ordered]@{ levelLeaves=$leafCount; uiAuditLeaves=$uiRuleAudit.Count; uniqueRoots=$rows.Count; accepted=$rows.Count-$rejected.Count; rejected=$rejected.Count }
    implementation=@('SkillRegistry.CanCreate','NetworkEngine.CanExecuteSkillClosure','CombatEffectUnsupportedReason','CanCreateSkillSummonTemplate')
    knownAuditLimits=@('otarEff is checked but distinct runtime target semantics remain unverified'
        'revSkill and godrevSkill references are listed separately and are not covered by root closure checks'
        'accepted roots still need target, passive event, timeline and gameplay verification'
        'this mirrors pinned table values, not arbitrary malformed JSON fuzzing')
    levelMechanismReferences=@($mechanismReferences | Sort-Object { $_.source })
    levelUiRuleAudit=@($uiRuleAudit | Sort-Object { $_.source })
    helperInvocationAudit=$callerRows
    roots=$rows
    rejectionReasons=@($rejected | Group-Object { $_.reason } | ForEach-Object {
        [ordered]@{reason=$_.Name; count=$_.Count; rootIds=@($_.Group | ForEach-Object { $_.id }) }
    })
}
$report | ConvertTo-Json -Depth 30 | Set-Content -LiteralPath (Join-Path $RepositoryRoot 'src/WebGame.Server/Data/skill-runtime-coverage.json') -Encoding utf8
[pscustomobject]$report.counts
