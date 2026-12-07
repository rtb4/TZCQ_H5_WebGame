namespace WebGame.Collector;

internal static class Program
{
    /// <summary>读取启动目录设置并打开采集窗口；--manifest-only 时只生成资源清单。</summary>
    [STAThread]
    private static void Main(string[] args)
    {
        // 无界面模式供根目录导入脚本调用，避免依赖手工点击“统计清单”。
        if (Array.IndexOf(args, "--manifest-only") >= 0)
        {
            RunManifestOnly(args);
            return;
        }
        ApplicationConfiguration.Initialize();
        // 在创建控件前启用原生深色外观，使标题栏、滚动条和标签边框保持一致。
#pragma warning disable WFO5001 // 原生深色 API 的实验性诊断仅在此调用处抑制。
        Application.SetColorMode(SystemInformation.HighContrast ? SystemColorMode.System : SystemColorMode.Dark);
#pragma warning restore WFO5001
        try
        {
            string workspaceRoot = FindWorkspaceRoot();
            Environment.CurrentDirectory = workspaceRoot;
            string output = ResolveWorkspacePath(workspaceRoot,
                ReadOption(args, "--output", Path.Combine(workspaceRoot, "captures")));
            string profile = ResolveWorkspacePath(workspaceRoot,
                ReadOption(args, "--profile", Path.Combine(workspaceRoot, "browser-profile")));
            string url = ReadOption(args, "--url",
                "https://wan.baidu.com/game?gameId=121549018&serverId=41943");
            string manifest = ResolveWorkspacePath(workspaceRoot,
                ReadOption(args, "--manifest",
                    Path.Combine(workspaceRoot, "analysis", "baidu-121549018", "resource-download-index.jsonl")));
            Application.Run(new MainForm(output, profile, url, manifest));
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.ToString(), "采集工具启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>扫描已有采集会话并原子更新资源清单，不创建窗口或浏览器。</summary>
    /// <param name="args">采集器命令行参数，支持 --output 与 --manifest。</param>
    private static void RunManifestOnly(string[] args)
    {
        string logPath = Path.Combine(Path.GetTempPath(), "webgame-collector-manifest.log");
        try
        {
            string workspaceRoot = FindWorkspaceRoot();
            Environment.CurrentDirectory = workspaceRoot;
            string output = ResolveWorkspacePath(workspaceRoot,
                ReadOption(args, "--output", Path.Combine(workspaceRoot, "captures")));
            string manifest = ResolveWorkspacePath(workspaceRoot,
                ReadOption(args, "--manifest",
                    Path.Combine(workspaceRoot, "analysis", "baidu-121549018", "resource-download-index.jsonl")));
            string manifestDirectory = Path.GetDirectoryName(manifest)!;
            Directory.CreateDirectory(manifestDirectory);
            logPath = Path.Combine(manifestDirectory, "manifest-generation.log");
            // WinExe 从命令行启动时可能没有可见控制台，同时写入独立日志便于导入脚本排查。
            void Log(string message)
            {
                string line = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] {message}";
                Console.WriteLine(line);
                try
                {
                    File.AppendAllText(logPath, line + Environment.NewLine);
                }
                catch
                {
                    // 日志写入失败不应中断清单生成，控制台仍保留原始输出。
                }
            }
            Log($"工作区：{workspaceRoot}");
            Log($"采集目录：{output}");
            Log($"清单路径：{manifest}");
            ResourceCache cache = new(output, Log);
            // 重新导入全部历史会话和旧清单，确保本次新采到的资源进入候选。
            cache.InitializeAsync(includeSessionHistory: true).GetAwaiter().GetResult();
            ResourceManifest generator = new(cache, Log);
            // 摘要已由生成器的消息回调写入日志，这里不再重复输出。
            generator.GenerateAsync(manifest, CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (Exception exception)
        {
            // 失败时写入日志并返回非零退出码，由根目录导入脚本决定是否中止。
            string detail = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] 资源清单生成失败：{exception}";
            Console.Error.WriteLine(detail);
            try
            {
                File.AppendAllText(logPath, detail + Environment.NewLine);
            }
            catch
            {
                // 日志目录不可写时保留控制台错误，不覆盖原始异常。
            }
            Environment.ExitCode = 1;
        }
    }

    /// <summary>从 EXE 所在目录向上定位包含启动脚本和 Collector 项目的工作区根目录。</summary>
    /// <returns>项目工作区绝对路径；未找到时抛出目录不存在异常。</returns>
    private static string FindWorkspaceRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Start-Collector.cmd")) &&
                Directory.Exists(Path.Combine(directory.FullName, "src", "WebGame.Collector")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("无法从 Collector 所在位置定位包含 Start-Collector.cmd 的工作区根目录。");
    }

    /// <summary>解析采集器数据路径并限制在工作区内，避免 EXE 从其他目录读写数据。</summary>
    /// <param name="workspaceRoot">已定位的工作区根目录。</param>
    /// <param name="path">命令行指定或默认的数据路径。</param>
    /// <returns>工作区内的绝对路径。</returns>
    private static string ResolveWorkspacePath(string workspaceRoot, string path)
    {
        string fullPath = Path.GetFullPath(path, workspaceRoot);
        string relative = Path.GetRelativePath(workspaceRoot, fullPath);
        if (Path.IsPathRooted(relative) || relative == ".." ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException("Collector 的输出、浏览器資料和清单路径必须位于工作区目录内。");
        return fullPath;
    }

    /// <summary>读取命令行参数，缺少参数值时明确报错。</summary>
    private static string ReadOption(string[] args, string name, string fallback)
    {
        int index = Array.IndexOf(args, name);
        if (index < 0)
            return fallback;
        if (index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException($"参数 {name} 缺少值。");
        return args[index + 1];
    }
}
