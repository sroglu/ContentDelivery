using System.IO;
using UnityEngine;

namespace PFound.ContentDelivery
{
    /// <summary>
    /// Well-known on-device locations the build pipeline and the runtime must agree on: one folder of its own in
    /// StreamingAssets for what ships inside of the app, and one under persistentDataPath for the disk cache of
    /// provisioned bundles.
    /// </summary>
    public static class ContentDeliveryPaths
    {
        /// <summary>The name of both folders.</summary>
        public const string ContentFolderName = "PFoundContent";

        /// <summary>The folder in StreamingAssets, with the content of every platform. The folder of one platform, as a path
        /// and as a URL, is <see cref="ContentPlatform.GetEmbeddedAssetBundlePath"/>.</summary>
        public static string StreamingAssetsContentDirectory =>
            Path.Combine(Application.streamingAssetsPath, ContentFolderName);

        /// <summary>Default disk cache for provisioned bundles (content-addressed by hash).</summary>
        public static string DefaultCacheDirectory =>
            Path.Combine(Application.persistentDataPath, ContentFolderName, "cache");
    }
}
