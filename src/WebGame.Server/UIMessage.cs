namespace WebGame.Server;

/// <summary>
/// 保留 JYServer 的输出函数，文件日志独立于窗体，UI 更新采用非阻塞投递。
/// </summary>
public static class UIMessage
{
    private static readonly Logger logger = new("Log");
    private static readonly Logger logger_chat = new("Chat");

    /// <summary>
    /// 输出主日志并更新窗口；窗体未创建或正在关闭时仍记录到文件队列。
    /// </summary>
    /// <param name="text">输出内容，不应包含密码、票据及完整认证载荷。</param>
    /// <param name="addLast">是否接续窗口上一条内容。</param>
    public static void SendUIMsg(string text, bool addLast = false)
    {
        // 文件输出不依赖 UI 投递成功，窗口处理缓慢不会阻塞业务线程。
        if (addLast)
        {
            logger.AddLoggerLast(text);
        }
        else
        {
            logger.AddLogger(text);
        }
        Post(form => form.AppendMessage(text, addLast));
    }

    /// <summary>
    /// 只输出主文件日志，不增加窗口日志行。
    /// </summary>
    /// <param name="text">日志内容。</param>
    public static void SendLogger(string text)
    {
        logger.AddLogger(text);
    }

    /// <summary>
    /// 保留独立聊天日志接口；第一阶段不实现聊天业务。
    /// </summary>
    /// <param name="text">聊天日志内容。</param>
    public static void SendChatMsg(string text)
    {
        logger_chat.AddLogger(text);
    }

    /// <summary>
    /// 按控件名称刷新状态标签。
    /// </summary>
    /// <param name="labelName">窗体中状态标签的名称。</param>
    /// <param name="text">标签文字。</param>
    public static void SendUIState(string labelName, string text)
    {
        Post(form => form.UpdateState(labelName, text));
    }

    /// <summary>
    /// 非阻塞更新窗口标题。
    /// </summary>
    /// <param name="text">新的标题文字。</param>
    public static void SendWindowTitle(string text)
    {
        Post(form => form.Text = text);
    }

    /// <summary>
    /// 在可用的窗口线程执行操作；只忽略窗口句柄关闭期间的投递竞争。
    /// </summary>
    /// <param name="action">只操作窗口状态的委托。</param>
    private static void Post(Action<Form1> action)
    {
        Form1? form = Form1.Instance;
        // 启动早期和最终关窗期间没有有效句柄，文件日志已经独立保存。
        if (form is null || form.IsDisposed || form.Disposing || !form.IsHandleCreated)
        {
            return;
        }
        try
        {
            // UI 线程直接执行；后台线程只排队，不使用 Invoke 同步等待。
            if (form.InvokeRequired)
            {
                form.BeginInvoke((Action)(() =>
                {
                    // 入队后窗体仍可能关闭，执行前再次检查生命周期。
                    if (!form.IsDisposed && !form.Disposing)
                    {
                        action(form);
                    }
                }));
            }
            else
            {
                action(form);
            }
        }
        catch (InvalidOperationException) when (form.IsDisposed || form.Disposing || !form.IsHandleCreated)
        {
            // 句柄在检查后被关闭属于正常退出竞争，不递归产生日志。
        }
    }

    /// <summary>
    /// 尝试刷新全部日志；失败保留记录并交给调用者显示和重试。
    /// </summary>
    /// <exception cref="AggregateException">一个或多个日志文件不能写入。</exception>
    public static void FlushAllLogs()
    {
        List<Exception> errors = new();
        // 单个文件故障不应阻止另一个队列尝试保存。
        foreach (Logger target in new[] { logger_chat, logger })
        {
            try
            {
                target.FlushAll();
            }
            catch (IOException ex)
            {
                errors.Add(ex);
            }
        }
        if (errors.Count > 0)
        {
            throw new AggregateException("部分日志未能保存，请检查 Log 目录的写入权限和磁盘空间。", errors);
        }
    }

    /// <summary>
    /// 最终关闭日志；普通停服不调用，以便同一窗口再次启动服务。
    /// </summary>
    /// <exception cref="IOException">日志写入失败，未释放的实例可再次尝试关闭。</exception>
    public static void DisposeLogs()
    {
        // 主日志最后释放，其他队列失败时仍能记录关窗失败。
        logger_chat.Dispose();
        logger.Dispose();
    }
}
