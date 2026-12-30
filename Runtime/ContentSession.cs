using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using UnityEngine;
using PFound.ContentDelivery.Core;

namespace PFound.ContentDelivery
{
    /// <summary>
    /// What a <see cref="ContentSession"/> has to know. An app names its server and perhaps other limits. The rest is there for
    /// tests, and null stands for what the app and the device say themselves.
    /// </summary>
    public sealed class ContentSessionOptions
    {
        /// <summary>
        /// The address of the server, without the folder of the platform. The words in braces that
        /// <see cref="ContentPlatform.ExpandBaseUrl"/> knows may stand in it. Empty = there is no server.
        /// </summary>
        public string Origin;

        /// <summary>So long the server may take to say which content is the newest.</summary>
        public TimeSpan AnswerLimit = ContentUpdateOptions.DefaultAnswerLimit;

        /// <summary>
        /// So long the app waits in all. Then it opens with what it has, and the rest comes quietly. It does not count for an app
        /// that has nothing to open.
        /// </summary>
        public TimeSpan TotalLimit = ContentUpdateOptions.DefaultTotalLimit;

        /// <summary>
        /// Content may come over mobile data, where every byte can cost money. Otherwise it only comes over Wi-Fi, also a bundle
        /// of the content in use that was damaged: without Wi-Fi its load fails.
        /// </summary>
        public bool MayUseMobileData;

        /// <summary>Null = <see cref="Application.version"/>.</summary>
        public string AppVersion;

        /// <summary>Null = <see cref="ContentPlatform.ActivePlatformFolder"/>.</summary>
        public string PlatformFolder;

        /// <summary>Where the app has its content inside. Null = <see cref="ContentPlatform.GetEmbeddedAssetBundlePath"/>.</summary>
        public string AppFolder;

        /// <summary>Null = <see cref="ContentPlatform.DownloadsFolder"/>.</summary>
        public string DownloadsFolder;

        /// <summary>Null = <see cref="ContentDeliveryBootstrap.DefaultTransport"/>.</summary>
        public IDownloadTransport Transport;

        /// <summary>MUST match the hasher the contents are built with. Null = xxHash3.</summary>
        public IContentHasher Hasher;

        /// <summary>Null = the device is asked.</summary>
        public IDiskSpace DiskSpace;

        /// <summary>How the device reaches the network. It is asked again before every download.</summary>
        public Func<NetworkReachability> Reachability = () => Application.internetReachability;
    }

    /// <summary>
    /// The content of an app from its start to its end: the newest one that is whole on this device and works here. The first
    /// three calls belong behind the loading page:
    /// <code>
    /// var session = await ContentSession.OpenAsync(options, ct);   // what this device has, without the network
    /// var outcome = await session.UpdateAsync(progress, ct);       // what the server has, within two time limits
    /// session.Use();                                               // from now on addresses can be loaded
    ///
    /// session.Works();                                             // the first screen stands
    /// await session.UseContentOfTheAppAsync();                     // or: it does not work
    /// </code>
    /// A session takes one content and stays with it. What comes later is for the next start. The rules for that stand in
    /// <see cref="InstalledContent"/> and the loading in <see cref="ContentUpdate"/>. An app has one session at a time, and all
    /// calls come from the main thread.
    /// </summary>
    public abstract class ContentSession
    {
        private static bool s_isOneOpen; // or is just being opened
        private bool _isClosed;

        // Without a reload of the domain, the session of the last play mode would still count.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ForgetLastPlayMode() => s_isOneOpen = false;

        /// <summary>
        /// Looks what this device has: the content inside of the app, and what has come from the server before. Nobody is asked
        /// on the network. That takes some milliseconds. Only after a start that has not said <see cref="Works"/>, all files of
        /// its content are read and compared with their hashes, beside the main thread.
        /// <para>
        /// When the fast path of the editor is on, the open project is the content. Then there is no server, nothing is written
        /// and nothing has to be registered.
        /// </para>
        /// </summary>
        /// <exception cref="OperationCanceledException">The only error that comes from outside.</exception>
        /// <exception cref="InvalidOperationException">
        /// Another session is open, or is just being opened. Both would write what they know about the content into one file, and
        /// the older one would take back what the newer one has learned. First <see cref="CloseAsync"/>.
        /// </exception>
        public static async UniTask<ContentSession> OpenAsync(ContentSessionOptions options, CancellationToken cancellationToken = default)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (s_isOneOpen) throw new InvalidOperationException("A session of the content is open already. Close it before another one is opened.");
            s_isOneOpen = true;
            bool isOpened = false;
            try
            {
                ContentSession session = AssetManager.HasSourceAt(AssetSourcePlace.Project)
                    ? new OpenProjectSession()
                    : await InstalledContentSession.OpenInstalledAsync(options, cancellationToken);
                isOpened = true;
                return session;
            }
            finally
            {
                s_isOneOpen = isOpened; // not when it was cancelled
            }
        }

        /// <summary>
        /// Is there something to open? Only an app without content inside can have nothing, until a whole content has come from
        /// the server.
        /// </summary>
        public abstract bool HasContent { get; }

        /// <summary>
        /// The content has come from the server, and nobody has given it up yet: only such a one can be given up, see
        /// <see cref="UseContentOfTheAppAsync"/>. It can change until <see cref="Use"/>.
        /// </summary>
        public abstract bool IsFromServer { get; }

        /// <summary>
        /// The name of the content, by the file of its catalog. <see cref="CatalogNameVersion.Parse"/> knows its build number.
        /// Empty when there is none, and when the open project is the content. It can change until <see cref="Use"/>.
        /// </summary>
        public abstract string CatalogFileName { get; }

        /// <summary>
        /// Asks the server for newer content and loads what is missing of it. Before <see cref="Use"/> this session takes it,
        /// later the next start does. This ends within the limits of the options. Only when there is nothing to open, it waits
        /// until everything has come or has failed.
        /// </summary>
        /// <param name="progress">
        /// For the loading page: from 0 to 1 over the bytes that have to come, never back. It does not move while only the server
        /// is asked.
        /// </param>
        /// <param name="cancellationToken">
        /// Of this call. After its end it means nothing any more: what still comes quietly ends with <see cref="CloseAsync"/> and
        /// with the app, in the editor when Play is stopped.
        /// </param>
        /// <returns>
        /// What has come of it, for the log and the statistics of the app. An error is an outcome too. One that
        /// <paramref name="progress"/> throws is in the log, and the loading goes on without the bar.
        /// </returns>
        /// <exception cref="OperationCanceledException">The only error that can come. Then the loading has stopped too.</exception>
        public abstract UniTask<UpdateOutcome> UpdateAsync(IProgress<float> progress = null, CancellationToken cancellationToken = default);

        /// <summary>
        /// The loading that <see cref="UpdateAsync"/> has begun, and what has come of it in the end. After
        /// <see cref="UpdateResult.NotInTime"/> it goes on quietly, one bundle after the other. It is never an error.
        /// </summary>
        public abstract Task<UpdateOutcome> Loading { get; }

        /// <summary>
        /// After <see cref="Use"/>: the next session takes another content than this one, because newer content has come whole, the
        /// owner has gone back, or this one is the content of the app and a good download is here again. An app that runs for days asks the server again (<see cref="UpdateAsync"/>), which changes nothing
        /// on the screen, and only when this is true it closes this session and opens another one behind its loading page. It looks
        /// at the files, so it is nothing for every frame. A session that never gets other content says no.
        /// </summary>
        public virtual bool IsAnotherWaiting => false;

        /// <summary>
        /// From now on addresses are loaded from the content of this session. Once, and before anything is loaded by address.
        /// </summary>
        /// <returns>
        /// Whether there is one. When there is none the log says why, and after another <see cref="UpdateAsync"/> this can be
        /// called again.
        /// </returns>
        public abstract bool Use();

        /// <summary>
        /// Whether all of a pack (<see cref="CatalogPack"/>) is on this device, so that everything in it can be loaded. A pack that
        /// lies in the app is always here, and so is one that this content does not know: nothing of it is missing. Ask before
        /// anything of a pack is loaded by its address. Otherwise that load waits for the network, and when it fails it is one more
        /// <see cref="AssetManager.LoadFailed"/>. This looks at the files, so it is nothing for every frame.
        /// </summary>
        public abstract bool HasPack(string pack);

        /// <summary>
        /// Whether this content has a pack of this name, on this device or not. Ask before a pack is offered to somebody:
        /// <see cref="HasPack"/> and <see cref="SizeOfPack"/> say the same of one that lies in the app and of one that nobody has
        /// published. False when there is no content yet.
        /// </summary>
        public abstract bool KnowsPack(string pack);

        /// <summary>
        /// How many bytes of a pack are downloads, whether they are here already or not: what somebody wants to know before they ask
        /// for it. 0 when nothing of it has to be loaded or when nobody knows: it lies in the app, this content does not know it, or
        /// there is no content yet.
        /// </summary>
        public abstract long SizeOfPack(string pack);

        /// <summary>
        /// The packs that somebody has asked for on this device and that are not here: a download was cut off, or the app was
        /// updated and brings them in a new form. Call <see cref="LoadPackAsync"/> for them again, in every start and whenever the
        /// line may be back.
        /// </summary>
        public abstract IReadOnlyList<string> PacksToLoad { get; }

        /// <summary>
        /// Brings one pack while the app is in use, after <see cref="Use"/>. From now on it belongs to this device: it is in
        /// <see cref="PacksToLoad"/> until it is here, and every update brings it along. Can be called again at any time: what is
        /// on its way is waited for, and what has come before stays. It never harms the content. It ends with the session.
        /// </summary>
        /// <param name="progress">From 0 to 1 over the bytes of the whole pack. Only the last caller hears of it.</param>
        /// <returns>
        /// <see cref="UpdateResult.Loaded"/> or <see cref="UpdateResult.NothingNew"/> when it is here, otherwise the reason. It is
        /// never an error.
        /// </returns>
        /// <exception cref="InvalidOperationException"><see cref="Use"/> was not called yet.</exception>
        public abstract UniTask<UpdateOutcome> LoadPackAsync(string pack, IProgress<float> progress = null);

        /// <summary>
        /// Whether <see cref="GiveUpPackAsync"/> would make room: the pack is a download, here or not. Never one that the app has inside.
        /// A session that never gets other content says no.
        /// </summary>
        public virtual bool CanGiveUpPack(string pack) => false;

        /// <summary>Somebody has given the pack up on this device, in any session, and nobody has asked for it since.</summary>
        public virtual bool IsGivenUp(string pack) => false;

        /// <summary>
        /// Takes a pack off this device to make room, after <see cref="Use"/>. It is not in <see cref="PacksToLoad"/> any more, no
        /// update brings it, and <see cref="HasPack"/> says no at once. When it is on its way that stops. Its bundles are deleted,
        /// also those that an earlier content has of it, but nothing that something else needs. A bundle that is open just now stays
        /// until it is closed, or until the next start. The content is as good as before, and <see cref="LoadPackAsync"/> brings the
        /// pack again.
        /// </summary>
        /// <returns>False when nothing was given up, see <see cref="CanGiveUpPack"/>.</returns>
        /// <exception cref="InvalidOperationException"><see cref="Use"/> was not called yet.</exception>
        public virtual UniTask<bool> GiveUpPackAsync(string pack) => UniTask.FromResult(false);

        /// <summary>
        /// The app says that its first screen stands. New content is on trial until then: after two starts without this word the
        /// device gives it up, and one that has worked before after four. So every start with content from the server has to say
        /// it. For the content of the app nobody has to.
        /// <para>
        /// Then everything that no start needs any more is deleted, if the server has said in this session what it wants: a part
        /// of that can have come in an earlier one. The first start after an update of the app does not wait for the server.
        /// </para>
        /// </summary>
        public abstract void Works();

        /// <summary>
        /// The app says that the content does not work, and goes on with the content that it has inside. The other one is never
        /// taken or loaded again on this device. Only when one of its files was damaged here, the next start loads that file again
        /// and tries once more.
        /// <para>
        /// This belongs behind the loading page, after the screen has given back what it held, see
        /// <see cref="AssetManager.ReplaceSourceAsync"/>. The first screen has to be opened again after it.
        /// </para>
        /// </summary>
        /// <returns>
        /// Whether the content has changed. False when the session has the content of the app already, or is just changing to it,
        /// and in an app without content inside: that one goes on with what it has.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// A scene of the content is still in use, or <see cref="Use"/> was not called yet. Nothing has changed.
        /// </exception>
        public abstract UniTask<bool> UseContentOfTheAppAsync();

        /// <summary>
        /// Ends the session: nothing can be loaded from its content any more, and its quiet loading stops. After that another one
        /// can be opened. For an app that begins anew without ending, and for tests. Whoever still holds something of the content
        /// keeps it until he gives it back.
        /// </summary>
        /// <exception cref="InvalidOperationException">A scene of the content is still in use. Nothing has changed.</exception>
        public async UniTask CloseAsync()
        {
            await EndAsync();
            if (_isClosed) return; // perhaps another one is open by now
            _isClosed = true;
            s_isOneOpen = false;
        }

        /// <summary>Can be called again, and does nothing then.</summary>
        protected abstract UniTask EndAsync();
    }
}
