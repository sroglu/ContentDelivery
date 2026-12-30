using System;
using System.IO;
using UnityEngine;
using PFound.ContentDelivery.Core;

namespace PFound.ContentDelivery
{
    /// <summary>
    /// The Unity side of the <c>AssetBundles/&lt;platform&gt;/</c> layout: it resolves the active platform folder,
    /// says where its content lies inside of the app and where its downloads lie, detects whether
    /// real bundles ship embedded, and expands the configured base-URL tokens with the live <c>Application.*</c>
    /// paths. All the string decisions live in the engine-free <see cref="AssetBundleLayout"/>; this type only
    /// supplies Unity's paths and the directory scan around them.
    /// </summary>
    public static class ContentPlatform
    {
        /// <summary>
        /// The folder name for the platform content is built/loaded for. In the editor it maps the active build
        /// target (so authoring writes to the same folder a build would); in a player it maps the runtime platform.
        /// </summary>
        public static string ActivePlatformFolder()
        {
#if UNITY_EDITOR
            return EditorPlatformFolder(UnityEditor.EditorUserBuildSettings.activeBuildTarget);
#else
            return RuntimePlatformFolder(Application.platform);
#endif
        }

        /// <summary>
        /// Where the downloads lie, the bundles and the catalogs from the server. This is the ONE definition of that folder.
        /// It stays out of the backup of the device: the server has these files anyway, and Android no longer backs up an app
        /// with more than 25 MB, so that the save of the player would be lost with them.
        /// <para>
        /// On iOS the call makes the folder, because only a folder that is there can be kept out of the backup. Everywhere it
        /// deletes the folders in which earlier versions had their downloads. Main-thread only: Android does not answer any
        /// other one.
        /// </para>
        /// </summary>
        public static string DownloadsFolder(string platformFolder = null)
        {
            DeleteDownloadsOfEarlierVersions(Application.persistentDataPath);
            string folder = Path.Combine(RootOfDownloads(), ContentDeliveryPaths.ContentFolderName, platformFolder ?? ActivePlatformFolder());
#if UNITY_IOS && !UNITY_EDITOR
            // On a full device it cannot be made. The app opens all the same, with what it has inside.
            try
            {
                Directory.CreateDirectory(folder);
                UnityEngine.iOS.Device.SetNoBackupFlag(folder);
            }
            catch (Exception e) { Debug.LogWarning($"[ContentDelivery] The folder for downloads, '{folder}', cannot be made: {e.Message}"); }
#endif
            return folder;
        }

        // Android has a folder of its own for what does not belong into a backup.
        private static string RootOfDownloads()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var folder = activity.Call<AndroidJavaObject>("getNoBackupFilesDir"))
                return folder.Call<string>("getAbsolutePath");
#else
            return Application.persistentDataPath;
#endif
        }

        // Where earlier versions had their downloads.
        internal static string[] FoldersOfEarlierVersions(string persistentDataPath) => new[]
        {
            Path.Combine(persistentDataPath, AssetBundleLayout.AssetBundlesFolder),
            Path.Combine(persistentDataPath, ContentDeliveryPaths.ContentFolderName, "cache"),
        };

        // Nobody reads them any more, and they lie in the backup. An app also starts when they cannot be deleted.
        internal static void DeleteDownloadsOfEarlierVersions(string persistentDataPath)
        {
            foreach (string folder in FoldersOfEarlierVersions(persistentDataPath))
            {
                if (!Directory.Exists(folder)) continue;
                try
                {
                    Directory.Delete(folder, true);
                    Debug.Log($"[ContentDelivery] Deleted '{folder}'. Earlier versions of the library had their downloads there.");
                }
                catch (Exception e) { Debug.LogWarning($"[ContentDelivery] The downloads of an earlier version stay in '{folder}': {e.Message}"); }
            }
        }

        /// <summary>
        /// streamingAssetsPath/PFoundContent/AssetBundles/&lt;platform&gt; — the content inside of the app: its catalog and
        /// its Local bundles. This is the ONE definition of that folder. The build fills it, the catalog is read from it and
        /// the bundles are opened in it. Never spell it a second time: when two
        /// places disagree, the bundles are missing on a device, and the editor, which reads the project, shows nothing.
        /// In an Android app it is no folder but an address in the package.
        /// </summary>
        public static string GetEmbeddedAssetBundlePath(string platformFolder = null) =>
            Path.Combine(ContentDeliveryPaths.StreamingAssetsContentDirectory, AssetBundleLayout.AssetBundlesFolder, platformFolder ?? ActivePlatformFolder());

        /// <summary>Where the bundles of this app are.</summary>
        /// <param name="catalogOfTheApp">The one that <see cref="EmbeddedCatalogReader"/> has read; null when it has found none.</param>
        internal static BundlePlaces PlacesOf(Catalog catalogOfTheApp, string platformFolder, string downloadsFolder) =>
            new BundlePlaces(catalogOfTheApp, GetEmbeddedAssetBundlePath(platformFolder), downloadsFolder);

        /// <summary>
        /// Whether real shippable bundles are embedded for <paramref name="platformFolder"/>: scans the embedded
        /// folder and returns true only if at least one file is an actual bundle payload (meta files, catalog
        /// artifacts and the pointer files don't count — see <see cref="AssetBundleLayout.IsShippableBundle"/>).
        /// Platforms whose StreamingAssets is not an enumerable directory (Android jar, WebGL) report false.
        /// </summary>
        public static bool HasEmbeddedBundles(string platformFolder = null)
        {
            string dir = GetEmbeddedAssetBundlePath(platformFolder);
            if (!Directory.Exists(dir)) return false;
            foreach (string path in Directory.GetFiles(dir))
                if (AssetBundleLayout.IsShippableBundle(path)) return true;
            return false;
        }

        /// <summary>
        /// Expands <c>{PROJECT}</c> / <c>{persistentDataPath}</c> / <c>{streamingAssetsPath}</c> in a configured base
        /// URL using the live application values. An empty result is the offline signal (<see cref="IsOffline"/>).
        /// </summary>
        public static string ExpandBaseUrl(string baseUrl) =>
            AssetBundleLayout.ExpandTokens(baseUrl, Application.productName, Application.persistentDataPath, Application.streamingAssetsPath);

        /// <summary>An empty (post-expansion) active base URL means offline — nothing to fetch.</summary>
        public static bool IsOffline(string activeBaseUrl) => AssetBundleLayout.IsOfflineBaseUrl(activeBaseUrl);

        // Runtime platform → Unity's standard bundle-folder name (aligned with BuildTarget.ToString()).
        private static string RuntimePlatformFolder(RuntimePlatform platform)
        {
            switch (platform)
            {
                case RuntimePlatform.Android: return "Android";
                case RuntimePlatform.IPhonePlayer: return "iOS";
                case RuntimePlatform.WebGLPlayer: return "WebGL";
                case RuntimePlatform.OSXPlayer:
                case RuntimePlatform.OSXEditor: return "StandaloneOSX";
                case RuntimePlatform.WindowsPlayer:
                case RuntimePlatform.WindowsEditor: return "StandaloneWindows64";
                case RuntimePlatform.LinuxPlayer:
                case RuntimePlatform.LinuxEditor: return "StandaloneLinux64";
                default: return platform.ToString();
            }
        }

#if UNITY_EDITOR
        /// <summary>
        /// A build target → the same folder names the runtime map produces, so authoring and player agree. Public
        /// so editor build configs can resolve the platform folder for an explicitly-chosen target.
        /// </summary>
        public static string EditorPlatformFolder(UnityEditor.BuildTarget target)
        {
            switch (target)
            {
                case UnityEditor.BuildTarget.Android: return "Android";
                case UnityEditor.BuildTarget.iOS: return "iOS";
                case UnityEditor.BuildTarget.WebGL: return "WebGL";
                case UnityEditor.BuildTarget.StandaloneOSX: return "StandaloneOSX";
                case UnityEditor.BuildTarget.StandaloneWindows:
                case UnityEditor.BuildTarget.StandaloneWindows64: return "StandaloneWindows64";
                case UnityEditor.BuildTarget.StandaloneLinux64: return "StandaloneLinux64";
                default: return target.ToString();
            }
        }
#endif
    }
}
