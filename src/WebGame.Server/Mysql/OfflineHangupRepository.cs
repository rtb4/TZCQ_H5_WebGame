using System.Globalization;
using MySql.Data.MySqlClient;

namespace WebGame.Server;

/// <summary>离线池使用专用参数化存取，与角色经济正文共同提交而不改动通用MySQL模块。</summary>
public sealed partial class GameRepository
{
    private const string OfflineHangupTable = "OfflineHangupInfo";

    /// <summary>恢复本服离线缓存池；读取失败必须阻止准入，不能伪装成空池。</summary>
    /// <param name="serverId">当前本服编号。</param><param name="accountId">指定账号时只读取该账号的池记录。</param>
    /// <returns>按账号排序的独立池记录。</returns>
    internal List<OfflineHangupInfo> GetOfflineHangups(int serverId, int? accountId = null)
    {
        ValidateOwner(accountId ?? 1, serverId);
        return WithConnection(connection =>
        {
            using MySqlCommand command = new(
                $"SELECT `ServerId`,`AccountId`,`ActorId`,`OfflineAtUnixSeconds`,`Generation`,`BatchId`," +
                $"`Status`,`LastCheckedAtUnixSeconds` FROM `{OfflineHangupTable}` " +
                "WHERE `ServerId`=@server" + (accountId.HasValue ? " AND `AccountId`=@account" : "") +
                " ORDER BY `AccountId`", connection);
            command.Parameters.AddWithValue("@server", serverId);
            if (accountId.HasValue)
                command.Parameters.AddWithValue("@account", accountId.Value);
            using MySqlDataReader reader = command.ExecuteReader();
            List<OfflineHangupInfo> result = [];
            while (reader.Read())
            {
                OfflineHangupInfo info = new()
                {
                    ServerId = reader.GetInt32("ServerId"), AccountId = reader.GetInt32("AccountId"),
                    ActorId = reader.GetInt64("ActorId"),
                    OfflineAtUnixSeconds = reader.GetInt64("OfflineAtUnixSeconds"),
                    Generation = reader.GetInt64("Generation"), BatchId = reader.GetString("BatchId"),
                    Status = reader.GetString("Status"),
                    LastCheckedAtUnixSeconds = reader.GetInt64("LastCheckedAtUnixSeconds")
                };
                ValidateOfflineHangup(info);
                result.Add(info);
            }
            return result;
        });
    }

    /// <summary>在账号门内保存准入、暂停或检查事实，旧代数不能覆写新会话。</summary>
    /// <param name="info">本服有效池记录。</param>
    internal void UpsertOfflineHangup(OfflineHangupInfo info)
    {
        ValidateOfflineHangup(info);
        WithConnection(connection =>
        {
            WriteOfflineHangup(connection, null, info);
            return true;
        });
    }

    /// <summary>仅删除准确代数的池记录，真人接管不能被迟到的旧实例再次登记。</summary>
    /// <param name="serverId">本服编号。</param><param name="accountId">账号编号。</param>
    /// <param name="generation">待移除池记录的准确代数。</param>
    internal void DeleteOfflineHangup(int serverId, int accountId, long generation)
    {
        ValidateOwner(accountId, serverId);
        WithConnection(connection =>
        {
            using MySqlCommand command = new(
                $"DELETE FROM `{OfflineHangupTable}` WHERE `ServerId`=@server " +
                "AND `AccountId`=@account AND `Generation`=@generation", connection);
            command.Parameters.AddWithValue("@server", serverId);
            command.Parameters.AddWithValue("@account", accountId);
            command.Parameters.AddWithValue("@generation", generation);
            command.ExecuteNonQuery();
            return true;
        });
    }

    /// <summary>在同一连接事务中保存离线角色与池登记；提交响应不明时冻结角色，禁止旧正文覆盖。</summary>
    /// <param name="role">持账号门的完整角色候选。</param>
    /// <param name="info">登记记录；删除时可为空。</param><param name="serverId">本服编号。</param>
    /// <param name="delete">为真时清除账号的离线登记。</param>
    /// <returns>数据库确认事务提交成功时为真，其他情况抛出并保留重试依据。</returns>
    internal bool SaveRoleAndOfflineHangup(RoleInfo role, OfflineHangupInfo? info, int serverId, bool delete)
    {
        ValidateOwner(role.AccountId, serverId);
        if (!delete && (info is null || info.AccountId != role.AccountId || info.ActorId != role.ActorId))
            throw new InvalidDataException("离线池与角色归属不一致。");
        if (info is not null)
            ValidateOfflineHangup(info);
        return WithConnection(connection =>
        {
            using MySqlTransaction transaction = connection.BeginTransaction();
            bool committing = false;
            try
            {
                SaveRoleOnConnection(connection, role, transaction);
                if (delete)
                {
                    using MySqlCommand command = new(
                        $"DELETE FROM `{OfflineHangupTable}` WHERE `ServerId`=@server AND `AccountId`=@account",
                        connection, transaction);
                    command.Parameters.AddWithValue("@server", serverId);
                    command.Parameters.AddWithValue("@account", role.AccountId);
                    command.ExecuteNonQuery();
                }
                else
                    WriteOfflineHangup(connection, transaction, info!);
                // 仅COMMIT阶段响应丢失才属于结果不明；事务内验证失败可安全回滚。
                committing = true;
                transaction.Commit();
                return true;
            }
            catch (Exception ex)
            {
                if (committing)
                    throw new SaveUncertainException(role, ex);
                try { transaction.Rollback(); }
                catch (Exception rollbackError)
                {
                    UIMessage.SendLogger($"离线池事务回滚失败：{rollbackError.GetType().Name}");
                }
                throw;
            }
        });
    }

    /// <summary>拒绝非法归属、超长批次或非预期状态，不执行旧数据迁移。</summary>
    /// <param name="info">待读写池记录。</param>
    private void ValidateOfflineHangup(OfflineHangupInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        ValidateOwner(info.AccountId, info.ServerId);
        if (info.ActorId <= 0 || info.OfflineAtUnixSeconds <= 0 || info.Generation < 0 ||
            info.BatchId is null || info.BatchId.Length > 64 ||
            info.Status is not ("Waiting" or "Running" or "Paused") || info.LastCheckedAtUnixSeconds < 0)
            throw new InvalidDataException("离线池记录无效。");
    }

    /// <summary>按账号优先更新池记录，确认缺失才插入；重复检查不消耗自增编号，旧代数不能覆盖新会话。</summary>
    /// <param name="connection">当前租借连接。</param><param name="transaction">可选的角色联合事务。</param>
    /// <param name="info">已完成业务校验的池记录。</param>
    private static void WriteOfflineHangup(MySqlConnection connection, MySqlTransaction? transaction,
        OfflineHangupInfo info)
    {
        // 调用方持账号门；普通扫描直接更新已有行，避免每三十秒试插入消耗自增编号。
        using MySqlCommand command = new(
            $"UPDATE `{OfflineHangupTable}` SET `ActorId`=@actor,`OfflineAtUnixSeconds`=@offline," +
            "`BatchId`=@batch,`Status`=@status,`LastCheckedAtUnixSeconds`=@checked,`Generation`=@generation " +
            "WHERE `ServerId`=@server AND `AccountId`=@account AND `Generation`<=@generation",
            connection, transaction);
        command.Parameters.AddWithValue("@server", info.ServerId);
        command.Parameters.AddWithValue("@account", info.AccountId);
        command.Parameters.AddWithValue("@actor", info.ActorId);
        command.Parameters.AddWithValue("@offline", info.OfflineAtUnixSeconds);
        command.Parameters.AddWithValue("@generation", info.Generation);
        command.Parameters.AddWithValue("@batch", info.BatchId);
        command.Parameters.AddWithValue("@status", info.Status);
        command.Parameters.AddWithValue("@checked", info.LastCheckedAtUnixSeconds);
        if (command.ExecuteNonQuery() > 0)
            return;

        // 零影响行可能是内容相同或旧代数被拒绝，必须确认不存在后才能分配新编号。
        command.CommandText = $"SELECT `Id` FROM `{OfflineHangupTable}` " +
            "WHERE `ServerId`=@server AND `AccountId`=@account";
        if (command.ExecuteScalar() is not null)
            return;

        // 首次登记才插入；保留唯一键竞争兜底，Generation最后赋值以原代数保护所有字段。
        command.CommandText =
            $"INSERT INTO `{OfflineHangupTable}` (`ServerId`,`AccountId`,`ActorId`,`OfflineAtUnixSeconds`," +
            "`Generation`,`BatchId`,`Status`,`LastCheckedAtUnixSeconds`) " +
            "VALUES (@server,@account,@actor,@offline,@generation,@batch,@status,@checked) " +
            "ON DUPLICATE KEY UPDATE " +
            "`ActorId`=IF(VALUES(`Generation`)>=`Generation`,VALUES(`ActorId`),`ActorId`)," +
            "`OfflineAtUnixSeconds`=IF(VALUES(`Generation`)>=`Generation`,VALUES(`OfflineAtUnixSeconds`),`OfflineAtUnixSeconds`)," +
            "`BatchId`=IF(VALUES(`Generation`)>=`Generation`,VALUES(`BatchId`),`BatchId`)," +
            "`Status`=IF(VALUES(`Generation`)>=`Generation`,VALUES(`Status`),`Status`)," +
            "`LastCheckedAtUnixSeconds`=IF(VALUES(`Generation`)>=`Generation`,VALUES(`LastCheckedAtUnixSeconds`),`LastCheckedAtUnixSeconds`)," +
            "`Generation`=GREATEST(`Generation`,VALUES(`Generation`))";
        command.ExecuteNonQuery();
    }
}
