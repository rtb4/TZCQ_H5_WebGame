using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace WebGame.Server;

/// <summary>同进程提供本地登录页、游戏启动页、资源和 WebSocket 接入。</summary>
public sealed class WebServiceEngine : IDisposable
{
    private readonly ServerSettings settings;
    private readonly GameRepository repository;
    private readonly StaticResourceHelper resources;
    private readonly NetworkEngine network;
    private readonly LoginTicketHelper tickets;
    private readonly object[] mapCatalog;
    private readonly int[] combatSkills;
    private readonly object loginRateLock = new();
    private readonly Dictionary<string, LoginWindow> loginWindows = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim loginValidationSlots = new(4, 4);
    private const int MaximumLoginWindows = 2048;
    private const long LoginWindowMilliseconds = 30_000;
    private CancellationTokenSource? resourceStopping;
    private int accepting = 1;

    /// <summary>一个IP或标准化账号的有限窗口计数与失败冷却，不保存口令。</summary>
    private sealed class LoginWindow
    {
        public long StartedAt;
        public int Requests;
        public long RetryAt;
    }

    /// <summary>连接启动时已经就绪的存储、资源和游戏模块。</summary>
    /// <param name="settings">配置。</param><param name="repository">数据库业务入口。</param>
    /// <param name="resources">受控静态资源。</param><param name="network">游戏连接管理。</param>
    /// <param name="tickets">本地登录凭据。</param>
    /// <param name="config">已加载的全量地图及进入约束。</param>
    public WebServiceEngine(ServerSettings settings, GameRepository repository, StaticResourceHelper resources,
        NetworkEngine network, LoginTicketHelper tickets, GameConfig config)
    {
        this.settings = settings;
        this.repository = repository;
        this.resources = resources;
        this.network = network;
        this.tickets = tickets;
        // 启动后目录不可变，所有客户端读取同一份结果，不维护第二张地图白名单。
        mapCatalog = config.Maps.Select(map => new
        {
            instanceId = map.InstanceId, sceneId = map.SceneId,
            canEnter = MapEntryHelper.GetBlockers(config, map).Length == 0,
            blockers = MapEntryHelper.GetBlockers(config, map)
        }).ToArray();
        // 仅提供机制能力集合，角色学习与攻击资格始终由游戏协议入口验证。
        combatSkills = network.GetExecutableCombatSkillIds();
    }

    /// <summary>关闭新接入并取消在途补下载，不依赖角色最终保存是否成功。</summary>
    /// <returns>下载取消回调处理完成的任务；HTTP 请求由宿主关闭流程等待。</returns>
    public async Task BeginStopAsync()
    {
        Interlocked.Exchange(ref accepting, 0);
        if (resourceStopping is not null)
            await resourceStopping.CancelAsync().ConfigureAwait(false);
    }

    /// <summary>宿主和在途 HTTP 请求结束后释放下载取消源及登录校验名额。</summary>
    public void Dispose()
    {
        resourceStopping?.Dispose();
        loginValidationSlots.Dispose();
    }

    /// <summary>注册受限的本地路由及启动所需适配脚本白名单，不公开原始采集文件或配置。</summary>
    /// <param name="app">进程内 Kestrel 应用。</param>
    public void Configure(WebApplication app)
    {
        // 管理窗口停止和宿主停止都能立即取消补下载。
        resourceStopping = CancellationTokenSource.CreateLinkedTokenSource(app.Lifetime.ApplicationStopping);
        CancellationToken resourceToken = resourceStopping.Token;
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
        app.Use(async (context, next) =>
        {
            // 本地页面仅允许同源脚本、资源和当前游戏端口，阻止客户端残留的正式服请求。
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["Referrer-Policy"] = "same-origin";
            context.Response.Headers["Content-Security-Policy"] =
                "default-src 'self' data: blob:; script-src 'self' 'unsafe-eval'; " +
                "style-src 'self' 'unsafe-inline'; connect-src 'self' ws://" + context.Request.Host +
                "; img-src 'self' data: blob:; media-src 'self' blob:; object-src 'none'; " +
                "base-uri 'self'; frame-ancestors 'self'";
            // 本地入口和适配脚本随服务端更新，禁止复用旧响应；原始游戏资源保持既有缓存策略。
            if (!context.Request.Path.StartsWithSegments("/h32"))
                context.Response.Headers.CacheControl = "no-store";
            if (Volatile.Read(ref accepting) == 0)
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return;
            }
            if (context.Request.Path == "/" && context.WebSockets.IsWebSocketRequest)
            {
                // 游戏连接沿用客户端根路径；Origin 必须与当前本地页面一致。
                string origin = context.Request.Headers.Origin.ToString();
                if (!IsSameOrigin(context, origin))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
                await network.HandleConnectionAsync(context);
                return;
            }
            await next(context);
        });
        app.MapGet("/", () => LocalFile("index.html", "text/html; charset=utf-8"));
        app.MapGet("/game", () => LocalFile("game.html", "text/html; charset=utf-8"));
        // 启动链引用的适配脚本须显式放行，仍只允许固定文件名。
        app.MapGet("/local/{file}", (string file) => file switch
        {
            "site.css" => LocalFile(file, "text/css"),
            "login.js" or "boot.js" or "local-sdk.js" or "one-shot-timer.js" or "client-adapter.js" or "stronger-adapter.js" or
                "autoplay-adapter.js" or "boss-map-adapter.js" or "platform-rewards-adapter.js" or
                "calendar-adapter.js" or "stronger-world-adapter.js" or "astrolabe-adapter.js" or
                "ascension-road-adapter.js" or "recharge-adapter.js" or
                "strength-sweep-adapter.js" or "redpacket-activities-adapter.js" => LocalFile(file, "application/javascript"),
            _ => Results.NotFound()
        });
        app.MapGet("/api/client-settings", () => Results.Json(new
        {
            settings.ServerId, settings.ServerName, settings.Port, version = settings.Client.Version,
            resourceRoot = "/h32/", expiresIn = 300, maps = mapCatalog, combatSkills,
            // 这里只提供玩法归属清单；两种日期分别由游戏0/23和本地254/1下发。
            serverCalendarRules = GameplayCalendarHelper.Rules
        }));
        // 客户端 PfActivity 明确遍历 data；空数组表示没有开放的平台活动。
        app.MapGet("/api/platform-config", () => Results.Json(new { data = Array.Empty<object>() }));
        app.MapPost("/api/login", LoginAsync);
        app.MapMethods("/h32/{**path}", ["GET", "HEAD"],
            async (HttpContext context) =>
            {
                // 资源缺口可能触发外网和写盘，必须先确认由本地游戏页面发起。
                if (!IsSameOriginResource(context))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
                await resources.ServeAsync(context, resourceToken);
            });
    }

    /// <summary>限速后自动注册或校验账号，签发供游戏协议消费的一次性票据。</summary>
    /// <param name="context">同源 JSON 登录请求。</param>
    /// <returns>登录结果、限速或错误提示发送完成的任务。</returns>
    private async Task LoginAsync(HttpContext context)
    {
        if (!IsSameOrigin(context, context.Request.Headers.Origin.ToString()) ||
            !context.Request.HasJsonContentType())
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        if (context.Request.ContentLength is > 4096)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            return;
        }
        // 仅信任连接的真实对端，不能通过客户端提供的代理头规避同IP上限。
        var address = context.Connection.RemoteIpAddress;
        string ipKey = "ip:" + ((address?.IsIPv4MappedToIPv6 == true ? address.MapToIPv4() : address)?.ToString() ?? "unknown");
        if (!TryBeginLoginAttempt(ipKey, 10, out int retryAfter))
        {
            await SendLoginThrottledAsync(context, retryAfter);
            return;
        }
        string accountKey = "";
        try
        {
            string account, password;
            try
            {
                using JsonDocument body = await JsonDocument.ParseAsync(context.Request.Body,
                    new JsonDocumentOptions { MaxDepth = 4 }, context.RequestAborted);
                account = body.RootElement.GetProperty("account").GetString() ?? "";
                password = body.RootElement.GetProperty("password").GetString() ?? "";
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                // 仅解析层的格式错误归入客户端错误，仓库状态或数据库异常仍报告服务不可用。
                throw new ArgumentException("登录请求无效，请检查账号和密码。", ex);
            }
            account = account.Trim().ToLowerInvariant();
            // 长度异常账号由仓库继续给出原有格式提示，不将任意长输入留在限速字典。
            if (account.Length is >= 3 and <= 32)
            {
                accountKey = "account:" + account;
                if (!TryBeginLoginAttempt(accountKey, 6, out retryAfter))
                {
                    await SendLoginThrottledAsync(context, retryAfter);
                    return;
                }
            }
            if (!loginValidationSlots.Wait(0))
            {
                await SendLoginThrottledAsync(context, 1);
                return;
            }
            // 数据库调用仅占用请求线程，不占用 WinForms 主线程；失败不生成临时账号。
            Account result;
            try
            {
                result = repository.LoginOrRegister(account, password);
            }
            finally
            {
                // 校验结束即释放，不让慢响应客户端长期占用密码计算名额。
                loginValidationSlots.Release();
            }
            string token = tickets.Issue(result.Id, result.AccountKey);
            context.Response.Headers.CacheControl = "no-store";
            await context.Response.WriteAsJsonAsync(new
            {
                ok = true, account = result.AccountKey, ticket = token,
                serverId = settings.ServerId, expiresAt = DateTimeOffset.UtcNow.AddMinutes(5)
            }, context.RequestAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or UnauthorizedAccessException)
        {
            RecordLoginFailure(ipKey, accountKey);
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { ok = false, message = ex.Message }, context.RequestAborted);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 不记录原请求、密码或数据库连接字符串。
            UIMessage.SendUIMsg("本地登录失败：" + ex.GetType().Name);
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await context.Response.WriteAsJsonAsync(new { ok = false, message = "数据库操作失败，请查看服务端日志。" },
                context.RequestAborted);
        }
    }

    /// <summary>登记IP或账号请求；清理过期窗口，容量已满时拒绝新键以保留有效限制。</summary>
    /// <param name="key">带维度前缀的IP或标准化账号，不含口令。</param>
    /// <param name="limit">30秒内允许的请求次数。</param>
    /// <param name="retryAfter">拒绝时建议等待的秒数。</param>
    /// <returns>窗口内仍有请求名额且不在失败冷却中时返回 true。</returns>
    private bool TryBeginLoginAttempt(string key, int limit, out int retryAfter)
    {
        lock (loginRateLock)
        {
            long now = Environment.TickCount64;
            foreach (string expired in loginWindows.Where(pair =>
                now - pair.Value.StartedAt >= LoginWindowMilliseconds && pair.Value.RetryAt <= now)
                .Select(pair => pair.Key).ToArray())
                loginWindows.Remove(expired);
            retryAfter = 30;
            if (!loginWindows.TryGetValue(key, out LoginWindow? window))
            {
                if (loginWindows.Count >= MaximumLoginWindows)
                    return false;
                window = new LoginWindow { StartedAt = now };
                loginWindows.Add(key, window);
            }
            long blockedUntil = window.Requests >= limit ? window.StartedAt + LoginWindowMilliseconds : 0;
            blockedUntil = Math.Max(blockedUntil, window.RetryAt);
            if (blockedUntil > now)
            {
                retryAfter = checked((int)((blockedUntil - now + 999) / 1000));
                return false;
            }
            window.Requests++;
            retryAfter = 0;
            return true;
        }
    }

    /// <summary>认证或格式失败后，令已登记IP与账号短暂冷却，不新增无界失败记录。</summary>
    /// <param name="ipKey">请求连接的IP计数键。</param><param name="accountKey">标准化账号计数键，无效时为空。</param>
    private void RecordLoginFailure(string ipKey, string accountKey)
    {
        lock (loginRateLock)
        {
            long retryAt = Environment.TickCount64 + 5_000;
            if (loginWindows.TryGetValue(ipKey, out LoginWindow? ipWindow))
                ipWindow.RetryAt = Math.Max(ipWindow.RetryAt, retryAt);
            if (loginWindows.TryGetValue(accountKey, out LoginWindow? accountWindow))
                accountWindow.RetryAt = Math.Max(accountWindow.RetryAt, retryAt);
        }
    }

    /// <summary>返回现有登录页可直接展示的限速消息，并给出重试等待时间。</summary>
    /// <param name="context">当前登录响应。</param><param name="retryAfter">建议等待秒数，至少1秒。</param>
    /// <returns>429响应正文发送完成的任务。</returns>
    private static Task SendLoginThrottledAsync(HttpContext context, int retryAfter)
    {
        retryAfter = Math.Max(1, retryAfter);
        context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.Response.Headers["Retry-After"] = retryAfter.ToString(CultureInfo.InvariantCulture);
        return context.Response.WriteAsJsonAsync(new
        {
            ok = false,
            message = $"登录请求过于频繁，请{retryAfter}秒后重试。"
        }, context.RequestAborted);
    }

    /// <summary>只允许服务器预先选定的 WebRoot 文件。</summary>
    /// <param name="name">源码中固定的文件名。</param><param name="contentType">响应媒体类型。</param>
    /// <returns>本地文件响应。</returns>
    private static IResult LocalFile(string name, string contentType) =>
        Results.File(Path.Combine(AppContext.BaseDirectory, "WebRoot", name), contentType);

    /// <summary>核对资源请求来源；兼容不发送 Origin 的图片、脚本和音频加载。</summary>
    /// <param name="context">待访问受控资源的本地请求。</param>
    /// <returns>来源头无冲突且至少有一个同源凭据时返回 true；无来源直连拒绝。</returns>
    private static bool IsSameOriginResource(HttpContext context)
    {
        string origin = context.Request.Headers.Origin.ToString();
        string referer = context.Request.Headers.Referer.ToString();
        string site = context.Request.Headers["Sec-Fetch-Site"].ToString();
        // 拒绝显式跨源，即使同时夹带另一个看似合法的来源头也不能放行。
        if (origin.Length > 0 && !IsSameOrigin(context, origin) ||
            referer.Length > 0 && !IsSameOrigin(context, referer) ||
            site.Length > 0 && site != "same-origin")
            return false;
        return origin.Length > 0 || referer.Length > 0 || site == "same-origin";
    }

    /// <summary>核对浏览器 Origin，禁止其他站点调用本地认证或游戏连接。</summary>
    /// <param name="context">本地请求。</param><param name="origin">浏览器来源头。</param>
    /// <returns>精确同源时返回 true。</returns>
    private static bool IsSameOrigin(HttpContext context, string origin) =>
        Uri.TryCreate(origin, UriKind.Absolute, out Uri? uri) &&
        uri.Scheme == context.Request.Scheme &&
        string.Equals(uri.Authority, context.Request.Host.Value, StringComparison.OrdinalIgnoreCase);
}
