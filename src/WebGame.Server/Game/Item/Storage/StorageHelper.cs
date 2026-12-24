using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>仅修改独立候选的容器排列、合堆及移动，不执行网络或存储操作。</summary>
internal static class StorageHelper
{
    /// <summary>仓库操作必须具有随身特权或位于当前地图真实仓库NPC两格以内。</summary>
    /// <param name="role">含服务端可信坐标的角色。</param><param name="config">固定客户端配置。</param>
    internal static void RequireAccess(RoleInfo role, GameConfig config)
    {
        if (PrivilegeHelper.SpecialAttributes(role, config).GetValueOrDefault(8) > 0)
            return;
        JsonElement area = config.GetMap(role.InstanceId, role.MapId).Area;
        if (area.TryGetProperty("npc", out JsonElement npcs))
            foreach (JsonElement point in npcs.EnumerateArray())
            {
                string id = point.GetProperty("npcId").GetInt32().ToString(CultureInfo.InvariantCulture);
                if (!config.Table("NpcBaseConfig").TryGetProperty(id, out JsonElement npc) ||
                    !npc.TryGetProperty("controlTarget", out JsonElement target) ||
                    target.ValueKind != JsonValueKind.Array || target.GetArrayLength() == 0 ||
                    target[0].ValueKind != JsonValueKind.String || target[0].GetString() != "StoreWin")
                    continue;
                // AiMgr使用切比雪夫距离两格打开NPC窗口，权限随可信坐标每次复验。
                if (Math.Max(Math.Abs((long)role.X - point.GetProperty("posX").GetInt32()),
                        Math.Abs((long)role.Y - point.GetProperty("posY").GetInt32())) <= 2)
                    return;
            }
        throw new GameplayException("请靠近仓库老人，或激活随身仓库特权。");
    }

    /// <summary>按固定物品排序字段整理并合堆，保留幸存实例编号和全部独有属性。</summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定物品配置。</param>
    /// <param name="bag">主背包、快捷包、仓库、乾坤袋、星盘袋或魂印专用袋20。</param>
    internal static void Sort(RoleInfo role, GameConfig config, int bag)
    {
        RequireSortContainer(role, config, bag);
        ItemInfo[] items = role.Game.Items.Where(item => item.EquipSlot < 0 && item.BagType == bag)
            .OrderByDescending(item => CombatEffectHelper.Number(BagHelper.ItemConfig(config, item.ItemId), "sort"))
            .ThenBy(item => item.ItemId).ThenBy(item => item.Index).ThenBy(item => item.Uid).ToArray();
        List<ItemInfo> kept = [];
        foreach (ItemInfo source in items)
        {
            int maximum = BagHelper.Overlay(config, source.ItemId);
            // 合堆只在全部实例特征兼容时发生；装备与独立词条不被重建或丢失。
            foreach (ItemInfo target in kept.Where(target => BagHelper.CanStack(config, target, source)))
            {
                int count = Math.Min(source.Count, maximum - target.Count);
                if (count <= 0) continue;
                target.Count += count;
                source.Count -= count;
                if (source.Count == 0) break;
            }
            if (source.Count == 0)
                role.Game.Items.Remove(source);
            else
                kept.Add(source);
        }
        int index = 1;
        foreach (ItemInfo item in kept)
            item.Index = index++;
        if (kept.Count > BagHelper.Capacity(role, config, bag))
            throw new GameplayException("容器容量不足，整理未提交。");
    }

    /// <summary>按真实C3/13格位执行整堆、部分移动、合堆或整堆交换。</summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定配置。</param>
    /// <param name="sourceBag">来源容器。</param><param name="sourceIndex">来源一基格位。</param>
    /// <param name="targetBag">目标容器。</param><param name="targetIndex">目标一基格位。</param>
    /// <param name="requested">零为整堆，正数为明确部分数量。</param>
    internal static void Transfer(RoleInfo role, GameConfig config, int sourceBag, int sourceIndex,
        int targetBag, int targetIndex, int requested)
    {
        RequireContainer(role, config, sourceBag);
        RequireContainer(role, config, targetBag);
        if (sourceIndex < 1 || sourceIndex > BagHelper.Capacity(role, config, sourceBag) ||
            targetIndex < 1 || targetIndex > BagHelper.Capacity(role, config, targetBag) || requested < 0)
            throw new GameplayException("移动格位或数量无效。");
        ItemInfo source = role.Game.Items.FirstOrDefault(item => item.EquipSlot < 0 &&
            item.BagType == sourceBag && item.Index == sourceIndex)
            ?? throw new GameplayException("来源格位没有物品。");
        int count = requested == 0 ? source.Count : requested;
        if (count <= 0 || count > source.Count)
            throw new GameplayException("移动物品数量不足。");
        if (sourceBag == targetBag && sourceIndex == targetIndex)
            return;
        ItemInfo? target = role.Game.Items.FirstOrDefault(item => item.EquipSlot < 0 &&
            item.BagType == targetBag && item.Index == targetIndex);
        RequireDestination(role, config, source, targetBag);
        if (target is null)
        {
            if (count == source.Count)
            {
                // 整堆迁移沿用UID，拆堆才分配新UID，并复制完整实例特征。
                source.BagType = targetBag;
                source.Index = targetIndex;
            }
            else
            {
                ItemInfo split = source.Clone();
                split.Uid = BagHelper.AllocateUid(role);
                split.Count = count;
                split.BagType = targetBag;
                split.Index = targetIndex;
                source.Count -= count;
                role.Game.Items.Add(split);
            }
            return;
        }
        if (BagHelper.CanStack(config, target, source))
        {
            int moved = Math.Min(count, BagHelper.Overlay(config, source.ItemId) - target.Count);
            if (moved <= 0 || requested != 0 && moved != count)
                throw new GameplayException("目标堆叠空间不足。");
            target.Count += moved;
            source.Count -= moved;
            if (source.Count == 0)
                role.Game.Items.Remove(source);
            return;
        }
        if (count != source.Count || sourceBag != targetBag)
            throw new GameplayException("仅同容器整件物品可以交换；请使用空格或相容堆叠。");
        // 交换时双向复验收纳限制，不能借目标物品绕过仓库或乾坤袋准入。
        RequireDestination(role, config, target, sourceBag);
        target.BagType = sourceBag;
        target.Index = sourceIndex;
        source.BagType = targetBag;
        source.Index = targetIndex;
    }

    /// <summary>整理入口额外允许魂印专用袋20（C3/9 sort=1时由回收事务调用），普通移动仍不放开20。</summary>
    /// <param name="role">当前角色。</param><param name="config">固定配置。</param><param name="bag">容器编号。</param>
    private static void RequireSortContainer(RoleInfo role, GameConfig config, int bag)
    {
        if (bag == 20)
        {
            if (BagHelper.Capacity(role, config, 20) <= 0)
                throw new GameplayException("魂印容器尚未激活。");
            return;
        }
        RequireContainer(role, config, bag);
    }

    /// <summary>限制原生整理和移动入口可操作的个人容器并复验仓库权限。</summary>
    /// <param name="role">当前角色。</param><param name="config">固定配置。</param>
    /// <param name="bag">容器编号。</param>
    private static void RequireContainer(RoleInfo role, GameConfig config, int bag)
    {
        // 16 是荒古背包（客户端 BagType.ReXueLottery）：荒古宝阁抽到的圣装先落在这里，
        // 需要时再手动取到主背包，因此整理与格位移动都要放行这一容器。
        // 13 是龙神背包（客户端 BagType.DragonSon）：龙神面甲/首饰落在这里，
        // 客户端点开「龙神背包」就是发 3/5 整理取全量，不放行会直接弹「此容器不能通过个人背包移动」。
        // 14 是龙神珍宝袋（BagType.DragonSonInlay）：整合珍宝与取卸同样走 3/5、3/13。
        // 19 是万界争锋背包（BagType.CountryWar）：点开万界背包同样先发 3/5 整理取全量，
        // 不放行会直接弹「此容器不能通过个人背包移动」。
        if (bag is not (1 or 2 or 3 or 8 or 13 or 14 or 16 or 18 or 19))
            throw new GameplayException("此容器不能通过个人背包移动。");
        if (bag == 3) RequireAccess(role, config);
        if (bag == 8 && UniverseBagHelper.Level(role) <= 0)
            throw new GameplayException("乾坤袋尚未激活。");
    }

    /// <summary>校验各容器收纳限制；星纹仅进入星盘袋，仓库核对depotLimit，乾坤袋核对ringLv。</summary>
    /// <param name="role">当前角色。</param><param name="config">固定物品配置。</param>
    /// <param name="item">待移动实例。</param><param name="bag">目标容器。</param>
    private static void RequireDestination(RoleInfo role, GameConfig config, ItemInfo item, int bag)
    {
        JsonElement entry = BagHelper.ItemConfig(config, item.ItemId);
        // 专用袋不能被普通移动入口当作额外主包，也不能把星纹移出专袋。
        if ((bag == 18) != AstrolabeHelper.IsItem(config, item.ItemId))
            throw new GameplayException("星纹只能放入周天星盘专用袋。");
        if (bag == 3 && CombatEffectHelper.Number(entry, "depotLimit") != 0)
            throw new GameplayException("该物品不能存入仓库。");
        if (bag == 8 && !UniverseBagHelper.CanStore(role, config, item.ItemId))
            throw new GameplayException("乾坤袋尚未开放该物品的收纳类型。");
        if (bag == 16 && !BagHelper.IsHolyEquipItem(config, item.ItemId))
            throw new GameplayException("荒古背包只收荒古圣装道具。");
        if (bag == 13 && !BagHelper.IsDragonSonItem(config, item.ItemId))
            throw new GameplayException("龙神背包只收九转龙神装备。");
        if (bag == 14 && !BagHelper.IsDragonSonInlayItem(config, item.ItemId))
            throw new GameplayException("龙神珍宝袋只收龙神珍宝。");
        if (bag == 19 && !BagHelper.IsCountryWarBagItem(config, item.ItemId))
            throw new GameplayException("万界背包只收万界争锋道具。");
        if (bag == 2)
        {
            // 快捷栏仅保留已配置快捷道具，不能借移动塞入装备或任意消耗品。
            JsonElement quick = config.Table("BagBaseConfig").GetProperty("quickList");
            if (item.ItemId is not (300001 or 300002) &&
                !quick.TryGetProperty(item.ItemId.ToString(CultureInfo.InvariantCulture), out _))
                throw new GameplayException("该物品不能放入快捷栏。");
        }
    }

}
