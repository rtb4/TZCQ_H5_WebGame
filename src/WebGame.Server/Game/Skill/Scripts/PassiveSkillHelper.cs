using System.Text.Json;

namespace WebGame.Server;

/// <summary>明确登记被动事件，本服cond0命中、1受击、2暴击、10击杀、13有效状态检查。
/// 至尊龙鼓 63005000..63005005 与暴怒/狂暴余震的 passive.cond=2 对应 SkillEventKind.CriticalHit。
/// 未登记的 subCond=7、cond=12（治疗龙珠）保持关闭，不臆造原服语义。</summary>
internal static class PassiveSkillHelper
{
    /// <summary>查找当前事件符合条件的真实已学被动；由宿主进行唯一一次概率判定并提交冷却。</summary>
    /// <param name="context">角色与目标效果快照。</param><param name="skillEvent">权威事件。</param>
    /// <returns>带概率、冷却和目标策略的候选；未知条件保持不触发。</returns>
    public static IReadOnlyList<PassiveSkillTrigger> Candidates(SkillContext context, SkillEvent skillEvent)
    {
        List<PassiveSkillTrigger> result = [];
        foreach (int id in context.LearnedSkillIds.Order())
        {
            // 六艺按当前最高件数档生效；高档技能存在时不能把低档8%/16%重复叠加。
            if (id == 17301000 && (context.LearnedSkillIds.Contains(17302000) ||
                context.LearnedSkillIds.Contains(17303000)) ||
                id == 17302000 && context.LearnedSkillIds.Contains(17303000))
                continue;
            // 两个复活技能共用同一套减伤效果；同一套生肖同时登记时只消费一次。
            if (id == 31300002 && context.LearnedSkillIds.Contains(31300001))
                continue;
            // 专属击杀刷新由宿主或根脚本消费，不能经通用被动路径重复触发。
            if (id is 183160000 or 182160000 or 181160000 or 181120000)
                continue;
            // 圣龙之魂由统一承伤候选按当前UI在首击前执行，不能受击后再次施加旧JSON149。
            if (id is >= 17130001 and <= 17130050)
                continue;
            if (id == skillEvent.SkillId ||
                !TryCandidate(context, id, skillEvent, out PassiveSkillTrigger? trigger))
                continue;
            result.Add(trigger!);
        }
        return result;
    }

    /// <summary>全局与定向附加共用事件、子条件及冷却验证；此处不消耗概率或根去重。</summary>
    /// <param name="context">真实来源与事件目标快照。</param><param name="id">候选技能编号。</param>
    /// <param name="skillEvent">已经结算的事件。</param><param name="trigger">满足条件的候选。</param>
    /// <returns>具备已实现的触发条件时为真。</returns>
    public static bool TryCandidate(SkillContext context, int id, SkillEvent skillEvent,
        out PassiveSkillTrigger? trigger)
    {
        trigger = null;
        // 实时四种乘区每次命中只消费一次，禁止通用被动再次应用旧tarEff。
        if (AstrolabeHelper.IsCombatSkill(id))
            return false;
        // 剑魂UI仅对真实玩家切割；怪物、宝宝与分身不能触发这组独立被动。
        if (id is >= 70811 and <= 70819 && !skillEvent.TargetIsPlayer)
            return false;
        // 仙阶控制是对真实玩家的PK压制，普通怪物和召唤物不能代替该目标。
        if (StrongerPkMechanicsHelper.IsHeavenThunder(id) && !skillEvent.TargetIsPlayer)
            return false;
        // 六艺效果只允许命中真实玩家，怪物、宝宝和分身均不能触发。
        if (id is (17301000 or 17302000 or 17303000) && !skillEvent.TargetIsPlayer)
            return false;
        // 八奇技前四件的配置s1=8是怪物目标规则，不是飞剑数量门槛。
        if (id is (16910001 or 16920001 or 16930001 or 16940001) && !skillEvent.TargetIsMonster)
            return false;
        // 被动候选每一下命中都要逐个已学技能检查，必须走编号索引查表，不能线性扫描整张技能表。
        if (!context.Config.TryEntry("SkillsConfig", id, out JsonElement entry) ||
            !entry.TryGetProperty("passive", out JsonElement passive) ||
            passive.ValueKind != JsonValueKind.Object)
            return false;
        int condition = ConfiguredSkillScript.Int(passive, "cond");
        // 即使其他来源错误携带同号技能，也不能提前获得尚未解锁的剑修里程碑。
        if (id is >= 53090001 and <= 53090004 &&
            !DragonSwordHelper.IsPassiveUnlocked(context.Source, id))
            return false;
        bool matches = condition switch
        {
            0 => skillEvent.Kind == SkillEventKind.Hit,
            1 => skillEvent.Kind == SkillEventKind.Damaged,
            2 => skillEvent.Kind == SkillEventKind.CriticalHit,
            10 => skillEvent.Kind == SkillEventKind.Kill,
            13 => skillEvent.Kind == SkillEventKind.StateCheck,
            6 => skillEvent.Kind == SkillEventKind.BeforeDeath,
            21 or 31 => skillEvent.Kind == SkillEventKind.Revived,
            15 => ConfiguredSkillScript.Int(passive, "subCond") == 21
                ? skillEvent.Kind == SkillEventKind.StateCheck : skillEvent.Kind == SkillEventKind.CriticalHit,
            35 => skillEvent.Kind == SkillEventKind.ComboHit,
            36 => skillEvent.Kind == SkillEventKind.ChargeGained,
            44 => skillEvent.Kind == SkillEventKind.DoubleCritical,
            46 => skillEvent.Kind == SkillEventKind.TimeRewind,
            _ => false
        };
        // 这两组准确原石ID的UI一级即生效，旧sub16不能误判成飞剑数量门槛。
        bool subcondition = id switch
        {
            // 剑修当前UI不要求飞剑；回血使用严格低于30%的真实生命门槛。
            53090001 => context.Source.Hp > 0 && context.Source.HpMax > 0 &&
                (decimal)context.Source.Hp * 10000 < (decimal)context.Source.HpMax * 3000,
            53090002 or 53090003 or 53090004 => true,
            // 本书的s1=8为客户端目标过滤规则，不是要求八柄飞剑。
            50053000 => skillEvent.TargetIsMonster,
            _ => ThanosSkillHelper.IgnoresLegacySubcondition(id) ||
                MatchesSubcondition(context, passive, skillEvent)
        };
        if (!matches || !subcondition ||
            id == 89120000 && context.OwnedSummonCount <= 0 ||
            context.Source.Combat.PassiveEnds.GetValueOrDefault(id) > context.Now)
            return false;
        int rate = Math.Clamp(ConfiguredSkillScript.Int(passive, "rate", 10000), 0, 10000);
        // 圣言力量通过revSkill启用原本关闭的火符回血，只认可准确分支的学习事实。
        if (id == 87080000 && SkillUiRuleHelper.Has(context.Source, context.Config, 10, 3, 2))
            rate = 10000;
        // 炽焰连击只消费火球术本身的真实暴击，其他技能暴击不能借本槽位触发小炎爆。
        if (id == 85060000 && skillEvent.SkillId == 85010000 &&
            SkillUiRuleHelper.Has(context.Source, context.Config, 8, 2, 2))
            rate = 10000;
        if (rate == 0 || condition == 13 && HasAllSelfEffects(context, entry))
            return false;
        int descId = ConfiguredSkillScript.Int(entry, "desc", id);
        int cooldown = context.Config.TryEntry("SkillsDescConfig", descId, out JsonElement description)
            ? Math.Max(0, ConfiguredSkillScript.Int(description, "cd")) : 0;
        if (condition == 13)
            cooldown = Math.Max(1000, cooldown);
        bool self = StrongerPkMechanicsHelper.TargetsSelf(entry, condition);
        trigger = new(id, rate, cooldown, self ? context.SourceHandle : skillEvent.TargetHandle, condition);
        return true;
    }

    /// <summary>验证已实现的子条件，未知服务端判定保持关闭。</summary>
    /// <param name="context">来源和目标快照。</param><param name="passive">被动条件。</param>
    /// <param name="skillEvent">权威事件分类。</param>
    /// <returns>已确认条件满足时为true。</returns>
    private static bool MatchesSubcondition(SkillContext context, JsonElement passive, SkillEvent skillEvent)
    {
        int sub = ConfiguredSkillScript.Int(passive, "subCond");
        int id = ConfiguredSkillScript.Int(passive, "s1");
        int threshold = ConfiguredSkillScript.Int(passive, "s2", 1);
        return sub switch
        {
            0 => true,
            2 => skillEvent.Kind == SkillEventKind.CriticalHit,
            // 生肖无敌按真实受击后的生命比例判定，严格低于配置阈值。
            1 => context.Source.Hp > 0 && context.Source.HpMax > 0 &&
                (decimal)context.Source.Hp * 10000 < (decimal)context.Source.HpMax * id,
            4 => (context.TargetEffects.TryGetValue(id, out int stacks) ? stacks : 0) >= threshold,
            6 => context.Source.Combat.Effects.Values.Any(effect =>
                effect.Id == id && effect.ExpiresAt > context.Now && effect.Stacks >= threshold),
            // s1和s2为万分比生命上下界；decimal乘法保留整数比较且支持高生命，不溢出long。
            12 => context.Source.HpMax > 0 && (decimal)context.Source.Hp * 10000 <= (decimal)context.Source.HpMax * id &&
                  (decimal)context.Source.Hp * 10000 >= (decimal)context.Source.HpMax * threshold,
            16 => context.FlyingSwordCount >= id,
            17 => skillEvent.TargetIsMonster && (id == 10 || !skillEvent.TargetIsBoss),
            21 => new[] { 88050000, 88060000, 88100000 }.All(poison =>
                context.TargetEffects.TryGetValue(poison, out int count) && count >= 6),
            22 => context.MovementMilliseconds >= id,
            23 => StrongerPkMechanicsHelper.MeetsFirstSwordCondition(context, passive),
            28 => CelestialDharmakayaCombatHelper.TargetControlled(context),
            35 => CelestialDharmakayaCombatHelper.MatchesForm(context, id),
            _ => false
        };
    }

    /// <summary>检查自身常驻效果是否全部存在，目标光环不在此处伪造为已同步。</summary>
    /// <param name="context">角色快照。</param><param name="entry">技能配置。</param>
    /// <returns>至少有一个自身效果且均有效时为true。</returns>
    private static bool HasAllSelfEffects(SkillContext context, JsonElement entry)
    {
        if (!entry.TryGetProperty("selfEff", out JsonElement effects) ||
            effects.ValueKind != JsonValueKind.Array || effects.GetArrayLength() == 0)
            return false;
        return effects.EnumerateArray().All(id => context.Source.Combat.Effects.Values.Any(effect =>
            effect.Id == id.GetInt32() && effect.ExpiresAt > context.Now));
    }
}

/// <summary>宿主消费一次概率后，才设置PassiveEnds并调用脚本，不能直接将候选当成成功。</summary>
/// <param name="SkillId">已学被动技能编号。</param><param name="Probability">万分比概率。</param>
/// <param name="CooldownMilliseconds">成功触发后的独立被动冷却。</param>
/// <param name="TargetHandle">目标策略选择结果，执行前须再次验证。</param><param name="Condition">原始事件条件。</param>
internal sealed record PassiveSkillTrigger(int SkillId, int Probability, int CooldownMilliseconds,
    long TargetHandle, int Condition);
