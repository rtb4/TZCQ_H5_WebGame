using System.Diagnostics;
using System.Text;

namespace WebGame.Server;

/// <summary>
/// 沿用 JYServer 的队列与按日日志文件，串行落盘并保留写入失败的数据。
/// </summary>
public sealed class Logger : IDisposable
{
    private readonly object queueLock = new();
    private readonly object flushLock = new();
    private readonly Queue<LogEntry> logQueue = new();
    private readonly string logName;
    private readonly int maxBatchSize;
    private readonly System.Threading.Timer flushTimer;
    private bool isDisposed;
    private bool isDisposing;
    private string? lastWriteError;

    /// <summary>队列上限：写入落后时按上限丢最旧的记录，避免日志把内存顶爆拖慢业务线程。</summary>
    private const int MaxQueuedEntries = 20000;

    /// <summary>每秒最多尝试落盘的批次轮数，保证生产高峰时队列能被追上。</summary>
    private const int FlushRoundsPerTick = 8;

    /// <summary>因队列满被丢弃、还没记入文件的条数。</summary>
    private int droppedEntries;

    /// <summary>
    /// 创建日志队列；文件位于程序目录的 Log 子目录。
    /// </summary>
    /// <param name="name">不含目录及扩展名的日志名称。</param>
    /// <param name="maxBatchSize">一次写入的最大日志条数，必须大于零。</param>
    public Logger(string name, int maxBatchSize = 500)
    {
        // 文件名称只允许单个名称，防止调用者意外写到日志目录以外。
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException("日志名称包含无效字符。", nameof(name));
        }
        if (maxBatchSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxBatchSize));
        }

        // 队列归本实例所有；定时回调只负责磁盘，不同步等待窗口线程。
        logName = name;
        this.maxBatchSize = maxBatchSize;
        flushTimer = new System.Threading.Timer(FlushQueue, null, 1000, 1000);
    }

    /// <summary>
    /// 获取最近一次落盘错误；写入恢复后清空。
    /// </summary>
    public string? LastWriteError => Volatile.Read(ref lastWriteError);

    /// <summary>
    /// 为消息添加时间并排入日志队列；关闭成功后不再接收新日志。
    /// </summary>
    /// <param name="text">待记录的消息，不应包含密码或登录票据。</param>
    public void AddLogger(string text)
    {
        // 日期随消息保存，跨日时不会把前一天未写出的日志归入新文件。
        DateTime now = DateTime.Now;
        Enqueue(new LogEntry(now.Date, $"[{now:HH:mm:ss}] {text}"));
    }

    /// <summary>
    /// 沿用 JYServer 的接续日志接口，写入不带时间前缀的内容。
    /// </summary>
    /// <param name="text">待接续记录的内容。</param>
    public void AddLoggerLast(string text)
    {
        // 文件日志沿用逐条换行方式，窗口接续显示由 Form1 负责。
        Enqueue(new LogEntry(DateTime.Now.Date, text));
    }

    /// <summary>
    /// 将记录加入队列，不在业务调用线程执行磁盘操作。
    /// </summary>
    /// <param name="entry">包含归档日期的日志记录。</param>
    private void Enqueue(LogEntry entry)
    {
        lock (queueLock)
        {
            // 最终关闭期间生产者应已停止，不允许向已释放的队列添加数据。
            if (isDisposed || isDisposing)
            {
                return;
            }
            // 队列满时丢最旧的记录：日志只是诊断，不能因为写盘落后把内存顶爆、
            // 更不能让占用 queueLock 的入队反过来拖慢战斗线程。
            while (logQueue.Count >= MaxQueuedEntries)
            {
                logQueue.Dequeue();
                droppedEntries++;
            }
            logQueue.Enqueue(entry);
        }
    }

    /// <summary>
    /// 定时刷新一批日志；错误保留在队列中，由下一次刷新或显式刷新重试。
    /// </summary>
    /// <param name="state">计时器状态，本组件不使用。</param>
    private void FlushQueue(object? state)
    {
        try
        {
            lock (flushLock)
            {
                // Dispose 与定时回调共用写入锁，避免最终刷新之后再次操作文件。
                if (!isDisposed && !isDisposing)
                {
                    // 一个节拍内连续刷多批：高峰时单批 500 条跟不上生产速度，队列会越积越深。
                    for (int round = 0; round < FlushRoundsPerTick; round++)
                    {
                        if (FlushBatch(maxBatchSize) < maxBatchSize) break;
                    }
                }
            }
        }
        catch (IOException ex)
        {
            // 不通过 UIMessage 再写同一日志，避免磁盘故障形成递归。
            Volatile.Write(ref lastWriteError, ex.Message);
            Debug.WriteLine(ex.Message);
        }
    }

    /// <summary>
    /// 写入同一天的一批记录；仅在写入成功后移除队列内容。
    /// </summary>
    /// <param name="limit">本次允许写入的最多条数。</param>
    /// <returns>成功写入的条数；队列为空时为零。</returns>
    /// <exception cref="IOException">创建目录或写入失败，原记录仍保留在队列中。</exception>
    private int FlushBatch(int limit)
    {
        LogEntry[] entries;
        lock (queueLock)
        {
            // 先创建快照，业务线程入队不必等待磁盘。
            if (logQueue.Count == 0)
            {
                return 0;
            }
            DateTime date = logQueue.Peek().Date;
            entries = logQueue.Take(limit).TakeWhile(entry => entry.Date == date).ToArray();
        }

        try
        {
            // 所有路径都基于程序目录，不受快捷方式的工作目录影响。
            string directory = Path.Combine(AppContext.BaseDirectory, "Log");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, $"{logName}_{entries[0].Date:yyyyMMdd}.txt");
            int dropped = Interlocked.Exchange(ref droppedEntries, 0);
            List<string> lines = entries.Select(entry => entry.Text).ToList();
            if (dropped > 0)
                lines.Insert(0, $"[{DateTime.Now:HH:mm:ss}] 日志写入落后，已丢弃 {dropped} 条较早记录。");
            string content = string.Join(Environment.NewLine, lines) + Environment.NewLine;
            File.AppendAllText(path, content, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 不把失败批次移出队列，显式停止可以报告失败并让用户重试。
            Volatile.Write(ref lastWriteError, ex.Message);
            throw new IOException($"日志 {logName} 写入失败：{ex.Message}", ex);
        }

        lock (queueLock)
        {
            // flushLock 保证只有一个消费者，快照成功后才能按原顺序出队。
            for (int index = 0; index < entries.Length; index++)
            {
                logQueue.Dequeue();
            }
        }
        Volatile.Write(ref lastWriteError, null);
        return entries.Length;
    }

    /// <summary>
    /// 刷新调用时已经排队的日志；写入失败立即抛出，不无限重试。
    /// </summary>
    /// <exception cref="IOException">日志无法写入时保留待写记录并报告错误。</exception>
    public void FlushAll()
    {
        lock (flushLock)
        {
            // 已释放实例允许重复刷新，方便统一关闭流程。
            if (isDisposed)
            {
                return;
            }
            int remaining;
            lock (queueLock)
            {
                remaining = logQueue.Count;
            }

            // 只处理本次快照数量，避免持续产生的新日志让关闭流程永远不返回。
            while (remaining > 0)
            {
                remaining -= FlushBatch(Math.Min(maxBatchSize, remaining));
            }
        }
    }

    /// <summary>
    /// 停止计时器并刷新全部队列；失败时恢复接收及定时刷新以便重试。
    /// </summary>
    /// <exception cref="IOException">日志不能完整落盘，实例保持可重试状态。</exception>
    public void Dispose()
    {
        lock (flushLock)
        {
            // 多次停止和最终关窗共用实例，释放必须可重复调用。
            if (isDisposed)
            {
                return;
            }
            lock (queueLock)
            {
                isDisposing = true;
            }
            flushTimer.Change(Timeout.Infinite, Timeout.Infinite);
            try
            {
                // 关闭期间已经禁止入队，因此成功返回时队列必定清空。
                FlushAll();
                lock (queueLock)
                {
                    isDisposed = true;
                }
                flushTimer.Dispose();
            }
            catch
            {
                // 失败留窗重试时继续保留日志实例，而非销毁未写出的内容。
                lock (queueLock)
                {
                    isDisposing = false;
                }
                flushTimer.Change(1000, 1000);
                throw;
            }
        }
    }

    /// <summary>
    /// 输出异常诊断，保留旧项目的函数名称及连接标识参数。
    /// </summary>
    /// <param name="exception">已由调用者确认不含敏感载荷的异常。</param>
    /// <param name="connId">连接诊断标识。</param>
    /// <param name="logName">异常所属的处理入口。</param>
    public static void LogException(Exception exception, IntPtr connId, string logName = "异常日志")
    {
        // 不依赖旧 HPSocket 或角色模型，日志组件保持独立。
        UIMessage.SendUIMsg($"{logName}，连接 {connId}：{exception}");
    }

    private readonly record struct LogEntry(DateTime Date, string Text);
}
