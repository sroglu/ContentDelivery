using Cysharp.Threading.Tasks;
using UnityEngine;

namespace PFound.ContentDelivery
{
    /// <summary>
    /// Resolves an <see cref="AssetAddress"/> to an asset. Sources are tried in priority order;
    /// returning null lets the next source try. Remote-bundle / CDN sources plug in here later.
    /// </summary>
    public interface IAssetSource
    {
        /// <summary>
        /// The asset, or null when this source does not have it. All who want an address share one load. But after a change of
        /// the content (<see cref="AssetManager.ReplaceSourceAsync"/>) a source that stays is asked again, also for what
        /// somebody still holds and for what it is just loading.
        /// </summary>
        UniTask<T> LoadAsync<T>(AssetAddress address) where T : Object;

        /// <summary>
        /// Nobody needs any more what one <see cref="LoadAsync{T}"/> has given. It is called once for each load that gave an
        /// asset, so a source that has given an address twice must keep it until the second call. It frees what stands behind
        /// it (e.g. ref-counted bundles). Sources without backing resources (Resources) implement this as a no-op. An error
        /// goes into the log, and the address counts as released all the same.
        /// </summary>
        void Release(AssetAddress address);
    }

    /// <summary>
    /// A source that can say why it has nothing for an address that it knows: its bundle came without the asset, or has it as
    /// another type. The sources behind it are asked all the same.
    /// </summary>
    internal interface IExplainingAssetSource : IAssetSource
    {
        /// <param name="missed">Is told why, before the load ends with null. Not called for an address that the source does not know.</param>
        UniTask<T> LoadAsync<T>(AssetAddress address, System.Action<System.Exception> missed) where T : Object;
    }

    /// <summary>
    /// Loads assets from a <c>Resources</c> folder, treating the address as a Resources path. Demoted to
    /// a local-dev / StreamingAssets fallback behind <see cref="RemoteBundleAssetSource"/>: it has no
    /// per-address resources to free, so <see cref="Release"/> is a no-op (Resources are released in bulk
    /// via <c>Resources.UnloadUnusedAssets</c>, not per address).
    /// </summary>
    public sealed class ResourcesAssetSource : IAssetSource
    {
        public async UniTask<T> LoadAsync<T>(AssetAddress address) where T : Object
        {
            if (!address.IsValid) return null;
            var request = Resources.LoadAsync<T>(address.Value);
            await request.ToUniTask();
            return request.asset as T;
        }

        public void Release(AssetAddress address) { }
    }
}
