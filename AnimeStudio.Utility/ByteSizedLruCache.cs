using System.Collections.Generic;

namespace AnimeStudio
{
    /// <summary>A thread-safe cache of byte arrays that drops the least recently used entries beyond a total size.</summary>
    public sealed class ByteSizedLruCache<TKey>
    {
        private readonly long capacity;
        private readonly Dictionary<TKey, LinkedListNode<(TKey Key, byte[] Value)>> entries = new();
        private readonly LinkedList<(TKey Key, byte[] Value)> order = new();
        private long size;

        public ByteSizedLruCache(long capacityBytes) => capacity = capacityBytes;

        public long Size { get { lock (entries) return size; } }

        public byte[] Get(TKey key)
        {
            lock (entries)
            {
                if (!entries.TryGetValue(key, out var node))
                    return null;
                order.Remove(node);
                order.AddFirst(node);
                return node.Value.Value;
            }
        }

        public void Add(TKey key, byte[] value)
        {
            if (value.Length > capacity)
                return;
            lock (entries)
            {
                if (entries.TryGetValue(key, out var existing))
                {
                    order.Remove(existing);
                    size -= existing.Value.Value.Length;
                }
                entries[key] = order.AddFirst((key, value));
                size += value.Length;
                while (size > capacity && order.Last != null)
                {
                    var last = order.Last;
                    order.RemoveLast();
                    entries.Remove(last.Value.Key);
                    size -= last.Value.Value.Length;
                }
            }
        }
    }
}
