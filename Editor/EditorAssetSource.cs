using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using PFound.ContentDelivery.Core;

namespace PFound.ContentDelivery.Editor
{
    /// <summary>
    /// An <see cref="IAssetSource"/> that resolves an address straight to the live project asset via
    /// <see cref="AssetDatabase"/> — no bundle build, no download, no cache. It stands ahead of
    /// <see cref="RemoteBundleAssetSource"/> in the Editor (see <see cref="EditorFastPathMode"/>) so day-to-day
    /// iteration always loads project truth, never a stale built bundle (the play-mode stale-bundle trap). An
    /// address the map doesn't know returns null so the chain falls through to the real bundle path. Editor-only.
    /// </summary>
    public sealed class EditorAssetSource : IExplainingAssetSource
    {
        // address → the project asset path that backs it (built from the authoring AssetGroups).
        private readonly IReadOnlyDictionary<string, string> _addressToPath;

        public EditorAssetSource(IReadOnlyDictionary<string, string> addressToPath)
        {
            _addressToPath = addressToPath;
        }

        public UniTask<T> LoadAsync<T>(AssetAddress address) where T : Object =>
            ((IExplainingAssetSource)this).LoadAsync<T>(address, _ => { });

        UniTask<T> IExplainingAssetSource.LoadAsync<T>(AssetAddress address, System.Action<System.Exception> missed)
        {
            // Unknown here = not authored in any group → let a lower-priority source try (clean fall-through).
            if (!address.IsValid || !_addressToPath.TryGetValue(address.Value, out var path))
                return UniTask.FromResult<T>(null);
            RemoteBundleAssetSource.AssertNoComponent<T>(address.Value); // AssetDatabase would find it, the app would not

            var asset = LoadFromProject<T>(address.Value, path);
            if (asset == null) missed(new ContentDeliveryException($"The open project has no '{address.Value}' as {typeof(T).Name}: it should be in '{path}'."));
            return UniTask.FromResult(asset);
        }

        private static T LoadFromProject<T>(string address, string path) where T : Object
        {
            // Sub-asset addresses ("main[sub]") pick the representation named `sub` from the asset file,
            // mirroring how the bundle path resolves them (same TrySplitSubAsset selector).
            if (RemoteBundleAssetSource.TrySplitSubAsset(address, out _, out var sub))
            {
                foreach (var representation in AssetDatabase.LoadAllAssetRepresentationsAtPath(path))
                    if (representation is T typed && representation.name == sub)
                        return typed;
                return null;
            }

            return AssetDatabase.LoadAssetAtPath<T>(path);
        }

        // Nothing to free: the editor owns the project assets, this source only points at them.
        public void Release(AssetAddress address) { }
    }
}
