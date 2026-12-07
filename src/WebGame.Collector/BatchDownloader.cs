using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

namespace WebGame.Collector;

/// <summary>按合并索引下载静态资源，复用对象库并逐轮补充图集附属文件。</summary>
internal sealed class BatchDownloader
{
    private readonly ResourceCache _cache;
    private readonly Action<string> _message;
    private long _total, _completed, _saved, _skipped, _failed;

    public long Total => Interlocked.Read(ref _total);
    public long Completed => Interlocked.Read(ref _completed);
    public long Saved => Interlocked.Read(ref _saved);
    public long Skipped => Interlocked.Read(ref _skipped);
    public long Failed => Interlocked.Read(ref _failed);

    /// <summary>批量下载和浏览器使用同一个 URL 缓存及正文对象目录。</summary>
    public BatchDownloader(ResourceCache cache, Action<string> message)
    {
        _cache = cache;
        _message = message;
    }

    /// <summary>读取 JSONL 索引，四路下载并在每轮结束后继续处理新发现的依赖。</summary>
    /// <param name="indexFile">手动统计生成的清单或用户选择的兼容清单。</param>
    /// <param name="cancellationToken">取消下载任务的信号。</param>
    /// <returns>清单及递归发现的依赖全部处理完成的任务。</returns>
    public async Task RunAsync(string indexFile, CancellationToken cancellationToken)
    {
        Interlocked.Exchange(ref _total, 0);
        Interlocked.Exchange(ref _completed, 0);
        Interlocked.Exchange(ref _saved, 0);
        Interlocked.Exchange(ref _skipped, 0);
        Interlocked.Exchange(ref _failed, 0);
        Dictionary<string, string> versionUrls = new(StringComparer.Ordinal);
        HashSet<string> preferredPaths = new(StringComparer.Ordinal);
        HashSet<string> scheduled = new(StringComparer.Ordinal);
        List<string> pending = [];
        // 解析前创建日志，让被拒绝的清单行也能追溯且不阻断有效条目。
        string logDirectory = Path.Combine(_cache.RootDirectory, "downloads");
        Directory.CreateDirectory(logDirectory);
        string logFile = Path.Combine(logDirectory, $"download-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.jsonl");
        await using StreamWriter writer = new(new FileStream(logFile, FileMode.CreateNew, FileAccess.Write, FileShare.Read),
            new UTF8Encoding(false)) { AutoFlush = true };
        using SemaphoreSlim logGate = new(1, 1);
        int lineNumber = 0;
        int rejected = 0;
        using (StreamReader reader = new(indexFile, Encoding.UTF8))
        {
            while (await reader.ReadLineAsync(cancellationToken) is string line)
            {
                lineNumber++;
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                string url = "";
                try
                {
                    using JsonDocument document = JsonDocument.Parse(line);
                    if (document.RootElement.ValueKind != JsonValueKind.Object)
                        throw new InvalidDataException("清单记录必须是 JSON 对象。");
                    url = JsonFields.Text(document.RootElement, "url");
                    if (!ResourceUrls.TryParse(url, out Uri uri, out string relative))
                        throw new InvalidDataException("不是允许的游戏静态资源地址。");
                    bool explicitVersion = document.RootElement.TryGetProperty("sources", out JsonElement sources) &&
                        sources.ValueKind == JsonValueKind.Array &&
                        sources.EnumerateArray().Any(value => value.ValueKind == JsonValueKind.String && value.GetString() == "versionMap");
                    bool hasPreference = document.RootElement.TryGetProperty("preferred", out _);
                    bool preferred = JsonFields.Flag(document.RootElement, "preferred");
                    // 自动清单标出最近版本表的映射，历史候选不能覆盖当前依赖版本。
                    // 新格式的 false 也有意义：旧版本候选不可代替当前表缺省的版本零。
                    if (preferred || !hasPreference && !preferredPaths.Contains(relative) &&
                        (explicitVersion || !versionUrls.ContainsKey(relative)))
                        versionUrls[relative] = uri.AbsoluteUri;
                    if (preferred)
                        preferredPaths.Add(relative);
                    if (scheduled.Add(uri.AbsoluteUri))
                        pending.Add(uri.AbsoluteUri);
                }
                catch (Exception exception) when (exception is JsonException or InvalidDataException)
                {
                    rejected++;
                    await WriteLogAsync(writer, logGate, new
                    {
                        time = DateTimeOffset.UtcNow, lineNumber, url,
                        result = "rejected", detail = exception.Message
                    });
                }
            }
        }
        if (pending.Count == 0)
            throw new InvalidDataException($"清单中没有可下载地址，拒绝 {rejected:N0} 条。详情见 {logFile}");
        Interlocked.Exchange(ref _total, pending.Count);
        using HttpClient client = new(new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = false,
            UseCookies = false,
            MaxConnectionsPerServer = 4
        }) { Timeout = TimeSpan.FromSeconds(60) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("WebGameCollector/1.0");
        client.DefaultRequestHeaders.Referrer = new Uri("https://logpay.tzcq.longget.com/");
        _message($"批量下载开始：{Total:N0} 个候选，拒绝 {rejected:N0} 条；已有完整文件会跳过。日志：{logFile}");

        while (pending.Count > 0)
        {
            ConcurrentDictionary<string, byte> discovered = new(StringComparer.Ordinal);
            await Parallel.ForEachAsync(pending, new ParallelOptions
            {
                CancellationToken = cancellationToken,
                MaxDegreeOfParallelism = 4
            }, async (url, token) =>
            {
                try
                {
                    CachedResource entry;
                    string result;
                    if (_cache.TryGet(url, out entry))
                    {
                        // 索引和磁盘都存在时核对哈希，损坏文件需要重新下载。
                        try
                        {
                            await _cache.ReadBodyAsync(entry);
                            result = "skipped";
                        }
                        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                        {
                            entry = await DownloadAsync(client, url, token);
                            result = "saved";
                        }
                    }
                    else
                    {
                        entry = await DownloadAsync(client, url, token);
                        result = "saved";
                    }
                    if (result == "saved")
                        Interlocked.Increment(ref _saved);
                    else
                        Interlocked.Increment(ref _skipped);
                    await WriteLogAsync(writer, logGate, new
                    {
                        time = DateTimeOffset.UtcNow, url, result,
                        entry.Path, entry.Sha256, entry.Length
                    });
                    try
                    {
                        foreach (string dependency in await FindDependenciesAsync(entry, versionUrls, token))
                            discovered.TryAdd(dependency, 0);
                    }
                    catch (Exception exception) when (exception is JsonException or IOException or ArgumentException)
                    {
                        await WriteLogAsync(writer, logGate, new
                        {
                            time = DateTimeOffset.UtcNow, url, result = "dependency-warning", detail = exception.Message
                        });
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidDataException or OperationCanceledException or UnauthorizedAccessException)
                {
                    Interlocked.Increment(ref _failed);
                    await WriteLogAsync(writer, logGate, new
                    {
                        time = DateTimeOffset.UtcNow, url, result = "failed", detail = exception.Message
                    });
                }
                finally { Interlocked.Increment(ref _completed); }
            });
            // 只在轮次之间修改共享版本表和去重集合，避免工作线程之间产生竞争。
            pending = discovered.Keys.Where(scheduled.Add).ToList();
            Interlocked.Add(ref _total, pending.Count);
            if (pending.Count > 0)
                _message($"从图集或字体描述中补充 {pending.Count:N0} 个附属资源。");
        }
        _message($"批量下载完成：新增 {Saved:N0}，本地跳过 {Skipped:N0}，失败 {Failed:N0}，清单拒绝 {rejected:N0} 条。详情见 {logFile}");
    }

    /// <summary>有限重试网络失败，404 等明确失败不重试；只保存成功完整正文。</summary>
    private async Task<CachedResource> DownloadAsync(HttpClient client, string url, CancellationToken token)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                // 浏览器可能已在下载期间保存同一 URL，开始新请求前再次复查。
                if (_cache.TryGet(url, out CachedResource existing))
                {
                    try
                    {
                        await _cache.ReadBodyAsync(existing);
                        return existing;
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
                }
                using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(60));
                CancellationToken attemptToken = timeout.Token;
                using HttpResponseMessage response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, attemptToken);
                if (response.StatusCode != HttpStatusCode.OK)
                    throw new HttpRequestException($"HTTP {(int)response.StatusCode} {response.ReasonPhrase}",
                        null, response.StatusCode);
                if (response.Content.Headers.ContentLength > CaptureStore.MaxBodyBytes)
                    throw new InvalidDataException("资源超过 64 MB 上限。");
                await using Stream input = await response.Content.ReadAsStreamAsync(attemptToken);
                using MemoryStream output = new();
                byte[] buffer = new byte[64 * 1024];
                int read;
                while ((read = await input.ReadAsync(buffer, attemptToken)) > 0)
                {
                    if (output.Length + read > CaptureStore.MaxBodyBytes)
                        throw new InvalidDataException("资源超过 64 MB 上限。");
                    await output.WriteAsync(buffer.AsMemory(0, read), attemptToken);
                }
                byte[] bytes = output.ToArray();
                if (bytes.Length == 0 || response.Content.Headers.ContentLength is long expected && expected != bytes.LongLength)
                    throw new IOException("资源正文为空或长度与响应头不符。");
                string type = response.Content.Headers.ContentType?.ToString() ?? ResourceUrls.GuessContentType(url);
                string prefix = Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 256)).TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
                if (type.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) ||
                    prefix.StartsWith("<!doctype html", StringComparison.OrdinalIgnoreCase) ||
                    prefix.StartsWith("<html", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("静态资源地址返回了 HTML，未将错误页面保存为成功资源。");
                string extension = Path.GetExtension(new Uri(url).AbsolutePath).ToLowerInvariant();
                StoredObject stored = await _cache.StoreObjectAsync(bytes, extension);
                Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);
                foreach (var header in response.Headers)
                    if (header.Key.StartsWith("Access-Control-", StringComparison.OrdinalIgnoreCase) ||
                        header.Key.Equals("Cross-Origin-Resource-Policy", StringComparison.OrdinalIgnoreCase))
                        headers[header.Key] = string.Join(", ", header.Value);
                CachedResource entry = new(url, Path.GetRelativePath(_cache.RootDirectory, stored.FullPath).Replace('\\', '/'),
                    stored.Sha256, stored.Length, type, headers, DateTimeOffset.UtcNow);
                await _cache.RegisterAsync(entry);
                return entry;
            }
            catch (Exception exception) when (attempt < 2 && !token.IsCancellationRequested &&
                (exception is HttpRequestException { StatusCode: null or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests } ||
                 exception is HttpRequestException http && http.StatusCode.HasValue && (int)http.StatusCode.Value >= 500 ||
                 exception is OperationCanceledException))
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt + 1), token);
            }
        }
    }

    /// <summary>从已取得的 Egret 图集、字体和动画 JSON 继续寻找图片依赖。</summary>
    /// <param name="entry">已保存的完整资源描述。</param>
    /// <param name="versionUrls">当前资源自身路径到版本地址的映射。</param>
    /// <param name="token">取消描述读取的信号。</param>
    /// <returns>可继续加入下载队列的静态地址。</returns>
    private async Task<List<string>> FindDependenciesAsync(CachedResource entry,
        IReadOnlyDictionary<string, string> versionUrls, CancellationToken token)
    {
        ResourceUrls.TryParse(entry.Url, out _, out string relative);
        if (!(relative.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
            relative.EndsWith(".fnt", StringComparison.OrdinalIgnoreCase)))
            return [];
        string text = await File.ReadAllTextAsync(Path.Combine(_cache.RootDirectory, entry.Path), token);
        if (!text.TrimStart().StartsWith('{'))
            return [];
        using JsonDocument document = JsonDocument.Parse(text);
        return ResourceUrls.FindDependencies(document.RootElement, relative, versionUrls).ToList();
    }

    /// <summary>串行写入下载结果，让中断前已完成的资源和失败原因都可追溯。</summary>
    private static async Task WriteLogAsync(StreamWriter writer, SemaphoreSlim gate, object record)
    {
        await gate.WaitAsync();
        try { await writer.WriteLineAsync(JsonSerializer.Serialize(record, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })); }
        finally { gate.Release(); }
    }
}
