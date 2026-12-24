using System.Diagnostics;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WebGame.Collector;

/// <summary>提供可正常登录游戏的多标签浏览器，以及本地采集控制。</summary>
internal sealed class MainForm : Form
{
    private readonly string _profileDirectory;
    private readonly string _initialUrl;
    private readonly string _manifestPath;
    private readonly CaptureStore _store;
    private readonly ResourceCache _cache;
    private readonly BatchDownloader _downloader;
    private readonly TabControl _tabControl = new() { Dock = DockStyle.Fill };
    private readonly Dictionary<TabPage, BrowserTab> _tabs = new();
    private readonly HashSet<Task> _uiOperations = new();
    private readonly ToolStrip _navigation = new() { GripStyle = ToolStripGripStyle.Hidden };
    private readonly ToolStripTextBox _address = new() { AutoSize = false, Width = 480 };
    private readonly ToolStripButton _pause = new("暂停采集");
    private readonly ToolStripButton _localFirst = new("本地优先") { CheckOnClick = true, Checked = true };
    private readonly ToolStripButton _manifestButton = new("统计清单") { ToolTipText = "统计资源清单" };
    private readonly ToolStripButton _download = IconButton("\uE896", "批量下载资源");
    private readonly ToolStripButton _stopDownload = IconButton("\uE71A", "停止批量下载");
    private readonly TextBox _marker = new() { PlaceholderText = "操作备注", Width = 300 };
    // 默认关闭协议详细日志，避免用户长时间采集产生超大 network/websocket 文件。
    private readonly CheckBox _protocolRecording = new()
    {
        Text = "记录 Network / WebSocket（分析时开启）", AutoSize = true, Checked = false,
        Margin = new Padding(12, 3, 3, 3)
    };
    private readonly CheckBox _resourceRecording = new()
    {
        Text = "记录 Resources", AutoSize = true, Checked = true,
        Margin = new Padding(12, 3, 3, 3)
    };
    private readonly TextBox _log = new()
    {
        Dock = DockStyle.Bottom, Height = 95, Multiline = true,
        ReadOnly = true, ScrollBars = ScrollBars.Vertical
    };
    private readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripStatusLabel _downloadStatus = new();
    private readonly ToolStripProgressBar _downloadProgress = new() { Width = 110, Visible = false };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 500 };
    private readonly CancellationTokenSource _manifestCancellation = new();
    private CoreWebView2Environment? _environment;
    private int _nextTabId;
    private bool _closing;
    private bool _allowClose;
    private bool _manifestRunning;
    private CancellationTokenSource? _downloadCancellation;

    private BrowserTab? CurrentTab => _tabControl.SelectedTab is TabPage page
        ? _tabs.GetValueOrDefault(page) : null;

    /// <summary>建立窗口和采集目录，浏览器初始化完成后才进行首次导航。</summary>
    /// <param name="outputDirectory">共享资源和本次会话的保存根目录。</param>
    /// <param name="profileDirectory">独立浏览器资料目录。</param>
    /// <param name="initialUrl">初始化后首次打开的页面地址。</param>
    /// <param name="manifestPath">手动统计及批量下载的默认清单路径。</param>
    public MainForm(string outputDirectory, string profileDirectory, string initialUrl, string manifestPath)
    {
        _profileDirectory = profileDirectory;
        _initialUrl = initialUrl;
        _manifestPath = manifestPath;
        _cache = new ResourceCache(outputDirectory, message => _store!.Messages.Enqueue(message));
        _store = new CaptureStore(outputDirectory, initialUrl, _cache);
        _downloader = new BatchDownloader(_cache, message => _store.Messages.Enqueue(message));
        Text = "页游资源采集器";
        Font = new Font("Microsoft YaHei UI", 9F);
        Width = 1440;
        Height = 960;
        MinimumSize = new Size(1000, 650);
        StartPosition = FormStartPosition.CenterScreen;
        BuildToolbar();

        FlowLayoutPanel markers = new()
        {
            Dock = DockStyle.Top, Height = 38, Padding = new Padding(6, 5, 6, 2), WrapContents = false
        };
        Button markButton = new() { Text = "记录操作", AutoSize = true };
        markButton.Click += (_, _) => AddMarker();
        _marker.KeyDown += (_, args) =>
        {
            if (args.KeyCode == Keys.Enter)
            {
                args.SuppressKeyPress = true;
                AddMarker();
            }
        };
        markers.Controls.Add(_marker);
        markers.Controls.Add(markButton);
        // 协议详细日志与资源详细日志分别切换；资源正文和共享索引仍照常采集。
        _protocolRecording.CheckedChanged += (_, _) =>
        {
            if (!_closing)
                _store.SetProtocolRecording(_protocolRecording.Checked);
        };
        markers.Controls.Add(_protocolRecording);
        // 资源正文仍会保存；这里只控制 resources.jsonl 的详细记录。
        _resourceRecording.CheckedChanged += (_, _) =>
        {
            if (!_closing)
                _store.SetResourceRecording(_resourceRecording.Checked);
        };
        markers.Controls.Add(_resourceRecording);

        StatusStrip statusStrip = new();
        statusStrip.Items.Add(_status);
        statusStrip.Items.Add(_downloadStatus);
        statusStrip.Items.Add(_downloadProgress);
        Controls.Add(_tabControl);
        Controls.Add(_log);
        Controls.Add(markers);
        Controls.Add(_navigation);
        Controls.Add(statusStrip);
        CollectorTheme.Apply(this);
        _tabControl.SelectedIndexChanged += (_, _) => UpdateAddress();
        _timer.Tick += (_, _) => RefreshStatus();
        _timer.Start();
        Shown += OnShown;
        FormClosing += OnFormClosing;
        FormClosed += (_, _) =>
        {
            _timer.Dispose();
            _manifestCancellation.Dispose();
        };
    }

    /// <summary>创建地址栏与常用浏览器命令，工具图标附带明确提示。</summary>
    private void BuildToolbar()
    {
        ToolStripButton back = IconButton("\uE72B", "后退");
        ToolStripButton forward = IconButton("\uE72A", "前进");
        ToolStripButton reload = IconButton("\uE72C", "刷新");
        ToolStripButton open = IconButton("\uE8A7", "打开地址");
        ToolStripButton addTab = IconButton("\uE710", "新建标签");
        ToolStripButton closeTab = IconButton("\uE711", "关闭当前标签");
        ToolStripButton devTools = IconButton("\uE943", "开发者工具");
        ToolStripButton folder = IconButton("\uE8B7", "打开本次采集目录");
        back.Click += (_, _) => { if (CurrentTab?.View.CoreWebView2?.CanGoBack == true) CurrentTab.View.GoBack(); };
        forward.Click += (_, _) => { if (CurrentTab?.View.CoreWebView2?.CanGoForward == true) CurrentTab.View.GoForward(); };
        reload.Click += (_, _) => CurrentTab?.View.CoreWebView2?.Reload();
        open.Click += async (_, _) => await RunUiAsync(NavigateAsync);
        addTab.Click += async (_, _) => await RunUiAsync(async () => { await CreateTabAsync(null); });
        closeTab.Click += async (_, _) => await RunUiAsync(CloseCurrentTabAsync);
        devTools.Click += (_, _) => CurrentTab?.View.CoreWebView2?.OpenDevToolsWindow();
        folder.Click += async (_, _) => await RunUiAsync(() =>
        {
            Process.Start(new ProcessStartInfo(_store.SessionDirectory) { UseShellExecute = true });
            return Task.CompletedTask;
        });
        _pause.Click += (_, _) =>
        {
            _store.SetRecording(!_store.Recording);
            RefreshStatus();
        };
        _localFirst.ToolTipText = "优先使用本地完整静态资源；关闭后可从线上重新获取同地址资源";
        _localFirst.CheckedChanged += (_, _) => _cache.PreferLocal = _localFirst.Checked;
        _manifestButton.Click += async (_, _) => await RunUiAsync(GenerateManifestAsync);
        _download.Click += async (_, _) => await RunUiAsync(StartDownloadAsync);
        _stopDownload.Enabled = false;
        _stopDownload.Click += (_, _) => _downloadCancellation?.Cancel();
        _address.KeyDown += async (_, args) =>
        {
            if (args.KeyCode == Keys.Enter)
            {
                args.SuppressKeyPress = true;
                await RunUiAsync(NavigateAsync);
            }
        };
        _navigation.Items.AddRange(
        [
            back, forward, reload, new ToolStripSeparator(), _address, open,
            addTab, closeTab, new ToolStripSeparator(), _pause, _localFirst,
            _manifestButton, _download, _stopDownload, devTools, folder
        ]);
        _navigation.Dock = DockStyle.Top;
        _navigation.Enabled = false;
    }

    /// <summary>用系统工具字体显示图标，避免额外引入图标依赖。</summary>
    private static ToolStripButton IconButton(string glyph, string tooltip)
    {
        return new ToolStripButton(glyph)
        {
            Font = new Font("Segoe MDL2 Assets", 11F),
            DisplayStyle = ToolStripItemDisplayStyle.Text,
            ToolTipText = tooltip, AccessibleName = tooltip
        };
    }

    /// <summary>载入缓存并使用独立资料目录初始化浏览器，清单统计由按钮触发。</summary>
    /// <param name="sender">已显示的采集窗口。</param>
    /// <param name="args">窗口显示事件参数。</param>
    private async void OnShown(object? sender, EventArgs args)
    {
        await RunUiAsync(async () =>
        {
            await _cache.InitializeAsync(manifestPath: _manifestPath);
            if (_closing)
                return;
            Directory.CreateDirectory(_profileDirectory);
            // 支持通过环境变量追加 WebView2 浏览器参数（例如远程调试端口），未设置时保持默认行为。
            string extraBrowserArgs = Environment.GetEnvironmentVariable("WEBGAME_COLLECTOR_BROWSER_ARGS") ?? "";
            // 线上采集与后台比对强制静音，避免夜间自动操作发出声音。
            CoreWebView2EnvironmentOptions options = new(("--mute-audio " + extraBrowserArgs).Trim());
            _environment = await CoreWebView2Environment.CreateAsync(null, _profileDirectory, options);
            await CreateTabAsync(_initialUrl);
            if (!_closing)
                _navigation.Enabled = true;
        });
    }

    /// <summary>在设置导航地址前安装监听，所有弹出窗口也复用同一浏览器环境。</summary>
    private async Task<BrowserTab> CreateTabAsync(string? url)
    {
        if (_environment is null)
            throw new InvalidOperationException("浏览器尚未初始化，请确认已安装 Microsoft Edge WebView2 Runtime。");
        string tabId = (++_nextTabId).ToString();
        TabPage page = new("正在初始化");
        // 动态标签沿用窗口主题；这里只调整加载底色，不修改游戏网页的颜色或样式。
        CollectorTheme.Apply(page);
        WebView2 view = new()
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = SystemInformation.HighContrast ? SystemColors.Window : CollectorTheme.Background
        };
        BrowserTab tab = new(tabId, page, view);
        _tabs.Add(page, tab);
        page.Controls.Add(view);
        _tabControl.TabPages.Add(page);
        _tabControl.SelectedTab = page;
        try
        {
            await view.EnsureCoreWebView2Async(_environment);
            tab.Recorder = new NetworkRecorder(view.CoreWebView2, _store, tabId, _cache);
            await tab.Recorder.StartAsync();
            view.CoreWebView2.NewWindowRequested += OnNewWindowRequested;
            view.CoreWebView2.SourceChanged += (_, _) => UpdateAddress();
            view.CoreWebView2.DocumentTitleChanged += (_, _) =>
            {
                string title = view.CoreWebView2.DocumentTitle;
                page.Text = string.IsNullOrWhiteSpace(title) ? "新标签" : title[..Math.Min(title.Length, 24)];
            };
            view.CoreWebView2.ProcessFailed += (_, args) =>
                _store.Error("浏览器进程异常", args.ProcessFailedKind.ToString(), new { tabId });
            view.CoreWebView2.WindowCloseRequested += async (_, _) =>
                await RunUiAsync(() => CloseTabAsync(tab));
            page.Text = "新标签";
            if (url is not null)
                view.CoreWebView2.Navigate(NormalizeUrl(url));
            return tab;
        }
        catch
        {
            if (tab.Recorder is not null)
                await tab.Recorder.StopAsync();
            _tabs.Remove(page);
            _tabControl.TabPages.Remove(page);
            page.Dispose();
            throw;
        }
    }

    /// <summary>按需后台统计已知资源并更新清单，完成后在界面线程提示结果。</summary>
    /// <returns>索引刷新、清单更新和结果提示全部完成的任务；关窗取消时不弹窗。</returns>
    private async Task GenerateManifestAsync()
    {
        if (_closing || _manifestRunning || _downloadCancellation is not null)
            return;
        _manifestRunning = true;
        _manifestButton.Enabled = false;
        _manifestButton.Text = "统计中...";
        _download.Enabled = false;
        try
        {
            // 重新导入正在追加的索引，让本次游玩采到的地址也参与统计。
            string summary = await Task.Run(async () =>
            {
                // 用户主动统计时才扫描历史会话，启动阶段只读取共享缓存索引。
                await _cache.InitializeAsync(includeSessionHistory: true);
                _manifestCancellation.Token.ThrowIfCancellationRequested();
                ResourceManifest manifest = new(_cache, message => _store.Messages.Enqueue(message));
                return await manifest.GenerateAsync(_manifestPath, _manifestCancellation.Token);
            });
            if (!_closing)
                MessageBox.Show(this, summary, "资源清单统计完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (OperationCanceledException) when (_closing)
        {
            // 关闭流程等待当前任务退出，生成器保留旧清单且清理临时文件。
        }
        finally
        {
            _manifestRunning = false;
            _manifestButton.Text = "统计清单";
            _manifestButton.Enabled = !_closing;
            _download.Enabled = !_closing;
        }
    }

    /// <summary>选择合并资源索引并后台下载；再次启动任务时自动跳过已完成文件。</summary>
    /// <returns>下载及界面状态恢复完成的任务；统计清单时不启动下载。</returns>
    private async Task StartDownloadAsync()
    {
        if (_closing || _manifestRunning || _downloadCancellation is not null)
            return;
        using OpenFileDialog dialog = new()
        {
            Title = "选择资源下载索引",
            Filter = "资源索引 (*.jsonl)|*.jsonl",
            FileName = Path.GetFileName(_manifestPath),
            InitialDirectory = Path.GetDirectoryName(_manifestPath),
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        using CancellationTokenSource cancellation = new();
        _downloadCancellation = cancellation;
        _manifestButton.Enabled = false;
        _download.Enabled = false;
        _stopDownload.Enabled = true;
        _downloadProgress.Visible = true;
        string indexFile = dialog.FileName;
        try
        {
            // 下载、解析和哈希全部放在后台，不阻塞游戏界面。
            await Task.Run(() => _downloader.RunAsync(indexFile, cancellation.Token));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            _store.Messages.Enqueue($"批量下载已停止：新增 {_downloader.Saved:N0}，跳过 {_downloader.Skipped:N0}，失败 {_downloader.Failed:N0}。再次执行同一清单即可继续。");
        }
        finally
        {
            _downloadCancellation = null;
            _manifestButton.Enabled = !_closing;
            _download.Enabled = !_closing;
            _stopDownload.Enabled = false;
            _downloadProgress.Visible = false;
        }
    }

    /// <summary>把登录或游戏弹窗放进新标签，保留浏览器的 opener 和会话关系。</summary>
    private async void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs args)
    {
        CoreWebView2Deferral deferral = args.GetDeferral();
        args.Handled = true;
        try
        {
            await RunUiAsync(async () =>
            {
                BrowserTab tab = await CreateTabAsync(null);
                args.NewWindow = tab.View.CoreWebView2;
            });
        }
        finally
        {
            deferral.Complete();
        }
    }

    /// <summary>验证用户地址后打开页面，限制为普通 HTTP 和 HTTPS 站点。</summary>
    private async Task NavigateAsync()
    {
        string url = NormalizeUrl(_address.Text);
        BrowserTab tab = CurrentTab ?? await CreateTabAsync(null);
        if (tab.View.CoreWebView2 is null)
            throw new InvalidOperationException("当前标签仍在初始化，请稍后打开地址。");
        tab.View.CoreWebView2.Navigate(url);
    }

    /// <summary>补全普通域名的 HTTPS 前缀，并拒绝文件或脚本地址。</summary>
    private static string NormalizeUrl(string text)
    {
        string value = text.Trim();
        if (!value.Contains("://", StringComparison.Ordinal))
            value = "https://" + value;
        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrWhiteSpace(uri.Host))
            throw new ArgumentException("请输入有效的 HTTP 或 HTTPS 地址。");
        return uri.AbsoluteUri;
    }

    /// <summary>切换标签或页面跳转后同步地址，保留用户正在输入的内容。</summary>
    private void UpdateAddress()
    {
        if (!_closing && !_address.Focused)
            _address.Text = CurrentTab?.View.CoreWebView2?.Source ?? "";
    }

    /// <summary>为当前游戏操作添加时间标记。</summary>
    private void AddMarker()
    {
        string description = _marker.Text.Trim();
        if (_closing || description.Length == 0)
            return;
        _store.Mark(description, CurrentTab?.Id ?? "", CurrentTab?.View.CoreWebView2?.Source ?? "");
        _marker.Clear();
    }

    /// <summary>关闭选中的标签，初始化中的标签交由初始化任务完成处理。</summary>
    private Task CloseCurrentTabAsync()
    {
        return CurrentTab is BrowserTab tab && tab.Recorder is not null
            ? CloseTabAsync(tab) : Task.CompletedTask;
    }

    /// <summary>先结束正文保存，再释放浏览器控件。</summary>
    private async Task CloseTabAsync(BrowserTab tab)
    {
        if (tab.Closing || !_tabs.ContainsKey(tab.Page))
            return;
        tab.Closing = true;
        if (tab.Recorder is not null)
            await tab.Recorder.StopAsync();
        _tabs.Remove(tab.Page);
        _tabControl.TabPages.Remove(tab.Page);
        tab.Page.Dispose();
    }

    /// <summary>集中显示命令异常，并跟踪尚未完成的界面任务以便正常退出。</summary>
    private async Task RunUiAsync(Func<Task> operation)
    {
        if (_closing)
            return;
        Task task = ObserveUiAsync(operation);
        _uiOperations.Add(task);
        try { await task; }
        finally { _uiOperations.Remove(task); }
    }

    /// <summary>将初始化和导航错误显示给用户，不让异步事件异常终止进程。</summary>
    private async Task ObserveUiAsync(Func<Task> operation)
    {
        try { await operation(); }
        catch (Exception exception)
        {
            _store.Error("界面操作失败", exception.Message);
            if (!_closing)
                MessageBox.Show(this, exception.Message, "操作失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>显示保存进度和错误，限制界面日志长度但不截断磁盘日志。</summary>
    private void RefreshStatus()
    {
        int pending = _tabs.Values.Sum(tab => tab.Recorder?.Pending ?? 0);
        string state = _store.FatalError is not null ? "记录不完整" : _store.Recording ? "采集中" : "已暂停";
        _status.Text = $"{state}   请求 {_store.Requests:N0}   已保存 {_store.Responses:N0}   " +
            $"{_store.Bytes / 1024d / 1024d:N1} MB   本地 {_cache.Hits:N0}   WebSocket {_store.Frames:N0}   " +
            $"失败 {_store.Failures:N0}   异常 {_store.Errors:N0}   待保存 {pending:N0}   丢失记录 {_store.Dropped:N0}";
        _downloadStatus.Text = _downloader.Total > 0
            ? $"下载 {_downloader.Completed:N0}/{_downloader.Total:N0}  失败 {_downloader.Failed:N0}" : "";
        _downloadProgress.Value = _downloader.Total > 0
            ? (int)Math.Clamp(_downloader.Completed * 100 / _downloader.Total, 0, 100) : 0;
        _pause.Text = _store.Recording ? "暂停采集" : "恢复采集";
        _pause.Enabled = _store.FatalError is null;
        while (_store.Messages.TryDequeue(out string? message))
            _log.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        if (_log.TextLength > 40000)
            _log.Text = _log.Text[^20000..];
    }

    /// <summary>拦截首次关闭，等待浏览器任务和日志落盘后再真正退出。</summary>
    /// <param name="sender">准备关闭的采集窗口。</param>
    /// <param name="args">异步清理完成前取消本次关闭。</param>
    private async void OnFormClosing(object? sender, FormClosingEventArgs args)
    {
        if (_allowClose)
            return;
        args.Cancel = true;
        if (_closing)
            return;
        _closing = true;
        _manifestCancellation.Cancel();
        _navigation.Enabled = false;
        _protocolRecording.Enabled = false;
        _resourceRecording.Enabled = false;
        _downloadCancellation?.Cancel();
        _timer.Stop();
        Text = "正在保存采集记录";
        try
        {
            await Task.WhenAll(_uiOperations.ToArray());
            foreach (BrowserTab tab in _tabs.Values.ToArray())
                await CloseTabAsync(tab);
            await _store.CompleteAsync();
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, $"{exception.Message}\n\n采集目录：{_store.SessionDirectory}",
                "采集结束时发生错误", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _allowClose = true;
            // 延后一轮消息循环关闭，兼容所有保存任务同步完成的情况，避免重入 FormClosing。
            BeginInvoke((Action)Close);
        }
    }

    /// <summary>保存一个标签的控件与网络监听生命周期。</summary>
    private sealed class BrowserTab
    {
        public string Id { get; }
        public TabPage Page { get; }
        public WebView2 View { get; }
        public NetworkRecorder? Recorder { get; set; }
        public bool Closing { get; set; }

        /// <summary>建立标签对象，监听器在 WebView2 初始化完成后赋值。</summary>
        public BrowserTab(string id, TabPage page, WebView2 view)
        {
            Id = id;
            Page = page;
            View = view;
        }
    }
}
