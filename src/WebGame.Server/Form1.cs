using System.Diagnostics;

namespace WebGame.Server;

/// <summary>
/// 沿用 JYServer 控件与函数命名的单进程管理窗口。
/// </summary>
public partial class Form1 : Form
{
    private readonly ServerEngine serverEngine = new();
    private readonly SemaphoreSlim operationGate = new(1, 1);
    private bool isBusy;
    private bool isClosing;
    private bool allowClose;
    private int msgLine;

    /// <summary>
    /// 获取当前窗口；未创建和已释放时不可用于同步操作。
    /// </summary>
    public static Form1? Instance { get; private set; }

    /// <summary>
    /// 初始化管理控件和状态刷新，不连接数据库或自动开服。
    /// </summary>
    public Form1()
    {
        // 先创建句柄所属控件，再向日志桥接公开窗口实例。
        InitializeComponent();
        Instance = this;
        RefreshControls();
    }

    /// <summary>
    /// 窗口首次显示时记录启动说明，保证日志能在有效句柄上显示。
    /// </summary>
    /// <param name="sender">窗口事件来源。</param>
    /// <param name="e">显示事件参数。</param>
    private void Form1_Shown(object? sender, EventArgs e)
    {
        AddMsg("WebGame GameServer 1.0");
        AddMsg($"配置文件：{Path.Combine(AppContext.BaseDirectory, "config.ini")}");
        timer_State.Start();
        // 本地无人值守部署入口：设置 WEBGAME_AUTOSTART=1 后显示窗口即自动生成资源表并启动服务。
        if (Environment.GetEnvironmentVariable("WEBGAME_AUTOSTART") == "1")
        {
            BeginInvoke(new Action(async () =>
            {
                await RunOperationAsync(async () =>
                {
                    if (serverEngine.NeedsStop)
                    {
                        return;
                    }
                    if (!File.Exists(StaticResourceHelper.ResourceTablePath))
                    {
                        AddMsg(await serverEngine.RebuildResourceTableAsync());
                    }
                    await serverEngine.StartAsync();
                }, "自动启动服务");
            }));
        }
    }

    /// <summary>
    /// 输出主窗口和主文件日志，可从任意线程调用。
    /// </summary>
    /// <param name="text">待输出的消息。</param>
    public void AddMsg(string text)
    {
        UIMessage.SendUIMsg(text);
    }

    /// <summary>
    /// 接续窗口上一条输出并记录不带时间前缀的日志。
    /// </summary>
    /// <param name="text">接续文字。</param>
    public void AddMsgLast(string text)
    {
        UIMessage.SendUIMsg(text, true);
    }

    /// <summary>
    /// 只写主文件日志，不更新窗口。
    /// </summary>
    /// <param name="text">日志文字。</param>
    public void AddLogger(string text)
    {
        UIMessage.SendLogger(text);
    }

    /// <summary>
    /// 保留旧项目按名称更新标签的入口，可从任意线程调用。
    /// </summary>
    /// <param name="labelName">状态标签名称。</param>
    /// <param name="text">新状态文字。</param>
    public void AddState(string labelName, string text)
    {
        UIMessage.SendUIState(labelName, text);
    }

    /// <summary>
    /// 保留旧项目的窗口标题更新入口。
    /// </summary>
    /// <param name="title">新标题。</param>
    public void SetWindowTitle(string title)
    {
        UIMessage.SendWindowTitle(title);
    }

    /// <summary>
    /// 在窗口线程追加显示文字；文件日志已经由 UIMessage 独立排队。
    /// </summary>
    /// <param name="text">待显示文字。</param>
    /// <param name="addLast">是否接续上一条文字。</param>
    internal void AppendMessage(string text, bool addLast)
    {
        // 沿用旧服的窗口行数限制，清屏不删除已经保存的文件日志。
        if (msgLine >= 200)
        {
            textBox_Msg.Clear();
            msgLine = 0;
        }
        if (addLast)
        {
            // 仅修改窗口末尾换行，不跨线程读取控件内容。
            if (textBox_Msg.Text.EndsWith(Environment.NewLine, StringComparison.Ordinal))
            {
                textBox_Msg.Select(textBox_Msg.TextLength - Environment.NewLine.Length, Environment.NewLine.Length);
                textBox_Msg.SelectedText = string.Empty;
            }
            textBox_Msg.AppendText(text + Environment.NewLine);
        }
        else
        {
            textBox_Msg.AppendText($"[{DateTime.Now:dd-HH:mm:ss}] {text}{Environment.NewLine}");
            msgLine++;
        }
    }

    /// <summary>
    /// 在窗口线程修改已存在的标签，未知控件名称不影响业务。
    /// </summary>
    /// <param name="labelName">目标标签名称。</param>
    /// <param name="text">显示文字。</param>
    internal void UpdateState(string labelName, string text)
    {
        // 只允许修改 Label，不能用日志接口访问任意控件属性。
        foreach (Control control in Controls.Find(labelName, true))
        {
            if (control is Label label)
            {
                label.Text = text;
            }
        }
    }

    /// <summary>
    /// 依照运行状态及未回收组件启动或停止服务。
    /// </summary>
    /// <param name="sender">服务按钮。</param>
    /// <param name="e">点击事件参数。</param>
    private async void button_StartService_Click(object? sender, EventArgs e)
    {
        // 启动失败仍有残留组件时，按钮先执行停止，允许用户重试回收。
        await RunOperationAsync(
            () => serverEngine.NeedsStop ? serverEngine.StopAsync() : serverEngine.StartAsync(),
            "启动或停止服务");
    }

    /// <summary>
    /// 手动保存在线角色，由服务内部处理保存互斥及失败重试状态。
    /// </summary>
    /// <param name="sender">保存按钮。</param>
    /// <param name="e">点击事件参数。</param>
    private async void button_SaveRoleCache_Click(object? sender, EventArgs e)
    {
        await RunOperationAsync(serverEngine.SaveAllAsync, "保存角色");
    }

    /// <summary>
    /// 服务完全停止后重新生成资源表，并在窗口仍可交互时显示结果摘要。
    /// </summary>
    /// <param name="sender">重新生成资源表按钮。</param>
    /// <param name="e">点击事件参数。</param>
    private async void button_RebuildResourceTable_Click(object? sender, EventArgs e)
    {
        await RunOperationAsync(async () =>
        {
            // 进入操作门后再次确认组件已回收，避免使用运行中的资源快照。
            if (serverEngine.NeedsStop)
            {
                throw new InvalidOperationException("请先完全停止服务，再重新生成资源表。");
            }
            string summary = await serverEngine.RebuildResourceTableAsync();
            AddMsg(summary);
            // 关闭事件会等待本次操作；不让完成提示弹窗阻碍用户关窗。
            if (!isClosing)
            {
                MessageBox.Show(this, summary, "资源表生成完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }, "重新生成资源表");
    }

    /// <summary>
    /// 串行执行管理操作，防止启动、停止、保存与关闭窗体互相穿插。
    /// </summary>
    /// <param name="operation">已经返回 Task 的服务操作。</param>
    /// <param name="name">用于错误提示的操作名称。</param>
    /// <returns>当前操作及窗口状态恢复完成的任务。</returns>
    private async Task RunOperationAsync(Func<Task> operation, string name)
    {
        // 重复点击不排队，关闭事件则等待正在执行的操作正常结束。
        if (isClosing || !await operationGate.WaitAsync(0))
        {
            return;
        }
        isBusy = true;
        RefreshControls();
        try
        {
            await operation();
        }
        catch (Exception ex)
        {
            // 服务层已经处理部分启动回收，这里只报告结果并允许下一次操作。
            AddMsg($"{name}失败：{ex.Message}");
            AddLogger(ex.ToString());
            MessageBox.Show(this, ex.Message, name + "失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            isBusy = false;
            operationGate.Release();
            RefreshControls();
        }
    }

    /// <summary>
    /// 使用系统默认浏览器打开本地游戏入口。
    /// </summary>
    /// <param name="sender">打开游戏按钮。</param>
    /// <param name="e">点击事件参数。</param>
    private void button_OpenGame_Click(object? sender, EventArgs e)
    {
        // 只有监听成功后才允许打开入口，避免浏览器进入无服务页面。
        if (!serverEngine.IsRunning || serverEngine.Settings is null)
        {
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(serverEngine.Settings.BaseUrl.ToString())
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            AddMsg($"打开游戏失败：{ex.Message}");
            MessageBox.Show(this, ex.Message, "打开游戏失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>
    /// 清空窗口显示，不删除磁盘日志。
    /// </summary>
    /// <param name="sender">清屏按钮。</param>
    /// <param name="e">点击事件参数。</param>
    private void button_ClearMsg_Click(object? sender, EventArgs e)
    {
        textBox_Msg.Clear();
        msgLine = 0;
    }

    /// <summary>在独立管理窗体中选择在线角色、发物和通知。</summary>
    /// <param name="sender">角色工具按钮。</param><param name="e">点击参数。</param>
    private void button_RoleTools_Click(object? sender, EventArgs e)
    {
        if (!serverEngine.IsRunning || isBusy || isClosing) return;
        using var tools = new FormRoleTools(serverEngine);
        tools.ShowDialog(this);
    }

    /// <summary>
    /// 将通信诊断开关传递给服务，不记录原始认证载荷。
    /// </summary>
    /// <param name="sender">收发诊断复选框。</param>
    /// <param name="e">状态变更参数。</param>
    private void ShowPacket_CheckedChanged(object? sender, EventArgs e)
    {
        serverEngine.ShowRecv = ShowRecv.Checked;
        serverEngine.ShowSend = ShowSend.Checked;
    }

    /// <summary>
    /// 定时更新在线数量和按钮可用性，不启动任何游戏逻辑。
    /// </summary>
    /// <param name="sender">窗口状态计时器。</param>
    /// <param name="e">计时事件参数。</param>
    private void timer_State_Tick(object? sender, EventArgs e)
    {
        RefreshControls();
    }

    /// <summary>
    /// 按真实服务状态更新按钮；详细启动阶段标签由 ServerEngine 推送。
    /// </summary>
    private void RefreshControls()
    {
        // 窗体关闭和管理操作期间禁用命令，避免制造重复生命周期操作。
        bool available = !isBusy && !isClosing;
        // 开服创建网络实例时固定诊断状态，避免后台初始化覆盖刚切换的值。
        ShowRecv.Enabled = available;
        ShowSend.Enabled = available;
        button_StartService.Enabled = available;
        button_StartService.Text = serverEngine.NeedsStop ? "停止服务" : "启动服务";
        button_SaveRoleCache.Enabled = available && serverEngine.IsRunning;
        button_OpenGame.Enabled = available && serverEngine.IsRunning;
        button_RoleTools.Enabled = available && serverEngine.IsRunning;
        // 只有完全停服才能替换资源表，启动失败留下组件时也须先停止。
        button_RebuildResourceTable.Enabled = available && !serverEngine.NeedsStop;
        label_OnlineCount.Text = $"在线角色：{serverEngine.OnlineCount}";
        label_GameUrl.Text = serverEngine.Settings is null
            ? "本地入口：尚未启动"
            : $"本地入口：{serverEngine.Settings.BaseUrl}";
    }

    /// <summary>
    /// 等待服务安全停止并保存日志；失败时保留窗口，允许修复后重试。
    /// </summary>
    /// <param name="sender">当前窗口。</param>
    /// <param name="e">可取消的关闭事件。</param>
    private async void Form1_FormClosing(object? sender, FormClosingEventArgs e)
    {
        // 仅安全停止及日志落盘都成功后放行最终关闭。
        if (allowClose)
        {
            return;
        }
        e.Cancel = true;
        if (isClosing)
        {
            return;
        }
        isClosing = true;
        RefreshControls();
        await operationGate.WaitAsync();
        bool shouldClose = false;
        try
        {
            await serverEngine.StopAsync();
            AddMsg("服务已停止，正在保存日志。");
            UIMessage.FlushAllLogs();
            UIMessage.DisposeLogs();
            timer_State.Stop();
            allowClose = true;
            shouldClose = true;
        }
        catch (Exception ex)
        {
            // 不强行退出进程，未保存状态和日志可以在原窗口中再次尝试。
            isClosing = false;
            AddMsg($"关闭未完成：{ex.Message}");
            MessageBox.Show(this, ex.Message, "关闭未完成", MessageBoxButtons.OK, MessageBoxIcon.Error);
            RefreshControls();
        }
        finally
        {
            operationGate.Release();
        }

        // 先释放操作门，再同步触发最终 FormClosing 和控件释放。
        if (shouldClose)
        {
            Close();
        }
    }
}
