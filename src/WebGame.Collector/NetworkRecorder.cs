using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace WebGame.Collector;

/// <summary>在导航前连接 CDP，采集主页面、跨进程子框架及工作线程的网络事件。</summary>
internal sealed class NetworkRecorder
{
    private readonly CoreWebView2 _core;
    private readonly CaptureStore _store;
    private readonly string _tabId;
    private readonly ResourceCache _cache;
    private readonly Dictionary<(string Session, string Request), RequestCapture> _requests = new();
    private readonly Dictionary<(string Session, string Request), CachedResource> _localResponses = new();
    private readonly HashSet<string> _sessions = new(StringComparer.Ordinal);
    private readonly HashSet<Task> _pending = new();
    private readonly List<(CoreWebView2DevToolsProtocolEventReceiver Receiver,
        EventHandler<CoreWebView2DevToolsProtocolEventReceivedEventArgs> Handler)> _receivers = new();
    private bool _stopping;

    public int Pending => _pending.Count;

    /// <summary>绑定一个浏览器标签与共享的落盘会话。</summary>
    public NetworkRecorder(CoreWebView2 core, CaptureStore store, string tabId, ResourceCache cache)
    {
        _core = core;
        _store = store;
        _tabId = tabId;
        _cache = cache;
    }

    /// <summary>先注册事件，再开启网络和子目标自动连接，避免遗漏首屏请求。</summary>
    public async Task StartAsync()
    {
        string[] methods =
        [
            "Target.attachedToTarget", "Target.detachedFromTarget", "Fetch.requestPaused",
            "Page.frameNavigated",
            "Network.requestWillBeSent", "Network.requestWillBeSentExtraInfo",
            "Network.responseReceived", "Network.responseReceivedExtraInfo",
            "Network.requestServedFromCache", "Network.loadingFinished", "Network.loadingFailed",
            "Network.webSocketCreated", "Network.webSocketWillSendHandshakeRequest",
            "Network.webSocketHandshakeResponseReceived", "Network.webSocketFrameSent",
            "Network.webSocketFrameReceived", "Network.webSocketFrameError", "Network.webSocketClosed"
        ];
        foreach (string method in methods)
        {
            CoreWebView2DevToolsProtocolEventReceiver receiver = _core.GetDevToolsProtocolEventReceiver(method);
            EventHandler<CoreWebView2DevToolsProtocolEventReceivedEventArgs> handler =
                (_, args) => HandleEvent(method, args);
            receiver.DevToolsProtocolEventReceived += handler;
            _receivers.Add((receiver, handler));
        }
        await EnableSessionAsync("", "page");
        _store.Messages.Enqueue($"标签 {_tabId} 已连接网络监听。");
    }

    /// <summary>停止接收新事件，并等待已取到正文的保存任务完成。</summary>
    public async Task StopAsync()
    {
        if (_stopping)
            return;
        _stopping = true;
        // 先释放仍被拦截的请求，避免关闭标签时把后台请求留在暂停状态。
        foreach (string session in _sessions.ToArray())
        {
            try { await CommandAsync(session, "Fetch.disable", new { }); }
            catch (Exception exception) { _store.Messages.Enqueue($"关闭静态资源拦截：{exception.Message}"); }
        }
        foreach (var subscription in _receivers)
            subscription.Receiver.DevToolsProtocolEventReceived -= subscription.Handler;
        _receivers.Clear();

        // 浏览器必须保留到取正文任务结束，否则 getResponseBody 会因目标关闭而失败。
        await Task.WhenAll(_pending.ToArray());
        foreach (RequestCapture capture in _requests.Values.Where(item => item.Captured))
            _store.ResourceResult(capture, "failed", "标签关闭时请求尚未完成，未取得完整正文。");
        _requests.Clear();
        _localResponses.Clear();
        _sessions.Clear();
    }

    /// <summary>为每个目标开启独立网络缓冲，并递归连接它创建的子目标。</summary>
    private async Task EnableSessionAsync(string sessionId, string targetType)
    {
        if (_stopping || !_sessions.Add(sessionId))
            return;
        try
        {
            try
            {
                await CommandAsync(sessionId, "Network.enable", new
                {
                    maxTotalBufferSize = CaptureStore.MaxBodyBytes * 4,
                    maxResourceBufferSize = CaptureStore.MaxBodyBytes,
                    maxPostDataSize = 8 * 1024 * 1024,
                    enableDurableMessages = true
                });
            }
            catch (Exception exception)
            {
                // 较旧运行时可能不支持持久正文缓冲，退回标准接口并留下记录。
                _store.Error("持久网络缓冲不可用", exception.Message, new { _tabId, sessionId });
                await CommandAsync(sessionId, "Network.enable", new
                {
                    maxTotalBufferSize = CaptureStore.MaxBodyBytes * 4,
                    maxResourceBufferSize = CaptureStore.MaxBodyBytes,
                    maxPostDataSize = 8 * 1024 * 1024
                });
            }
            await CommandAsync(sessionId, "Network.setCacheDisabled", new { cacheDisabled = true });
            if (_stopping)
                return;
            try
            {
                await CommandAsync(sessionId, "Fetch.enable", new
                {
                    patterns = new[] { new { urlPattern = ResourceUrls.Root + "*", requestStage = "Request" } }
                });
            }
            catch (Exception exception)
            {
                // 不支持拦截时仍允许在线游玩，并明确提示本地复用没有生效。
                _store.Error("本地资源拦截不可用", exception.Message, new { _tabId, sessionId });
            }
            if (targetType is "page" or "iframe")
                await CommandAsync(sessionId, "Page.enable", new { });
            await CommandAsync(sessionId, "Target.setAutoAttach", new
            {
                autoAttach = true, waitForDebuggerOnStart = true, flatten = true
            });
        }
        catch (Exception exception)
        {
            _store.Error("目标网络监听不完整", exception.Message, new { _tabId, sessionId, targetType });
            if (sessionId.Length == 0)
                throw;
        }
        finally
        {
            // 子目标为了提前安装监听而暂停，初始化失败时也必须放行，避免卡住游戏。
            if (sessionId.Length > 0)
            {
                try { await CommandAsync(sessionId, "Runtime.runIfWaitingForDebugger", new { }); }
                catch (Exception exception)
                {
                    _store.Error("恢复子目标失败", exception.Message, new { _tabId, sessionId });
                }
            }
        }
    }

    /// <summary>分发协议事件，并始终处理目标连接，避免暂停采集时冻结新子框架。</summary>
    private void HandleEvent(string method, CoreWebView2DevToolsProtocolEventReceivedEventArgs args)
    {
        if (_stopping)
            return;
        string sessionId = args.SessionId ?? "";
        try
        {
            using JsonDocument document = JsonDocument.Parse(args.ParameterObjectAsJson);
            JsonElement parameters = document.RootElement.Clone();
            if (_store.Recording)
                _store.Protocol(_tabId, sessionId, method, parameters);
            switch (method)
            {
                case "Fetch.requestPaused":
                    Track(() => HandlePausedRequestAsync(sessionId, parameters));
                    break;
                case "Target.attachedToTarget":
                    string childSession = JsonFields.Text(parameters, "sessionId");
                    string type = parameters.TryGetProperty("targetInfo", out JsonElement targetInfo)
                        ? JsonFields.Text(targetInfo, "type") : "";
                    if (childSession.Length > 0)
                        Track(() => EnableSessionAsync(childSession, type));
                    break;
                case "Target.detachedFromTarget":
                    HandleDetached(JsonFields.Text(parameters, "sessionId"));
                    break;
                case "Network.requestWillBeSent":
                    HandleRequest(sessionId, parameters);
                    break;
                case "Network.responseReceived":
                    HandleResponse(sessionId, parameters);
                    break;
                case "Network.loadingFinished":
                    HandleFinished(sessionId, parameters);
                    break;
                case "Network.loadingFailed":
                    HandleFailed(sessionId, parameters);
                    break;
            }
        }
        catch (Exception exception)
        {
            _store.Error("处理网络事件失败", exception.Message, new { _tabId, sessionId, method });
        }
    }

    /// <summary>对已保存的静态 GET 返回本地正文；未命中、关闭开关或读取失败时继续原请求。</summary>
    private async Task HandlePausedRequestAsync(string sessionId, JsonElement parameters)
    {
        string requestId = JsonFields.Text(parameters, "requestId");
        string networkId = JsonFields.Text(parameters, "networkId");
        bool fulfilled = false;
        try
        {
            if (!_cache.PreferLocal || !parameters.TryGetProperty("request", out JsonElement request) ||
                JsonFields.Text(request, "method") != "GET" ||
                !_cache.TryGet(JsonFields.Text(request, "url"), out CachedResource entry))
                return;
            string rangeText = ResourceCache.Header(request, "range");
            if (ResourceCache.Header(request, "if-range").Length > 0)
                return;
            RangeHeaderValue? range = null;
            if (rangeText.Length > 0 &&
                (!RangeHeaderValue.TryParse(rangeText, out range) || range.Unit != "bytes" || range.Ranges.Count != 1))
                return;
            byte[] bytes = await _cache.ReadBodyAsync(entry);
            int status = 200;
            Dictionary<string, string> headers = new(entry.Headers, StringComparer.OrdinalIgnoreCase)
            {
                ["Content-Type"] = entry.ContentType,
                ["Accept-Ranges"] = "bytes",
                ["X-WebGame-Local"] = "1"
            };
            if (!headers.ContainsKey("Access-Control-Allow-Origin"))
                headers["Access-Control-Allow-Origin"] = "*";
            if (range is not null)
            {
                RangeItemHeaderValue part = range.Ranges.Single();
                long start = part.From ?? Math.Max(0, bytes.LongLength - (part.To ?? 0));
                long end = part.From.HasValue ? Math.Min(part.To ?? bytes.LongLength - 1, bytes.LongLength - 1) : bytes.LongLength - 1;
                if (start >= bytes.LongLength || end < start)
                {
                    status = 416;
                    headers["Content-Range"] = $"bytes */{bytes.Length}";
                    bytes = [];
                }
                else
                {
                    status = 206;
                    headers["Content-Range"] = $"bytes {start}-{end}/{bytes.Length}";
                    bytes = bytes.AsSpan((int)start, (int)(end - start + 1)).ToArray();
                }
            }
            headers["Content-Length"] = bytes.Length.ToString(CultureInfo.InvariantCulture);
            if (networkId.Length > 0)
                _localResponses[(sessionId, networkId)] = entry;
            await CommandAsync(sessionId, "Fetch.fulfillRequest", new
            {
                requestId, responseCode = status,
                responseHeaders = headers.Select(pair => new { name = pair.Key, value = pair.Value }).ToArray(),
                body = Convert.ToBase64String(bytes)
            });
            fulfilled = true;
            _cache.CountHit();
        }
        catch (Exception exception)
        {
            _store.Error("本地资源回放失败", exception.Message, new { _tabId, sessionId });
        }
        finally
        {
            // 每条被拦截请求必须完成或放行，包括异常和暂停采集期间的请求。
            if (!fulfilled)
            {
                _localResponses.Remove((sessionId, networkId));
                try { await CommandAsync(sessionId, "Fetch.continueRequest", new { requestId }); }
                catch (Exception exception) { _store.Error("放行资源请求失败", exception.Message, new { _tabId, sessionId }); }
            }
        }
    }

    /// <summary>保存请求字段，并在重定向复用 requestId 时先结束上一跳。</summary>
    private void HandleRequest(string sessionId, JsonElement parameters)
    {
        string requestId = JsonFields.Text(parameters, "requestId");
        if (requestId.Length == 0 || !parameters.TryGetProperty("request", out JsonElement request))
            return;
        var key = (sessionId, requestId);
        if (_requests.Remove(key, out RequestCapture? previous) && previous.Captured)
        {
            if (parameters.TryGetProperty("redirectResponse", out JsonElement redirect))
                previous.Response = redirect.Clone();
            _store.ResourceResult(previous, "redirect");
        }
        RequestCapture capture = new()
        {
            TabId = _tabId, SessionId = sessionId, RequestId = requestId,
            Request = request.Clone(), Captured = _store.Recording,
            ResourceType = JsonFields.Text(parameters, "type")
        };
        _requests[key] = capture;
        if (!capture.Captured)
            return;
        _store.CountRequest();
        if (JsonFields.Flag(request, "hasPostData") && !request.TryGetProperty("postData", out _))
            Track(() => ReadPostDataAsync(capture));
    }

    /// <summary>关联响应元数据，保留缓存、Service Worker、状态码和 MIME 等信息。</summary>
    private void HandleResponse(string sessionId, JsonElement parameters)
    {
        string requestId = JsonFields.Text(parameters, "requestId");
        if (_requests.TryGetValue((sessionId, requestId), out RequestCapture? capture) &&
            parameters.TryGetProperty("response", out JsonElement response))
        {
            capture.Response = response.Clone();
            capture.ResourceType = JsonFields.Text(parameters, "type", capture.ResourceType);
        }
    }

    /// <summary>等正文下载完成后立即取出，避免尚未下载完就请求正文。</summary>
    private void HandleFinished(string sessionId, JsonElement parameters)
    {
        string requestId = JsonFields.Text(parameters, "requestId");
        if (_requests.Remove((sessionId, requestId), out RequestCapture? capture) && capture.Captured)
            Track(() => SaveResponseAsync(capture));
        else
            _localResponses.Remove((sessionId, requestId));
    }

    /// <summary>将取消、断线和网络错误登记为未保存资源。</summary>
    private void HandleFailed(string sessionId, JsonElement parameters)
    {
        string requestId = JsonFields.Text(parameters, "requestId");
        _localResponses.Remove((sessionId, requestId));
        if (_requests.Remove((sessionId, requestId), out RequestCapture? capture) && capture.Captured)
        {
            string detail = JsonFields.Text(parameters, "errorText", "网络加载失败");
            _store.ResourceResult(capture, "failed", detail);
            _store.Error("请求未完成", detail, new { _tabId, sessionId, requestId });
        }
    }

    /// <summary>子目标脱离时清理其未完成请求，避免无限保留失效状态。</summary>
    private void HandleDetached(string sessionId)
    {
        if (sessionId.Length == 0)
            return;
        _sessions.Remove(sessionId);
        foreach (var key in _localResponses.Keys.Where(key => key.Session == sessionId).ToArray())
            _localResponses.Remove(key);
        foreach (var key in _requests.Keys.Where(key => key.Session == sessionId).ToArray())
        {
            RequestCapture capture = _requests[key];
            if (capture.Captured)
                _store.ResourceResult(capture, "failed", "调试目标在正文完成前脱离。");
            _requests.Remove(key);
        }
    }

    /// <summary>取出请求正文的补充信息，失败时保留明确的缺失记录。</summary>
    private async Task ReadPostDataAsync(RequestCapture capture)
    {
        try
        {
            string result = await CommandAsync(capture.SessionId, "Network.getRequestPostData",
                new { requestId = capture.RequestId });
            using JsonDocument document = JsonDocument.Parse(result);
            _store.Protocol(_tabId, capture.SessionId, "Collector.requestPostData",
                JsonSerializer.SerializeToElement(new
                {
                    requestId = capture.RequestId, startedAt = capture.StartedAt,
                    data = document.RootElement.Clone()
                }));
        }
        catch (Exception exception)
        {
            _store.Error("请求正文未取得", exception.Message,
                new { _tabId, capture.SessionId, capture.RequestId });
        }
    }

    /// <summary>按请求所属会话读取响应正文，明确区分无正文、部分响应和保存失败。</summary>
    private async Task SaveResponseAsync(RequestCapture capture)
    {
        try
        {
            double status = capture.Response is JsonElement response ? JsonFields.Number(response, "status") : 0;
            if (_localResponses.Remove((capture.SessionId, capture.RequestId), out CachedResource? local))
            {
                _store.LocalResource(capture, local);
                return;
            }
            if (JsonFields.Text(capture.Request, "method") == "HEAD" || status is 204 or 205)
            {
                _store.ResourceResult(capture, "no-body");
                return;
            }
            if (status == 304)
            {
                _store.ResourceResult(capture, "not-modified", "响应引用浏览器缓存，未取得独立资源正文。");
                return;
            }
            string result = await CommandAsync(capture.SessionId, "Network.getResponseBody",
                new { requestId = capture.RequestId });
            using JsonDocument document = JsonDocument.Parse(result);
            if (!document.RootElement.TryGetProperty("body", out JsonElement body))
                throw new IOException("调试接口没有返回 body 字段。");
            await _store.SaveBodyAsync(capture, body.GetString() ?? "",
                JsonFields.Flag(document.RootElement, "base64Encoded"));
        }
        catch (Exception exception)
        {
            _store.ResourceResult(capture, "failed", exception.Message);
            _store.Error("响应正文未保存", exception.Message, new
            {
                _tabId, capture.SessionId, capture.RequestId,
                url = JsonFields.Text(capture.Request, "url")
            });
        }
    }

    /// <summary>跟踪异步事件任务，关闭标签时可以等待它们完成。</summary>
    private void Track(Func<Task> operation)
    {
        Task task = ObserveAsync(operation);
        _pending.Add(task);
        _ = RemoveCompletedAsync(task);
    }

    /// <summary>统一观察事件异步任务的异常，避免未处理异常退出程序。</summary>
    private async Task ObserveAsync(Func<Task> operation)
    {
        try { await operation(); }
        catch (Exception exception)
        {
            _store.Error("异步网络处理失败", exception.Message, new { _tabId });
        }
    }

    /// <summary>异步处理结束后释放任务引用。</summary>
    private async Task RemoveCompletedAsync(Task task)
    {
        await task;
        _pending.Remove(task);
    }

    /// <summary>将命令发给原始页面或指定子目标，防止跨会话读取错误的正文。</summary>
    private Task<string> CommandAsync(string sessionId, string method, object parameters)
    {
        string json = JsonSerializer.Serialize(parameters);
        return sessionId.Length == 0
            ? _core.CallDevToolsProtocolMethodAsync(method, json)
            : _core.CallDevToolsProtocolMethodForSessionAsync(sessionId, method, json);
    }
}
