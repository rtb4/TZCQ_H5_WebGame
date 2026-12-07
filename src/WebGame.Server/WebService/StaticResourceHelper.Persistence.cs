using System.Text;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>将补下载提交到共享缓存索引和唯一主资源表，支持中断后的提交恢复。</summary>
public sealed partial class StaticResourceHelper
{
    private sealed record ResourceUpdate(int FormatVersion, string CaptureRoot, ResourceTableEntry Entry);
    private sealed record CacheResource(string Url, string Path, string Sha256, long Length,
        string ContentType, Dictionary<string, string> Headers, DateTimeOffset StoredAt);
    private static string PendingResourcePath =>
        Path.Combine(AppContext.BaseDirectory, "Data", "resource-table.pending.json");
    private long resourceTableRevision;

    /// <summary>在门外准备完整主表，版本验证后串行提交；不得覆盖尚未恢复的记录。</summary>
    /// <param name="path">已验证的静态 URL 路径。</param>
    /// <param name="entry">统一对象库中已完整落盘的资源。</param>
    /// <param name="token">请求断开、下载超时或停服信号。</param>
    /// <returns>共享索引、主表和内存映射全部更新完成的任务。</returns>
    private async Task CommitResourceEntryAsync(string path, ResourceEntry entry, CancellationToken token)
    {
        Verify(entry);
        while (true)
        {
            long revision = Volatile.Read(ref resourceTableRevision);
            Dictionary<string, ResourceEntry> snapshot = entries.ToDictionary(pair => pair.Key, pair => pair.Value,
                StringComparer.Ordinal);
            ResourceEntry selected = SelectResourceEntry(entry, snapshot.GetValueOrDefault(path));
            snapshot[path] = selected;
            // 格式仍是唯一完整主表，但排序、序列化和刷盘不再阻塞其他资源提交或对象发布。
            string temporary = await PrepareResourceTableAsync(snapshot, token);
            try
            {
                await downloadIndexGate.WaitAsync(token);
                try
                {
                    await RecoverResourceUpdateCoreAsync(token);
                    if (revision != Volatile.Read(ref resourceTableRevision))
                        continue;
                    ResourceUpdate update = new(1, Path.GetFullPath(settings.CaptureRoot), ToTableEntry(path, entry));
                    // pending 先落盘，后续任一步失败都能沿原恢复流程补齐共享索引与主表。
                    await WriteJsonAtomicallyAsync(PendingResourcePath, update, token);
                    await AppendCacheIndexAsync(path, entry, token);
                    token.ThrowIfCancellationRequested();
                    File.Move(temporary, ResourceTablePath, overwrite: true);
                    // 原子替换后不响应取消，确保内存映射与磁盘主表同时发布。
                    entries[path] = selected;
                    Interlocked.Increment(ref resourceTableRevision);
                    File.Delete(PendingResourcePath);
                    return;
                }
                finally
                {
                    downloadIndexGate.Release();
                }
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }
    }

    /// <summary>选择待提交映射，恢复旧提交时保留固定快照及已验证的新版本。</summary>
    /// <param name="candidate">已校验的新下载对象。</param><param name="existing">当前映射，不存在时为空。</param>
    /// <returns>此次完整主表应发布的资源条目。</returns>
    private ResourceEntry SelectResourceEntry(ResourceEntry candidate, ResourceEntry? existing)
    {
        if (existing is null || existing.Time < candidate.Time)
            return candidate;
        try
        {
            Verify(existing);
            return existing;
        }
        catch (Exception ex) when (existing.Time != DateTimeOffset.MaxValue &&
            (ex is IOException or UnauthorizedAccessException or InvalidDataException))
        {
            // 普通映射损坏时使用完整对象修复；固定快照损坏继续阻止在线替换。
            return candidate;
        }
    }

    /// <summary>恢复遗留提交，不扫描历史会话或共享缓存索引。</summary>
    /// <param name="token">恢复取消信号。</param>
    /// <returns>遗留记录恢复完成或确认不存在的任务。</returns>
    private async Task RecoverResourceUpdateAsync(CancellationToken token)
    {
        if (!File.Exists(PendingResourcePath))
            return;
        await downloadIndexGate.WaitAsync(token);
        try
        {
            await RecoverResourceUpdateCoreAsync(token);
        }
        finally
        {
            downloadIndexGate.Release();
        }
    }

    /// <summary>在提交门内补齐共享索引和主表，最后才发布映射并移除恢复记录。</summary>
    /// <param name="token">恢复取消信号。</param>
    /// <returns>提交恢复完成的任务；失败保留恢复文件供下次重试。</returns>
    /// <exception cref="InvalidDataException">恢复记录损坏、路径越界或对象校验失败。</exception>
    private async Task RecoverResourceUpdateCoreAsync(CancellationToken token)
    {
        if (!File.Exists(PendingResourcePath))
            return;
        ResourceUpdate? update;
        try
        {
            await using FileStream input = File.OpenRead(PendingResourcePath);
            update = await JsonSerializer.DeserializeAsync<ResourceUpdate>(input, TableOptions, token);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("资源提交恢复记录损坏：" + PendingResourcePath, ex);
        }
        if (update is null || update.FormatVersion != 1 || string.IsNullOrWhiteSpace(update.CaptureRoot) ||
            !Path.TrimEndingDirectorySeparator(Path.GetFullPath(update.CaptureRoot)).Equals(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(settings.CaptureRoot)), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("资源提交恢复记录的版本或采集目录不匹配。");
        ResourceTableEntry item = update.Entry;
        if (item is null || string.IsNullOrEmpty(item.UrlPath) || !ValidPath(item.UrlPath) ||
            item.Sha256 is not { Length: 64 } || !item.Sha256.All(char.IsAsciiHexDigit) ||
            item.Length is <= 0 or > MaximumDownloadLength || item.StoredAt == DateTimeOffset.MaxValue)
            throw new InvalidDataException("资源提交恢复记录包含无效条目。");
        string hash = item.Sha256.ToLowerInvariant();
        string relative = hash[..2] + "/" + hash + Path.GetExtension(item.UrlPath).ToLowerInvariant();
        if (item.ObjectPath != relative)
            throw new InvalidDataException("资源提交恢复记录的对象路径无效。");
        ResourceEntry candidate = new(Path.Combine(objectRoot, relative), hash, item.Length,
            Mime(item.UrlPath), item.StoredAt);
        Verify(candidate);
        ResourceEntry selected = SelectResourceEntry(candidate, entries.GetValueOrDefault(item.UrlPath));
        await AppendCacheIndexAsync(item.UrlPath, candidate, token);
        Dictionary<string, ResourceEntry> snapshot = entries.ToDictionary(pair => pair.Key, pair => pair.Value,
            StringComparer.Ordinal);
        snapshot[item.UrlPath] = selected;
        await WriteResourceTableCoreAsync(snapshot, token);
        // 主表替换完成后不再检查取消，避免磁盘与内存停在不同的版本。
        entries[item.UrlPath] = selected;
        Interlocked.Increment(ref resourceTableRevision);
        File.Delete(PendingResourcePath);
    }

    /// <summary>生成停服重建后的主资源表，使用与补下载相同的提交门。</summary>
    /// <param name="snapshot">去重后的资源映射快照。</param><param name="token">写入取消信号。</param>
    /// <returns>完整替换主表的任务。</returns>
    private async Task WriteResourceTableAsync(IEnumerable<KeyValuePair<string, ResourceEntry>> snapshot,
        CancellationToken token)
    {
        await downloadIndexGate.WaitAsync(token);
        try
        {
            await WriteResourceTableCoreAsync(snapshot, token);
            Interlocked.Increment(ref resourceTableRevision);
        }
        finally
        {
            downloadIndexGate.Release();
        }
    }

    /// <summary>重建或恢复时完整替换主表；失败时保留原主表。</summary>
    /// <param name="snapshot">即将生效的完整资源映射。</param><param name="token">写入取消信号。</param>
    /// <returns>主表原子替换完成的任务。</returns>
    private async Task WriteResourceTableCoreAsync(IEnumerable<KeyValuePair<string, ResourceEntry>> snapshot,
        CancellationToken token)
    {
        string temporary = await PrepareResourceTableAsync(snapshot, token);
        try
        {
            token.ThrowIfCancellationRequested();
            File.Move(temporary, ResourceTablePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    /// <summary>排序并刷盘候选主表，仅返回临时文件，不改变正在提供服务的映射。</summary>
    /// <param name="snapshot">即将发布的完整映射快照。</param><param name="token">准备取消信号。</param>
    /// <returns>已关闭、已刷盘且由调用方负责替换或清理的临时文件路径。</returns>
    private Task<string> PrepareResourceTableAsync(IEnumerable<KeyValuePair<string, ResourceEntry>> snapshot,
        CancellationToken token)
    {
        List<ResourceTableEntry> rows = snapshot.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => ToTableEntry(pair.Key, pair.Value)).ToList();
        return PrepareJsonAsync(ResourceTablePath,
            new ResourceTable(1, Path.GetFullPath(settings.CaptureRoot), DateTimeOffset.UtcNow, rows), token);
    }

    /// <summary>转换为主资源表格式，对象路径相对于 objects 目录。</summary>
    /// <param name="path">静态 URL 路径。</param><param name="entry">统一对象库内的资源。</param>
    /// <returns>不含绝对对象路径的表记录。</returns>
    private ResourceTableEntry ToTableEntry(string path, ResourceEntry entry) =>
        new(path, Path.GetRelativePath(objectRoot, entry.Path).Replace('\\', '/'),
            entry.Hash, entry.Length, entry.Time);

    /// <summary>追加采集器兼容的完整记录；与采集器互斥写入并容忍短暂共享冲突。</summary>
    /// <param name="path">静态 URL 路径。</param><param name="entry">已校验的统一对象。</param>
    /// <param name="token">写入取消信号。</param><returns>完整行刷盘并关闭后的任务。</returns>
    private async Task AppendCacheIndexAsync(string path, ResourceEntry entry, CancellationToken token)
    {
        CacheResource row = new(resourceBaseUrl + path,
            Path.GetRelativePath(settings.CaptureRoot, entry.Path).Replace('\\', '/'),
            entry.Hash, entry.Length, entry.ContentType, new Dictionary<string, string>(), entry.Time);
        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(row, TableOptions) + "\n");
        string journalPath = Path.Combine(settings.CaptureRoot, "cache-index.jsonl");
        FileStream journal;
        for (int retry = 0; ; retry++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                journal = new FileStream(journalPath, FileMode.OpenOrCreate, FileAccess.ReadWrite,
                    FileShare.Read, 16 * 1024, FileOptions.Asynchronous);
                break;
            }
            catch (IOException ex) when (retry < 50 && ((ex.HResult & 0xffff) is 32 or 33))
            {
                await Task.Delay(100, token);
            }
        }
        await using (journal)
        {
            if (journal.Length > 0)
            {
                // 上次强退可能留下半行，补换行以隔离损坏尾行。
                journal.Position = journal.Length - 1;
                if (journal.ReadByte() != '\n')
                    await journal.WriteAsync(new byte[] { (byte)'\n' }, token);
            }
            journal.Position = journal.Length;
            await journal.WriteAsync(bytes, token);
            await journal.FlushAsync(token);
            journal.Flush(flushToDisk: true);
        }
    }

    /// <summary>完整写入同目录临时文件，再替换 JSON；异常时清理未发布的临时文件。</summary>
    /// <typeparam name="T">JSON 模型类型。</typeparam><param name="path">最终文件路径。</param>
    /// <param name="value">待持久化的模型。</param><param name="token">写入取消信号。</param>
    /// <returns>JSON 完整刷盘并替换完成的任务。</returns>
    private static async Task WriteJsonAtomicallyAsync<T>(string path, T value, CancellationToken token)
    {
        string temporary = await PrepareJsonAsync(path, value, token);
        try
        {
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    /// <summary>将 JSON 写入并刷盘到同目录临时文件；准备失败时移除半成品。</summary>
    /// <typeparam name="T">JSON 模型类型。</typeparam><param name="path">用于确定临时目录的最终路径。</param>
    /// <param name="value">待序列化模型。</param><param name="token">准备取消信号。</param>
    /// <returns>供调用方原子替换或清理的完整临时文件路径。</returns>
    private static async Task<string> PrepareJsonAsync<T>(string path, T value, CancellationToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (FileStream output = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                64 * 1024, FileOptions.Asynchronous))
            {
                await JsonSerializer.SerializeAsync(output, value, TableOptions, token);
                await output.FlushAsync(token);
                output.Flush(flushToDisk: true);
            }
            return temporary;
        }
        catch
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
            throw;
        }
    }
}
