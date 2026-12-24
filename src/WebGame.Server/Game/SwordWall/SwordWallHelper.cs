using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>剑气长城本服承载、配置卡及持久化设置规则，不把本地布置伪装成原服刷新表。</summary>
/// <remarks>r226：C3/53 墓碑召唤卷轴（useType=54 resurrection）扩展为 FunctionCardConfig 全 30 类通用卡；
/// 剑气长城 36 图保持既有 index/入口/提醒规则，其他地图按当前死亡 BOSS 实体（monsterId+坐标）提前复生。</remarks>
internal static class SwordWallHelper
{
    /// <summary>仅测试进程用于降低墓碑召唤卷轴对应 BOSS 实例生命，验证真实击杀→墓碑→C3/53 提前复生；正式不设置。</summary>
    internal const string TestHpEnvironment = "WEBGAME_SWORDWALL_TEST_HP";
    /// <summary>按场景保存的离线生成布局，只读加载，不在开服扫描采集会话。</summary>
    private static readonly Lazy<JsonDocument> Layout = new(() => JsonDocument.Parse(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "sword-wall-layout.json"))));

    /// <summary>识别固定客户端36个剑气长城场景及对应副本，不能扩大到同号段其他地图。</summary>
    /// <param name="instance">副本号。</param><param name="scene">场景号。</param>
    /// <returns>精确属于本次本服公共承载目录为真。</returns>
    internal static bool IsMap(int instance, int scene) =>
        instance == scene + 225000 && (scene is >= 36207 and <= 36233 or >= 36238 and <= 36246);

    /// <summary>提供配置加载器使用的固化入口，返回后仍须按真实网格再次验证。</summary>
    /// <param name="instance">副本号。</param><param name="scene">场景号。</param>
    /// <returns>离线工具生成的真实网格位置。</returns>
    internal static (int X, int Y) ConfiguredEntry(int instance, int scene)
    {
        if (!IsMap(instance, scene))
            throw new GameplayException("目标不是剑气长城。");
        JsonElement row = Layout.Value.RootElement.GetProperty("scenes").GetProperty(Key(scene));
        if (row.GetProperty("instanceId").GetInt32() != instance)
            throw new InvalidDataException("剑气长城入口副本关联错误。");
        JsonElement point = row.GetProperty("entry");
        return (point[0].GetInt32(), point[1].GetInt32());
    }

    /// <summary>取得该场景唯一对应BOSS模板；模板编号不表示实例数量。</summary>
    /// <param name="config">固定配置。</param><param name="instance">副本号。</param>
    /// <param name="scene">场景号。</param><returns>真实BOSS模板号。</returns>
    internal static int BossId(GameConfig config, int instance, int scene)
    {
        if (!IsMap(instance, scene))
            throw new GameplayException("该场景不是剑气长城。");
        return config.Table("SwordWallSubConfig").EnumerateObject().Select(pair => pair.Value)
            .Single(row => row.GetProperty("scene")[0].GetInt32() == scene &&
                row.GetProperty("scene")[1].GetInt32() == instance).GetProperty("boosId").GetInt32();
    }

    /// <summary>返回已经固化并由当前网格再次核对的落点，缺born时采用本地最大连通区中心。</summary>
    /// <param name="map">准确场景。</param><returns>有效网格落点。</returns>
    internal static (int X, int Y) Entry(SceneInfo map)
    {
        if (!IsMap(map.InstanceId, map.SceneId))
            throw new GameplayException("目标不是剑气长城。");
        (int x, int y) = ConfiguredEntry(map.InstanceId, map.SceneId);
        if (!map.IsWalkable(x, y))
            throw new InvalidDataException("剑气长城固化入口已不符合当前地图网格。");
        return (x, y);
    }

    /// <summary>核对本服公共入口及真实条件和前置，cross只对这36图按本地规则承载。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定配置。</param>
    /// <param name="map">准确目标。</param><param name="condition">原生一基条件组，零为任一满足。</param>
    internal static void ValidateEntry(RoleInfo role, GameConfig config, SceneInfo map, int condition)
    {
        _ = Entry(map);
        // 复用既有条件执行器只校验资格，不借用火龙自身的成长或奖励规则。
        MapEntryHelper.ValidateDragonEntry(config, role, map, condition);
    }

    /// <summary>读取FunctionCard准确类别及子类，查询不得用零值卡伪造成功。</summary>
    /// <param name="config">固定配置。</param><returns>按类别子类排序的全部合法卡。</returns>
    internal static JsonElement[] Cards(GameConfig config) =>
        config.Table("FunctionCardConfig").EnumerateObject().SelectMany(type =>
            type.Value.EnumerateObject().Select(sub => sub.Value))
            .OrderBy(row => Number(row, "type")).ThenBy(row => Number(row, "subType")).ToArray();

    /// <summary>按实际道具和怪物范围选择复生卡，不能由客户端覆盖扣费资源。</summary>
    /// <param name="config">固定配置。</param><param name="item">请求卡道具。</param>
    /// <param name="monster">真实墓碑怪物。</param><returns>唯一对应配置。</returns>
    internal static JsonElement Card(GameConfig config, int item, int monster)
    {
        JsonElement card = Cards(config).FirstOrDefault(row => row.GetProperty("itemCost").EnumerateArray()
            .Any(cost => Number(cost, "type") == 1 && Number(cost, "id") == item) &&
            row.GetProperty("idRange").EnumerateArray().Any(range =>
                monster >= range[0].GetInt32() && monster <= range[1].GetInt32()));
        return card.ValueKind == JsonValueKind.Object
            ? card : throw new GameplayException("该召唤卷不能复生此BOSS。");
    }

    /// <summary>判断怪物模板是否属于 FunctionCardConfig 任一 BOSS 复生范围（30 类卷轴的 idRange）。</summary>
    /// <param name="config">固定配置。</param><param name="monster">怪物模板号。</param><returns>任一卡范围包含该怪物时为真。</returns>
    internal static bool IsCardMonster(GameConfig config, int monster) =>
        Cards(config).Any(row => row.GetProperty("idRange").EnumerateArray().Any(range =>
            monster >= range[0].GetInt32() && monster <= range[1].GetInt32()));

    /// <summary>读取模板是否禁止在当前场景生成墓碑；隐藏墓碑时客户端无法选中最接近墓碑发起 C3/53。</summary>
    /// <param name="config">固定配置。</param><param name="monster">怪物模板号。</param><returns>hideSceneTombstone=1 时为真。</returns>
    internal static bool HidesSceneTombstone(GameConfig config, int monster) =>
        config.TryEntry("MonstersConfig", monster, out JsonElement template) &&
        Number(template, "hideSceneTombstone") == 1;

    /// <summary>测试进程降低墓碑召唤卷轴对应 BOSS 实例生命的覆盖值；未设置或非法返回 null，正式运行不设置。</summary>
    /// <returns>正整数测试生命值或空。</returns>
    internal static int? TestMonsterHp()
    {
        string? text = Environment.GetEnvironmentVariable(TestHpEnvironment)?.Trim();
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int hp) && hp > 0
            ? hp : null;
    }

    /// <summary>读取已保存的当日或永久卡次数，不为日界重复写库。</summary>
    /// <param name="role">角色事实。</param><param name="card">准确卡配置。</param>
    /// <param name="day">固定业务日。</param><returns>当前周期使用次数。</returns>
    internal static int CardUsed(RoleInfo role, JsonElement card, int day)
    {
        string key = CardKey(card);
        return Number(card, "isDayReset") == 1 &&
            role.Game.Counters.GetValueOrDefault(key + ":day") != day ? 0 :
            role.Game.Counters.GetValueOrDefault(key + ":count");
    }

    /// <summary>同次候选内扣卷并增加次数，主包和乾坤袋沿统一消耗，仓库不自动扣除。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="card">已验证卡配置。</param><param name="day">同次操作固定日。</param>
    internal static void ConsumeCard(RoleInfo role, GameConfig config, JsonElement card, int day)
    {
        int used = CardUsed(role, card, day);
        if (used < 0 || used >= Number(card, "maxCount"))
            throw new GameplayException("该召唤卷本周期使用次数已满。");
        RewardHelper.Consume(role, config, RewardHelper.Read(card.GetProperty("itemCost")));
        string key = CardKey(card);
        role.Game.Counters[key + ":day"] = day;
        role.Game.Counters[key + ":count"] = checked(used + 1);
    }

    /// <summary>校验召唤卡周期和提醒事实，不将损坏次数回退为零或重新开放配额。</summary>
    /// <param name="role">正在加载或提交的独立角色。</param><param name="config">固定卡及提醒配置。</param>
    internal static void Validate(RoleInfo role, GameConfig config)
    {
        JsonElement[] cards = Cards(config);
        foreach (var pair in role.Game.Counters.Where(pair =>
                     pair.Key.StartsWith("boss-card:", StringComparison.Ordinal)))
        {
            string[] parts = pair.Key.Split(':');
            if (parts.Length != 4 || !int.TryParse(parts[1], out int type) ||
                !int.TryParse(parts[2], out int subType) || parts[3] is not ("count" or "day") ||
                pair.Value < 0)
                throw new InvalidDataException("BOSS召唤卡存档键或数值无效。");
            JsonElement card = cards.FirstOrDefault(row => Number(row, "type") == type &&
                Number(row, "subType") == subType);
            if (card.ValueKind != JsonValueKind.Object ||
                parts[3] == "count" && pair.Value > Number(card, "maxCount") ||
                parts[3] == "day" && !DateOnly.TryParseExact(Key(pair.Value), "yyyyMMdd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                throw new InvalidDataException("BOSS召唤卡存档周期或配额无效。");
            if (parts[3] == "count" &&
                !role.Game.Counters.ContainsKey(CardKey(card) + ":day"))
                throw new InvalidDataException("BOSS召唤卡次数缺少所属业务日。");
        }
        foreach (var pair in role.Game.Counters.Where(pair =>
                     pair.Key.StartsWith("boss-reminder:", StringComparison.Ordinal)))
        {
            string[] parts = pair.Key.Split(':');
            if (parts.Length != 4 || !int.TryParse(parts[1], out int instance) ||
                !int.TryParse(parts[2], out int scene) || !int.TryParse(parts[3], out int boss) ||
                pair.Value is not (0 or 1))
                throw new InvalidDataException("BOSS提醒存档键或开关无效。");
            try { ValidateReminder(config, instance, scene, boss); }
            catch (GameplayException ex)
            {
                throw new InvalidDataException("BOSS提醒引用不属于固定配置。", ex);
            }
        }
    }

    /// <summary>验证提醒引用属于固定目录，禁止任意编号污染角色存档。</summary>
    /// <param name="config">固定配置。</param><param name="instance">副本号。</param>
    /// <param name="scene">场景号。</param><param name="boss">模板号。</param>
    internal static void ValidateReminder(GameConfig config, int instance, int scene, int boss)
    {
        if (!config.Table("BossReminderConfig").TryGetProperty(Key(instance), out JsonElement scenes) ||
            !scenes.TryGetProperty(Key(scene), out JsonElement entry) ||
            !entry.GetProperty("bossIds").EnumerateArray().Any(id => id.GetInt32() == boss))
            throw new GameplayException("BOSS复生提醒引用无效。");
    }

    /// <summary>构造每个准确模板的独立提醒键，值零显式保留关闭事实。</summary>
    /// <param name="instance">副本。</param><param name="scene">场景。</param><param name="boss">模板。</param>
    /// <returns>稳定持久化键。</returns>
    internal static string ReminderKey(int instance, int scene, int boss) =>
        $"boss-reminder:{instance}:{scene}:{boss}";

    /// <summary>读取可选整数。</summary><param name="entry">配置。</param><param name="field">字段。</param>
    /// <returns>缺省零。</returns>
    internal static int Number(JsonElement entry, string field) =>
        entry.TryGetProperty(field, out JsonElement value) ? value.GetInt32() : 0;

    /// <summary>生成与区域设置无关的JSON键。</summary><param name="value">整数。</param><returns>键。</returns>
    private static string Key(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>生成卡使用事实作用域。</summary><param name="card">配置。</param><returns>稳定键。</returns>
    private static string CardKey(JsonElement card) =>
        $"boss-card:{Number(card, "type")}:{Number(card, "subType")}";
}
