using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 智能辅助（客户端 AiSecretaryCC，系统80 SmallFunc 的168/169/170）。
/// 30元绑定即 AddUpConfig[48][1]（payId=368，rmb=30，tequan=[256]），
/// 购买后激活体验卡256，普通端绑定持续10天、支付宝端30天（Lang.aiAssistantTips2/6）。
/// </summary>
internal static class AiAssistHelper
{
    /// <summary>PackageID.SmallFunc。</summary>
    internal const int SystemId = 80;
    /// <summary>SpecialConfType.aiAssistant，普通端（tequan=[256]）使用的体验卡编号。</summary>
    internal const int PrivilegeId = 256;
    /// <summary>支付宝端 AddUpConfig[118][1].tequan 的体验卡编号。</summary>
    internal const int AlipayPrivilegeId = 447;
    /// <summary>普通端 AddUpConfig 分组（客户端 AiSecretaryCC.type=48）。</summary>
    internal const int NormalConfigType = 48;
    /// <summary>支付宝端分组（AiSecretaryCC.alipayType=118）。</summary>
    internal const int AlipayConfigType = 118;
    /// <summary>灵符货币编号，与 AddUpConfig.cost 同口径。</summary>
    internal const int LingFu = 33;
    /// <summary>自动开红包特权：TeQuanConfig[30].specAttr=[{type:83,value:1}]，配置里只有这张卡给出83。</summary>
    internal const int AutoOpenRedPacketPrivilege = 30;
    /// <summary>SpecialAttrType.autoOpenRedPacket，客户端据此自动下发120自动开红包请求。</summary>
    internal const int AutoOpenRedPacketAttr = 83;

    internal const string ActKey = "ai-assist:act";
    internal const string RenewKey = "ai-assist:renew";
    internal const string DailyDayKey = "ai-assist:daily-day";

    /// <summary>识别购买参数：param = 10000*分组 + 档位，档位固定为1。</summary>
    /// <param name="type">充值类型，必须为 addUpRecharge(12)。</param><param name="param">客户端业务参数。</param>
    /// <returns>属于智能辅助30元档时为真。</returns>
    internal static bool IsProduct(int type, int param) =>
        type == 12 && param % 10000 == 1 && param / 10000 is NormalConfigType or AlipayConfigType;

    /// <summary>由购买参数取 AddUpConfig 分组。</summary>
    /// <param name="param">客户端业务参数。</param><returns>48或118。</returns>
    internal static int ConfigType(int param) => param / 10000;

    /// <summary>读取该分组的唯一档位配置。</summary>
    /// <param name="config">固定客户端配置。</param><param name="configType">AddUpConfig 分组。</param>
    /// <returns>档位对象。</returns>
    internal static JsonElement Gift(GameConfig config, int configType) =>
        config.Entry("AddUpConfig", configType)
            .GetProperty("1");

    /// <summary>已完成的阶段数（客户端 round = actCnt + 1）。</summary>
    /// <param name="role">角色事实。</param><returns>已领取的阶段数。</returns>
    internal static int ActCount(RoleInfo role) => Math.Max(0, role.Game.Counters.GetValueOrDefault(ActKey));

    /// <summary>已续费次数，客户端用它判断是否还能再次绑定。</summary>
    /// <param name="role">角色事实。</param><returns>购买次数。</returns>
    internal static int RenewCount(RoleInfo role) => Math.Max(0, role.Game.Counters.GetValueOrDefault(RenewKey));

    /// <summary>当日是否已领取每日奖励。</summary>
    /// <param name="role">角色事实。</param><returns>今日已领时为真。</returns>
    internal static bool DailyAwarded(RoleInfo role) =>
        role.Game.Counters.GetValueOrDefault(DailyDayKey) == ItemUseCountHelper.CurrentDay();

    /// <summary>智能辅助当前是否处于绑定有效期（普通端256或支付宝端447仍在有效期）。</summary>
    /// <param name="role">角色事实。</param><returns>有效时为真。</returns>
    internal static bool Bound(RoleInfo role) =>
        PrivilegeHelper.HasActive(role, PrivilegeId) || PrivilegeHelper.HasActive(role, AlipayPrivilegeId);

    /// <summary>当日阶段配置；阶段数超出配置时沿用最后一个。</summary>
    /// <param name="config">固定客户端配置。</param><param name="role">角色事实。</param>
    /// <returns>AITequanActive 的当前阶段。</returns>
    internal static JsonElement Stage(GameConfig config, RoleInfo role)
    {
        JsonElement stages = config.Table("TeQuanMiscConfig").GetProperty("AITequanActive");
        int index = Math.Min(ActCount(role), stages.GetArrayLength() - 1);
        return stages[index];
    }

    /// <summary>购买成功后激活体验卡并发放档位奖励。</summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="configType">AddUpConfig 分组。</param>
    internal static void Grant(RoleInfo role, GameConfig config, int configType)
    {
        JsonElement gift = Gift(config, configType);
        // 普通端提示“绑定持续10天”，支付宝端提示“绑定持续30天”，与 Lang 文案一致。
        int days = configType == AlipayConfigType ? 30 : 10;
        // 体验卡编号不可写死：AddUpConfig[48][1].tequan=[256]，[118][1].tequan=[447]。
        // 面板剩余时间由 C2/30 按该卡读取，写错就只绑定成功却不显示到期时间。
        bool granted = false;
        if (gift.TryGetProperty("tequan", out JsonElement cards) && cards.ValueKind == JsonValueKind.Array)
            foreach (JsonElement card in cards.EnumerateArray())
            {
                int privilege = card.GetInt32();
                if (privilege <= 0) continue;
                PrivilegeHelper.ActivateTimed(role, config, privilege, days, 1);
                granted = true;
            }
        if (!granted)
            PrivilegeHelper.ActivateTimed(role, config, PrivilegeId, days, 1);
        // 体验卡256/447本身不带任何specAttr，自动开红包由专属特权卡30（specAttr type83）提供。
        // 只发256会让客户端checkOpenRedPacket始终判定未获得特权，表现为“智能辅助不自动开红包”。
        PrivilegeHelper.ActivateTimed(role, config, AutoOpenRedPacketPrivilege, days, 1);
        if (gift.TryGetProperty("reward", out JsonElement rewards) && rewards.ValueKind == JsonValueKind.Array)
            RewardHelper.Apply(role, config, RewardHelper.Read(rewards));
        role.Game.Counters[RenewKey] = RenewCount(role) + 1;
    }

    /// <summary>领取当前阶段的每日奖励配置（按个人开服日选段）。</summary>
    /// <param name="config">固定客户端配置。</param><param name="role">角色事实。</param>
    /// <returns>该开服日区间的奖励数组。</returns>
    internal static RewardInfo[] DailyRewards(GameConfig config, RoleInfo role)
    {
        JsonElement awards = config.Table("TeQuanMiscConfig").GetProperty("AITequanDailyAward")
            .GetProperty("awards");
        foreach (JsonElement award in awards.EnumerateArray())
        {
            JsonElement range = award.GetProperty("openDay");
            int start = range[0].GetInt32(), end = range[1].GetInt32();
            if (role.PersonalOpenDay < start || role.PersonalOpenDay > end) continue;
            return RewardHelper.Read(award.GetProperty("rewards"));
        }
        return [];
    }
}
