using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Unity.Collections;
using UnityEngine;

namespace PFound.ContentDelivery
{
    /// <summary>
    /// Owner-scoped handle onto <see cref="AssetManager"/>: loads and instantiates by address, ref-counted,
    /// and releases everything it still holds — loaded addresses, live instances and what is still on its way — on
    /// <see cref="Dispose"/>. The <see cref="FixedString64Bytes"/> id labels the owner for diagnostics; several loaders can
    /// have the same one. Main-thread only.
    /// </summary>
    public sealed class AssetLoader : IDisposable
    {
        private readonly AssetLoaderId _id;
        private readonly HashSet<UnityEngine.Object> _instances = new HashSet<UnityEngine.Object>();
        // For the AssetManager, which counts what each owner holds. Two, because UnloadAsset must not take what an instance
        // stands on.
        private AssetOwner _loadOwner;
        private AssetOwner _instanceOwner;

        public AssetLoader(FixedString64Bytes id)
        {
            _id = new AssetLoaderId(id);
            HoldNothing();
        }

        public AsyncAssetLoadHandle<T> LoadAssetAsync<T>(AssetAddress address) where T : UnityEngine.Object =>
            AssetManager.LoadAssetAsync<T>(address, _loadOwner);

        /// <summary>Burst-friendly overload: resolves the <see cref="UnmanagedAssetAddress"/> to a managed address.</summary>
        public AsyncAssetLoadHandle<T> LoadAssetAsync<T>(UnmanagedAssetAddress address) where T : UnityEngine.Object =>
            LoadAssetAsync<T>(address.ToManaged());

        /// <summary>
        /// Loads and instantiates a copy; the instance is owned by this loader until destroyed. Null if the address cannot
        /// resolve, or when the loader was disposed before the asset was there.
        /// </summary>
        public async UniTask<T> InstantiateAsync<T>(AssetAddress address) where T : UnityEngine.Object
        {
            var instance = await AssetManager.InstantiateAsync<T>(address, _instanceOwner);
            if (instance != null) _instances.Add(instance);
            return instance;
        }

        /// <summary>
        /// Releases one reference that <see cref="LoadAssetAsync{T}(AssetAddress)"/> of this loader took on
        /// <paramref name="address"/>. What was loaded twice stays until it is released twice, and until then both handles have
        /// it. To end a certain one, release that handle.
        /// </summary>
        public void UnloadAsset(AssetAddress address) => AssetManager.UnloadAsset(address, _loadOwner);

        /// <summary>Destroys an instance from <see cref="InstantiateAsync{T}"/>, releasing its asset reference.</summary>
        public void Destroy(UnityEngine.Object instance)
        {
            if (instance == null) return;
            _instances.Remove(instance);
            AssetManager.Destroy(instance);
        }

        public void Dispose()
        {
            foreach (var instance in _instances)
                if (instance != null) AssetManager.Destroy(instance);
            _instances.Clear();

            AssetManager.UnloadAll(_loadOwner);
            AssetManager.UnloadAll(_instanceOwner); // for a copy that is still on its way, and for one that went with its scene
            HoldNothing();
        }

        // A loader can be used again after Dispose. Then a handle from before does not give back what the new use needs.
        private void HoldNothing()
        {
            _loadOwner = AssetOwner.New(_id);
            _instanceOwner = AssetOwner.New(_id);
        }
    }
}
