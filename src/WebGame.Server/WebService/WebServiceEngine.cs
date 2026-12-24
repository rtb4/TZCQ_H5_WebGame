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
    private readonly GameConfig gameConfig;
    private readonly object[] mapCatalog;
    private readonly int[] combatSkills;
    private readonly object loginRateLock = new();
    private readonly Dictionary<string, LoginWindow> loginWindows = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim loginValidationSlots = new(4, 4);
    private const int MaximumLoginWindows = 2048;
    private const long LoginWindowMilliseconds = 30_000;
    /// <summary>1460 客户端对若干 EUI code 脚本按 default.res 的 1458 版本请求，而源站只提供 1460 清单指定版本；本地映射到已存在版本，避免原生面板脚本加载失败。</summary>
    private static readonly Dictionary<string, string> LocalCodeVersionOverrides = new(StringComparer.OrdinalIgnoreCase)
    {
        ["/h32/1458/code/module/PfActAttrPanel_wd_pc1_code.js"] = "/h32/998/code/module/PfActAttrPanel_wd_pc1_code.js",
        ["/h32/1458/code/module/PfActAttrPanel_sd_pc1_code.js"] = "/h32/524/code/module/PfActAttrPanel_sd_pc1_code.js",
        ["/h32/1458/code/module/PfActAttrPanel_bd_9377_code.js"] = "/h32/524/code/module/PfActAttrPanel_bd_9377_code.js",
        ["/h32/1458/code/module/PfActAttrPanel_bd_code.js"] = "/h32/524/code/module/PfActAttrPanel_bd_code.js",
        ["/h32/1458/code/module/PfActAttrPanel_wd_code.js"] = "/h32/524/code/module/PfActAttrPanel_wd_code.js",
        ["/h32/1458/code/module/PfActAttrPanel_sm_9377_code.js"] = "/h32/0/code/module/PfActAttrPanel_sm_9377_code.js"
    };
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
        gameConfig = config;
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
                "autoplay-adapter.js" or "boss-map-adapter.js" or "platform-rewards-adapter.js" or "local-events-adapter.js" or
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
        // 客户端 PfActivity 需要平台游戏配置项；微端(5)/三端(6)/微信礼包(7)/9377福利官(39)原生皮肤读取 url/qrcode 时不能为空对象。
        app.MapGet("/api/platform-config", () => Results.Json(new
        {
            data = new object[]
            {
                new { type = 5, content = "{\"pfType\":5,\"url\":\"\",\"qrcode\":\"\"}" },
                new { type = 6, content = "{\"pfType\":6,\"qrcode\":\"\",\"ios_qrcode\":\"\"}" },
                new { type = 7, content = "{\"pfType\":7,\"qrcode\":\"\"}" },
                new { type = 39, content = "{\"pfType\":39,\"page_name\":\"9377福利官\",\"url\":\"\"}" }
            }
        }));
        // 只读本地诊断：确认岁典夺宝开放窗口、12 条 BOSS 刷新配置及当前场景怪物快照。
        app.MapGet("/api/fire-anniversary", () => Results.Json(new
        {
            mapId = FireAnniversaryHelper.MapId,
            open = FireAnniversaryHelper.IsOpen(gameConfig),
            windows = FireAnniversaryHelper.OpenWindowText(gameConfig),
            spawns = gameConfig.Maps.Where(map => FireAnniversaryHelper.IsMap(map.InstanceId, map.SceneId))
                .SelectMany(map => map.Spawns.Where(spawn => FireAnniversaryHelper.IsBoss(spawn.MonsterId))
                    .Select(spawn => new
                    {
                        monsterId = spawn.MonsterId, x = spawn.X, y = spawn.Y,
                        spawn.Key, spawn.Source, spawn.SourceKind, spawn.RespawnSeconds
                    })).ToArray(),
            runtime = network.GetFireAnniversaryRuntimeView()
        }));
        // 岁典夺宝只读诊断：时间窗口、配置坐标与奖励数量，便于本地协议验证（不接受写操作）。
        app.MapGet("/api/relive-sys-fb/status", () => Results.Json(ReliveSysFbHelper.Status(gameConfig)));
        // 皇图霸业赛季神威战令只读诊断：赛季窗口、当前轮次、配置等级与协议号，不写角色数据。
        app.MapGet("/api/imperium-battle-pass/status", () => Results.Json(ImperiumBattlePassHelper.Status(gameConfig)));
        // 每日充值面板 91/1 累计充值次数任务只读诊断：配置分类、协议与进度来源，不写角色数据。
        app.MapGet("/api/daily-recharge-task/status", () => Results.Json(DailyRechargeTaskHelper.Status(gameConfig)));
        // 特权礼包只读诊断：开放日、TeQuanGiftConfig 轮次与协议（S27/100，充值 type=30），不写角色数据。
        app.MapGet("/api/privilege-gift/status", () => Results.Json(PrivilegeGiftHelper.Status(gameConfig)));
        app.MapGet("/api/ai-assist/status", () => Results.Json(AIAssistHelper.Status(gameConfig)));
        // 聊天频道只读诊断：世界/跨服/皇图霸业联盟频道（channel=15）资格、广播规则与消息布局，不写角色数据。
        app.MapGet("/api/imperial-chat/status", () => Results.Json(NetworkEngine.ImperialChatStatus(gameConfig)));
        // 皇图霸业终占奖励只读诊断：finalOverlord/finalVassal 29 节点配置统计、赛季结算与系统邮件发放规则，不写角色数据。
        app.MapGet("/api/imperium-final-reward/status", () => Results.Json(ImperiumFinalRewardHelper.Status(gameConfig)));
        // 皇图霸业士气加成只读诊断：attackBonus 三段、生命值对比、544 特权下限125% 与协议字段，不写角色数据。
        app.MapGet("/api/imperium-morale/status", () => Results.Json(ImperiumMoraleHelper.Status(gameConfig)));
        // 皇图霸业归属加成只读诊断：belongAdd={time:1800,add:2000}、保护期 belongAddTime 与皇城/决战无守护加成规则，不写角色数据。
        app.MapGet("/api/imperium-belong/status", () => Results.Json(ImperiumBelongHelper.Status(gameConfig)));
        // 皇图霸业断路保护只读诊断：cityBreakDelay=86400、disconnectTime/147-26 connected/到期清空重算归属规则，不写角色数据。
        app.MapGet("/api/imperium-break/status", () => Results.Json(ImperiumBreakHelper.Status(gameConfig)));
        // 皇图霸业兵力（驻军/兵力补充）只读诊断：secondRecover 每分钟恢复、limitTroops+581 上限、每日 24 点清除超限、征兵令与 147/1 lastRecoverTime，不写角色数据。
        app.MapGet("/api/imperium-troops/status", () => Results.Json(ImperiumTroopsHelper.Status(gameConfig)));
        // 招财进宝（type69，活动182）只读诊断：档位/规则/协议契约与开服第4天活动静态核对，不写角色数据。
        app.MapGet("/api/zhaocaibao/status", () => Results.Json(Type69Helper.Status(gameConfig)));
        // 合服预告（type71，活动828）只读诊断：天档奖励、getState/天数规则、C25/2 回执与线上 day4 未下发说明，不写角色数据。
        app.MapGet("/api/merge-notice/status", () => Results.Json(Type71Helper.Status(gameConfig)));
        // 幸运转盘（type66，活动86）只读诊断：十档消耗/奖励、十档累计充值达标奖励、C25/47与C25/2契约及线上day5取证，不写角色数据。
        app.MapGet("/api/lucky-wheel/status", () => Results.Json(Type66Helper.Status(gameConfig)));
        // 火龙宝库（type43，活动85）只读诊断：12档龙焰币兑换/活动限购剩余次数、C25/2与S25/7契约及线上day5 act43CC取证，不写角色数据。
        app.MapGet("/api/fire-dragon-treasury/status", () => Results.Json(Type43Helper.Status(gameConfig)));
        app.MapGet("/api/fire-dragon-gift/status", () => Results.Json(Type2DailyPurchaseHelper.Status(gameConfig)));
        app.MapGet("/api/fire-dragon-direct/status", () => Results.Json(Type2DailyPurchaseHelper.StatusDirect(gameConfig)));
        // 庆典礼包（type2/showType3，活动2424）只读诊断：15档灵符/直购、cond 条件、每日窗口、客户端契约与线上 day5 只读取证，不写角色数据。
        app.MapGet("/api/celebration-gift/status", () => Results.Json(Type2DailyPurchaseHelper.StatusCelebration(gameConfig)));
        app.MapGet("/api/chuangguan-gift/status", () => Results.Json(Type2DailyPurchaseHelper.StatusChuangGuan(gameConfig)));
        // 火龙任务（type7，活动81）与关联礼包82只读诊断：17档任务/4档礼包/进度规则/客户端契约/线上 day5 取证，不写角色数据。
        app.MapGet("/api/fire-dragon-task/status", () => Results.Json(FireDragonTaskHelper.Status(gameConfig)));
        // 战魂系统（1095）只读诊断：六魂技能、概率冰冻、嘲讽强制仇恨规则与客户端契约，不写角色数据。
        app.MapGet("/api/warsoul/status", () => Results.Json(WarSoulCombatHelper.Status(gameConfig)));
        app.MapGet("/api/legacy-bounty/status", () => Results.Json(LegacyBountyHelper.Status(gameConfig)));
        app.MapGet("/api/guild/status", () => Results.Json(GuildHelper.Status(gameConfig)));
        // 122 图腾魂印（Primordial）只读诊断：成长 240..255、通灵套装 128..132、永恒魂印与规则，不写角色数据。
        app.MapGet("/api/primordial/status", () => Results.Json(PrimordialStatusHelper.Status(gameConfig)));
        app.MapGet("/api/beast-trial/status", () => Results.Json(BeastTrialStatusHelper.Status(gameConfig)));
        // 霸主神装（至尊装备257系统）只读诊断：融合/拆分、六组至尊技能条件覆盖、顶装套装与限制，不写角色数据。
        app.MapGet("/api/superior-equip/status", () => Results.Json(SuperiorEquipStatusHelper.Status(gameConfig)));
        // 礼包/宝箱固定奖励文案解析（useType=1）只读诊断：列出已覆盖固定奖励礼包与保留条目，不写角色数据。
        app.MapGet("/api/item-gift/status", () => Results.Json(ItemGiftHelper.FixedTextStatus(gameConfig)));
        // 转职/收费换职只读诊断：C24/3 转职卡同分支换职规则、转职卡配置与保留缺口，不写角色数据。
        app.MapGet("/api/change-job/status", () => Results.Json(ChangeJobHelper.Status(gameConfig)));
        app.MapGet("/api/activity/status", () => Results.Json(ActivityHelper.Status(gameConfig)));
        app.MapGet("/api/sword-tower/status", () => Results.Json(SwordTowerHelper.Status(gameConfig)));
        // 735 荡妖除魔（跨服推塔）只读诊断：活动 40 窗口、94 协议契约与未实现范围，不写角色数据。
        app.MapGet("/api/cross-tower/status", () => Results.Json(CrossTowerHelper.Status(gameConfig)));
        app.MapGet("/api/silent-fb/status", () => Results.Json(SilentFbHelper.Status(gameConfig)));
        // 沉默首爆（61 包 C61/5/6/7 + S61/5）只读诊断：配置/规则/协议/限制说明，不读写角色或公共状态。
        app.MapGet("/api/silent-first/status", () => Results.Json(SilentFirstHelper.Status(gameConfig)));
        // 740 次元挖矿（49 包 C49/6/7/8）只读诊断：配置/时间窗/矿工档位/协议与未实现范围，不读写角色数据。
        app.MapGet("/api/dimension-lode/status", () => Results.Json(DimensionLodeHelper.Status(gameConfig)));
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
                if (LocalCodeVersionOverrides.TryGetValue(context.Request.Path.Value ?? "", out string? mappedCodePath))
                    context.Request.Path = mappedCodePath;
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
