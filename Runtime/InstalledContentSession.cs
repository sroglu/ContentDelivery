using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using UnityEngine;
using PFound.ContentDelivery.Core;
using Object = UnityEngine.Object;

namespace PFound.ContentDelivery
{
    /// <summary>
    /// The session of an app: connects <see cref="InstalledContent"/>, which decides, and <see cref="ContentUpdate"/>, which
    /// loads, with the <see cref="AssetManager"/> and with what Unity tells about the device.
    /// </summary>
    internal sealed class InstalledContentSession : ContentSession
    {
        private readonly EmbeddedCatalogResult _inside;
        private readonly BundlePlaces _places;
        private readonly ContentUpdateOptions _options;
        private readonly InstalledContent _installed;
        private readonly ContentUpdate _update;
        private RemoteBundleAssetSource _source;       // of the content in use
        private string _nameInUse = string.Empty;      // an app without anything else goes on with a content that it has given up
        private bool _isInUse;
        private bool _isGivingUp;

        private InstalledContentSession(
            EmbeddedCatalogResult inside, BundlePlaces places, ContentUpdateOptions options, InstalledContent installed)
        {
            _inside = inside;
            _places = places;
            _options = options;
            _installed = installed;
            _update = new ContentUpdate(installed, places, options);
            _installed.IsInUse = file => _source != null && _source.IsOpen(file);
        }

        public static async UniTask<ContentSession> OpenInstalledAsync(ContentSessionOptions options, CancellationToken cancellationToken)
        {
            ContentDeliveryRuntime.Install();
            bool isInBackground = false;
            void Remember(bool isPaused) => isInBackground = isPaused; // a child can go home while there is nobody yet to note it
            InstalledContentSession session;
            ContentDeliveryRuntime.Paused += Remember;
            try
            {
                session = await ReadAsync(options, cancellationToken);
            }
            finally
            {
                ContentDeliveryRuntime.Paused -= Remember;
            }
            session.OnPaused(isInBackground);
            ContentDeliveryRuntime.Paused += session.OnPaused;
            Application.quitting += session.OnQuitting;
            return session;
        }

        private static async UniTask<InstalledContentSession> ReadAsync(ContentSessionOptions options, CancellationToken cancellationToken)
        {
            Func<NetworkReachability> reachability = options.Reachability; // the options belong to the caller, who may change them
            var defaults = RemoteCatalogResolver.Normalize(new ContentServiceOptions
            {
                Transport = options.Transport,
                Hasher = options.Hasher,
                PlatformFolder = options.PlatformFolder,
                CacheDirectory = options.DownloadsFolder,
            });
            var update = new ContentUpdateOptions
            {
                Origin = ContentPlatform.ExpandBaseUrl(options.Origin),
                PlatformFolder = defaults.PlatformFolder,
                AppVersion = options.AppVersion ?? Application.version,
                Transport = defaults.Transport,
                Hasher = defaults.Hasher,
                JsonParser = CatalogJson.ParseUtf8,
                DiskSpace = options.DiskSpace ?? new DeviceDiskSpace(),
                Connection = () => ConnectionBy(reachability()),
                MayUseMobileData = options.MayUseMobileData,
                AnswerLimit = options.AnswerLimit,
                TotalLimit = options.TotalLimit,
                PageHasFailed = Debug.LogException,
            };

            string appFolder = options.AppFolder ?? ContentPlatform.GetEmbeddedAssetBundlePath(defaults.PlatformFolder);
            var inside = await EmbeddedCatalogReader.TryReadAsync(appFolder);
            var places = new BundlePlaces(inside.Catalog, appFolder, defaults.CacheDirectory);
            var installed = await InstalledContent.OpenAsync(
                places, update.AppVersion, inside.FileName, file => CatalogCodec.Decode(file, update.JsonParser), update.Hasher, cancellationToken);
            return new InstalledContentSession(inside, places, update, installed);
        }

        private static DeviceConnection ConnectionBy(NetworkReachability reachability)
        {
            switch (reachability)
            {
                case NetworkReachability.NotReachable: return DeviceConnection.None;
                case NetworkReachability.ReachableViaCarrierDataNetwork: return DeviceConnection.MobileData;
                default: return DeviceConnection.WiFi;
            }
        }

        private void OnPaused(bool isPaused)
        {
            if (isPaused) _installed.GoesToBackground();
            else _installed.ComesToFront();
        }

        // The editor goes on after Play was stopped, and the quiet loading would write its note under the next session.
        private void OnQuitting() => _ = _update.StopAsync();

        public override bool HasContent => CatalogFileName.Length > 0;

        public override bool IsFromServer => !_installed.IsContentOfTheApp;

        public override string CatalogFileName => _installed.Chosen ?? _nameInUse;

        public override UniTask<UpdateOutcome> UpdateAsync(IProgress<float> progress, CancellationToken cancellationToken) =>
            _update.RunAsync(progress, cancellationToken).AsUniTask();

        public override Task<UpdateOutcome> Loading => _update.Loading;

        public override bool IsAnotherWaiting => _installed.IsAnotherWaiting;

        public override bool Use()
        {
            if (!HasContent)
            {
                string update = Loading.IsCompleted ? Loading.Result.ToString() : "The loading still runs.";
                Debug.LogError($"[ContentDelivery] There is no content to use. The app has none inside, and none has come from the server. {update}");
                return false;
            }

            string wanted = CatalogFileName;
            if (_installed.Begin() != wanted)
                Debug.LogWarning($"[ContentDelivery] '{wanted}' is not taken but '{CatalogFileName}'. It has not worked yet, so its starts " +
                    $"have to be counted, and the note about them cannot be written in '{_places.DownloadsFolder}'.");
            _source = SourceOf(IsFromServer ? _installed.ChosenDownload : _inside.Catalog);
            AssetManager.RegisterSource(_source);
            ContentDeliveryBootstrap.ConnectWithEngine();
            _nameInUse = CatalogFileName;
            _isInUse = true;
            if (!IsFromServer) Works(); // the content of the app does, so nobody has to say it
            return true;
        }

        private RemoteBundleAssetSource SourceOf(Catalog catalog)
        {
            var source = new RemoteBundleAssetSource(
                catalog, _options.Transport, _places, new RemoteContentConfig(_options.Origin, _options.PlatformFolder, null).ResolveContentUrl(),
                _options.Hasher, _options.DiskSpace, _update.FindObstacle);
            source.BundleClosed += _installed.FilesWereClosed;
            return source;
        }

        public override bool HasPack(string pack) => _installed.HasPack(pack);

        public override bool KnowsPack(string pack) => _installed.KnowsPack(pack);

        public override long SizeOfPack(string pack) => _installed.SizeOfPack(pack);

        public override IReadOnlyList<string> PacksToLoad => _installed.PacksToLoad;

        public override UniTask<UpdateOutcome> LoadPackAsync(string pack, IProgress<float> progress) =>
            _isInUse
                ? _update.LoadPackAsync(pack, progress).AsUniTask()
                : throw new InvalidOperationException("The session has no content in use yet, so nobody knows what is in the pack '" + pack + "'.");

        public override bool CanGiveUpPack(string pack) => _installed.CanGiveUpPack(pack);

        public override bool IsGivenUp(string pack) => _installed.IsGivenUp(pack);

        public override UniTask<bool> GiveUpPackAsync(string pack) =>
            _isInUse
                ? _update.GiveUpPackAsync(pack).AsUniTask()
                : throw new InvalidOperationException("The session has no content in use yet, so nobody knows what is in the pack '" + pack + "'.");

        public override void Works()
        {
            _installed.Works();
            // Until the server has answered, a part that an earlier session has loaded may still be wanted. After an update from
            // the store there was no such session yet, and for the new version the server may have nothing to say for a long time.
            if (_update.HasServerAnswered || _installed.IsFirstStartOfThisVersion) _installed.Sweep();
        }

        public override async UniTask<bool> UseContentOfTheAppAsync()
        {
            if (!IsFromServer || _isGivingUp) return false;
            _isGivingUp = true;
            try
            {
                string given = CatalogFileName;
                // The source knows of a file that could not be opened when somebody needed it, and that has come again since.
                bool isFileToBlame = await _installed.LookForDamageAsync() || _source.HasFoundDamage;
                if (_inside.Found)
                {
                    var next = SourceOf(_inside.Catalog);
                    await AssetManager.ReplaceSourceAsync(_source, next);
                    _source = next;
                }
                _installed.Fails(isFileToBlame); // last: when the change is refused, nothing has happened
                if (_inside.Found) Works(); // as in Use
                Debug.LogWarning($"[ContentDelivery] '{given}' does not work. " +
                    (_inside.Found ? $"The app goes on with '{_inside.FileName}', which it has inside. " : "The app has nothing else. ") +
                    (isFileToBlame ? "A file on this device was to blame." : "Its files are whole."));
                return _inside.Found;
            }
            finally
            {
                _isGivingUp = false;
            }
        }

        protected override async UniTask EndAsync()
        {
            if (_isInUse)
            {
                // Taking the source out of the line would leave what is loaded already under its address.
                var nothing = new NoContent();
                await AssetManager.ReplaceSourceAsync(_source, nothing);
                AssetManager.UnregisterSource(nothing);
                _isInUse = false;
            }
            ContentDeliveryRuntime.Paused -= OnPaused;
            Application.quitting -= OnQuitting;
            await _update.StopAsync();
        }

        private sealed class NoContent : IAssetSource
        {
            public UniTask<T> LoadAsync<T>(AssetAddress address) where T : Object => UniTask.FromResult<T>(null);

            public void Release(AssetAddress address) { }
        }
    }
}
