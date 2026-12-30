using System;
using System.Collections.Generic;
using System.IO;

namespace PFound.ContentDelivery.Core
{
    /// <summary>The place of a bundle, see <see cref="BundlePlaces"/>.</summary>
    public enum BundlePlace
    {
        /// <summary>Inside of the app. It is opened there and never copied.</summary>
        InTheApp,

        /// <summary>Among the downloads.</summary>
        Downloaded,

        /// <summary>In neither of them. The server has it, under <see cref="AssetBundleLayout.NameOnServer"/>.</summary>
        Missing,
    }

    /// <summary>
    /// Says where the bundles are: inside of the app, among its downloads, or missing. Whoever needs one asks here, so a load,
    /// a preload and a download never disagree.
    /// <para>
    /// What lies inside is known from the catalog of the app alone: its bundles with <see cref="CatalogBundle.Local"/>. In a
    /// catalog from the server this mark says that the newest app has the bundle inside. An older one does not have it, and
    /// downloads it like any other.
    /// </para>
    /// </summary>
    public sealed class BundlePlaces
    {
        // The files inside of the app and how large they are, in bytes.
        private readonly Dictionary<string, long> _inTheApp = new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly string _appFolder;

        /// <summary>Where the downloads lie.</summary>
        public string DownloadsFolder { get; }

        /// <summary>The catalog that lies inside of the app; null when there is none.</summary>
        internal Catalog CatalogOfTheApp { get; }

        /// <param name="catalogOfTheApp">
        /// The catalog that lies inside of the app, never one from the server. Null when there is none: then every bundle has to
        /// be downloaded.
        /// </param>
        /// <param name="appFolder">
        /// Where the bundles of that catalog lie. On Android this is an address in the package of the app, in which .NET finds no
        /// file. So nobody looks whether they are there.
        /// </param>
        /// <param name="downloadsFolder">Where the downloads lie. The folder does not have to be there yet.</param>
        public BundlePlaces(Catalog catalogOfTheApp, string appFolder, string downloadsFolder)
        {
            DownloadsFolder = downloadsFolder ?? throw new ArgumentNullException(nameof(downloadsFolder));
            CatalogOfTheApp = catalogOfTheApp;
            if (catalogOfTheApp == null) return;

            _appFolder = appFolder ?? throw new ArgumentNullException(nameof(appFolder));
            foreach (var bundle in catalogOfTheApp.AllBundles)
                if (bundle.Local) _inTheApp[AssetBundleLayout.NameInTheApp(bundle)] = bundle.SizeBytes;
        }

        /// <summary>For an app without content inside: every bundle is a download.</summary>
        public BundlePlaces(string downloadsFolder) : this(null, null, downloadsFolder) { }

        /// <summary>Looks in the app first, then among the downloads.</summary>
        /// <param name="path">The file to open. For a missing bundle the one that its download makes.</param>
        public BundlePlace Find(CatalogBundle bundle, out string path)
        {
            if (IsInTheApp(bundle))
            {
                path = AssetBundleLayout.CombineUrl(_appFolder, AssetBundleLayout.NameInTheApp(bundle));
                return BundlePlace.InTheApp;
            }

            path = PathOfDownload(bundle);
            return File.Exists(path) ? BundlePlace.Downloaded : BundlePlace.Missing;
        }

        /// <summary>The file that a download of the bundle makes, whether it is there or not.</summary>
        internal string PathOfDownload(CatalogBundle bundle) =>
            Path.Combine(DownloadsFolder, AssetBundleLayout.NameOfDownload(bundle));

        /// <summary>Whether the app has the bundle inside, whichever catalog names it.</summary>
        public bool IsInTheApp(CatalogBundle bundle) => TryGetSizeInTheApp(bundle, out _);

        /// <summary>
        /// The same, and how large its file there is. The catalog of the app says it, because .NET finds no file in the package of
        /// an Android app.
        /// </summary>
        public bool TryGetSizeInTheApp(CatalogBundle bundle, out long bytes) =>
            _inTheApp.TryGetValue(AssetBundleLayout.NameInTheApp(bundle), out bytes);

        /// <summary>Whether the bundle has to be downloaded before it can be opened.</summary>
        public bool IsMissing(CatalogBundle bundle) => Find(bundle, out _) == BundlePlace.Missing;

        /// <summary>
        /// Those of the bundles that have to be downloaded, in the same order and each of them once. Many assets need the same
        /// bundles, so a list of what they need names one many times.
        /// </summary>
        public List<CatalogBundle> MissingOf(IEnumerable<CatalogBundle> bundles)
        {
            var missing = new List<CatalogBundle>();
            var asked = new HashSet<string>(StringComparer.Ordinal);
            foreach (var bundle in bundles)
                if (asked.Add(bundle.Name) && IsMissing(bundle)) missing.Add(bundle);
            return missing;
        }
    }
}
