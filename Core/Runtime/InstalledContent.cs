using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace PFound.ContentDelivery.Core
{
    /// <summary>What it means that the server names a certain catalog, see <see cref="InstalledContent.Judge"/>.</summary>
    public enum ContentVerdict
    {
        /// <summary>The device has this content and takes it, now or at the next start.</summary>
        NothingNew = 0,

        /// <summary>The owner has gone back to it. The device still has it, so nothing has to be loaded.</summary>
        WentBack,

        /// <summary>
        /// It has to be loaded: its catalog, then <see cref="InstalledContent.MissingBundles"/>, then
        /// <see cref="InstalledContent.Ready"/>.
        /// </summary>
        Load,

        /// <summary>It is older than the content of the app. That one is taken, and nothing has to be loaded.</summary>
        OlderThanTheApp,

        /// <summary>It did not work on this device and is ignored.</summary>
        KnownAsBad,

        /// <summary>It is made for another version of the app and is ignored.</summary>
        ForAnotherApp,

        /// <summary>This is not the name of a catalog, or the name of an unfinished one. It is ignored.</summary>
        NoCatalog,
    }

    /// <summary>
    /// Decides which content a start of the app takes. A content is a catalog and the bundles it names. One is inside of the
    /// app: it is always there, always whole, and it works. Newer ones come from a server, and such a one can be broken, so that
    /// the first screen does not open or the app even ends. The children who use it cannot repair that. Therefore:
    /// <list type="bullet">
    ///   <item>New content is on trial until the app says that it works.</item>
    ///   <item>Two starts without that word make it bad, and so does the word that it does not work. This device never takes
    ///         and never loads it again. One that has worked before has four such starts.</item>
    ///   <item>A start that ends while the app is in the background counts half: often only the child has gone home.</item>
    ///   <item>Often it is not the content but a file that this device has damaged. So after a start without that word all its
    ///         files are compared, and a damaged one is deleted and comes again. As long as the device does not delete it, another
    ///         content is taken, and no start counts against this one.</item>
    ///   <item>Then the last content that has worked is taken, and without one the content of the app.</item>
    ///   <item>When the owner goes back to an earlier content on the server, the devices go back too.</item>
    ///   <item>After an update of the app the content inside of it wins, and all others are forgotten.</item>
    /// </list>
    /// What a device knows about its contents stands in a note among the downloads (<see cref="ContentNote"/>). It is written
    /// before a content on trial is touched, so an app that ends at any moment does not try the same one for ever. A start
    /// without news does not write it: with a content that has worked, an empty file lies beside it until the word comes, and
    /// with the content of the app nothing is written at all.
    /// <para>
    /// A start: <see cref="Open"/>. When the server has named a catalog, <see cref="Judge"/>, and if it says so the download: the
    /// catalog into its place, then <see cref="MissingBundles"/>, then <see cref="Ready"/>, and when that says no, all three once
    /// more. <see cref="Begin"/> before anything of the content is opened; what the server says after that is for the next start.
    /// When the first screen stands <see cref="Works"/> and <see cref="Sweep"/>, otherwise <see cref="Fails"/>, and the session
    /// goes on with the content of the app. <see cref="GoesToBackground"/> and <see cref="ComesToFront"/> whenever that happens.
    /// </para>
    /// Not made for several threads: the calls have to come one after another. Nothing here asks the network.
    /// </summary>
    public sealed class InstalledContent
    {
        // Each start that has taken a content and has not said that it works raises the doubt about it. When the content has
        // worked before, something else is to blame more often.
        private const int IsBadAt = 8;
        private const int StartOnTrial = 4;
        private const int StartOfGood = 2;

        private readonly DownloadedFiles _files;
        private readonly NoteFile _file;
        private readonly ContentNote _note;
        private readonly string _versionInNames; // of the app, as the names of its catalogs spell it
        private NotedContent _chosen;            // none is the content of the app
        private string _loading = string.Empty;  // the catalog of what is loaded in this session
        private int _doubtBefore;                // about the content in use, before this start
        private bool _isInBackground;
        private bool _hasBegun;
        private bool _hasWorked;

        internal InstalledContent(IDownloadsFolder folder, string appVersion, string catalogInTheApp, DownloadedFiles files)
        {
            _files = files;
            _file = new NoteFile(folder);
            _note = _file.Read(appVersion, catalogInTheApp);
            _versionInNames = CatalogNameVersion.Parse(CatalogNameVersion.Compose("app", appVersion, 0)).AppVersion;

            // The last start has taken the good content and has not said how it was. When there is a doubt about it in the note,
            // it stands for that same start: with one the marker is not made.
            if (_file.IsMarked && !_note.Good.IsNone && _note.DoubtOf(_note.Good.Catalog) == 0)
                _note.SetDoubt(_note.Good.Catalog, StartOfGood);

            // Before another one is chosen: a trial that only made room for the next content could come back with its two starts.
            foreach (string catalog in _note.WithDoubt(IsBadAt)) _note.CallBad(catalog);
            foreach (NotedContent content in new[] { _note.Good, _note.Trial, _note.Next })
                if (_note.DoubtOf(content.Catalog) > 0) _files.DeleteDamaged(content);
            Choose();
        }

        /// <param name="folder">Where the downloads of this app lie, all directly in it. It does not have to be there yet.</param>
        /// <param name="appVersion">The version of the app. Its catalogs carry it in their names.</param>
        /// <param name="catalogInTheApp">The file name of the catalog inside of the app; null when it has no content inside.</param>
        /// <param name="isInTheApp">
        /// Whether a bundle, of any catalog, lies inside of the app. Then nobody looks for it in the folder.
        /// </param>
        /// <param name="decode">
        /// Opens the bytes of a catalog file, see <see cref="CatalogCodec"/>. Throws a <see cref="ContentDeliveryException"/>
        /// when they are damaged. Any other error is a mistake in it and is not caught here.
        /// </param>
        /// <param name="hasher">Has made the hashes that <see cref="Ready"/> gets, and the names of the bundles.</param>
        /// <remarks>
        /// After a start without the good word this reads all bundles of that content and compares them. For 100 MB that takes
        /// half a second on a Mac with SHA-256, so it is best called away from the main thread. The three functions run there too.
        /// </remarks>
        public static InstalledContent Open(
            string folder, string appVersion, string catalogInTheApp,
            Func<CatalogBundle, bool> isInTheApp, Func<byte[], Catalog> decode, IContentHasher hasher)
        {
            var downloads = new DownloadsFolder(folder ?? throw new ArgumentNullException(nameof(folder)));
            return new InstalledContent(
                downloads, appVersion ?? throw new ArgumentNullException(nameof(appVersion)), catalogInTheApp ?? string.Empty,
                new DownloadedFiles(
                    downloads,
                    isInTheApp ?? throw new ArgumentNullException(nameof(isInTheApp)),
                    decode ?? throw new ArgumentNullException(nameof(decode)),
                    hasher ?? throw new ArgumentNullException(nameof(hasher))));
        }

        /// <summary>
        /// The content that this session takes or has taken, by the file name of its catalog. It can change until
        /// <see cref="Begin"/>, and with <see cref="Fails"/>.
        /// <para>
        /// Null when there is none at all, in an app without content inside. Such an app has to be ready for that in every start,
        /// also after <see cref="Begin"/>: when the only content that it had is bad, it has none until the owner publishes
        /// another one.
        /// </para>
        /// </summary>
        public string Chosen => !_chosen.IsNone ? _chosen.Catalog : _note.CatalogInTheApp.Length > 0 ? _note.CatalogInTheApp : null;

        /// <summary>Whether <see cref="Chosen"/> lies inside of the app. All others lie among the downloads.</summary>
        public bool IsContentOfTheApp => _chosen.IsNone;

        /// <summary>
        /// The chosen content still has to show that it works. That is new content, and also a good one after a start that has not
        /// said so.
        /// </summary>
        public bool IsOnTrial =>
            !_chosen.IsNone && (_chosen.Catalog == _note.Trial.Catalog || _note.DoubtOf(_chosen.Catalog) > 0);

        // The newest one that is complete. An incomplete one is not chosen but keeps its place: often only one file is missing,
        // and the server may still name it.
        private void Choose()
        {
            if (_files.IsComplete(_note.Next))
            {
                _note.Trial = _note.Next;
                _note.Next = default;
                _chosen = _note.Trial;
            }
            else _chosen = _files.IsComplete(_note.Trial) ? _note.Trial : GoodOrNone();
        }

        private NotedContent GoodOrNone() => _files.IsComplete(_note.Good) ? _note.Good : default;

        /// <summary>
        /// What does it mean that the server names this catalog? Before <see cref="Begin"/> it can change <see cref="Chosen"/>.
        /// </summary>
        /// <param name="catalog">The file name that <see cref="RemoteCatalogPointerReader"/> has read, so it is no path.</param>
        public ContentVerdict Judge(string catalog)
        {
            if (string.IsNullOrEmpty(catalog)) throw new ArgumentException("The server has named no catalog.", nameof(catalog));

            var named = CatalogNameVersion.Parse(catalog);
            bool isInTheApp = catalog == _note.CatalogInTheApp; // it fits and it works, whatever its name looks like
            if (!isInTheApp && !DownloadedFiles.IsKnownAsCatalog(catalog)) return ContentVerdict.NoCatalog;
            if (!isInTheApp && _note.IsBad(catalog)) return ContentVerdict.KnownAsBad;
            if (!isInTheApp && IsForAnotherApp(named)) return ContentVerdict.ForAnotherApp;

            // A content that is older than the app stands for the one inside: nobody has published since the app was built, or the
            // owner has gone back to that time.
            bool isOlder = named.IsOlderThan(CatalogNameVersion.Parse(_note.CatalogInTheApp));
            bool hasGoneBack = isInTheApp || isOlder ? ForgetAll() : ForgetWhatCameAfter(catalog, named);

            bool isHere = isInTheApp || isOlder || _files.IsComplete(_note.Find(catalog));
            _loading = isHere ? string.Empty : catalog;

            // The chosen one can have lost a file since it was chosen, and the last file of another one can have come a moment ago.
            if (!_hasBegun && (hasGoneBack || isHere != (catalog == _chosen.Catalog))) Choose();
            if (hasGoneBack) _file.TryWrite(_note);

            if (!isHere) return ContentVerdict.Load;
            return isOlder ? ContentVerdict.OlderThanTheApp : hasGoneBack ? ContentVerdict.WentBack : ContentVerdict.NothingNew;
        }

        // The server is followed, also back: what it had named after this content was taken back by the owner. That is forgotten
        // and not bad, because he can name it again. Returns whether there was something.
        private bool ForgetWhatCameAfter(string catalog, CatalogNameVersion named)
        {
            if (catalog == _note.Good.Catalog) return Drop(ref _note.Trial) | Drop(ref _note.Next);
            if (catalog == _note.Trial.Catalog) return Drop(ref _note.Next);
            // The device does not know it yet, so the numbers in the names tell what came later. The good content stays all the
            // same until this one has worked: without it a broken download would throw the device back to the content of the app.
            return DropNewer(ref _note.Trial, named) | DropNewer(ref _note.Next, named);
        }

        private bool ForgetAll() => Drop(ref _note.Good) | Drop(ref _note.Trial) | Drop(ref _note.Next);

        private static bool DropNewer(ref NotedContent content, CatalogNameVersion than) =>
            than.IsOlderThan(CatalogNameVersion.Parse(content.Catalog)) && Drop(ref content);

        private static bool Drop(ref NotedContent content)
        {
            bool wasThere = !content.IsNone;
            content = default;
            return wasThere;
        }

        private bool IsForAnotherApp(CatalogNameVersion named) =>
            named.Parsed && named.CompareTo(new CatalogNameVersion(_versionInNames, named.Build)) != 0;

        /// <summary>
        /// The bundles that have to be loaded before a content is complete: they lie neither in the app nor among the downloads.
        /// A file that is cut off is deleted here, because <see cref="BundleProvisioner"/> trusts a file by its name and would
        /// never fetch it again. When the device does not delete it, it is named each time, and <see cref="Ready"/> says no.
        /// Nothing has to be loaded for a content that is not the one to load any more: the server can name something else while
        /// its catalog comes.
        /// </summary>
        /// <param name="catalog">
        /// The name that <see cref="Judge"/> wants to have loaded. The file has to lie in its place each time before this is
        /// called: <see cref="Sweep"/> reads there which bundles it must not delete.
        /// </param>
        /// <param name="opened">
        /// What stands in it. Whoever has loaded it has checked it: the file name of a bundle must be no path, because this can
        /// delete that file.
        /// </param>
        public IReadOnlyList<CatalogBundle> MissingBundles(string catalog, Catalog opened)
        {
            if (opened == null) throw new ArgumentNullException(nameof(opened));
            if (catalog != _loading) return Array.Empty<CatalogBundle>();
            if (!_files.Has(catalog)) throw new InvalidOperationException("First the file '" + catalog + "' has to lie among the downloads.");

            var missing = _files.DeleteBrokenAndListMissing(opened, compareBytes: _note.DoubtOf(catalog) > 0);
            if (!_hasBegun) Choose(); // the chosen one can have needed a file that was damaged
            return missing;
        }

        /// <summary>
        /// The content that had to be loaded is here. Before <see cref="Begin"/> it is chosen at once, later it waits for the
        /// next start.
        /// </summary>
        /// <param name="hash">Of the bytes of the catalog as they came from the server. A later start compares it with the file.</param>
        /// <returns>
        /// Whether that is true. False when a file of it is missing or damaged: one that was here when the download began can be
        /// deleted since, <see cref="MissingBundles"/> names it then. False also when it is not the one to load any more. Nothing
        /// is noted then, so a content that waits keeps its place.
        /// </returns>
        public bool Ready(string catalog, string hash)
        {
            if (string.IsNullOrEmpty(hash)) throw new ArgumentException("The hash of the catalog file is missing.", nameof(hash));

            var content = new NotedContent(catalog, hash);
            if (catalog != _loading || !_files.IsComplete(content)) return false;

            _loading = string.Empty;
            // It has a place in the note already when only a file of it was missing, and keeps that: a good content that has got a
            // lost bundle back is still the last one that has worked.
            _note.Add(content);
            if (!_hasBegun) Choose();
            _file.TryWrite(_note);
            return true;
        }

        /// <summary>
        /// This session takes the chosen content now, before anything of it is opened. Returns <see cref="Chosen"/>: when the note
        /// cannot be written, no content on trial is taken but the next one in the line.
        /// </summary>
        public string Begin()
        {
            if (_hasBegun) throw new InvalidOperationException("This session has begun already, with '" + Chosen + "'.");
            _hasBegun = true;

            // First the count, then the content. Without the note nobody would count, and a content that ends the app would be
            // taken for ever.
            while (!TryCountStart())
                _chosen = _chosen.Catalog == _note.Trial.Catalog ? GoodOrNone() : default;
            WriteAll(); // what this start has found out. Without it the next one finds out the same.
            // When there is no room even for that, the content is taken all the same. It has worked.
            if (!_chosen.IsNone && !IsOnTrial) _file.Mark();
            return Chosen;
        }

        // Only when the note says already what the marker says, because that one goes.
        private void WriteAll()
        {
            if (_file.TryWrite(_note)) _file.Unmark();
        }

        // False when it has to be counted and that does not work.
        private bool TryCountStart()
        {
            _doubtBefore = _note.DoubtOf(_chosen.Catalog);
            if (!IsOnTrial) return true;
            CountStart();
            if (_file.TryWrite(_note)) return true;
            _note.SetDoubt(_chosen.Catalog, _doubtBefore);
            return false;
        }

        // Always from the doubt before it, so it can be done again: an app comes and goes many times in one start.
        // In the background it counts half. The child has gone home while the loading page stood, and the system has ended the app
        // later: that is no fault of the content. But everybody goes home from a first screen that hangs, so it cannot count
        // nothing at all.
        private void CountStart()
        {
            int start = _chosen.Catalog == _note.Good.Catalog ? StartOfGood : StartOnTrial;
            _note.SetDoubt(_chosen.Catalog, _doubtBefore + (_isInBackground ? start / 2 : start));
        }

        /// <summary>
        /// The app goes into the background and often does not come back from there. Until <see cref="ComesToFront"/> this start
        /// counts half. Both can be called at any time and more than once, but not while another call is still running. The note
        /// is written before this returns, because the app may stand still right after it.
        /// </summary>
        public void GoesToBackground() => SetBackground(true);

        /// <summary>The app is in front again, so this start counts as a whole one again.</summary>
        public void ComesToFront() => SetBackground(false);

        private void SetBackground(bool isInBackground)
        {
            _isInBackground = isInBackground;
            if (!_hasBegun || _hasWorked || _chosen.IsNone) return; // nothing is counted
            CountStart();
            _file.TryWrite(_note);
            _file.Unmark(); // it stands for a whole start. When the note is refused, going home does not count at all.
        }

        /// <summary>The app says that the first screen stands.</summary>
        public void Works()
        {
            RequireBegun();
            _hasWorked = true;
            if (_chosen.IsNone) return;

            _doubtBefore = 0;
            _note.SetDoubt(_chosen.Catalog, 0);
            // It is not in the line any more when the owner has gone back while this session was running. Then it stays forgotten.
            if (!_note.Find(_chosen.Catalog).IsNone)
            {
                _note.Forget(_chosen.Catalog);
                _note.Good = _chosen;
            }
            _file.TryWrite(_note);
            _file.Unmark();
        }

        /// <summary>
        /// The app says that the content does not work. The session goes on with the content of the app. False when that one was
        /// in use already: then nothing has changed.
        /// </summary>
        /// <param name="fileWasDamaged">
        /// Only a file on this device is to blame, and it is deleted when that was possible. The content may be loaded again. But
        /// this start counts, also for a content that had worked before: a device that damages its files again and again must not
        /// try it for ever.
        /// </param>
        public bool Fails(bool fileWasDamaged)
        {
            RequireBegun();
            if (_chosen.IsNone) return false;

            string catalog = _chosen.Catalog;
            CountStart(); // for one that has worked before only the marker has done it yet
            if (!fileWasDamaged || _note.DoubtOf(catalog) >= IsBadAt) _note.CallBad(catalog);
            _chosen = default;
            _hasWorked = false;
            if (_note.IsBad(_loading)) _loading = string.Empty; // the owner had taken it back and named it again in this session
            WriteAll();
            return true;
        }

        /// <summary>
        /// Deletes what nobody needs any more: catalogs, bundles and unfinished files. The good content stays, the one on trial,
        /// the one that waits, the one in use and the one that this session loads, each with its catalog and all its bundles.
        /// Only after <see cref="Works"/>: until then an earlier content can be the last way out. What an earlier session has
        /// loaded in part goes too, unless the server has named it again. So this is best called when the server has answered.
        /// </summary>
        public void Sweep()
        {
            if (!_hasWorked) throw new InvalidOperationException("Nothing is deleted before the app has said that the content works.");

            // When the device was full, the note on the disk is an older one, and the next start goes by that one.
            ContentNote onDisk = _file.Read(_note.AppVersion, _note.CatalogInTheApp);
            _files.KeepOnly(
                new[] { _chosen, _note.Good, _note.Trial, _note.Next, onDisk.Good, onDisk.Trial, onDisk.Next }, _loading);
            WriteAll(); // now there may be room for it
            _file.DeleteLeftover();
        }

        private void RequireBegun()
        {
            if (!_hasBegun) throw new InvalidOperationException("This session has not begun, so nothing can be said about its content.");
        }
    }

    /// <summary>What of the contents lies in the folder of the downloads. Opens their catalogs to know it.</summary>
    internal sealed class DownloadedFiles
    {
        private const int ShortestHash = 16; // digits, those of XxHash3; SHA-256 has 64

        private readonly IDownloadsFolder _folder;
        private readonly Func<CatalogBundle, bool> _isInTheApp;
        private readonly Func<byte[], Catalog> _decode;
        private readonly IContentHasher _hasher;

        // Damaged, and the device does not delete them. As long as such a file lies there, only its bytes can say that it is
        // right, not its name and its size. For several threads: comparing bytes takes long and is best done beside the others.
        private readonly ConcurrentDictionary<string, bool> _stuck = new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);

        public DownloadedFiles(
            IDownloadsFolder folder, Func<CatalogBundle, bool> isInTheApp, Func<byte[], Catalog> decode, IContentHasher hasher)
        {
            _folder = folder;
            _isInTheApp = isInTheApp;
            _decode = decode;
            _hasher = hasher;
        }

        /// <summary>
        /// The catalog lies in the folder with the right bytes, and every bundle it names lies in the app or in the folder with
        /// the right size. The bytes of a bundle are only read when its size is another one, or when it was damaged and could not
        /// be deleted. For all of them that would take too long in every start.
        /// </summary>
        public bool IsComplete(NotedContent content)
        {
            if (content.IsNone || !TryOpen(content, out Catalog catalog)) return false;
            foreach (CatalogBundle bundle in catalog.AllBundles)
                if (!IsHere(bundle)) return false;
            return true;
        }

        public bool Has(string file) => _folder.TryGetSize(file, out _);

        /// <summary>A disk changes bytes and not the size, so <see cref="IsComplete"/> does not see that.</summary>
        public void DeleteDamaged(NotedContent content)
        {
            if (TryOpen(content, out Catalog catalog)) DeleteBrokenAndListMissing(catalog, compareBytes: true);
        }

        public IReadOnlyList<CatalogBundle> DeleteBrokenAndListMissing(Catalog catalog, bool compareBytes)
        {
            var missing = new List<CatalogBundle>();
            foreach (CatalogBundle bundle in catalog.AllBundles)
            {
                string file = AssetBundleLayout.NameOfDownload(bundle);
                if (IsHere(bundle) && (!compareBytes || _isInTheApp(bundle) || HasRightBytes(file))) continue;
                _folder.Delete(file); // when it lies there and is damaged
                if (_folder.TryGetSize(file, out _)) _stuck[file] = true;
                missing.Add(bundle);
            }
            return missing;
        }

        private bool IsHere(CatalogBundle bundle)
        {
            if (_isInTheApp(bundle)) return true;
            string file = AssetBundleLayout.NameOfDownload(bundle);
            if (!_folder.TryGetSize(file, out long size)) return false;
            // The catalog knows the size of the download. A packed bundle lies here unpacked, and nobody has said how large.
            bool isKnown = bundle.SizeBytes > 0 && bundle.Compression == BundleCompression.None;
            // Another size can also be a mistake in this catalog. The file may belong to a content that works, so its bytes
            // decide and not the catalog of one that nobody has tried yet.
            bool looksRight = (!isKnown || size == bundle.SizeBytes) && !_stuck.ContainsKey(file);
            return looksRight || HasRightBytes(file);
        }

        // Its name is the hash of them.
        private bool HasRightBytes(string file) =>
            _folder.TryHash(file, _hasher, out string hash) && string.Equals(hash, file, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Deletes every catalog, every bundle and every unfinished file that belongs to none of these contents. Files of
        /// others stay.
        /// </summary>
        /// <param name="loading">The catalog of what is loaded just now, empty when nothing is.</param>
        public void KeepOnly(IEnumerable<NotedContent> contents, string loading)
        {
            var needed = new HashSet<string>(StringComparer.Ordinal);
            // When a catalog cannot be read, nobody knows which bundles it needs. Then all of them stay.
            bool areBundlesKnown = true;
            foreach (NotedContent content in contents)
                if (!content.IsNone && needed.Add(content.Catalog)) areBundlesKnown &= TryAddBundles(content, needed);
            // Not so for this one: until its catalog is here, no bundle was loaded for it.
            if (loading.Length > 0 && needed.Add(loading)) TryAddBundles(new NotedContent(loading, string.Empty), needed);

            var files = new HashSet<string>(_folder.Files(), StringComparer.Ordinal);
            foreach (string file in files)
            {
                string name = UnfinishedFile.FinishedNameOf(file);
                bool isOurs = AssetBundleLayout.IsCatalog(name) || (areBundlesKnown && IsBundle(name));
                // An unfinished file may be written just now. It is a leftover when the whole one is here already, but a catalog
                // can be loaded once more.
                bool isLeftover = name != file && name != loading && files.Contains(name);
                if (isOurs && (isLeftover || !needed.Contains(name))) _folder.Delete(file);
            }
        }

        private bool TryAddBundles(NotedContent content, ISet<string> files)
        {
            if (!TryOpen(content, out Catalog catalog)) return false;
            foreach (CatalogBundle bundle in catalog.AllBundles)
                if (!_isInTheApp(bundle)) files.Add(AssetBundleLayout.NameOfDownload(bundle));
            return true;
        }

        private bool TryOpen(NotedContent content, out Catalog catalog)
        {
            catalog = null;
            if (!_folder.TryRead(content.Catalog, out byte[] bytes)) return false;
            bool isHashKnown = content.Hash.Length > 0; // not while it is loaded
            if (isHashKnown && !_hasher.Verify(bytes, content.Hash)) return false;
            try
            {
                catalog = _decode(bytes);
                return true;
            }
            catch (ContentDeliveryException)
            {
                return false; // damaged, whatever the decoder says about it
            }
        }

        /// <summary>
        /// Whether <see cref="KeepOnly"/> takes a file with this name for a catalog. With another name it would never be deleted,
        /// or while it is in use, as something unfinished.
        /// </summary>
        public static bool IsKnownAsCatalog(string file) => AssetBundleLayout.IsCatalog(file) && UnfinishedFile.FinishedNameOf(file) == file;

        // It is named by its hash.
        private static bool IsBundle(string name)
        {
            foreach (char letter in name)
                if (!Uri.IsHexDigit(letter)) return false;
            return name.Length >= ShortestHash;
        }
    }
}
