using System.Collections;
using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace WebGame.Server;

/// <summary>公共关联图内存缓存与周期写回；玩法交互只更新缓存，数据库写入仅由周期时钟触发。</summary>
/// <typeparam name="T">具有公开字段、嵌套子类型和ListSafe成员的公共根实体。</typeparam>
internal sealed class PublicStateStore<T> where T : PublicStateInfo, new()
{
    private const string SnapshotTable = "PublicStateSnapshot";
    private readonly int serverId;
    private readonly object dirtySync = new();
    private PublicStateCommitInfo? current;
    private T? dirty;
    private volatile bool unavailable;
    private bool snapshotTableEnsured;
    /// <summary>当前发布指针是否已经指向单行快照，旧多表图编号不能用于回收快照行。</summary>
    private bool currentBacked;

    /// <summary>绑定区服，构造时不读写数据库。</summary>
    /// <param name="serverId">配置指定的单服编号。</param>
    public PublicStateStore(int serverId)
    {
        if (serverId <= 0) throw new ArgumentOutOfRangeException(nameof(serverId));
        this.serverId = serverId;
    }

    /// <summary>阻止发布结果不明后使用旧内存覆盖权威实体，须重启严格恢复。</summary>
    /// <exception cref="InvalidOperationException">前一次公共发布尚无法确认。</exception>
    public void EnsureAvailable()
    {
        if (unavailable)
            throw new InvalidOperationException($"公共实体 {typeof(T).Name} 提交待确认，请恢复数据库连接后重新开服。");
    }

    /// <summary>按发布指针读回快照并校验摘要，只有严格确认无发布记录才初始化。</summary>
    /// <param name="createDefault">首次创建时生成主键均为零的默认实体图。</param>
    /// <returns>已经发布的完整公共实体。</returns>
    public T Load(Func<T> createDefault)
    {
        EnsureAvailable();
        EnsureSnapshotTable();
        PublicStateCommitInfo? head = QueryHead();
        if (head is null)
        {
            if (current is not null)
                throw new InvalidDataException($"公共实体 {typeof(T).Name} 发布记录丢失。");
            T initial = createDefault();
            Save(initial);
            return initial;
        }
        string? payload = ReadSnapshot(head.SnapshotId);
        if (payload is null)
        {
            //旧版多表关联图迁移：严格校验原图后立即按单行快照重新发布。
            T legacy = MysqlHelpers.QueryEntity<T>("`Id`=" + Number(head.SnapshotId), true).SingleOrDefault() ??
                throw new InvalidDataException($"公共实体 {typeof(T).Name} 已发布关联图缺失。");
            Verify(head, legacy);
            //迁移时必须沿用原指针行编号，否则会插入第二条发布记录。
            current = head;
            Save(legacy);
            return legacy;
        }
        T graph = Decode(payload);
        Verify(head, graph);
        current = head;
        currentBacked = true;
        return graph;
    }

    /// <summary>校验候选并更新内存待写回快照；不在玩法交互中执行任何数据库操作。</summary>
    /// <param name="candidate">所有数据库主键均为零的独立候选，业务字段已经验证。</param>
    public void Save(T candidate)
    {
        EnsureAvailable();
        EnsureSnapshotTable();
        candidate.ServerId = serverId;
        candidate.CommitKey = Guid.NewGuid().ToString("N");
        // 只替换待写回引用，真正的数据库发布交由周期存档统一执行。
        lock (dirtySync)
            dirty = candidate;
    }

    /// <summary>由周期存档将最新公共候选写入数据库；失败保留待写快照供下轮重试。</summary>
    public void Flush()
    {
        EnsureAvailable();
        T? candidate;
        // 取出当前待写快照后释放锁，数据库写入期间不阻塞玩法线程更新公共缓存。
        lock (dirtySync)
            candidate = dirty;
        // 没有新的公共候选时本轮不写数据库。
        if (candidate is null)
            return;
        PublishToDatabase(candidate);
        // 只有期间没有产生更新候选时才清除待写标记，新候选留待下一轮周期存档。
        lock (dirtySync)
        {
            if (ReferenceEquals(dirty, candidate))
                dirty = null;
        }
    }

    /// <summary>先保存全新关联图并读回核验，再以简单实体发布指针，避免部分子表成为权威。</summary>
    /// <param name="candidate">所有数据库主键均为零的独立候选，业务字段已经验证。</param>
    private void PublishToDatabase(T candidate)
    {
        long startedAt = Environment.TickCount64;
        long mark = startedAt;
        List<string> profile = [];
        void Lap(string name) { long now = Environment.TickCount64; profile.Add(name + (now - mark)); mark = now; }
        byte[] expected = Digest(candidate);
        string encoded = Encode(candidate);
        Lap("摘要");
        int snapshotId = 0;
        Exception? failure = null;
        try { snapshotId = InsertSnapshot(encoded, Convert.ToHexString(expected), candidate.CommitKey); }
        catch (Exception ex) { failure = ex; }
        Lap("写新图");
        //单行快照失败只留下未发布草稿，原权威快照保持完整。
        if (snapshotId <= 0)
            throw new InvalidOperationException($"公共实体 {typeof(T).Name} 关联图保存不完整，未发布。", failure);
        string? readBack = null;
        try { readBack = ReadSnapshot(snapshotId); }
        catch (Exception ex) { failure = ex; }
        if (readBack is null || !Digest(Decode(readBack)).SequenceEqual(expected))
            throw new InvalidOperationException($"公共实体 {typeof(T).Name} 关联图保存不完整，未发布。", failure);
        Lap("读回核验");
        PublicStateCommitInfo next = new()
        {
            Id = current?.Id ?? QueryHead()?.Id ?? 0, ServerId = serverId, StateKind = typeof(T).Name,
            SnapshotId = snapshotId, CommitKey = candidate.CommitKey,
            GraphHash = Convert.ToHexString(expected)
        };
        failure = null;
        try { MysqlHelpers.SaveEntity(next); }
        catch (Exception ex) { failure = ex; }
        Lap("写发布指针");
        PublicStateCommitInfo? published;
        try { published = QueryHead(); }
        catch (Exception ex)
        {
            // 指针可能已经提交，保留待写快照下轮重试，不冻结仍在内存中的权威状态。
            throw new InvalidOperationException($"公共实体 {typeof(T).Name} 发布结果无法确认。", ex);
        }
        Lap("读回指针");
        if (published is null || published.SnapshotId != next.SnapshotId ||
            published.CommitKey != next.CommitKey || published.GraphHash != next.GraphHash)
        {
            // 超时写入可能尚在数据库执行；保留待写快照供下轮重试，旧指针仍指向完整旧图。
            throw new InvalidOperationException($"公共实体 {typeof(T).Name} 发布未能确认。", failure);
        }
        int prior = current?.SnapshotId ?? 0;
        bool priorBacked = currentBacked;
        current = published;
        currentBacked = true;
        // 发布完成后旧快照才允许回收；清理失败不会使新权威快照失效。
        if (priorBacked && prior > 0 && prior != published.SnapshotId)
            DeleteSnapshot(prior);
        Lap("清理旧图");
        long totalMs = Environment.TickCount64 - startedAt;
        if (totalMs >= 100)
            UIMessage.SendLogger($"公共图保存 {totalMs}ms：{typeof(T).Name} " + string.Join(' ', profile));
    }

    /// <summary>确认回读图的归属和摘要与发布指针完全一致。</summary>
    /// <param name="head">已发布的单行指针。</param>
    /// <param name="graph">由指针读回并解码的完整关联图。</param>
    private void Verify(PublicStateCommitInfo head, T graph)
    {
        if (graph.ServerId != serverId || graph.CommitKey != head.CommitKey ||
            Convert.ToHexString(Digest(graph)) != head.GraphHash)
            throw new InvalidDataException($"公共实体 {typeof(T).Name} 发布凭据不匹配。");
    }

    /// <summary>首次使用时建立单行快照表；已存在时不改结构。</summary>
    private void EnsureSnapshotTable()
    {
        if (snapshotTableEnsured) return;
        Mysql.RunSQL("CREATE TABLE IF NOT EXISTS `" + SnapshotTable + "` (" +
                     "`Id` INT NOT NULL AUTO_INCREMENT,`ServerId` INT NOT NULL," +
                     "`StateKind` VARCHAR(64) NOT NULL,`CommitKey` VARCHAR(64) NOT NULL," +
                     "`GraphHash` CHAR(64) NOT NULL,`Payload` MEDIUMTEXT NOT NULL," +
                     "PRIMARY KEY (`Id`),KEY `IX_ServerKind` (`ServerId`,`StateKind`)" +
                     ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
        snapshotTableEnsured = true;
    }

    /// <summary>写入一行全新快照并返回其编号，正文为压缩后的图结构。</summary>
    /// <param name="payload">压缩并编码的图正文。</param>
    /// <param name="graphHash">候选图摘要。</param>
    /// <param name="commitKey">本次提交凭据。</param>
    /// <returns>新快照的主键。</returns>
    private int InsertSnapshot(string payload, string graphHash, string commitKey)
    {
        string sql = "INSERT INTO `" + SnapshotTable +
                     "` (`ServerId`,`StateKind`,`CommitKey`,`GraphHash`,`Payload`) VALUES (" +
                     Number(serverId) + ",'" + MysqlHelpers.EscapeSqlString(typeof(T).Name) + "','" +
                     MysqlHelpers.EscapeSqlString(commitKey) + "','" + graphHash + "','" + payload + "')";
        return Mysql.RunSQL(sql, true);
    }

    /// <summary>按主键读回一行快照正文。</summary>
    /// <param name="snapshotId">快照主键。</param>
    /// <returns>压缩并编码的图正文；不存在返回 null。</returns>
    private string? ReadSnapshot(int snapshotId)
    {
        List<string> rows = Mysql.Query<string>(
            "SELECT `Payload` FROM `" + SnapshotTable + "` WHERE `Id`=" + Number(snapshotId));
        return rows.Count == 1 ? rows[0] : null;
    }

    /// <summary>按主键回收已失去发布指针的旧快照。</summary>
    /// <param name="snapshotId">旧快照主键。</param>
    private void DeleteSnapshot(int snapshotId)
    {
        if (!Mysql.ExecuteNonQuery("DELETE FROM `" + SnapshotTable + "` WHERE `Id`=" + Number(snapshotId) +
                                   " AND `StateKind`='" + MysqlHelpers.EscapeSqlString(typeof(T).Name) + "'"))
            UIMessage.SendLogger($"公共图清理未执行：{typeof(T).Name} 旧快照 {snapshotId}");
    }

    /// <summary>严格按受控区服和固定实体名查询发布指针，不拼接客户端文本。</summary>
    /// <returns>唯一发布记录；不存在返回null，重复或损坏直接失败。</returns>
    private PublicStateCommitInfo? QueryHead()
    {
        string kind = MysqlHelpers.EscapeSqlString(typeof(T).Name);
        List<PublicStateCommitInfo> rows = MysqlHelpers.QueryEntity<PublicStateCommitInfo>(
            "`ServerId`=" + Number(serverId) + " AND `StateKind`='" + kind + "'", true);
        if (rows.Count > 1)
            throw new InvalidDataException($"公共实体 {typeof(T).Name} 有重复发布记录。");
        PublicStateCommitInfo? head = rows.SingleOrDefault();
        if (head is not null && (head.Id <= 0 || head.ServerId != serverId ||
            head.StateKind != typeof(T).Name || head.SnapshotId <= 0 || string.IsNullOrEmpty(head.CommitKey) ||
            head.GraphHash is not { Length: 64 } || head.GraphHash.Any(character => !Uri.IsHexDigit(character))))
            throw new InvalidDataException($"公共实体 {typeof(T).Name} 发布记录损坏。");
        return head;
    }

    /// <summary>把完整关联图编码为压缩正文；主键不进入正文，读回后按业务字段重建。</summary>
    /// <param name="value">待保存的根实体。</param>
    /// <returns>Base64正文。</returns>
    private static string Encode(T value)
    {
        using MemoryStream buffer = new();
        using (GZipStream gzip = new(buffer, CompressionLevel.Fastest, true))
        using (BinaryWriter writer = new(gzip, Encoding.UTF8, true))
            WriteValue(writer, value);
        return Convert.ToBase64String(buffer.ToArray());
    }

    /// <summary>按字段类型逐层写出图正文，集合保持原有顺序。</summary>
    /// <param name="writer">目标写入器。</param>
    /// <param name="value">当前节点。</param>
    private static void WriteValue(BinaryWriter writer, object? value)
    {
        switch (value)
        {
            case null:
                writer.Write((byte)0);
                return;
            case string text:
                writer.Write((byte)1);
                writer.Write(text);
                return;
            case bool flag:
                writer.Write((byte)2);
                writer.Write(flag);
                return;
            case int number:
                writer.Write((byte)3);
                writer.Write(number);
                return;
            case long ticks:
                writer.Write((byte)4);
                writer.Write(ticks);
                return;
            case IEnumerable list:
                List<object?> items = list.Cast<object?>().ToList();
                writer.Write((byte)5);
                writer.Write(items.Count);
                foreach (object? item in items) WriteValue(writer, item);
                return;
            default:
                writer.Write((byte)6);
                foreach (FieldInfo field in StoredFields(value.GetType()).Where(field => field.Name != "Id"))
                    WriteValue(writer, field.GetValue(value));
                return;
        }
    }

    /// <summary>按目标类型重建图正文，未写出的主键保持零。</summary>
    /// <param name="payload">Base64正文。</param>
    /// <returns>重建的完整关联图。</returns>
    private static T Decode(string payload)
    {
        using MemoryStream buffer = new(Convert.FromBase64String(payload), false);
        using GZipStream gzip = new(buffer, CompressionMode.Decompress);
        using BinaryReader reader = new(gzip, Encoding.UTF8, true);
        return (T)ReadValue(reader, typeof(T))!;
    }

    /// <summary>按声明类型读取一层图正文。</summary>
    /// <param name="reader">图正文读取器。</param>
    /// <param name="type">当前节点的声明类型。</param>
    /// <returns>重建的节点；正文标记空值时为 null。</returns>
    private static object? ReadValue(BinaryReader reader, Type type)
    {
        byte tag = reader.ReadByte();
        if (tag == 0) return null;
        if (type == typeof(string)) return reader.ReadString();
        if (type == typeof(bool)) return reader.ReadBoolean();
        if (type == typeof(int)) return reader.ReadInt32();
        if (type == typeof(long)) return reader.ReadInt64();
        if (tag == 5 && type.IsGenericType && typeof(IList).IsAssignableFrom(type))
        {
            int count = reader.ReadInt32();
            Type elementType = type.GetGenericArguments()[0];
            IList container = (IList)Activator.CreateInstance(type)!;
            for (int index = 0; index < count; index++)
                container.Add(ReadValue(reader, elementType));
            return container;
        }
        object instance = Activator.CreateInstance(type)!;
        foreach (FieldInfo field in StoredFields(type).Where(field => field.Name != "Id"))
        {
            object? item = ReadValue(reader, field.FieldType);
            //未写出的可空成员保持默认值。
            if (item is not null) field.SetValue(instance, item);
        }
        return instance;
    }

    /// <summary>对已映射字段计算结构摘要，忽略数据库主键；列表顺序由显式Sequence字段承载。</summary>
    /// <param name="value">候选或数据库回读对象。</param>
    /// <returns>完整实体图摘要，仅用于内存校验，不保存序列化正文。</returns>
    private static byte[] Digest(object? value)
    {
        using MemoryStream stream = new();
        using (BinaryWriter writer = new(stream, Encoding.UTF8, leaveOpen: true))
        {
            if (value is null) writer.Write("null");
            else if (value is string text)
            {
                writer.Write("string");
                writer.Write(text);
            }
            else if (value is IEnumerable list)
            {
                // 数据库不承诺查询行顺序，按子项摘要比较集合，Sequence仍参与子项摘要。
                string[] entries = list.Cast<object?>().Select(item => Convert.ToHexString(Digest(item)))
                    .Order(StringComparer.Ordinal).ToArray();
                writer.Write(entries.Length);
                foreach (string entry in entries) writer.Write(entry);
            }
            else if (value.GetType().IsValueType)
            {
                writer.Write(value.GetType().FullName!);
                writer.Write(Convert.ToString(value, CultureInfo.InvariantCulture) ?? "");
            }
            else
                foreach (FieldInfo field in StoredFields(value.GetType()).Where(field => field.Name != "Id"))
                {
                    writer.Write(field.Name);
                    writer.Write(Digest(field.GetValue(value)));
                }
        }
        return SHA256.HashData(stream.ToArray());
    }

    /// <summary>沿用实体工具的公开字段及忽略标记约定。</summary>
    /// <param name="type">根或关联类型。</param>
    /// <returns>按名称稳定排序的持久化字段。</returns>
    private static IEnumerable<FieldInfo> StoredFields(Type type) =>
        type.GetFields(BindingFlags.Public | BindingFlags.Instance)
            .Where(field => field.GetCustomAttribute<IgnoreFieldMysqlAttribute>() is null)
            .OrderBy(field => field.Name, StringComparer.Ordinal);

    /// <summary>将内部整型标识转换为不受区域格式影响的查询条件。</summary>
    /// <param name="value">区服或数据库主键。</param>
    /// <returns>十进制数字。</returns>
    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
