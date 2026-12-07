using System.Collections.Concurrent;
using MySql.Data.MySqlClient;

namespace WebGame.Server;

/// <summary>沿用旧服受限并发和连接归还机制，显式启动且只连接配置指定的现有库。</summary>
public static class MySqlConnectionPool
{
    private const int PoolSize = 10;
    private static readonly object LifecycleLock = new();
    private static readonly ConcurrentQueue<MySqlConnection> Pool = new();
    private static readonly ManualResetEventSlim Idle = new(true);
    private static SemaphoreSlim? _semaphore;
    private static string? _connectionString;
    private static string _databaseCacheKey = "";
    private static bool _stopping;
    private static int _users;

    public static bool ConnState { get; private set; }
    public static string CurrentDatabaseCacheKey => _databaseCacheKey;

    /// <summary>验证现有数据库连接并初始化池；不执行 CREATE DATABASE。</summary>
    /// <param name="settings">已校验的数据库配置。</param>
    public static void Initialize(ServerSettings settings)
    {
        lock (LifecycleLock)
        {
            // 单进程只允许一个独立游戏数据库，禁止运行中切换。
            if (_semaphore != null)
                throw new InvalidOperationException("数据库连接池已经初始化。");
            var builder = new MySqlConnectionStringBuilder
            {
                Server = settings.DatabaseIP,
                Port = checked((uint)settings.DatabasePort),
                Database = settings.Database,
                UserID = settings.DatabaseUser,
                Password = settings.DatabasePassword,
                CharacterSet = "utf8mb4",
                Pooling = false,
                UseAffectedRows = false,
                ConnectionTimeout = 10,
                DefaultCommandTimeout = 15,
                Keepalive = 30
            };
            var connection = new MySqlConnection(builder.ConnectionString);
            try
            {
                // 第一条连接失败时不发布半初始化状态。
                connection.Open();
                Pool.Enqueue(connection);
                _connectionString = builder.ConnectionString;
                _databaseCacheKey = $"{settings.DatabaseIP}:{settings.DatabasePort}/{settings.Database}";
                _semaphore = new SemaphoreSlim(PoolSize, PoolSize);
                _stopping = false;
                ConnState = true;
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }
    }

    /// <summary>获取经过验证的连接；失败抛出异常且自动归还并发名额。</summary>
    /// <returns>调用方必须在 finally 中归还的有效连接。</returns>
    public static MySqlConnection AcquireConnection()
    {
        SemaphoreSlim semaphore;
        string connectionString;
        lock (LifecycleLock)
        {
            // 先登记调用者，再等待名额，关闭流程会等待所有登记者离开。
            if (_semaphore == null || _stopping || _connectionString == null)
                throw new InvalidOperationException("数据库尚未启动或正在停止。");
            semaphore = _semaphore;
            connectionString = _connectionString;
            _users++;
            Idle.Reset();
        }
        bool acquired = false;
        MySqlConnection? connection = null;
        try
        {
            // 设置等待上限，数据库拥堵不能无限占住业务处理线程。
            if (!semaphore.Wait(TimeSpan.FromSeconds(15)))
                throw new TimeoutException("等待数据库连接超时。");
            acquired = true;
            lock (LifecycleLock)
            {
                // 停止期间唤醒的等待者不得再打开新连接。
                if (_stopping)
                    throw new InvalidOperationException("数据库正在停止。");
            }
            // 复用旧服空闲队列；失效连接销毁后重新建立。
            if (Pool.TryDequeue(out connection))
            {
                try
                {
                    if (!connection.Ping())
                    {
                        connection.Dispose();
                        connection = null;
                    }
                }
                catch
                {
                    connection.Dispose();
                    connection = null;
                }
            }
            // 首次并发请求按需创建连接，不预先制造十条空闲连接。
            if (connection == null)
            {
                connection = new MySqlConnection(connectionString);
                connection.Open();
            }
            return connection;
        }
        catch
        {
            connection?.Dispose();
            // 只有成功占用名额的路径才释放信号量。
            if (acquired)
                semaphore.Release();
            CompleteUser();
            throw;
        }
    }

    /// <summary>归还一次成功获取的连接；停止期间直接释放连接。</summary>
    /// <param name="connection">由 AcquireConnection 返回且尚未归还的连接。</param>
    public static void ReleaseConnection(MySqlConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        lock (LifecycleLock)
        {
            try
            {
                // 关闭过程不再把连接放回空闲队列。
                if (_stopping || connection.State != System.Data.ConnectionState.Open)
                    connection.Dispose();
                else
                    Pool.Enqueue(connection);
            }
            finally
            {
                // 调用方保证每份租约只归还一次。
                _semaphore!.Release();
                CompleteUser();
            }
        }
    }

    /// <summary>完成一个连接调用者，供关闭流程等待在途数据库工作。</summary>
    private static void CompleteUser()
    {
        lock (LifecycleLock)
        {
            _users--;
            // 在途工作全部完成后才允许关闭信号量与空闲连接。
            if (_users == 0)
                Idle.Set();
        }
    }

    /// <summary>获取当前可直接复用的空闲连接数量。</summary>
    /// <returns>空闲队列长度。</returns>
    public static int GetMysqlPoolCount() => Pool.Count;

    /// <summary>拒绝新连接并最多等待30秒归还；全部归还后才释放连接池。</summary>
    /// <remarks>等待超时保留停止状态、连接和信号量，并禁止重新初始化；归还后可再次调用本方法。</remarks>
    public static void Dispose()
    {
        SemaphoreSlim semaphore;
        lock (LifecycleLock)
        {
            // 启动失败或重复停止时无需重复销毁资源。
            if (_semaphore == null)
                return;
            semaphore = _semaphore;
            _stopping = true;
            ConnState = false;
        }
        if (!Idle.Wait(TimeSpan.FromSeconds(30)))
        {
            int remaining;
            lock (LifecycleLock)
            {
                if (!ReferenceEquals(_semaphore, semaphore))
                    return;
                remaining = _users;
            }
            // 超时仅报告未归还租约，不关闭仍在业务线程使用的连接或信号量。
            UIMessage.SendUIMsg($"数据库连接池停止等待超过30秒，尚有{remaining}个在途租约；" +
                "连接池保持停止且禁止重新初始化，归还后请再次停止或重启进程。");
            return;
        }
        lock (LifecycleLock)
        {
            // 并发停止可能已经释放旧池，禁止误销毁后续重新初始化的新池。
            if (!ReferenceEquals(_semaphore, semaphore))
                return;
            // 归还阶段已经保证没有在途使用者，队列可以安全清空。
            while (Pool.TryDequeue(out MySqlConnection? connection))
                connection.Dispose();
            _semaphore?.Dispose();
            _semaphore = null;
            _connectionString = null;
            _databaseCacheKey = "";
        }
    }
}
