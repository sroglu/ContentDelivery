using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using PFound.ContentDelivery.Core;
using PFound.ContentDelivery.Editor;
using PFound.ContentDelivery.Transport;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace PFound.ContentDelivery.Tests
{
    /// <summary>
    /// Whole starts of an app, with real builds and a server on this machine: what it asks for, what it writes, how long it
    /// waits, and what the player sees in the end. Every rule behind it has its tests in the core, where a start takes a moment.
    /// </summary>
    public sealed class ContentSessionTests : SmallContent
    {
        private static readonly TimeSpan s_never = TimeSpan.FromHours(1);
        private static readonly string[] s_addresses = { "forest", "lake", "sea" };

        /// <summary>What one build leaves. The owner lays it on the server, and an app can have it inside.</summary>
        private sealed class Release
        {
            public string Name;    // the file name of its catalog
            public string App;     // the folder that an app of this release has inside
            public string Publish; // the folder with the files for the server
            public Catalog Catalog;

            /// <summary>Of a catalog, or of the bundle with this hash.</summary>
            public string PathOf(string file) => Directory.GetFiles(Publish, "*" + file, SearchOption.AllDirectories).Single();
        }

        // Every bundle has one text, and that begins with a word of its own: "lake2" is the lake of the second release.
        private Release _first, _second, _third, _broken, _seaApart;
        private readonly Dictionary<string, string> _shortNames = new Dictionary<string, string>();

        private TestServer _server;
        private NetworkReachability _line;      // how the device reaches the network
        private ContentSessionOptions _options; // of the app on this device. Its time limits are never over, unless a test says so
        private ContentSession _session;        // the start that runs just now
        private bool _isRunning;
        private (bool IsEnabled, EnterPlayModeOptions Options) _playMode; // the settings of the project

        [OneTimeSetUp]
        public void BuildTheReleases()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
            EditorSceneManager.SaveScene(scene, Folder + "/meadow.unity");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
            var config = MakeConfig("releases", isOffline: false);
            foreach (string address in s_addresses) WriteText(address + "1");
            using (PutContentOfTheGameAside())
            {
                _first = Build(config, Groups(s_addresses));
                WriteText("lake2");
                _second = Build(config, Groups(s_addresses));
                WriteText("sea3");
                _third = Build(config, Groups(s_addresses));
                _broken = Build(config, Groups("forest", "lake")); // the owner has forgotten the sea
                WriteText("sea4");
                var sea = Group("sea", "sea.txt");
                (sea.Distribution, sea.Pack) = (DistributionMode.Remote, "coast");
                _seaApart = Build(config, Groups("forest", "lake").Append(sea).ToArray());
            }
            _shortNames[AssetBundleLayout.RemoteCatalogPointerFileNameFor(Application.version)] = "pointer";
            _shortNames["installed-content.txt"] = "note";
            _shortNames["installed-content.begun"] = "marker";
        }

        // Long enough to be cut off in the middle.
        private static void WriteText(string word)
        {
            var random = new System.Random(word.Sum(letter => letter));
            var text = new StringBuilder(word).Append(' ');
            while (text.Length < 40000) text.Append((char)random.Next('a', 'z' + 1));
            string path = $"{Folder}/{word.TrimEnd('1', '2', '3', '4')}.txt";
            File.WriteAllText(path, text.ToString());
            AssetDatabase.ImportAsset(path);
        }

        private static AssetGroup[] Groups(params string[] addresses) =>
            addresses.Select(address => LocalGroup(address, address + ".txt")).Append(LocalGroup("meadow", "meadow.unity")).ToArray();

        private Release Build(CatalogEditorConfig config, AssetGroup[] groups)
        {
            var report = CatalogEditorBuildRunner.Build(config, groups);
            string name = File.ReadAllText(Path.Combine(ContentPlatform.GetEmbeddedAssetBundlePath(), AssetBundleLayout.EmbeddedCatalogPointerFileName));
            var release = new Release { Name = name, App = Path.Combine(Root, name, "app"), Publish = Path.Combine(Root, name, "publish"), Catalog = CatalogJson.Parse(report.CatalogJson) };
            CopyFiles(ContentPlatform.GetEmbeddedAssetBundlePath(), release.App);
            CopyFiles(report.PublishDirectory, release.Publish);

            _shortNames[name] = "b" + config.CatalogBuildNumber;
            foreach (var bundle in release.Catalog.AllBundles)
            {
                string text = $"{Folder}/{bundle.Name}.txt";
                _shortNames[bundle.Hash] = File.Exists(text) ? File.ReadAllText(text).Split(' ')[0] : bundle.Name;
            }
            return release;
        }

        [SetUp]
        public void InstallTheApp()
        {
            _playMode = (EditorSettings.enterPlayModeOptionsEnabled, EditorSettings.enterPlayModeOptions);
            AssetManager.ResetForTests();
            _server = new TestServer();
            foreach (var release in new[] { _first, _second, _third, _broken, _seaApart }) Publish(release); // and nothing is named yet
            _line = NetworkReachability.ReachableViaLocalAreaNetwork;
            _options = new ContentSessionOptions
            {
                Origin = _server.Url, AnswerLimit = s_never, TotalLimit = s_never, AppFolder = _first.App,
                DownloadsFolder = Path.Combine(Root, "tablet_" + Guid.NewGuid().ToString("N")), Reachability = () => _line,
            };
        }

        // Unity's runner looks into the class that the compiler makes for this one, so it cannot be a UniTask.ToCoroutine.
        [UnityTearDown]
        public IEnumerator End()
        {
            var end = EndAsync().AsTask();
            while (!end.IsCompleted) yield return null;
            ContentDeliveryRuntime.Uninstall();
            if (Application.isPlaying) yield return new ExitPlayMode();
            (EditorSettings.enterPlayModeOptionsEnabled, EditorSettings.enterPlayModeOptions) = _playMode;
            _server.Dispose();
            AssetManager.ResetForTests();
            SpriteAtlasBinder.Disable();
            end.GetAwaiter().GetResult(); // an error of it is one of the test

            var paused = typeof(ContentDeliveryRuntime).GetField("Paused", BindingFlags.Static | BindingFlags.NonPublic);
            var listeners = ((Action<bool>)paused.GetValue(null)).GetInvocationList();
            paused.SetValue(null, listeners[0]); // so the next test does not fail too
            Assert.AreEqual(1, listeners.Length, "only the empty one: no session listens after its end");
        }

        // ----- the server -----

        private static string InPlatformFolder(string file) => $"{AssetBundleLayout.AssetBundlesFolder}/{ContentPlatform.ActivePlatformFolder()}/{file}";

        // Where the server has this file of a release. On this Mac it lies in <Root>/<catalog>/publish.
        private string OnServer(string path) => InPlatformFolder(Path.GetRelativePath(Root, path).Replace('\\', '/').Split(new[] { '/' }, 3)[2]);

        private void Put(string path, int silentAfter = int.MaxValue, int breaksAfter = int.MaxValue) =>
            _server.Put(OnServer(path), File.ReadAllBytes(path), silentAfter, breaksAfter);

        /// <summary>Its catalog and its bundles.</summary>
        private void Publish(Release release)
        {
            foreach (string path in Directory.GetFiles(release.Publish, "*", SearchOption.AllDirectories))
                if (!AssetBundleLayout.IsRemoteCatalogPointer(Path.GetFileName(path))) Put(path);
        }

        /// <summary>The pointer names this catalog from now on.</summary>
        private void Name(string catalog, int silentAfter = int.MaxValue) => _server.Put(
            InPlatformFolder(AssetBundleLayout.RemoteCatalogPointerFileNameFor(Application.version)),
            Encoding.UTF8.GetBytes($"{AssetBundleLayout.CatalogFileNameKey}={catalog}"), silentAfter);

        private void Name(Release release) => Name(release.Name);

        /// <summary>The file of a bundle in the build that has brought it, by its word.</summary>
        private string FileOf(string word) => _shortNames.Single(pair => pair.Value == word).Key;

        /// <summary>What was asked for since the last time.</summary>
        private string Asked() => string.Join(" ", _server.TakeAsked().Select(ShortNameOnServer));

        private string ShortNameOf(string file) => _shortNames.TryGetValue(file, out string name) ? name : file;

        // The name of a bundle stands before its hash there.
        private string ShortNameOnServer(string path)
        {
            string file = Path.GetFileName(path);
            return ShortNameOf(_shortNames.ContainsKey(file) ? file : file.Split('_').Last());
        }

        // ----- the device -----

        /// <summary>A start up to the moment when the first screen can be loaded. The one before it is over.</summary>
        private async UniTask<UpdateOutcome> StartAsync(IProgress<float> page = null)
        {
            await EndAsync();
            _session = await ContentSession.OpenAsync(_options);
            _isRunning = true;
            var outcome = await _session.UpdateAsync(page);
            Assert.IsTrue(_session.Use(), outcome.ToString());
            return outcome;
        }

        /// <summary>The app ends without a word, as a system or a crash ends it.</summary>
        private async UniTask EndAsync()
        {
            if (_isRunning) await _session.CloseAsync();
            _isRunning = false;
        }

        /// <summary>The words of all texts, as the player gets them.</summary>
        private static async UniTask<string> OnTheScreen()
        {
            var words = new List<string>();
            foreach (string address in s_addresses) words.Add(await WordAsync(address));
            return string.Join(" ", words);
        }

        private static async UniTask<string> WordAsync(string address)
        {
            var load = AssetManager.LoadAssetAsync<TextAsset>(address);
            await load.Task;
            string word = load.Status == AssetLoadingStatus.Loaded ? load.Result.text.Split(' ')[0] : "nothing";
            load.Release();
            return word;
        }

        /// <summary>What lies among the downloads.</summary>
        private string Here() => !Directory.Exists(_options.DownloadsFolder) ? "no folder" : string.Join(" ",
            Directory.GetFiles(_options.DownloadsFolder).Select(path => ShortNameOf(Path.GetFileName(path))).OrderBy(name => name, StringComparer.Ordinal));

        /// <summary>The same with sizes and times, to see whether anything was written.</summary>
        private string Written() => string.Join("\n", new DirectoryInfo(_options.DownloadsFolder).GetFiles()
            .OrderBy(file => file.Name, StringComparer.Ordinal).Select(file => $"{file.Name} {file.Length} {file.LastWriteTimeUtc.Ticks}"));

        /// <summary>What Unity does with the host object when the app goes and comes. Without a running app there is none yet.</summary>
        private static void Pause(bool isPaused)
        {
            var host = new GameObject("host").AddComponent<ContentDeliveryRuntime>();
            typeof(ContentDeliveryRuntime).GetMethod("OnApplicationPause", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(host, new object[] { isPaused });
            Object.DestroyImmediate(host.gameObject);
        }

        // Some things are only so while the app runs. Without a reload of the domain, because that would forget the releases.
        private static EnterPlayMode PressPlay()
        {
            EditorSettings.enterPlayModeOptionsEnabled = true;
            EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload | EnterPlayModeOptions.DisableSceneReload;
            return new EnterPlayMode(expectDomainReload: false);
        }

        private static void AssertOutcome(UpdateResult expected, string saying, UpdateOutcome outcome)
        {
            Assert.AreEqual(expected, outcome.Result, outcome.ToString());
            StringAssert.Contains(saying, outcome.Message);
        }

        /// <summary>
        /// Parts that an app can bring itself. They do what those of the module do, and note that somebody has asked them. A hash
        /// is made beside the main thread.
        /// </summary>
        private sealed class OwnParts : IDownloadTransport, IContentHasher, IDiskSpace
        {
            private readonly IDownloadTransport _transport = new UnityWebRequestTransport();
            private readonly IContentHasher _hasher = new XxHash3ContentHasher();
            private readonly IDiskSpace _disk = new DeviceDiskSpace();
            private readonly ConcurrentDictionary<string, bool> _asked = new ConcurrentDictionary<string, bool>();

            public string TakeAsked()
            {
                string asked = string.Join(" ", _asked.Keys.OrderBy(part => part, StringComparer.Ordinal));
                _asked.Clear();
                return asked;
            }

            private T Note<T>(string part, T answer)
            {
                _asked[part] = true;
                return answer;
            }

            public Task<byte[]> DownloadBytesAsync(string url, CancellationToken stop) => Note("transport", _transport.DownloadBytesAsync(url, stop));
            public Task DownloadToFileAsync(string url, string path, CancellationToken stop) => Note("transport", _transport.DownloadToFileAsync(url, path, stop));
            public string Compute(byte[] data) => Note("hasher", _hasher.Compute(data));
            public string ComputeFile(string path) => Note("hasher", _hasher.ComputeFile(path));
            public bool Verify(byte[] data, string expectedHash) => Note("hasher", _hasher.Verify(data, expectedHash));
            public bool TryGetFree(string folder, out long bytes) => Note("disk", _disk.TryGetFree(folder, out bytes));
        }

        /// <summary>A loading page. Its bar must never go back.</summary>
        private sealed class Page : IProgress<float>
        {
            public readonly List<float> Told = new List<float>();

            public void Report(float fraction)
            {
                Assert.Greater(fraction, Told.Count == 0 ? 0 : Told[Told.Count - 1]);
                Told.Add(fraction);
            }
        }

        // ----- a start with a good server -----

        [Test]
        public void WithoutAWordOfTheApp_TheLimitsAreThoseOfTheOwner_AndMobileDataIsNotUsed()
        {
            var options = new ContentSessionOptions();
            Assert.AreEqual((5d, 15d, false), (options.AnswerLimit.TotalSeconds, options.TotalLimit.TotalSeconds, options.MayUseMobileData));
            Assert.AreEqual(Application.internetReachability, options.Reachability(), "the device is asked");
            Assert.IsInstanceOf<ArgumentNullException>(ContentSession.OpenAsync(null).AsTask().Exception?.InnerException);
        }

        [UnityTest]
        public IEnumerator WhoChangesTheOptions_ChangesOnlyTheNextSession() => UniTask.ToCoroutine(async () =>
        {
            Name(_second);
            _session = await ContentSession.OpenAsync(_options);
            _isRunning = true;
            (_options.Origin, _options.AppFolder, _options.DownloadsFolder, _options.AppVersion) = ("http://127.0.0.1:1", Root, Root, "9.9");
            (_options.AnswerLimit, _options.TotalLimit, _options.Reachability) = (TimeSpan.Zero, TimeSpan.Zero, () => NetworkReachability.NotReachable);
            AssertOutcome(UpdateResult.Loaded, _second.Name, await _session.UpdateAsync());
            _session.Use();
            Assert.AreEqual("forest1 lake2 sea1", await OnTheScreen());
        });

        [UnityTest]
        public IEnumerator NothingNew_IsOneRequest_AndNothingIsWritten() => UniTask.ToCoroutine(async () =>
        {
            Name(_first);
            var page = new Page();
            AssertOutcome(UpdateResult.NothingNew, _first.Name, await StartAsync(page));
            Assert.AreEqual((_first.Name, false), (_session.CatalogFileName, _session.IsFromServer), "the content of the app");
            Assert.AreEqual("forest1 lake1 sea1", await OnTheScreen());
            Assert.AreEqual("pointer", Asked());
            Assert.AreEqual("no folder", Here(), "nothing is written");
            CollectionAssert.IsEmpty(page.Told, "the bar stands still while only the server is asked");

            Name(_second);
            await StartAsync();
            _session.Works();
            string before = Written();
            Asked();
            AssertOutcome(UpdateResult.NothingNew, _second.Name, await StartAsync());
            Assert.AreEqual((_second.Name, true), (_session.CatalogFileName, _session.IsFromServer), "the same with a download");
            Assert.AreEqual("pointer", Asked());
            Assert.AreEqual("b2 lake2 marker note", Here(), "an empty file says that this start has begun");
            _session.Works();
            Assert.AreEqual(before, Written(), "nothing is written, and the empty file is gone");
        });

        [UnityTest]
        public IEnumerator OneChangedBundle_IsAllThatComes_AndTheSameSessionShowsIt() => UniTask.ToCoroutine(async () =>
        {
            Name(_second);
            var page = new Page();
            var outcome = await StartAsync(page);
            AssertOutcome(UpdateResult.Loaded, $"'{_second.Name}' is here with 1 new bundle(s), this session takes it.", outcome);
            Assert.AreEqual("pointer b2 lake2", Asked(), "the rest is in the app");
            Assert.AreEqual("forest1 lake2 sea1", await OnTheScreen());
            Assert.IsTrue(SpriteAtlasBinder.IsEnabled, "Unity asks for an atlas when a picture needs it");
            Assert.AreEqual(new FileInfo(_second.PathOf(_second.Name)).Length + new FileInfo(_second.PathOf(FileOf("lake2"))).Length, outcome.Bytes);
            Assert.AreEqual(1f, page.Told.Last(), "the bar is full");
            Assert.AreEqual(outcome, await _session.Loading, "there was nothing left to load");
        });

        [UnityTest]
        public IEnumerator TheOptionsThatAnAppLeavesOut_FitWhatItsBuildHasMade() => UniTask.ToCoroutine(async () =>
        {
            using (PutContentOfTheGameAside())
            {
                CopyFiles(_second.App, ContentPlatform.GetEmbeddedAssetBundlePath());
                Name(_second);
                _options = new ContentSessionOptions
                {
                    Origin = _options.Origin, DownloadsFolder = _options.DownloadsFolder, Reachability = _options.Reachability,
                    AnswerLimit = s_never, TotalLimit = s_never,
                };
                await StartAsync();
                Assert.AreEqual("forest1 lake2 sea1", await OnTheScreen(), "the folder of the app");
                Assert.AreEqual("pointer", Asked(), "the platform and the version");
                await EndAsync();
            }

            _options.Origin = _server.Url + "{PROJECT}"; // a config can have such words
            _options.AppFolder = _first.App;
            AssertOutcome(UpdateResult.NoAnswer, "404", await StartAsync());
            StringAssert.StartsWith(Uri.EscapeUriString(Application.productName) + "/", _server.TakeAsked().Single());
        });

        [UnityTest]
        public IEnumerator AnotherPlatform_HasFoldersOfItsOwn() => UniTask.ToCoroutine(async () =>
        {
            using (PutContentOfTheGameAside())
            {
                CopyFiles(_first.App, ContentPlatform.GetEmbeddedAssetBundlePath("Elsewhere"));
                (_options.AppFolder, _options.PlatformFolder) = (null, "Elsewhere");
                AssertOutcome(UpdateResult.NoAnswer, "404", await StartAsync());
                StringAssert.StartsWith(AssetBundleLayout.PlatformSubPath("Elsewhere") + "/", _server.TakeAsked().Single());
                Assert.AreEqual("forest1 lake1 sea1", await OnTheScreen(), "inside of the app too");
                await EndAsync();
            }
        });

        [UnityTest]
        public IEnumerator ThePartsOfTheApp_AreAskedForAllThatComes() => UniTask.ToCoroutine(async () =>
        {
            Name(_second);
            var own = new OwnParts();
            (_options.Transport, _options.Hasher, _options.DiskSpace) = (own, own, own);
            await StartAsync();
            Assert.AreEqual("disk hasher transport", own.TakeAsked(), "for new content");

            string lake = Path.Combine(_options.DownloadsFolder, FileOf("lake2"));
            File.WriteAllBytes(lake, new byte[new FileInfo(lake).Length]);
            using (new HeardInTheLog()) Assert.AreEqual("nothing", await WordAsync("lake"));
            own.TakeAsked();
            Assert.AreEqual("lake2", await WordAsync("lake"));
            Assert.AreEqual("disk hasher transport", own.TakeAsked(), "and for a bundle that comes again while the app runs");
        });

        [UnityTest]
        public IEnumerator APackThatTheAppDoesNotHave_ComesWhenSomebodyAsks_AndStays() => UniTask.ToCoroutine(async () =>
        {
            _options.AppFolder = _seaApart.App;
            Name(_seaApart);
            _session = await ContentSession.OpenAsync(_options);
            _isRunning = true;
            Assert.Throws<InvalidOperationException>(() => _session.LoadPackAsync("coast"), "nobody knows yet what is in it");
            AssertOutcome(UpdateResult.NothingNew, _seaApart.Name, await StartAsync());
            Assert.AreEqual((false, 0, true), (_session.HasPack("coast"), _session.PacksToLoad.Count, _session.HasPack("no pack")));
            long size = new FileInfo(_seaApart.PathOf(FileOf("sea4"))).Length;
            Assert.AreEqual((size, 0L), (_session.SizeOfPack("coast"), _session.SizeOfPack("no pack")), "what a button can say");
            Assert.AreEqual((true, false), (_session.KnowsPack("coast"), _session.KnowsPack("no pack")), "what can be offered at all");
            Assert.AreEqual("forest1", await WordAsync("forest"), "the app opens without it");
            Asked();

            Put(_seaApart.PathOf(FileOf("sea4")), breaksAfter: 100);
            AssertOutcome(UpdateResult.Failed, "'coast' is not here", await _session.LoadPackAsync("coast"));
            CollectionAssert.AreEqual(new[] { "coast" }, _session.PacksToLoad);

            Put(_seaApart.PathOf(FileOf("sea4")));
            var page = new Page();
            AssertOutcome(UpdateResult.Loaded, "with 1 new bundle(s)", await _session.LoadPackAsync("coast", page));
            Assert.AreEqual((1f, "sea4"), (page.Told.Last(), await WordAsync("sea")));
            Asked();

            await StartAsync();
            Assert.AreEqual((true, "sea4", "pointer"), (_session.HasPack("coast"), await WordAsync("sea"), Asked()), "the next start has it");
        });

        [UnityTest]
        public IEnumerator APackThatIsGivenUp_IsDeleted_ButNotWhileItIsOpen() => UniTask.ToCoroutine(async () =>
        {
            _options.AppFolder = _seaApart.App;
            Name(_seaApart);
            await StartAsync();
            await _session.LoadPackAsync("coast");
            // It comes packed and lies here unpacked, so it has another name than on the server.
            string file = Path.Combine(_options.DownloadsFolder, AssetBundleLayout.NameOfDownload(_seaApart.Catalog.AllBundles.Single(b => b.Name == "sea")));
            Assert.IsTrue(File.Exists(file), "the download");
            var sea = AssetManager.LoadAssetAsync<TextAsset>("sea");
            await sea.Task;

            Assert.IsFalse(await _session.GiveUpPackAsync("no pack"));
            Assert.IsTrue(_session.CanGiveUpPack("coast") && await _session.GiveUpPackAsync("coast"));
            Assert.AreEqual((false, true, true), (_session.HasPack("coast"), _session.IsGivenUp("coast"), File.Exists(file)), "somebody still holds it");
            sea.Release();
            Assert.IsFalse(File.Exists(file), "now nobody does");
            Assert.AreEqual("forest1", await WordAsync("forest"), "the content is as good as before");

            await StartAsync();
            Assert.AreEqual((false, 0, false), (_session.HasPack("coast"), _session.PacksToLoad.Count, _session.IsAnotherWaiting), "nothing brings it back");
            AssertOutcome(UpdateResult.Loaded, "with 1 new bundle(s)", await _session.LoadPackAsync("coast"));
            Assert.AreEqual("sea4", await WordAsync("sea"));
        });

        // ----- a start with trouble -----

        [UnityTest]
        public IEnumerator WithoutAServer_TheAppOpensWithWhatItHas() => UniTask.ToCoroutine(async () =>
        {
            async UniTask AssertOpens(UpdateResult result, string saying)
            {
                AssertOutcome(result, saying, await StartAsync());
                Assert.AreEqual("forest1 lake1 sea1", await OnTheScreen(), saying);
            }

            Name(_second);
            _line = NetworkReachability.NotReachable;
            await AssertOpens(UpdateResult.NoConnection, "no connection");
            _line = NetworkReachability.ReachableViaCarrierDataNetwork;
            await AssertOpens(UpdateResult.MobileData, "mobile data");
            Assert.AreEqual("", Asked(), "nobody was asked");

            _options.AppVersion = "9.9";
            _line = NetworkReachability.ReachableViaLocalAreaNetwork;
            await AssertOpens(UpdateResult.NoAnswer, "remote-catalog-pointer-9.9.txt");
            Assert.AreEqual("remote-catalog-pointer-9.9.txt", Asked(), "nobody has published for this version");
            foreach (string nobody in new[] { null, "" })
            {
                _options.Origin = nobody;
                await AssertOpens(UpdateResult.NotAsked, "no server");
            }
            _options.Origin = _server.Url;
            _server.Dispose();
            await AssertOpens(UpdateResult.NoAnswer, "failed");
            Assert.AreEqual("no folder", Here(), "nothing is written");
        });

        [UnityTest]
        public IEnumerator OverMobileData_ItComesWhenThatIsAllowed() => UniTask.ToCoroutine(async () =>
        {
            Name(_second);
            _line = NetworkReachability.ReachableViaCarrierDataNetwork;
            _options.MayUseMobileData = true;
            AssertOutcome(UpdateResult.Loaded, _second.Name, await StartAsync());
        });

        [UnityTest]
        public IEnumerator ASilentServer_CostsTheFirstLimit() => UniTask.ToCoroutine(async () =>
        {
            Name(_second.Name, silentAfter: 0);
            _options.AnswerLimit = TimeSpan.FromMilliseconds(300);
            var clock = Stopwatch.StartNew();
            AssertOutcome(UpdateResult.NoAnswer, "did not come within", await StartAsync());
            Assert.That(clock.Elapsed.TotalSeconds, Is.InRange(0.3, 5));
            Assert.AreEqual("forest1 lake1 sea1", await OnTheScreen());
        });

        [UnityTest]
        public IEnumerator ASlowServer_CostsTheSecondLimit_AndTheNextStartHasIt() => UniTask.ToCoroutine(async () =>
        {
            Name(_second);
            _server.BytesAtOnce = 1000;
            _server.Pause = TimeSpan.FromMilliseconds(100); // so the lake takes some seconds
            _options.TotalLimit = TimeSpan.FromMilliseconds(700);
            var clock = Stopwatch.StartNew();
            AssertOutcome(UpdateResult.NotInTime, "the loading goes on", await StartAsync());
            Assert.That(clock.Elapsed.TotalSeconds, Is.InRange(0.7, 5));
            Assert.AreEqual("forest1 lake1 sea1", await OnTheScreen());
            _session.Works(); // and this must not take away what comes just now
            Assert.IsFalse(_session.Loading.IsCompleted, "somebody plays already");
            Assert.IsFalse(_session.IsAnotherWaiting);

            _server.Pause = TimeSpan.Zero;
            AssertOutcome(UpdateResult.Loaded, "the next start takes it", await _session.Loading);
            Assert.AreEqual("forest1 lake1 sea1", await OnTheScreen(), "a session stays with what it has taken");
            Assert.AreEqual("pointer b2 lake2", Asked());
            Assert.IsTrue(_session.IsAnotherWaiting);

            AssertOutcome(UpdateResult.NothingNew, _second.Name, await StartAsync());
            Assert.IsFalse(_session.IsAnotherWaiting, "it is taken");
            Assert.AreEqual("pointer", Asked(), "it is all here");
            Assert.AreEqual("forest1 lake2 sea1", await OnTheScreen());
        });

        [UnityTest]
        public IEnumerator ALineThatBreaks_IsTriedAgain() => UniTask.ToCoroutine(async () =>
        {
            Name(_third);
            string lake = _third.PathOf(FileOf("lake2"));
            Put(lake, breaksAfter: 20000);
            AssertOutcome(UpdateResult.Failed, "lake", await StartAsync());
            Assert.AreEqual("b3 sea3", Here(), "what has come stays, and nothing half");
            Assert.AreEqual("forest1 lake1 sea1", await OnTheScreen());
            Assert.AreEqual(5, _server.TakeAsked().Count(path => ShortNameOnServer(path) == "lake2"));

            await EndAsync();
            _session = await ContentSession.OpenAsync(_options);
            _isRunning = true;
            var update = _session.UpdateAsync().Preserve();
            var asked = new List<string>();
            await UniTask.WaitUntil(() =>
            {
                asked.AddRange(_server.TakeAsked());
                return asked.Count == 3; // the pointer, the catalog and the lake
            });
            Put(lake); // the line is good again
            AssertOutcome(UpdateResult.Loaded, "1 new bundle(s)", await update);
            _session.Use();
            Assert.AreEqual("forest1 lake2 sea3", await OnTheScreen(), "in the same start");
        });

        [UnityTest]
        public IEnumerator WrongBytes_AreNeverUsed() => UniTask.ToCoroutine(async () =>
        {
            Name(_second);
            _server.Put(OnServer(_second.PathOf(FileOf("lake2"))), Encoding.UTF8.GetBytes("<html>Welcome to our hotel</html>"));
            AssertOutcome(UpdateResult.Failed, "lake", await StartAsync());
            Assert.AreEqual("pointer b2 lake2 lake2", Asked(), "often it is only for a moment");
            Assert.AreEqual("b2", Here());
            Assert.AreEqual("forest1 lake1 sea1", await OnTheScreen());
        });

        [UnityTest]
        public IEnumerator AFullDevice_LoadsNothing_UntilThereIsRoom() => UniTask.ToCoroutine(async () =>
        {
            Name(_second);
            var disk = new FakeDiskSpace { Free = new FileInfo(_second.PathOf(FileOf("lake2"))).Length - 1 };
            _options.DiskSpace = disk;
            AssertOutcome(UpdateResult.NoRoom, $"only {disk.Free} are free", await StartAsync());
            Assert.AreEqual("pointer b2", Asked());
            Assert.AreEqual("forest1 lake1 sea1", await OnTheScreen());
            _session.Works();

            disk.Free++;
            AssertOutcome(UpdateResult.Loaded, _second.Name, await StartAsync());
        });

        [UnityTest]
        public IEnumerator ContentForAnotherVersionOfTheApp_IsRefused() => UniTask.ToCoroutine(async () =>
        {
            string other = CatalogNameVersion.Compose("game", "9.9", 7, "dev", CatalogNameVersion.Parse(_second.Name).Hash);
            _server.Put(InPlatformFolder(AssetBundleLayout.CatalogOnServer(other)), File.ReadAllBytes(_second.PathOf(_second.Name)));
            Name(other);
            AssertOutcome(UpdateResult.Refused, "another version", await StartAsync());
            Assert.AreEqual("pointer no folder", Asked() + " " + Here());
        });

        [UnityTest]
        public IEnumerator WhoCancels_HearsThat_AndTheAppCanGoOn() => UniTask.ToCoroutine(async () =>
        {
            Name(_second.Name, silentAfter: 0);
            _session = await ContentSession.OpenAsync(_options);
            _isRunning = true;
            using var stop = new CancellationTokenSource();
            var update = _session.UpdateAsync(null, stop.Token);
            stop.Cancel();
            Assert.IsTrue(await update.SuppressCancellationThrow() is (true, _));
            Assert.IsTrue(_session.Use());
            Assert.AreEqual("forest1 lake1 sea1", await OnTheScreen());

            await EndAsync();
            Assert.IsTrue(await ContentSession.OpenAsync(_options, stop.Token).SuppressCancellationThrow() is (true, _));
            await StartAsync(); // the one that was cancelled is not open
        });

        /// <summary>A loading page whose bar was destroyed.</summary>
        private sealed class BrokenPage : IProgress<float>
        {
            public void Report(float fraction) => throw new MissingReferenceException("the bar is gone");
        }

        [UnityTest]
        public IEnumerator APageThatThrows_IsHeardOnce_AndNothingComesTwice() => UniTask.ToCoroutine(async () =>
        {
            Name(_third);
            LogAssert.Expect(LogType.Exception, new Regex("the bar is gone")); // a second one would fail this test
            AssertOutcome(UpdateResult.Loaded, _third.Name, await StartAsync(new BrokenPage()));
            Assert.AreEqual("b3 lake2 pointer sea3", string.Join(" ", Asked().Split(' ').OrderBy(name => name, StringComparer.Ordinal)));
        });

        // ----- content that does not work -----

        [UnityTest]
        public IEnumerator ContentThatKillsTheApp_IsTakenTwice_AndNeverAskedForAgain() => UniTask.ToCoroutine(async () =>
        {
            Name(_second);
            await StartAsync();
            _session.Works();
            Name(_third);
            for (int start = 1; start <= 2; start++)
            {
                await StartAsync();
                Assert.AreEqual(_third.Name, _session.CatalogFileName, "start " + start);
            }

            Asked();
            AssertOutcome(UpdateResult.KnownAsBad, _third.Name, await StartAsync());
            Assert.AreEqual("pointer", Asked());
            Assert.AreEqual("forest1 lake2 sea1", await OnTheScreen(), "the last one that has worked");
            _session.Works();
            Assert.AreEqual("b2 lake2 note", Here(), "and nothing of the other one is left");
        });

        public enum Away { Never, WhileItOpens, AfterThat, AndComesBack }

        [UnityTest]
        public IEnumerator AStartThatEndsInTheBackground_CountsHalf([Values] Away away) => UniTask.ToCoroutine(async () =>
        {
            Name(_second);
            int starts = away == Away.WhileItOpens || away == Away.AfterThat ? 4 : 2;
            for (int start = 1; start <= starts; start++)
            {
                await EndAsync();
                var opening = ContentSession.OpenAsync(_options).Preserve();
                Assert.AreEqual(UniTaskStatus.Pending, opening.Status);
                if (away == Away.WhileItOpens) Pause(true);
                _session = await opening;
                _isRunning = true;
                await _session.UpdateAsync();
                _session.Use();
                Assert.AreEqual(_second.Name, _session.CatalogFileName, "start " + start);
                if (away == Away.AfterThat || away == Away.AndComesBack) Pause(true);
                if (away == Away.AndComesBack) Pause(false);
            }
            AssertOutcome(UpdateResult.KnownAsBad, _second.Name, await StartAsync());
        });

        // How a game uses it: it hears of a load that has failed, and all that has worked before goes on working.
        [UnityTest]
        public IEnumerator BrokenContent_IsLeftInTheSameSession_AndNeverAskedForAgain() => UniTask.ToCoroutine(async () =>
        {
            Name(_broken);
            AssertOutcome(UpdateResult.Loaded, _broken.Name, await StartAsync());
            var failures = new HeardFailures();
            Assert.AreEqual("forest1 lake2 nothing", await OnTheScreen());
            CollectionAssert.AreEqual(new[] { "sea: nobody has it" }, failures);

            LogAssert.Expect(LogType.Warning, new Regex($"'{_broken.Name}' does not work.*'{_first.Name}', which it has inside. Its files are whole."));
            var change = _session.UseContentOfTheAppAsync();
            Assert.IsFalse(await _session.UseContentOfTheAppAsync(), "it is just changing");
            Assert.IsTrue(await change);
            Assert.AreEqual((_first.Name, false), (_session.CatalogFileName, _session.IsFromServer));
            Assert.AreEqual("forest1 lake1 sea1", await OnTheScreen());
            Assert.IsFalse(await _session.UseContentOfTheAppAsync(), "it has it already");
            Assert.AreEqual("note", Here(), "nobody needs its files, and nobody has to say that the content of the app works");
            _session.Works(); // an app may say it all the same

            Asked();
            AssertOutcome(UpdateResult.KnownAsBad, _broken.Name, await StartAsync());
            Assert.AreEqual("pointer", Asked());
            Assert.AreEqual("forest1 lake1 sea1", await OnTheScreen());
        });

        // When the game gives the content up: nobody has needed the damaged file yet, a load has failed because of it, or the load
        // after that has fetched it again.
        public enum Damage { Unseen, Seen, Repaired }

        [UnityTest]
        public IEnumerator ADamagedDownload_IsNotTheFaultOfItsContent([Values] Damage damage) => UniTask.ToCoroutine(async () =>
        {
            Name(_second);
            await StartAsync();
            _session.Works();
            string lake = Path.Combine(_options.DownloadsFolder, FileOf("lake2"));
            File.WriteAllBytes(lake, new byte[new FileInfo(lake).Length]);
            await StartAsync(); // nobody reads all files in every start

            Asked();
            using (var log = new HeardInTheLog())
            {
                if (damage != Damage.Unseen)
                {
                    Assert.AreEqual("nothing", await WordAsync("lake"));
                    Assert.IsTrue(log.Texts.Any(text => text.Contains("has wrong bytes and is deleted")), string.Join("\n", log.Texts));
                }
                if (damage == Damage.Repaired)
                {
                    _line = NetworkReachability.ReachableViaCarrierDataNetwork;
                    Assert.AreEqual("nothing ", await WordAsync("lake") + " " + Asked(), "the switch for mobile data counts while the app runs too");
                    _line = NetworkReachability.ReachableViaLocalAreaNetwork;
                    Assert.AreEqual("lake2 lake2", await WordAsync("lake") + " " + Asked(), "the next one who needs it has fetched it");
                }
                Assert.IsTrue(await _session.UseContentOfTheAppAsync());
                StringAssert.Contains("A file on this device was to blame.", log.Texts.Last());
            }
            Assert.AreEqual("forest1 lake1 sea1", await OnTheScreen());

            Asked();
            await StartAsync();
            Assert.AreEqual(damage == Damage.Repaired ? "pointer" : "pointer b2 lake2", Asked(), "only this file");
            Assert.AreEqual("forest1 lake2 sea1", await OnTheScreen(), "it gets another start");
        });

        /// <summary>Says no when somebody makes the hash of a large file on the main thread.</summary>
        private sealed class HasherBesideTheMainThread : IContentHasher
        {
            private readonly IContentHasher _inner = new XxHash3ContentHasher();
            private readonly int _main = Thread.CurrentThread.ManagedThreadId;
            private int _files;

            public int TakeFiles() => Interlocked.Exchange(ref _files, 0);

            public string ComputeFile(string path)
            {
                if (Thread.CurrentThread.ManagedThreadId == _main) throw new InvalidOperationException("The picture stands still while this is read: " + path);
                Interlocked.Increment(ref _files);
                return _inner.ComputeFile(path);
            }

            public string Compute(byte[] data) => _inner.Compute(data);
            public bool Verify(byte[] data, string expectedHash) => _inner.Verify(data, expectedHash);
        }

        [UnityTest]
        public IEnumerator TheStartThatRepairsADamagedDownload_ComparesNothingOnTheMainThread() => UniTask.ToCoroutine(async () =>
        {
            var hasher = new HasherBesideTheMainThread();
            _options.Hasher = hasher;
            Name(_third);
            await StartAsync();
            _session.Works();
            string lake = Path.Combine(_options.DownloadsFolder, FileOf("lake2"));
            File.WriteAllBytes(lake, new byte[new FileInfo(lake).Length]);
            await StartAsync();
            LogAssert.Expect(LogType.Warning, new Regex("A file on this device was to blame."));
            Assert.IsTrue(await _session.UseContentOfTheAppAsync());

            hasher.TakeFiles();
            Asked();
            AssertOutcome(UpdateResult.Loaded, "1 new bundle(s)", await StartAsync());
            Assert.AreEqual("pointer b3 lake2", Asked());
            Assert.Greater(hasher.TakeFiles(), 1, "the sea was compared, and the new lake");
        });

        [UnityTest]
        public IEnumerator ABundleThatDoesNotOpen_ThoughItsFileIsWhole_IsTheFaultOfItsContent() => UniTask.ToCoroutine(async () =>
        {
            Name(_second);
            await StartAsync();
            var other = AssetBundle.LoadFromFile(Path.Combine(_options.DownloadsFolder, FileOf("lake2"))); // Unity opens nothing twice
            using (var log = new HeardInTheLog())
            {
                Assert.AreEqual("nothing", await WordAsync("lake"));
                Assert.IsTrue(await _session.UseContentOfTheAppAsync());
                StringAssert.Contains("Its files are whole.", log.Texts.Last());
            }
            other.Unload(true);
            AssertOutcome(UpdateResult.KnownAsBad, _second.Name, await StartAsync());
        });

        private static async UniTask AssertRefused(string saying, Func<UniTask> change)
        {
            try
            {
                await change();
                Assert.Fail("it is not refused, but: " + saying);
            }
            catch (InvalidOperationException error)
            {
                StringAssert.Contains(saying, error.Message);
            }
        }

        [UnityTest]
        public IEnumerator WhenAChangeIsRefused_NothingHasHappened() => UniTask.ToCoroutine(async () =>
        {
            Name(_second);
            await StartAsync();
            var source = AssetManager.Sources.OfType<RemoteBundleAssetSource>().Single();
            var ticket = await source.AcquireSceneBundleAsync("meadow");
            const string Reason = "A scene out of the bundle 'meadow' is still in use";
            await AssertRefused(Reason, async () => await _session.UseContentOfTheAppAsync());
            await AssertRefused(Reason, async () => await _session.UseContentOfTheAppAsync()); // not "it is just changing"
            await AssertRefused(Reason, _session.CloseAsync);
            Assert.AreEqual("forest1 lake2 sea1", await OnTheScreen());
            Assert.AreEqual(_second.Name, _session.CatalogFileName);

            source.ReleaseSceneBundle(ticket);
            _session.Works();
            await StartAsync();
            Assert.AreEqual(_second.Name, _session.CatalogFileName, "nobody has called it bad");
        });

        [UnityTest]
        public IEnumerator NewContentWhoseStartsCannotBeCounted_IsNotTaken() => UniTask.ToCoroutine(async () =>
        {
            Name(_second);
            Directory.CreateDirectory(Path.Combine(_options.DownloadsFolder, "installed-content.txt.part")); // the note cannot be written there
            LogAssert.Expect(LogType.Warning, new Regex($"'{_second.Name}' is not taken but '{_first.Name}'"));
            AssertOutcome(UpdateResult.Loaded, _second.Name, await StartAsync());
            Assert.AreEqual((_first.Name, false), (_session.CatalogFileName, _session.IsFromServer));
            Assert.AreEqual("forest1 lake1 sea1", await OnTheScreen());
        });

        // ----- what an owner does -----

        [UnityTest]
        public IEnumerator AnAppThatRunsForDays_AsksAgain_AndHearsOfNews() => UniTask.ToCoroutine(async () =>
        {
            Name(_first);
            await StartAsync();
            _session.Works();
            AssertOutcome(UpdateResult.NothingNew, _first.Name, await _session.UpdateAsync());
            Assert.IsFalse(_session.IsAnotherWaiting);

            Name(_second);
            AssertOutcome(UpdateResult.Loaded, "the next start takes it", await _session.UpdateAsync());
            Assert.AreEqual("forest1 lake1 sea1", await OnTheScreen(), "nothing changes for who plays");
            Assert.IsTrue(_session.IsAnotherWaiting);
            await StartAsync();
            _session.Works();
            Assert.AreEqual("forest1 lake2 sea1", await OnTheScreen());

            Name(_first);
            await _session.UpdateAsync();
            Assert.IsTrue(_session.IsAnotherWaiting, "the owner has gone back");
            await StartAsync();
            Assert.AreEqual("forest1 lake1 sea1", await OnTheScreen());
        });

        [UnityTest]
        public IEnumerator WhenTheOwnerGoesBack_TheDevicesGoBack() => UniTask.ToCoroutine(async () =>
        {
            Name(_third);
            await StartAsync();
            _session.Works();
            Name(_second);
            AssertOutcome(UpdateResult.Loaded, _second.Name, await StartAsync());
            Assert.AreEqual("forest1 lake2 sea1", await OnTheScreen());
            Name(_first);
            await StartAsync();
            Assert.AreEqual("forest1 lake1 sea1", await OnTheScreen(), "back to the content of the app");
            Assert.AreEqual("note", Here(), "the downloads are gone, and nobody has to say that this content works");
        });

        [UnityTest]
        public IEnumerator AnUpdateFromTheStore_BringsItsOwnContent_AndTheDownloadsGo() => UniTask.ToCoroutine(async () =>
        {
            Name(_second);
            await StartAsync();
            _session.Works();
            await EndAsync();

            _options.AppFolder = _third.App;
            Asked();
            AssertOutcome(UpdateResult.TooOld, _second.Name, await StartAsync());
            Assert.AreEqual("pointer", Asked(), "nobody has published since");
            Assert.AreEqual("forest1 lake2 sea3", await OnTheScreen());
            Assert.AreEqual("note", Here());
        });

        [UnityTest]
        public IEnumerator WhatNobodyNeeds_StaysUntilTheServerHasAnswered() => UniTask.ToCoroutine(async () =>
        {
            Name(_second);
            await StartAsync();
            _session.Works();
            string left = Path.Combine(_options.DownloadsFolder, FileOf("sea3")); // a part of something that an earlier start has loaded
            File.WriteAllText(left, "sea3");

            _line = NetworkReachability.NotReachable;
            await StartAsync();
            _session.Works();
            Assert.IsTrue(File.Exists(left), "perhaps the server still wants it");

            _line = NetworkReachability.ReachableViaLocalAreaNetwork;
            await StartAsync();
            Assert.IsTrue(File.Exists(left), "and until the first screen stands nothing is deleted at all");
            _session.Works();
            Assert.AreEqual("b2 lake2 note", Here());
        });

        [UnityTest]
        public IEnumerator AnUpdateFromTheStore_ForWhichNobodyHasPublished_TakesTheDownloadsAwayToo() => UniTask.ToCoroutine(async () =>
        {
            Name(_second);
            await StartAsync();
            _session.Works();
            await EndAsync();

            (_options.AppFolder, _options.AppVersion) = (_third.App, "9.9");
            AssertOutcome(UpdateResult.NoAnswer, "404", await StartAsync());
            Assert.AreEqual("forest1 lake2 sea3", await OnTheScreen());
            Assert.AreEqual("note", Here(), "they were for the version before");

            // From now on a file can be a part of what an earlier start of this version has loaded.
            string left = Path.Combine(_options.DownloadsFolder, FileOf("sea3"));
            File.WriteAllText(left, "sea3");
            await StartAsync();
            Assert.IsTrue(File.Exists(left), "perhaps the server still wants it");
        });

        // ----- other apps -----

        [UnityTest]
        public IEnumerator AnAppWithoutContentInside_WaitsForIt_AndNeverGivesItUp() => UniTask.ToCoroutine(async () =>
        {
            _options.AppFolder = Path.Combine(Root, "nothing_inside");
            _options.TotalLimit = TimeSpan.Zero;
            LogAssert.Expect(LogType.Warning, new Regex($"No catalog inside of the app: '{Regex.Escape(_options.AppFolder)}"));
            _session = await ContentSession.OpenAsync(_options);
            _isRunning = true;
            Assert.AreEqual((false, false, ""), (_session.HasContent, _session.IsFromServer, _session.CatalogFileName));
            AssertOutcome(UpdateResult.NoAnswer, "404", await _session.UpdateAsync());
            int sources = AssetManager.Sources.Count;
            LogAssert.Expect(LogType.Error, new Regex("There is no content to use.*NoAnswer.*404"));
            Assert.IsFalse(_session.Use());
            Assert.AreEqual(sources, AssetManager.Sources.Count, "nothing is registered");

            Name(_first);
            var update = _session.UpdateAsync();
            LogAssert.Expect(LogType.Error, new Regex("There is no content to use.*The loading still runs."));
            Assert.IsFalse(_session.Use(), "it does not wait, the loading needs this thread");
            AssertOutcome(UpdateResult.Loaded, "4 new bundle(s)", await update); // however long it takes
            Assert.IsTrue(_session.HasContent);
            Assert.IsTrue(_session.Use(), "the second time");
            Assert.AreEqual("forest1 lake1 sea1", await OnTheScreen());

            LogAssert.Expect(LogType.Warning, new Regex($"'{_first.Name}' does not work. The app has nothing else. Its files are whole."));
            Assert.IsFalse(await _session.UseContentOfTheAppAsync());
            Assert.AreEqual((true, false, _first.Name), (_session.HasContent, _session.IsFromServer, _session.CatalogFileName));
            Assert.AreEqual("forest1 lake1 sea1", await OnTheScreen(), "it goes on with what it has");
            Asked();
            _options.TotalLimit = s_never; // now there is something to open, so it counts again
            AssertOutcome(UpdateResult.NothingNew, _first.Name, await StartAsync());
            Assert.AreEqual("pointer", Asked());
            Assert.AreEqual("forest1 lake1 sea1", await OnTheScreen());
        });

        [UnityTest]
        public IEnumerator AnAppWithoutContentInside_GoesBackToTheLastOneThatWorked_InTheNextStart() => UniTask.ToCoroutine(async () =>
        {
            _options.AppFolder = Path.Combine(Root, "nothing_inside");
            using var log = new HeardInTheLog(); // every start says that nothing is inside
            Name(_first);
            await StartAsync();
            _session.Works();
            Name(_second);
            await StartAsync();
            string before = Here();
            Assert.IsFalse(await _session.UseContentOfTheAppAsync());
            Assert.AreEqual(before, Here(), "this session has nothing else, so it still needs all of it");
            _session.Works(); // the first screen has come after all
            Assert.AreEqual(before, Here(), "that takes nothing away either");
            _server.Dispose();
            Assert.AreEqual("forest1 lake2 sea1", await OnTheScreen(), "and nothing has to be loaded again");

            await StartAsync();
            Assert.AreEqual(_first.Name, _session.CatalogFileName);
            Assert.AreEqual("forest1 lake1 sea1", await OnTheScreen());
        });

        [UnityTest]
        public IEnumerator WithTheOpenProject_NothingIsAskedOrWrittenOrRegistered() => UniTask.ToCoroutine(async () =>
        {
            Name(_second);
            var project = new FakeAssetSource();
            var tree = project.Add("tree");
            AssetManager.RegisterSource(project, AssetSourcePlace.Project);
            int sources = AssetManager.Sources.Count;

            AssertOutcome(UpdateResult.NotAsked, "open project", await StartAsync());
            Assert.AreEqual(sources, AssetManager.Sources.Count);
            Assert.AreSame(tree, await AssetManager.LoadAssetAsync<TestAsset>("tree"));
            Assert.IsTrue(SpriteAtlasBinder.IsEnabled, "an atlas of the project is asked for too");
            Assert.AreEqual((true, false, ""), (_session.HasContent, _session.IsFromServer, _session.CatalogFileName));
            _session.Works();
            Assert.IsFalse(await _session.UseContentOfTheAppAsync());
            Assert.AreEqual(UpdateResult.NotAsked, (await _session.Loading).Result);
            await EndAsync();
            Assert.AreEqual(" no folder", Asked() + " " + Here());
        });

        [UnityTest]
        public IEnumerator TheCallsHaveAnOrder_AndAnEnd() => UniTask.ToCoroutine(async () =>
        {
            Name(_second);
            _session = await ContentSession.OpenAsync(_options);
            _isRunning = true;
            await _session.UpdateAsync();
            Assert.Throws<InvalidOperationException>(_session.Works, "nobody has seen anything of it yet");
            await AssertRefused("has not begun", async () => await _session.UseContentOfTheAppAsync());
            int sources = AssetManager.Sources.Count;
            Assert.IsTrue(_session.Use());
            Assert.Throws<InvalidOperationException>(() => _session.Use(), "a session takes one content, once");
            Assert.AreEqual(sources + 1, AssetManager.Sources.Count);

            var lake = await AssetManager.LoadAssetAsync<TextAsset>("lake");
            await _session.CloseAsync();
            await _session.CloseAsync(); // a second time changes nothing
            Assert.AreEqual(sources, AssetManager.Sources.Count);
            Assert.AreEqual("nothing", await WordAsync("lake"), "also what was loaded before");
            StringAssert.StartsWith("lake2 ", lake.text, "who has something keeps it");
            string before = Written();
            Pause(true);
            Assert.AreEqual(before, Written(), "it does not listen any more");
            await StartAsync();
            Assert.AreEqual("forest1 lake2 sea1", await OnTheScreen(), "another one can begin");
        });

        [UnityTest]
        public IEnumerator ASecondSession_IsRefused_UntilTheFirstIsClosed() => UniTask.ToCoroutine(async () =>
        {
            Name(_second);
            var opening = ContentSession.OpenAsync(_options);
            await AssertRefused("is open already", async () => await ContentSession.OpenAsync(_options)); // it is just being opened
            _session = await opening;
            _isRunning = true;
            await _session.UpdateAsync();
            _session.Use();
            await AssertRefused("is open already", async () => await ContentSession.OpenAsync(_options));
            Assert.AreEqual("forest1 lake2 sea1", await OnTheScreen(), "the first one goes on");

            var first = _session;
            await StartAsync(); // closes it
            await first.CloseAsync(); // once more, and that does not close the second one
            await AssertRefused("is open already", async () => await ContentSession.OpenAsync(_options));
            await EndAsync();

            AssetManager.RegisterSource(new FakeAssetSource(), AssetSourcePlace.Project);
            await StartAsync();
            await AssertRefused("is open already", async () => await ContentSession.OpenAsync(_options)); // so the editor shows the mistake too
        });

        [UnityTest]
        public IEnumerator WhenPlayIsStopped_TheQuietLoadingStops_AndTheNextPlayCanOpenASession()
        {
            yield return PressPlay();
            AssetManager.ResetForTests(); // the fast path of the editor can be on
            Name(_second);
            string lake = _second.PathOf(FileOf("lake2"));
            Put(lake, breaksAfter: 1000);
            _options.TotalLimit = TimeSpan.FromMilliseconds(300);
            using var call = new CancellationTokenSource();
            var starting = OpenAndUpdateAsync(call.Token).AsTask();
            while (!starting.IsCompleted) yield return null;
            AssertOutcome(UpdateResult.NotInTime, "the loading goes on", starting.Result);
            call.Cancel();
            int asked = 0;
            while (asked < 6) // the pointer, the catalog and the lake four times. Before the fifth it waits longer than a second
            {
                asked += _server.TakeAsked().Count;
                yield return null;
            }
            for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < 0.3;) yield return null; // the fourth has failed by now
            var left = _session;
            Assert.IsFalse(left.Loading.IsCompleted, "the token was only for the call");

            yield return new ExitPlayMode(); // and nobody has closed the session
            Put(lake); // the line is good again
            for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < 3;) yield return null;
            Assert.AreEqual("b2", Here(), "nothing comes any more, and there is no note");
            Assert.IsTrue(left.Loading.IsCompleted);
            AssertOutcome(UpdateResult.Failed, "stopped", left.Loading.Result);

            yield return PressPlay();
            AssetManager.ResetForTests();
            starting = OpenAndUpdateAsync(default).AsTask();
            while (!starting.IsCompleted) yield return null;
            Assert.AreNotSame(left, _session, "the one of the last play mode is not in the way");
        }

        private async UniTask<UpdateOutcome> OpenAndUpdateAsync(CancellationToken stop)
        {
            _session = await ContentSession.OpenAsync(_options);
            _isRunning = true;
            return await _session.UpdateAsync(null, stop);
        }

        [UnityTest]
        public IEnumerator TheEndOfASession_StopsWhatStillLoads() => UniTask.ToCoroutine(async () =>
        {
            Name(_second);
            Put(_second.PathOf(FileOf("lake2")), silentAfter: 1000);
            _options.TotalLimit = TimeSpan.Zero;
            _session = await ContentSession.OpenAsync(_options);
            _isRunning = true;
            AssertOutcome(UpdateResult.NotInTime, "the loading goes on", await _session.UpdateAsync());
            await UniTask.WaitUntil(() => Here().Contains(FileOf("lake2"))); // it is unfinished, so it has a longer name
            await EndAsync(); // and nobody has used it
            Assert.IsTrue(_session.Loading.IsCompleted);
            AssertOutcome(UpdateResult.Failed, "stopped", _session.Loading.Result);
        });

        [UnityTest]
        public IEnumerator NoGameHasToTell_ThatItGoesIntoTheBackground()
        {
            var heard = new List<string>();
            ContentDeliveryRuntime.Paused += isPaused => heard.Add("a session from the last time that somebody pressed Play");
            yield return PressPlay(); // only then there is a host object
            AssetManager.ResetForTests(); // the fast path of the editor can be on

            Action<bool> hear = isPaused => heard.Add(isPaused ? "goes" : "comes");
            ContentDeliveryRuntime.Paused += hear;
            var opening = ContentSession.OpenAsync(_options).AsTask();
            while (!opening.IsCompleted) yield return null;
            _session = opening.Result;
            _isRunning = true;
            var host = Resources.FindObjectsOfTypeAll<ContentDeliveryRuntime>().Single(o => o.hideFlags == HideFlags.HideAndDontSave);
            host.SendMessage("OnApplicationPause", true);
            host.SendMessage("OnApplicationPause", false);
            ContentDeliveryRuntime.Paused -= hear;
            CollectionAssert.AreEqual(new[] { "goes", "comes" }, heard);
        }

        // ----- numbers for the papers -----

        [UnityTest]
        public IEnumerator AStartWithoutNews_WithNinePacksAndThreeHundredAddresses_WritesNothing()
        {
            const int packs = 9, addresses = 300;
            for (int i = 0; i < addresses; i++) File.WriteAllText($"{Folder}/card_{i}.txt", new string((char)('a' + i % 26), 2000));
            AssetDatabase.Refresh();
            var groups = Enumerable.Range(0, packs).Select(pack => LocalGroup("pack_" + pack,
                Enumerable.Range(0, addresses).Where(i => i % packs == pack).Select(i => $"card_{i}.txt").ToArray())).ToArray();
            Release large;
            using (PutContentOfTheGameAside()) large = Build(MakeConfig("large", isOffline: false), groups);
            Publish(large);
            Name(large);

            yield return PressPlay(); // otherwise the editor takes 50 ms to see that something has ended
            AssetManager.ResetForTests();
            var starts = StartManyTimesAsync(large).AsTask();
            while (!starts.IsCompleted) yield return null;
            starts.GetAwaiter().GetResult();
        }

        private async UniTask StartManyTimesAsync(Release release)
        {
            const int starts = 20;
            foreach (bool isInside in new[] { true, false })
            {
                _options.AppFolder = isInside ? release.App : _first.App;
                AssertOutcome(isInside ? UpdateResult.NothingNew : UpdateResult.Loaded, release.Name, await StartAsync());
                _session.Works();
                await EndAsync();
                string before = isInside ? Here() : Written();
                StringAssert.Contains(isInside ? "no folder" : "installed-content.txt", before);
                Asked();

                var (opening, updating, using_, working) = (new List<double>(), new List<double>(), new List<double>(), new List<double>());
                for (int start = 0; start < starts; start++)
                {
                    var clock = Stopwatch.StartNew();
                    void Stop(List<double> times)
                    {
                        times.Add(clock.Elapsed.TotalMilliseconds);
                        clock.Restart();
                    }

                    _session = await ContentSession.OpenAsync(_options);
                    _isRunning = true;
                    Stop(opening);
                    AssertOutcome(UpdateResult.NothingNew, release.Name, await _session.UpdateAsync());
                    Stop(updating);
                    _session.Use();
                    Stop(using_);
                    _session.Works();
                    Stop(working);
                    await EndAsync();
                }
                Assert.AreEqual(starts, _server.TakeAsked().Count, "one request each");
                Assert.AreEqual(before, isInside ? Here() : Written());

                string Numbers(List<double> times) => $"{times.OrderBy(time => time).ElementAt(starts / 2):0.0} ms (at most {times.Max():0.0})";
                Debug.Log($"[Numbers] content {(isInside ? "of the app" : "from the server")}: OpenAsync {Numbers(opening)}, " +
                    $"UpdateAsync {Numbers(updating)}, Use {Numbers(using_)}, Works {Numbers(working)}");
            }
        }
    }
}
