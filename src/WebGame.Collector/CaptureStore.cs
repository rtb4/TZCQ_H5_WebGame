using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace WebGame.Collector;

/// <summary>保存按时间排列的协议记录和按内容去重的资源文件。</summary>
internal sealed class CaptureStore
{
    public const int MaxBodyBytes = 64 * 1024 * 1024;
    private static readonly JsonSerializerOptions LogOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };
    private readonly Channel<(string File, object Data)> _queue =
        Channel.CreateBounded<(string File, object Data)>(new BoundedChannelOptions(8192)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.Wait
        });
    private readonly Task _writerTask;
    private readonly DateTimeOffset _startedAt = DateTimeOffset.UtcNow;
    private readonly string _entryUrl;
    private readonly ResourceCache _cache;
    private long _requests, _responses, _bytes, _failures, _frames, _dropped, _errors;
    private int _recording = 1;
    // 默认不写 network.jsonl / websocket.jsonl，避免长时间采集导致日志失控。
    private int _protocolRecording = 0;
    private int _resourceRecording = 1;
    private string? _fatalError;

    public string RootDirectory { get; }
    public string SessionDirectory { get; }
    public ConcurrentQueue<string> Messages { get; } = new();
    public long Requests => Interlocked.Read(ref _requests);
    public long Responses => Interlocked.Read(ref _responses);
    public long Bytes => Interlocked.Read(ref _bytes);
    public long Failures => Interlocked.Read(ref _failures);
    public long Frames => Interlocked.Read(ref _frames);
    public long Dropped => Interlocked.Read(ref _dropped);
    public long Errors => Interlocked.Read(ref _errors);
    public string? FatalError => Volatile.Read(ref _fatalError);
    public bool Recording => Volatile.Read(ref _recording) == 1 && FatalError is null;
    public bool ProtocolRecording => Volatile.Read(ref _protocolRecording) == 1;
    /// <summary>指示是否记录本次会话的 resources.jsonl。</summary>
    public bool ResourceRecording => Volatile.Read(ref _resourceRecording) == 1;

    /// <summary>创建独立会话目录，资源对象在同一输出根目录内跨会话复用。</summary>
    /// <param name="outputDirectory">共享对象和会话文件的根目录。</param>
    /// <param name="entryUrl">本次采集的初始页面地址。</param>
    /// <param name="cache">跨会话复用的静态资源缓存。</param>
    public CaptureStore(string outputDirectory, string entryUrl, ResourceCache cache)
    {
        RootDirectory = outputDirectory;
        _entryUrl = entryUrl;
        _cache = cache;
        SessionDirectory = Path.Combine(outputDirectory,
            $"session-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..8]}");
        Directory.CreateDirectory(SessionDirectory);
        Directory.CreateDirectory(Path.Combine(outputDirectory, "objects"));
        // 会话清单预先落盘，异常退出时也能识别这是一次未正常结束的采集。
        File.WriteAllText(Path.Combine(SessionDirectory, "session.json"),
            JsonSerializer.Serialize(new
            {
                startedAt = _startedAt, entryUrl, completed = false,
                maxBodyBytes = MaxBodyBytes, protocolRecordingEnabled = ProtocolRecording,
                resourceRecordingEnabled = ResourceRecording, formatVersion = 1
            }), new UTF8Encoding(false));
        _writerTask = Task.Run(WriteLoopAsync);
        Messages.Enqueue($"输出目录：{SessionDirectory}");
    }

    /// <summary>暂停或恢复新事件采集，已经开始保存的请求仍会完成。</summary>
    public void SetRecording(bool enabled)
    {
        Interlocked.Exchange(ref _recording, enabled ? 1 : 0);
        Record("markers.jsonl", new { time = DateTimeOffset.UtcNow, kind = enabled ? "resume" : "pause" });
    }

    /// <summary>动态切换网络和 WebSocket 详细日志，不改变资源采集和已排队记录。</summary>
    /// <param name="enabled">是否接收后续 network.jsonl 和 websocket.jsonl 记录。</param>
    public void SetProtocolRecording(bool enabled)
    {
        if (Interlocked.Exchange(ref _protocolRecording, enabled ? 1 : 0) == (enabled ? 1 : 0))
            return;
        // 单独标注缺口时间，避免后续分析把主动关闭误认为采集失败。
        Record("markers.jsonl", new
        {
            time = DateTimeOffset.UtcNow, kind = "protocolRecording", enabled
        });
        Messages.Enqueue(enabled ? "Network / WebSocket 记录已开启。" :
            "Network / WebSocket 记录已关闭；已排队记录写完后停止追加，资源采集继续。");
    }

    /// <summary>动态切换 resources.jsonl 记录，不影响正文保存和共享缓存登记。</summary>
    /// <param name="enabled">是否记录后续资源请求结果和对象映射。</param>
    public void SetResourceRecording(bool enabled)
    {
        if (Interlocked.Exchange(ref _resourceRecording, enabled ? 1 : 0) == (enabled ? 1 : 0))
            return;
        // 标记开关边界，后续分析可以区分主动关闭与采集遗漏。
        Record("markers.jsonl", new
        {
            time = DateTimeOffset.UtcNow, kind = "resourceRecording", enabled
        });
        Messages.Enqueue(enabled ? "Resources 记录已开启。" :
            "Resources 记录已关闭；正文保存和共享缓存登记继续。");
    }

    /// <summary>记录用户操作，以便把游戏动作与通信消息对齐。</summary>
    public void Mark(string description, string tabId, string url)
    {
        Record("markers.jsonl", new { time = DateTimeOffset.UtcNow, kind = "user", description, tabId, url });
        Messages.Enqueue($"已标记：{description}");
    }

    /// <summary>记录完整 CDP 事件，保留原始时间戳、消息方向和关联标识。</summary>
    /// <param name="tabId">事件所属浏览器标签。</param>
    /// <param name="sessionId">事件所属调试目标会话。</param>
    /// <param name="method">原始 CDP 事件或采集器补充事件名称。</param>
    /// <param name="parameters">事件正文，详细日志关闭时不写入两类协议文件。</param>
    public void Protocol(string tabId, string sessionId, string method, JsonElement parameters)
    {
        if (method is "Network.webSocketFrameSent" or "Network.webSocketFrameReceived")
            Interlocked.Increment(ref _frames);
        // 在统一入口过滤，涵盖异步取得的请求正文；页面定位及资源采集独立保留。
        if (ProtocolRecording)
        {
            string file = method.StartsWith("Network.webSocket", StringComparison.Ordinal)
                ? "websocket.jsonl" : "network.jsonl";
            Record(file, new { time = DateTimeOffset.UtcNow, tabId, sessionId, method, parameters });
        }
        // 单列页面导航，后续无需从全部请求中手工寻找真正的游戏 iframe 地址。
        if (method == "Page.frameNavigated" && parameters.TryGetProperty("frame", out JsonElement frame))
            Record("pages.jsonl", new { time = DateTimeOffset.UtcNow, tabId, sessionId, frame });
    }

    /// <summary>累计已观察并纳入采集的 HTTP 请求。</summary>
    public void CountRequest()
    {
        Interlocked.Increment(ref _requests);
    }

    /// <summary>把异常明确落盘，避免把丢失的正文误报为采集成功。</summary>
    public void Error(string stage, string detail, object? context = null)
    {
        Interlocked.Increment(ref _errors);
        Record("errors.jsonl", new { time = DateTimeOffset.UtcNow, stage, detail, context });
        Messages.Enqueue($"{stage}：{detail}");
    }

    /// <summary>登记没有正文的响应或失败结果，并保存其原始请求与响应信息。</summary>
    /// <param name="capture">已关联的请求与响应快照。</param>
    /// <param name="result">资源结果状态。</param>
    /// <param name="detail">可选的失败或状态说明。</param>
    public void ResourceResult(RequestCapture capture, string result, string? detail = null)
    {
        if (result == "failed")
            Interlocked.Increment(ref _failures);
        RecordResource(new
        {
            time = DateTimeOffset.UtcNow, capture.StartedAt,
            capture.TabId, capture.SessionId, capture.RequestId, capture.ResourceType,
            capture.Request, capture.Response, result, detail
        });
    }

    /// <summary>在后台解码、哈希和写入正文，同时记录原 URL 到文件的映射。</summary>
    /// <param name="capture">已关联的请求与响应快照。</param>
    /// <param name="body">CDP 返回的正文内容。</param>
    /// <param name="base64Encoded">正文是否为 Base64 编码的二进制数据。</param>
    /// <returns>对象落盘、缓存登记及启用时资源记录入队完成的任务。</returns>
    public async Task SaveBodyAsync(RequestCapture capture, string body, bool base64Encoded)
    {
        // 大资源的解码和哈希不占用浏览器 UI 线程。
        await Task.Run(async () =>
        {
            long estimatedSize = base64Encoded
                ? (long)body.Length / 4 * 3 - (body.EndsWith("==", StringComparison.Ordinal) ? 2 :
                    body.EndsWith('=') ? 1 : 0)
                : Encoding.UTF8.GetByteCount(body);
            if (estimatedSize > MaxBodyBytes)
                throw new IOException($"正文超过 {MaxBodyBytes / 1024 / 1024} MB 上限，未保存。");
            byte[] bytes = base64Encoded ? Convert.FromBase64String(body) : Encoding.UTF8.GetBytes(body);
            string extension = GetExtension(capture);
            StoredObject stored = await _cache.StoreObjectAsync(bytes, extension);
            string relativePath = Path.GetRelativePath(SessionDirectory, stored.FullPath).Replace('\\', '/');
            bool partial = capture.Response is JsonElement response && JsonFields.Number(response, "status") == 206;
            await AppendResourceAsync(new
            {
                time = DateTimeOffset.UtcNow, capture.StartedAt,
                capture.TabId, capture.SessionId, capture.RequestId, capture.ResourceType,
                capture.Request, capture.Response, result = partial ? "partial" : "saved",
                path = relativePath, sha256 = stored.Sha256, length = bytes.Length,
                bodyEncoding = base64Encoded ? "binary" : "utf-8"
            });
            await _cache.RegisterCapturedAsync(capture, stored, !base64Encoded);
            Interlocked.Increment(ref _responses);
            Interlocked.Add(ref _bytes, bytes.Length);
        });
    }

    /// <summary>记录本地命中的对象引用，不再次读取 CDP 正文或重复保存相同资源。</summary>
    /// <param name="capture">已关联的请求与响应快照。</param>
    /// <param name="entry">命中的完整本地缓存对象。</param>
    public void LocalResource(RequestCapture capture, CachedResource entry)
    {
        RecordResource(new
        {
            time = DateTimeOffset.UtcNow, capture.StartedAt,
            capture.TabId, capture.SessionId, capture.RequestId, capture.ResourceType,
            capture.Request, capture.Response, result = "local",
            path = Path.GetRelativePath(SessionDirectory, Path.Combine(RootDirectory, entry.Path)).Replace('\\', '/'),
            sha256 = entry.Sha256, length = entry.Length, bodyEncoding = "binary",
            cacheStoredAt = entry.StoredAt
        });
    }

    /// <summary>仅在资源记录开启时把同步结果加入会话资源日志。</summary>
    /// <param name="data">待序列化的资源记录。</param>
    private void RecordResource(object data)
    {
        if (ResourceRecording)
            Record("resources.jsonl", data);
    }

    /// <summary>仅在资源记录开启时等待资源索引入队，保留正文保存的队列完整性。</summary>
    /// <param name="data">待序列化的资源记录。</param>
    /// <returns>记录已入队或因开关关闭而跳过时完成的任务。</returns>
    private Task AppendResourceAsync(object data)
    {
        return ResourceRecording ? AppendAsync("resources.jsonl", data) : Task.CompletedTask;
    }

    /// <summary>结束日志队列并写出最终统计；失败状态会保留在会话清单中。</summary>
    /// <returns>已入队记录写完且会话状态保存后的任务；致命写入错误会继续抛出。</returns>
    public async Task CompleteAsync()
    {
        Interlocked.Exchange(ref _recording, 0);
        _queue.Writer.TryComplete();
        await _writerTask;
        string summary = JsonSerializer.Serialize(new
        {
            startedAt = _startedAt, endedAt = DateTimeOffset.UtcNow, entryUrl = _entryUrl,
            completed = true, requests = Requests, savedResponses = Responses,
            responseBytes = Bytes, failedResources = Failures, websocketFrames = Frames,
            localResourceHits = _cache.Hits, cachedResources = _cache.Count,
            protocolRecordingEnabled = ProtocolRecording,
            resourceRecordingEnabled = ResourceRecording,
            droppedRecords = Dropped, errors = Errors, fatalError = FatalError, maxBodyBytes = MaxBodyBytes,
            formatVersion = 1
        }, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(Path.Combine(SessionDirectory, "session.json"), summary, new UTF8Encoding(false));
        if (FatalError is not null)
            throw new IOException(FatalError);
    }

    /// <summary>快速入队普通事件；队列溢出时停止采集并显示数据缺失告警。</summary>
    private void Record(string file, object data)
    {
        if (_queue.Writer.TryWrite((file, data)))
            return;
        Interlocked.Increment(ref _dropped);
        SetFatalError("日志队列已满或已关闭，采集已暂停；本次记录不完整。");
    }

    /// <summary>等待资源索引入队，防止资源文件保存后丢失 URL 映射。</summary>
    private async Task AppendAsync(string file, object data)
    {
        await _queue.Writer.WriteAsync((file, data));
    }

    /// <summary>集中写入 JSONL，并让其他分析工具能够在采集期间读取。</summary>
    private async Task WriteLoopAsync()
    {
        Dictionary<string, StreamWriter> writers = new(StringComparer.Ordinal);
        try
        {
            await foreach ((string file, object data) in _queue.Reader.ReadAllAsync())
            {
                if (!writers.TryGetValue(file, out StreamWriter? writer))
                {
                    writer = new StreamWriter(new FileStream(Path.Combine(SessionDirectory, file),
                        FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false))
                    {
                        AutoFlush = true
                    };
                    writers.Add(file, writer);
                }
                await writer.WriteLineAsync(JsonSerializer.Serialize(data, LogOptions));
            }
        }
        catch (Exception exception)
        {
            SetFatalError($"日志写入失败：{exception.Message}");
            _queue.Writer.TryComplete(exception);
        }
        finally
        {
            foreach (StreamWriter writer in writers.Values)
            {
                try { await writer.DisposeAsync(); }
                catch (Exception exception) { SetFatalError($"日志关闭失败：{exception.Message}"); }
            }
        }
    }

    /// <summary>只报告首个致命写入错误，避免高频失败消息淹没界面。</summary>
    private void SetFatalError(string message)
    {
        if (Interlocked.CompareExchange(ref _fatalError, message, null) is null)
        {
            Interlocked.Exchange(ref _recording, 0);
            Messages.Enqueue(message);
        }
    }

    /// <summary>从已知 MIME 或安全的 URL 扩展名确定文件后缀，不使用远端路径落盘。</summary>
    private static string GetExtension(RequestCapture capture)
    {
        string mime = capture.Response is JsonElement response
            ? JsonFields.Text(response, "mimeType").ToLowerInvariant() : "";
        string known = mime switch
        {
            "application/javascript" or "text/javascript" => ".js",
            "application/json" => ".json",
            "text/html" => ".html",
            "text/css" => ".css",
            "application/wasm" => ".wasm",
            "image/png" => ".png",
            "image/jpeg" => ".jpg",
            "image/webp" => ".webp",
            "image/svg+xml" => ".svg",
            "audio/mpeg" => ".mp3",
            "audio/ogg" => ".ogg",
            _ => ""
        };
        if (known.Length > 0)
            return known;
        if (Uri.TryCreate(JsonFields.Text(capture.Request, "url"), UriKind.Absolute, out Uri? uri))
        {
            string extension = Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
            if (extension.Length is >= 2 and <= 12 &&
                extension.Skip(1).All(character => char.IsAsciiLetterOrDigit(character)))
                return extension;
        }
        return ".bin";
    }
}
