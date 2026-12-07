using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WebGame.Collector;

/// <summary>记录可跨会话复用的完整静态正文，路径相对于采集根目录。</summary>
internal sealed record CachedResource(string Url, string Path, string Sha256, long Length,
    string ContentType, Dictionary<string, string> Headers, DateTimeOffset StoredAt);

/// <summary>保存一个已按内容哈希落盘的对象。</summary>
internal sealed record StoredObject(string FullPath, string Sha256, long Length);

/// <summary>限制缓存和批量下载范围，避免把登录接口或动态数据当作静态文件。</summary>
internal static class ResourceUrls
{
    public const string Root = "https://res.tzcq.longget.com/h32/";
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".js", ".json", ".css", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".svg",
        ".fnt", ".tmf", ".cfg", ".data", ".bin", ".mp3", ".ogg", ".wav", ".wasm",
        ".ktx", ".ktx2", ".txt", ".woff", ".woff2"
    };

    /// <summary>只接受已分析的游戏静态域名、数字版本目录和无查询参数的资源地址。</summary>
    public static bool TryParse(string value, out Uri uri, out string relativePath)
    {
        uri = null!;
        relativePath = "";
        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? parsed) ||
            parsed.Scheme != Uri.UriSchemeHttps || parsed.Host != "res.tzcq.longget.com" ||
            !parsed.IsDefaultPort || parsed.UserInfo.Length != 0 ||
            parsed.Query.Length != 0 || parsed.Fragment.Length != 0)
            return false;
        string[] parts = parsed.AbsolutePath.Split('/', 4);
        if (parts.Length != 4 || parts[1] != "h32" || parts[2].Length == 0 ||
            !parts[2].All(char.IsAsciiDigit) || !Extensions.Contains(System.IO.Path.GetExtension(parts[3])))
            return false;
        uri = parsed;
        relativePath = parts[3];
        return true;
    }

    /// <summary>根据扩展名补充缺失的媒体类型。</summary>
    public static string GuessContentType(string url)
    {
        return System.IO.Path.GetExtension(new Uri(url).AbsolutePath).ToLowerInvariant() switch
        {
            ".js" => "application/javascript",
            ".json" => "application/json",
            ".css" => "text/css",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            ".svg" => "image/svg+xml",
            ".mp3" => "audio/mpeg",
            ".ogg" => "audio/ogg",
            ".wav" => "audio/wav",
            ".wasm" => "application/wasm",
            ".woff" => "font/woff",
            ".woff2" => "font/woff2",
            _ => "application/octet-stream"
        };
    }

    /// <summary>按资源自身的版本映射解析同目录依赖，不继承父描述文件的版本号。</summary>
    /// <param name="relative">父文件相对于 h32 版本目录的路径。</param>
    /// <param name="dependency">描述文件中的相对文件名或受支持静态 URL。</param>
    /// <param name="versionUrls">已知资源路径到版本 URL 的映射。</param>
    /// <returns>受支持的完整资源地址；不支持的依赖返回空串。</returns>
    public static string ResolveDependency(string relative, string dependency, IReadOnlyDictionary<string, string> versionUrls)
    {
        if (TryParse(dependency, out Uri absolute, out _))
            return absolute.AbsoluteUri;
        if (string.IsNullOrWhiteSpace(dependency) || dependency.Contains("://", StringComparison.Ordinal) ||
            dependency.StartsWith('/') || dependency.IndexOfAny(['\\', '?', '#']) >= 0)
            return "";
        Uri parent = new("https://resource.invalid/" + relative);
        if (!Uri.TryCreate(parent, dependency, out Uri? resolved) || resolved.Host != parent.Host)
            return "";
        string key = resolved.AbsolutePath.TrimStart('/');
        string candidate = versionUrls.TryGetValue(key, out string? mapped) ? mapped : Root + "0/" + key;
        return TryParse(candidate, out Uri uri, out _) ? uri.AbsoluteUri : "";
    }

    /// <summary>读取 Egret 资源表、图集、字体及动画的已知文件依赖。</summary>
    /// <param name="root">已解析的 JSON 根对象。</param>
    /// <param name="relative">描述文件的资源相对路径。</param>
    /// <param name="versionUrls">当前资源版本映射。</param>
    /// <returns>通过 URL 白名单的依赖地址。</returns>
    public static IEnumerable<string> FindDependencies(JsonElement root, string relative,
        IReadOnlyDictionary<string, string> versionUrls)
    {
        if (root.ValueKind != JsonValueKind.Object)
            yield break;
        List<string> files = [];
        if (root.TryGetProperty("file", out JsonElement file) && file.ValueKind == JsonValueKind.String)
            files.Add(file.GetString()!);
        if (root.TryGetProperty("images", out JsonElement images) && images.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement image in images.EnumerateArray())
                if (image.ValueKind == JsonValueKind.String && image.GetString() is string name)
                    files.Add(System.IO.Path.HasExtension(name) ? name : name + ".png");
        }
        else if (root.TryGetProperty("mc", out _) && root.TryGetProperty("res", out _))
            files.Add(System.IO.Path.GetFileNameWithoutExtension(relative) + ".png");
        if (relative.EndsWith(".res.json", StringComparison.OrdinalIgnoreCase) &&
            root.TryGetProperty("resources", out JsonElement resources) && resources.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement resource in resources.EnumerateArray())
                if (resource.ValueKind == JsonValueKind.Object && JsonFields.Text(resource, "url") is { Length: > 0 } url)
                    files.Add(url);
        }
        foreach (string dependency in files)
        {
            string url = ResolveDependency(relative, dependency, versionUrls);
            if (url.Length != 0)
                yield return url;
        }
    }
}

/// <summary>复用旧采集对象，并持久化批量下载和新采集的 URL 映射。</summary>
internal sealed class ResourceCache
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly ConcurrentDictionary<string, CachedResource> _entries = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _observedUrls = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _journalGate = new(1, 1);
    private readonly Action<string> _message;
    private long _hits;
    private int _preferLocal = 1;

    public string RootDirectory { get; }
    public int Count => _entries.Count;
    public long Hits => Interlocked.Read(ref _hits);
    public bool PreferLocal
    {
        get => Volatile.Read(ref _preferLocal) == 1;
        set => Interlocked.Exchange(ref _preferLocal, value ? 1 : 0);
    }

    /// <summary>使用采集器现有的 objects 目录，避免复制已经下载的正文。</summary>
    public ResourceCache(string rootDirectory, Action<string> message)
    {
        RootDirectory = rootDirectory;
        _message = message;
    }

    /// <summary>启动只载入已生成清单；用户统计时再载入历史会话和共享缓存索引。</summary>
    /// <param name="manifestPath">启动时要载入的已生成 JSONL 清单。</param>
    /// <param name="includeSessionHistory">是否扫描旧会话资源日志。</param>
    /// <returns>清单、索引及所选历史会话导入完成的任务。</returns>
    public Task InitializeAsync(string? manifestPath = null, bool includeSessionHistory = false)
    {
        return Task.Run(() =>
        {
            int ignored = 0;
            if (includeSessionHistory)
            {
                // 完整历史只在用户主动统计时读取，避免启动阶段扫描大型会话日志。
                foreach (string directory in Directory.EnumerateDirectories(RootDirectory, "session-*").Order(StringComparer.Ordinal))
                {
                    string file = System.IO.Path.Combine(directory, "resources.jsonl");
                    if (!File.Exists(file))
                        continue;
                    foreach (string line in ReadSharedLines(file))
                    {
                        try
                        {
                            using JsonDocument document = JsonDocument.Parse(line);
                            JsonElement item = document.RootElement;
                            if (!item.TryGetProperty("request", out JsonElement request) ||
                                request.ValueKind != JsonValueKind.Object ||
                                JsonFields.Text(request, "method") != "GET")
                                continue;
                            // 失败请求也作为候选地址，供用户稍后用批量下载补齐。
                            if (ResourceUrls.TryParse(JsonFields.Text(request, "url"), out Uri observed, out _))
                                _observedUrls.TryAdd(observed.AbsoluteUri, 0);
                            if (!item.TryGetProperty("response", out JsonElement response) ||
                                response.ValueKind != JsonValueKind.Object)
                                continue;
                            string result = JsonFields.Text(item, "result");
                            long length = (long)JsonFields.Number(item, "length");
                            if (result is not ("saved" or "partial" or "local") || length <= 0 ||
                                !CompleteResponse(response, length))
                                continue;
                            string relative = JsonFields.Text(item, "path");
                            if (relative.Length == 0)
                                continue;
                            CachedResource entry = CreateEntry(JsonFields.Text(request, "url"),
                                System.IO.Path.GetFullPath(System.IO.Path.Combine(directory, relative)),
                                JsonFields.Text(item, "sha256"), length, response,
                                JsonFields.Text(item, "bodyEncoding") == "utf-8",
                                DateTimeOffset.TryParse(JsonFields.Text(item, result == "local" ? "cacheStoredAt" : "time"), CultureInfo.InvariantCulture,
                                    DateTimeStyles.None, out var savedAt) ? savedAt : DateTimeOffset.MinValue);
                            Import(entry);
                        }
                        catch (Exception exception) when (exception is JsonException or ArgumentException or IOException)
                        {
                            ignored++;
                        }
                    }
                }
            }
            string journal = System.IO.Path.Combine(RootDirectory, "cache-index.jsonl");
            if (includeSessionHistory && File.Exists(journal))
            {
                foreach (string line in ReadSharedLines(journal))
                {
                    try
                    {
                        CachedResource? entry = JsonSerializer.Deserialize<CachedResource>(line, Options);
                        if (entry is not null)
                            Import(entry);
                    }
                    catch (Exception exception) when (exception is JsonException or ArgumentException or IOException) { ignored++; }
                }
            }
            if (manifestPath is not null)
                ImportManifest(manifestPath, ref ignored);
            _message($"本地静态资源映射已载入：{Count:N0} 条，忽略无效或未写完记录 {ignored:N0} 条。");
        });
    }

    /// <summary>从已生成资源清单载入本地对象映射，不遍历历史会话或共享索引。</summary>
    /// <param name="manifestPath">清单 JSONL 的完整路径。</param>
    /// <param name="ignored">累积无效行数。</param>
    private void ImportManifest(string manifestPath, ref int ignored)
    {
        if (!File.Exists(manifestPath))
        {
            _message($"资源清单不存在：{manifestPath}。请点击“统计清单”生成后再重启。 ");
            return;
        }

        foreach (string line in ReadSharedLines(manifestPath))
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(line);
                JsonElement item = document.RootElement;
                if (item.ValueKind != JsonValueKind.Object)
                {
                    ignored++;
                    continue;
                }
                string url = JsonFields.Text(item, "url");
                string objectPath = JsonFields.Text(item, "object");
                long length = (long)JsonFields.Number(item, "length");
                string hash = JsonFields.Text(item, "sha256");
                if (!ResourceUrls.TryParse(url, out Uri uri, out _))
                    continue;
                _observedUrls.TryAdd(uri.AbsoluteUri, 0);
                if (objectPath.Length == 0 || length <= 0 || hash.Length == 0)
                    continue;
                string fullPath = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(RootDirectory)!, objectPath));
                string contentType = JsonFields.Text(item, "contentType");
                Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);
                if (item.TryGetProperty("headers", out JsonElement sourceHeaders) && sourceHeaders.ValueKind == JsonValueKind.Object)
                    foreach (JsonProperty property in sourceHeaders.EnumerateObject())
                        if (IsReplayHeader(property.Name) && property.Value.ValueKind == JsonValueKind.String &&
                            property.Value.GetString() is string value &&
                            !value.Contains('\r') && !value.Contains('\n'))
                            headers[property.Name] = value;
                DateTimeOffset storedAt = DateTimeOffset.TryParse(JsonFields.Text(item, "storedAt"), CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out DateTimeOffset parsed) ? parsed : DateTimeOffset.MinValue;
                CachedResource entry = new(uri.AbsoluteUri,
                    Path.GetRelativePath(RootDirectory, fullPath), hash, length,
                    contentType.Length > 0 ? contentType : ResourceUrls.GuessContentType(uri.AbsoluteUri), headers, storedAt);
                Import(entry);
            }
            catch (Exception exception) when (exception is JsonException or ArgumentException or IOException or UnauthorizedAccessException)
            {
                ignored++;
            }
        }
    }

    /// <summary>只接受本地回放使用的跨域响应头，避免清单注入任意响应头。</summary>
    /// <param name="name">清单中的响应头名称。</param>
    /// <returns>该名称是否属于采集器记录的安全响应头集合。</returns>
    private static bool IsReplayHeader(string name)
    {
        return name.Equals("access-control-allow-origin", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("access-control-allow-credentials", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("access-control-expose-headers", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("cross-origin-resource-policy", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("timing-allow-origin", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>取得已观察到的静态地址快照，包括没有完整正文的历史请求。</summary>
    /// <returns>按完整版本 URL 去重的地址。</returns>
    public string[] GetKnownUrls() => _observedUrls.Keys.Concat(_entries.Keys).Distinct(StringComparer.Ordinal).ToArray();

    /// <summary>取得当前完整本地对象索引快照，供离线清单解析描述文件。</summary>
    /// <returns>与并发注册操作独立的索引数组；读取正文仍需核对哈希。</returns>
    public CachedResource[] GetSnapshot() => _entries.Values.ToArray();

    /// <summary>读取活动 JSONL 文件时允许原进程继续写入。</summary>
    private static IEnumerable<string> ReadSharedLines(string file)
    {
        using StreamReader reader = new(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), Encoding.UTF8);
        while (reader.ReadLine() is string line)
            if (!string.IsNullOrWhiteSpace(line))
                yield return line;
    }

    /// <summary>导入时验证 URL、对象目录和大小，不信任索引中任意文件路径。</summary>
    private void Import(CachedResource entry)
    {
        if (string.IsNullOrWhiteSpace(entry.Url) || string.IsNullOrWhiteSpace(entry.Path) ||
            string.IsNullOrWhiteSpace(entry.Sha256) || string.IsNullOrWhiteSpace(entry.ContentType) ||
            entry.ContentType.Contains('\r') || entry.ContentType.Contains('\n') || entry.Headers is null ||
            !ResourceUrls.TryParse(entry.Url, out Uri uri, out _) ||
            entry.Length is <= 0 or > CaptureStore.MaxBodyBytes || entry.Sha256.Length != 64 ||
            !entry.Sha256.All(char.IsAsciiHexDigit) || !ValidFile(entry))
            return;
        // 旧会话与缓存日志可能交错写入，按保存时间选择，避免旧日志覆盖新正文。
        _entries.AddOrUpdate(uri.AbsoluteUri, entry, (_, previous) => entry.StoredAt >= previous.StoredAt ? entry : previous);
    }

    /// <summary>只允许 objects 目录内存在且长度匹配的完整对象参与缓存。</summary>
    private bool ValidFile(CachedResource entry)
    {
        string full = System.IO.Path.GetFullPath(System.IO.Path.Combine(RootDirectory, entry.Path));
        string allowed = System.IO.Path.Combine(RootDirectory, "objects") + System.IO.Path.DirectorySeparatorChar;
        return full.StartsWith(allowed, StringComparison.OrdinalIgnoreCase) &&
            File.Exists(full) && new FileInfo(full).Length == entry.Length;
    }

    /// <summary>查询原始静态 URL；缺失或截断的对象退回网络获取。</summary>
    public bool TryGet(string url, out CachedResource entry)
    {
        entry = null!;
        if (!ResourceUrls.TryParse(url, out Uri uri, out _) || !_entries.TryGetValue(uri.AbsoluteUri, out CachedResource? found))
            return false;
        if (!ValidFile(found))
        {
            _entries.TryRemove(uri.AbsoluteUri, out _);
            return false;
        }
        entry = found;
        return true;
    }

    /// <summary>读取缓存正文，并在用于浏览器前核对内容哈希。</summary>
    public async Task<byte[]> ReadBodyAsync(CachedResource entry)
    {
        byte[] bytes = await File.ReadAllBytesAsync(System.IO.Path.Combine(RootDirectory, entry.Path)).ConfigureAwait(false);
        if (bytes.LongLength != entry.Length ||
            !Convert.ToHexString(SHA256.HashData(bytes)).Equals(entry.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            _entries.TryRemove(entry.Url, out _);
            throw new IOException("本地资源校验失败，将改用线上资源。");
        }
        return bytes;
    }

    /// <summary>累计成功由本地正文完成的浏览器请求。</summary>
    public void CountHit()
    {
        Interlocked.Increment(ref _hits);
    }

    /// <summary>按哈希原子保存正文，并兼容浏览器采集和批量下载同时落盘。</summary>
    public async Task<StoredObject> StoreObjectAsync(byte[] bytes, string extension)
    {
        if (bytes.Length > CaptureStore.MaxBodyBytes)
            throw new IOException("资源超过 64 MB 上限。");
        string hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        string directory = System.IO.Path.Combine(RootDirectory, "objects", hash[..2]);
        Directory.CreateDirectory(directory);
        string destination = System.IO.Path.Combine(directory, hash + extension);
        if (File.Exists(destination))
        {
            byte[] existing = await File.ReadAllBytesAsync(destination);
            if (existing.AsSpan().SequenceEqual(bytes))
                return new StoredObject(destination, hash, bytes.Length);
        }
        string temporary = System.IO.Path.Combine(directory, $"{hash}.{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes);
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
        return new StoredObject(destination, hash, bytes.Length);
    }

    /// <summary>把浏览器完整响应加入共享缓存，排除接口、错误正文和局部片段。</summary>
    public async Task RegisterCapturedAsync(RequestCapture capture, StoredObject stored, bool textBody)
    {
        string url = JsonFields.Text(capture.Request, "url");
        if (!ResourceUrls.TryParse(url, out _, out _) || JsonFields.Text(capture.Request, "method") != "GET" ||
            capture.Response is not JsonElement response || !CompleteResponse(response, stored.Length))
            return;
        await RegisterAsync(CreateEntry(url, stored.FullPath, stored.Sha256, stored.Length, response, textBody, DateTimeOffset.UtcNow));
    }

    /// <summary>只接受 200 全文或声明覆盖整个文件的 206 响应。</summary>
    private static bool CompleteResponse(JsonElement response, long length)
    {
        if (length <= 0 || Header(response, "content-type").StartsWith("text/html", StringComparison.OrdinalIgnoreCase) ||
            JsonFields.Text(response, "mimeType") == "text/html")
            return false;
        double status = JsonFields.Number(response, "status");
        if (status == 200)
            return true;
        return status == 206 && ContentRangeHeaderValue.TryParse(Header(response, "content-range"), out var range) &&
            range.Unit == "bytes" && range.HasRange && range.From == 0 && range.To + 1 == range.Length && range.Length == length;
    }

    /// <summary>以不区分大小写的方式读取 CDP 响应头。</summary>
    internal static string Header(JsonElement response, string name)
    {
        if (response.TryGetProperty("headers", out JsonElement headers) && headers.ValueKind == JsonValueKind.Object)
            foreach (JsonProperty field in headers.EnumerateObject())
                if (field.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    return field.Value.GetString() ?? "";
        return "";
    }

    /// <summary>提取回放所需头信息，避免复用压缩长度、Cookie 或传输编码。</summary>
    private CachedResource CreateEntry(string url, string fullPath, string hash, long length,
        JsonElement response, bool textBody, DateTimeOffset storedAt)
    {
        Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);
        foreach (string name in new[]
        {
            "access-control-allow-origin", "access-control-allow-credentials", "access-control-expose-headers",
            "cross-origin-resource-policy", "timing-allow-origin"
        })
        {
            string value = Header(response, name);
            if (value.Length > 0 && !value.Contains('\r') && !value.Contains('\n'))
                headers[name] = value;
        }
        string type = Header(response, "content-type");
        if (string.IsNullOrWhiteSpace(type))
            type = ResourceUrls.GuessContentType(url);
        if (textBody && MediaTypeHeaderValue.TryParse(type, out var media))
        {
            media.CharSet = "utf-8";
            type = media.ToString();
        }
        return new CachedResource(url, System.IO.Path.GetRelativePath(RootDirectory, fullPath).Replace('\\', '/'),
            hash, length, type, headers, storedAt);
    }

    /// <summary>先持久化 URL 映射，再发布给浏览器，重复内容无需重复追加索引。</summary>
    /// <param name="entry">已落盘且通过静态 URL 和对象路径校验的资源映射。</param>
    /// <returns>共享索引追加和内存映射发布完成的任务；索引写入失败时保留原映射。</returns>
    public async Task RegisterAsync(CachedResource entry)
    {
        if (!ResourceUrls.TryParse(entry.Url, out _, out _) || !ValidFile(entry))
            return;
        await _journalGate.WaitAsync();
        try
        {
            if (_entries.TryGetValue(entry.Url, out CachedResource? existing) &&
                existing.Sha256 == entry.Sha256 && existing.Path == entry.Path)
                return;
            string line = JsonSerializer.Serialize(entry, Options) + "\n";
            await using FileStream journal =
                await OpenJournalAsync(System.IO.Path.Combine(RootDirectory, "cache-index.jsonl"));
            if (journal.Length > 0)
            {
                // 异常退出可能留下半行；先隔开尾行，避免破坏下一条有效映射。
                journal.Position = journal.Length - 1;
                if (journal.ReadByte() != '\n')
                    await journal.WriteAsync(new byte[] { (byte)'\n' });
            }
            journal.Position = journal.Length;
            await journal.WriteAsync(Encoding.UTF8.GetBytes(line));
            _entries[entry.Url] = entry;
        }
        finally { _journalGate.Release(); }
    }

    /// <summary>保持索引单写入者语义，遇到其他进程占用时最多异步等待五秒。</summary>
    /// <param name="path">共享缓存索引的完整文件路径。</param>
    /// <returns>允许并发读取、独占写入的索引文件流，调用方负责释放。</returns>
    /// <exception cref="IOException">占用重试耗尽，或发生其他文件读写错误。</exception>
    private static async Task<FileStream> OpenJournalAsync(string path)
    {
        for (int retry = 0; ; retry++)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
            }
            catch (IOException ex) when (retry < 50 && ((ex.HResult & 0xFFFF) is 32 or 33))
            {
                // 仅共享或锁冲突可重试；权限、磁盘等故障立即交由调用方处理。
                await Task.Delay(100).ConfigureAwait(false);
            }
        }
    }
}
