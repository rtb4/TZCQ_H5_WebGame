using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

namespace WebGame.Server;

/// <summary>仅从固定官方静态域名补下载，正文和索引统一进入采集对象库。</summary>
public sealed partial class StaticResourceHelper
{
    private readonly HttpClient resourceClient;
    // 固定分段锁避免随机路径永久增长；同一路径始终落入同一分段，不存在删锁后双重下载的竞态。
    private readonly SemaphoreSlim[] downloadLocks = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();
    private readonly Dictionary<string, long> downloadRetryAt = new(StringComparer.Ordinal);
    private readonly object downloadRetryLock = new();
    // 地图切片与特效往往一次请求十几到几十个文件，四路并发会让进图明显卡顿；
    // 提高到十二路仍受 MaxConnectionsPerServer 限制，不改变单文件正确性与去重。
    private readonly SemaphoreSlim downloadSlots = new(12, 12);
    private readonly SemaphoreSlim downloadIndexGate = new(1, 1);
    private const long MaximumDownloadLength = 64L * 1024 * 1024;

    /// <summary>创建仅供静态资源站使用的客户端，不携带 Cookie 或跟随重定向。</summary>
    /// <param name="referer">已通过配置校验的 Referer。</param>
    /// <returns>实例内复用、最多四路连接的 HTTP 客户端。</returns>
    private static HttpClient CreateResourceClient(string referer)
    {
        HttpClient client = new(new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = false,
            UseCookies = false,
            MaxConnectionsPerServer = 12
        }) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("WebGameServer/1.0");
        client.DefaultRequestHeaders.Referrer = new Uri(referer);
        return client;
    }

    /// <summary>复用完整缓存，必要时合并同一路径的并发下载；失败后冷却五秒。</summary>
    /// <param name="path">通过校验的 h32 路径。</param><param name="token">请求断开或宿主停止信号。</param>
    /// <returns>完整且已持久化的对象；禁用下载或补下载失败时返回空引用。</returns>
    private async Task<ResourceEntry?> ResolveMissingResourceAsync(string path, CancellationToken token)
    {
        // 禁用联网时不分配路径状态，也不追加缺口诊断；启动恢复仍由 LoadAsync 完成。
        if (!settings.AutoDownloadMissing)
            return null;
        SemaphoreSlim gate = downloadLocks[(StringComparer.Ordinal.GetHashCode(path) & int.MaxValue) % downloadLocks.Length];
        await gate.WaitAsync(token);
        try
        {
            // 上次索引提交失败时先恢复，避免已完整落盘的资源再次联网。
            await RecoverResourceUpdateAsync(token);
            if (entries.TryGetValue(path, out ResourceEntry? cached))
            {
                try
                {
                    Verify(cached);
                    return cached;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    // 缓存损坏不返回旧正文；允许按同一官方路径重新取得完整资源。
                    UIMessage.SendLogger($"资源对象校验失败：{path}，{ex.GetType().Name}");
                }
                // 固定分析对象不得因校验失败而切换为线上版本。
                if (cached.Time == DateTimeOffset.MaxValue)
                    return null;
            }
            RecordMissing(path);
            if (IsDownloadCoolingDown(path))
                return null;

            await downloadSlots.WaitAsync(token);
            try
            {
                using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(60));
                UIMessage.SendLogger("正在补下载官方静态资源：" + path);
                ResourceEntry entry = await DownloadResourceAsync(path, timeout.Token);
                await CommitResourceEntryAsync(path, entry, timeout.Token);
                lock (downloadRetryLock)
                    downloadRetryAt.Remove(path);
                UIMessage.SendLogger($"资源补下载完成：{path}，{entry.Length:N0} 字节。");
                return entry;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or
                InvalidDataException or OperationCanceledException)
            {
                RecordDownloadFailure(path);
                string reason = ex is OperationCanceledException ? "下载超过 60 秒" : ex.Message;
                UIMessage.SendLogger($"资源补下载失败：{path}，{reason}；5 秒后再次请求可重试。");
                return null;
            }
            finally
            {
                downloadSlots.Release();
            }
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>检查五秒失败冷却，并及时移除已经失效的路径记录。</summary>
    /// <param name="path">受控静态路径。</param><returns>路径仍在冷却时返回 true。</returns>
    private bool IsDownloadCoolingDown(string path)
    {
        lock (downloadRetryLock)
        {
            if (!downloadRetryAt.TryGetValue(path, out long retryAt))
                return false;
            if (Environment.TickCount64 < retryAt)
                return true;
            downloadRetryAt.Remove(path);
            return false;
        }
    }

    /// <summary>保存有界的失败冷却；清理到期项并优先淘汰最早结束的冷却。</summary>
    /// <param name="path">本次补下载失败的受控路径。</param>
    private void RecordDownloadFailure(string path)
    {
        lock (downloadRetryLock)
        {
            long now = Environment.TickCount64;
            foreach (string expired in downloadRetryAt.Where(pair => pair.Value <= now).Select(pair => pair.Key).ToArray())
                downloadRetryAt.Remove(expired);
            if (downloadRetryAt.Count >= MaximumDiagnosticPaths)
                downloadRetryAt.Remove(downloadRetryAt.MinBy(pair => pair.Value).Key);
            downloadRetryAt[path] = now + 5_000;
        }
    }

    /// <summary>下载一个完整静态文件，拒绝非 200、HTML、空正文及超过上限的响应。</summary>
    /// <param name="path">受控静态路径，远端域名固定且不转发查询参数。</param>
    /// <param name="token">覆盖完整下载和落盘过程的超时、断线或停服信号。</param>
    /// <returns>以 SHA256 命名、已经完整落盘的对象。</returns>
    private async Task<ResourceEntry> DownloadResourceAsync(string path, CancellationToken token)
    {
        if (!ValidPath(path))
            throw new InvalidDataException("不是允许的游戏静态资源路径。");
        using HttpResponseMessage response = await resourceClient.GetAsync(
            resourceBaseUrl + path, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.StatusCode != HttpStatusCode.OK)
            throw new HttpRequestException($"官方资源站返回 HTTP {(int)response.StatusCode}。", null, response.StatusCode);
        if (response.Content.Headers.ContentRange is not null ||
            response.Content.Headers.ContentLength is < 1 or > MaximumDownloadLength)
            throw new InvalidDataException("响应不完整、为空或超过 64 MB 上限。");
        string type = response.Content.Headers.ContentType?.MediaType ?? "";
        if (type.Equals("text/html", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("静态地址返回 HTML，拒绝保存错误页面。");
        Directory.CreateDirectory(objectRoot);
        string temporary = Path.Combine(objectRoot, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            long length = 0;
            await using (Stream input = await response.Content.ReadAsStreamAsync(token))
            await using (FileStream output = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                64 * 1024, FileOptions.Asynchronous))
            {
                byte[] buffer = new byte[64 * 1024];
                int read;
                while ((read = await input.ReadAsync(buffer, token)) > 0)
                {
                    length += read;
                    if (length > MaximumDownloadLength)
                        throw new InvalidDataException("资源超过 64 MB 上限。");
                    await output.WriteAsync(buffer.AsMemory(0, read), token);
                }
                // 对象正文先刷盘，恢复记录不得指向尚在写入的文件。
                await output.FlushAsync(token);
                output.Flush(flushToDisk: true);
            }
            if (length == 0 || response.Content.Headers.ContentLength is long expected && expected != length)
                throw new InvalidDataException("资源正文为空或长度与响应头不符。");
            string hash;
            await using (FileStream input = File.OpenRead(temporary))
            {
                byte[] prefix = new byte[(int)Math.Min(length, 256)];
                await input.ReadExactlyAsync(prefix, token);
                string text = Encoding.UTF8.GetString(prefix).TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
                if (text.StartsWith("<!doctype html", StringComparison.OrdinalIgnoreCase) ||
                    text.StartsWith("<html", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("资源正文是 HTML，拒绝保存错误页面。");
                input.Position = 0;
                hash = Convert.ToHexString(await SHA256.HashDataAsync(input, token)).ToLowerInvariant();
            }
            string finalPath = Path.Combine(objectRoot, hash[..2], hash + Path.GetExtension(path).ToLowerInvariant());
            Directory.CreateDirectory(Path.GetDirectoryName(finalPath)!);
            ResourceEntry entry = new(finalPath, hash, length, Mime(path), DateTimeOffset.UtcNow);
            await PublishDownloadedObjectAsync(temporary, entry, token);
            return entry;
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    /// <summary>串行发布哈希对象，复用相同内容，避免覆盖正在被另一路径读取的完整文件。</summary>
    /// <param name="temporary">已关闭并校验过的临时文件。</param>
    /// <param name="entry">待发布的哈希对象元数据。</param><param name="token">下载取消信号。</param>
    /// <returns>对象发布或确认已有同内容对象完成的任务。</returns>
    private async Task PublishDownloadedObjectAsync(string temporary, ResourceEntry entry, CancellationToken token)
    {
        // 不同 URL 可能得到相同哈希；对象发布和索引更新共用异步门，锁内不进行网络请求。
        await downloadIndexGate.WaitAsync(token);
        try
        {
            try
            {
                Verify(entry);
                return;
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or InvalidDataException)
            {
                // 对象不存在或损坏才替换；完整对象保持原文件，避免 Windows 共享读取冲突。
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, entry.Path, overwrite: true);
        }
        finally
        {
            downloadIndexGate.Release();
        }
    }
}
