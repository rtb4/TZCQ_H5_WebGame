namespace WebGame.Server;

/// <summary>
/// WinForms 单进程服务端的应用入口。
/// </summary>
internal static class Program
{
    /// <summary>
    /// 初始化窗口和异常日志；服务由主窗口手动启动。
    /// </summary>
    [STAThread]
    private static void Main()
    {
        // 在创建主窗口之前设置 WinForms 环境与异常处理。
        ApplicationConfiguration.Initialize();
        // 单角色点一次操作会串起几十段异步差分下发；线程池默认下限太低时每段续接都要排队，
        // 实测表现为“点完等两三秒才扣材料加战力”，这里直接抬高下限消除续接排队。
        ThreadPool.GetMinThreads(out int minWorker, out int minIo);
        ThreadPool.SetMinThreads(Math.Max(minWorker, 64), Math.Max(minIo, 64));
        Application.ThreadException += Application_ThreadException;
        AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
        TaskScheduler.UnobservedTaskException += TaskScheduler_UnobservedTaskException;
        try
        {
            Application.Run(new Form1());
        }
        finally
        {
            // 正常关窗已经释放日志；入口兜底可安全重复调用。
            try
            {
                UIMessage.DisposeLogs();
            }
            catch (IOException ex)
            {
                MessageBox.Show(ex.Message, "日志保存失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    /// <summary>
    /// 记录窗口线程中未处理的异常。
    /// </summary>
    /// <param name="sender">异常事件来源。</param>
    /// <param name="e">异常信息。</param>
    private static void Application_ThreadException(object sender, ThreadExceptionEventArgs e)
    {
        UIMessage.SendUIMsg($"窗口异常：{e.Exception.Message}");
    }

    /// <summary>
    /// 在进程无法继续时尽力保存最后的诊断记录。
    /// </summary>
    /// <param name="sender">异常事件来源。</param>
    /// <param name="e">终止状态及异常对象。</param>
    private static void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        // 此处不等待窗口响应，只尝试文件日志，避免异常路径再次卡住。
        string message = e.ExceptionObject is Exception exception ? exception.Message : "未知异常";
        UIMessage.SendLogger($"进程未处理异常：{message}");
        try
        {
            UIMessage.FlushAllLogs();
        }
        catch (Exception flushError) when (flushError is IOException or AggregateException)
        {
            System.Diagnostics.Debug.WriteLine(flushError.Message);
        }
    }

    /// <summary>
    /// 记录未观察的后台任务异常，防止静默丢失诊断。
    /// </summary>
    /// <param name="sender">异常事件来源。</param>
    /// <param name="e">后台任务异常信息。</param>
    private static void TaskScheduler_UnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        UIMessage.SendUIMsg($"后台任务异常：{e.Exception.GetBaseException().Message}");
        e.SetObserved();
    }
}
