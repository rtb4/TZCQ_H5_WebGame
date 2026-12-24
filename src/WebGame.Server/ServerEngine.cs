using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

namespace WebGame.Server;

/// <summary>在 WinForms 进程中管理资源、数据库、网络与保存生命周期。</summary>
public sealed class ServerEngine
{
    private readonly SemaphoreSlim lifecycleGate = new(1, 1);
    private GameRepository? repository;
    private NetworkEngine? network;
    private WebApplication? host;
    private WebServiceEngine? web;
    private CancellationTokenSource? saveCancellation;
    private Task saveLoop = Task.CompletedTask;
    private bool showRecv, showSend;
    public ServerSettings? Settings { get; private set; }
    public bool IsRunning { get; private set; }
    public bool NeedsStop => IsRunning || network != null || host != null || repository != null;
    public int OnlineCount => network?.OnlineCount ?? 0;
    public bool ShowRecv
    {
        get => showRecv;
        set { showRecv = value; if (network != null) network.ShowRecv = value; }
    }
    public bool ShowSend
    {
        get => showSend;
        set { showSend = value; if (network != null) network.ShowSend = value; }
    }

    /// <summary>在停服状态后台重新生成资源表，与启停及关窗共享生命周期门。</summary>
    /// <returns>资源条数、生成耗时与文件路径，不打开数据库或启动监听。</returns>
    public async Task<string> RebuildResourceTableAsync()
    {
        await lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (NeedsStop)
                throw new InvalidOperationException("请先停止服务并完成组件回收，再重新生成资源表。");
            UIMessage.SendUIState("label_ResourceState", "资源表：正在生成");
            string summary = await Task.Run(async () =>
            {
                ServerSettings settings = ServerSettings.Load();
                StaticResourceHelper resources = new(settings);
                string result = await resources.RebuildResourceTableAsync();
                UIMessage.SendUIState("label_ResourceState", $"资源表：{resources.Count:N0} 条");
                return result;
            }).ConfigureAwait(false);
            return summary;
        }
        catch
        {
            UIMessage.SendUIState("label_ResourceState", "资源表：生成失败");
            throw;
        }
        finally
        {
            lifecycleGate.Release();
        }
    }

    /// <summary>读取配置并启动各模块；任何中途失败均逆序回收。</summary>
    /// <returns>宿主开始监听、统一存档循环建立且窗口状态更新后完成的任务。</returns>
    public async Task StartAsync()
    {
        await lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (NeedsStop)
                throw new InvalidOperationException("服务尚未完全停止，不能重复启动。");
            UIMessage.SendUIState("label_ServiceState", "正在启动");
            // 配置读取、文件哈希和数据库初始化放在后台，避免阻塞窗体消息循环。
            await Task.Run(async () =>
            {
                Settings = ServerSettings.Load();
                StaticResourceHelper resources = new(Settings);
                await resources.LoadAsync();
                GameConfig config = new(Settings);
                config.Load();
                config.LogEquipSetSelfCheck();
                // 猎魔图鉴目录提前解析一次，启动日志即可看到各来源条目数与领主BOSS阶数覆盖。
                AtlasDropHelper.WarmUp(config);
                string taskReport = Path.Combine(AppContext.BaseDirectory, "Data", "task-coverage-report.json");
                // 三份覆盖报告只在首次启动或显式强制时写入，缩短开服等待。
                if (GameConfig.ShouldWriteCoverageReport(taskReport))
                    TaskHelper.WriteCoverageReport(config, taskReport);
                UIMessage.SendUIState("label_ResourceState", $"资源 {resources.Count:N0} 条");
                repository = new GameRepository(Settings, config);
                repository.Initialize();
                UIMessage.SendUIState("label_DatabaseState", "数据库已连接");
                LoginTicketHelper tickets = new(Settings.ServerId);
                network = new NetworkEngine(Settings, repository, config, tickets)
                    { ShowRecv = showRecv, ShowSend = showSend };
                network.OnlineCountChanged += count => UIMessage.SendUIState("label_OnlineCount", $"在线 {count}");
                web = new WebServiceEngine(Settings, repository, resources, network, tickets, config);
                WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
                {
                    Args = [], ContentRootPath = AppContext.BaseDirectory
                });
                // ASP.NET 诊断不向控制台输出 URL 参数，业务通过统一 UIMessage 记录。
                builder.Logging.ClearProviders();
                builder.WebHost.UseUrls(Settings.ListenUrl);
                builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 4096);
                host = builder.Build();
                web.Configure(host);
                // 天罚殿面板的层BOSS头像与「极品掉落」图标首次请求时才补下载会卡住近十秒，
                // 客户端等不到就留空框；开服后在后台预取，玩家打开面板时资源已在本机。
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await resources.PrefetchAsync(
                            SmiteTempleHelper.ResourceWarmupPaths(config)
                                .Concat(LeichijindiHelper.ResourceWarmupPaths(config))
                                .Concat(MainlandMapResourceWarmup.ResourceWarmupPaths(config)),
                            CancellationToken.None)
                            .ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        UIMessage.SendLogger($"资源预取异常：{ex.GetType().Name} {ex.Message}");
                    }
                });
            }).ConfigureAwait(false);
            // 先恢复公共边界及离线池，再开放监听，首条请求不得读到未恢复的玩法状态。
            await network!.StartBackgroundAsync().ConfigureAwait(false);
            await host!.StartAsync().ConfigureAwait(false);
            saveCancellation = new CancellationTokenSource();
            saveLoop = SaveLoopAsync(network!, TimeSpan.FromSeconds(Settings!.SaveIntervalSeconds),
                saveCancellation.Token);
            IsRunning = true;
            UIMessage.SendUIState("label_ServiceState", "运行中");
            UIMessage.SendUIMsg($"服务已启动：{Settings!.BaseUrl}");
            // 监听 0.0.0.0 时同网段的其它设备用本机内网地址访问，这里把可用地址直接打出来，
            // 免得每次去查 ipconfig；地址只用于本机日志，不写入任何客户端下发字段。
            if (Settings.ListenIP is "0.0.0.0" or "::")
            {
                string[] lanAddresses = [.. NetworkInterface.GetAllNetworkInterfaces()
                    .Where(nic => nic.OperationalStatus == OperationalStatus.Up &&
                        nic.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                    .SelectMany(nic => nic.GetIPProperties().UnicastAddresses)
                    .Where(address => address.Address.AddressFamily == AddressFamily.InterNetwork &&
                        !IPAddress.IsLoopback(address.Address))
                    .Select(address => address.Address.ToString())
                    .Distinct()];
                if (lanAddresses.Length > 0)
                    UIMessage.SendUIMsg("局域网访问：" + string.Join("、",
                        lanAddresses.Select(ip => $"http://{ip}:{Settings.Port}")) + "（同网段设备直接打开）");
            }
        }
        catch (Exception startError)
        {
            // 启动期间尚未接受有效角色，仍按完整关闭顺序等待网络任务。
            try
            {
                await CleanupAsync().ConfigureAwait(false);
            }
            catch (Exception cleanupError)
            {
                UIMessage.SendUIState("label_ServiceState", "启动失败，回收未完成，请停止重试");
                throw new AggregateException("启动失败且组件尚未完全回收。", startError, cleanupError);
            }
            UIMessage.SendUIState("label_ServiceState", "启动失败");
            throw;
        }
        finally
        {
            lifecycleGate.Release();
        }
    }

    /// <summary>停止新业务，等待计时任务与最终保存，再关闭监听和连接池。</summary>
    /// <remarks>保存失败时保留引擎和数据库，允许再次点击停止重试。</remarks>
    public async Task StopAsync()
    {
        await lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!NeedsStop)
                return;
            UIMessage.SendUIState("label_ServiceState", "正在停止");
            await CleanupAsync().ConfigureAwait(false);
            UIMessage.SendUIState("label_ServiceState", "已停止");
            UIMessage.SendUIState("label_DatabaseState", "数据库未连接");
            UIMessage.SendUIState("label_OnlineCount", "在线 0");
            UIMessage.SendUIMsg("服务已停止，角色保存和网络关闭已完成。");
        }
        catch
        {
            UIMessage.SendUIState("label_ServiceState", "停止失败，请重试");
            throw;
        }
        finally
        {
            lifecycleGate.Release();
        }
    }

    /// <summary>串行执行手动存档，等待所有结果后更新窗口状态。</summary>
    public async Task SaveAllAsync()
    {
        await lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!IsRunning || network == null)
                throw new InvalidOperationException("服务尚未运行。");
            await network.SaveAllAsync().ConfigureAwait(false);
            UIMessage.SendUIState("label_CacheSaveTime", "保存于 " + DateTime.Now.ToString("HH:mm:ss"));
            UIMessage.SendUIMsg("角色存档完成。");
        }
        finally
        {
            lifecycleGate.Release();
        }
    }

    /// <summary>以统一周期调度分批存档；每轮完成再等待，慢数据库不会堆积保存回调。</summary>
    /// <param name="currentNetwork">本次启动绑定的网络引擎，停止后不再替换引用。</param>
    /// <param name="interval">config.ini配置的保存间隔。</param>
    /// <param name="cancellationToken">停服取消信号；仍须等在途批次登记保存结果。</param>
    /// <returns>取消且本轮存档退出后的任务。</returns>
    private static async Task SaveLoopAsync(NetworkEngine currentNetwork, TimeSpan interval,
        CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                await Task.Delay(interval, cancellationToken).ConfigureAwait(false);
                var watch = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    await currentNetwork.SaveAllAsync(cancellationToken).ConfigureAwait(false);
                    UIMessage.SendUIState("label_CacheSaveTime",
                        $"保存于 {DateTime.Now:HH:mm:ss}，耗时 {watch.Elapsed.TotalSeconds:F1}s");
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // 在线、离线及冻结状态均保留在缓存，下一轮走同一保存和确认入口。
                    UIMessage.SendUIState("label_CacheSaveTime", "周期保存失败，等待重试");
                    UIMessage.SendUIMsg($"周期存档失败，待保存状态已保留：{ex.Message}");
                    UIMessage.SendLogger(ex.ToString());
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    /// <summary>取得供管理工具显示的在线角色快照。</summary>
    /// <returns>在线角色数组。</returns>
    public RoleInfo[] GetOnlineRoles() => network?.GetOnlineRoles() ?? [];

    /// <summary>与启停共享生命周期门，复用正常奖励事务给在线角色发物。</summary>
    /// <param name="actorId">目标角色。</param><param name="itemId">物品编号。</param>
    /// <param name="count">数量。</param><param name="requestId">稳定操作号。</param>
    /// <returns>发物提交完成。</returns>
    public async Task GrantItemAsync(long actorId, int itemId, int count, Guid requestId)
    {
        await lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!IsRunning || network is null)
                throw new InvalidOperationException("服务尚未运行。");
            await network.GrantItemAsync(actorId, itemId, count, requestId).ConfigureAwait(false);
        }
        finally { lifecycleGate.Release(); }
    }

    /// <summary>与启停共享生命周期门，复用正常奖励事务给在线角色发货币。</summary>
    /// <param name="actorId">目标角色。</param><param name="currencyId">MoneyConfig货币编号。</param>
    /// <param name="count">数量。</param><param name="requestId">稳定操作号。</param>
    /// <returns>货币发放提交完成。</returns>
    public async Task GrantCurrencyAsync(long actorId, int currencyId, int count, Guid requestId)
    {
        await lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!IsRunning || network is null)
                throw new InvalidOperationException("服务尚未运行。");
            await network.GrantCurrencyAsync(actorId, currencyId, count, requestId).ConfigureAwait(false);
        }
        finally { lifecycleGate.Release(); }
    }

    /// <summary>向单角色或全服发送系统消息，停服会等待本次管理操作结束。</summary>
    /// <param name="actorId">个人角色标识；零为全服。</param><param name="text">纯文本。</param>
    /// <returns>通知发送完成。</returns>
    public async Task SendAdminNoticeAsync(long actorId, string text)
    {
        await lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!IsRunning || network is null)
                throw new InvalidOperationException("服务尚未运行。");
            await network.SendAdminNoticeAsync(actorId, text).ConfigureAwait(false);
        }
        finally { lifecycleGate.Release(); }
    }

    /// <summary>停止任务并逆序释放；任何存档失败中止后续数据库释放。</summary>
    /// <returns>所有实例任务结束、角色最终保存及宿主和数据库释放后完成的任务。</returns>
    private async Task CleanupAsync()
    {
        if (web != null)
            await web.BeginStopAsync().ConfigureAwait(false);
        // 先取消统一存档并等待本批数据库操作落定，再让网络执行最终保存和释放连接。
        if (saveCancellation != null)
        {
            saveCancellation.Cancel();
            await saveLoop.ConfigureAwait(false);
            saveCancellation.Dispose();
            saveCancellation = null;
            saveLoop = Task.CompletedTask;
        }
        if (network != null)
        {
            await network.StopAsync().ConfigureAwait(false);
            network = null;
        }
        if (host != null)
        {
            await host.StopAsync().ConfigureAwait(false);
            await host.DisposeAsync().ConfigureAwait(false);
            host = null;
        }
        // HTTP 在途数据库请求也已随宿主停止完成，连接池才能安全释放。
        repository?.Dispose();
        repository = null;
        web?.Dispose();
        web = null;
        IsRunning = false;
        UIMessage.FlushAllLogs();
    }
}
