using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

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
        /// It has to be loaded: its catalog (<see cref="InstalledContent.Keep"/>), then
        /// <see cref="InstalledContent.MissingBundlesAsync"/>, then <see cref="InstalledContent.Ready"/>.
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
    /// Decides which content a start of the app takes. A content is a catalog and the bundles it names. One is inside of most
    /// apps: it is always there, always whole, and it works. Newer ones come from a server, and such a one can be broken, so that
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
    ///   <item>An app without content inside may have none of these. As long as nothing else can be taken, nothing is bad: the
    ///         content is taken again after its files were compared, and loaded again when one is missing. Often a child has only
    ///         closed the app at its loading page, and it would open nothing until the owner publishes again.</item>
    ///   <item>When the owner goes back to an earlier content on the server, the devices go back too.</item>
    ///   <item>After an update of the app the content inside of it wins, and all others are forgotten.</item>
    ///   <item>A pack (<see cref="CatalogPack"/>) comes when somebody asks for it, and a content is complete without the others. No
    ///         start waits for a pack that this device does not have. But newer content is only ready with those that it has: an
    ///         update takes nothing away. What was asked for once is remembered, also when the app is updated, until somebody gives the
    ///         pack up. Then its files are deleted, and it only comes when somebody asks again.</item>
    /// </list>
    /// What a device knows about its contents stands in a note among the downloads (<see cref="ContentNote"/>). It is written
    /// before a content on trial is touched, so an app that ends at any moment does not try the same one for ever. A start
    /// without news does not write it: with a content that has worked, an empty file lies beside it until the word comes, and
    /// with the content of the app nothing is written at all. Only the first start of another version of the app writes a new one.
    /// <para>
    /// A start: <see cref="OpenAsync"/>. When the server has named a catalog, <see cref="Judge"/>, and if it says so the download:
    /// <see cref="Keep"/> for the catalog, then <see cref="MissingBundlesAsync"/>, then <see cref="Ready"/>, and when that says no, all
    /// three once more; <see cref="ContentUpdate"/> does all of that. <see cref="Begin"/> before anything of the content is
    /// opened; what the server says after that is for the next start. When the first screen stands <see cref="Works"/> and
    /// <see cref="Sweep"/>, otherwise <see cref="LookForDamageAsync"/> and <see cref="Fails"/>, and the session goes on with the
    /// content of the app. <see cref="GoesToBackground"/> and <see cref="ComesToFront"/> whenever that happens.
    /// </para>
    /// Not made for several threads: the calls have to come one after another. Nothing here asks the network.
    /// </summary>
    public sealed class InstalledContent
    {
        // Each start that has taken a content and has not said that it works raises the doubt about it, up to this. When the
        // content has worked before, something else is to blame more often.
        private const int IsBadAt = 8;
        private const int StartOnTrial = 4;
        private const int StartOfGood = 2;

        private readonly DownloadedFiles _files;
        private readonly NoteFile _file;
        private readonly ContentNote _note;
        private readonly Catalog _inside; // null without content inside
        private readonly AskedPacks _asked;
        private readonly HashSet<string> _toDelete = new HashSet<string>(StringComparer.Ordinal); // files of packs given up, still in use
        private readonly string _versionInNames; // of the app, as the names of its catalogs spell it
        private NotedContent _chosen;            // none is the content of the app
        private NotedContent _inUse;             // since the beginning. With Fails nothing is chosen any more, and it can be in use still
        private NotedContent _loading;           // in this session. Its hash is there as soon as its catalog is
        private int _doubtBefore;                // about the content in use, before this start
        private bool _isInBackground;
        private bool _hasBegun;
        private bool _hasWorked;
        private bool _couldNotCount;             // there was no room for the note, so what stands first in the line was not taken

        internal InstalledContent(
            IDownloadsFolder folder, string appVersion, string catalogInTheApp, DownloadedFiles files, Catalog inside = null)
        {
            _files = files;
            _inside = inside;
            _asked = new AskedPacks(folder);
            _file = new NoteFile(folder);
            _note = _file.Read(appVersion, catalogInTheApp);
            IsFirstStartOfThisVersion = _file.IsOfAnotherVersion;
            DeleteGivenUp(); // the app may have ended in the middle of that, or something of it was in use
            _versionInNames = CatalogNameVersion.SpellAppVersion(appVersion);

            // The last start has taken the good content and has not said how it was. When there is a doubt about it in the note,
            // it stands for that same start: with one the marker is not made.
            if (_file.IsMarked && !_note.Good.IsNone && _note.DoubtOf(_note.Good.Catalog) == 0)
                _note.SetDoubt(_note.Good.Catalog, StartOfGood);

            foreach (NotedContent content in new[] { _note.Good, _note.Trial, _note.Next })
                if (_note.DoubtOf(content.Catalog) > 0) _files.DeleteDamaged(content);
            CallBadWhatIsGivenUp(); // after that, because only now it is certain what else can be taken
            Choose();
        }

        // Also those that have no place in the line: a trial that only made room for the next content could come back with its two
        // starts.
        private void CallBadWhatIsGivenUp()
        {
            foreach (string catalog in _note.WithDoubt(IsBadAt))
                if (IsAnotherLeft(catalog)) _note.CallBad(catalog);
        }

        // Can this device do without that content? For one that has never worked itself it cannot.
        private bool IsAnotherLeft(string catalog) =>
            HasContentInside || (catalog != _note.Good.Catalog && _files.IsComplete(_note.Good));

        private bool HasContentInside => _note.CatalogInTheApp.Length > 0;

        /// <summary>
        /// Reads what this device knows about its contents, and chooses one. After a start without the good word this compares
        /// all bundles of that content. For 100 MB that takes half a second on a Mac with SHA-256, so it is done beside the
        /// thread of the caller.
        /// </summary>
        /// <param name="places">What lies inside of the app, and where its downloads lie. That folder may not be there yet.</param>
        /// <param name="appVersion">The version of the app. Its catalogs carry it in their names.</param>
        /// <param name="catalogInTheApp">The file name of the catalog inside of the app; null when it has no content inside.</param>
        /// <param name="decode">
        /// Opens the bytes of a catalog file, see <see cref="CatalogCodec"/>. Throws a <see cref="ContentDeliveryException"/>
        /// when they are damaged. Any other error is a mistake in it and is not caught here. It is called on another thread too.
        /// </param>
        /// <param name="hasher">MUST match the hasher the contents are built with: a bundle is named by its hash.</param>
        public static async Task<InstalledContent> OpenAsync(
            BundlePlaces places, string appVersion, string catalogInTheApp, Func<byte[], Catalog> decode, IContentHasher hasher,
            CancellationToken cancellationToken = default)
        {
            InstalledContent opened = null;
            await BesideCaller.RunAsync(() => opened = Open(places, appVersion, catalogInTheApp, decode, hasher), cancellationToken);
            return opened;
        }

        internal static InstalledContent Open(
            BundlePlaces places, string appVersion, string catalogInTheApp, Func<byte[], Catalog> decode, IContentHasher hasher)
        {
            if (places == null) throw new ArgumentNullException(nameof(places));
            var downloads = new DownloadsFolder(places.DownloadsFolder);
            return new InstalledContent(
                downloads, appVersion ?? throw new ArgumentNullException(nameof(appVersion)), catalogInTheApp ?? string.Empty,
                new DownloadedFiles(
                    downloads, places.IsInTheApp,
                    decode ?? throw new ArgumentNullException(nameof(decode)),
                    hasher ?? throw new ArgumentNullException(nameof(hasher))),
                places.CatalogOfTheApp);
        }

        /// <summary>
        /// The content that this session takes or has taken, by the file name of its catalog. It can change until
        /// <see cref="Begin"/>, and with <see cref="Fails"/>.
        /// <para>
        /// Null when there is none at all, in an app without content inside. Such an app has to be ready for that in every start:
        /// nothing was loaded yet, or a file was damaged or is gone. After <see cref="Fails"/> it has none either.
        /// </para>
        /// </summary>
        public string Chosen => !_chosen.IsNone ? _chosen.Catalog : HasContentInside ? _note.CatalogInTheApp : null;

        /// <summary>
        /// What stands in the catalog of <see cref="Chosen"/>, when that is a download. Null when it is the content of the app:
        /// whoever has named it to <see cref="OpenAsync"/> has it.
        /// </summary>
        public Catalog ChosenDownload { get; private set; }

        /// <summary>Whether <see cref="Chosen"/> lies inside of the app. All others lie among the downloads.</summary>
        public bool IsContentOfTheApp => _chosen.IsNone;

        /// <summary>
        /// Another version of the app has written what this device knows about its contents, so all that lies among the downloads
        /// is from before this version. It is only so until the note is written anew, in <see cref="Begin"/>.
        /// </summary>
        public bool IsFirstStartOfThisVersion { get; }

        /// <summary>
        /// The chosen content still has to show that it works. That is new content, and also a good one after a start that has not
        /// said so.
        /// </summary>
        public bool IsOnTrial =>
            !_chosen.IsNone && (_chosen.Catalog == _note.Trial.Catalog || _note.DoubtOf(_chosen.Catalog) > 0);

        private Catalog ChosenCatalog => _chosen.IsNone ? _inside : ChosenDownload;

        /// <summary>
        /// Whether all of the pack is here, for the content that is <see cref="Chosen"/>. True also for a name that this content
        /// does not know: nothing of it is missing then. False when there is no content.
        /// </summary>
        public bool HasPack(string pack) =>
            ChosenCatalog is Catalog catalog && (!catalog.TryGetPack(pack, out _) || IsWhole(catalog, pack));

        // Of a pack that was given up a file can still lie there because it is in use. It is not here any more all the same.
        private bool IsWhole(Catalog catalog, string pack) =>
            catalog.GetPackClosure(pack).All(IsGivenUp(pack) ? _files.IsInTheApp : (Func<CatalogBundle, bool>)_files.IsHere);

        /// <summary>
        /// Somebody has given the pack up, and nobody has asked for it since. Not one that this version of the app has inside: it is
        /// here again, and newer content has to bring it.
        /// </summary>
        public bool IsGivenUp(string pack) => _asked.GivenUp.Contains(pack) && !IsBuiltIn(pack);

        private bool IsBuiltIn(string pack) => _inside != null && _inside.TryGetPack(pack, out _) && IsInTheApp(_inside, pack);

        /// <summary>
        /// Whether <see cref="GiveUpPack"/> would make room: the pack is a download. Not one that the app has inside, also when newer
        /// content brings it in another form: an app would be without something that it was built with.
        /// </summary>
        public bool CanGiveUpPack(string pack) =>
            KnowsPack(pack) && !IsInTheApp(ChosenCatalog, pack) && !IsBuiltIn(pack);

        private bool IsInTheApp(Catalog catalog, string pack) => catalog.GetPackClosure(pack).All(_files.IsInTheApp);

        /// <summary>
        /// Says whether a file among the downloads is in use just now. Such a one is not deleted with its pack until
        /// <see cref="FilesWereClosed"/>, or until the next start. Without a word nothing is.
        /// </summary>
        public Func<string, bool> IsInUse { get; set; } = _ => false;

        /// <summary>
        /// This device does not want the pack any more, and its files are deleted, in each content that is noted: an earlier one is kept
        /// for going back, and it has the pack in its own form. What something else needs stays. No content is less complete by
        /// that. It is noted first, so the next start goes on when the app ends in the middle.
        /// </summary>
        /// <returns>False when nothing was given up, see <see cref="CanGiveUpPack"/>.</returns>
        public bool GiveUpPack(string pack)
        {
            if (!CanGiveUpPack(pack)) return false;
            _asked.GiveUp(pack);
            DeleteGivenUp();
            return true;
        }

        /// <summary>Something that was in use is not any more, so what waited for that can be deleted.</summary>
        public void FilesWereClosed()
        {
            if (_toDelete.Any(file => !IsInUse(file))) DeleteGivenUp();
        }

        // Also what is just loaded: a part of it can have come for the pack before that was given up. A catalog that cannot be read is
        // passed over. Its content needs a new catalog first, and then everything that is missing is loaded.
        private void DeleteGivenUp()
        {
            _toDelete.Clear();
            if (_asked.GivenUp.Count == 0) return;
            var catalogs = _files.CatalogsOf(new[] { _inUse, _note.Good, _note.Trial, _note.Next, _loading });
            if (_inside != null) catalogs.Add(_inside);

            var needed = new HashSet<string>(StringComparer.Ordinal);
            foreach (Catalog catalog in catalogs)
            {
                var kept = catalog.AllPacks.Select(pack => pack.Name)
                    .Where(pack => !IsGivenUp(pack) && (_asked.Names.Contains(pack) || IsWhole(catalog, pack)));
                needed.UnionWith(catalog.BundlesWith(kept).Select(AssetBundleLayout.NameOfDownload));
                foreach (string pack in _asked.GivenUp.Where(IsGivenUp))
                    if (catalog.TryGetPack(pack, out _)) _toDelete.UnionWith(catalog.GetPackClosure(pack).Select(AssetBundleLayout.NameOfDownload));
            }
            _toDelete.ExceptWith(needed);
            _toDelete.IntersectWith(_files.DownloadsHere(_loading));
            foreach (string file in _toDelete.Where(file => !IsInUse(file)).ToList())
            {
                _files.Delete(file);
                _toDelete.Remove(file);
                _asked.Write(); // on a full device there is room for it only now, and the app can end before the next file
            }
        }

        /// <summary>
        /// Whether the content that is <see cref="Chosen"/> has a pack of this name, here or not. False when there is no content.
        /// </summary>
        public bool KnowsPack(string pack) => ChosenCatalog is Catalog catalog && catalog.TryGetPack(pack, out _);

        /// <summary>The packs that somebody has asked for and that are not here, in the order in which they were asked for.</summary>
        public IReadOnlyList<string> PacksToLoad => _asked.Names.Where(pack => !HasPack(pack)).ToList();

        /// <summary>
        /// From now on the pack belongs to this device. When it cannot be noted, because the device is full, that counts for this
        /// session only.
        /// </summary>
        /// <returns>
        /// The bundles that have to be loaded for it. A file that is cut off is deleted, see <see cref="MissingBundlesAsync"/>.
        /// </returns>
        public IReadOnlyList<CatalogBundle> AskForPack(string pack)
        {
            _asked.Add(pack);
            return ChosenCatalog is Catalog catalog && catalog.TryGetPack(pack, out _)
                ? _files.DeleteBrokenAndListMissing(catalog.GetPackClosure(pack), compareBytes: false)
                : Array.Empty<CatalogBundle>();
        }

        /// <summary>Tries once more to note which packs are wanted, if that did not work before.</summary>
        public void NoteAskedPacks() => _asked.Write();

        /// <summary>How many bytes of the pack are downloads, whether they are here or not. 0 for a name that this content does not know.</summary>
        public long SizeOfPack(string pack) =>
            ChosenCatalog is Catalog catalog && catalog.TryGetPack(pack, out CatalogPack found)
                ? catalog.AllBundles.Where(bundle => found.Bundles.Contains(bundle.Name) && !_files.IsInTheApp(bundle)).Sum(bundle => bundle.SizeBytes)
                : 0;

        // An update must not take them away.
        private IReadOnlyList<string> PacksHere() =>
            ChosenCatalog is Catalog catalog
                ? catalog.AllPacks.Select(pack => pack.Name).Where(HasPack).ToList()
                : Array.Empty<string>();

        // A content that waits also needs the packs that are here for the chosen one: one of them can have come after Ready.
        private bool IsHere(NotedContent content) =>
            content.Catalog == _note.Next.Catalog ? _files.IsComplete(content, PacksHere()) : _files.IsComplete(content);

        // The newest one that is complete. An incomplete one is not chosen but keeps its place: often only one file is missing,
        // and the server may still name it. The one that waits comes last, because it is measured by the one it follows.
        private void Choose()
        {
            if (!TryChoose(_note.Trial) && !TryChoose(_note.Good)) ChooseTheApp();
            if (!IsHere(_note.Next) || !TryChoose(_note.Next)) return;
            _note.Trial = _note.Next;
            _note.Next = default;
        }

        private bool TryChoose(NotedContent content)
        {
            if (!_files.TryOpenComplete(content, out Catalog catalog)) return false;
            _chosen = content;
            ChosenDownload = catalog;
            return true;
        }

        private void ChooseTheApp()
        {
            _chosen = default;
            ChosenDownload = null;
        }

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
            if (!isInTheApp && _note.IsBad(catalog) && IsAnotherLeft(catalog)) return ContentVerdict.KnownAsBad;
            if (!isInTheApp && IsForAnotherApp(named)) return ContentVerdict.ForAnotherApp;

            // A content that is older than the app stands for the one inside: nobody has published since the app was built, or the
            // owner has gone back to that time.
            bool isOlder = named.IsOlderThan(CatalogNameVersion.Parse(_note.CatalogInTheApp));
            bool hasGoneBack = isInTheApp || isOlder ? ForgetAll() : ForgetWhatCameAfter(catalog, named);

            bool isHere = isInTheApp || isOlder || IsHere(_note.Find(catalog));
            if (isHere) _loading = default;
            else if (!IsToLoad(catalog)) _loading = new NotedContent(catalog, string.Empty); // otherwise its catalog may be here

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

        private bool IsToLoad(string catalog) => !_loading.IsNone && catalog == _loading.Catalog;

        /// <summary>
        /// Lays the catalog that has to be loaded among the downloads. It comes before its bundles: <see cref="Sweep"/> reads
        /// there which of them it must not delete.
        /// </summary>
        /// <param name="catalog">The name that <see cref="Judge"/> wants to have loaded.</param>
        /// <param name="file">
        /// The bytes as they came from the server. Whoever has loaded them has checked them, see
        /// <see cref="CatalogCodec.DecodeChecked"/>. Every later start sees whether the file has still the same ones.
        /// </param>
        /// <returns>
        /// Whether it lies there. False when the device is full or the folder must not be written, and when it is not the one to
        /// load any more: the server can name something else while it comes.
        /// </returns>
        public bool Keep(string catalog, byte[] file)
        {
            if (!IsToLoad(catalog) || !_files.TryWrite(catalog, file, out string hash)) return false;
            _loading = new NotedContent(catalog, hash);
            return true;
        }

        /// <summary>
        /// The bundles that have to be loaded before a content is complete: they lie neither in the app nor among the downloads.
        /// Those of a pack are only named when this device has the pack in the chosen content.
        /// A file that is cut off is deleted here, because <see cref="BundleProvisioner"/> trusts a file by its name and would
        /// never fetch it again. When the device does not delete it, it is named each time, and <see cref="Ready"/> says no.
        /// Nothing has to be loaded for a content that is not the one to load any more.
        /// <para>
        /// When the content was taken before and did not work, all its files are compared. That takes as long as in
        /// <see cref="OpenAsync"/>, so it is done beside the thread of the caller. Other calls may come in the meantime.
        /// </para>
        /// </summary>
        /// <param name="catalog">The name that <see cref="Judge"/> wants to have loaded. First its file, see <see cref="Keep"/>.</param>
        /// <param name="opened">
        /// What stands in it. Whoever has loaded it has checked it: the file name of a bundle must be no path, because this can
        /// delete that file.
        /// </param>
        /// <exception cref="OperationCanceledException">The caller has cancelled.</exception>
        public async Task<IReadOnlyList<CatalogBundle>> MissingBundlesAsync(
            string catalog, Catalog opened, CancellationToken cancellationToken = default)
        {
            if (opened == null) throw new ArgumentNullException(nameof(opened));
            if (!IsToLoad(catalog)) return Array.Empty<CatalogBundle>();
            if (_loading.Hash.Length == 0) throw new InvalidOperationException("First the file '" + catalog + "' has to lie among the downloads.");

            bool wasTaken = _note.DoubtOf(catalog) > 0 || _note.IsBad(catalog); // and did not work. Perhaps a file is to blame
            IReadOnlyList<CatalogBundle> needed = opened.BundlesWith(PacksHere());
            IReadOnlyList<CatalogBundle> missing = Array.Empty<CatalogBundle>();
            await BesideCaller.RunAsync(() => missing = _files.DeleteBrokenAndListMissing(needed, compareBytes: wasTaken), cancellationToken);
            if (!_hasBegun) Choose(); // the chosen one can have needed a file that was damaged
            return missing;
        }

        /// <summary>
        /// The content that had to be loaded is here. Before <see cref="Begin"/> it is chosen at once, later it waits for the
        /// next start.
        /// </summary>
        /// <returns>
        /// Whether that is true. False when a file of it is missing or damaged: one that was here when the download began can be
        /// deleted since, and a pack can have come. <see cref="MissingBundlesAsync"/> names it then. False also when it is not the one to load any more, and
        /// when its catalog was not kept since the server has named it. Nothing is noted then, so a content that waits keeps its
        /// place.
        /// </returns>
        public bool Ready(string catalog)
        {
            if (!IsToLoad(catalog) || _loading.Hash.Length == 0 || !_files.IsComplete(_loading, PacksHere())) return false;

            // It has a place in the note already when only a file of it was missing, and keeps that: a good content that has got a
            // lost bundle back is still the last one that has worked.
            _note.Add(_loading);
            _loading = default;
            DeleteGivenUp();
            if (!_hasBegun) Choose();
            _file.TryWrite(_note);
            return true;
        }

        /// <summary>
        /// This session takes the chosen content now, before anything of it is opened. Returns <see cref="Chosen"/>: when the note
        /// cannot be written, no content on trial is taken but the next one in the line, if there is one.
        /// </summary>
        public string Begin()
        {
            if (_hasBegun) throw new InvalidOperationException("This session has begun already, with '" + Chosen + "'.");
            _hasBegun = true;

            // First the count, then the content. Without the note nobody would count, and a content that ends the app would be
            // taken for ever.
            while (!TryCountStart())
            {
                _couldNotCount = true;
                if (_chosen.Catalog != _note.Trial.Catalog || !TryChoose(_note.Good)) ChooseTheApp();
            }
            WriteAll(); // what this start has found out. Without it the next one finds out the same.
            // When there is no room even for that, the content is taken all the same. It has worked.
            if (!_chosen.IsNone && !IsOnTrial) _file.Mark();
            _inUse = _chosen;
            return Chosen;
        }

        // Only when the note says already what the marker says, because that one goes.
        private void WriteAll()
        {
            if (_file.TryWrite(_note)) _file.Unmark();
        }

        // False when it has to be counted and that does not work. When nothing else is left it is taken for ever anyway, so then
        // the count does not matter.
        private bool TryCountStart()
        {
            _doubtBefore = _note.DoubtOf(_chosen.Catalog);
            if (!IsOnTrial) return true;
            CountStart();
            if (_file.TryWrite(_note) || !IsAnotherLeft(_chosen.Catalog)) return true;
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
            _note.SetDoubt(_chosen.Catalog, Math.Min(IsBadAt, _doubtBefore + (_isInBackground ? start / 2 : start)));
        }

        /// <summary>
        /// The app goes into the background and often does not come back from there. Until <see cref="ComesToFront"/> this start
        /// counts half. Both can be called at any time and more than once, but not while another call is still running. The note
        /// is written before this returns, because the app may stand still right after it. When nothing changes, nothing is
        /// written: some systems say at the beginning of an app that it comes to the front.
        /// </summary>
        public void GoesToBackground() => SetBackground(true);

        /// <summary>
        /// A session that begins now takes another content than this one: a newer one is whole here and waits, or the owner has gone
        /// back behind the one in use, or this session has the content of the app although an earlier download is good. That is so after
        /// a newer one did not work, and when a file was missing at the start and has come since. A content that has only lost a file is
        /// no reason, it gets that file again. Neither is one that this session could not take because the device is full: the next one
        /// could not take it either.
        /// </summary>
        public bool IsAnotherWaiting =>
            _hasBegun && (IsHere(_note.Next) || (_chosen.IsNone ? IsDownloadLeft : _note.Find(_chosen.Catalog).IsNone));

        private bool IsDownloadLeft => !_couldNotCount && (IsNotInUseAndHere(_note.Trial) || IsNotInUseAndHere(_note.Good));

        private bool IsNotInUseAndHere(NotedContent content) => content.Catalog != _inUse.Catalog && _files.IsComplete(content);

        /// <summary>The app is in front again, so this start counts as a whole one again.</summary>
        public void ComesToFront() => SetBackground(false);

        private void SetBackground(bool isInBackground)
        {
            if (isInBackground == _isInBackground) return;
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
                CallBadWhatIsGivenUp(); // until now there may have been nothing else to take
            }
            _file.TryWrite(_note);
            _file.Unmark();
        }

        /// <summary>
        /// Before the app gives up the content in use: is only a file on this device to blame? All of its files are compared with
        /// their hashes, and a damaged one is deleted when that is possible. That takes as long as in <see cref="OpenAsync"/>, so
        /// it is done beside the thread of the caller. Other calls may come in the meantime.
        /// </summary>
        /// <returns>Whether a file was damaged or is gone, for <see cref="Fails"/>.</returns>
        public async Task<bool> LookForDamageAsync()
        {
            RequireBegun();
            NotedContent content = _chosen;
            if (content.IsNone) return false; // nothing inside of the app is ever compared or deleted
            bool isDamaged = false;
            await BesideCaller.RunAsync(() => isDamaged = _files.DeleteDamaged(content), CancellationToken.None);
            return isDamaged;
        }

        /// <summary>
        /// The app says that the content does not work. The session goes on with the content of the app, and an app without one
        /// with what it has: <see cref="Sweep"/> leaves that alone. False when the content of the app was in use already: then
        /// nothing has changed.
        /// </summary>
        /// <param name="fileWasDamaged">
        /// Only a file on this device is to blame, see <see cref="LookForDamageAsync"/>. The content may be loaded again. But this
        /// start counts, also for a content that had worked before: a device that damages its files again and again must not try
        /// it for ever, as long as it has something else.
        /// </param>
        public bool Fails(bool fileWasDamaged)
        {
            RequireBegun();
            if (_chosen.IsNone) return false;

            string catalog = _chosen.Catalog;
            CountStart(); // for one that has worked before only the marker has done it yet
            bool isToBlame = !fileWasDamaged || _note.DoubtOf(catalog) >= IsBadAt;
            if (isToBlame && IsAnotherLeft(catalog))
            {
                _note.CallBad(catalog);
                if (IsToLoad(catalog)) _loading = default; // the owner had taken it back and named it again in this session
            }
            ChooseTheApp();
            if (HasContentInside) _inUse = default;
            _hasWorked = false;
            WriteAll();
            return true;
        }

        /// <summary>
        /// Deletes what nobody needs any more: catalogs, bundles and unfinished files. The good content stays, the one on trial,
        /// the one that waits, the one in use and the one that this session loads, each with its catalog and all its bundles, and
        /// what the content of the app names without having it inside.
        /// Only after <see cref="Works"/>: until then an earlier content can be the last way out. What an earlier session has
        /// loaded in part goes too, unless the server has named it again. So this is best called when the server has answered, or when
        /// no earlier session of this version can have loaded anything (<see cref="IsFirstStartOfThisVersion"/>).
        /// </summary>
        public void Sweep()
        {
            if (!_hasWorked) throw new InvalidOperationException("Nothing is deleted before the app has said that the content works.");

            // When the device was full, the note on the disk is an older one, and the next start goes by that one.
            ContentNote onDisk = _file.Read(_note.AppVersion, _note.CatalogInTheApp);
            _files.KeepOnly(
                new[] { _inUse, _note.Good, _note.Trial, _note.Next, onDisk.Good, onDisk.Trial, onDisk.Next }, _loading, _inside);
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

        private static readonly string[] s_noPacks = Array.Empty<string>();

        public bool IsComplete(NotedContent content) => IsComplete(content, s_noPacks);

        public bool IsComplete(NotedContent content, IEnumerable<string> packs) => TryOpenWith(content, packs, out _);

        /// <summary>
        /// The catalog lies in the folder with the right bytes, and every bundle it needs without any pack lies in the app or in
        /// the folder with the right size. The bytes of a bundle are only read when its size is another one, or when it was damaged
        /// and could not be deleted. For all of them that would take too long in every start.
        /// </summary>
        public bool TryOpenComplete(NotedContent content, out Catalog catalog) => TryOpenWith(content, s_noPacks, out catalog);

        private bool TryOpenWith(NotedContent content, IEnumerable<string> packs, out Catalog catalog)
        {
            catalog = null;
            return !content.IsNone && TryOpen(content, out catalog) && catalog.BundlesWith(packs).All(IsHere);
        }

        /// <summary>
        /// Lays a file there, whole or not at all. False when the device is full or the folder must not be written.
        /// </summary>
        public bool TryWrite(string file, byte[] bytes, out string hash)
        {
            hash = _hasher.Compute(bytes);
            if (_folder.TryWriteUnfinished(file, bytes) && _folder.TryFinish(file)) return true;
            _folder.Delete(UnfinishedFile.NameOf(file)); // it takes room
            return false;
        }

        /// <summary>
        /// A disk changes bytes and not the size, so <see cref="IsComplete"/> does not see that. Returns whether a file was
        /// damaged or is gone. A damaged catalog stays: nobody opens it, and the next download writes over it. A pack that is not
        /// here is no damage.
        /// </summary>
        public bool DeleteDamaged(NotedContent content)
        {
            if (!TryOpen(content, out Catalog catalog)) return true;
            var needed = new HashSet<CatalogBundle>(catalog.BundlesWith(s_noPacks));
            var toCompare = catalog.AllBundles.Where(bundle => needed.Contains(bundle) || LiesThere(bundle));
            return DeleteBrokenAndListMissing(toCompare, compareBytes: true).Count > 0;
        }

        public bool IsInTheApp(CatalogBundle bundle) => _isInTheApp(bundle);

        /// <summary>What stands in the catalogs of these contents, as far as they lie here and can be read.</summary>
        public List<Catalog> CatalogsOf(IEnumerable<NotedContent> contents)
        {
            var catalogs = new List<Catalog>();
            foreach (NotedContent content in contents.Distinct())
                if (!content.IsNone && TryOpen(content, out Catalog catalog)) catalogs.Add(catalog);
            return catalogs;
        }

        /// <summary>
        /// The names of the downloads of which something lies here, the whole file or an unfinished one. Of what is loaded just now
        /// only the whole ones: the other ones may be written in this moment.
        /// </summary>
        /// <param name="loading">None when nothing is.</param>
        public ISet<string> DownloadsHere(NotedContent loading)
        {
            IReadOnlyList<string> files = _folder.Files();
            var names = new HashSet<string>(files.Select(UnfinishedFile.FinishedNameOf), StringComparer.Ordinal);
            if (!loading.IsNone && TryOpen(loading, out Catalog catalog))
                names.ExceptWith(catalog.AllBundles.Select(AssetBundleLayout.NameOfDownload).Except(files));
            return names;
        }

        /// <summary>Deletes a download, also what is unfinished of it.</summary>
        public void Delete(string name)
        {
            foreach (string file in _folder.Files().Where(file => UnfinishedFile.FinishedNameOf(file) == name).ToList()) _folder.Delete(file);
        }

        private bool LiesThere(CatalogBundle bundle) => _folder.TryGetSize(AssetBundleLayout.NameOfDownload(bundle), out _);

        public IReadOnlyList<CatalogBundle> DeleteBrokenAndListMissing(IEnumerable<CatalogBundle> bundles, bool compareBytes)
        {
            var missing = new List<CatalogBundle>();
            foreach (CatalogBundle bundle in bundles)
            {
                string file = AssetBundleLayout.NameOfDownload(bundle);
                if (IsHere(bundle) && (!compareBytes || _isInTheApp(bundle) || HasRightBytes(file))) continue;
                _folder.Delete(file); // when it lies there and is damaged
                if (_folder.TryGetSize(file, out _)) _stuck[file] = true;
                missing.Add(bundle);
            }
            return missing;
        }

        /// <summary>Whether the bundle lies in the app or, with the right size, among the downloads.</summary>
        public bool IsHere(CatalogBundle bundle)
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
        /// <param name="loading">What is loaded just now, none when nothing is.</param>
        /// <param name="inside">The catalog inside of the app: its packs can lie among the downloads. Null when there is none.</param>
        public void KeepOnly(IEnumerable<NotedContent> contents, NotedContent loading, Catalog inside)
        {
            var needed = new HashSet<string>(StringComparer.Ordinal);
            // When a catalog cannot be read, nobody knows which bundles it needs. Then all of them stay.
            bool areBundlesKnown = true;
            foreach (NotedContent content in contents)
                if (!content.IsNone && needed.Add(content.Catalog)) areBundlesKnown &= TryAddBundles(content, needed);
            // Not so for this one: until its catalog is here, no bundle was loaded for it.
            if (!loading.IsNone && needed.Add(loading.Catalog)) TryAddBundles(loading, needed);
            if (inside != null) AddBundles(inside, needed);

            var files = new HashSet<string>(_folder.Files(), StringComparer.Ordinal);
            foreach (string file in files)
            {
                string name = UnfinishedFile.FinishedNameOf(file);
                bool isOurs = AssetBundleLayout.IsCatalog(name) || (areBundlesKnown && IsBundle(name));
                // An unfinished file may be written just now. It is a leftover when the whole one is here already, but a catalog
                // can be loaded once more.
                bool isLeftover = name != file && name != loading.Catalog && files.Contains(name);
                if (isOurs && (isLeftover || !needed.Contains(name))) _folder.Delete(file);
            }
        }

        private bool TryAddBundles(NotedContent content, ISet<string> files)
        {
            if (!TryOpen(content, out Catalog catalog)) return false;
            AddBundles(catalog, files);
            return true;
        }

        private void AddBundles(Catalog catalog, ISet<string> files)
        {
            foreach (CatalogBundle bundle in catalog.AllBundles)
                if (!_isInTheApp(bundle)) files.Add(AssetBundleLayout.NameOfDownload(bundle));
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
