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
        private readonly HashSet<string> _inTheApp = new HashSet<string>(StringComparer.Ordinal);
        private readonly string _appFolder;
        private readonly string _downloadsFolder;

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
            _downloadsFolder = downloadsFolder ?? throw new ArgumentNullException(nameof(downloadsFolder));
            if (catalogOfTheApp == null) return;

            _appFolder = appFolder ?? throw new ArgumentNullException(nameof(appFolder));
            foreach (var bundle in catalogOfTheApp.AllBundles)
                if (bundle.Local) _inTheApp.Add(AssetBundleLayout.NameInTheApp(bundle));
        }

        /// <summary>For an app without content inside.</summary>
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

            path = Path.Combine(_downloadsFolder, AssetBundleLayout.NameOfDownload(bundle));
            return File.Exists(path) ? BundlePlace.Downloaded : BundlePlace.Missing;
        }

        /// <summary>Whether the app has the bundle inside, whichever catalog names it.</summary>
        public bool IsInTheApp(CatalogBundle bundle) => _inTheApp.Contains(AssetBundleLayout.NameInTheApp(bundle));

        /// <summary>Whether the bundle has to be downloaded before it can be opened.</summary>
        public bool IsMissing(CatalogBundle bundle) => Find(bundle, out _) == BundlePlace.Missing;
    }
}
