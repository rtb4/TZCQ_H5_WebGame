using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>将瑶池四层二十图的真实UI目录、截图入口和动态小地图坐标接入统一地图目录。</summary>
internal static class YaochiFairylandHelper
{
    /// <summary>固化的五类复用地图布局；只保存静态证据，不保存运行中怪物状态。</summary>
    private static readonly Lazy<JsonDocument> Layout = new(() => JsonDocument.Parse(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "yaochi-fairyland-layout.json"))));

    /// <summary>识别已核实的瑶池仙境全部21组105层，不放开同类型的其他专属或跨服地图。</summary>
    /// <param name="instance">副本编号。</param><param name="scene">场景编号。</param>
    /// <returns>准确属于瑶池仙境198001~198105时返回真。</returns>
    internal static bool IsMap(int instance, int scene) =>
        instance is >= 198001 and <= 198105 && scene == instance - 171089;

    /// <summary>从场景实际资源选择截图入口；调用方必须检查真实阻挡网格。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instance">副本编号。</param>
    /// <param name="scene">场景编号。</param><returns>同资源复用的截图出生点。</returns>
    internal static (int X, int Y) ConfiguredEntry(GameConfig config, int instance, int scene)
    {
        JsonElement row = LayoutFor(config, instance, scene);
        JsonElement point = row.GetProperty("entry");
        return (point[0].GetInt32(), point[1].GetInt32());
    }

    /// <summary>按UI和提醒目录中的五只真实神女BOSS生成固定点，死亡后一小时复生。</summary>
    /// <param name="config">固定客户端配置。</param><param name="map">准确副本场景。</param>
    /// <returns>已核对模板、入口连通区与刷新周期的五个刷新点；范围外返回空列表。</returns>
    /// <exception cref="InvalidDataException">UI关联、怪物目录或真实网格与已确认布局不符。</exception>
    internal static IReadOnlyList<MonsterSpawn> Spawns(GameConfig config, SceneInfo map)
    {
        if (!IsMap(map.InstanceId, map.SceneId)) return [];
        JsonElement layout = LayoutFor(config, map.InstanceId, map.SceneId);
        int tab = (map.InstanceId - 198001) % 5 + 1;
        JsonElement reminder = config.Table("BossReminderConfig").GetProperty(Key(map.InstanceId))
            .GetProperty(Key(map.SceneId));
        JsonElement gainParam = reminder.GetProperty("gainParam");
        if (gainParam.GetArrayLength() < 2)
            throw new InvalidDataException($"瑶池 {map.InstanceId}/{map.SceneId} 的UI关联参数不完整。");
        // 21组入口的真实CommonNpcFbConfig组号为593..605、628..635（跳号），必须从提醒参数读取，
        // 不能再用593+layer推算；否则198021以后的高层全部关联到错误入口而拒绝刷怪。
        int uiGroup = gainParam[0].GetInt32();
        JsonElement ui = config.Table("CommonNpcFbConfig").GetProperty(Key(uiGroup)).GetProperty(Key(tab));
        if (ui.GetProperty("fbId").GetInt32() != map.InstanceId ||
            ui.GetProperty("sceneId").GetInt32() != map.SceneId || map.InstanceType != 51 ||
            reminder.GetProperty("gainId").GetInt32() != 695 ||
            gainParam[1].GetInt32() != tab)
            throw new InvalidDataException($"瑶池 {map.InstanceId}/{map.SceneId} 的UI关联无效。");

        int[] ids = map.InstanceDefinition.GetProperty("minMapShowIds").EnumerateArray()
            .Select(value => value.GetInt32()).ToArray();
        int[] noticeIds = reminder.GetProperty("bossIds").EnumerateArray().Select(value => value.GetInt32()).ToArray();
        JsonElement points = layout.GetProperty("bosses");
        if (ids.Length != 5 || ids.Distinct().Count() != 5 || points.GetArrayLength() != 5 ||
            !ids.SequenceEqual(noticeIds))
            throw new InvalidDataException($"瑶池 {map.InstanceId} 的五只BOSS目录不完整或顺序变化。");
        int respawn = Layout.Value.RootElement.GetProperty("respawnSeconds").GetInt32();
        if (respawn != 3600)
            throw new InvalidDataException("瑶池刷新周期必须与客户端一小时说明一致。");

        // 固定点只落在截图入口所在的真实连通区，不把不可达格悄悄替换成近似坐标。
        HashSet<(int X, int Y)> reachable = MonsterWarrantHelper.ReachableMapCells(map).ToHashSet();
        if (!map.HasDefaultBorn || !reachable.Contains((map.BornX, map.BornY)))
            throw new InvalidDataException($"瑶池 {map.InstanceId} 的截图入口不在可达连通区。");
        List<MonsterSpawn> result = [];
        for (int index = 0; index < ids.Length; index++)
        {
            int monsterId = ids[index], x = points[index][0].GetInt32(), y = points[index][1].GetInt32();
            JsonElement monster = config.Table("MonstersConfig").GetProperty(Key(monsterId));
            if (monster.GetProperty("type").GetInt32() != 10 || !reachable.Contains((x, y)))
                throw new InvalidDataException($"瑶池BOSS {monsterId} 类型或固定刷新坐标无效。");
            _ = MonsterHelper.MaximumHp(config, monsterId);
            // 在建立实体前验证两个阶位的完整掉落组，不能等死亡已提交才发现物品缺失。
            _ = GoddessDropGroup(config, map.InstanceId, map.SceneId, monsterId);
            result.Add(new MonsterSpawn(monsterId, x, y, 0)
            {
                Key = $"yaochi:{map.InstanceId}:{map.SceneId}:{monsterId}",
                Source = $"CommonNpcFbConfig/{uiGroup}/{tab};session-20261128-031417-77e7300c:S1/93:{map.MapName}",
                SourceKind = "captured-minimap-layout-resource-reuse", RespawnSeconds = respawn
            });
        }
        return result;
    }

    /// <summary>按怪物预览中的真实神女种类，补齐用户确认的每种相邻两个阶位。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instance">准确副本。</param>
    /// <param name="scene">准确场景。</param><param name="monsterId">本图真实BOSS模板。</param>
    /// <returns>本图BOSS的完整单件必掉候选；其他地图或模板返回空数组。</returns>
    /// <exception cref="InvalidDataException">神女种类重复、阶位不相邻或对应装备配置缺失。</exception>
    internal static int[] GoddessDropGroup(GameConfig config, int instance, int scene, int monsterId)
    {
        if (!IsMap(instance, scene) || !config.Table("InstanceConfig").GetProperty(Key(instance))
                .GetProperty("minMapShowIds").EnumerateArray().Any(value => value.GetInt32() == monsterId))
            return [];
        List<int> result = [];
        HashSet<int> positions = [];
        int rank = 0;
        JsonElement items = config.Table("ItemConfig"), equipment = config.Table("EquipConfig");
        foreach (JsonElement reward in config.Table("MonstersConfig").GetProperty(Key(monsterId))
                     .GetProperty("award").EnumerateArray())
        {
            int upperId = reward.GetProperty("id").GetInt32();
            int position = GoddessPosition(config, upperId);
            if (position == 0) continue;
            JsonElement upper = items.GetProperty(Key(upperId));
            int lowerId = checked(upperId - 1);
            // 固定快照的低一阶ID相邻，但必须逐项核实同描述、同槽位和实际阶位，不能只做编号减一。
            if (reward.GetProperty("type").GetInt32() != 1 || reward.GetProperty("count").GetInt32() != 1 ||
                !positions.Add(position) || !items.TryGetProperty(Key(lowerId), out JsonElement lower) ||
                !equipment.TryGetProperty(Key(upperId), out _) || !equipment.TryGetProperty(Key(lowerId), out _) ||
                GoddessPosition(config, lowerId) != position ||
                lower.GetProperty("descIndex").GetInt32() != upper.GetProperty("descIndex").GetInt32() ||
                lower.GetProperty("itemRank").GetInt32() != upper.GetProperty("itemRank").GetInt32() - 1)
                throw new InvalidDataException($"瑶池BOSS {monsterId} 的神女 {upperId} 两阶掉落组无效。");
            rank = upper.GetProperty("itemRank").GetInt32();
            result.Add(lowerId);
            result.Add(upperId);
        }
        // 固定配置的 award 只给了 929~932 四条神女线（2201~2204），
        // 933~937 五条线（琼华天女、月魄幽姬、九霄琴仙、雪魄仙姬、绫罗天女）
        // 没有任何产出源，玩家打遍瑶池也拿不到，界面上就是“这五位不掉落”。
        // 这里按本图已确认的阶位，同阶补出这五条线；低一阶仍按真实相邻编号核实后一起入池。
        if (rank > 0)
            foreach (int position in MissingGoddessPositions)
            {
                if (!positions.Add(position)) continue;
                int upperId = GoddessItemId(config, position, rank);
                if (upperId != 0) result.Add(upperId);
                int lowerId = GoddessItemId(config, position, rank - 1);
                if (lowerId != 0) result.Add(lowerId);
            }
        if (result.Count == 0)
            throw new InvalidDataException($"瑶池BOSS {monsterId} 没有真实神女掉落候选。");
        return result.ToArray();
    }

    /// <summary>固定配置里没有产出源、需要按同阶补齐的五条神女线（933琼华天女至937绫罗天女）。</summary>
    private static readonly int[] MissingGoddessPositions = [933, 934, 935, 936, 937];

    /// <summary>
    /// 按神女槽位和阶位查真实装备编号：神女装备编号为“22”+线号两位+阶位三位，
    /// 但必须回 ItemConfig/ItemDescConfig/EquipConfig 逐项核实，不靠编号规则凭空造物品。
    /// </summary>
    /// <param name="config">固定客户端配置。</param><param name="position">神女槽位928至937。</param>
    /// <param name="rank">目标阶位，小于1表示无更低阶。</param>
    /// <returns>命中的装备编号；该阶不存在时为零。</returns>
    private static int GoddessItemId(GameConfig config, int position, int rank)
    {
        if (rank <= 0) return 0;
        JsonElement equipment = config.Table("EquipConfig");
        for (int line = 1; line <= 10; line++)
        {
            int itemId = 2200000 + line * 1000 + rank;
            if (GoddessPosition(config, itemId) != position ||
                !config.TryEntry("ItemConfig", itemId, out JsonElement item) ||
                !item.TryGetProperty("itemRank", out JsonElement itemRank) || itemRank.GetInt32() != rank ||
                !equipment.TryGetProperty(Key(itemId), out _))
                continue;
            return itemId;
        }
        return 0;
    }

    /// <summary>从物品描述的实穿槽位识别神女，不按物品名字或编号前缀猜测。</summary>
    /// <param name="config">固定客户端配置。</param><param name="itemId">实际物品编号。</param>
    /// <returns>唯一神女槽位928至937；其他物品为零。</returns>
    internal static int GoddessPosition(GameConfig config, int itemId)
    {
        // 走主键索引：补齐五条神女线时每张图要查上百个编号，线性扫描ItemConfig会拖慢进图。
        if (!config.TryEntry("ItemConfig", itemId, out JsonElement item) ||
            !item.TryGetProperty("descIndex", out JsonElement description) ||
            !config.Table("ItemDescConfig").TryGetProperty(Key(description.GetInt32()), out JsonElement desc) ||
            !desc.TryGetProperty("pos", out JsonElement slots) || slots.ValueKind != JsonValueKind.Array ||
            slots.GetArrayLength() != 1)
            return 0;
        int position = slots[0].GetInt32();
        return position is >= 928 and <= 937 ? position : 0;
    }

    /// <summary>校验角色已保存的有界掉落事实，不恢复或伪造已关闭的场景地物。</summary>
    /// <param name="role">刚载入或待提交的独立角色。</param><param name="config">固定客户端配置。</param>
    /// <exception cref="InvalidDataException">模板、死亡凭据或单件结果无效。</exception>
    internal static void ValidateDropFacts(RoleInfo role, GameConfig config)
    {
        if (role.Game.YaochiGoddessDrops is null || role.Game.YaochiGoddessDrops.Count > 100)
            throw new InvalidDataException("瑶池神女掉落事实数量无效。");
        foreach ((int monsterId, YaochiGoddessDropInfo fact) in role.Game.YaochiGoddessDrops)
        {
            // 每图五怪以十为间隔；先验模板再反查完整候选，不能接受任意神女装备编号。
            int offset = monsterId - 250101;
            if (offset < 0 || offset / 10 >= 105 || offset % 10 >= 5 || fact is null ||
                string.IsNullOrEmpty(fact.Claim) || fact.Claim.Length > 160 ||
                !fact.Claim.StartsWith("death:", StringComparison.Ordinal))
                throw new InvalidDataException("瑶池神女掉落模板或死亡凭据无效。");
            int instance = 198001 + offset / 10;
            if (!GoddessDropGroup(config, instance, instance - 171089, monsterId).Contains(fact.ItemId))
                throw new InvalidDataException("瑶池神女掉落结果不在真实两阶候选中。");
        }
    }

    /// <summary>核对精确副本与场景，按真实资源名选择五种已确认布局。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instance">副本编号。</param>
    /// <param name="scene">场景编号。</param><returns>对应资源的静态布局。</returns>
    /// <exception cref="InvalidDataException">关联、版本或资源布局缺失。</exception>
    private static JsonElement LayoutFor(GameConfig config, int instance, int scene)
    {
        if (!IsMap(instance, scene) ||
            !config.Table("InstanceConfig").GetProperty(Key(instance)).GetProperty("scenes")
                .EnumerateArray().Any(value => value.GetInt32() == scene))
            throw new InvalidDataException("瑶池副本场景关联无效。");
        JsonElement root = Layout.Value.RootElement;
        string resource = config.Table("ScenesConfig").GetProperty(Key(scene)).GetProperty("mapfilename").GetString()!;
        if (root.GetProperty("version").GetInt32() != 1 ||
            !root.GetProperty("layouts").TryGetProperty(resource, out JsonElement layout))
            throw new InvalidDataException($"瑶池场景 {scene} 缺少已核实的资源布局。");
        return layout;
    }

    /// <summary>以固定区域性生成客户端JSON配置键，避免系统数字格式影响查表。</summary>
    /// <param name="value">配置编号。</param><returns>十进制配置键。</returns>
    private static string Key(int value) => value.ToString(CultureInfo.InvariantCulture);
}
