using System.Text.Json;

namespace WebGame.Server;

/// <summary>按首次登录实录建立新角色物品及穿戴事实，不在登录恢复时重复发放。</summary>
internal static class NewRoleHelper
{
    private const string ClaimKey = "new-role:starter-items:v1";
    private static readonly Lazy<JsonElement> StarterItems = new(LoadStarterItems);

    /// <summary>加载独立的新手物品配置，保留原始采集和物品模板只读。</summary>
    /// <returns>包含实录来源和物品数组的独立配置。</returns>
    private static JsonElement LoadStarterItems()
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Data", "new-role-items.json")));
        return document.RootElement.Clone();
    }

    /// <summary>在建角事务中发物、自动穿戴并重算；只接受已分配身份的全新角色。</summary>
    /// <param name="role">已取得ActorId及独立UID区间、尚未提交的角色。</param>
    /// <param name="config">固定客户端物品、装备和任务配置。</param>
    /// <exception cref="InvalidDataException">新手配置或候选角色不满足初始化约束。</exception>
    public static void Initialize(RoleInfo role, GameConfig config)
    {
        if (role.Game.Claims.Contains(ClaimKey))
            return;
        if (role.ActorId <= 0 || role.Game.Items.Count != 0)
            throw new InvalidDataException("新手物品只能在全新角色取得标识后初始化。");

        // 新角色容量服从当前固定客户端配置，旧角色存档不在此迁移。
        role.Game.BagCapacity = config.Table("BagCapacityConfig").GetProperty("1").GetProperty("baseSize").GetInt32();

        List<(ItemInfo Item, int Position)> equipment = [];
        HashSet<(int Bag, int Item)> entries = [];
        HashSet<int> positions = [];
        foreach (JsonElement entry in StarterItems.Value.GetProperty("items").EnumerateArray())
        {
            int itemId = entry.GetProperty("itemId").GetInt32();
            int count = entry.GetProperty("count").GetInt32();
            int bag = entry.GetProperty("bagType").GetInt32();
            bool bind = entry.GetProperty("bind").GetBoolean();
            int index = entry.GetProperty("index").GetInt32();
            int position = entry.GetProperty("equipSlot").GetInt32();
            int capacity = bag == 2
                ? config.Table("BagCapacityConfig").GetProperty("2").GetProperty("baseSize").GetInt32()
                : role.Game.BagCapacity;
            // 当前实录每个配置只有一堆；不接受含糊的重复项或将快捷道具直接穿戴。
            if (!entries.Add((bag, itemId)) || count <= 0 || index < 1 || index > capacity ||
                position < -1 || position >= 0 && (bag != 1 || count != 1 || !positions.Add(position)))
                throw new InvalidDataException("新手物品的数量、容器、索引或穿戴配置无效。");
            RewardHelper.Apply(role, config, [new RewardInfo(1, itemId, count)], bag, bind);
            ItemInfo[] added = role.Game.Items.Where(item => item.BagType == bag &&
                item.ItemId == itemId && item.EquipSlot < 0).ToArray();
            if (added.Length != 1 || added[0].Count != count ||
                role.Game.Items.Any(item => item != added[0] && item.BagType == bag &&
                    item.EquipSlot < 0 && item.Index == index))
                throw new InvalidDataException("新手物品必须为单个合法堆叠且容器索引不能冲突。");
            added[0].Index = index;
            if (position >= 0)
                equipment.Add((added[0], position));
        }
        // 实录先发八件装备再由服务端自动穿戴；沿用正常穿戴验证和同一实例UID。
        foreach ((ItemInfo item, int position) in equipment)
            EquipHelper.Change(role, config, position, item.Uid);
        NoviceGiftHelper.Initialize(role, config);
        GameplayEventHelper.Refresh(role, config);
        RoleAttrHelper.Recalculate(role, config);
        // 仅建角时按最终装备面板补满，不借登录或重算路径给已有角色补血。
        role.Hp = role.HpMax;
        role.Mp = role.MpMax;
        RoleAttrHelper.Recalculate(role, config);
        role.Game.Claims.Add(ClaimKey);
    }
}
