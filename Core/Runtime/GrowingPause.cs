using System;
using System.Collections.Generic;

namespace PFound.ContentDelivery.Core
{
    /// <summary>
    /// How often something that happens again and again is worth a word: the first time at once, then after a pause of one
    /// second that doubles each time, up to a minute. So somebody who tries again by hand is told, and something that happens
    /// in every frame is told six times in the first minute and once a minute from then on. Each key has a pause of its own.
    /// </summary>
    public sealed class GrowingPause<TKey>
    {
        private const double Shortest = 1, Longest = 60; // seconds

        private sealed class Told
        {
            public double Until;
            public double Next = Shortest;
            public int Silent;
        }

        private readonly Dictionary<TKey, Told> _told = new Dictionary<TKey, Told>();

        /// <param name="now">In seconds, of a clock that never goes back.</param>
        /// <param name="silent">How often it has happened without a word since the last time that it was told.</param>
        public bool IsOver(TKey key, double now, out int silent)
        {
            silent = 0;
            if (!_told.TryGetValue(key, out var told)) _told.Add(key, told = new Told());
            else if (now < told.Until)
            {
                told.Silent++;
                return false;
            }
            silent = told.Silent;
            told.Silent = 0;
            told.Until = now + told.Next;
            told.Next = Math.Min(told.Next * 2, Longest);
            return true;
        }

        /// <summary>It is over. When it happens again, it is something new and is told at once.</summary>
        public void Forget(TKey key) => _told.Remove(key);

        public void Clear() => _told.Clear();
    }
}
