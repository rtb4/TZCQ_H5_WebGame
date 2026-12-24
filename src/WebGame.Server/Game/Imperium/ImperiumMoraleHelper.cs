using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 皇图霸业士气加成（HelpInfoConfig 288、ItemConfig 150917/TeQuanConfig 544、ImperiumBaseConfig.attackBonus）：
/// 攻城值 = 派出兵力 × 士气加成（客户端 147/27 defenderBonusPct 与 147/24 moraleValue 同源，
/// 单位 100=1%，客户端 ImperialCityInfoWin.updateMorale 以 Math.floor(defenderBonusPct/100)+"%" 显示）。
/// 士气由进攻方生命值（派兵角色 Hp）与对应城池守将生命值（ImperiumPublicInfo.Defenders.Hp；无任命守将/初始守将
/// 无配置生命值时按基础 100%）对比计算：ImperiumBaseConfig.attackBonus 三段
/// [[低段下限,低段上限,低阈值],[中段1,1,0],[高段下限,高段上限,高阈值]]：
/// 攻方生命值低于守将（defenderHp-attackerHp≥低阈值）进入低段，在低阈值至 downLimitD1 之间由低段上限线性降到下限；
/// 攻方生命值高于守将（attackerHp-defenderHp≥高阈值）进入高段，在高阈值至 upLimitD2 之间由高段下限线性升到上限；
/// 中间区间为 1.0（100%）。战令/赛季特权 544「士气暴涨」（TeQuanConfig[544].specAttr type=574，客户端
/// SpecialAttrType.ImperialTroopAdd）生效时，士气加成下限提升至 125%（12500）；未拥有时按低段最低下限（50%）。
/// 归属加成（占领保护期）由 ImperiumBelongHelper 在占领时写入 belongAddTime 并在保护期内为本盟叠加；
/// 断路保护已由 ImperiumBreakHelper 实现；兵力（驻军/兵力补充）系统已由 ImperiumTroopsHelper 实现（secondRecover/limitTroops/每日24点超限清零/征兵令/147-1 lastRecoverTime）。
/// </summary>
internal static class ImperiumMoraleHelper
{
    /// <summary>100% 士气（客户端 defenderBonusPct 单位：100=1%）。</summary>
    public const int BasePct = 10000;

    /// <summary>拥有 150917/544 特权（specAttr 574 ImperialTroopAdd）后的士气下限 125%。</summary>
    public const int PrivilegeFloorPct = 12500;

    /// <summary>TeQuanConfig[544].specAttr 与客户端 SpecialAttrType.ImperialTroopAdd。</summary>
    public const int MoraleSpecialAttrType = 574;

    /// <summary>150917 道具激活的皇图霸业士气暴涨特权编号。</summary>
    public const int MoralePrivilegeId = 544;

    /// <summary>解析后的 attackBonus 分段参数。</summary>
    public readonly record struct MoraleConfig(
        double LowMin, double LowMax, double LowThreshold,
        double MidValue,
        double HighMin, double HighMax, double HighThreshold,
        double DownLimitD1, double UpLimitD2)
    {
        public bool Valid => LowMin > 0 && LowMax >= LowMin && HighMin > 0 && HighMax >= HighMin &&
            MidValue > 0 && DownLimitD1 > LowThreshold && UpLimitD2 > HighThreshold;
    }

    /// <summary>读取 ImperiumBaseConfig.attackBonus 三段与 downLimitD1/upLimitD2；配置缺失或非法时返回默认配置。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>士气分段配置。</returns>
    public static MoraleConfig ReadConfig(GameConfig config)
    {
        MoraleConfig fallback = new(0.5, 0.9, 500, 1.0, 1.1, 1.5, -500, 6500, 26000);
        if (config is null)
            return fallback;
        JsonElement row = config.Table("ImperiumBaseConfig");
        double[][] tiers = new double[3][];
        if (!row.TryGetProperty("attackBonus", out JsonElement bonus) || bonus.ValueKind != JsonValueKind.Array ||
            bonus.GetArrayLength() != 3)
            return fallback;
        for (int index = 0; index < 3; index++)
        {
            JsonElement tier = bonus[index];
            if (tier.ValueKind != JsonValueKind.Array || tier.GetArrayLength() != 3)
                return fallback;
            tiers[index] = new double[3];
            for (int column = 0; column < 3; column++)
            {
                if (!tier[column].TryGetDouble(out double value) || !double.IsFinite(value))
                    return fallback;
                tiers[index][column] = value;
            }
        }
        double down = Double(row, "downLimitD1", fallback.DownLimitD1);
        double up = Double(row, "upLimitD2", fallback.UpLimitD2);
        MoraleConfig parsed = new(
            tiers[0][0], tiers[0][1], tiers[0][2],
            tiers[1][0],
            tiers[2][0], tiers[2][1], tiers[2][2],
            down, up);
        return parsed.Valid ? parsed : fallback;
    }

    /// <summary>
    /// 判断角色是否拥有生效的士气暴涨特权（TeQuanConfig[544].specAttr 574&gt;0，与客户端
    /// ImperialCityInfoWin.updateMorale 的 getSpecialAttrByType(ImperialTroopAdd)&gt;0 同源）。
    /// </summary>
    /// <param name="role">角色事实。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>拥有生效特权时为 true。</returns>
    public static bool HasMoralePrivilege(RoleInfo role, GameConfig config)
    {
        if (role is null || config is null)
            return false;
        return PrivilegeHelper.SpecialAttributes(role, config).GetValueOrDefault(MoraleSpecialAttrType) > 0;
    }

    /// <summary>
    /// 计算士气加成百分比（单位 100=1%）：无有效守将生命值（defenderHp&lt;=0）或攻方生命值无效时按基础 100%
    /// （拥有 544 特权时按 125% 下限）；有守将时按 attackBonus 三段线性计算并取整到整数百分比，
    /// 最后应用下限（未拥有 544：低段下限 50%；拥有 544：125%）。
    /// </summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="attackerHp">进攻方角色生命值。</param>
    /// <param name="defenderHp">目标城池守将生命值（无玩家守将时为 0）。</param>
    /// <param name="hasMoralePrivilege">是否拥有 544 士气暴涨特权。</param>
    /// <returns>士气加成百分比，单位 100=1%（例如 10000=100%，12500=125%）。</returns>
    public static int CalculatePct(GameConfig config, double attackerHp, double defenderHp,
        bool hasMoralePrivilege)
    {
        MoraleConfig cfg = ReadConfig(config);
        double coef;
        if (!double.IsFinite(attackerHp) || attackerHp <= 0 || !double.IsFinite(defenderHp) || defenderHp <= 0)
        {
            coef = 1.0;
        }
        else
        {
            double diff = attackerHp - defenderHp;
            double lowEnter = -Math.Abs(cfg.LowThreshold);
            double highEnter = Math.Abs(cfg.HighThreshold);
            if (diff <= lowEnter)
            {
                // 攻方生命值低于守将：d=-|低阈值| 时为低段上限，d<=-downLimitD1 时为低段下限。
                double span = cfg.DownLimitD1 - Math.Abs(cfg.LowThreshold);
                if (span <= 0 || diff <= -cfg.DownLimitD1)
                    coef = cfg.LowMin;
                else
                {
                    double t = (diff + cfg.DownLimitD1) / span;
                    coef = cfg.LowMin + (cfg.LowMax - cfg.LowMin) * Math.Clamp(t, 0, 1);
                }
            }
            else if (diff >= highEnter)
            {
                // 攻方生命值高于守将：d=+|高阈值| 时为高段下限，d>=upLimitD2 时为高段上限。
                double span = cfg.UpLimitD2 - Math.Abs(cfg.HighThreshold);
                if (span <= 0 || diff >= cfg.UpLimitD2)
                    coef = cfg.HighMax;
                else
                {
                    double t = (diff - highEnter) / span;
                    coef = cfg.HighMin + (cfg.HighMax - cfg.HighMin) * Math.Clamp(t, 0, 1);
                }
            }
            else
            {
                coef = cfg.MidValue;
            }
        }
        int percent = (int)Math.Round(coef * 100d, MidpointRounding.AwayFromZero);
        percent = Math.Clamp(percent, 1, 1000);
        if (hasMoralePrivilege)
            percent = Math.Max(percent, PrivilegeFloorPct / 100);
        else
            percent = Math.Max(percent, (int)Math.Round(cfg.LowMin * 100d,
                MidpointRounding.AwayFromZero));
        return percent * 100;
    }

    /// <summary>按士气加成折算到达攻城值：派出兵力 × 士气百分比 / 100%（四舍五入，至少 1）。</summary>
    /// <param name="troops">派出兵力（costTroops×次数）。</param>
    /// <param name="moralePct">士气百分比（单位 100=1%；旧记录 0 视为 100%）。</param>
    /// <returns>折算后的攻城值。</returns>
    public static int ApplyMorale(int troops, int moralePct)
    {
        if (troops <= 0)
            return 0;
        int pct = moralePct > 0 ? moralePct : BasePct;
        long value = ((long)troops * pct + BasePct / 2) / BasePct;
        return (int)Math.Clamp(value, 1, 10000000);
    }

    /// <summary>147/24 moraleValue 整数百分比显示（Math.floor(pct/100)，旧记录 0 视为 100）。</summary>
    /// <param name="moralePct">士气百分比（单位 100=1%）。</param>
    /// <returns>整数百分比（如 125）。</returns>
    public static int DisplayPercent(int moralePct) => Math.Max(1, (moralePct > 0 ? moralePct : BasePct) / 100);

    /// <summary>只读诊断：士气公式配置、特权依据与当前生效规则。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>可序列化诊断对象。</returns>
    public static object Status(GameConfig config)
    {
        MoraleConfig cfg = ReadConfig(config);
        return new
        {
            implemented = true,
            unit = "defenderBonusPct/moraleValue 单位 100=1%（10000=100%，12500=125%）；客户端显示 Math.floor(defenderBonusPct/100)+'%'",
            formula = new
            {
                basis = "HelpInfoConfig 288：攻城值=派出的兵力×士气加成；士气加成由进攻方与城池守将双方生命值对比计算；攻方生命值高出守将越多士气越高，反之越低",
                attackBonus = new object[]
                {
                    new { tier = "low", min = cfg.LowMin, max = cfg.LowMax, threshold = cfg.LowThreshold },
                    new { tier = "mid", value = cfg.MidValue, threshold = 0 },
                    new { tier = "high", min = cfg.HighMin, max = cfg.HighMax, threshold = cfg.HighThreshold }
                },
                downLimitD1 = cfg.DownLimitD1,
                upLimitD2 = cfg.UpLimitD2,
                rule = "diff=attackerHp-defenderHp；diff<=-|低阈值| 低段：diff 从 -|低阈值| 到 -downLimitD1 线性由低段上限降到下限（再低封底下限）；diff>=|高阈值| 高段：diff 从 |高阈值| 到 upLimitD2 线性由高段下限升到上限（再高封顶上限）；中间为 1.0（100%）；无有效守将生命值（defenderHp<=0）或攻方生命值无效按 100% 基准",
                rounding = "系数×100 四舍五入为整数百分比，再乘 100 写入 defenderBonusPct/moraleValue 单位；到达攻城值=派出兵力×士气百分比/100% 四舍五入（至少 1）",
                notConsumedConfigFields = "piecewisePoint/multiplyD1/addD1/multiplyD2/addD2/upLimitD1/downLimitD2 等字段未参与本公式，未臆造其含义"
            },
            privilege = new
            {
                privilegeId = MoralePrivilegeId,
                itemId = 150917,
                specialAttrType = MoraleSpecialAttrType,
                floorPct = PrivilegeFloorPct,
                rule = "拥有生效的 TeQuanConfig[544].specAttr 574（150917 自动使用激活，客户端 SpecialAttrType.ImperialTroopAdd）时士气下限提升至 125%（12500）；未拥有时低段下限为 attackBonus 低段下限（50%）",
                clientConsumer = "ImperialCityInfoWin.updateMorale：Math.floor(defenderBonusPct/100)+'%' 着色（>=100% 绿色否则红色）；getSpecialAttrByType(574)>0 显示士气暴涨图标"
            },
            onlineBasis = "本地 1460 配置 ImperiumBaseConfig.attackBonus/downLimitD1/upLimitD2、HelpInfoConfig 288、ItemConfig 150917、TeQuanConfig 544、客户端 ImperialCityInfoWin.updateMorale/ImperialDispatchLogItem/ImperialCityDispatchItem；未登录线上 9377 抓包核对实际数值"
        };
    }

    private static double Double(JsonElement row, string name, double fallback) =>
        row.TryGetProperty(name, out JsonElement value) && value.TryGetDouble(out double result) &&
        double.IsFinite(result) ? result : fallback;
}
