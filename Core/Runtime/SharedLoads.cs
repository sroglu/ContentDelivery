using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace PFound.ContentDelivery.Core
{
    /// <summary>
    /// Things that many ask for and that are loaded once: an asset by its address, a bundle by its hash. The first request
    /// starts the load, those that come while it runs wait for the same one. Each takes a reference for its owner at once,
    /// and the thing is closed once, when its last reference is given back. One that is given back before the thing is there
    /// counts too. An error, or that there is no such thing, reaches all who wait, and nothing is kept of it: the next
    /// request tries again. All calls have to come from one thread.
    /// </summary>
    /// <typeparam name="TOwner">Who holds references. He can hold several on one thing and gives back no more than he holds.</typeparam>
    public sealed class SharedLoads<TKey, TOwner, T> where T : class
    {
        internal sealed class Entry
        {
            public readonly TKey Key;
            public readonly Dictionary<TOwner, int> References = new Dictionary<TOwner, int>();
            public Task<T> Load;
            public T Thing;
            public bool IsThere; // false while it loads, and when there is no such thing
            public TaskCompletionSource<bool> Outdated; // ends when what the running load brings is not wanted any more

            public Entry(TKey key) { Key = key; }
        }

        private static readonly Dictionary<TOwner, int> s_nobody = new Dictionary<TOwner, int>();

        private readonly Dictionary<TKey, Entry> _entries = new Dictionary<TKey, Entry>();
        // Nobody can ask for these any more, but somebody holds each of them. Of one key the oldest stands first.
        private readonly List<Entry> _setAside = new List<Entry>();
        private readonly Action<TKey, T> _close;
        private readonly Action<TKey> _unused;
        private readonly Action<TKey, Exception> _overtaken;

        /// <param name="close">
        /// Closes a thing that nobody holds any more. It has to keep its errors for itself: at the end of a load nobody waits for
        /// them.
        /// </param>
        /// <param name="unused">
        /// Called when a thing that is there has lost its last reference. It calls <see cref="CloseUnused"/>, now or later.
        /// Null closes at once.
        /// </param>
        /// <param name="overtaken">
        /// Is told the error of a load that has to begin again (<see cref="SetAside"/>), because nobody who waits hears of it.
        /// That it was cancelled is no error. Null = nobody wants to know.
        /// </param>
        public SharedLoads(Action<TKey, T> close, Action<TKey> unused = null, Action<TKey, Exception> overtaken = null)
        {
            _close = close ?? throw new ArgumentNullException(nameof(close));
            _unused = unused ?? CloseUnused;
            _overtaken = overtaken ?? ((_, _) => { });
        }

        /// <summary>
        /// Takes a reference on <paramref name="key"/> for <paramref name="owner"/>. <paramref name="load"/> is only called
        /// when the thing is neither there nor on its way. Its result is null when there is no such thing.
        /// </summary>
        /// <param name="failed">
        /// Is told once when this load has brought nothing, however many wait for it, and before they hear of it. It gets the
        /// error, or null when there is no such thing. A load that was cancelled, and one that nobody waits for any more, have
        /// not failed. It has to keep its own errors for itself, they would take the place of the reason.
        /// </param>
        public Reference Take(TKey key, TOwner owner, Func<Task<T>> load, Action<Exception> failed = null)
        {
            if (load == null) throw new ArgumentNullException(nameof(load));
            bool isFirst = !_entries.TryGetValue(key, out var entry);
            if (isFirst)
            {
                entry = new Entry(key);
                _entries.Add(key, entry);
            }
            entry.References.TryGetValue(owner, out int held);
            entry.References[owner] = held + 1;
            if (isFirst) entry.Load = LoadAsync(entry, load, failed); // can end at once, and then somebody has to hold it already
            return new Reference(this, entry, owner);
        }

        /// <summary>
        /// Gives back one reference of <paramref name="owner"/>. Returns false when he holds none. When he holds two and the
        /// thing still loads, both get it, because nobody knows which one he means. When he holds one that was set aside and one
        /// that came after it, the older one is given back. <see cref="Reference.GiveBack"/> is for a certain one.
        /// </summary>
        public bool GiveBack(TKey key, TOwner owner)
        {
            foreach (var older in _setAside)
                if (EqualityComparer<TKey>.Default.Equals(older.Key, key) && older.References.ContainsKey(owner))
                    return GiveBack(older, owner);
            return _entries.TryGetValue(key, out var current) && GiveBack(current, owner);
        }

        /// <summary>Gives back all that <paramref name="owner"/> holds, also on what is still on its way and what was set aside.</summary>
        public void GiveBackAll(TOwner owner)
        {
            GiveBackAllSetAside(owner);
            DropAll(_entries.Values, owner);
        }

        /// <summary>Gives back what <paramref name="owner"/> holds of the things that were set aside, and nothing else.</summary>
        public void GiveBackAllSetAside(TOwner owner) => DropAll(_setAside, owner);

        /// <summary>
        /// Nobody gets these things any more: the next request for their key loads anew. Who holds one keeps it, and when he
        /// gives it back, it is closed at once. Those that nobody holds are closed now.
        /// <para>
        /// A load that still runs has to begin again, because nobody knows yet whether it would bring one of these things. The
        /// next one begins in this call. It does not wait for the first one, which may never end; what that one still brings is
        /// closed. Those who wait get what comes from the next one, and never hear of an error of the first.
        /// </para>
        /// </summary>
        public void SetAside(Func<T, bool> which)
        {
            if (which == null) throw new ArgumentNullException(nameof(which));
            var leaving = new List<Entry>();
            var loading = new List<Entry>();
            foreach (var entry in _entries.Values)
            {
                if (!entry.IsThere) loading.Add(entry);
                else if (which(entry.Thing)) leaving.Add(entry);
            }
            foreach (var entry in leaving)
            {
                _entries.Remove(entry.Key);
                if (IsUnused(entry)) _close(entry.Key, entry.Thing);
                else _setAside.Add(entry);
            }
            foreach (var entry in loading) entry.Outdated.TrySetResult(true);
        }

        /// <summary>What was set aside and is not given back yet, with those who hold it.</summary>
        public IEnumerable<(TKey Key, T Thing, IReadOnlyDictionary<TOwner, int> Owners)> StillHeld
        {
            get
            {
                foreach (var entry in _setAside) yield return (entry.Key, entry.Thing, entry.References);
            }
        }

        /// <summary>Closes the thing when nobody holds it. When somebody has asked for it again, nothing happens.</summary>
        public void CloseUnused(TKey key)
        {
            if (!_entries.TryGetValue(key, out var entry) || !IsUnused(entry)) return;
            _entries.Remove(key);
            _close(key, entry.Thing);
        }

        /// <summary>Is it there? Not yet, as long as it loads.</summary>
        public bool IsLoaded(TKey key) => _entries.TryGetValue(key, out var entry) && entry.IsThere;

        /// <summary>Everything that is there and that a request would get.</summary>
        public IEnumerable<KeyValuePair<TKey, T>> Loaded
        {
            get
            {
                foreach (var entry in _entries.Values)
                    if (entry.IsThere) yield return new KeyValuePair<TKey, T>(entry.Key, entry.Thing);
            }
        }

        /// <summary>Who holds how many references on it. Also while it loads.</summary>
        public IReadOnlyDictionary<TOwner, int> OwnersOf(TKey key) =>
            _entries.TryGetValue(key, out var entry) ? entry.References : s_nobody;

        /// <summary>How many references all owners hold on it together. Also while it loads.</summary>
        public int CountOf(TKey key)
        {
            int count = 0;
            foreach (var owner in OwnersOf(key)) count += owner.Value;
            return count;
        }

        private async Task<T> LoadAsync(Entry entry, Func<Task<T>> load, Action<Exception> failed)
        {
            Exception reason = null;
            try
            {
                await FillAsync(entry, load);
            }
            catch (Exception e)
            {
                reason = e;
                throw;
            }
            finally
            {
                if (!entry.IsThere)
                {
                    // Before those who wait hear of it: the first of them can ask again at once.
                    _entries.Remove(entry.Key);
                    bool isWaitedFor = entry.References.Count > 0;
                    if (failed != null && isWaitedFor && !(reason is OperationCanceledException)) failed(reason);
                }
            }
            if (IsUnused(entry)) _unused(entry.Key);
            return entry.Thing;
        }

        private async Task FillAsync(Entry entry, Func<Task<T>> load)
        {
            do
            {
                entry.Outdated = new TaskCompletionSource<bool>();
                var running = load();
                await Task.WhenAny(running, entry.Outdated.Task);
                if (!entry.Outdated.Task.IsCompleted)
                {
                    entry.Thing = await running;
                    entry.IsThere = entry.Thing != null;
                    return;
                }
                _ = CloseWhatComesAsync(entry.Key, running);
            }
            while (entry.References.Count > 0);
        }

        // For a load that nobody waits for any more.
        private async Task CloseWhatComesAsync(TKey key, Task<T> running)
        {
            try
            {
                var thing = await running;
                if (thing != null) _close(key, thing);
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                _overtaken(key, e);
            }
        }

        private bool GiveBack(Entry entry, TOwner owner)
        {
            if (!entry.References.TryGetValue(owner, out int held)) return false;
            if (held > 1) entry.References[owner] = held - 1;
            else Drop(entry, owner);
            return true;
        }

        private void Drop(Entry entry, TOwner owner)
        {
            entry.References.Remove(owner);
            if (!IsUnused(entry)) return;
            if (_setAside.Remove(entry)) _close(entry.Key, entry.Thing); // nobody can ask for it again
            else _unused(entry.Key);
        }

        private void DropAll(IEnumerable<Entry> entries, TOwner owner)
        {
            var held = new List<Entry>();
            foreach (var entry in entries)
                if (entry.References.ContainsKey(owner)) held.Add(entry);
            foreach (var entry in held) Drop(entry, owner);
        }

        // What still loads is not unused yet, there is nothing to close. The end of the load looks again.
        private static bool IsUnused(Entry entry) => entry.IsThere && entry.References.Count == 0;

        /// <summary>What one request took. It can be given back once.</summary>
        public sealed class Reference
        {
            private readonly SharedLoads<TKey, TOwner, T> _loads;
            private readonly Entry _entry;
            private readonly TOwner _owner;
            private bool _isGivenBack;

            internal Reference(SharedLoads<TKey, TOwner, T> loads, Entry entry, TOwner owner)
            {
                _loads = loads;
                _entry = entry;
                _owner = owner;
            }

            /// <summary>Was it given back, by itself or because its owner has given back all that he held?</summary>
            public bool IsGivenBack => _isGivenBack || !_entry.References.ContainsKey(_owner);

            /// <summary>
            /// Waits for the load. Null when there is no such thing, and when the reference was given back in the meantime: then
            /// the thing can be closed already. Throws what the load has thrown.
            /// </summary>
            public async Task<T> GetAsync()
            {
                var thing = await _entry.Load;
                return IsGivenBack ? null : thing;
            }

            public void GiveBack()
            {
                if (_isGivenBack) return;
                _isGivenBack = true;
                _loads.GiveBack(_entry, _owner);
            }
        }
    }
}
