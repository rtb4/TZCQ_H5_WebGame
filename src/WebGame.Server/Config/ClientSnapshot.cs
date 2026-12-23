using System.Text.Json;

namespace WebGame.Server;

/// <summary>描述本次导入锁定的客户端版本与资源对象，替代写死的版本目录和对象哈希。</summary>
public sealed class ClientSnapshot
{
    /// <summary>快照结构版本，结构变化时递增并拒绝旧文件。</summary>
    public int FormatVersion { get; init; }
    /// <summary>客户端版本号，用于拼接 /h32/&lt;版本&gt;/ 资源路径。</summary>
    public string Version { get; init; } = "";
    /// <summary>主包声明的协议摘要，服务端必须原样回复，否则客户端强制退出。</summary>
    public string ProtoMd5 { get; init; } = "";
    /// <summary>生成快照的采集目录，用于拒绝跨目录复用快照。</summary>
    public string CaptureRoot { get; init; } = "";
    /// <summary>主包、配置、场景和地图四个业务对象。</summary>
    public Dictionary<string, ClientSnapshotPin> Sources { get; init; } = new(StringComparer.Ordinal);
    /// <summary>客户端启动必须命中的全部对象，按播放顺序无关。</summary>
    public List<ClientSnapshotPin> Pins { get; init; } = [];

    /// <summary>解包与分析脚本固定读取的业务对象名。</summary>
    private static readonly string[] RequiredSources = ["main", "config", "areas", "maps"];
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>按资源清单同目录的默认文件名推导快照路径。</summary>
    /// <param name="resourceIndexPath">已配置的资源清单路径。</param>
    /// <returns>同目录下的 client-snapshot.json。</returns>
    public static string DefaultPath(string resourceIndexPath) =>
        Path.Combine(Path.GetDirectoryName(resourceIndexPath) ?? AppContext.BaseDirectory, "client-snapshot.json");

    /// <summary>读取并校验快照，拒绝跨目录、缺对象或哈希与文件名不符的条目。</summary>
    /// <param name="file">快照文件路径。</param>
    /// <returns>通过校验的快照。</returns>
    /// <exception cref="FileNotFoundException">尚未运行导入脚本。</exception>
    /// <exception cref="InvalidDataException">快照格式、版本或对象条目无效。</exception>
    public static ClientSnapshot Load(string file)
    {
        // 快照由导入脚本生成，缺失时提示重新导入而不是退回固定版本。
        if (!File.Exists(file))
            throw new FileNotFoundException("尚未生成客户端快照，请先运行 Import-Captures.cmd。", file);
        ClientSnapshot? snapshot;
        try
        {
            using FileStream stream = new(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            snapshot = JsonSerializer.Deserialize<ClientSnapshot>(stream, Options);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("客户端快照格式损坏，请重新运行 Import-Captures.cmd。", exception);
        }
        // 结构版本不符说明快照与当前服务端不匹配。
        if (snapshot is null || snapshot.FormatVersion != 1)
            throw new InvalidDataException("客户端快照版本不受支持，请重新运行 Import-Captures.cmd。");
        // 版本号直接拼进资源路径，只允许纯数字。
        if (snapshot.Version.Length is 0 or > 9 || !snapshot.Version.All(char.IsAsciiDigit))
            throw new InvalidDataException("客户端快照的版本号无效，请重新运行 Import-Captures.cmd。");
        // 协议摘要必须与客户端主包一致，否则握手后会被强制退出。
        if (!IsHash(snapshot.ProtoMd5, 32))
            throw new InvalidDataException("客户端快照的协议摘要无效，请重新运行 Import-Captures.cmd。");
        foreach ((string name, ClientSnapshotPin? pin) in snapshot.Sources)
            Validate(pin, "sources/" + name);
        foreach (string name in RequiredSources)
        {
            // 解包与服务端地图加载依赖这四个对象，缺一项都不能启动。
            if (!snapshot.Sources.ContainsKey(name))
                throw new InvalidDataException($"客户端快照缺少 {name} 对象，请重新运行 Import-Captures.cmd。");
        }
        // 没有任何钉住对象时无法保证客户端启动资源。
        if (snapshot.Pins.Count == 0)
            throw new InvalidDataException("客户端快照未钉住任何资源，请重新运行 Import-Captures.cmd。");
        HashSet<string> urls = new(StringComparer.Ordinal);
        foreach (ClientSnapshotPin? pin in snapshot.Pins)
        {
            Validate(pin, "pins");
            // 同一路径不能映射到两个对象，否则服务端行为不确定。
            if (!urls.Add(pin!.UrlPath))
                throw new InvalidDataException("客户端快照包含重复资源路径：" + pin.UrlPath);
        }
        foreach ((string name, ClientSnapshotPin? pin) in snapshot.Sources)
        {
            ClientSnapshotPin source = pin!;
            // 业务对象必须同时出现在钉住清单中，否则启动仍会缺资源。
            if (!snapshot.Pins.Any(item => item is not null && item.UrlPath == source.UrlPath &&
                item.ObjectPath == source.ObjectPath))
                throw new InvalidDataException($"客户端快照未钉住 {name} 对象，请重新运行 Import-Captures.cmd。");
        }
        return snapshot;
    }

    /// <summary>取得已校验的业务对象条目。</summary>
    /// <param name="name">sources 中的对象名。</param>
    /// <returns>对应的快照条目。</returns>
    public ClientSnapshotPin Source(string name) => Sources[name];

    /// <summary>校验单个条目，路径必须限定在 h32 与 objects 目录内。</summary>
    /// <param name="pin">待校验条目。</param>
    /// <param name="label">用于错误提示的来源标签。</param>
    private static void Validate(ClientSnapshotPin? pin, string label)
    {
        // 资源路径必须落在 h32 目录，且不含转义、查询和片段。
        if (pin is null || string.IsNullOrEmpty(pin.UrlPath) ||
            !pin.UrlPath.StartsWith("/h32/", StringComparison.Ordinal) ||
            pin.UrlPath.IndexOfAny(['\\', '%', '?', '#']) >= 0 ||
            string.IsNullOrWhiteSpace(pin.ObjectPath) || Path.IsPathRooted(pin.ObjectPath) ||
            pin.ObjectPath.Split('/').Any(part => part.Length == 0 || part is "." or "..") ||
            !IsHash(pin.Sha256) || pin.Length <= 0)
            throw new InvalidDataException($"客户端快照的 {label} 条目无效，请重新运行 Import-Captures.cmd。");
        // 采集对象以哈希命名，文件名必须与哈希一致，否则钉住校验必然失败。
        if (!string.Equals(Path.GetFileNameWithoutExtension(pin.ObjectPath), pin.Sha256,
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"客户端快照的 {label} 哈希与对象文件名不一致，请重新运行 Import-Captures.cmd。");
    }

    /// <summary>按指定长度校验十六进制哈希，空值不视为有效摘要。</summary>
    /// <param name="value">待判断文本。</param>
    /// <param name="length">要求的字符数，默认 64 位 SHA256；MD5 使用 32 位。</param>
    /// <returns>是否为长度匹配的十六进制文本。</returns>
    private static bool IsHash(string? value, int length = 64) =>
        value is not null && value.Length == length && value.All(char.IsAsciiHexDigit);
}

/// <summary>快照中的一条资源映射：客户端路径、采集对象与正文哈希。</summary>
public sealed class ClientSnapshotPin
{
    /// <summary>客户端请求的 h32 路径。</summary>
    public string UrlPath { get; init; } = "";
    /// <summary>相对 captures/objects 的对象路径。</summary>
    public string ObjectPath { get; init; } = "";
    /// <summary>对象正文的 SHA256，同时是对象文件名。</summary>
    public string Sha256 { get; init; } = "";
    /// <summary>对象正文长度，用于导入阶段交叉核对。</summary>
    public long Length { get; init; }
}
