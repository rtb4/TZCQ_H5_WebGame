using System.Text.Json;

namespace WebGame.Server;

/// <summary>行会职位，取值与固定客户端 GuildOffice 完全一致，不使用自定义序号。</summary>
public static class GuildOffice
{
    /// <summary>普通成员。</summary>
    public const int Member = 0;

    /// <summary>精英。</summary>
    public const int JingYing = 1;

    /// <summary>堂主。</summary>
    public const int TangZhu = 2;

    /// <summary>护法。</summary>
    public const int HuFa = 3;

    /// <summary>长老。</summary>
    public const int ZhangLao = 4;

    /// <summary>副帮主。</summary>
    public const int FuBangZhu = 5;

    /// <summary>帮主，全会唯一。</summary>
    public const int BangZhu = 6;

    /// <summary>客户端用于校验的职位上界，不含该值。</summary>
    public const int Max = 7;

    /// <summary>是否拥有审批、踢人等管理权限。</summary>
    /// <param name="office">待判断职位。</param>
    /// <returns>帮主或副帮主为真。</returns>
    public static bool CanManage(int office) => office is BangZhu or FuBangZhu;

    /// <summary>是否可以把他人调整到指定职位。</summary>
    /// <param name="actor">操作者职位。</param>
    /// <param name="target">目标职位。</param>
    /// <returns>帮主可任免帮主以外的全部职位；副帮主只能任免普通成员。</returns>
    public static bool CanAssign(int actor, int target) => actor switch
    {
        BangZhu => target is >= Member and < BangZhu,
        FuBangZhu => target is Member or JingYing,
        _ => false
    };
}

/// <summary>行会成员在角色存档内的归属事实；成员明细由公共行会记录统一维护。</summary>
public sealed class GuildMemberState
{
    /// <summary>所属行会编号，零表示未入会。</summary>
    public long GuildId;

    /// <summary>所属行会名称缓存，仅用于角色名标签，来源始终是公共行会记录。</summary>
    public string GuildName = "";

    /// <summary>当前职位。</summary>
    public int Office = GuildOffice.Member;

    /// <summary>历史累计贡献。</summary>
    public int Contribution;

    /// <summary>当日剩余贡献。</summary>
    public int CurContribution;

    /// <summary>最近七日贡献。</summary>
    public int SevenContribution;

    /// <summary>加入行会的业务日，用于按日重置贡献。</summary>
    public int JoinDay;
}

/// <summary>公共行会实体，一个行会一行；成员职位与贡献随MemberJson一并保存。</summary>
public sealed class GuildRecord
{
    /// <summary>数据库自增主键，由公共存储维护。</summary>
    public int Id;

    /// <summary>对客户端可见的行会编号，使用时间戳派生，避免与角色编号混淆。</summary>
    public long GuildId;

    /// <summary>行会名称。</summary>
    public string Name = "";

    /// <summary>帮主角色名快照。</summary>
    public string PresidentName = "";

    /// <summary>帮主角色编号。</summary>
    public long PresidentRoleId;

    /// <summary>行会等级，等于管理大厅等级。</summary>
    public int Level = 1;

    /// <summary>四个建筑的等级，按管理大厅、练功房、行会商店、议事堂顺序，逗号分隔。</summary>
    public string Buildings = "1,1,1,1";

    /// <summary>行会资金。</summary>
    public long Money;

    /// <summary>行会公告。</summary>
    public string Notice = "";

    /// <summary>旗帜状态位。</summary>
    public int FlagState;

    /// <summary>旗帜样式编号。</summary>
    public int FlagIndex;

    /// <summary>旗帜配色编号。</summary>
    public int ColorIndex;

    /// <summary>行会徽记编号。</summary>
    public int LogoIndex;

    /// <summary>创建时刻的Unix秒。</summary>
    public long CreateTime;

    /// <summary>加入所需最低等级。</summary>
    public int LimitLevel = 1;

    /// <summary>是否自动同意申请。</summary>
    public int IsAuto;

    /// <summary>入会属性门槛，零表示不限制。</summary>
    public int AttrLimit;

    /// <summary>成员列表JSON，元素为GuildMemberEntry。</summary>
    public string MemberJson = "[]";

    /// <summary>行会仓库物品JSON，元素为GuildDepotItem。</summary>
    public string DepotJson = "[]";

    /// <summary>行会仓库操作记录JSON，元素为GuildDepotLog，只保留最近若干条。</summary>
    public string DepotLogJson = "[]";

    /// <summary>行会红包JSON，元素为GuildRedBag。</summary>
    public string RedBagJson = "[]";

    /// <summary>行会飞剑共享经验球当前经验，全体成员的击杀共同累计、可被成员领取。</summary>
    public long FlyingSwordBallExp;

    /// <summary>行会仓库“无限购买”已买次数，对应 GuildDepotFirstConfig 档位。</summary>
    public int DepotBuyTime;

    /// <summary>仓库只显示可提升物品，1为开。</summary>
    public int DepotShowUp;

    /// <summary>仓库单件领取模式，1为开。</summary>
    public int DepotSingle;

    /// <summary>仓库自动回收开关，1为开。</summary>
    public int DepotAutoRecycle;

    /// <summary>仓库回收勾选位图，32位一段，按GuildDepotItemConfig.index计位。</summary>
    public string DepotRecycleJson = "[]";

    /// <summary>成员条目全部使用公开字段，必须显式包含字段，否则System.Text.Json会把每个成员序列化成空对象。</summary>
    private static readonly JsonSerializerOptions MemberJsonOptions = new() { IncludeFields = true };

    /// <summary>所属区服编号。</summary>
    public int ServerId;

    /// <summary>读取成员列表，损坏时按空列表处理，避免整表不可用。</summary>
    /// <returns>成员条目集合。</returns>
    public List<GuildMemberEntry> Members()
    {
        if (string.IsNullOrWhiteSpace(MemberJson))
            return [];
        try
        {
            return JsonSerializer.Deserialize<List<GuildMemberEntry>>(MemberJson, MemberJsonOptions) ?? [];
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }

    /// <summary>写回成员列表JSON。</summary>
    /// <param name="members">当前成员条目。</param>
    public void SetMembers(List<GuildMemberEntry> members) =>
        MemberJson = JsonSerializer.Serialize(members, MemberJsonOptions);

    /// <summary>读取行会仓库物品，损坏时按空仓库处理。</summary>
    /// <returns>仓库物品列表。</returns>
    public List<GuildDepotItem> Depot() => ReadList<GuildDepotItem>(DepotJson);

    /// <summary>写回行会仓库物品。</summary>
    /// <param name="items">当前仓库物品。</param>
    public void SetDepot(List<GuildDepotItem> items) => DepotJson = JsonSerializer.Serialize(items, MemberJsonOptions);

    /// <summary>读取仓库操作记录。</summary>
    /// <returns>操作记录列表。</returns>
    public List<GuildDepotLog> DepotLogs() => ReadList<GuildDepotLog>(DepotLogJson);

    /// <summary>写回仓库操作记录。</summary>
    /// <param name="logs">当前操作记录。</param>
    public void SetDepotLogs(List<GuildDepotLog> logs) => DepotLogJson = JsonSerializer.Serialize(logs, MemberJsonOptions);

    /// <summary>读取仓库回收勾选位图。</summary>
    /// <returns>按32位分段的位图。</returns>
    public List<long> DepotRecycle() => ReadList<long>(DepotRecycleJson);

    /// <summary>写回仓库回收勾选位图。</summary>
    /// <param name="words">按32位分段的位图。</param>
    public void SetDepotRecycle(List<long> words) => DepotRecycleJson = JsonSerializer.Serialize(words, MemberJsonOptions);

    /// <summary>读取行会红包。</summary>
    /// <returns>红包列表。</returns>
    public List<GuildRedBag> RedBags() => ReadList<GuildRedBag>(RedBagJson);

    /// <summary>写回行会红包。</summary>
    /// <param name="bags">当前红包列表。</param>
    public void SetRedBags(List<GuildRedBag> bags) => RedBagJson = JsonSerializer.Serialize(bags, MemberJsonOptions);

    /// <summary>按统一选项反序列化扩展列表，字段必须显式包含。</summary>
    /// <typeparam name="T">列表元素类型。</typeparam>
    /// <param name="json">存档里的JSON文本。</param>
    /// <returns>解析结果，损坏时为空列表。</returns>
    private static List<T> ReadList<T>(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return [];
        try
        {
            return JsonSerializer.Deserialize<List<T>>(json, MemberJsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>读取建筑等级数组，缺失时按一级处理。</summary>
    /// <returns>四级建筑等级。</returns>
    public int[] BuildingLevels()
    {
        int[] parsed = Buildings.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(text => int.TryParse(text, out int level) ? Math.Max(1, level) : 1).ToArray();
        if (parsed.Length >= 4)
            return parsed[..4];
        int[] result = new int[4];
        Array.Fill(result, 1);
        Array.Copy(parsed, result, parsed.Length);
        return result;
    }

    /// <summary>写回建筑等级数组。</summary>
    /// <param name="levels">四级建筑等级。</param>
    public void SetBuildingLevels(int[] levels) => Buildings = string.Join(',', levels);
}

/// <summary>行会成员条目，随公共行会记录保存，角色在线明细仍以角色存档为准。</summary>
public sealed class GuildMemberEntry
{
    /// <summary>成员角色编号。</summary>
    public long RoleId;

    /// <summary>入会时的角色名快照。</summary>
    public string Name = "";

    /// <summary>当前职位。</summary>
    public int Office;

    /// <summary>历史累计贡献。</summary>
    public int Contribution;

    /// <summary>当日剩余贡献。</summary>
    public int CurContribution;

    /// <summary>最近七日贡献。</summary>
    public int SevenContribution;

    /// <summary>加入时刻的Unix秒。</summary>
    public long JoinTime;
}
