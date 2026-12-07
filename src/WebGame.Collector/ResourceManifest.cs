using System.Globalization;
using System.Text;
using System.Text.Json;

namespace WebGame.Collector;

/// <summary>按需离线合并已知资源候选，原子更新批量下载清单。</summary>
internal sealed class ResourceManifest
{
    private readonly ResourceCache _cache;
    private readonly Action<string> _message;
    private readonly Dictionary<string, HashSet<string>> _candidates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _versionUrls = new(StringComparer.Ordinal);
    private int _ignored;

    /// <summary>绑定共享缓存和界面日志；生成阶段不联网、不修改采集对象。</summary>
    /// <param name="cache">已经载入历史索引的缓存。</param>
    /// <param name="message">输出统计和具体清单路径。</param>
    public ResourceManifest(ResourceCache cache, Action<string> message)
    {
        _cache = cache;
        _message = message;
    }

    /// <summary>保留历史候选并追加最新索引和描述文件依赖，全部写完后才替换旧清单。</summary>
    /// <param name="manifestPath">由 --manifest 指定的下载清单路径。</param>
    /// <param name="token">关闭窗口时取消后台生成，保留上一份清单。</param>
    /// <returns>清单原子更新完成后的统计摘要，供日志和完成提示共用。</returns>
    public async Task<string> GenerateAsync(string manifestPath, CancellationToken token)
    {
        // 清单只能写入独立 JSONL 文件，不能覆盖原始对象、会话或共享缓存日志。
        manifestPath = Path.GetFullPath(manifestPath);
        string captureRoot = Path.GetFullPath(_cache.RootDirectory).TrimEnd(Path.DirectorySeparatorChar);
        if (!Path.GetExtension(manifestPath).Equals(".jsonl", StringComparison.OrdinalIgnoreCase) ||
            manifestPath.StartsWith(captureRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("资源清单须为采集目录以外的独立 .jsonl 文件，请检查 --manifest。");
        _message("正在离线统计资源并更新下载清单……");
        await ImportCandidatesAsync(manifestPath, "previousManifest", token);
        foreach (string url in _cache.GetKnownUrls())
        {
            token.ThrowIfCancellationRequested();
            Add(url, "observed");
        }
        // 下载失败地址没有缓存正文，也保留到下次补齐候选中。
        string downloads = Path.Combine(_cache.RootDirectory, "downloads");
        if (Directory.Exists(downloads))
            foreach (string log in Directory.EnumerateFiles(downloads, "download-*.jsonl").Order(StringComparer.Ordinal))
                await ImportCandidatesAsync(log, "downloadLog", token);

        CachedResource[] snapshot = _cache.GetSnapshot();
        // 先恢复当前完整版本映射，再解析资源表和图集；优先数字较大的有效版本表。
        foreach (CachedResource entry in snapshot.Where(item => IsVersionTable(item.Url))
            .OrderBy(item => VersionNumber(item.Url)).ThenBy(item => item.StoredAt))
        {
            token.ThrowIfCancellationRequested();
            await ReadDescriptorAsync(entry, true, token);
        }
        foreach (CachedResource entry in snapshot)
        {
            token.ThrowIfCancellationRequested();
            string extension = Path.GetExtension(new Uri(entry.Url).AbsolutePath).ToLowerInvariant();
            if (IsVersionTable(entry.Url) || extension is not (".json" or ".fnt"))
                continue;
            await ReadDescriptorAsync(entry, false, token);
        }
        if (_candidates.Count == 0)
            throw new InvalidDataException("尚无可用的游戏静态资源地址，未覆盖旧清单；请正常游玩采集后再次点击“统计清单”。");

        string directory = Path.GetDirectoryName(manifestPath)!;
        Directory.CreateDirectory(directory);
        string temporary = manifestPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        int local = 0;
        try
        {
            await using (StreamWriter writer = new(new FileStream(temporary, FileMode.CreateNew,
                FileAccess.Write, FileShare.None), new UTF8Encoding(false)))
            {
                foreach ((string url, HashSet<string> sources) in _candidates.OrderBy(item => item.Key, StringComparer.Ordinal))
                {
                    token.ThrowIfCancellationRequested();
                    ResourceUrls.TryParse(url, out Uri uri, out string relative);
                    bool available = _cache.TryGet(url, out CachedResource cached);
                    if (available)
                        local++;
                    // 对象路径保留旧清单的 captures 父目录基准，兼容现有只读资源服务。
                    string? objectPath = available
                        ? Path.GetRelativePath(Path.GetDirectoryName(captureRoot)!,
                            Path.Combine(captureRoot, cached.Path)).Replace('\\', '/') : null;
                    string line = JsonSerializer.Serialize(new
                    {
                        relativePath = relative, version = uri.AbsolutePath.Split('/')[2], url,
                        mirrorPath = uri.AbsolutePath.TrimStart('/'),
                        sources = sources.Order(StringComparer.Ordinal).ToArray(),
                        preferred = _versionUrls.TryGetValue(relative, out string? current)
                            ? current == url : uri.AbsolutePath.Split('/')[2] == "0",
                        status = available ? "captured" : "candidate",
                        @object = objectPath, length = available ? cached.Length : 0L,
                        sha256 = available ? cached.Sha256 : null,
                        contentType = available ? cached.ContentType : null,
                        headers = available ? cached.Headers : null,
                        storedAt = available ? cached.StoredAt : (DateTimeOffset?)null
                    });
                    await writer.WriteLineAsync(line.AsMemory(), token);
                }
                await writer.FlushAsync(token);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, manifestPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
        string summary = $"资源清单已更新：共 {_candidates.Count:N0} 条，本地索引可用 {local:N0}，" +
            $"待补齐 {_candidates.Count - local:N0}，忽略无效记录或描述 {_ignored:N0}。" +
            $"本地正文将在下载时复核哈希。清单：{manifestPath}";
        _message(summary);
        return summary;
    }

    /// <summary>读入历史清单或下载日志，仅保留白名单静态地址和来源标签。</summary>
    /// <param name="file">可选的 JSONL 来源。</param><param name="source">默认来源名称。</param>
    /// <param name="token">关闭取消信号。</param><returns>完整有效行合并完成的任务。</returns>
    private async Task ImportCandidatesAsync(string file, string source, CancellationToken token)
    {
        if (!File.Exists(file))
            return;
        using StreamReader reader = new(new FileStream(file, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete), Encoding.UTF8);
        while (await reader.ReadLineAsync(token) is string line)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            try
            {
                using JsonDocument document = JsonDocument.Parse(line);
                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object ||
                    !ResourceUrls.TryParse(JsonFields.Text(root, "url"), out Uri uri, out string relative))
                {
                    _ignored++;
                    continue;
                }
                Add(uri.AbsoluteUri, source);
                if (root.TryGetProperty("sources", out JsonElement sources) && sources.ValueKind == JsonValueKind.Array)
                    foreach (JsonElement value in sources.EnumerateArray())
                        if (value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 and <= 80 } label)
                            Add(uri.AbsoluteUri, label);
                // 如果版本表暂不可读，保留上次选定的映射；本地有效版本表随后会覆盖它。
                if (JsonFields.Flag(root, "preferred"))
                    _versionUrls[relative] = uri.AbsoluteUri;
                else if (!root.TryGetProperty("preferred", out _) && !_versionUrls.ContainsKey(relative) &&
                    _candidates[uri.AbsoluteUri].Contains("versionMap"))
                    _versionUrls[relative] = uri.AbsoluteUri;
            }
            catch (JsonException)
            {
                // 活动日志可能只有末行未写完，不输出包含认证上下文的原始行。
                _ignored++;
            }
        }
    }

    /// <summary>核对本地描述正文，并从版本表或资源描述中提取受限候选。</summary>
    /// <param name="entry">索引中的完整正文。</param><param name="versionTable">是否为数字版本表。</param>
    /// <param name="token">关闭取消信号。</param><returns>该描述处理完成的任务。</returns>
    private async Task ReadDescriptorAsync(CachedResource entry, bool versionTable, CancellationToken token)
    {
        try
        {
            byte[] bytes = await _cache.ReadBodyAsync(entry);
            token.ThrowIfCancellationRequested();
            string text = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
            if (!text.StartsWith('{'))
                return;
            using JsonDocument document = JsonDocument.Parse(text);
            JsonElement root = document.RootElement;
            ResourceUrls.TryParse(entry.Url, out _, out string relative);
            if (versionTable)
            {
                if (!root.TryGetProperty("__VERSION", out JsonElement declaredVersion) ||
                    declaredVersion.ToString() != Path.GetFileNameWithoutExtension(relative))
                {
                    _ignored++;
                    return;
                }
                Dictionary<string, string> current = new(StringComparer.Ordinal);
                foreach (JsonProperty property in root.EnumerateObject())
                {
                    token.ThrowIfCancellationRequested();
                    string version = property.Value.ValueKind == JsonValueKind.String
                        ? property.Value.GetString() ?? "" : property.Value.ToString();
                    if (property.Name.StartsWith("__", StringComparison.Ordinal) || version.Length == 0 ||
                        !version.All(char.IsAsciiDigit))
                        continue;
                    string url = ResourceUrls.Root + version + "/" + property.Name;
                    if (ResourceUrls.TryParse(url, out Uri uri, out string key))
                    {
                        Add(uri.AbsoluteUri, "versionMap");
                        current[key] = uri.AbsoluteUri;
                    }
                }
                // 版本表是完整映射，已删除的路径必须回到零版，而非继承上一个版本。
                _versionUrls.Clear();
                foreach ((string key, string url) in current)
                    _versionUrls[key] = url;
            }
            else
            {
                foreach (string dependency in ResourceUrls.FindDependencies(root, relative, _versionUrls))
                    Add(dependency, relative.EndsWith(".res.json", StringComparison.OrdinalIgnoreCase)
                        ? "resourceManifest" : "descriptorDependency");
            }
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            // 单个描述损坏不抹去历史候选；下载器会再次验证其正文。
            _ignored++;
        }
    }

    /// <summary>按完整 URL 去重候选，保留每种可追溯来源。</summary>
    /// <param name="url">候选静态地址。</param><param name="source">来源标签。</param>
    private void Add(string url, string source)
    {
        if (!ResourceUrls.TryParse(url, out Uri uri, out _))
            return;
        if (!_candidates.TryGetValue(uri.AbsoluteUri, out HashSet<string>? sources))
            _candidates.Add(uri.AbsoluteUri, sources = new HashSet<string>(StringComparer.Ordinal));
        sources.Add(source);
    }

    /// <summary>识别客户端 h32/版本/版本.json 形式的根版本表。</summary>
    /// <param name="url">受支持的缓存地址。</param><returns>是否符合实际版本表路径。</returns>
    private static bool IsVersionTable(string url)
    {
        return ResourceUrls.TryParse(url, out Uri uri, out string relative) &&
            relative == uri.AbsolutePath.Split('/')[2] + ".json";
    }

    /// <summary>按版本目录数字排列快照，避免稍后重采的旧版本表成为当前版本。</summary>
    /// <param name="url">版本表地址。</param><returns>版本数字，超范围版本排在正常版本之前。</returns>
    private static int VersionNumber(string url) =>
        int.TryParse(new Uri(url).AbsolutePath.Split('/')[2], NumberStyles.None,
            CultureInfo.InvariantCulture, out int version) ? version : -1;
}
