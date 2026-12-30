using System.IO;
using UnityEngine;

namespace PFound.ContentDelivery
{
    /// <summary>
    /// Well-known on-device locations the build pipeline and the runtime must agree on: a folder of its own in
    /// StreamingAssets for what ships inside of the app, and one with the same name for the downloads
    /// (<see cref="ContentPlatform.DownloadsFolder"/>).
    /// </summary>
    public static class ContentDeliveryPaths
    {
        /// <summary>The name of both folders.</summary>
        public const string ContentFolderName = "PFoundContent";

        /// <summary>The folder in StreamingAssets, with the content of every platform. The folder of one platform is
        /// <see cref="ContentPlatform.GetEmbeddedAssetBundlePath"/>.</summary>
        public static string StreamingAssetsContentDirectory =>
            Path.Combine(Application.streamingAssetsPath, ContentFolderName);
    }
}
