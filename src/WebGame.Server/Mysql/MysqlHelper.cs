#nullable disable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using WebGame.Server;
using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Globalization;
using MySql.Data.MySqlClient;

//using Microsoft.EntityFrameworkCore; //这个库似乎也可以实现以下部分功能

namespace WebGame.Server
{
    public static class MysqlHelpers
    {
        // 反射缓存
        private static readonly ConcurrentDictionary<Type, FieldInfo[]> _fieldCache = new();
        // 表锁缓存
        private static readonly ConcurrentDictionary<string, object> _tableLocks = new();
        // FieldInfo访问委托缓存（性能优化：避免每次反射调用GetValue）
        private static readonly ConcurrentDictionary<FieldInfo, Func<object, object>> _fieldGetterCache = new();
        // Id字段缓存（性能优化：快速获取对象ID）
        private static readonly ConcurrentDictionary<Type, FieldInfo> _idFieldCache = new();
        
        // SQL模板缓存（性能优化：避免重复生成相同的SQL结构）
        private static readonly ConcurrentDictionary<string, SqlTemplate> _sqlTemplateCache = new();
        
        // 表存在性缓存（性能优化：避免重复检查表是否存在）
        private static readonly ConcurrentDictionary<string, bool> _tableExistsCache = new();
        
        // 表创建完成标记（性能优化：避免重复创建表结构）
        private static readonly ConcurrentDictionary<string, bool> _tableCreatedCache = new();

        // 已核验的父键索引缓存：静态结构的元数据无需每次开服重复查询 information_schema。
        private static readonly ConcurrentDictionary<string, bool> _foreignKeyIndexCache = new();

        // 对象构造函数委托缓存（泛型版本）
        private static readonly ConcurrentDictionary<Type, Delegate> _constructorCache = new();
        private const int MAX_BATCH_SIZE = 400; // 每批最多400条；单条语句提交开销远大于行本身
        
        /// <summary>
        /// SQL 模板结构
        /// </summary>
        private class SqlTemplate
        {
            public FieldInfo[] ValidFields { get; set; }
            public string InsertTemplate { get; set; }
            public string UpdateTemplate { get; set; }
            public string ColumnNames { get; set; }
        }

        /// <summary>
        /// MySQL 表字段元数据
        /// </summary>
        private class MysqlColumnInfo
        {
            public string Field;
            public string Type;
        }

        /// <summary>
        /// 按对象引用比较嵌套实体
        /// </summary>
        private sealed class ObjectReferenceComparer : IEqualityComparer<object>
        {
            public static readonly ObjectReferenceComparer Instance = new();

            /// <summary>
            /// 判断两个实体是否为同一个对象实例
            /// </summary>
            /// <param name="x">第一个实体。</param>
            /// <param name="y">第二个实体。</param>
            /// <returns>两个参数引用同一实例时返回 true。</returns>
            public bool Equals(object x, object y)
            {
                return ReferenceEquals(x, y);
            }

            /// <summary>
            /// 获取不受实体值相等实现影响的引用哈希码
            /// </summary>
            /// <param name="obj">目标实体。</param>
            /// <returns>当前对象实例的引用哈希码。</returns>
            public int GetHashCode(object obj)
            {
                return RuntimeHelpers.GetHashCode(obj);
            }
        }

        /// <summary>缓存实体公开字段，并排除标记为不持久化的字段。</summary>
        /// <param name="type">需要映射的实体类型。</param>
        /// <returns>可供数据库映射使用的公开实例字段。</returns>
        private static FieldInfo[] GetTypeFields(Type type)
        {
            return _fieldCache.GetOrAdd(type, t => t.GetFields(BindingFlags.Public | BindingFlags.Instance)
                .Where(m => m.MemberType != MemberTypes.Method && 
                        m.Name != ".ctor" && 
                        m.GetCustomAttribute<IgnoreFieldMysqlAttribute>() == null)
                .ToArray());
        }

        /// <summary>取得当前数据库内指定表共用的结构与写入互斥对象。</summary>
        /// <param name="tableName">数据表名称。</param>
        /// <returns>同一数据库和表名称对应的互斥对象。</returns>
        private static object GetTableLock(string tableName)
        {
            return _tableLocks.GetOrAdd(GetTableCacheKey(tableName), _ => new object());
        }

        /// <summary>
        /// 获取按当前数据库隔离的表缓存键
        /// </summary>
        /// <param name="tableName">数据表名称。</param>
        /// <returns>包含当前数据库标识的缓存键。</returns>
        private static string GetTableCacheKey(string tableName)
        {
            return $"{MySqlConnectionPool.CurrentDatabaseCacheKey}|{tableName}";
        }

        /// <summary>
        /// 保存类的实体数据到数据库，支持：自动创建表，实体类名=表名，数据存在则更新，不存在则添加
        /// 【优化版】使用 UPSERT 和批量操作，性能提升 10-100 倍
        /// </summary>
        /// <typeparam name="T">欲保存的类结构</typeparam>
        /// <param name="obj">欲保存的类实体</param>
        public static void SaveEntity<T>(T obj)
        {
            try
            {
                string tableName = typeof(T).Name;
                // 检查表是否存在，不存在则创建表
                CreateTableIfNotExists<T>(tableName);

                // 获取字段信息
                var members = GetTypeFields(typeof(T));
                // 获取主表Id
                int mainId = GetObjectId(obj);
                
                // 优化1：使用 UPSERT 代替先查询再插入/更新
                // 优化2：使用 SQL 模板缓存加速 SQL 生成
                if (mainId > 0)
                {
                    // 已有ID，执行更新（使用缓存）
                    string updateSql = GenerateUpdateSqlCached(obj, typeof(T), tableName, members, mainId);
                    Mysql.RunSQL(updateSql);
                }
                else
                {
                    // 新记录，执行插入（使用缓存）
                    string insertSql = GenerateInsertSqlCached(obj, typeof(T), tableName, members);
                    lock (GetTableLock(tableName))
                    {
                        mainId = Mysql.RunSQL(insertSql, true); // 执行插入语句，返回自增Id
                        if(mainId > 0)
                        {
                            SetFieldValue_Int(obj, "Id", mainId); // 设置主表插入后的自增Id
                        }
                        else
                        {
                            throw new InvalidOperationException($"实体 {tableName} 未取得有效编号。");
                        }
                    }
                }

                // 优化2：处理嵌套结构 - 不再查询完整对象，改为批量操作
                foreach (var member in members.Where(m => !IsSimpleType(m.FieldType)))
                {
                    HandleNestedStructureOptimized(obj, tableName, mainId, member);
                }
            }
            catch (Exception ex)
            {
                // 新服务端不得把保存失败伪装成成功，也不把实体正文写入日志。
                throw new InvalidOperationException($"实体 {typeof(T).Name} 保存失败。", ex);
            }
        }

        /// <summary>
        /// 【优化版】处理嵌套结构 - 使用批量操作和智能删除
        /// </summary>
        private static void HandleNestedStructureOptimized<T>(T obj, string tableName, int mainId, FieldInfo member)
        {
            if (mainId == 0) return; // 主表ID为0，无法保存嵌套数据
            
            string nestedTableName = $"{tableName}_{member.Name}";
            
            // 判断是否是List类型
            if (IsListType(member.FieldType))
            {
                // 批量处理List类型
                HandleListStructureOptimized(obj, tableName, mainId, member, nestedTableName);
            }
            else
            {
                // 处理单个嵌套对象
                HandleSingleStructureOptimized(obj, tableName, mainId, member, nestedTableName);
            }
        }
        
        /// <summary>
        /// 【优化版】批量处理List嵌套结构
        /// 【并发安全】DELETE 操作使用表锁保护
        /// </summary>
        private static void HandleListStructureOptimized<T>(T obj, string tableName, int mainId, FieldInfo member, string nestedTableName)
        {
            Type elementType = member.FieldType.GetGenericArguments()[0];
            var list = ((IEnumerable)member.GetValue(obj))?.Cast<object>().ToList();
            
            if (list == null || list.Count == 0)
            {
                // List为空时递归删除所有旧列表项，避免多层嵌套数据残留
                List<int> staleIds = Mysql.Query<int>(
                    $"SELECT Id FROM {nestedTableName} WHERE {tableName}_Id = {mainId}").Where(id => id > 0).ToList();
                if (staleIds.Count != 0)
                {
                    DeleteEntityCascadeIds(nestedTableName, elementType, staleIds);
                    lock (GetTableLock(nestedTableName))
                        foreach (string inClause in IdInClauses(staleIds))
                            Mysql.RunSQL($"DELETE FROM {nestedTableName} WHERE Id IN ({inClause})");
                }
                return;
            }
            
            var fields = GetTypeFields(elementType);
            
            // 优化：收集当前List中所有对象的ID
            var currentIds = new HashSet<int>();
            var itemsToSave = new List<(object item, int id)>();
            
            foreach (var item in list)
            {
                int itemId = GetObjectId(item);
                currentIds.Add(itemId);
                itemsToSave.Add((item, itemId));
            }
            
            // 🔒 DELETE 操作加表锁：保护 查询-删除 的原子性
            lock (GetTableLock(nestedTableName))
            {
                // 优化：只查询数据库中的ID列表（而非完整对象）
                string queryIdsSql = $"SELECT Id FROM {nestedTableName} WHERE {tableName}_Id = {mainId}";
                var dbIds = Mysql.Query<int>(queryIdsSql).ToHashSet(); // 将查询结果转换为 HashSet，以提高查找效率
                
                // 找出需要删除的ID
                // 这是 LINQ 的 Except（集合差集运算）方法，用于找出在 dbIds 中存在，但在 currentIds 中不存在的元素。
                var idsToDelete = dbIds.Except(currentIds).Where(id => id > 0).ToList();
                if (idsToDelete.Count != 0)
                {
                    //删除旧列表项前先按集合清理其子表，避免多层嵌套数据残留
                    DeleteEntityCascadeIds(nestedTableName, elementType, idsToDelete);
                    foreach (string inClause in IdInClauses(idsToDelete))
                        Mysql.RunSQL($"DELETE FROM {nestedTableName} WHERE Id IN ({inClause})");
                }
            }
            
            // 批量保存/更新对象（INSERT/UPDATE 操作有自己的锁保护）
            BatchSaveNestedItems(itemsToSave, nestedTableName, fields, mainId, tableName);
        }
        
        /// <summary>
        /// 【优化版】处理单个嵌套对象
        /// </summary>
        private static void HandleSingleStructureOptimized<T>(T obj, string tableName, int mainId, FieldInfo member, string nestedTableName)
        {
            var nestedObj = member.GetValue(obj);
            if (nestedObj != null)
            {
                var fields = GetTypeFields(member.FieldType);
                int itemId = GetObjectId(nestedObj);
                
                // 使用 INSERT ... ON DUPLICATE KEY UPDATE 实现 UPSERT
                SaveNestedItemOptimized(nestedObj, nestedTableName, fields, mainId, tableName, itemId);
            }
        }
        
        /// <summary>
        /// 【优化版】批量保存嵌套对象 - 减少数据库往返次数，使用SQL模板缓存
        /// 【并发安全】INSERT 操作使用表锁保护
        /// 支持多层嵌套（递归处理子嵌套结构）
        /// </summary>
        private static void BatchSaveNestedItems(List<(object item, int id)> items, string nestedTableName, 
            FieldInfo[] fields, int mainId, string tableName)
        {
            //空列表没有需要保存的嵌套记录。
            if (items.Count == 0)
            {
                return;
            }
            
            Type itemType = items[0].item.GetType();
            List<object> existingItems = [];
            List<object> pendingInsertItems = [];
            
            foreach (var (item, itemId) in items)
            {
                //已有数据库编号的记录进入更新批次。
                if (itemId > 0)
                {
                    existingItems.Add(item);
                }
                else
                {
                    pendingInsertItems.Add(item);
                }
            }

            //已有记录使用单条多值 UPSERT，避免 InnoDB 为每行 UPDATE 单独提交事务。
            if (!UpsertExistingNestedItemsInBatches(existingItems, itemType, nestedTableName, fields, mainId,
                    tableName))
            {
                throw new InvalidOperationException($"子表 {nestedTableName} 更新失败。");
            }

            //新增记录必须在同一进程表锁内重新确认并批量分配自增编号。
            if (pendingInsertItems.Count > 0)
            {
                lock (GetTableLock(nestedTableName))
                {
                    List<object> insertItems = [];
                    List<object> changedItems = [];
                    HashSet<object> insertItemReferences = new(ObjectReferenceComparer.Instance);
                    foreach (object item in pendingInsertItems)
                    {
                        int currentId = GetObjectId(item);
                        //其他保存流程已经插入该对象时改为更新。
                        if (currentId > 0)
                        {
                            changedItems.Add(item);
                            continue;
                        }
                        //同一个对象引用重复出现在列表中时只允许插入一次。
                        if (!insertItemReferences.Add(item))
                        {
                            continue;
                        }
                        insertItems.Add(item);
                    }
                    //锁等待期间已完成插入的记录统一使用多值 UPSERT 更新。
                    if (!UpsertExistingNestedItemsInBatches(changedItems, itemType, nestedTableName, fields, mainId,
                            tableName))
                    {
                        throw new InvalidOperationException($"子表 {nestedTableName} 并发更新失败。");
                    }
                    //仍未持久化的新记录按固定批次执行多值插入。
                    if (!InsertNestedItemsInBatches(insertItems, itemType, nestedTableName, fields, mainId, tableName))
                    {
                        throw new InvalidOperationException($"子表 {nestedTableName} 插入失败。");
                    }
                }
            }
            
            var nestedFields = fields.Where(f => !IsSimpleType(f.FieldType)).ToArray();
            //当前元素包含下一层结构时，在父级编号回填后继续递归保存。
            if (nestedFields.Length != 0)
            {
                foreach (FieldInfo subMember in nestedFields)
                {
                    //全新编号的子表可以跨父级合成多值插入，避免每个父行单独往返。
                    if (TryBatchInsertChildrenAcrossParents(items, nestedTableName, subMember))
                        continue;
                    foreach (var (item, _) in items)
                    {
                        int currentId = GetObjectId(item);
                        //父级记录保存失败时不能继续写入失去归属的子结构。
                        if (currentId <= 0)
                        {
                            continue;
                        }
                        HandleNestedStructureOptimized(item, nestedTableName, currentId, subMember);
                    }
                }
            }
        }

        /// <summary>把本层所有父行的全新子实体合成多值插入，并回填数据库编号。</summary>
        /// <param name="items">已取得编号的父行。</param>
        /// <param name="parentTableName">父表名称。</param>
        /// <param name="member">嵌套子字段。</param>
        /// <returns>存在尚未持久化的子实体并已完成批量写入时返回 true。</returns>
        private static bool TryBatchInsertChildrenAcrossParents(List<(object item, int id)> items,
            string parentTableName, FieldInfo member)
        {
            bool isList = IsListType(member.FieldType);
            Type childType = isList ? member.FieldType.GetGenericArguments()[0] : member.FieldType;
            List<(object Item, int ParentId)> children = [];
            HashSet<object> seen = new(ObjectReferenceComparer.Instance);
            List<int> parentIds = [];
            foreach (var (item, _) in items)
            {
                int parentId = GetObjectId(item);
                //父级编号缺失时退回逐行流程，不写入失去归属的子结构。
                if (parentId <= 0) return false;
                parentIds.Add(parentId);
                if (!isList)
                {
                    object? child = member.GetValue(item);
                    //空子实体或已落库子实体都交回原流程处理更新与撤销。
                    if (child is null || GetObjectId(child) > 0) return false;
                    children.Add((child, parentId));
                    continue;
                }
                if (member.GetValue(item) is not IEnumerable list) return false;
                foreach (object? child in list)
                {
                    //已落库子实体需要逐行比对撤销，交回原流程。
                    if (child is null || GetObjectId(child) > 0) return false;
                    //同一实例重复出现时只写入一次，与逐行流程口径一致。
                    if (!seen.Add(child)) continue;
                    children.Add((child, parentId));
                }
            }
            if (children.Count == 0) return false;
            string childTableName = $"{parentTableName}_{member.Name}";
            FieldInfo[] childFields = GetTypeFields(childType);
            SqlTemplate template = GetOrCreateSqlTemplate(childType, childTableName, childFields, parentTableName, true);
            //与其他保存流程共用同一子表锁，自增编号回填口径保持一致。
            lock (GetTableLock(childTableName))
            {
                for (int offset = 0; offset < children.Count; offset += MAX_BATCH_SIZE)
                {
                    List<(object Item, int ParentId)> batch = children.GetRange(offset,
                        Math.Min(MAX_BATCH_SIZE, children.Count - offset));
                    string valueClauses = string.Join(", ", batch.Select(entry =>
                        GenerateInsertValueClause(entry.Item, template, parentTableName, entry.ParentId)));
                    if (!Mysql.RunBatchInsert(template.InsertTemplate + valueClauses, batch.Count,
                            out long firstInsertedId, out long autoIncrementStep))
                        throw new InvalidOperationException($"子表 {childTableName} 批量插入失败。");
                    for (int index = 0; index < batch.Count; index++)
                    {
                        long insertedId = firstInsertedId + index * autoIncrementStep;
                        if (insertedId <= 0 || insertedId > int.MaxValue)
                            throw new InvalidOperationException($"子表 {childTableName} 未取得有效编号。");
                        SetFieldValue_Int(batch[index].Item, "Id", (int)insertedId);
                    }
                }
            }
            //列表子表要撤掉父行下不属于本轮的旧子行，避免再次保存残留重复项。
            if (isList)
            {
                HashSet<int> kept = children.Select(entry => GetObjectId(entry.Item)).ToHashSet();
                foreach (string parents in IdInClauses(parentIds))
                {
                    List<int> stale = Mysql.Query<int>(
                            $"SELECT Id FROM {childTableName} WHERE {parentTableName}_Id IN ({parents})")
                        .Where(id => id > 0 && !kept.Contains(id)).ToList();
                    if (stale.Count == 0) continue;
                    DeleteEntityCascadeIds(childTableName, childType, stale);
                    lock (GetTableLock(childTableName))
                        foreach (string inClause in IdInClauses(stale))
                            Mysql.RunSQL($"DELETE FROM {childTableName} WHERE Id IN ({inClause})");
                }
            }
            //更深层子结构在该子实体取得编号后继续递归保存。
            var deeperFields = childFields.Where(f => !IsSimpleType(f.FieldType)).ToArray();
            if (deeperFields.Length != 0)
                foreach (var (child, _) in children)
                {
                    int childId = GetObjectId(child);
                    if (childId <= 0) continue;
                    foreach (FieldInfo deeper in deeperFields)
                        HandleNestedStructureOptimized(child, childTableName, childId, deeper);
                }
            return true;
        }

        /// <summary>
        /// 将已有嵌套记录按固定数量执行单语句多值 UPSERT
        /// </summary>
        /// <param name="items">已具备数据库编号的嵌套对象。</param>
        /// <param name="itemType">嵌套对象类型。</param>
        /// <param name="nestedTableName">嵌套表名称。</param>
        /// <param name="fields">嵌套对象字段。</param>
        /// <param name="mainId">父记录数据库编号。</param>
        /// <param name="tableName">父表名称。</param>
        /// <returns>全部批次正常执行时返回 true。</returns>
        private static bool UpsertExistingNestedItemsInBatches(List<object> items, Type itemType,
            string nestedTableName, FieldInfo[] fields, int mainId, string tableName)
        {
            //没有已有记录时无需执行更新。
            if (items.Count == 0)
            {
                return true;
            }
            //无效父级编号不能用于写入嵌套记录。
            if (mainId <= 0)
            {
                return false;
            }
            SqlTemplate template = GetOrCreateSqlTemplate(itemType, nestedTableName, fields, tableName, true);
            string valueColumns = string.Join(", ", template.ValidFields.Select(field => $"`{field.Name}`"));
            string parentColumn = $"{tableName}_Id";
            string insertColumns = string.IsNullOrEmpty(valueColumns)
                ? $"`Id`, `{parentColumn}`"
                : $"`Id`, {valueColumns}, `{parentColumn}`";
            List<string> updateClauses = template.ValidFields
                .Select(field => $"`{field.Name}` = IF(`{parentColumn}` = VALUES(`{parentColumn}`), " +
                                 $"VALUES(`{field.Name}`), `{field.Name}`)")
                .ToList();
            //父键保持原值，防止异常内存编号将其他父记录的数据改换归属。
            updateClauses.Add($"`{parentColumn}` = `{parentColumn}`");

            for (int offset = 0; offset < items.Count; offset += MAX_BATCH_SIZE)
            {
                List<object> batch = items.GetRange(offset, Math.Min(MAX_BATCH_SIZE, items.Count - offset));
                string valueClauses = string.Join(", ", batch.Select(item =>
                    GenerateUpsertValueClause(item, template, mainId)));
                string sql = $"INSERT INTO `{nestedTableName}` ({insertColumns}) VALUES {valueClauses} " +
                             $"ON DUPLICATE KEY UPDATE {string.Join(", ", updateClauses)}";
                //任一批次异常时停止当前嵌套表的后续保存。
                if (!Mysql.ExecuteNonQuery(sql))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// 生成已有嵌套记录用于批量 UPSERT 的值列表
        /// </summary>
        /// <param name="item">待保存的嵌套对象。</param>
        /// <param name="template">当前嵌套类型的 SQL 模板。</param>
        /// <param name="mainId">父记录数据库编号。</param>
        /// <returns>包含数据库编号、业务字段和父级编号的值列表。</returns>
        private static string GenerateUpsertValueClause(object item, SqlTemplate template, int mainId)
        {
            List<string> values = new(template.ValidFields.Length + 2)
            {
                GetObjectId(item).ToString(CultureInfo.InvariantCulture)
            };
            foreach (FieldInfo field in template.ValidFields)
            {
                Func<object, object> getter = _fieldGetterCache.GetOrAdd(field, value => target => value.GetValue(target));
                values.Add(ConvertToSqlValue(getter(item)));
            }
            values.Add(mainId.ToString(CultureInfo.InvariantCulture));
            return $"({string.Join(", ", values)})";
        }

        /// <summary>
        /// 将新增嵌套列表记录按固定数量执行多值插入并回填数据库编号
        /// </summary>
        /// <param name="items">尚未持久化的嵌套对象。</param>
        /// <param name="itemType">嵌套对象类型。</param>
        /// <param name="nestedTableName">嵌套表名称。</param>
        /// <param name="fields">嵌套对象字段。</param>
        /// <param name="mainId">父记录数据库编号。</param>
        /// <param name="tableName">父表名称。</param>
        /// <returns>全部新增记录插入并回填编号时返回 true。</returns>
        private static bool InsertNestedItemsInBatches(List<object> items, Type itemType, string nestedTableName,
            FieldInfo[] fields, int mainId, string tableName)
        {
            //没有新增记录时直接完成当前批次。
            if (items.Count == 0)
            {
                return true;
            }
            SqlTemplate template = GetOrCreateSqlTemplate(itemType, nestedTableName, fields, tableName, true);
            for (int offset = 0; offset < items.Count; offset += MAX_BATCH_SIZE)
            {
                //List<object> batch = items.Skip(offset).Take(MAX_BATCH_SIZE).ToList();
                List<object> batch = [.. items.Skip(offset).Take(MAX_BATCH_SIZE)];
                string valueClauses = string.Join(", ", batch.Select(item =>
                    GenerateInsertValueClause(item, template, tableName, mainId)));
                bool inserted = Mysql.RunBatchInsert(template.InsertTemplate + valueClauses, batch.Count,
                    out long firstInsertedId, out long autoIncrementStep);
                //当前批次插入失败时停止后续保存。
                if (!inserted)
                {
                    return false;
                }
                for (int index = 0; index < batch.Count; index++)
                {
                    long insertedId = firstInsertedId + index * autoIncrementStep;
                    //数据库编号超出实体可表示范围时不能继续回填。
                    if (insertedId <= 0 || insertedId > int.MaxValue)
                    {
                        return false;
                    }
                    SetFieldValue_Int(batch[index], "Id", (int)insertedId);
                }
            }
            return true;
        }
        
        /// <summary>
        /// 【优化版】保存单个嵌套对象 - 使用 UPSERT 和 SQL 模板缓存
        /// 【并发安全】INSERT 操作使用表锁保护
        /// 支持多层嵌套（递归处理子嵌套结构）
        /// </summary>
        private static void SaveNestedItemOptimized(object item, string nestedTableName, FieldInfo[] fields, 
            int mainId, string tableName, int itemId)
        {
            Type itemType = item.GetType();
            
            if (itemId > 0)
            {
                // 已有ID，执行UPDATE（使用缓存）
                string updateSql = GenerateUpdateSqlCached(item, itemType, nestedTableName, fields, mainId, tableName);
                Mysql.RunSQL(updateSql);
            }
            else
            {
                // 🔒 INSERT 操作加表锁：保护自增ID获取
                lock (GetTableLock(nestedTableName))
                {
                    // 新记录，执行INSERT（使用缓存）
                    string insertSql = GenerateInsertSqlCached(item, itemType, nestedTableName, fields, tableName, mainId);
                    int newId = Mysql.RunSQL(insertSql, true);
                    if (newId > 0)
                    {
                        SetFieldValue_Int(item, "Id", newId);
                        itemId = newId; // 更新 itemId 用于后续递归
                    }
                }
            }
            
            // 【关键修复】递归处理子嵌套结构（支持多层嵌套）
            if (itemId > 0)
            {
                foreach (var subMember in fields.Where(f => !IsSimpleType(f.FieldType)))
                {
                    HandleNestedStructureOptimized(item, nestedTableName, itemId, subMember);
                }
            }
        }

        /// <summary>
        /// 快速获取对象的整型字段值（使用缓存优化）
        /// </summary>
        private static int GetFieldValue_Int<T>(T instance, string fieldName)
        {
            Type type = instance.GetType();
            FieldInfo field = type.GetField(fieldName);

            if (field != null)
            {
                // 使用委托缓存加速字段访问
                var getter = _fieldGetterCache.GetOrAdd(field, f =>
                {
                    return (obj) => f.GetValue(obj);
                });
                
                object value = getter(instance);
                return value != null ? (int)value : 0;
            }
            return 0;
        }
        
        /// <summary>
        /// 快速获取对象的Id字段值（专用优化方法）
        /// </summary>
        private static int GetObjectId(object instance)
        {
            if (instance == null) return 0;
            
            Type type = instance.GetType();
            var idField = _idFieldCache.GetOrAdd(type, t => t.GetField("Id"));
            
            if (idField != null)
            {
                var getter = _fieldGetterCache.GetOrAdd(idField, f => (obj) => f.GetValue(obj));
                object value = getter(instance);
                return value != null ? (int)value : 0;
            }
            return 0;
        }

        /// <summary>通过公开字段写入整数值，供插入后回填数据库编号。</summary>
        /// <typeparam name="T">目标实体类型。</typeparam>
        /// <param name="instance">需要回填的实体。</param>
        /// <param name="fieldName">整数公开字段名称。</param>
        /// <param name="value">需要写入的整数。</param>
        /// <returns>找到字段并写入时返回 true；字段不存在时返回 false。</returns>
        public static bool SetFieldValue_Int<T>(T instance, string fieldName, int value)
        {
            Type type = instance.GetType();
            FieldInfo field = type.GetField(fieldName);
            if (field != null)
            {
                field.SetValue(instance, value);
                return true;
            }
            return false;
        }

        /// <summary>
        /// 【优化版】检查并创建表（带缓存机制）
        /// </summary>
        private static bool CreateTableIfNotExists<T>(string tableName)
        {
            string typeCacheKey = $"{MySqlConnectionPool.CurrentDatabaseCacheKey}|{typeof(T).AssemblyQualifiedName}";
            lock (GetTableLock($"__Schema_{typeof(T).AssemblyQualifiedName}"))
            {
            // 优化1：类型级别缓存 - 如果该类型的表结构已完整创建过，直接返回
            if (_tableCreatedCache.TryGetValue(typeCacheKey, out bool created) && created)
            {
                return false; // 表已存在
            }
            
            bool allTablesReady = true;
            // 声明一个堆栈元组 stack，每个元组有两个类型，使用堆栈来实现递归的效果
            Stack<(string, Type, string)> stack = new();
            // 将初始元组（表名、类型和外键字段名）推入堆栈。
            stack.Push((tableName, typeof(T), null));
            
            // 只要堆栈不为空就继续执行
            while (stack.Count > 0)
            {
                // 从堆栈中弹出一个元组，并将其中的值解构到 currentTableName、fieldType 和 parentFieldName（父表名） 中。
                (string currentTableName, Type fieldType, string parentFieldName) = stack.Pop();

                //表级缓存用于记录验证结果，但结构重试仍需遍历全部嵌套类型。
                string tableCacheKey = GetTableCacheKey(currentTableName);
                // 优化3：使用缓存的字段信息
                FieldInfo[] fields = GetTypeFields(fieldType);
                
                // 检查表是否存在
                int tableState = Mysql.CheckTable(currentTableName);
                if (tableState == 1)
                {
                    // 检查属性是否为空，如果为空，string.Join生成的内容将为空
                    if (fields.Length > 0)
                    {
                        // 构建字段列表（使用缓存的字段信息，已过滤 IgnoreFieldMysql）
                        var fieldList = fields
                            .Where(p => p.Name != "Id" && IsSimpleType(p.FieldType))
                            .Select(p => $"`{p.Name}` {GetMySqlType(p.FieldType)}");

                        // 如果存在父表字段，添加用于存储主表ID的字段
                        if (parentFieldName != null)
                        {
                            fieldList = fieldList.Append($"`{parentFieldName}_Id` INT");
                            fieldList = fieldList.Append($"INDEX (`{parentFieldName}_Id`)");
                        }

                        //所有自动创建的实体表统一使用支持事务和行级锁的 InnoDB 引擎。
                        string createTableSql = $"CREATE TABLE {currentTableName} (Id INT AUTO_INCREMENT PRIMARY KEY, " +
                            string.Join(", ", fieldList) +
                            ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4";
                        Mysql.RunSQL(createTableSql);
                        Mysql.MarkTableExists(currentTableName);
                        tableState = 2;
                    }
                    else
                    {
                        UIMessage.SendUIMsg($"Mysql - CreateTableIfNotExists 没有属性可以创建表:{currentTableName}");
                    }
                    
                }
                //建表或读取旧表后补齐当前实体缺失字段。
                if (tableState == 2)
                {
                    bool columnsReady = SynchronizeTableColumns(currentTableName, fields, parentFieldName);
                    bool indexReady = parentFieldName == null ||
                                      EnsureForeignKeyIndex(currentTableName, $"{parentFieldName}_Id");
                    //字段和父级索引均准备完成后才缓存表结构状态。
                    if (columnsReady && indexReady)
                    {
                        _tableExistsCache.TryAdd(tableCacheKey, true);
                    }
                    else
                    {
                        allTablesReady = false;
                    }
                }
                else
                {
                    allTablesReady = false;
                }
                
                // 处理嵌套结构
                foreach (var field in fields)
                {
                    if (!IsSimpleType(field.FieldType))
                    {
                        string nestedTableName = $"{currentTableName}_{field.Name}";

                        if (IsListType(field.FieldType))
                        {
                            Type elementType = field.FieldType.GenericTypeArguments[0];
                            stack.Push((nestedTableName, elementType, currentTableName));  // 使用nestedTableName作为新表名
                        }
                        else
                        {
                            stack.Push((nestedTableName, field.FieldType, currentTableName));  // 使用nestedTableName作为新表名
                        }
                    }
                }
            }
            
            //所有递归表结构都验证成功后才缓存当前实体类型。
            if (allTablesReady)
            {
                _tableCreatedCache.TryAdd(typeCacheKey, true);
            }
            return allTablesReady;
            }
        }

        /// <summary>按旧服公共字段规则初始化指定实体表；不能创建数据库。</summary>
        /// <typeparam name="T">持久化实体类型。</typeparam>
        /// <param name="tableName">代码内固定的表名，不能来自客户端输入。</param>
        public static void EnsureEntityTable<T>(string tableName)
        {
            // 保留自动补列和嵌套父键索引，DDL 错误必须向启动流程传播。
            CreateTableIfNotExists<T>(tableName);
            string typeCacheKey = $"{MySqlConnectionPool.CurrentDatabaseCacheKey}|{typeof(T).AssemblyQualifiedName}";
            if (Mysql.CheckTable(tableName) != 2 ||
                !_tableCreatedCache.TryGetValue(typeCacheKey, out bool complete) || !complete)
                throw new InvalidOperationException($"无法初始化数据表 {tableName}。");
        }

        /// <summary>
        /// 补齐实体定义中存在但数据库表缺失的字段
        /// </summary>
        /// <param name="tableName">当前数据表名称。</param>
        /// <param name="fields">实体公开字段集合。</param>
        /// <param name="parentFieldName">嵌套表父表名称。</param>
        /// <returns>全部必需字段存在时返回 true。</returns>
        private static bool SynchronizeTableColumns(string tableName, FieldInfo[] fields, string parentFieldName)
        {
            lock (GetTableLock(tableName))
            {
                Dictionary<string, string> expectedColumns = new(StringComparer.OrdinalIgnoreCase)
                {
                    { "Id", "INT AUTO_INCREMENT PRIMARY KEY" }
                };
                foreach (FieldInfo field in fields.Where(field => field.Name != "Id" && IsSimpleType(field.FieldType)))
                {
                    expectedColumns[field.Name] = GetMySqlType(field.FieldType);
                }
                //嵌套表必须保留父记录关联字段。
                if (parentFieldName != null)
                {
                    expectedColumns[$"{parentFieldName}_Id"] = "INT";
                }
                List<MysqlColumnInfo> columns = Mysql.Query<MysqlColumnInfo>($"SHOW COLUMNS FROM `{tableName}`");
                //无法读取现有结构时不执行盲目变更。
                if (columns == null)
                {
                    return false;
                }
                HashSet<string> currentColumns = new(columns.Select(column => column.Field), StringComparer.OrdinalIgnoreCase);
                bool addedColumn = false;
                foreach (KeyValuePair<string, string> expectedColumn in expectedColumns)
                {
                    //已存在的列保持原样，不删除也不修改类型。
                    if (currentColumns.Contains(expectedColumn.Key))
                    {
                        continue;
                    }
                    Mysql.RunSQL($"ALTER TABLE `{tableName}` ADD COLUMN `{expectedColumn.Key}` {expectedColumn.Value}");
                    addedColumn = true;
                }
                //没有新增字段时当前结构已经通过完整验证。
                if (!addedColumn)
                {
                    return true;
                }
                columns = Mysql.Query<MysqlColumnInfo>($"SHOW COLUMNS FROM `{tableName}`");
                //变更后仍无法读取表结构时保留重试机会。
                if (columns == null)
                {
                    return false;
                }
                currentColumns = new HashSet<string>(columns.Select(column => column.Field), StringComparer.OrdinalIgnoreCase);
                //缺少任一实体字段时不缓存本次同步结果。
                if (expectedColumns.Keys.Any(columnName => !currentColumns.Contains(columnName)))
                {
                    return false;
                }
                return true;
            }
        }

        /// <summary>
        /// 确保嵌套表父级外键具备可用于条件查询的首列索引
        /// </summary>
        /// <param name="tableName">嵌套表名称。</param>
        /// <param name="foreignKeyName">父级外键列名称。</param>
        /// <returns>索引已经存在或创建成功时返回 true。</returns>
        private static bool EnsureForeignKeyIndex(string tableName, string foreignKeyName)
        {
            string cacheKey = MySqlConnectionPool.CurrentDatabaseCacheKey + "|" + tableName + "|" + foreignKeyName;
            if (_foreignKeyIndexCache.TryGetValue(cacheKey, out bool cached) && cached)
                return true;
            lock (GetTableLock(tableName))
            {
                if (_foreignKeyIndexCache.TryGetValue(cacheKey, out cached) && cached)
                    return true;
                string escapedTableName = tableName.Replace("'", "''");
                string escapedForeignKeyName = foreignKeyName.Replace("'", "''");
                string countSql = "SELECT COUNT(*) FROM information_schema.STATISTICS " +
                                  "WHERE TABLE_SCHEMA = DATABASE() " +
                                  $"AND TABLE_NAME = '{escapedTableName}' " +
                                  $"AND COLUMN_NAME = '{escapedForeignKeyName}' AND SEQ_IN_INDEX = 1";
                List<int> indexCounts = Mysql.Query<int>(countSql);
                //索引元数据读取失败时保留下一次检查机会。
                if (indexCounts == null || indexCounts.Count == 0)
                {
                    return false;
                }
                //父级外键尚无有效索引时创建普通索引。
                if (indexCounts[0] == 0)
                {
                    int result = Mysql.RunSQL($"ALTER TABLE `{tableName}` ADD INDEX (`{foreignKeyName}`)");
                    //索引创建失败时不能缓存当前表结构。
                    if (result < 0)
                    {
                        return false;
                    }
                    indexCounts = Mysql.Query<int>(countSql);
                }
                bool ready = indexCounts != null && indexCounts.Count > 0 && indexCounts[0] > 0;
                if (ready) _foreignKeyIndexCache[cacheKey] = true;
                return ready;
            }
        }

        /// <summary>
        /// 判断是否是List类型
        /// </summary>
        private static bool IsListType(Type type)
        {
            return type.IsGenericType && (
                type.GetGenericTypeDefinition() == typeof(List<>) || 
                type.GetGenericTypeDefinition() == typeof(ListSafe<>)
            );
        }

        /// <summary>
        /// 判断是否是简单类型（值类型或字符串）
        /// </summary>
        private static bool IsSimpleType(Type type)
        {
            return type.IsValueType || type == typeof(string) || type == typeof(byte[]);
        }

        /// <summary>
        /// 【优化版】获取或创建 SQL 模板（使用缓存）
        /// </summary>
        private static SqlTemplate GetOrCreateSqlTemplate(Type type, string tableName, IEnumerable<FieldInfo> fields, 
            string mainTable = "", bool isNested = false)
        {
            // 生成缓存键
            string cacheKey = $"{tableName}_{type.FullName}_{mainTable}";
            
            return _sqlTemplateCache.GetOrAdd(cacheKey, _ =>
            {
                // 获取有效字段（不包含Id字段，且是简单类型，且没有忽略字段属性）
                var validFields = fields.Where(f => 
                    f.Name != "Id" && 
                    IsSimpleType(f.FieldType) && 
                    f.GetCustomAttribute<IgnoreFieldMysqlAttribute>() == null
                ).ToArray();
                
                // 生成列名列表
                string columns = string.Join(", ", validFields.Select(f => $"`{f.Name}`"));
                
                // 生成 INSERT 模板
                string insertTemplate;
                if (string.IsNullOrEmpty(mainTable))
                {
                    insertTemplate = $"INSERT INTO {tableName} ({columns}) VALUES ";
                }
                else
                {
                    insertTemplate = $"INSERT INTO {tableName} ({columns},{mainTable}_Id) VALUES ";
                }
                
                // 生成 UPDATE 模板（列名部分）
                string updateTemplate = $"UPDATE {tableName} SET ";
                
                return new SqlTemplate
                {
                    ValidFields = validFields,
                    InsertTemplate = insertTemplate,
                    UpdateTemplate = updateTemplate,
                    ColumnNames = columns
                };
            });
        }
        
        /// <summary>
        /// 【优化版】使用缓存模板生成插入语句
        /// </summary>
        private static string GenerateInsertSqlCached(object obj, Type objType, string tableName, 
            IEnumerable<FieldInfo> fields, string mainTable = "", int mainIndex = 0)
        {
            var template = GetOrCreateSqlTemplate(objType, tableName, fields, mainTable, !string.IsNullOrEmpty(mainTable));
            return template.InsertTemplate + GenerateInsertValueClause(obj, template, mainTable, mainIndex);
        }

        /// <summary>
        /// 生成单个对象用于 INSERT 的值列表
        /// </summary>
        /// <param name="obj">待插入对象。</param>
        /// <param name="template">当前对象的 SQL 模板。</param>
        /// <param name="mainTable">父表名称。</param>
        /// <param name="mainIndex">父记录数据库编号。</param>
        /// <returns>包含圆括号的 INSERT 值列表。</returns>
        private static string GenerateInsertValueClause(object obj, SqlTemplate template, string mainTable, int mainIndex)
        {
            var values = new List<string>(template.ValidFields.Length);
            foreach (var field in template.ValidFields)
            {
                var getter = _fieldGetterCache.GetOrAdd(field, f => (o) => f.GetValue(o));
                var value = getter(obj);
                values.Add(ConvertToSqlValue(value));
            }
            //主表记录或无有效父编号时仅写入对象自身字段。
            if (string.IsNullOrEmpty(mainTable) || mainIndex == 0)
            {
                return $"({string.Join(", ", values)})";
            }
            values.Add(mainIndex.ToString());
            return $"({string.Join(", ", values)})";
        }
        
        /// <summary>
        /// 【优化版】使用缓存模板生成更新语句
        /// </summary>
        private static string GenerateUpdateSqlCached(object obj, Type objType, string tableName, 
            IEnumerable<FieldInfo> fields, int mainId, string mainTable = "")
        {
            var template = GetOrCreateSqlTemplate(objType, tableName, fields, mainTable, !string.IsNullOrEmpty(mainTable));
            
            // 生成 SET 子句
            var setClauses = new List<string>(template.ValidFields.Length);
            foreach (var field in template.ValidFields)
            {
                var getter = _fieldGetterCache.GetOrAdd(field, f => (o) => f.GetValue(o));
                var value = getter(obj);
                setClauses.Add($"`{field.Name}` = {ConvertToSqlValue(value)}");
            }
            
            string setClause = string.Join(", ", setClauses);
            
            // 根据是否有主表生成完整SQL
            if (string.IsNullOrEmpty(mainTable))
            {
                return $"{template.UpdateTemplate}{setClause} WHERE Id = {mainId}";
            }
            else
            {
                int subId = GetObjectId(obj);
                return $"{template.UpdateTemplate}{setClause} WHERE {mainTable}_Id = {mainId} AND Id = {subId}";
            }
        }

        /// <summary>
        /// 将对象转换为SQL值
        /// </summary>
        private static string ConvertToSqlValue(object value)
        {
            //空引用按数据库空值写入。
            if (value == null)
            {
                return "NULL";
            }
            return value switch
            {
                string str => $"'{MySqlHelper.EscapeString(str)}'",
                char character => $"'{MySqlHelper.EscapeString(character.ToString())}'",
                byte[] bytes => $"0x{BitConverter.ToString(bytes).Replace("-", "")}",
                DateTime dt => $"'{dt:yyyy-MM-dd HH:mm:ss}'",
                bool b => b ? "1" : "0",
                Enum enumValue => Convert.ToInt64(enumValue, CultureInfo.InvariantCulture)
                    .ToString(CultureInfo.InvariantCulture),
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => $"'{MySqlHelper.EscapeString(value.ToString())}'"
            };
        }

        /// <summary>
        /// 转义用于现有 SQL 条件字符串字面量的外部文本
        /// </summary>
        /// <param name="value">未经转义的文本。</param>
        /// <returns>不包含外围单引号的 MySQL 安全文本。</returns>
        public static string EscapeSqlString(string value)
        {
            return MySqlHelper.EscapeString(value ?? string.Empty);
        }

        /// <summary>
        /// 查询嵌套对象是否存在
        /// </summary>
        /// <param name="tableName"></param>
        /// <param name="MainId">主表记录编号。</param>
        /// <returns></returns>
        private static bool RecordExists(string tableName, int MainId)
        {
            // 如果主表Id=0，则不进行查询操作
            if (MainId == 0) return false;

            string query = $"Id = {MainId}";
            int count = Mysql.GetCount(tableName, query);
            return count > 0;
        }

        /// <summary>
        /// 查询嵌套元素是否存在
        /// </summary>
        /// <param name="obj">实体</param>
        /// <param name="tableName">表名</param>
        /// <param name="fields">字段</param>
        /// <param name="MainId">主表Id</param>
        /// <param name="MainField">主表字段</param>
        /// <returns></returns>
        private static bool RecordExists(object obj, string tableName, IEnumerable<FieldInfo> fields, int MainId, string MainField)
        {
            // 如果主表Id=0，则不进行查询操作
            if (MainId == 0) return false;

            int subId = 0;
            foreach(FieldInfo field in fields)
            {
                if (field.Name == "Id")
                {
                    subId = (int)field.GetValue(obj);
                    break;
                }
            }
            string query = $"{MainField}_Id = {MainId} and Id ={subId}";
            int count = Mysql.GetCount(tableName, query);
            return count > 0;
        }

        /// <summary>将实体字段类型映射为自动建表使用的 MySQL 列类型。</summary>
        /// <param name="type">实体字段的 CLR 类型。</param>
        /// <returns>对应的 MySQL 列类型声明。</returns>
        private static string GetMySqlType(Type type)
        {
            return type switch
            {
                Type t when t == typeof(int) => "INT",
                Type t when t == typeof(short) => "SMALLINT",
                Type t when t == typeof(ushort) => "SMALLINT UNSIGNED",
                Type t when t == typeof(byte) => "TINYINT UNSIGNED",
                Type t when t == typeof(sbyte) => "TINYINT",
                Type t when t == typeof(long) => "BIGINT",
                Type t when t == typeof(double) => "DOUBLE",
                Type t when t == typeof(float) => "FLOAT",
                Type t when t == typeof(decimal) => "DECIMAL(18,4)",
                Type t when t == typeof(uint) => "INT UNSIGNED",
                Type t when t == typeof(ulong) => "BIGINT UNSIGNED",
                // 字符串统一按 MEDIUMTEXT 建列：行会成员JSON、各类状态快照都会超过255字符，
                // 旧的 VARCHAR(255) 会让第二次写入直接报 Data too long。
                Type t when t == typeof(string) => "MEDIUMTEXT",
                Type t when t == typeof(byte[]) => "BLOB",
                Type t when t == typeof(DateTime) => "DATETIME",
                Type t when t == typeof(bool) => "TINYINT(1)",
                Type t when t == typeof(char) => "CHAR(1)",
                _ => "VARCHAR(255)"
            };
        }

        /// <summary>
        /// 从数据库查回类实体，返回实体的List
        /// </summary>
        /// <typeparam name="T">类结构</typeparam>
        /// <param name="whereQuery">条件无需where</param>
        /// <param name="throwOnError">为 true 时主表和全部嵌套子表均严格读取，失败抛出异常。</param>
        /// <returns>完整实体列表；默认模式沿用原有容错语义，严格模式不返回部分对象图。</returns>
        public static List<T> QueryEntity<T>(string whereQuery, bool throwOnError = true)
        {
            try
            {
                string tableName = typeof(T).Name;
                // 检查表是否存在，不存在则创建表
                CreateTableIfNotExists<T>(tableName);

                // 查询主表数据
                string mainQuery = $"SELECT * FROM {tableName} WHERE {whereQuery}";
                var results = Mysql.Query<T>(mainQuery, throwOnError)?.ToList() ?? new List<T>();
                
                if (results.Count == 0) return results;

                // 获取所有主表ID
                var mainIds = results.Select(r => GetFieldValue_Int(r, "Id")).ToList();
                string idsStr = string.Join(",", mainIds);

                // 批量查询当前对象的所有嵌套字段
                var nestedFields = GetTypeFields(typeof(T)).Where(m => !IsSimpleType(m.FieldType)).ToList();
                
                // 为每个嵌套字段预查询所有数据
                var nestedDataCache = new Dictionary<string, Dictionary<int, List<object>>>();
                
                foreach (var member in nestedFields)
                {
                    string nestedTableName = $"{tableName}_{member.Name}";
                    Type elementType = IsListType(member.FieldType) 
                        ? member.FieldType.GetGenericArguments()[0] 
                        : member.FieldType;
                    
                    // 一次查询获取所有相关记录（同时查询外键字段）
                    string batchQuery = $"SELECT * FROM {nestedTableName} WHERE {tableName}_Id IN ({idsStr})";
                    var groupedData = QueryNestedWithForeignKey(elementType, batchQuery, $"{tableName}_Id", throwOnError);
                    nestedDataCache[member.Name] = groupedData;
                }

                // 填充嵌套数据到各个实体
                // 遍历每个主表实体，填充其嵌套数据
                foreach (var result in results)
                {
                    // 获取当前实体的主键ID
                    int mainId = GetFieldValue_Int(result, "Id");
                    
                    // 遍历所有嵌套字段
                    foreach (var member in nestedFields)
                    {
                        // 检查缓存中是否有该字段的数据
                        if (!nestedDataCache.ContainsKey(member.Name))
                        {
                            continue;
                        }
                        
                        // 检测缓存中是否有该主表ID的嵌套数据
                        if (!nestedDataCache[member.Name].ContainsKey(mainId))
                        {
                            continue; // 该主表实体没有对应的子表数据，直接跳过
                        }
                        // 从缓存中获取属于当前主键ID的嵌套数据
                        var dataForThisId = nestedDataCache[member.Name][mainId];
                        
                        // 判断字段类型：List集合 或 单个对象
                        if (IsListType(member.FieldType))
                        {
                            // 处理 List<T> 或 ListSafe<T> 类型
                            Type elementType = member.FieldType.GetGenericArguments()[0];
                            object list = member.FieldType.GetGenericTypeDefinition() == typeof(ListSafe<>) 
                                ? ConvertToListSafe([.. dataForThisId.Cast<dynamic>()], elementType)
                                : ConvertToList([.. dataForThisId.Cast<dynamic>()], elementType);
                            member.SetValue(result, list);
                            
                            // 递归查询子嵌套（支持多层嵌套）
                            RecursiveLoadNestedData(dataForThisId, elementType, $"{tableName}_{member.Name}", throwOnError);
                        }
                        else
                        {
                            // 处理单个嵌套对象（如 IdleInfo）
                            if (dataForThisId.Count > 0)
                            {
                                member.SetValue(result, Convert.ChangeType(dataForThisId[0], member.FieldType));
                                
                                // 递归查询子嵌套（支持多层嵌套）
                                RecursiveLoadNestedData(dataForThisId, member.FieldType, $"{tableName}_{member.Name}", throwOnError);
                            }
                        }
                    }
                }

                return results;
            }
            catch (Exception ex)
            {
                // 严格恢复交给玩法层保留失败状态，不能返回空榜或缺少子表的对象图。
                if (throwOnError) throw;
                UIMessage.SendUIMsg($"Mysql - QueryEntity error for {typeof(T).Name}: {ex}");
                return new List<T>();
            }
        }

        /// <summary>
        /// 【递归方法】加载嵌套对象的子嵌套数据（支持多层嵌套）
        /// </summary>
        /// <param name="objects">当前层级的对象列表</param>
        /// <param name="objectType">对象类型</param>
        /// <param name="parentTableName">父表名（用于生成子表名）</param>
        /// <param name="throwOnError">是否将子表读取或字段转换异常向上传递。</param>
        /// <returns>无；严格模式任一层失败即中止整个恢复。</returns>
        private static void RecursiveLoadNestedData(List<object> objects, Type objectType, string parentTableName,
            bool throwOnError = false)
        {
            if (objects == null || objects.Count == 0) return;
            
            // 获取该类型的所有嵌套字段
            var nestedFields = GetTypeFields(objectType).Where(f => !IsSimpleType(f.FieldType)).ToList();
            if (nestedFields.Count == 0) return; // 没有嵌套字段，递归结束
            
            // 收集所有对象的ID
            var parentIds = objects.Select(obj => GetObjectId(obj)).Where(id => id > 0).ToList();
            if (parentIds.Count == 0) return;
            
            string idsStr = string.Join(",", parentIds);
            
            // 为每个嵌套字段批量查询数据
            foreach (var member in nestedFields)
            {
                string nestedTableName = $"{parentTableName}_{member.Name}";
                Type elementType = IsListType(member.FieldType)
                    ? member.FieldType.GetGenericArguments()[0]
                    : member.FieldType;
                
                // 批量查询该嵌套字段的所有数据
                string batchQuery = $"SELECT * FROM {nestedTableName} WHERE {parentTableName}_Id IN ({idsStr})";
                var groupedData = QueryNestedWithForeignKey(elementType, batchQuery, $"{parentTableName}_Id", throwOnError);
                
                // 填充到每个对象
                foreach (var obj in objects)
                {
                    int objId = GetObjectId(obj);
                    if (!groupedData.ContainsKey(objId)) continue;
                    
                    var dataForThisId = groupedData[objId];
                    
                    if (IsListType(member.FieldType))
                    {
                        // List 类型
                        object list = member.FieldType.GetGenericTypeDefinition() == typeof(ListSafe<>)
                            ? ConvertToListSafe([.. dataForThisId.Cast<dynamic>()], elementType)
                            : ConvertToList([.. dataForThisId.Cast<dynamic>()], elementType);
                        member.SetValue(obj, list);
                        
                        // 递归处理子嵌套
                        RecursiveLoadNestedData(dataForThisId, elementType, nestedTableName, throwOnError);
                    }
                    else
                    {
                        // 单个对象
                        if (dataForThisId.Count > 0)
                        {
                            member.SetValue(obj, Convert.ChangeType(dataForThisId[0], member.FieldType));
                            
                            // 递归处理子嵌套
                            RecursiveLoadNestedData([dataForThisId[0]], member.FieldType, nestedTableName, throwOnError);
                        }
                    }
                }
            }
        }
        
        /// <summary>
        /// 使用一次查询读取嵌套数据并按父级外键分组
        /// </summary>
        /// <param name="elementType">嵌套实体类型。</param>
        /// <param name="query">包含父级外键列的查询语句。</param>
        /// <param name="foreignKeyName">父级外键列名称。</param>
        /// <param name="throwOnError">是否拒绝数据库异常或不完整的子表行。</param>
        /// <returns>以父级编号为键的嵌套实体集合。</returns>
        private static Dictionary<int, List<object>> QueryNestedWithForeignKey(Type elementType, string query,
            string foreignKeyName, bool throwOnError = false)
        {
            var groupedData = new Dictionary<int, List<object>>();
            List<(int ForeignKey, object Item)> nestedResults =
                Mysql.QueryWithForeignKey(elementType, query, foreignKeyName, throwOnError);
            foreach ((int foreignKey, object item) in nestedResults)
            {
                //首次遇到父级编号时创建对应的实体集合。
                if (!groupedData.TryGetValue(foreignKey, out List<object> items))
                {
                    items = []; // 等同new List<object>() 集合初始化
                    groupedData[foreignKey] = items;
                }
                items.Add(item);
            }
            return groupedData;
        }


        /// <summary>按运行时元素类型构造普通列表，供嵌套实体字段回填。</summary>
        /// <param name="items">已读取的嵌套实体。</param>
        /// <param name="elementType">目标列表的元素类型。</param>
        /// <returns>包含转换结果的 List 实例。</returns>
        private static object ConvertToList(List<dynamic> items, Type elementType)
        {
            Type listType = typeof(List<>).MakeGenericType(elementType);
            
            // 使用缓存的构造函数委托（比 Activator.CreateInstance 快10倍以上）
            var constructor = (Func<object>)_constructorCache.GetOrAdd(listType, type =>
            {
                var newExpr = Expression.New(type);
                return Expression.Lambda<Func<object>>(newExpr).Compile();
            });
            var list = (IList)constructor();
            
            foreach (var item in items)
            {
                list.Add(Convert.ChangeType(item, elementType));
            }
            
            return list;
        }

        /// <summary>按运行时元素类型构造线程安全列表，供旧实体集合字段回填。</summary>
        /// <param name="items">已读取的嵌套实体。</param>
        /// <param name="elementType">目标列表的元素类型。</param>
        /// <returns>包含转换结果的 ListSafe 实例。</returns>
        private static object ConvertToListSafe(List<dynamic> items, Type elementType)
        {
            Type listType = typeof(ListSafe<>).MakeGenericType(elementType);
            
            // 使用缓存的构造函数委托（比 Activator.CreateInstance 快10倍以上）
            var constructor = (Func<object>)_constructorCache.GetOrAdd(listType, type =>
            {
                var newExpr = Expression.New(type);
                return Expression.Lambda<Func<object>>(newExpr).Compile();
            });
            var list = (IList)constructor();
            
            foreach (var item in items)
            {
                list.Add(Convert.ChangeType(item, elementType));
            }
            
            return list;
        }

        /// <summary>
        /// 【优化版】从数据库删除实体数据及其所有关联数据（级联删除）
        /// </summary>
        /// <typeparam name="T">实体类结构</typeparam>
        /// <param name="obj">类实体</param>
        public static void DeleteEntity<T>(T obj)
        {
            try
            {
                string tableName = typeof(T).Name;
                int mainId = GetObjectId(obj);
                if (mainId == 0) return;

                // 优化：使用递归级联删除，从叶子节点向上删除
                DeleteEntityCascade(tableName, typeof(T), mainId);
            }
            catch (Exception ex)
            {
                UIMessage.SendUIMsg($"DeleteEntity error for {typeof(T).Name}: {ex}");
            }
        }

        /// <summary>
        /// 【重载版】删除嵌套对象（需要指定正确的表名）
        /// <para>支持单个对象或列表对象（如 role.Ships）</para>
        /// </summary>
        /// <typeparam name="T">实体类型（或列表类型）</typeparam>
        /// <param name="obj">要删除的对象（或对象列表）</param>
        /// <param name="tableName">数据库表名（如 "RoleInfo_Ships"）</param>
        public static void DeleteEntity<T>(T obj, string tableName)
        {
            try
            {
                if (obj == null) return;

                // 判断是否为 IEnumerable（列表类型）
                if (obj is IEnumerable enumerable and not string)
                {
                    // 处理列表：遍历删除每个元素
                    foreach (var item in enumerable)
                    {
                        if (item == null) continue;
                        
                        int itemId = GetObjectId(item);
                        if (itemId > 0)
                        {
                            DeleteEntityCascade(tableName, item.GetType(), itemId);
                        }
                    }
                }
                else
                {
                    // 处理单个对象
                    int mainId = GetObjectId(obj);
                    if (mainId == 0) return;

                    DeleteEntityCascade(tableName, typeof(T), mainId);
                }
            }
            catch (Exception ex)
            {
                UIMessage.SendUIMsg($"DeleteEntity error for {typeof(T).Name} (table: {tableName}): {ex}");
            }
        }

        /// <summary>
        /// 【优化版】递归级联删除（批量删除，减少数据库往返）
        /// 【并发安全】DELETE 操作使用表锁保护
        /// </summary>
        private static void DeleteEntityCascade(string tableName, Type type, int parentId)
        {
            if (parentId <= 0) return;
            // 孙级清理按父级集合一次完成，避免每个子行单独往返。
            DeleteEntityCascadeIds(tableName, type, [parentId]);
            // 🔒 DELETE 操作加表锁：保护主表删除的原子性
            lock (GetTableLock(tableName))
            {
                // 第二步：删除当前记录（所有子记录已被删除）
                string deleteMainQuery = $"DELETE FROM {tableName} WHERE Id = {parentId}";
                Mysql.RunSQL(deleteMainQuery);
            }
        }

        /// <summary>按父级编号集合批量清理全部下级实体，减少逐行往返。</summary>
        /// <param name="tableName">当前层父表名称。</param>
        /// <param name="type">当前层实体类型。</param>
        /// <param name="parentIds">待清理的父级编号集合。</param>
        private static void DeleteEntityCascadeIds(string tableName, Type type, List<int> parentIds)
        {
            if (parentIds.Count == 0) return;
            string foreignKeyField = $"{tableName}_Id";
            var nestedMembers = GetTypeFields(type).Where(m => !IsSimpleType(m.FieldType)).ToList();
            foreach (var member in nestedMembers)
            {
                string nestedTableName = $"{tableName}_{member.Name}";
                Type elementType = IsListType(member.FieldType)
                    ? member.FieldType.GetGenericArguments()[0]
                    : member.FieldType;
                var subNestedFields = GetTypeFields(elementType).Where(f => !IsSimpleType(f.FieldType)).ToList();
                if (subNestedFields.Count != 0)
                {
                    // 有更深层时先取出本层全部子编号，再按集合递归下钻。
                    List<int> childIds = [];
                    foreach (string inClause in IdInClauses(parentIds))
                        childIds.AddRange(Mysql.Query<int>(
                            $"SELECT Id FROM {nestedTableName} WHERE {foreignKeyField} IN ({inClause})"));
                    DeleteEntityCascadeIds(nestedTableName, elementType, childIds);
                }
                // 🔒 DELETE 操作加表锁：保护批量删除的原子性
                lock (GetTableLock(nestedTableName))
                {
                    foreach (string inClause in IdInClauses(parentIds))
                        Mysql.RunSQL($"DELETE FROM {nestedTableName} WHERE {foreignKeyField} IN ({inClause})");
                }
            }
        }

        /// <summary>把编号集合切成可直接放进IN条件的片段。</summary>
        /// <param name="ids">待删除编号。</param>
        /// <returns>每段不超过一千个编号的十进制片段。</returns>
        private static IEnumerable<string> IdInClauses(List<int> ids)
        {
            const int size = 1000;
            for (int offset = 0; offset < ids.Count; offset += size)
                yield return string.Join(',', ids.GetRange(offset, Math.Min(size, ids.Count - offset)));
        }

        /// <summary>
        /// 批量删除实体数据
        /// </summary>
        /// <typeparam name="T">实体类型</typeparam>
        /// <param name="whereClause">删除条件（不需要包含WHERE关键字）</param>
        public static void DeleteEntities<T>(string whereClause)
        {
            try
            {
                string tableName = typeof(T).Name;
                
                // 首先获取所有要删除的记录的ID
                string query = $"SELECT Id FROM {tableName} WHERE {whereClause}";
                var idsToDelete = Mysql.Query<int>(query);

                // 获取或创建构造函数委托（比 Activator.CreateInstance 快10倍以上）
                var constructor = (Func<T>)_constructorCache.GetOrAdd(typeof(T), type =>
                {
                    var newExpr = Expression.New(type);
                    return Expression.Lambda<Func<T>>(newExpr).Compile();
                });

                // 创建一个虚拟对象来复用现有的删除逻辑
                var dummyObj = constructor();
                
                // 逐个删除每条记录及其关联数据
                foreach (var id in idsToDelete)
                {
                    SetFieldValue_Int(dummyObj, "Id", id);
                    DeleteEntity(dummyObj);
                }
            }
            catch (Exception ex)
            {
                UIMessage.SendUIMsg($"DeleteEntities error for {typeof(T).Name}: {ex}");
            }
        }

        /// <summary>
        /// 删除单个表中的记录（不处理关联数据）
        /// </summary>
        public static void DeleteSimpleRecord(string tableName, string whereClause)
        {
            try
            {
                string deleteQuery = $"DELETE FROM {tableName} WHERE {whereClause}";
                Mysql.RunSQL(deleteQuery);
            }
            catch (Exception ex)
            {
                UIMessage.SendUIMsg($"DeleteSimpleRecord error for {tableName}: {ex}");
            }
        }
        
        /// <summary>
        /// 【性能工具】清除表存在性缓存（用于开发环境表结构变更后）
        /// </summary>
        public static void ClearTableCache()
        {
            _tableExistsCache.Clear();
            _tableCreatedCache.Clear();
            UIMessage.SendUIMsg("表缓存已清除");
        }
        
        /// <summary>
        /// 【性能工具】清除所有缓存（用于开发调试）
        /// </summary>
        public static void ClearAllCaches()
        {
            _fieldCache.Clear();
            _fieldGetterCache.Clear();
            _idFieldCache.Clear();
            _sqlTemplateCache.Clear();
            _tableExistsCache.Clear();
            _tableCreatedCache.Clear();
            _constructorCache.Clear();
            UIMessage.SendUIMsg("所有缓存已清除");
        }
    }
}
