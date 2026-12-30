using System.Collections;
using System.Collections.Generic;

namespace PFound.ContentDelivery.Core
{
    /// <summary>
    /// A list that is always in the order of a rank, the lowest first. Of two with the same rank the one that came later
    /// stands first. So a later one can go in front of its equals, and never in front of a lower rank.
    /// </summary>
    public sealed class RankedList<T> : IReadOnlyList<T>
    {
        private readonly List<T> _items = new List<T>();
        private readonly List<int> _ranks = new List<int>(); // of the item at the same index

        public int Count => _items.Count;

        public T this[int index] => _items[index];

        public void Add(T item, int rank)
        {
            int at = _ranks.FindIndex(other => other >= rank);
            if (at < 0) at = _ranks.Count;
            _items.Insert(at, item);
            _ranks.Insert(at, rank);
        }

        /// <summary>Takes the item out; returns whether it was there.</summary>
        public bool Remove(T item)
        {
            int at = _items.IndexOf(item);
            if (at < 0) return false;
            _items.RemoveAt(at);
            _ranks.RemoveAt(at);
            return true;
        }

        /// <summary>Puts <paramref name="next"/> into every place of <paramref name="old"/>; returns whether that was there.</summary>
        public bool Replace(T old, T next)
        {
            bool wasThere = false;
            for (int at = _items.IndexOf(old); at >= 0; at = _items.IndexOf(old, at + 1))
            {
                _items[at] = next;
                wasThere = true;
            }
            return wasThere;
        }

        /// <summary>Whether an item with this rank is there.</summary>
        public bool HasRank(int rank) => _ranks.Contains(rank);

        public void Clear()
        {
            _items.Clear();
            _ranks.Clear();
        }

        public IEnumerator<T> GetEnumerator() => _items.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
