using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PFound.ContentDelivery.Core
{
    /// <summary>How the device reaches the network just now.</summary>
    public enum DeviceConnection
    {
        None = 0,
        MobileData, // every byte can cost money
        WiFi,       // or a cable
    }

    /// <summary>What has come of an update, see <see cref="ContentUpdate"/>.</summary>
    public enum UpdateResult
    {
        /// <summary>There is no server to ask.</summary>
        NotAsked = 0,

        /// <summary>The device has the content that the server names.</summary>
        NothingNew,

        /// <summary>The content that the server names has come, all of it.</summary>
        Loaded,

        /// <summary>It is not here yet. The loading goes on while the app runs, and a later start takes it.</summary>
        NotInTime,

        /// <summary>The server has named no content in time. Also when nobody has published any for this version of the app.</summary>
        NoAnswer,

        /// <summary>The device has no connection.</summary>
        NoConnection,

        /// <summary>The device is on mobile data, and that may not be used.</summary>
        MobileData,

        /// <summary>The content of the app is newer, so that one is taken.</summary>
        TooOld,

        /// <summary>It has not worked on this device. It is not loaded again.</summary>
        KnownAsBad,

        /// <summary>It is made for another version of the app or for another platform, or it is no content.</summary>
        Refused,

        /// <summary>The device has no room for it.</summary>
        NoRoom,

        /// <summary>Something went wrong on the way. The next start tries again, and what has come by now stays.</summary>
        Failed,
    }

    /// <summary>What has come of an update, for the log and the statistics of the app.</summary>
    public readonly struct UpdateOutcome
    {
        public readonly UpdateResult Result;

        /// <summary>One sentence that names the content and the reason.</summary>
        public readonly string Message;

        /// <summary>So much of the content has arrived, its catalog and its bundles.</summary>
        public readonly long Bytes;

        public UpdateOutcome(UpdateResult result, string message, long bytes)
        {
            Result = result;
            Message = message;
            Bytes = bytes;
        }

        /// <summary>One line for a log.</summary>
        public override string ToString() => Result + " (" + Bytes + " bytes): " + Message;
    }

    /// <summary>What a <see cref="ContentUpdate"/> has to know about the server, the app and the device.</summary>
    public sealed class ContentUpdateOptions
    {
        public static readonly TimeSpan DefaultAnswerLimit = TimeSpan.FromSeconds(5);
        public static readonly TimeSpan DefaultTotalLimit = TimeSpan.FromSeconds(15);

        /// <summary>The address of the server, without the folder of the platform. Empty = there is none.</summary>
        public string Origin;

        /// <summary>The folder of the platform on the server, and what the catalogs for it say.</summary>
        public string PlatformFolder;

        /// <summary>The apps of each version have a pointer of their own.</summary>
        public string AppVersion;

        public IDownloadTransport Transport;

        /// <summary>MUST match the hasher the contents are built with.</summary>
        public IContentHasher Hasher;

        /// <summary>Parses a catalog in JSON form, see <see cref="CatalogCodec"/>.</summary>
        public Func<byte[], Catalog> JsonParser;

        /// <summary>Null = .NET is asked, which has no answer on a tablet.</summary>
        public IDiskSpace DiskSpace;

        /// <summary>Asked before every download, on the thread of the caller: a tablet leaves its Wi-Fi while content comes.</summary>
        public Func<DeviceConnection> Connection = () => DeviceConnection.WiFi;

        public bool MayUseMobileData;

        /// <summary>
        /// Hears of an error that the loading page of the app throws when it is told of the progress. Then that page is told
        /// nothing more, and the loading goes on. It must be given: this library has no log here, and nobody else would hear of it.
        /// </summary>
        public Action<Exception> PageHasFailed;

        /// <summary>So long the server may take to say which content is the newest.</summary>
        public TimeSpan AnswerLimit = DefaultAnswerLimit;

        /// <summary>So long the app waits in all, when it has something to open. Zero = not at all, everything comes quietly.</summary>
        public TimeSpan TotalLimit = DefaultTotalLimit;

        // A bundle for which nothing arrives for so long has failed.
        internal TimeSpan SilenceLimit = TimeSpan.FromSeconds(10);

        // The same for all of a catalog. That is a small file, and nobody watches its bytes.
        internal TimeSpan CatalogLimit = TimeSpan.FromSeconds(30);

        // Before the second attempt of a download. Every further one waits twice as long.
        internal TimeSpan RetryPause = TimeSpan.FromMilliseconds(200);
    }

    /// <summary>
    /// Brings the content that the server names, while an app starts. First comes one small file, the pointer of this version of
    /// the app. When <see cref="InstalledContent"/> wants what it names, the catalog comes and then the bundles that are missing.
    /// Whatever goes wrong on the way is not thrown but becomes the <see cref="UpdateOutcome"/>.
    /// <para>
    /// A child looks at a loading page meanwhile, so the time is limited. When it is over, the app goes on with what it has, and
    /// the rest comes quietly, one bundle after the other. Only an app that has nothing to open waits until the end.
    /// </para>
    /// <para>
    /// A pack that somebody asks for while the app runs comes by <see cref="LoadPackAsync"/>, beside all of that.
    /// </para>
    /// Everything happens on the thread of the caller, see <see cref="DownloadScheduler"/>, and all calls have to come from it.
    /// </summary>
    public sealed class ContentUpdate
    {
        private const int MaxRounds = 2;

        private static readonly IProgress<float> s_nobody = new Progress<float>(); // when nobody wants to know

        private static readonly Dictionary<ContentVerdict, (UpdateResult Result, string Why)> s_verdicts =
            new Dictionary<ContentVerdict, (UpdateResult, string)>
            {
                [ContentVerdict.NothingNew] = (UpdateResult.NothingNew, "and it is here."),
                [ContentVerdict.WentBack] = (UpdateResult.NothingNew, "so the owner has gone back to it, and it is here."),
                [ContentVerdict.OlderThanTheApp] = (UpdateResult.TooOld, "which is older than the content of the app."),
                [ContentVerdict.KnownAsBad] = (UpdateResult.KnownAsBad, "which has not worked on this device."),
                [ContentVerdict.ForAnotherApp] = (UpdateResult.Refused, "which is made for another version of the app."),
                [ContentVerdict.NoCatalog] = (UpdateResult.Refused, "which is not the name of a catalog."),
            };

        private readonly InstalledContent _installed;
        private readonly ContentUpdateOptions _options;
        private readonly RemoteContentConfig _server;
        private readonly BundleProvisioner _provisioner;

        // All of these belong to the loading that was begun last.
        private CancellationTokenSource _stop = new CancellationTokenSource();
        private DownloadScheduler _scheduler;
        private string _named = string.Empty; // the content, by the server. Empty until it answers
        private long _bytes;
        private float _told;
        private IProgress<float> _progress = s_nobody;

        private readonly CancellationTokenSource _stopPacks = new CancellationTokenSource();
        private readonly Dictionary<string, PackLoading> _packs = new Dictionary<string, PackLoading>(StringComparer.Ordinal);
        private Task _givenUp = Task.CompletedTask; // the ends of those that were given up on their way

        public ContentUpdate(InstalledContent installed, BundlePlaces places, ContentUpdateOptions options)
        {
            _installed = installed ?? throw new ArgumentNullException(nameof(installed));
            _options = options ?? throw new ArgumentNullException(nameof(options));
            if (options.PageHasFailed == null) throw new ArgumentException("Somebody has to hear of the errors of the page.", nameof(options));
            _server = new RemoteContentConfig(options.Origin, options.PlatformFolder, null);
            // One attempt at a time: the scheduler makes a pause before the next one, and asks whether it may still load.
            _provisioner = new BundleProvisioner(
                options.Transport, places, _server.ResolveContentUrl(), maxAttempts: 1, options.Hasher, options.DiskSpace);
        }

        /// <summary>
        /// The server has named a content. Without that nobody knows what an earlier session has loaded in part and what is still
        /// wanted of it, see <see cref="InstalledContent.Sweep"/>.
        /// </summary>
        public bool HasServerAnswered { get; private set; }

        /// <summary>
        /// The loading that was begun last, and what has come of it in the end. <see cref="RunAsync"/> does not always wait for
        /// that. It is never an error.
        /// </summary>
        public Task<UpdateOutcome> Loading { get; private set; } =
            Task.FromResult(new UpdateOutcome(UpdateResult.NotAsked, "Nobody has asked the server yet.", 0));

        /// <summary>
        /// Asks the server and loads what is missing. When this session has not begun yet (<see cref="InstalledContent.Begin"/>),
        /// it takes the new content, otherwise the next start does. A call while an earlier one still loads waits for that one.
        /// </summary>
        /// <param name="progress">
        /// From 0 to 1 over the bytes that have to come, never back. Nothing is told while only the server is asked, and nothing
        /// after the end of this call.
        /// </param>
        /// <param name="cancellationToken">
        /// Of this call. After its end it means nothing any more, also when the loading goes on: that one ends with
        /// <see cref="StopAsync"/>.
        /// </param>
        /// <exception cref="OperationCanceledException">Only when the caller has cancelled. Then the loading has stopped too.</exception>
        public async Task<UpdateOutcome> RunAsync(IProgress<float> progress = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _progress = progress ?? s_nobody;
            if (Loading.IsCompleted) BeginLoading();

            using (cancellationToken.Register(_stop.Cancel))
            using (var timer = new CancellationTokenSource())
            {
                await Task.WhenAny(Loading, TimedDownload.DelayAsync(_options.TotalLimit, timer.Token));
                timer.Cancel();
                // Without anything to open the app cannot go on, so it waits however long it takes.
                UpdateOutcome outcome = Loading.IsCompleted || _installed.Chosen == null ? await Loading : GoOnQuietly();
                _progress = s_nobody;
                cancellationToken.ThrowIfCancellationRequested();
                return outcome;
            }
        }

        /// <summary>Stops the loading, and that of packs for good. The task ends when nothing is running any more.</summary>
        public Task StopAsync()
        {
            _stop.Cancel();
            _stopPacks.Cancel();
            return Task.WhenAll(_packs.Values.Select(pack => pack.End).Append(Loading).Append(_givenUp));
        }

        /// <summary>
        /// Brings one pack of the content that this session has chosen. It belongs to this device from now on
        /// (<see cref="InstalledContent.PacksToLoad"/>), also when it does not come. The parts that have come stay, and the next
        /// call loads the rest. Several packs can come at the same time. Whatever goes wrong becomes the outcome, and the content
        /// is as good as before.
        /// </summary>
        /// <param name="progress">
        /// From 0 to 1 over the bytes of the whole pack, so it does not begin at 0 when parts are here. When the pack is on its
        /// way already this call waits for that, and only the last caller hears of the progress.
        /// </param>
        public Task<UpdateOutcome> LoadPackAsync(string pack, IProgress<float> progress = null)
        {
            if (string.IsNullOrEmpty(pack)) throw new ArgumentException("A pack has a name.", nameof(pack));
            bool isOnItsWay = _packs.TryGetValue(pack, out PackLoading loading) && !loading.End.IsCompleted;
            if (!isOnItsWay) loading = _packs[pack] = new PackLoading();
            loading.Progress = progress ?? s_nobody;
            if (!isOnItsWay)
            {
                loading.Stop = CancellationTokenSource.CreateLinkedTokenSource(_stopPacks.Token);
                loading.End = LoadPackAsync(pack, loading, loading.Stop.Token);
            }
            return loading.End;
        }

        /// <summary>
        /// The device does not want this pack any more: its files are deleted, see <see cref="InstalledContent.GiveUpPack"/>. When it is
        /// on its way that stops, and who waits for it hears <see cref="UpdateResult.Failed"/>. Can be asked for again at any time.
        /// </summary>
        /// <returns>False when nothing was given up, see <see cref="InstalledContent.CanGiveUpPack"/>.</returns>
        public async Task<bool> GiveUpPackAsync(string pack)
        {
            if (!_installed.GiveUpPack(pack)) return false;
            if (!_packs.TryGetValue(pack, out PackLoading loading) || loading.End.IsCompleted) return true;
            _packs.Remove(pack); // whoever asks from now on begins a new one
            loading.Stop.Cancel();
            _givenUp = Task.WhenAll(_givenUp, loading.End);
            await loading.End;
            // What has come in the last moment. When somebody has asked again meanwhile it stays.
            if (_installed.IsGivenUp(pack)) _installed.GiveUpPack(pack);
            return true;
        }

        private async Task<UpdateOutcome> LoadPackAsync(string pack, PackLoading loading, CancellationToken stop)
        {
            try
            {
                IReadOnlyList<CatalogBundle> missing = _installed.AskForPack(pack);
                if (missing.Count == 0) return PackOutcome(UpdateResult.NothingNew, "is here.");
                if (_server.IsOffline) return PackOutcome(UpdateResult.NotAsked, "is not here, and there is no server.");
                NotNowException obstacle = FindReasonToWait();
                if (obstacle != null) return PackOutcome(obstacle.Result, "is not here. " + obstacle.Message);

                loading.Expect(_installed.SizeOfPack(pack), missing.Sum(bundle => bundle.SizeBytes), _options.PageHasFailed);
                SchedulerResult result = await NewScheduler().ProvisionAsync(missing, loading, stop);
                if (result.Failed > 0)
                {
                    BundleFailure told = WorstOf(result.Failures);
                    return PackOutcome(ResultOf(told.Error), "is not here, " + result.Failed + " of " + missing.Count + " bundle(s) did not come. " + told);
                }
                _installed.NoteAskedPacks(); // before it came there may have been no room for that
                return _installed.HasPack(pack)
                    ? PackOutcome(UpdateResult.Loaded, "is here with " + missing.Count + " new bundle(s).")
                    : PackOutcome(UpdateResult.Failed, "is not here, its files do not stay or the content is another one by now.");
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return PackOutcome(UpdateResult.Failed, "is not here, the loading was stopped.");
            }
            catch (Exception e)
            {
                return PackOutcome(ResultOf(e), "could not be loaded: " + e.Message);
            }

            UpdateOutcome PackOutcome(UpdateResult result, string what) => new UpdateOutcome(result, "The pack '" + pack + "' " + what, loading.Bytes);
        }

        /// <summary>One pack on its way, and who wants to know how far it is.</summary>
        private sealed class PackLoading : IProgress<SchedulerProgress>
        {
            private long _all, _before;
            private float _told;
            private Action<Exception> _pageHasFailed;

            public Task<UpdateOutcome> End;
            public CancellationTokenSource Stop;
            public IProgress<float> Progress;
            public long Bytes;

            public void Expect(long all, long missing, Action<Exception> pageHasFailed)
            {
                _all = all;
                _before = Math.Max(0, all - missing);
                _pageHasFailed = pageHasFailed;
            }

            public void Report(SchedulerProgress progress)
            {
                Bytes = progress.BytesProvisioned;
                float fraction = _all > 0 ? Math.Min(1f, (float)((double)(_before + Bytes) / _all)) : progress.Fraction;
                if (fraction <= _told) return;
                _told = fraction;
                TellPage(ref Progress, fraction, _pageHasFailed);
            }
        }

        private void BeginLoading()
        {
            _stop = new CancellationTokenSource();
            _named = string.Empty;
            _bytes = 0;
            _told = 0;
            _scheduler = NewScheduler();
            Loading = LoadAsync(_stop.Token);
        }

        private DownloadScheduler NewScheduler() => new DownloadScheduler(_provisioner, new DownloadSchedulerOptions
        {
            RetryBackoff = _options.RetryPause,
            MaxIntegrityRetries = 2,
            IntegrityRetryBackoff = new TimeSpan(5 * _options.RetryPause.Ticks),
            StallTimeout = _options.SilenceLimit,
            FindObstacle = FindObstacle,
        });

        private UpdateOutcome GoOnQuietly()
        {
            _scheduler.SlowDown();
            string after = " after " + _options.TotalLimit.TotalSeconds + " seconds, the loading goes on.";
            return Outcome(UpdateResult.NotInTime, _named.Length == 0 ? "The server has not answered" + after : "'" + _named + "' is not here" + after);
        }

        // Often nobody waits for it any more, so nothing may be thrown.
        private async Task<UpdateOutcome> LoadAsync(CancellationToken stop)
        {
            try
            {
                return await AskAndLoadAsync(stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return Outcome(UpdateResult.Failed, "The loading was stopped.");
            }
            catch (Exception e)
            {
                return Outcome(ResultOf(e), "'" + _named + "' could not be loaded: " + e.Message);
            }
        }

        private async Task<UpdateOutcome> AskAndLoadAsync(CancellationToken stop)
        {
            if (_server.IsOffline) return Outcome(UpdateResult.NotAsked, "There is no server.");
            NotNowException obstacle = FindReasonToWait();
            if (obstacle != null) return Outcome(obstacle.Result, obstacle.Message);

            RemoteCatalogPointer pointer = await new RemoteCatalogPointerReader(_options.Transport, _options.AnswerLimit)
                .TryReadPointerAsync(_options.Origin, _options.PlatformFolder, _options.AppVersion, stop);
            if (!pointer.Resolved) return Outcome(UpdateResult.NoAnswer, "The server names no content: " + pointer.Error);
            HasServerAnswered = true;
            _named = pointer.CatalogFileName;

            ContentVerdict verdict = _installed.Judge(_named);
            if (verdict != ContentVerdict.Load)
                return Outcome(s_verdicts[verdict].Result, "The server names '" + _named + "', " + s_verdicts[verdict].Why);

            byte[] file = await _scheduler.RetryAsync(() => FetchCatalogAsync(stop), stop);
            Catalog catalog = CatalogCodec.DecodeChecked(file, _named, _options.Hasher, _options.JsonParser);
            bool isForAnother = !string.IsNullOrEmpty(catalog.Platform) && catalog.Platform != _options.PlatformFolder;
            if (isForAnother)
                return Outcome(UpdateResult.Refused, "'" + _named + "' is made for " + catalog.Platform + ", and this is " + _options.PlatformFolder + ".");

            _bytes = file.Length;
            int loaded = 0;
            // While a bundle comes, one that was here can go: it did not open, and what is damaged is deleted. So at the end all
            // of them are looked at once more.
            for (int round = 0; round < MaxRounds; round++)
            {
                if (!_installed.Keep(_named, file))
                    return Outcome(UpdateResult.NoRoom, "'" + _named + "' cannot be kept: the device is full, or its folder must not be written.");

                IReadOnlyList<CatalogBundle> missing = await _installed.MissingBundlesAsync(_named, catalog, stop);
                SchedulerResult result = await _scheduler.ProvisionAsync(missing, new Listener(this), stop);
                if (result.Failed > 0) return OutcomeOf(result.Failures, missing.Count);
                loaded += missing.Count;
                if (!_installed.Ready(_named)) continue;

                Tell(1);
                return Outcome(UpdateResult.Loaded, "'" + _named + "' is here with " + loaded + " new bundle(s), " +
                    (_installed.Chosen == _named ? "this session takes it." : "the next start takes it."));
            }
            return Outcome(UpdateResult.Failed, "'" + _named + "' is not here, its files do not stay.");
        }

        private Task<byte[]> FetchCatalogAsync(CancellationToken stop)
        {
            Exception obstacle = FindObstacle();
            if (obstacle != null) throw obstacle;
            return TimedDownload.GetBytesAsync(_options.Transport, _server.GetCatalogUrl(_named), _options.CatalogLimit, stop);
        }

        private UpdateOutcome OutcomeOf(BundleFailure[] failures, int missing)
        {
            BundleFailure told = WorstOf(failures);
            return Outcome(ResultOf(told.Error), "'" + _named + "' is not here, " + failures.Length + " of " + missing + " new bundle(s) did not come. " + told);
        }

        // Without room nothing else matters. Otherwise the first one has to do, most often all of them have one reason.
        private static BundleFailure WorstOf(BundleFailure[] failures) =>
            failures.OrderByDescending(failure => failure.Error is NotEnoughDiskCapacityException).First();

        private UpdateOutcome Outcome(UpdateResult result, string message) => new UpdateOutcome(result, message, _bytes);

        private static UpdateResult ResultOf(Exception error) =>
            error is NotNowException obstacle ? obstacle.Result :
            error is NotEnoughDiskCapacityException ? UpdateResult.NoRoom : UpdateResult.Failed;

        /// <summary>The device must not load anything just now.</summary>
        private sealed class NotNowException : ContentDeliveryException
        {
            public readonly UpdateResult Result;

            public NotNowException(UpdateResult result, string message, bool canPass) : base(message, canPass) { Result = result; }
        }

        /// <summary>
        /// Why the device must not load anything just now; null when it may. It counts for all that comes from the server, also
        /// for a bundle that somebody needs while the app runs.
        /// </summary>
        public Exception FindObstacle() => FindReasonToWait();

        private NotNowException FindReasonToWait()
        {
            switch (_options.Connection())
            {
                case DeviceConnection.None: // often only for a moment
                    return new NotNowException(UpdateResult.NoConnection, "The device has no connection.", canPass: true);
                case DeviceConnection.MobileData when !_options.MayUseMobileData:
                    return new NotNowException(UpdateResult.MobileData, "The device is on mobile data, and that may not be used.", canPass: false);
                default:
                    return null;
            }
        }

        private void Tell(float fraction)
        {
            if (fraction <= _told) return; // a second round begins with nothing
            _told = fraction;
            TellPage(ref _progress, fraction, _options.PageHasFailed);
        }

        private static void TellPage(ref IProgress<float> page, float fraction, Action<Exception> hasFailed)
        {
            try
            {
                page.Report(fraction);
            }
            catch (Exception e)
            {
                // This is called in the middle of a download, which would take it for a bad line and begin again.
                page = s_nobody;
                hasFailed(e);
            }
        }

        /// <summary>Hears of the bundles of one round.</summary>
        private sealed class Listener : IProgress<SchedulerProgress>
        {
            private readonly ContentUpdate _update;
            private readonly long _before;

            public Listener(ContentUpdate update)
            {
                _update = update;
                _before = update._bytes;
            }

            public void Report(SchedulerProgress progress)
            {
                _update._bytes = _before + progress.BytesProvisioned;
                _update.Tell(progress.Fraction);
            }
        }
    }
}
