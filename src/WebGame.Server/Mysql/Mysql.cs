#nullable disable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using MySql.Data.MySqlClient;

namespace WebGame.Server
{
    /// <summary>
    /// 用于忽略mysql操作的标签
    /// </summary>
    [AttributeUsage(AttributeTargets.Field)]
    public class IgnoreFieldMysqlAttribute : Attribute
    {
    }
    /// <summary>
    /// 用于忽略mysql操作的标签
    /// </summary>
    [AttributeUsage(AttributeTargets.Property)]
    public class IgnorePropertyMysqlAttribute : Attribute
    {
    }
    
    public static class Mysql
    {
        // 表存在性缓存：单服进程内表结构由本进程维护，避免每次开服对每张表重复执行 SHOW TABLES。
        private static readonly ConcurrentDictionary<string, int> tableStateCache = new(StringComparer.Ordinal);

        // 反射字段映射缓存
        private static readonly ConcurrentDictionary<Type, Dictionary<string, FieldInfo>> _fieldMappingCache = new ConcurrentDictionary<Type, Dictionary<string, FieldInfo>>();
        
        // 对象构造函数委托缓存（泛型版本）
        private static readonly ConcurrentDictionary<Type, Delegate> _constructorCache = new ConcurrentDictionary<Type, Delegate>();
        
        // 对象构造函数委托缓存（非泛型版本，返回 object）
        private static readonly ConcurrentDictionary<Type, Func<object>> _constructorCacheObject = new ConcurrentDictionary<Type, Func<object>>();
        private static readonly ConditionalWeakTable<MySqlConnection, AutoIncrementSettings> AutoIncrementSettingsCache =
            new ConditionalWeakTable<MySqlConnection, AutoIncrementSettings>();

        /// <summary>
        /// 数据库连接的自增参数缓存
        /// </summary>
        private sealed class AutoIncrementSettings
        {
            public long Step;
        }

        /// <summary>
        /// 在同一数据库连接中执行事务操作
        /// </summary>
        /// <param name="action">使用当前连接和事务执行 SQL，返回 false 时回滚。</param>
        /// <returns>事务提交成功时返回 true。</returns>
        public static bool ExecuteTransaction(Func<MySqlConnection, MySqlTransaction, bool> action)
        {
            MySqlConnection connection = MySqlConnectionPool.AcquireConnection();
            //连接获取失败时无法开启事务。
            if (connection == null)
            {
                return false;
            }
            MySqlTransaction transaction = null;
            try
            {
                transaction = connection.BeginTransaction();
                //业务 SQL 任一步失败时回滚全部变更。
                if (!action(connection, transaction))
                {
                    transaction.Rollback();
                    return false;
                }
                transaction.Commit();
                return true;
            }
            catch (Exception)
            {
                //事务已经创建时尽量回滚当前连接。
                if (transaction != null)
                {
                    try
                    {
                        transaction.Rollback();
                    }
                    catch
                    {
                        //连接异常时回滚本身也可能失败，保留原始异常日志。
                    }
                }
                // 原始错误交给调用方处理，禁止记录含账号输入的 SQL 或连接字符串。
                throw;
            }
            finally
            {
                transaction?.Dispose();
                MySqlConnectionPool.ReleaseConnection(connection);
            }
        }

        /// <summary>
        /// 执行旧接口 SQL，仅查询成功时将读取器及连接租约交给调用方，其余路径统一归还
        /// </summary>
        /// <param name="reader">查询模式返回的数据读取器。</param>
        /// <param name="conn">查询成功时移交的数据库连接；其他路径租约已经归还，调用方不得重复归还。</param>
        /// <param name="SQLScript">待执行 SQL。</param>
        /// <param name="isGetReader">是否由调用方继续读取结果。</param>
        /// <returns>SQL 成功执行时返回 true；成功查询的读取器和连接须由调用方在 finally 中清理。</returns>
        public static bool RunSQL(ref MySqlDataReader reader, out MySqlConnection conn, string SQLScript,
            bool? isGetReader = false)
        {
            conn = MySqlConnectionPool.AcquireConnection();
            //连接获取失败时无法执行 SQL。
            if (conn == null)
            {
                UIMessage.SendUIMsg("RunSQL Error : mysql not connected!");
                return false;
            }

            bool transferred = false;
            MySqlCommand readerCommand = null;
            try
            {
                //非查询操作直接执行受影响行数接口，避免创建无用读取器。
                if (isGetReader != true)
                {
                    using (MySqlCommand command = new MySqlCommand(SQLScript, conn))
                    {
                        command.ExecuteNonQuery();
                    }
                    return true;
                }
                readerCommand = new MySqlCommand(SQLScript, conn);
                reader = readerCommand.ExecuteReader();
                //读取器异常关闭时立即释放当前连接。
                if (reader.IsClosed)
                {
                    UIMessage.SendUIMsg("RunSQL Error : reader closed!");
                    return false;
                }
                //查询模式由调用方在读取完成后关闭读取器并归还连接。
                transferred = true;
                return true;
            }
            catch (Exception ex)
            {
                UIMessage.SendUIMsg($"RunSQL Error: {ex.Message}");
                return false;
            }
            finally
            {
                if (!transferred)
                {
                    // 只有成功查询才能移交租约；关闭读取器或诊断日志异常也不能跳过归还。
                    try
                    {
                        reader?.Dispose();
                    }
                    finally
                    {
                        try
                        {
                            readerCommand?.Dispose();
                        }
                        finally
                        {
                            MySqlConnectionPool.ReleaseConnection(conn);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// 执行 SQL，并可返回单条插入生成的自增编号
        /// </summary>
        /// <param name="SQLScript">待执行 SQL。</param>
        /// <param name="returnLastInsertedId">是否返回当前命令生成的自增编号。</param>
        /// <returns>普通 SQL 返回影响行数，插入模式返回自增编号，失败返回非正值。</returns>
        public static int RunSQL(string SQLScript, bool returnLastInsertedId = false)
        {
            MySqlConnection conn = MySqlConnectionPool.AcquireConnection();
            if (conn == null)
            {
                // AcquireConnection返回null时已自动释放信号量，不需要再调用ReleaseConnection
                UIMessage.SendUIMsg("RunSQL Error: MySQL not connected!");
                return -2;
            }
            try
            {
                using (MySqlCommand cmd = new MySqlCommand(SQLScript, conn))
                {
                    //插入场景直接读取当前命令生成的自增编号，避免追加第二条查询。
                    if (returnLastInsertedId)
                    {
                        int affectedRows = cmd.ExecuteNonQuery();
                        long insertedId = cmd.LastInsertedId;
                        //插入成功且编号在实体整型范围内时返回数据库编号。
                        if (affectedRows > 0 && insertedId > 0 && insertedId <= int.MaxValue)
                        {
                            return (int)insertedId;
                        }
                        throw new InvalidOperationException("数据库未返回有效实体编号。");
                    }
                    return cmd.ExecuteNonQuery();
                }
            }
            catch (Exception e)
            {
                // 新服务端要求写入失败可观察，且不记录可能含认证数据的 SQL 正文。
                throw new InvalidOperationException("数据库写入失败。", e);
            }
            finally
            {
                MySqlConnectionPool.ReleaseConnection(conn);
            }
        }

        /// <summary>
        /// 执行无需返回影响行数的 SQL，并准确区分成功与异常
        /// </summary>
        /// <param name="sqlScript">待执行的 SQL 语句。</param>
        /// <returns>SQL 正常执行时返回 true，连接或执行异常时返回 false。</returns>
        public static bool ExecuteNonQuery(string sqlScript)
        {
            MySqlConnection connection = MySqlConnectionPool.AcquireConnection();
            //连接获取失败时无法执行 SQL。
            if (connection == null)
            {
                UIMessage.SendUIMsg("ExecuteNonQuery Error: MySQL not connected!");
                return false;
            }
            try
            {
                using (MySqlCommand command = new MySqlCommand(sqlScript, connection))
                {
                    command.ExecuteNonQuery();
                }
                return true;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("数据库命令执行失败。", ex);
            }
            finally
            {
                MySqlConnectionPool.ReleaseConnection(connection);
            }
        }

        /// <summary>
        /// 在同一连接中执行多值插入并返回首个自增编号和自增步长
        /// </summary>
        /// <param name="sqlScript">单条多值 INSERT 语句。</param>
        /// <param name="expectedRows">预期插入行数。</param>
        /// <param name="firstInsertedId">当前语句分配的首个自增编号。</param>
        /// <param name="autoIncrementStep">当前连接使用的自增步长。</param>
        /// <returns>影响行数和自增信息均有效时返回 true。</returns>
        public static bool RunBatchInsert(string sqlScript, int expectedRows, out long firstInsertedId,
            out long autoIncrementStep)
        {
            firstInsertedId = 0;
            autoIncrementStep = 0;
            MySqlConnection connection = MySqlConnectionPool.AcquireConnection();
            //连接获取失败时无法执行批量插入。
            if (connection == null)
            {
                return false;
            }
            try
            {
                AutoIncrementSettings settings = AutoIncrementSettingsCache.GetValue(connection, currentConnection =>
                {
                    using (MySqlCommand stepCommand = new MySqlCommand("SELECT @@auto_increment_increment",
                               currentConnection))
                    {
                        return new AutoIncrementSettings
                        {
                            Step = Convert.ToInt64(stepCommand.ExecuteScalar())
                        };
                    }
                });
                autoIncrementStep = settings.Step;
                //无效自增步长无法安全回填批量记录编号。
                if (autoIncrementStep <= 0)
                {
                    return false;
                }
                using (MySqlCommand command = new MySqlCommand(sqlScript, connection))
                {
                    int affectedRows = command.ExecuteNonQuery();
                    firstInsertedId = command.LastInsertedId;
                    //批量插入必须准确写入预期行数并取得有效首编号。
                    if (affectedRows != expectedRows || firstInsertedId <= 0)
                    {
                        return false;
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                UIMessage.SendUIMsg($"Mysql RunBatchInsert Error: {ex}");
                return false;
            }
            finally
            {
                MySqlConnectionPool.ReleaseConnection(connection);
            }
        }

        /// <summary>读取查询结果，可选择在连接、读取或字段转换失败时抛出异常。</summary>
        /// <typeparam name="T">结果实体或基础类型。</typeparam>
        /// <param name="query">待执行查询。</param>
        /// <param name="throwOnError">严格读取时传 true；默认保留旧接口的容错返回行为。</param>
        /// <returns>查询结果；严格模式失败不返回空集合或部分实体。</returns>
        public static List<T> Query<T>(string query, bool throwOnError = true)
        {
            MySqlConnection conn = MySqlConnectionPool.AcquireConnection();
            if (conn == null)
            {
                // AcquireConnection返回null时已自动释放信号量，不需要再调用ReleaseConnection
                UIMessage.SendUIMsg("Query Error: MySQL not connected!");
                // 严格调用必须区分连接失败与正常零行结果。
                if (throwOnError) throw new InvalidOperationException("MySQL 查询连接不可用。");
                return null;
            }
            List<T> resultList = new List<T>();
            try
            {
                using (MySqlCommand command = new MySqlCommand(query, conn))
                {
                    using (MySqlDataReader reader = command.ExecuteReader())
                    {
                        // 特殊处理：如果是基本类型（int, string等），直接读取第一列
                        if (typeof(T).IsPrimitive || typeof(T) == typeof(string) || typeof(T) == typeof(decimal))
                        {
                            while (reader.Read())
                            {
                                if (!reader.IsDBNull(0))
                                {
                                    T value = (T)Convert.ChangeType(reader.GetValue(0), typeof(T));
                                    resultList.Add(value);
                                }
                                else
                                {
                                    resultList.Add(default(T));
                                }
                            }
                        }
                        else
                        {
                            // 获取或创建字段映射缓存
                            var fieldMapping = _fieldMappingCache.GetOrAdd(typeof(T), type =>
                            {
                                var fields = type.GetFields(BindingFlags.IgnoreCase | BindingFlags.Public | BindingFlags.Instance);
                                return fields.ToDictionary(f => f.Name.ToLower(), f => f);
                            });
                            
                            // 获取或创建构造函数委托（比 Activator.CreateInstance 快10倍以上）
                            var constructor = (Func<T>)_constructorCache.GetOrAdd(typeof(T), type =>
                            {
                                var newExpr = Expression.New(type);
                                return Expression.Lambda<Func<T>>(newExpr).Compile();
                            });
                            
                            // 预先构建字段索引映射（仅在读取第一行前执行一次）
                            List<(int index, FieldInfo field)> fieldIndices = null;
                            
                            while (reader.Read())
                            {
                                // 第一次读取时构建映射
                                if (fieldIndices == null)
                                {
                                    fieldIndices = new List<(int, FieldInfo)>();
                                    for (int i = 0; i < reader.FieldCount; i++)
                                    {
                                        string fieldName = reader.GetName(i).ToLower();
                                        if (fieldMapping.TryGetValue(fieldName, out var field))
                                        {
                                            fieldIndices.Add((i, field));
                                        }
                                    }
                                }
                                
                                // 使用缓存的构造函数委托创建实例
                                T obj = constructor();

                                foreach (var (index, field) in fieldIndices)
                                {
                                    if (!reader.IsDBNull(index))
                                    {
                                        try
                                        {
                                            if (field.FieldType == typeof(byte[]))
                                            {
                                                // 特殊处理 BLOB 数据
                                                byte[] buffer = new byte[reader.GetBytes(index, 0, null, 0, int.MaxValue)];
                                                reader.GetBytes(index, 0, buffer, 0, buffer.Length);
                                                field.SetValue(obj, buffer);
                                            }
                                            else
                                            {
                                                object value = reader.GetValue(index);
                                                field.SetValue(obj, value);
                                            }
                                        }
                                        catch (Exception ex)
                                        {
                                            // 严格恢复不能把字段转换失败后的默认值当成有效存档。
                                            if (throwOnError) throw;
                                            //输出错误的字段名称，类型，当前值类型
                                            UIMessage.SendUIMsg($"Mysql Query SetValue Error: FieldName is {field.Name}, FieldType is {field.FieldType}, ValueType is {reader.GetValue(index).GetType()}, Error: {ex.Message}");
                                        }
                                    }
                                }

                                resultList.Add(obj);
                            }
                        }
                    }
                }
                return resultList;
            }
            catch(Exception e)
            {
                // 严格调用由上层统一处理失败，丢弃本次所有局部结果。
                if (throwOnError) throw;
                UIMessage.SendUIMsg("Mysql Query Error: " + query);
                UIMessage.SendUIMsg("Mysql Query Error: " + e);
                //throw e;
            }
            finally
            {
                // 成功、容错失败和严格异常均只归还一次连接。
                MySqlConnectionPool.ReleaseConnection(conn);
            }
            return resultList;
        }

        /// <summary>按运行时实体类型映射查询结果，保留旧接口记录错误并返回已读集合的行为。</summary>
        /// <param name="type">具有公开字段的实体类型。</param>
        /// <param name="query">由服务端构造的 SQL 查询。</param>
        /// <returns>成功映射的实体集合；连接获取异常仍会向上传递。</returns>
        public static List<dynamic> Query(Type type, string query)
        {
            MySqlConnection conn = MySqlConnectionPool.AcquireConnection();
            if (conn == null)
            {
                // AcquireConnection返回null时已自动释放信号量，不需要再调用ReleaseConnection
                UIMessage.SendUIMsg("Query Error: MySQL not connected!");
                return null;
            }
            List<dynamic> resultList = new List<dynamic>();
            
            try
            {
                // 获取或创建字段映射缓存
                var fieldMapping = _fieldMappingCache.GetOrAdd(type, t =>
                {
                    var fields = t.GetFields(BindingFlags.IgnoreCase | BindingFlags.Public | BindingFlags.Instance);
                    return fields.ToDictionary(f => f.Name.ToLower(), f => f);
                });
                
                // 获取或创建构造函数委托（比 Activator.CreateInstance 快10倍以上）
                var constructor = _constructorCacheObject.GetOrAdd(type, t =>
                {
                    var newExpr = Expression.New(t);
                    return Expression.Lambda<Func<object>>(newExpr).Compile();
                });
                
                using (MySqlCommand command = new MySqlCommand(query, conn))
                {
                    using (MySqlDataReader reader = command.ExecuteReader())
                    {
                        // 预先构建字段索引映射
                        List<(int index, FieldInfo field)> fieldIndices = null;
                        
                        while (reader.Read())
                        {
                            // 第一次读取时构建映射
                            if (fieldIndices == null)
                            {
                                fieldIndices = new List<(int, FieldInfo)>();
                                for (int i = 0; i < reader.FieldCount; i++)
                                {
                                    string fieldName = reader.GetName(i).ToLower();
                                    if (fieldMapping.TryGetValue(fieldName, out var field))
                                    {
                                        fieldIndices.Add((i, field));
                                    }
                                }
                            }
                            
                            // 使用缓存的构造函数委托创建实例
                            dynamic obj = constructor();

                            foreach (var (index, field) in fieldIndices)
                            {
                                if (!reader.IsDBNull(index))
                                {
                                    try
                                    {
                                        if (field.FieldType == typeof(byte[]))
                                        {
                                            // 特殊处理 BLOB 数据
                                            byte[] buffer = new byte[reader.GetBytes(index, 0, null, 0, int.MaxValue)];
                                            reader.GetBytes(index, 0, buffer, 0, buffer.Length);
                                            field.SetValue(obj, buffer);
                                        }
                                        else
                                        {
                                            object value = reader.GetValue(index);
                                            field.SetValue(obj, value);
                                        }
                                    }
                                    catch (Exception ex)
                                    {
                                        UIMessage.SendUIMsg($"Mysql Query SetValue Error: FieldName is {field.Name}, FieldType is {field.FieldType}, ValueType is {reader.GetValue(index).GetType()}, Error: {ex.Message}");
                                    }
                                }
                            }

                            resultList.Add(obj);
                        }
                    }
                }
                MySqlConnectionPool.ReleaseConnection(conn);
            }
            catch (Exception e)
            {
                MySqlConnectionPool.ReleaseConnection(conn);
                UIMessage.SendUIMsg("Mysql Query Error: " + query);
                UIMessage.SendUIMsg("Mysql Query Error: " + e);
            }
            
            return resultList;
        }

        /// <summary>
        /// 在一次查询中读取嵌套实体及其父级外键
        /// </summary>
        /// <param name="type">嵌套实体类型。</param>
        /// <param name="query">包含父级外键列的查询语句。</param>
        /// <param name="foreignKeyName">父级外键列名称。</param>
        /// <param name="throwOnError">严格读取时传 true；默认保留旧接口的容错返回行为。</param>
        /// <returns>按数据库行顺序返回父级编号与实体；严格模式失败不返回部分结果。</returns>
        public static List<(int ForeignKey, object Item)> QueryWithForeignKey(Type type, string query,
            string foreignKeyName, bool throwOnError = false)
        {
            List<(int ForeignKey, object Item)> results = new List<(int ForeignKey, object Item)>();
            MySqlConnection connection = MySqlConnectionPool.AcquireConnection();
            //连接获取失败时返回空结果并保留错误日志。
            if (connection == null)
            {
                UIMessage.SendUIMsg("QueryWithForeignKey Error: MySQL not connected!");
                // 连接失败不能冒充没有子表数据。
                if (throwOnError) throw new InvalidOperationException("MySQL 子表查询连接不可用。");
                return results;
            }
            try
            {
                Dictionary<string, FieldInfo> fieldMapping = _fieldMappingCache.GetOrAdd(type, targetType =>
                {
                    FieldInfo[] fields = targetType.GetFields(BindingFlags.IgnoreCase | BindingFlags.Public |
                                                               BindingFlags.Instance);
                    return fields.ToDictionary(field => field.Name.ToLowerInvariant(), field => field);
                });
                Func<object> constructor = _constructorCacheObject.GetOrAdd(type, targetType =>
                {
                    NewExpression newExpression = Expression.New(targetType);
                    return Expression.Lambda<Func<object>>(newExpression).Compile();
                });
                using (MySqlCommand command = new MySqlCommand(query, connection))
                using (MySqlDataReader reader = command.ExecuteReader())
                {
                    int foreignKeyIndex = reader.GetOrdinal(foreignKeyName);
                    List<(int Index, FieldInfo Field)> fieldIndices = new List<(int Index, FieldInfo Field)>();
                    for (int index = 0; index < reader.FieldCount; index++)
                    {
                        string fieldName = reader.GetName(index).ToLowerInvariant();
                        //数据库列存在对应实体字段时才参与反射赋值。
                        if (fieldMapping.TryGetValue(fieldName, out FieldInfo field))
                        {
                            fieldIndices.Add((index, field));
                        }
                    }
                    while (reader.Read())
                    {
                        //缺少父级编号的异常行不能挂载到任何实体。
                        if (reader.IsDBNull(foreignKeyIndex))
                        {
                            // 严格恢复不能静默丢弃无法挂载的子表行。
                            if (throwOnError) throw new InvalidOperationException($"子表外键为空：{foreignKeyName}");
                            continue;
                        }
                        object item = constructor();
                        foreach ((int index, FieldInfo field) in fieldIndices)
                        {
                            //数据库空值保持实体字段的默认值。
                            if (reader.IsDBNull(index))
                            {
                                continue;
                            }
                            try
                            {
                                //二进制字段需要按实际长度完整读取。
                                if (field.FieldType == typeof(byte[]))
                                {
                                    byte[] buffer = new byte[reader.GetBytes(index, 0, null, 0, int.MaxValue)];
                                    reader.GetBytes(index, 0, buffer, 0, buffer.Length);
                                    field.SetValue(item, buffer);
                                }
                                else
                                {
                                    field.SetValue(item, reader.GetValue(index));
                                }
                            }
                            catch (Exception ex)
                            {
                                // 字段赋值失败必须使整个严格对象图恢复失败。
                                if (throwOnError) throw;
                                UIMessage.SendUIMsg($"Mysql QueryWithForeignKey SetValue Error: FieldName is {field.Name}, FieldType is {field.FieldType}, ValueType is {reader.GetValue(index).GetType()}, Error: {ex.Message}");
                            }
                        }
                        results.Add((Convert.ToInt32(reader.GetValue(foreignKeyIndex)), item));
                    }
                }
            }
            catch (Exception ex)
            {
                // 严格异常向上传递，由调用方保留未就绪状态并重试。
                if (throwOnError) throw;
                UIMessage.SendUIMsg("Mysql QueryWithForeignKey Error: " + query);
                UIMessage.SendUIMsg("Mysql QueryWithForeignKey Error: " + ex);
            }
            finally
            {
                MySqlConnectionPool.ReleaseConnection(connection);
            }
            return results;
        }

        /// <summary>将查询首行映射到指定实体，保留旧接口读取失败时返回 null 的行为。</summary>
        /// <param name="type">具有公开字段的实体类型。</param>
        /// <param name="query">由服务端构造的 SQL 查询。</param>
        /// <returns>首行实体；无结果或读取失败时为 null，连接获取异常仍会向上传递。</returns>
        public static object QueryOne(Type type, string query)
        {
            MySqlConnection conn = MySqlConnectionPool.AcquireConnection();
            if (conn == null)
            {
                // AcquireConnection返回null时已自动释放信号量，不需要再调用ReleaseConnection
                UIMessage.SendUIMsg("QueryWithReader Error: MySQL not connected!");
                return null;
            }
            object result = null;
            try
            {
                using (MySqlCommand command = new MySqlCommand(query, conn))
                {
                    using (MySqlDataReader reader = command.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            object obj = Activator.CreateInstance(type);

                            for (int i = 0; i < reader.FieldCount; i++)
                            {
                                string fieldName = reader.GetName(i);
                                var property = type.GetField(fieldName, BindingFlags.IgnoreCase | BindingFlags.Public | BindingFlags.Instance);

                                if (property != null && !reader.IsDBNull(i))
                                {
                                    object value = reader.GetValue(i);
                                    property.SetValue(obj, value);
                                }
                            }

                            result = obj;
                            break;
                        }
                    }
                }
                MySqlConnectionPool.ReleaseConnection(conn);
            }
            catch (Exception e)
            {
                MySqlConnectionPool.ReleaseConnection(conn);
                UIMessage.SendUIMsg("Mysql QueryOne Error: " + query);
                UIMessage.SendUIMsg("Mysql QueryOne Error: " + e);
            }
            return result;
        }

        /// <summary>
        /// 执行查询，并返回查询返回的结果集中第一行的第一列。忽略额外的列或行。
        /// </summary>
        /// <param name="table"></param>
        /// <returns>0失败，1不存在，2存在</returns>
        public static int CheckTable(string table)
        {
            string cacheKey = MySqlConnectionPool.CurrentDatabaseCacheKey + "|" + table;
            if (tableStateCache.TryGetValue(cacheKey, out int cached))
                return cached;
            MySqlConnection conn = MySqlConnectionPool.AcquireConnection();
            if (conn == null)
            {
                // AcquireConnection返回null时已自动释放信号量，不需要再调用ReleaseConnection
                UIMessage.SendUIMsg("CheckTable Error: MySQL not connected!");
                return 0;
            }
    
            try
            {
                // 检查表是否存在
                int state;
                using (MySqlCommand command = new MySqlCommand($"SHOW TABLES LIKE '{table}'", conn))
                {
                    //查询不到表名时返回不存在状态。
                    state = command.ExecuteScalar() == null ? 1 : 2;
                }
                tableStateCache[cacheKey] = state;
                return state;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("无法读取数据表元信息。", ex);
            }
            finally
            {
                MySqlConnectionPool.ReleaseConnection(conn);
            }
        }

        /// <summary>建表成功后直接登记状态，省去同一次初始化中的重复元数据查询。</summary>
        public static void MarkTableExists(string table) =>
            tableStateCache[MySqlConnectionPool.CurrentDatabaseCacheKey + "|" + table] = 2;

        /// <summary>
        /// 查询某表某字段的值，失败0，不存在1，存在2，条件值a='1'，a>1，a<1，无需写where
        /// </summary>
        /// <param name="Table">旧接口使用的表名。</param>
        /// <param name="FieldName">读取的字段名。</param>
        /// <param name="Condvalue">不含 WHERE 的查询条件。</param>
        /// <param name="BackValue">首行字段内容；空字符串沿旧约定转换为 NULL。</param>
        /// <returns>SQL 执行失败返回0，无记录返回1，有记录返回2；读取异常向调用方传播。</returns>
        public static int SelectData(string Table, string FieldName, string Condvalue, ref string BackValue)
        {
            MySqlDataReader reader = null;
            if (!RunSQL(ref reader, out MySqlConnection conn, "Select " + FieldName + " from " + Table + " where " + Condvalue, true))
                return 0;
            // 只有成功移交的查询租约由本方法归还；RunSQL失败已自行清理。
            try
            {
                if (reader.Read())
                {
                    BackValue = reader.GetString(FieldName);
                    BackValue = (BackValue == "") ? "NULL" : BackValue;
                    return 2;
                }
                return 1;
            }
            finally
            {
                CloseQuery(reader, conn);
            }
        }

        /// <summary>
        /// 完整语句查询某表,返回List查询结果，失败0，不存在1，存在2，RetData返回一个List，按每行一个成员，每行用逗号分隔
        /// </summary>
        /// <param name="SqlScript">旧接口完整查询语句。</param>
        /// <param name="RetData">逐行追加的逗号分隔字段结果。</param>
        /// <param name="row">成功读取后的行数；SQL 执行失败时保留原值。</param>
        /// <returns>SQL 执行失败返回0，无记录返回1，有记录返回2；读取异常向调用方传播。</returns>
        public static int SelectPro(string SqlScript, ref List<string> RetData, ref int row)
        {
            MySqlDataReader reader = null;
            if (!RunSQL(ref reader, out MySqlConnection conn, SqlScript, true))
                return 0;
            try
            {
                string LineData = "";
                int j = 0;
                while (reader.Read())//判断是否有数据--//读取一行记录
                {
                    LineData = "";
                    for (int i = 0; i < reader.FieldCount; i++)
                    {
                        string FieldValue = reader.GetString(i);
                        if (FieldValue == "") { FieldValue = "NULL"; }
                        LineData = (LineData == "") ? FieldValue : LineData + "," + FieldValue;
                    }
                    RetData.Add(LineData);
                    j++;
                }
                row = j;
                return (j == 0) ? 1 : 2;
            }
            finally
            {
                CloseQuery(reader, conn);
            }
        }

        /// <summary>
        /// 根据条件查询数据数量
        /// </summary>
        /// <param name="tableName">旧接口使用的表名。</param>
        /// <param name="Condvalue">不含 WHERE 的查询条件。</param>
        /// <returns>查询数量；SQL 执行失败或无字段返回0，读取异常向调用方传播。</returns>
        public static int GetCount(string tableName, string Condvalue)
        {
            MySqlDataReader reader = null;
            int ret = 0;
            string query = $"SELECT COUNT(*) FROM {tableName} WHERE {Condvalue}";
            if (!RunSQL(ref reader, out MySqlConnection conn, query, true))
                return ret;
            try
            {
                reader.Read();
                if (reader.FieldCount > 0)
                {
                    ret = reader.GetInt32(0);
                }
                return ret;
            }
            finally
            {
                CloseQuery(reader, conn);
            }
        }

        /// <summary>关闭已移交的查询读取器，并保证关闭异常也只归还一次连接租约。</summary>
        /// <param name="reader">RunSQL 成功返回的读取器。</param>
        /// <param name="connection">对应的尚未归还连接。</param>
        private static void CloseQuery(MySqlDataReader reader, MySqlConnection connection)
        {
            try
            {
                reader?.Dispose();
            }
            finally
            {
                // 读取、字段转换及读取器关闭均可能抛异常，租约归还不能被跳过。
                MySqlConnectionPool.ReleaseConnection(connection);
            }
        }

        /// <summary>
        /// 更新某表，被更新的语句（字段=1,字段2='1'）无需set,条件值 a='1' a>1 a<1 无需写where
        /// </summary>
        public static bool Update(string Table, string sUpData, string Condvalue)
        {
            MySqlDataReader reader = null;
            return RunSQL(ref reader, out MySqlConnection conn, "update " + Table + " set " + sUpData + " where " + Condvalue, false);
        }

        /// <summary>
        /// 更新某表，参数：更新的语句
        /// </summary>
        public static bool Update(string SqlScript)
        {
            MySqlDataReader reader = null;
            return RunSQL(ref reader, out MySqlConnection conn, SqlScript, false);
        }

        /// <summary>
        /// 删除某表数据，条件值 a='1' a>1 a<1 无需写where
        /// </summary>
        public static bool Delete(string Table, string Condvalue)
        {
            MySqlDataReader reader = null;
            return RunSQL(ref reader, out MySqlConnection conn, "Delete from " + Table + " where " + Condvalue, false);
        }

        /// <summary>
        /// 删除某表数据，参数：删除语句
        /// </summary>
        public static bool Delete(string SqlScript)
        {
            MySqlDataReader reader = null;
            return RunSQL(ref reader, out MySqlConnection conn, SqlScript, false);
        }

        /// <summary>
        /// 插入数据，参数：插入语句
        /// </summary>
        public static bool Insert(string SqlScript)
        {
            MySqlDataReader reader = null;
            return RunSQL(ref reader, out MySqlConnection conn, SqlScript, false);
        }
    }
}
