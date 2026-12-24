using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>雷池禁地：26601 主城放四个守护兽入口 NPC，26611~26614 各是一间守护兽BOSS房。</summary>
/// <remarks>
/// 客户端 LeichijindiPanel 逐格读 LeichijindiConfig[1..4] 的 levelTypeParam（类型199、分支1~4、上限20）
/// 显示「XX凝体阶数 x/20」，并按 iFb.getFbMonsterData(fbId,boss).relieveTime 显示「已复活 / N秒后复活」。
/// 因此服务端只需要两件事：每间房恰好一只本房守护兽，以及 S1/16 回真实复生时间。
/// </remarks>
internal static class LeichijindiHelper
{
    /// <summary>主城副本号（InstanceConfig 26601，四个守护兽 NPC 92564~92568 所在的公共图）。</summary>
    internal const int CenterFbId = 26601;

    /// <summary>四间守护兽BOSS房的副本号，顺序与 LeichijindiConfig 的 1~4 行一致。</summary>
    internal static readonly int[] BossFbIds = [26611, 26612, 26613, 26614];

    /// <summary>判断副本号是否属于守护兽BOSS房。</summary>
    /// <param name="fbId">副本/场景号。</param><returns>是四间BOSS房之一时为真。</returns>
    internal static bool IsBossFb(int fbId) => fbId is >= 26611 and <= 26614;

    /// <summary>判断副本号是否为主城。</summary>
    /// <param name="fbId">副本/场景号。</param><returns>主城为真。</returns>
    internal static bool IsCenterFb(int fbId) => fbId == CenterFbId;

    /// <summary>按副本号取该房守护兽模板编号。</summary>
    /// <param name="config">固定客户端配置。</param><param name="fbId">副本号。</param>
    /// <returns>配置的 boss 编号；未配置时为0。</returns>
    internal static int BossId(GameConfig config, int fbId)
    {
        if (!IsBossFb(fbId))
            return 0;
        foreach (JsonProperty row in config.Table("LeichijindiConfig").EnumerateObject())
            if ((int)CombatEffectHelper.Number(row.Value, "fbId") == fbId)
                return (int)CombatEffectHelper.Number(row.Value, "boss");
        return 0;
    }

    /// <summary>守护兽击杀后的复活秒数，取该房 InstanceConfig.reliveWait（分钟）。</summary>
    /// <param name="config">固定客户端配置。</param><param name="fbId">副本号。</param>
    /// <returns>复活秒数；未配置时为0。</returns>
    internal static int RespawnSeconds(GameConfig config, int fbId)
    {
        if (!IsBossFb(fbId))
            return 0;
        if (!config.TryEntry("InstanceConfig", fbId, out JsonElement instance))
            return 0;
        return (int)CombatEffectHelper.Number(instance, "reliveWait") * 60;
    }

    /// <summary>面板与守护兽头像所需的静态资源路径，开服后台预取免去首次打开等补下载。</summary>
    /// <param name="config">固定客户端配置。</param><returns>去重后的 h32 路径集合。</returns>
    internal static IReadOnlyList<string> ResourceWarmupPaths(GameConfig config)
    {
        List<string> paths = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        JsonElement monsters = config.Table("MonstersConfig");
        JsonElement items = config.Table("ItemConfig");
        JsonElement money = config.Table("MoneyConfig");
        foreach (JsonProperty row in config.Table("LeichijindiConfig").EnumerateObject())
        {
            int boss = (int)CombatEffectHelper.Number(row.Value, "boss");
            if (boss <= 0 || !monsters.TryGetProperty(
                    boss.ToString(CultureInfo.InvariantCulture), out JsonElement monster))
                continue;
            int head = (int)CombatEffectHelper.Number(monster, "head");
            if (head > 0)
                Add($"/h32/0/res/monsterHead/monhead{head}.png");
            if (!monster.TryGetProperty("award", out JsonElement awards) ||
                awards.ValueKind != JsonValueKind.Array)
                continue;
            foreach (JsonElement award in awards.EnumerateArray())
            {
                int type = (int)CombatEffectHelper.Number(award, "type");
                int id = (int)CombatEffectHelper.Number(award, "id");
                if (id <= 0)
                    continue;
                JsonElement table = type == 1 ? items : money;
                if (!table.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement entry))
                    continue;
                int icon = (int)CombatEffectHelper.Number(entry, "icon", id);
                if (icon > 0)
                    Add($"/h32/0/res/item/{icon}.png");
            }
        }
        return paths;

        void Add(string path)
        {
            if (seen.Add(path))
                paths.Add(path);
        }
    }
}
