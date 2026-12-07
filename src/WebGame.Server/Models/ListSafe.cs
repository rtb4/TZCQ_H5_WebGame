#nullable disable
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace WebGame.Server
{
    /// <summary>
    /// 线程安全的List - 叮小当 2024-05-26
    /// </summary>
    /// <typeparam name="T"></typeparam>
    public class ListSafe<T> : IList<T>, IList
    {
        /*字段和构造函数：
        _list 是内部存储数据的 List<T> 实例。
        _lock 是 ReaderWriterLockSlim 实例，用于管理读写锁。
        
        Add 方法：
        进入写锁并添加元素，确保在添加过程中没有其他线程修改列表。
        
        Remove 方法：
        进入写锁并移除元素，确保在移除过程中没有其他线程修改列表。
        
        索引器：
        读操作进入读锁，确保多个读操作可以并发进行。
        写操作进入写锁，确保在写操作时没有其他线程读或写列表。
        
        Count 属性：
        进入读锁并返回列表元素数量。
        
        ToList 方法：
        进入读锁并创建一个新的列表副本，确保安全地获取列表内容。
        
        Clear 方法：
        进入写锁并清空列表，确保在清空过程中没有其他线程读或写列表。
        
        Contains 方法：
        进入读锁并检查列表中是否包含指定元素。
        
        ForEach 方法：
        通过在 GetEnumerator 方法中获取集合的快照，并返回快照的枚举器，可以确保使用系统自带的 foreach 循环时的线程安全。
        这种方法保证了在遍历集合时，不会因为其他线程的修改导致迭代器崩溃。。*/

        public readonly List<T> _list = new List<T>();
        public readonly ReaderWriterLockSlim _lock = new ReaderWriterLockSlim();
        // 快照缓存版本号：每次写操作递增，用于判断缓存快照是否过期
        private int _version;
        // 缓存的枚举快照及其对应的版本号，版本未变时枚举直接复用，避免每次枚举整表复制
        private List<T> _cachedSnapshot;
        private int _cachedVersion = -1;

        /// <summary>创建独立的空线程安全列表。</summary>
        public ListSafe() { }
        
        /// <summary>
        /// 实现了 IEnumerable 接口和 IEnumerable 接口中的 GetEnumerator 方法。
        /// </summary>
        /// <returns></returns>
        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }

        /// <summary>
        /// 该构造函数接受一个 IEnumerable 类型的集合，并使用写锁将初始值添加到内部列表 _list 中。
        /// </summary>
        /// <param name="collection"></param>
        public ListSafe(IEnumerable<T> collection)
        {
            _lock.EnterWriteLock();
            try
            {
                _list.AddRange(collection);
            }
            finally
            {
                _lock.ExitWriteLock();
            }
        }
        
        /// <summary>
        /// 线程安全的获取迭代器（返回复制的镜像集合，无法直接修改集合大小，如add/remove，但是可以修改集合内的元素，这个修改可以反应到原始集合中）
        /// </summary>
        /// <returns></returns>
        public IEnumerator<T> GetEnumerator()
        {
            List<T> snapshot;
            _lock.EnterReadLock();
            try
            {
                // 版本未变且已有缓存时直接复用上次快照，读多写少场景避免每次枚举整表复制
                if (_cachedSnapshot != null && _cachedVersion == _version)
                {
                    snapshot = _cachedSnapshot;
                }
                else
                {
                    // 首次枚举或集合已变化，复制当前列表并登记版本号
                    snapshot = new List<T>(_list);
                    _cachedSnapshot = snapshot;
                    _cachedVersion = _version;
                }
            }
            finally
            {
                _lock.ExitReadLock();
            }
            return snapshot.GetEnumerator();
            //return new ListSafeEnumerator(this);
        }
        
        /// <summary>
        /// 线程安全的添加元素
        /// </summary>
        /// <param name="item"></param>
        public void Add(T item)
        {
            _lock.EnterWriteLock();
            try
            {
                _list.Add(item);
                // 集合内容已变化，递增版本使缓存快照失效
                _version++;
            }
            finally
            {
                _lock.ExitWriteLock();
            }
        }

        /// <summary>
        /// 线程安全的将一个集合添加到列表的尾部
        /// </summary>
        /// <param name="items"></param>
        public void AddRange(IEnumerable<T> items)
        {
            _lock.EnterWriteLock();
            try
            {
                _list.AddRange(items);
                // 集合内容已变化，递增版本使缓存快照失效
                _version++;
            }
            finally
            {
                _lock.ExitWriteLock();
            }
        }
        
        /// <summary>
        /// 线程安全的判断是否存在
        /// </summary>
        /// <param name="predicate"></param>
        /// <returns></returns>
        public bool Any(Func<T, bool> predicate)
        {
            _lock.EnterReadLock();
            try
            {
                return _list.Any(predicate);
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
        
        /// <summary>
        /// 线程安全的获取最后一个
        /// </summary>
        /// <param name="predicate"></param>
        /// <returns></returns>
        public T Last(Func<T, bool> predicate)
        {
            _lock.EnterReadLock();
            try
            {
                return _list.Last(predicate);
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }

        /// <summary>
        /// 线程安全的移除元素
        /// </summary>
        /// <param name="item"></param>
        /// <returns></returns>
        public bool Remove(T item)
        {
            _lock.EnterWriteLock();
            try
            {
                // 无论是否实际移除元素，都按一次写处理使缓存快照失效
                _version++;
                return _list.Remove(item);
            }
            finally
            {
                _lock.ExitWriteLock();
            }
        }

        /// <summary>
        /// 线程安全的获取元素
        /// </summary>
        /// <param name="index"></param>
        public T this[int index]
        {
            get
            {
                _lock.EnterReadLock();
                try
                {
                    return _list[index];
                }
                finally
                {
                    _lock.ExitReadLock();
                }
            }
            set
            {
                _lock.EnterWriteLock();
                try
                {
                    _list[index] = value;
                    // 元素已被覆盖，递增版本使缓存快照失效
                    _version++;
                }
                finally
                {
                    _lock.ExitWriteLock();
                }
            }
        }
        
        object IList.this[int index]
        {
            get => this[index];
            set => this[index] = (T)value;
        }
        
        public bool IsReadOnly => false;
        public bool IsFixedSize => false;
        public object SyncRoot => this;
        public bool IsSynchronized => false;

        /// <summary>
        /// 线程安全的获取元素数量
        /// </summary>
        public int Count
        {
            get
            {
                _lock.EnterReadLock();
                try
                {
                    return _list.Count;
                }
                finally
                {
                    _lock.ExitReadLock();
                }
            }
        }

        /// <summary>
        /// 线程安全的获取元素列表
        /// </summary>
        /// <returns></returns>
        public List<T> ToList()
        {
            _lock.EnterReadLock();
            try
            {
                return new List<T>(_list);
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }

        /// <summary>
        /// 线程安全的清空元素
        /// </summary>
        public void Clear()
        {
            _lock.EnterWriteLock();
            try
            {
                _list.Clear();
                // 集合已清空，递增版本使缓存快照失效
                _version++;
            }
            finally
            {
                _lock.ExitWriteLock();
            }
        }
        
        /// <summary>
        /// 线程安全的判断元素是否存在
        /// </summary>
        /// <param name="item"></param>
        /// <returns></returns>
        public bool Contains(T item)
        {
            _lock.EnterReadLock();
            try
            {
                return _list.Contains(item);
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }

        public void CopyTo(T[] array, int arrayIndex)
        {
            _lock.EnterReadLock();
            try
            {
                _list.CopyTo(array, arrayIndex);
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
        
        public int IndexOf(T item)
        {
            _lock.EnterReadLock();
            try
            {
                return _list.IndexOf(item);
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }

        public void Insert(int index, T item)
        {
            _lock.EnterWriteLock();
            try
            {
                _list.Insert(index, item);
                // 集合内容已变化，递增版本使缓存快照失效
                _version++;
            }
            finally
            {
                _lock.ExitWriteLock();
            }
        }

        /// <summary>
        /// 线程安全的遍历元素
        /// </summary>
        /// <param name="action"></param>
        public void ForEach(Action<T> action)
        {
            //EnterReadLock 只允许读取操作，不允许写操作，因此如果 action 中包含对集合的修改操作，将会导致线程安全问题。
            _lock.EnterReadLock();
            try
            {
                foreach (var item in _list)
                {
                    action(item);
                }
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }

        /// <summary>
        /// 线程安全的遍历元素(可中途退出 需要返回bool，返回true则退出遍历)
        /// </summary>
        /// <param name="action"></param>
        public void ForEach(Func<T, bool> action)
        {
            _lock.EnterUpgradeableReadLock();
            try
            {
                for (int i = 0; i < _list.Count; i++)
                {
                    _lock.EnterWriteLock();
                    try
                    {
                        if (action(_list[i]))
                        {
                            break;
                        }
                    }
                    finally
                    {
                        _lock.ExitWriteLock();
                    }
                }
            }
            finally
            {
                // 回调可能已经修改列表后抛出异常，异常路径同样必须使缓存快照失效。
                _version++;
                _lock.ExitUpgradeableReadLock();
            }
        }
        
        /// <summary>
        /// 通过使用 EnterUpgradeableReadLock 和在适当的时候升级为写锁，改进后的 ForEach 方法可以在遍历集合时安全地进行修改。这种方法不仅确保了线程安全，还允许在遍历过程中对集合进行添加或删除操作。
        /// </summary>
        /// <param name="action"></param>
        public void ForEachPro(Action<T> action)
        {
            List<T> snapshot;
            _lock.EnterReadLock();
            try
            {
                snapshot = new List<T>(_list);
            }
            finally
            {
                _lock.ExitReadLock();
            }

            foreach (var item in snapshot)
            {
                action(item);
            }
        }
        
        /// <summary>
        /// 线程安全的查找元素
        /// </summary>
        /// <param name="match"></param>
        /// <returns></returns>
        public T Find(Predicate<T> match)
        {
            _lock.EnterReadLock();
            try
            {
                return _list.Find(match);
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
        
        public List<T> FindAll(Predicate<T> match)
        {
            _lock.EnterReadLock();
            try
            {
                return _list.FindAll(match);
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }

        /// <summary>
        /// 线程安全的查找元素
        /// </summary>
        /// <param name="predicate"></param>
        /// <returns></returns>
        public List<T> Where(Func<T, bool> predicate)
        {
            _lock.EnterReadLock();
            try
            {
                return _list.Where(predicate).ToList();
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }

        /// <summary>
        /// 线程安全的查找元素
        /// </summary>
        /// <param name="selector"></param>
        /// <typeparam name="TResult"></typeparam>
        /// <returns></returns>
        public List<TResult> Select<TResult>(Func<T, TResult> selector)
        {
            _lock.EnterReadLock();
            try
            {
                return _list.Select(selector).ToList();
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }

        /*public int Count(Func<T, bool> predicate)
        {
            _lock.EnterReadLock();
            try
            {
                return _list.Count(predicate);
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }*/
        
        /// <summary>
        /// 线程安全的删除元素（条件表达式）
        /// </summary>
        /// <param name="match"></param>
        public int RemoveAll(Predicate<T> match)
        {
            _lock.EnterWriteLock();
            int n = 0;
            try
            {
                n = _list.RemoveAll(match);
                // 集合内容可能已变化，递增版本使缓存快照失效
                _version++;
            }
            finally
            {
                _lock.ExitWriteLock();
            }
            return n;
        }

        /// <summary>
        /// 线程安全的删除指定索引位置的元素
        /// </summary>
        /// <param name="index"></param>
        public void RemoveAt(int index)
        {
            _lock.EnterWriteLock();
            try
            {
                _list.RemoveAt(index);
                // 集合内容已变化，递增版本使缓存快照失效
                _version++;
            }
            finally
            {
                _lock.ExitWriteLock();
            }
        }
        
        /// <summary>
        /// 线程安全的排序（根据某个键按降序排序）
        /// </summary>
        /// <param name="keySelector"></param>
        /// <typeparam name="TKey"></typeparam>
        /// <returns></returns>
        public List<T> OrderByDescending<TKey>(Func<T, TKey> keySelector)
        {
            _lock.EnterReadLock();
            try
            {
                return _list.OrderByDescending(keySelector).ToList();
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
        
        /// <summary>
        /// 线程安全的查找第一个符合条件的元素
        /// </summary>
        /// <param name="predicate"></param>
        /// <returns></returns>
        public T FirstOrDefault(Func<T, bool> predicate)
        {
            _lock.EnterReadLock();
            try
            {
                foreach (var item in _list)
                {
                    if (predicate(item))
                    {
                        return item;
                    }
                }
                return default(T);
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
        
        int IList.Add(object value)
        {
            Add((T)value);
            return _list.Count - 1;
        }

        bool IList.Contains(object value) => Contains((T)value);

        int IList.IndexOf(object value) => IndexOf((T)value);

        void IList.Insert(int index, object value) => Insert(index, (T)value);

        void IList.Remove(object value) => Remove((T)value);

        void ICollection.CopyTo(Array array, int index)
        {
            _lock.EnterReadLock();
            try
            {
                ((ICollection)_list).CopyTo(array, index);
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
        
        public void Sort()
        {
            _lock.EnterWriteLock();
            try
            {
                _list.Sort();
                // 元素顺序已变化，递增版本使缓存快照失效
                _version++;
            }
            finally
            {
                _lock.ExitWriteLock();
            }
        }

        public void Sort(IComparer<T> comparer)
        {
            _lock.EnterWriteLock();
            try
            {
                _list.Sort(comparer);
                // 元素顺序已变化，递增版本使缓存快照失效
                _version++;
            }
            finally
            {
                _lock.ExitWriteLock();
            }
        }

        public void Sort(Comparison<T> comparison)
        {
            _lock.EnterWriteLock();
            try
            {
                _list.Sort(comparison);
                // 元素顺序已变化，递增版本使缓存快照失效
                _version++;
            }
            finally
            {
                _lock.ExitWriteLock();
            }
        }
        
        /// <summary>
        /// (会和写锁冲突，暂无法使用) 线程安全枚举器 ListSafeEnumerator 类实现了 IEnumerator T> 接口。在构造函数中获取读锁，在 Dispose 方法中释放读锁。
        /// </summary>
        private class ListSafeEnumerator : IEnumerator<T>
        {
            private readonly ListSafe<T> _listSafe;
            private int _index = -1;

            public ListSafeEnumerator(ListSafe<T> listSafe)
            {
                _listSafe = listSafe;
                _listSafe._lock.EnterReadLock();
            }

            /// <summary>
            /// Current 属性返回 _listSafe._list 的当前元素。
            /// </summary>
            public T Current => _listSafe._list[_index];

            object IEnumerator.Current => Current;

            public void Dispose()
            {
                _listSafe._lock.ExitReadLock();
            }

            public bool MoveNext()
            {
                _index++;
                return _index < _listSafe._list.Count;
            }

            public void Reset()
            {
                _index = -1;
            }
        }

        /// <summary>
        /// 线程安全的原子批量操作
        /// </summary>
        /// <param name="action"></param>
        public void AtomicOperation(Action<List<T>> action)
        {
            // 使用示例：保证多个操作的原子性
            // list.AtomicOperation(l => {
            //     l.RemoveAll(x => x.IsExpired);
            //     l.AddRange(newItems);
            // });
            _lock.EnterWriteLock();
            try
            {
                action(_list);
            }
            finally
            {
                // 回调可能已经修改列表后抛出异常，异常路径同样必须使缓存快照失效。
                _version++;
                _lock.ExitWriteLock();
            }
        }
    }
    
    public static class ThreadSafeListExtensions
    {
        /// <summary>
        /// 线程安全的统计元素
        /// </summary>
        /// <param name="list"></param>
        /// <param name="predicate"></param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public static int Count<T>(this ListSafe<T> list, Func<T, bool> predicate)
        {
            list._lock.EnterReadLock();
            try
            {
                return list._list.Count(predicate);
            }
            finally
            {
                list._lock.ExitReadLock();
            }
        }
        
        public static ListSafe<T> ToListSafe<T>(this List<T> list)
        {
            return new ListSafe<T>(list);
        }
        
        public static ListSafe<T> ToListSafe<T>(this IEnumerable<T> enumerable)
        {
            return new ListSafe<T>(enumerable.ToList());
        }

        public static ConcurrentDictionary<TKey, TValue> ToConcurrentDictionary<T, TKey, TValue>(this ListSafe<T> list, Func<T, TKey> keySelector, Func<T, TValue> valueSelector)
        {
            list._lock.EnterReadLock();
            try
            {
                return new ConcurrentDictionary<TKey, TValue>(list._list.ToDictionary(keySelector, valueSelector));
            }
            finally
            {
                list._lock.ExitReadLock();
            }
        }

        public static ListSafe<TValue> ToListSafe<TKey, TValue>(this ConcurrentDictionary<TKey, TValue> dictionary)
        {
            return new ListSafe<TValue>(dictionary.Values.ToList());
        }

        public static ListSafe<TResult> ConvertAll<T, TResult>(this ListSafe<T> list, Converter<T, TResult> converter)
        {
            list._lock.EnterReadLock();
            try
            {
                return new ListSafe<TResult>(list._list.ConvertAll(converter));
            }
            finally
            {
                list._lock.ExitReadLock();
            }
        }
    }

}
