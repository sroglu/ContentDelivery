using System;
using System.Threading;

namespace PFound.ContentDelivery
{
    /// <summary>
    /// Whose reference it is: that of everybody who uses an id, or that of one <see cref="AssetLoader"/>. Several loaders can
    /// have the same id, and each of them has to give back its own and never what another one still needs.
    /// </summary>
    internal readonly struct AssetOwner : IEquatable<AssetOwner>
    {
        private static int s_newest;

        public readonly AssetLoaderId Id;
        private readonly int _number; // 0 = everybody who uses the id

        public AssetOwner(AssetLoaderId id) : this(id, 0) { }

        private AssetOwner(AssetLoaderId id, int number)
        {
            Id = id;
            _number = number;
        }

        /// <summary>
        /// An owner that is equal to no other one, whatever their ids. On any thread: a loader can be a field of a component,
        /// and Unity makes components on its loading thread.
        /// </summary>
        public static AssetOwner New(AssetLoaderId id) => new AssetOwner(id, Interlocked.Increment(ref s_newest));

        public bool Equals(AssetOwner other) => _number == other._number && Id.Equals(other.Id);
        public override bool Equals(object obj) => obj is AssetOwner other && Equals(other);
        public override int GetHashCode() => Id.GetHashCode() ^ _number;
    }
}
