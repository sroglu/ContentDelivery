using System;
using System.Linq;

namespace PFound.ContentDelivery.Core
{
    /// <summary>
    /// The pure, engine-free vocabulary of the <c>AssetBundles/&lt;platform&gt;/</c> content layout the app-driven
    /// catalog lifecycle uses: the well-known folder/file names, URL and path joining, base-URL token expansion,
    /// the offline test, and the predicate that decides whether a file inside a platform folder counts as a real
    /// shippable bundle. All of it is string logic with no Unity or filesystem dependency, so the Unity layer
    /// (<c>ContentPlatform</c>, <c>EmbeddedCatalogReader</c>) fills in <c>Application.*</c> paths and directory
    /// scanning around these, and the decisions stay unit-testable under mono.
    /// </summary>
    public static class AssetBundleLayout
    {
        /// <summary>Root folder (under StreamingAssets or a CDN origin) holding per-platform content.</summary>
        public const string AssetBundlesFolder = "AssetBundles";

        /// <summary>
        /// Small text file inside a platform folder naming the catalog file that ships alongside it. PFound's own
        /// pointer-file name — the build pipeline writes it, the embedded reader reads it, so the two stay in step.
        /// </summary>
        public const string EmbeddedCatalogPointerFileName = "embedded-catalog-pointer.txt";

        private const string RemotePointerName = "remote-catalog-pointer", RemotePointerEnding = ".txt";

        /// <summary>
        /// Fixed pointer file the remote publishes so the app can discover the current catalog file name without a
        /// directory listing. PFound's own name (the publish step writes it, the resolver reads it).
        /// </summary>
        public const string RemoteCatalogPointerFileName = RemotePointerName + RemotePointerEnding;

        /// <summary>
        /// The pointer that only the apps of one version ask for. Content is made for one version of the app, and all of them ask
        /// the same server. With one pointer for all, the content for a new app would end the updates of everybody who does not
        /// have that app yet.
        /// </summary>
        public static string RemoteCatalogPointerFileNameFor(string appVersion) =>
            RemotePointerName + "-" + CatalogNameVersion.SpellAppVersion(appVersion) + RemotePointerEnding;

        /// <summary>Whether a file with this name is a pointer on the server, the general one or the one of a version.</summary>
        public static bool IsRemoteCatalogPointer(string fileName) =>
            fileName.StartsWith(RemotePointerName, StringComparison.OrdinalIgnoreCase) &&
            fileName.EndsWith(RemotePointerEnding, StringComparison.OrdinalIgnoreCase);

        /// <summary>The key in the remote pointer file whose value is the current catalog file name.</summary>
        public const string CatalogFileNameKey = "catalogFileName";

        // ----- URL / path joining (kept identical so writer and reader never disagree) -----

        /// <summary>Joins a base and a segment with a single '/', tolerating a trailing slash on the base.</summary>
        public static string CombineUrl(string baseUrl, string segment)
        {
            if (string.IsNullOrEmpty(baseUrl)) return segment ?? string.Empty;
            if (string.IsNullOrEmpty(segment)) return baseUrl;
            bool hasSlash = baseUrl[baseUrl.Length - 1] == '/';
            return hasSlash ? baseUrl + segment : baseUrl + "/" + segment;
        }

        /// <summary>
        /// Whether a path leads into the package of an Android app ("jar:file://...") or to a server. .NET finds no file there.
        /// </summary>
        public static bool IsUrl(string path) => path.Contains("://");

        /// <summary>The <c>AssetBundles/&lt;platform&gt;</c> tail appended to any root (URL or local base).</summary>
        public static string PlatformSubPath(string platformDirectory) =>
            CombineUrl(AssetBundlesFolder, platformDirectory);

        /// <summary>
        /// Whether a name from the network is the name of a file and no path. The app looks for such a file in its cache and
        /// writes it there, and nobody outside may lead it to another folder. The colon is for a drive, "C:file" on Windows.
        /// </summary>
        public static bool IsFileName(string name) =>
            !string.IsNullOrEmpty(name) && name != "." && name != ".." && name.IndexOfAny(s_pathSeparators) < 0;

        private static readonly char[] s_pathSeparators = { '/', '\\', ':' };

        // ----- the name of a bundle's file in each of its places (see BundlePlaces) -----

        /// <summary>
        /// On the server: <c>&lt;folder&gt;/&lt;bundle name&gt;_&lt;hash of the bytes that are sent&gt;</c>, so a person who looks there finds
        /// his way. The hash stays in it: the same name is always the same file. With an earlier catalog, which knows no
        /// folders, it is the hash alone.
        /// </summary>
        public static string NameOnServer(CatalogBundle bundle) => string.IsNullOrEmpty(bundle.Folder)
            ? bundle.Hash
            : CombineUrl(SafeFolder(bundle.Folder), SafeName(bundle.Name) + "_" + bundle.Hash);

        /// <summary>The folder of the catalogs on the server. The pointers lie beside it and not in it: their place never changes.</summary>
        public const string CatalogsFolder = "Catalogs";

        /// <summary>A catalog on the server, by the name that a pointer gives it.</summary>
        public static string CatalogOnServer(string fileName) => CombineUrl(CatalogsFolder, fileName);

        /// <summary>The same for a folder, which can lie in others: <c>Places/Forest</c>.</summary>
        public static string SafeFolder(string folder) => string.Join("/", folder.Split('/').Select(SafeName));

        /// <summary>
        /// The name as it can stand in an address and on every disk: a sign that is no plain letter, no digit and none of "-_." becomes
        /// "-", and so does a dot at the beginning.
        /// </summary>
        public static string SafeName(string name)
        {
            char[] signs = name.ToCharArray();
            for (int i = 0; i < signs.Length; i++)
            {
                char c = signs[i];
                bool isPlain = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_' || (c == '.' && i > 0);
                if (!isPlain) signs[i] = '-';
            }
            return new string(signs);
        }

        /// <summary>
        /// Among the downloads: the hash of the bundle as Unity opens it. What was packed for the way is unpacked by then.
        /// </summary>
        public static string NameOfDownload(CatalogBundle bundle) =>
            string.IsNullOrEmpty(bundle.UncompressedHash) ? bundle.Hash : bundle.UncompressedHash;

        /// <summary>
        /// Inside of the app: the same hash with an ending. Unity's Android build stores a file with this ending as it is, any
        /// other one it compresses, and what lies compressed in the app is read more slowly.
        /// </summary>
        public static string NameInTheApp(CatalogBundle bundle) => NameOfDownload(bundle) + ".bundle";

        // ----- base-URL token expansion (capability 5) -----

        /// <summary>
        /// Expands the three supported tokens in a configured base URL: <c>{PROJECT}</c>, <c>{persistentDataPath}</c>
        /// and <c>{streamingAssetsPath}</c>. The caller supplies the runtime values (the Unity layer passes
        /// <c>Application.*</c>). A token whose value is null is left untouched.
        /// </summary>
        public static string ExpandTokens(string baseUrl, string project, string persistentDataPath, string streamingAssetsPath)
        {
            if (string.IsNullOrEmpty(baseUrl)) return baseUrl;
            string result = baseUrl;
            if (project != null) result = result.Replace("{PROJECT}", project);
            if (persistentDataPath != null) result = result.Replace("{persistentDataPath}", persistentDataPath);
            if (streamingAssetsPath != null) result = result.Replace("{streamingAssetsPath}", streamingAssetsPath);
            return result;
        }

        /// <summary>An empty (post-expansion) active base URL means "no remote origin configured" — offline mode.</summary>
        public static bool IsOfflineBaseUrl(string activeBaseUrl) => string.IsNullOrEmpty(activeBaseUrl);

        // ----- embedded-bundle presence (capability 5) -----

        /// <summary>
        /// Whether a file name inside a platform folder is a real shippable bundle payload (so a folder that holds one
        /// counts as carrying embedded content). Rejects the non-payload sidecars: Unity meta files, the pointer
        /// files, and any catalog artifact (<c>catalog*</c>). The argument may be a bare name or a full path — only the
        /// leaf is judged.
        /// </summary>
        public static bool IsShippableBundle(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return false;
            string leaf = LeafName(fileName);
            if (leaf.Length == 0) return false;

            bool isSidecar =
                leaf.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) ||
                IsCatalog(leaf) ||
                string.Equals(leaf, EmbeddedCatalogPointerFileName, StringComparison.OrdinalIgnoreCase) ||
                IsRemoteCatalogPointer(leaf);
            return !isSidecar;
        }

        /// <summary>
        /// Whether a file with this name is a catalog, see <see cref="CatalogNameVersion.Compose"/>. Capital letters do not matter,
        /// as on many disks.
        /// </summary>
        public static bool IsCatalog(string fileName) => fileName.StartsWith("catalog", StringComparison.OrdinalIgnoreCase);

        private static string LeafName(string path)
        {
            int slash = path.LastIndexOfAny(s_separators);
            return slash < 0 ? path : path.Substring(slash + 1);
        }

        private static readonly char[] s_separators = { '/', '\\' };
    }
}
