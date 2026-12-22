using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace WebGame.Server;

/// <summary>统一使用采集对象库和资源表，必要时补下载官方静态资源。</summary>
public sealed partial class StaticResourceHelper
{
    private sealed record ResourceEntry(string Path, string Hash, long Length, string ContentType, DateTimeOffset Time);
    private sealed record ResourceTable(int FormatVersion, string CaptureRoot, DateTimeOffset GeneratedAt,
        List<ResourceTableEntry> Entries);
    private sealed record ResourceTableEntry(string UrlPath, string ObjectPath, string Sha256, long Length,
        DateTimeOffset StoredAt);
    private static readonly JsonSerializerOptions TableOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly ServerSettings settings;
    private readonly ConcurrentDictionary<string, ResourceEntry> entries = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> verified = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> missing = new(StringComparer.Ordinal);
    private readonly object missingFileLock = new();
    private const int MaximumDiagnosticPaths = 1024;
    private const long MaximumMissingLogLength = 2 * 1024 * 1024;
    private readonly string objectRoot;
    private readonly Uri resourceBaseUri;
    private readonly string resourceBaseUrl;
    private int rejected;
    // 客户端卡在“正在加载游戏地图”时服务端原先完全静默：404 不打日志、正常响应也不打，
    // 无法判断是客户端没请求还是某个资源返回空。这里按路径去重记录一次 404，
    // 让下次复现能直接看到卡在哪个文件。
    private readonly ConcurrentDictionary<string, byte> loggedMissing = new(StringComparer.Ordinal);
    public int Count => entries.Count;
    public static string ResourceTablePath => Path.Combine(AppContext.BaseDirectory, "Data", "resource-table.json");
    // 曾把主包换成打过 gainItemTap 补丁的对象，但客户端加载器会按版本清单校验主包，
    // 换内容直接报“缺少或无法加载资源：/h32/1402/main.min.js”，已回滚为采集到的原始主包。
    public const string MainHash = "9589ea2b96a06fcff0190e214b810ad210505ecf9a4909e9cb911628e846cf03";

    /// <summary>绑定资源目录，禁止服务任意磁盘路径。</summary>
    /// <param name="settings">服务器配置。</param>
    public StaticResourceHelper(ServerSettings settings)
    {
        this.settings = settings;
        resourceClient = CreateResourceClient(settings.ResourceReferer);
        objectRoot = Path.GetFullPath(Path.Combine(settings.CaptureRoot, "objects")) + Path.DirectorySeparatorChar;
        resourceBaseUri = settings.ResourceBaseUri;
        resourceBaseUrl = settings.ResourceBaseUrl.TrimEnd('/');
        // 每 5 秒扫描一次在途静态请求，把超过 8 秒的挂起直接写进日志。
        stuckWatchdog ??= new System.Threading.Timer(_ =>
        {
            try
            {
                LogStuckRequests();
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
            }
        }, null, 5000, 5000);
    }

    /// <summary>在途请求看门狗，全进程一份。</summary>
    private static System.Threading.Timer? stuckWatchdog;

    /// <summary>加载主资源表并恢复未完成提交，不遍历历史会话。</summary>
    /// <exception cref="InvalidDataException">资源表无效或属于其他采集目录，须手动重新生成。</exception>
    /// <returns>主表加载和提交恢复完成的任务。</returns>
    public async Task LoadAsync()
    {
        Stopwatch elapsed = Stopwatch.StartNew();
        if (!Directory.Exists(objectRoot))
            throw new DirectoryNotFoundException("采集对象目录不存在：" + objectRoot);
        if (!File.Exists(ResourceTablePath))
            throw new FileNotFoundException("尚未生成服务端资源表，请先点击“重新生成资源表”，完成后再启动服务。",
                ResourceTablePath);
        ReadResourceTable();
        PinRequiredResources();
        await RecoverResourceUpdateAsync(CancellationToken.None);
        UIMessage.SendUIMsg($"本地资源表已加载：{entries.Count:N0} 条，耗时 {elapsed.Elapsed.TotalSeconds:F2} 秒。");
        UIMessage.SendUIMsg($"缺失资源自动下载：{(settings.AutoDownloadMissing ? "开启" : "关闭")}，统一对象目录：{objectRoot}");
    }

    /// <summary>手动扫描历史索引，生成去重资源表；完整写入后才原子替换旧表。</summary>
    /// <returns>供窗口日志和完成弹窗共用的条数、耗时与保存路径。</returns>
    public async Task<string> RebuildResourceTableAsync()
    {
        Stopwatch elapsed = Stopwatch.StartNew();
        if (!Directory.Exists(objectRoot))
            throw new DirectoryNotFoundException("采集对象目录不存在：" + objectRoot);
        entries.Clear();
        verified.Clear();
        rejected = 0;
        UIMessage.SendUIMsg("正在合并历史会话、共享缓存和下载清单，生成服务端资源表……");
        // 会话路径相对于会话目录，持久缓存路径相对于 captures；不修改可能仍在追加的日志。
        foreach (string directory in Directory.EnumerateDirectories(settings.CaptureRoot, "session-*").Order())
            ReadIndex(Path.Combine(directory, "resources.jsonl"), directory, false);
        ReadIndex(Path.Combine(settings.CaptureRoot, "cache-index.jsonl"), settings.CaptureRoot, true);
        if (File.Exists(settings.ResourceIndexPath))
            ReadIndex(settings.ResourceIndexPath, Path.GetDirectoryName(settings.CaptureRoot)!, false);
        PinRequiredResources();
        await RecoverResourceUpdateAsync(CancellationToken.None);
        await WriteResourceTableAsync(entries.ToArray(), CancellationToken.None);
        return $"资源表生成完成：{entries.Count:N0} 条，无效索引 {rejected:N0} 条，" +
            $"耗时 {elapsed.Elapsed.TotalSeconds:F2} 秒。\n文件：{ResourceTablePath}";
    }

    /// <summary>恢复精简映射，只校验表结构与路径边界；正文校验延迟到关键文件和实际请求。</summary>
    /// <exception cref="InvalidDataException">表损坏、存在重复映射或对象目录不匹配。</exception>
    private void ReadResourceTable()
    {
        ResourceTable? table;
        try
        {
            using FileStream stream = new(ResourceTablePath, FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete);
            table = JsonSerializer.Deserialize<ResourceTable>(stream, TableOptions);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("服务端资源表格式损坏，请点击“重新生成资源表”。", exception);
        }
        if (table is null || table.FormatVersion != 1 || string.IsNullOrWhiteSpace(table.CaptureRoot) ||
            table.Entries is null || table.Entries.Count == 0)
            throw new InvalidDataException("服务端资源表版本或采集目录不匹配，请点击“重新生成资源表”。");
        // 整合包换机解压后采集目录必然变化（表里记的是打包机的绝对路径，对象路径本身是相对 objects 的）。
        // 这里直接把目录改写成当前机器上的目录并回写，避免玩家还得手动点“重新生成资源表”。
        string currentRoot = Path.GetFullPath(settings.CaptureRoot);
        if (!Path.TrimEndingDirectorySeparator(Path.GetFullPath(table.CaptureRoot)).Equals(
                Path.TrimEndingDirectorySeparator(currentRoot), StringComparison.OrdinalIgnoreCase))
        {
            UIMessage.SendUIMsg($"资源表采集目录已迁移：{table.CaptureRoot} → {currentRoot}（自动改写，对象路径不变）");
            table = table with { CaptureRoot = currentRoot };
            try
            {
                string relocated = ResourceTablePath + ".relocated";
                File.WriteAllText(relocated, JsonSerializer.Serialize(table, TableOptions));
                File.Move(relocated, ResourceTablePath, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                UIMessage.SendUIMsg($"资源表目录改写失败（本次运行仍按新目录读取）：{ex.Message}");
            }
        }
        foreach (ResourceTableEntry item in table.Entries)
        {
            // 生成表依旧不能公开任意文件；启动不扫描文件，首次请求时才检查正文。
            if (item is null || string.IsNullOrEmpty(item.UrlPath) || !item.UrlPath.StartsWith("/h32/", StringComparison.Ordinal) ||
                item.UrlPath.IndexOfAny(['?', '#']) >= 0 || !ValidPath(item.UrlPath) ||
                string.IsNullOrWhiteSpace(item.ObjectPath) || Path.IsPathRooted(item.ObjectPath) ||
                item.Length <= 0 || item.Sha256 is not { Length: 64 } || !item.Sha256.All(char.IsAsciiHexDigit))
                throw new InvalidDataException("服务端资源表包含无效条目，请点击“重新生成资源表”。");
            string fullPath = Path.GetFullPath(Path.Combine(objectRoot, item.ObjectPath));
            if (!fullPath.StartsWith(objectRoot, StringComparison.OrdinalIgnoreCase) ||
                !entries.TryAdd(item.UrlPath, new ResourceEntry(fullPath, item.Sha256.ToLowerInvariant(),
                    item.Length, Mime(item.UrlPath), item.StoredAt)))
                throw new InvalidDataException("服务端资源表包含越界或重复映射，请点击“重新生成资源表”。");
        }
    }

    /// <summary>固定并验证启动关键对象，避免主包与核心配置漂移到其他采集版本。</summary>
    private void PinRequiredResources()
    {
        // 固定分析快照，避免主包和核心配置被后续线上版本替换。
        Pin("/h32/1402/1402.json", "31/31aba563e784320665532433282394234d6c6d1971c080c16a4d2b535c73b079.json");
        Pin("/h32/1402/main.min.js", MainHash[..2] + "/" + MainHash + ".js");
        Pin("/h32/297/lib.min.js", "df/dfc551108779e205ae4bbfd2c13450ebaa3cc29490837232553bdc102bef2bc5.js");
        Pin("/h32/0/thm.min.js", "cc/ccad793aba6e17ca33ea3cb50d6ff3c7baa7d05ec0f1b4aaba93f008390543b2.js");
        Pin("/h32/1389/resource/default.res.json", "73/73e468fac028e538b63843d6a4abbe05bad151233bf34d5b45744f7f5eda619f.json");
        Pin("/h32/1389/gameEui.cfg", "f9/f9c4221b079c78fccd2c89a66e47011a2d7540fdc8bc4c209e994b693acbb091.cfg");
        Pin("/h32/1402/resource/cfg/config.cfg", "8e/8e275d292b0a0a3d9b0bc625ecd69220c6d95fcaa6bdf488b7f25d52d74fdee6.cfg");
        Pin("/h32/1400/resource/cfg/ScenesAreaConfig.cfg", "8f/8f961cc9a5aec2f17b52b34815ac445a941ecb99bf1d8bbbf1d00b5988b14be6.cfg");
        Pin("/h32/1353/map/maps.data", "03/039fc2d85e3ec7f4cdf2cb16d5b782bdb5a8459e8a054d68fef3a850691a5533.data");
    }

    /// <summary>验证一个必须存在的本地文件并返回其对象路径。</summary>
    /// <param name="urlPath">原始 h32 资源路径。</param><returns>验证通过的绝对文件路径。</returns>
    public string Require(string urlPath)
    {
        if (!entries.TryGetValue(urlPath, out ResourceEntry? entry))
            throw new FileNotFoundException("缺少首阶段必需资源：" + urlPath);
        Verify(entry);
        return entry.Path;
    }

    /// <summary>优先提供已映射对象，缺失时按配置补下载；文件响应支持范围请求和条件缓存。</summary>
    /// <param name="context">当前静态请求。</param><param name="stopping">宿主停止时取消下载的信号。</param>
    public async Task ServeAsync(HttpContext context, CancellationToken stopping)
    {
        string path = context.Request.Path.Value ?? "";
        if (!ValidPath(path))
        {
            LogMissingOnce("静态资源拒绝（路径非法）：" + path);
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        // 进图卡在固定百分比时，日志里既没有 404 也没有下载记录，无法判断是不是某个请求永远不返回。
        // 这里登记在途请求并由看门狗扫描超过 8 秒仍未完成的路径，卡住的文件会被直接点名。
        string trace = path + "#" + Interlocked.Increment(ref requestSerial);
        InFlight[trace] = (path, Stopwatch.GetTimestamp());
        try
        {
            entries.TryGetValue(path, out ResourceEntry? entry);
            bool needsDownload = entry is null;
            if (entry is not null)
            {
                try
                {
                    // 普通对象首次访问校验正文，缺失或损坏都通过同一补下载入口修复。
                    Verify(entry);
                }
                catch (Exception ex) when (entry.Time != DateTimeOffset.MaxValue &&
                    (ex is IOException or UnauthorizedAccessException or InvalidDataException))
                {
                    needsDownload = true;
                }
            }
            // 固定主包和核心配置校验失败直接报错，禁止在线替换。
            if (needsDownload || entry is null)
            {
                using CancellationTokenSource cancel =
                    CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, stopping);
                entry = await ResolveMissingResourceAsync(path, cancel.Token);
                if (entry is null)
                {
                    LogMissingOnce("静态资源404（补下载未成功）：" + path);
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }
            }
            context.Response.Headers.CacheControl = "public,max-age=86400";
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            await Results.File(entry.Path, entry.ContentType, lastModified: File.GetLastWriteTimeUtc(entry.Path),
                entityTag: new EntityTagHeaderValue("\"" + entry.Hash + "\""), enableRangeProcessing: true)
                .ExecuteAsync(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested || stopping.IsCancellationRequested)
        {
            // 取消时中断响应，避免停服取消下载被浏览器当成成功的空资源。
            context.Abort();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            UIMessage.SendUIMsg($"资源读取失败：{path}，{ex.Message}");
            // 已开始的文件响应只能结束连接，不能再次改写状态和响应头。
            if (context.Response.HasStarted)
                context.Abort();
            else
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        }
        finally
        {
            InFlight.TryRemove(trace, out _);
        }
    }

    /// <summary>在途静态请求登记表（键含序号，同一路径并发也各自独立）。</summary>
    private static readonly ConcurrentDictionary<string, (string Path, long Started)> InFlight =
        new(StringComparer.Ordinal);

    /// <summary>在途请求序号，保证同一路径的多个并发请求可区分。</summary>
    private static int requestSerial;

    /// <summary>
    /// 扫描超过 8 秒仍未完成的静态请求并点名。
    /// 客户端“正在加载游戏地图”卡死时，这类挂起请求就是根因；正常静态响应都在毫秒级。
    /// </summary>
    public static void LogStuckRequests()
    {
        long now = Stopwatch.GetTimestamp();
        double seconds = (double)now / Stopwatch.Frequency;
        int logged = 0;
        foreach (KeyValuePair<string, (string Path, long Started)> pair in InFlight)
        {
            double age = seconds - (double)pair.Value.Started / Stopwatch.Frequency;
            if (age < 8)
                continue;
            UIMessage.SendLogger($"静态请求卡住 {age:F0} 秒：{pair.Value.Path}");
            if (++logged >= 12)
                break;
        }
    }

    /// <summary>读取完整 JSONL 行，跳过采集进程尚未写完的尾行。</summary>
    /// <param name="file">索引文件。</param><param name="baseDirectory">对象相对路径基目录。</param>
    /// <param name="cacheIndex">是否为持久缓存格式。</param>
    private void ReadIndex(string file, string baseDirectory, bool cacheIndex)
    {
        if (!File.Exists(file))
            return;
        using FileStream stream = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using StreamReader reader = new(stream);
        while (reader.ReadLine() is string line)
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(line);
                JsonElement root = doc.RootElement;
                string url = Text(root, "url");
                string relative = Text(root, "path");
                string hash = Text(root, "sha256");
                long length = root.TryGetProperty("length", out JsonElement size) ? size.GetInt64() : 0;
                DateTimeOffset time = DateTimeOffset.MinValue;
                _ = DateTimeOffset.TryParse(Text(root, cacheIndex ? "storedAt" : "time"), out time);
                if (root.TryGetProperty("request", out JsonElement request))
                {
                    // 仅接受实际完整正文；失败或不完整响应不进入静态服务。
                    string result = Text(root, "result");
                    if (result is not ("saved" or "local" or "partial") ||
                        Text(request, "method") != "GET")
                        continue;
                    url = Text(request, "url");
                    if (!root.TryGetProperty("response", out JsonElement response) ||
                        response.ValueKind != JsonValueKind.Object)
                        continue;
                    // local 的 path/length 已描述完整缓存对象，其他响应必须确认为完整正文。
                    if (result != "local" && !CompleteResponse(response, length))
                        continue;
                    if (result == "local")
                        _ = DateTimeOffset.TryParse(Text(root, "cacheStoredAt"), out time);
                }
                if (relative.Length == 0 && root.TryGetProperty("object", out JsonElement candidate))
                {
                    relative = candidate.GetString() ?? "";
                    // 候选下载索引不一定给 hash，优先保留已有日志条目。
                    hash = Path.GetFileNameWithoutExtension(relative);
                }
                // 只接受配置资源站的同源地址，避免索引把下载器带到任意主机。
                if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ||
                    uri.Scheme != resourceBaseUri.Scheme ||
                    !string.Equals(uri.Host, resourceBaseUri.Host, StringComparison.OrdinalIgnoreCase) ||
                    uri.Port != resourceBaseUri.Port || uri.UserInfo.Length != 0 ||
                    uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
                    uri.AbsolutePath.Contains("%2f", StringComparison.OrdinalIgnoreCase) ||
                    uri.AbsolutePath.Contains("%5c", StringComparison.OrdinalIgnoreCase))
                    continue;
                // URL 会转义中文和空格；解码后与浏览器请求路径一致，但禁止编码分隔符和二次转义。
                string urlPath = Uri.UnescapeDataString(uri.AbsolutePath);
                if (!ValidPath(urlPath))
                    continue;
                string fullPath = Path.GetFullPath(Path.Combine(baseDirectory, relative));
                if (!fullPath.StartsWith(objectRoot, StringComparison.OrdinalIgnoreCase) ||
                    hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || !File.Exists(fullPath))
                    continue;
                if (length <= 0 || new FileInfo(fullPath).Length != length)
                    continue;
                ResourceEntry entry = new(fullPath, hash.ToLowerInvariant(), length,
                    Mime(urlPath), time);
                if (!entries.TryGetValue(urlPath, out ResourceEntry? previous) || time >= previous.Time)
                    entries[urlPath] = entry;
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException or FormatException or OverflowException)
            {
                // 记录拒绝数而不是输出原始日志行，防止认证正文进入服务端日志。
                rejected++;
            }
        }
    }

    /// <summary>拒绝把 HTTP 分段正文当作完整音频或资源文件。</summary>
    /// <param name="response">采集到的响应元数据。</param>
    /// <param name="length">磁盘正文长度。</param><returns>是否为完整的成功响应。</returns>
    private static bool CompleteResponse(JsonElement response, long length)
    {
        if (length <= 0 || Text(response, "mimeType").StartsWith("text/html", StringComparison.OrdinalIgnoreCase) ||
            !response.TryGetProperty("status", out JsonElement status) || !status.TryDouble(out double code))
            return false;
        if (code == 200)
            return true;
        if (code != 206 || !response.TryGetProperty("headers", out JsonElement headers) ||
            headers.ValueKind != JsonValueKind.Object)
            return false;
        foreach (JsonProperty header in headers.EnumerateObject())
        {
            if (header.Name.Equals("content-range", StringComparison.OrdinalIgnoreCase))
                return System.Net.Http.Headers.ContentRangeHeaderValue.TryParse(header.Value.GetString(), out var range) &&
                    range.Unit == "bytes" && range.HasRange && range.From == 0 &&
                    range.To + 1 == range.Length && range.Length == length;
        }
        return false;
    }

    /// <summary>将启动关键路径钉在已分析对象哈希上。</summary>
    /// <param name="urlPath">客户端访问路径。</param><param name="objectPath">objects 下的相对路径。</param>
    private void Pin(string urlPath, string objectPath)
    {
        string fullPath = Path.Combine(objectRoot, objectPath);
        FileInfo file = new(fullPath);
        if (!file.Exists)
            throw new FileNotFoundException("固定客户端对象缺失：" + urlPath);
        ResourceEntry entry = new(fullPath, Path.GetFileNameWithoutExtension(fullPath), file.Length,
            Mime(urlPath), DateTimeOffset.MaxValue);
        Verify(entry);
        entries[urlPath] = entry;
    }

    /// <summary>校验对象正文，拒绝损坏或被替换的内容。</summary>
    /// <param name="entry">已限定在对象目录内的条目。</param>
    private void Verify(ResourceEntry entry)
    {
        FileInfo info = new(entry.Path);
        string stamp = entry.Path + "|" + info.Length + "|" + info.LastWriteTimeUtc.Ticks;
        if (verified.ContainsKey(stamp))
            return;
        using FileStream stream = File.OpenRead(entry.Path);
        if (stream.Length != entry.Length ||
            !Convert.ToHexString(SHA256.HashData(stream)).Equals(entry.Hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("本地资源大小或 SHA256 不匹配。");
        verified.TryAdd(stamp, 0);
    }

    /// <summary>同一路径只记一次 404，避免客户端重试把日志刷满。</summary>
    /// <param name="text">日志正文。</param>
    private void LogMissingOnce(string text)
    {
        if (!loggedMissing.TryAdd(text, 0) || loggedMissing.Count > MaximumDiagnosticPaths)
            return;
        UIMessage.SendLogger(text);
    }

    /// <summary>只允许游戏版本路径和采集器支持的静态扩展名。</summary>
    /// <param name="path">URL 路径。</param><returns>是否为受支持资源。</returns>
    private static bool ValidPath(string path)
    {
        // 拒绝转义、控制字符和点路径，防止固定资源站 URL 被规范化到其他目录。
        if (path.Length > 2048 || path.IndexOfAny(['\\', '%', '?', '#']) >= 0 || path.Any(char.IsControl))
            return false;
        string[] parts = path.Split('/');
        return parts.Length >= 4 && parts[0].Length == 0 && parts[1] == "h32" && parts[2].Length > 0 &&
            parts[2].All(char.IsAsciiDigit) && parts.Skip(3).All(part => part.Length > 0 && part is not ("." or "..")) &&
            Path.GetExtension(path).ToLowerInvariant() is ".js" or ".json" or ".css" or ".png" or ".jpg" or
                ".jpeg" or ".gif" or ".webp" or ".svg" or ".fnt" or ".tmf" or ".cfg" or ".data" or
                ".bin" or ".mp3" or ".ogg" or ".wav" or ".wasm" or ".ktx" or ".ktx2" or ".txt" or ".woff" or ".woff2";
    }

    /// <summary>给无响应元数据的固定对象补充媒体类型。</summary>
    /// <param name="path">资源路径。</param><returns>媒体类型。</returns>
    private static string Mime(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".js" => "application/javascript", ".json" => "application/json",
        ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif", ".webp" => "image/webp", ".svg" => "image/svg+xml",
        ".mp3" => "audio/mpeg", ".ogg" => "audio/ogg", ".wav" => "audio/wav",
        ".css" => "text/css", ".wasm" => "application/wasm",
        ".woff" => "font/woff", ".woff2" => "font/woff2", _ => "application/octet-stream"
    };

    /// <summary>后台预取一组确定会被面板展示的资源，避免玩家首次打开时被补下载卡住近十秒。</summary>
    /// <param name="paths">已经过白名单校验的 h32 请求路径。</param>
    /// <param name="token">宿主停止信号。</param>
    /// <returns>全部路径处理完成的任务；单个失败只记日志，不影响其它资源。</returns>
    public async Task PrefetchAsync(IEnumerable<string> paths, CancellationToken token)
    {
        if (!settings.AutoDownloadMissing)
            return;
        int fetched = 0, skipped = 0;
        IReadOnlyList<string> targets = paths.Distinct(StringComparer.Ordinal).ToList();
        UIMessage.SendLogger($"资源预取开始：{targets.Count:N0} 个路径。");
        // 只开六路：既能在开服一两分钟内铺完面板资源，又不至于把官方站与本机带宽占满。
        await Parallel.ForEachAsync(targets,
            new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = token },
            async (path, token) =>
            {
                if (entries.ContainsKey(path))
                {
                    Interlocked.Increment(ref skipped);
                    return;
                }
                try
                {
                    if (await ResolveMissingResourceAsync(path, token).ConfigureAwait(false) is not null)
                        Interlocked.Increment(ref fetched);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or
                    UnauthorizedAccessException or InvalidDataException)
                {
                    // 预取只是把首次等待前移，失败仍然交给正常请求路径重试。
                    UIMessage.SendLogger($"资源预取失败：{path}，{ex.GetType().Name}");
                }
            }).ConfigureAwait(false);
        UIMessage.SendLogger($"资源预取完成：新增 {fetched:N0} 个，已有 {skipped:N0} 个。");
    }

    /// <summary>读取可选字符串字段。</summary>
    /// <param name="element">JSON 对象。</param><param name="name">字段名。</param><returns>字符串或空串。</returns>
    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? "" : "";

    /// <summary>记录有界、按最近访问保留的缺失路径，轮转诊断文件且不输出认证参数。</summary>
    /// <param name="path">请求路径。</param>
    private void RecordMissing(string path)
    {
        if (!settings.AutoDownloadMissing)
            return;
        lock (missingFileLock)
        {
            long now = Environment.TickCount64;
            if (missing.ContainsKey(path))
            {
                missing[path] = now;
                return;
            }
            if (missing.Count >= MaximumDiagnosticPaths)
                missing.Remove(missing.MinBy(pair => pair.Value).Key);
            missing[path] = now;
            UIMessage.SendLogger("缺少本地资源：" + path);
            try
            {
                string directory = Path.Combine(AppContext.BaseDirectory, "Data");
                Directory.CreateDirectory(directory);
                string logPath = Path.Combine(directory, "missing-resources.jsonl");
                // 最多保留当前和上一份诊断，避免随机缺口让日志永久累加。
                if (File.Exists(logPath) && new FileInfo(logPath).Length >= MaximumMissingLogLength)
                    File.Move(logPath, logPath + ".previous", overwrite: true);
                File.AppendAllText(logPath,
                    JsonSerializer.Serialize(new { time = DateTimeOffset.Now, path }) + Environment.NewLine);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 诊断文件故障不改变资源缺失的 404；下次访问允许再次尝试写入。
                missing.Remove(path);
                UIMessage.SendLogger("资源缺口清单写入失败：" + ex.GetType().Name);
            }
        }
    }
}
