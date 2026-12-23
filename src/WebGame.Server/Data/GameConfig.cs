using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>读取固定客户端全量地图配置与实际阻挡，不把静态配置导入玩家数据库。</summary>
public sealed partial class GameConfig
{
    private readonly ServerSettings settings;
    private readonly ConcurrentDictionary<string, Lazy<JsonElement>> tables = new(StringComparer.Ordinal);
    // 主键级缓存只记录热路径实际访问过的条目，未访问的配置不占用额外内存。
    private readonly ConcurrentDictionary<(string Name, int Id), JsonElement> entries = new();
    private readonly Lazy<JsonElement> redPacketRules = new(() => ReadJson(
        Path.Combine(AppContext.BaseDirectory, "Data", "local-redpacket-rules.json")));
    /// <summary>经明确授权的红包本地补充规则，与原始客户端配置分开读取。</summary>
    public JsonElement RedPacketRules => redPacketRules.Value;
    public int SceneId => settings.FirstMapId;
    public int InstanceId => settings.FirstInstanceId;
    public int BornX { get; private set; }
    public int BornY { get; private set; }
    public int Columns { get; private set; }
    public int Rows { get; private set; }
    public int CellWidth { get; private set; }
    public int CellHeight { get; private set; }
    /// <summary>攻城、行会及赛季使用的全服开服时间；其他玩法读取RoleInfo个人日历。</summary>
    public DateTimeOffset ServerOpenTime => settings.OpenTime;
    /// <summary>本服是否放开全部副本实例入口（GameSetting/OpenAllInstances，默认开放）。</summary>
    public bool OpenAllInstances => settings.OpenAllInstances;
    /// <summary>本服是否放开全部玩法系统（GameSetting/OpenAllSystems，默认开放）。</summary>
    public bool OpenAllSystems => settings.OpenAllSystems;
    /// <summary>本服是否强制大陆图逐级推进（GameSetting/MainlandProgressGate，默认开启）。</summary>
    public bool MainlandProgressGate => settings.MainlandProgressGate;
    /// <summary>攻城、行会及赛季使用的全服开服日，配置开服前为零，当天为第一日。</summary>
    public int ServerOpenDay => DateTimeOffset.UtcNow < settings.OpenTime ? 0 :
        Math.Max(0, checked((int)(DateTimeOffset.UtcNow
        .ToOffset(TimeSpan.FromHours(8)).Date - settings.OpenTime.Date).TotalDays + 1));

    /// <summary>绑定只读配置位置。</summary>
    /// <param name="settings">已验证的服务器配置。</param>
    public GameConfig(ServerSettings settings)
    {
        this.settings = settings;
        missingItemIds = new Lazy<HashSet<int>>(() =>
        {
            HashSet<int> set = [];
            // 缺项名单是本地补充表而非客户端原生表，文件缺失时降级为空集，避免登录初始化被可选配置中断。
            if (!File.Exists(Path.Combine(settings.ConfigRoot, "tables", "ItemMissingConfig.json")))
            {
                UIMessage.SendLogger("缺少可选配置表 ItemMissingConfig.json，跳过配置缺项过滤。");
                return set;
            }
            if (Table("ItemMissingConfig").TryGetProperty("ids", out JsonElement ids) &&
                ids.ValueKind == JsonValueKind.Array)
                foreach (JsonElement id in ids.EnumerateArray())
                    set.Add(id.GetInt32());
            return set;
        }, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>全量加载地图目录与共享网格，再核对新角色出生点和首场景关联。</summary>
    /// <exception cref="InvalidDataException">固定快照、场景关联或地图数据不匹配。</exception>
    public void Load()
    {
        // 主会话建角后的首次0/3在盟重；不能使用后续传送或银杏born0代替。
        if (SceneId != 7003 || InstanceId != 50003)
            throw new InvalidDataException("新角色入口要求 FirstMapId=7003、FirstInstanceId=50003；请手动更新输出目录 config.ini。");
        JsonElement scene = Entry("ScenesConfig", SceneId);
        string mapName = scene.GetProperty("mapfilename").GetString()
            ?? throw new InvalidDataException("场景缺少 mapfilename。");
        // 模块 646757 先解压地图索引；446988 读取大端头，MapGrid 按 x*row+y 读取最低通行位。
        // 地图对象由导入快照指定，不再固定版本目录和对象哈希。
        ClientSnapshotPin maps = settings.Client.Source("maps");
        string source = Path.Combine(settings.CaptureRoot, "objects", maps.ObjectPath);
        byte[] packed = File.ReadAllBytes(source);
        string actual = Convert.ToHexString(SHA256.HashData(packed));
        if (!actual.Equals(maps.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("地图对象与客户端快照不符，请重新运行 Import-Captures.cmd。");
        byte[] bundle = Inflate(packed);
        LoadMaps(bundle);
        SceneInfo first = GetMap(InstanceId, SceneId);
        CellWidth = first.CellWidth;
        CellHeight = first.CellHeight;
        Columns = first.Columns;
        Rows = first.Rows;
        // 第67行出生(330,332)对应born1；普通切图与免费回城仍由Maps使用born0。
        JsonElement born = first.Area.GetProperty("born").EnumerateArray()
            .First(item => item.GetProperty("id").GetInt32() == 1);
        BornX = born.GetProperty("posX").GetInt32();
        BornY = born.GetProperty("posY").GetInt32();
        // 建角存档与地图配置必须使用同一出生点，不接受悄悄漂移的配置快照。
        if (BornX != settings.FirstX || BornY != settings.FirstY)
            throw new InvalidDataException("新角色出生点与当前固定版本不符，应为盟重 born1 (330,332)。");
        if (!IsWalkable(BornX, BornY))
            throw new InvalidDataException("配置出生点位于不可通行网格。");
        UIMessage.SendUIMsg($"地图 {SceneId}/{mapName}：{Columns}×{Rows}，出生点 {BornX},{BornY}。");
    }

    /// <summary>按实际客户端最低位规则检查网格通行性。</summary>
    /// <param name="x">格子横坐标。</param><param name="y">格子纵坐标。</param>
    /// <returns>在边界内且通行位为一时返回 true。</returns>
    public bool IsWalkable(int x, int y) => IsWalkable(InstanceId, SceneId, x, y);

    /// <summary>按需加载并缓存一份已恢复字段引用的只读配置。</summary>
    /// <param name="name">不含扩展名的配置表名称。</param>
    /// <returns>独立于 JsonDocument 生命周期的表根节点。</returns>
    public JsonElement Table(string name)
    {
        // 热路径每次协议包都可能查表；用无锁缓存命中，首次加载仍只执行一次。
        if (name.Length == 0 || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
            throw new ArgumentException("无效的配置表名称。", nameof(name));
        Lazy<JsonElement> loader = tables.GetOrAdd(name, key => new Lazy<JsonElement>(() =>
        {
            JsonElement value = ReadJson(Path.Combine(settings.ConfigRoot, "tables", key + ".json"));
            // 本地横扫状态使用独立副本叠加定义，采集配置文件及其原始对象始终只读。
            return key == "EffectsConfig" ? SweepSkillHelper.OverlayEffects(value) : value;
        }, LazyThreadSafetyMode.ExecutionAndPublication));
        return loader.Value;
    }

    /// <summary>判断体积较大的诊断报告是否需要生成；已有报告默认跳过，可用环境变量强制重建。</summary>
    /// <param name="destination">报告目标路径。</param><returns>需要写入时返回 true。</returns>
    internal static bool ShouldWriteCoverageReport(string destination) =>
        Environment.GetEnvironmentVariable("WEBGAME_FORCE_COVERAGE_REPORTS") == "1" ||
        !File.Exists(destination) || new FileInfo(destination).Length == 0;

    // 大表主键索引：JsonElement.TryGetProperty 对两万条以上的根对象是线性扫描，
    // 每次命中约0.3ms；属性结算与背包校验每秒会做上千次查找，累计可达数百毫秒。
    private readonly ConcurrentDictionary<string, Lazy<Dictionary<string, JsonElement>>> indexes =
        new(StringComparer.Ordinal);

    /// <summary>按表名取得主键到条目的只读索引；首次访问时建立一次。</summary>
    /// <param name="name">配置表名称。</param>
    /// <returns>键为原始JSON属性名的条目索引；非对象表为空索引。</returns>
    private Dictionary<string, JsonElement> Index(string name) =>
        indexes.GetOrAdd(name, key => new Lazy<Dictionary<string, JsonElement>>(() =>
        {
            Dictionary<string, JsonElement> map = new(StringComparer.Ordinal);
            JsonElement table = Table(key);
            if (table.ValueKind == JsonValueKind.Object)
                foreach (JsonProperty property in table.EnumerateObject())
                    map[property.Name] = property.Value;
            return map;
        }, LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    /// <summary>按表名与整数主键读取配置项，命中缓存以避免大表逐项线性扫描。</summary>
    /// <param name="name">配置表名称。</param>
    /// <param name="id">准确配置主键。</param>
    /// <returns>只读配置项。</returns>
    public JsonElement Entry(string name, int id)
    {
        // 命中主键缓存时不再触碰大表根节点。
        if (entries.TryGetValue((name, id), out JsonElement value))
            return value;
        // 与TryEntry共用主键索引；Entry同样不能退回大表根对象的线性扫描。
        if (TryEntry(name, id, out value))
            return value;
        throw new KeyNotFoundException($"配置 {name}/{id} 不存在。");
    }

    /// <summary>按表名与整数主键尝试读取配置项，缺失时返回 false。</summary>
    /// <param name="name">配置表名称。</param>
    /// <param name="id">准确配置主键。</param>
    /// <param name="value">命中的只读配置项。</param>
    /// <returns>表与主键都存在时为 true。</returns>
    public bool TryEntry(string name, int id, out JsonElement value)
    {
        // 命中主键缓存时直接返回。
        if (entries.TryGetValue((name, id), out value))
            return true;
        // 首次未命中走索引，避免在两万条以上的根对象上线性扫描。
        if (!Index(name).TryGetValue(id.ToString(CultureInfo.InvariantCulture), out value))
            return false;
        // 未命中只记录真实存在的条目，避免为缺失主键反复扫描。
        entries.TryAdd((name, id), value);
        return true;
    }

    // 怪物模板属性按编号缓存，避免每次属性结算重建分组求和。
    private readonly ConcurrentDictionary<int, Dictionary<int, double>> monsterBaseAttributes = new();

    // 「官方物品表也没有行」的编号名单只解析一次；表很小（几百条），用不可变集合直接读。
    private readonly Lazy<HashSet<int>> missingItemIds = null!;

    /// <summary>判断编号是否落在「官方 ItemConfig 也没有物品行」的配置缺项名单里。</summary>
    /// <remarks>名单来自 `tables/ItemMissingConfig.json`（官方表 1447 比对生成），用于两处：
    /// ① 合成面板/合成请求：引用缺项编号的配方视为未开放（官方靠 day=999 锁死同样的内容）；
    /// ② 掉落：命中缺项编号直接跳过，不再按“数量或物品配置无效”打告警日志。
    /// 名单只收官方表里同样不存在的编号，本服表少行不会误判。</remarks>
    /// <param name="itemId">物品编号。</param>
    /// <returns>属于配置缺项时返回 true。</returns>
    public bool IsMissingItem(int itemId) => missingItemIds.Value.Contains(itemId);

    /// <summary>按怪物模板返回基线属性映射，首次访问时从配置累加同类型属性。</summary>
    /// <param name="monsterId">怪物模板编号。</param>
    /// <returns>只读使用的属性映射，调用方不得修改。</returns>
    public IReadOnlyDictionary<int, double> MonsterBaseAttributes(int monsterId) =>
        monsterBaseAttributes.GetOrAdd(monsterId, id =>
        {
            Dictionary<int, double> values = [];
            // 模板属性按类型累加，重复类型视为同一基线项。
            foreach (JsonElement value in Entry("MonstersConfig", id).GetProperty("attrs").EnumerateArray())
            {
                int type = value.GetProperty("type").GetInt32();
                values[type] = values.GetValueOrDefault(type) + value.GetProperty("value").GetDouble();
            }
            return values;
        });

    /// <summary>读取一份 JSON 后释放文件与文档资源。</summary>
    /// <param name="path">配置文件绝对路径。</param><returns>表根节点副本。</returns>
    private static JsonElement ReadJson(string path)
    {
        using FileStream stream = File.OpenRead(path);
        using JsonDocument document = JsonDocument.Parse(stream);
        return document.RootElement.Clone();
    }

    /// <summary>解压客户端使用的 zlib 数据段，并限制异常膨胀。</summary>
    /// <param name="bytes">完整 zlib 正文。</param><returns>解压后的字节。</returns>
    private static byte[] Inflate(byte[] bytes)
    {
        using MemoryStream input = new(bytes, false);
        using ZLibStream zlib = new(input, CompressionMode.Decompress);
        using MemoryStream output = new();
        byte[] buffer = new byte[32768];
        int length;
        while ((length = zlib.Read(buffer)) > 0)
        {
            if (output.Length + length > 64 * 1024 * 1024)
                throw new InvalidDataException("地图解压大小超过限制。");
            output.Write(buffer, 0, length);
        }
        return output.ToArray();
    }

    /// <summary>读取地图格式的大端四字节整数。</summary>
    /// <param name="data">分段数据。</param><param name="offset">读取位置。</param><returns>整数值。</returns>
    private static int ReadInt(byte[] data, ref int offset)
    {
        if (offset < 0 || offset > data.Length - 4)
            throw new InvalidDataException("地图整数读取越界。");
        int value = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(offset, 4));
        offset += 4;
        return value;
    }

    /// <summary>读取地图索引的大端长度 UTF-8 字符串。</summary>
    /// <param name="data">分段数据。</param><param name="offset">读取位置。</param><returns>地图名称。</returns>
    private static string ReadUtf(byte[] data, ref int offset)
    {
        if (offset < 0 || offset > data.Length - 2)
            throw new InvalidDataException("地图字符串头越界。");
        int length = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset, 2));
        offset += 2;
        if (length > data.Length - offset)
            throw new InvalidDataException("地图字符串越界。");
        string value = Encoding.UTF8.GetString(data, offset, length);
        offset += length;
        return value;
    }
}
