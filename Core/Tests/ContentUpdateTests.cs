using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PFound.Compression;
using static PFound.ContentDelivery.Core.Tests.Program;

namespace PFound.ContentDelivery.Core.Tests
{
    /// <summary>
    /// What comes from the server while an app starts. The files are real, the server is in memory, and on the line to it
    /// everything goes wrong that can.
    /// </summary>
    internal static class ContentUpdateTests
    {
        private static readonly TimeSpan s_never = TimeSpan.FromHours(1);
        private static readonly TimeSpan s_soon = TimeSpan.FromMilliseconds(50);
        private static readonly List<Exception> s_errorsOfPages = new List<Exception>(); // also those that a test finds with its page

        public static void RunAll(string temp)
        {
            Test("nothing new is one request, and nothing is written", NothingNew);
            Test("one changed bundle is the pointer, the catalog and this bundle, and the same session takes it", OneChangedBundle);
            Test("without a server or a connection nobody is asked, and over mobile data only when that is allowed", NobodyIsAsked);
            Test("a silent server costs a limited time, and the app goes on with what it has", SilentServer);
            Test("when the time is over the loading goes on quietly, one bundle after the other, and the next start takes it", SlowServer);
            Test("an app with nothing to open waits until all is here or has failed, however long it takes", NothingToOpen);
            Test("a line that breaks is tried again, and what has come stays for the next start", LineBreaksInABundle);
            Test("the catalog is tried again like a bundle, and one with wrong bytes is not kept", TroubleWithTheCatalog);
            Test("a bundle with wrong bytes is asked for twice, and the app goes on with what it has", WrongBytes);
            Test("content for another version or another platform is refused and leaves nothing behind", ForAnotherApp);
            Test("what is older, bad or taken back is known by the pointer alone", KnownByItsName);
            Test("without room nothing is loaded, and that is what is told", NoRoom);
            Test("a tablet that leaves its Wi-Fi does not go on over mobile data", LeavesItsWiFi);
            Test("a connection that is gone for a moment comes back", ConnectionComesBack);
            Test("a file that goes while others come is loaded too", FileGoesMeanwhile);
            Test("who cancels hears that and nothing else, and everything has stopped", Cancelled);
            Test("the quiet loading does not listen to an old caller and can be stopped", StopsQuietly);
            Test("a second call waits for the loading that runs, and tells its own page", SecondCall);
            Test("a later call begins with nothing", LaterCall);
            Test("after the beginning, new content is for the next start", AfterTheBeginning);
            Test("whatever a transport or a device throws becomes an outcome", OddErrors);
            Test("a page that throws is told nothing more, its error is heard, and nothing comes twice", PageThrows);
            Test("content that ends the app is taken twice, and never asked for again", BrokenContent);
            Test("a pack comes when somebody asks for it, stays, and every update brings it along", PackComes);
            Test("a pack that comes while newer content waits is not lost with it", PackComesWhileContentWaits);
            Test("a pack whose new form is not on the server holds the update back, until newer content comes", PackIsNotOnTheServer);
            Test("broken content does not take away the pack of the good one", PackOfTheGoodContent);
            Test("a pack that was cut off is no fault of the content, and goes on with what is here", PackIsCutOff);
            Test("a pack that the app only names comes too, and an update of the app does not take it away", PackOfTheApp);
            Test("a damaged pack comes again, and the content stays", PackIsDamaged);
            Test("a pack that is given up is gone in every form, stays away, and comes again when somebody asks", PackIsGivenUp);
            Test("what another pack needs stays when one is given up", PackIsGivenUpBesideAnother);
            Test("a pack that is given up on its way stops, and nothing of it stays", PackIsGivenUpOnItsWay);
            Test("a pack that is given up while newer content comes is not there with it", PackIsGivenUpWhileContentComes);
            Test("what is in use of a pack that is given up is deleted when it is closed, or by the next start", PackIsGivenUpInUse);
            Test("a pack that was given up is here again when a later app has it inside, and newer content brings it", PackIsGivenUpAndLaterInTheApp);
            Test("an unfinished file of a pack that is given up does not stay", PackIsGivenUpUnfinished);
            Test("what the app has inside cannot be given up, also not in a newer form", PackOfTheAppStays);
            Test("the transport and the device are only asked on the thread of the caller", OnTheCallersThread);

            void Test(string name, Func<string, Task> test) =>
                Run("ContentUpdate: " + name, () => OneThread.Run(async () =>
                {
                    s_errorsOfPages.Clear();
                    await test(temp);
                    Assert(s_errorsOfPages.Count == 0, "no page has complained, but: " + string.Join("\n", s_errorsOfPages));
                    return true;
                }));
        }

        /// <summary>
        /// A tablet with an app, and the server of its owner. Everything has a short name here: "b2" is a catalog, "lake" a bundle.
        /// </summary>
        private sealed class Tablet
        {
            private const string ServerFolder = "https://cdn/AssetBundles/Android/";
            private const string Pointer = "remote-catalog-pointer-1.0.txt";

            private static readonly IContentHasher s_hasher = new Sha256ContentHasher();
            private readonly Dictionary<string, string> _shortNames = new Dictionary<string, string>
            {
                [Pointer] = "pointer", [NoteFile.FileName] = "note", [NoteFile.MarkerName] = "marker",
            };

            public readonly FakeTransport Server = new FakeTransport();
            public readonly BadLine Line;
            public readonly BundlePlaces Places;
            public readonly ContentUpdateOptions Options;
            public readonly string InTheApp;
            public string AppVersion = "1.0";
            public InstalledContent Installed;
            public ContentUpdate Update;

            /// <summary>Its times are so long that none of them is ever over, and the pauses so short that nobody waits.</summary>
            /// <param name="coast">The catalog of the app names these in the pack "coast", and the app does not have them inside.</param>
            public Tablet(string temp, bool hasContentInside = true, params string[] coast)
            {
                Line = new BadLine(Server);
                Options = new ContentUpdateOptions
                {
                    Origin = "https://cdn", PlatformFolder = "Android", AppVersion = "1.0",
                    Transport = Line, Hasher = s_hasher, JsonParser = _ => throw new FormatException("no JSON here"),
                    AnswerLimit = s_never, TotalLimit = s_never, SilenceLimit = s_never, CatalogLimit = s_never,
                    RetryPause = TimeSpan.FromMilliseconds(1), PageHasFailed = s_errorsOfPages.Add,
                };
                string downloads = Path.Combine(temp, "update_" + Guid.NewGuid().ToString("N")); // it is not there yet
                if (!hasContentInside)
                {
                    Places = new BundlePlaces(downloads);
                    return;
                }
                InTheApp = Publish(1, coast.Prepend("forest").ToArray());
                var inside = new Catalog(
                    coast.Select(name => BundleOf(name)).Prepend(BundleOf("forest", isLocal: true)), Array.Empty<CatalogAsset>(), null, PacksOf(coast));
                Places = new BundlePlaces(inside, "inside of the app", downloads);
            }

            /// <summary>An app that has the pack "coast" inside, with this one bundle.</summary>
            public Tablet(string temp, string coastInside) : this(temp, hasContentInside: false)
            {
                InTheApp = Publish(1, "forest", coastInside);
                var inside = new Catalog(
                    new[] { BundleOf("forest", isLocal: true), BundleOf(coastInside, isLocal: true) }, Array.Empty<CatalogAsset>(), null, PacksOf(new[] { coastInside }));
                Places = new BundlePlaces(inside, "inside of the app", Places.DownloadsFolder);
            }

            /// <summary>Lays a content on the server and lets the pointer name it. Returns the file name of its catalog.</summary>
            public string Publish(int build, params string[] bundles) => Publish("1.0", "Android", build, bundles);

            public string Publish(string appVersion, string platform, int build, params string[] bundles)
            {
                foreach (string name in bundles) Server.Put(UrlOf(name), BytesOf(name));
                var catalog = new Catalog(bundles.Select(name => BundleOf(name)), Array.Empty<CatalogAsset>(), null, PacksOf(bundles), platform: platform);
                byte[] file = CompressionCodecs.Default.Compress(CatalogBinary.Write(catalog));
                string named = CatalogNameVersion.Compose("camp", appVersion, build, "prod", s_hasher.Compute(file));
                Server.Put(UrlOfCatalog(named), file);
                _shortNames[named] = "b" + build;
                Name(named);
                return named;
            }

            // What begins with "sea" belongs to the pack "coast", with "sand" to "desert", and with "sun" to both.
            private static IEnumerable<CatalogPack> PacksOf(string[] bundles)
            {
                foreach (var (pack, own) in new[] { ("coast", "sea "), ("desert", "sand ") })
                    if (bundles.Any(name => name.StartsWith(own)))
                        yield return new CatalogPack { Name = pack, Bundles = bundles.Where(name => name.StartsWith(own) || name.StartsWith("sun ")).ToArray() };
            }

            /// <summary>The pointer names this from now on.</summary>
            public void Name(string catalog) => Server.Put(PointerUrl, Payload("catalogFileName=" + catalog));

            public static string PointerUrl => ServerFolder + Pointer;
            public static string UrlOfCatalog(string file) => ServerFolder + "Catalogs/" + file;
            public static string UrlOf(string bundle) => ServerFolder + s_hasher.Compute(BytesOf(bundle));

            public static byte[] BytesOf(string bundle) => Payload(string.Concat(Enumerable.Repeat(bundle + " ", 20)));

            private CatalogBundle BundleOf(string name, bool isLocal = false)
            {
                byte[] bytes = BytesOf(name);
                string hash = s_hasher.Compute(bytes);
                _shortNames[hash] = name;
                return new CatalogBundle { Name = name, Hash = hash, SizeBytes = bytes.Length, Local = isLocal };
            }

            public string PathOf(string bundle) => Path.Combine(Places.DownloadsFolder, s_hasher.Compute(BytesOf(bundle)));

            /// <summary>The app starts.</summary>
            public void Open()
            {
                Installed = InstalledContent.Open(
                    Places, AppVersion, InTheApp, bytes => CatalogCodec.Decode(bytes, Options.JsonParser), s_hasher);
                Update = new ContentUpdate(Installed, Places, Options);
            }

            public Task<UpdateOutcome> OpenAndRunAsync(IProgress<float> page = null)
            {
                Open();
                return Update.RunAsync(page);
            }

            /// <summary>The first screen of an app stands.</summary>
            public void Play()
            {
                Installed.Begin();
                Installed.Works();
                if (Update.HasServerAnswered || Installed.IsFirstStartOfThisVersion) Installed.Sweep();
            }

            /// <summary>What was asked for since the last time, in this order.</summary>
            public string Asked()
            {
                var asked = new List<string>();
                while (Server.Asked.TryDequeue(out string url)) asked.Add(ShortNameOf(Path.GetFileName(url)));
                return string.Join(" ", asked);
            }

            /// <summary>What lies among the downloads. A piece of a file shows with its ending.</summary>
            public string Here() => !Directory.Exists(Places.DownloadsFolder) ? "no folder" :
                string.Join(" ", Directory.GetFiles(Places.DownloadsFolder).Select(path => ShortNameOf(Path.GetFileName(path))).OrderBy(name => name, StringComparer.Ordinal));

            private string ShortNameOf(string file) => _shortNames.TryGetValue(file, out string shortName) ? shortName : file;
        }

        /// <summary>A loading page. It must never see its bar go back.</summary>
        private sealed class Page : IProgress<float>
        {
            public readonly List<float> Told = new List<float>();

            public void Report(float fraction)
            {
                Assert(fraction > (Told.Count == 0 ? 0 : Told[Told.Count - 1]) && fraction <= 1, "the bar goes on, but after " + string.Join(", ", Told) + " comes " + fraction);
                Told.Add(fraction);
            }
        }

        private static void AssertOutcome(UpdateResult expected, string saying, UpdateOutcome outcome, string what)
        {
            AssertEqual(expected, outcome.Result, what + ", and it says: " + outcome);
            Assert(outcome.Message.Contains(saying), what + ": '" + outcome.Message + "' does not say '" + saying + "'");
        }

        private static async Task PackComes(string temp)
        {
            var tablet = new Tablet(temp);
            string second = tablet.Publish(2, "forest", "lake", "sea a", "sea b");
            AssertOutcome(UpdateResult.Loaded, "with 1 new bundle(s), this session takes it", await tablet.OpenAndRunAsync(), "no start waits for a pack that nobody has");
            AssertEqual("pointer b2 lake", tablet.Asked(), "the coast does not come by itself");
            tablet.Play();
            Assert(!tablet.Installed.HasPack("coast") && tablet.Installed.HasPack("moon"), "the coast is missing, and of what nobody knows nothing is");
            Assert(tablet.Installed.KnowsPack("coast") && !tablet.Installed.KnowsPack("moon"), "only the coast can be offered to somebody");
            AssertEqual(0, tablet.Installed.PacksToLoad.Count, "nobody has asked for it");
            long size = Tablet.BytesOf("sea a").Length + Tablet.BytesOf("sea b").Length;
            AssertEqual((size, 0L), (tablet.Installed.SizeOfPack("coast"), tablet.Installed.SizeOfPack("moon")), "how much it is can be told before");

            var page = new Page();
            Task<UpdateOutcome> first = tablet.Update.LoadPackAsync("coast"), again = tablet.Update.LoadPackAsync("coast", page);
            Assert(first == again, "one download, however often a child taps");
            AssertOutcome(UpdateResult.Loaded, "'coast' is here with 2 new bundle(s)", await again, "somebody wants it");
            AssertEqual("sea a sea b", tablet.Asked(), "nothing else has to come");
            AssertEqual(1f, page.Told[page.Told.Count - 1], "all of it");
            Assert(tablet.Installed.HasPack("coast") && tablet.Installed.PacksToLoad.Count == 0, "it is here");
            AssertEqual(size, tablet.Installed.SizeOfPack("coast"), "and as big as before");
            Assert(tablet.Installed.KnowsPack("coast"), "and as known as before");
            AssertOutcome(UpdateResult.NothingNew, "is here", await tablet.Update.LoadPackAsync("coast"), "once more");

            await tablet.OpenAndRunAsync();
            tablet.Play();
            Assert(tablet.Installed.HasPack("coast"), "the next start has it, also after the old downloads were deleted");
            AssertEqual("pointer", tablet.Asked(), "and nobody asks for it again");

            string third = tablet.Publish(3, "forest", "lake", "sea a", "sea c");
            AssertOutcome(UpdateResult.Loaded, third, await tablet.OpenAndRunAsync(), "newer content");
            AssertEqual("pointer b3 sea c", tablet.Asked(), "brings the coast along, because the device has it");
            tablet.Play();
            Assert(tablet.Installed.HasPack("coast"), "so nothing was taken away");
            AssertEqual("asked-packs.txt b3 lake note sea a sea c", tablet.Here(), "and nothing old stays");
        }

        /// <summary>The coast of the app is here, and the second content with another coast waits for the next start.</summary>
        private static async Task<(Tablet, string Second)> ContentWaitsAndPackComesAsync(string temp)
        {
            var tablet = new Tablet(temp, true, "sea a");
            await tablet.OpenAndRunAsync();
            tablet.Play();
            string second = tablet.Publish(2, "forest", "lake", "sea b");
            AssertOutcome(UpdateResult.Loaded, "the next start takes it", await tablet.Update.RunAsync(), "nobody has the coast yet");
            AssertOutcome(UpdateResult.Loaded, "is here", await tablet.Update.LoadPackAsync("coast"), "now somebody wants it");
            tablet.Asked();
            return (tablet, second);
        }

        private static async Task PackComesWhileContentWaits(string temp)
        {
            var (tablet, second) = await ContentWaitsAndPackComesAsync(temp);
            tablet.Options.Connection = () => DeviceConnection.None;
            for (int start = 0; start < 5; start++)
            {
                await tablet.OpenAndRunAsync();
                tablet.Play();
                Assert(tablet.Installed.HasPack("coast"), "without internet it can still be used, start " + start);
                AssertEqual(tablet.InTheApp, tablet.Installed.Chosen, "with the content it belongs to");
            }

            tablet.Options.Connection = () => DeviceConnection.WiFi;
            AssertOutcome(UpdateResult.Loaded, "with 1 new bundle(s), this session takes it", await tablet.OpenAndRunAsync(), "the line is back");
            AssertEqual("pointer b2 sea b", tablet.Asked(), "only the new coast was missing");
            tablet.Play();
            AssertEqual(second, tablet.Installed.Chosen, "the content that has waited");
            Assert(tablet.Installed.HasPack("coast"), "with its coast");
        }

        private static async Task PackIsNotOnTheServer(string temp)
        {
            var (tablet, _) = await ContentWaitsAndPackComesAsync(temp);
            for (int start = 0; start < 5; start++)
            {
                for (int attempt = 0; attempt < 5; attempt++) tablet.Line.Trouble(Tablet.UrlOf("sea b"), 0, LineBreaks);
                AssertOutcome(UpdateResult.Failed, "sea b", await tablet.OpenAndRunAsync(), "the reason has the name of the bundle");
                tablet.Play();
                Assert(tablet.Installed.HasPack("coast"), "the device stays with what it has, start " + start);
            }

            string third = tablet.Publish(3, "forest", "lake", "sea c");
            AssertOutcome(UpdateResult.Loaded, "this session takes it", await tablet.OpenAndRunAsync(), "the owner has published again");
            tablet.Play();
            AssertEqual(third, tablet.Installed.Chosen, "nothing holds it back");
            Assert(tablet.Installed.HasPack("coast"), "with its coast");
            AssertEqual("asked-packs.txt b3 lake note sea a sea c", tablet.Here(), "what has waited is gone, and the coast of the app stays");
        }

        private static async Task PackOfTheGoodContent(string temp)
        {
            var tablet = new Tablet(temp, true, "sea a");
            string second = tablet.Publish(2, "forest", "lake", "sea b");
            await tablet.OpenAndRunAsync();
            tablet.Play();
            await tablet.Update.LoadPackAsync("coast");

            tablet.Publish(3, "forest", "moon", "sea c");
            await tablet.OpenAndRunAsync();
            tablet.Installed.Begin();
            Assert(tablet.Installed.Fails(await tablet.Installed.LookForDamageAsync()), "the first screen does not open");
            tablet.Installed.Works(); // the content of the app
            tablet.Installed.Sweep();

            tablet.Options.Connection = () => DeviceConnection.None;
            await tablet.OpenAndRunAsync();
            AssertEqual(second, tablet.Installed.Begin(), "the last one that has worked");
            Assert(tablet.Installed.HasPack("coast"), "with its coast, also without internet");
        }

        private static async Task PackIsCutOff(string temp)
        {
            var tablet = new Tablet(temp);
            string second = tablet.Publish(2, "forest", "sea a", "sea b");
            await tablet.OpenAndRunAsync();
            tablet.Play();

            tablet.Options.Connection = () => DeviceConnection.MobileData;
            tablet.Asked();
            AssertOutcome(UpdateResult.MobileData, "mobile data", await tablet.Update.LoadPackAsync("coast"), "it can cost money");
            AssertEqual("", tablet.Asked(), "nobody was asked");
            tablet.Options.Connection = () => DeviceConnection.WiFi;

            for (int attempt = 0; attempt < 5; attempt++) tablet.Line.Trouble(Tablet.UrlOf("sea b"), 50, LineBreaks);
            AssertOutcome(UpdateResult.Failed, "the line broke", await tablet.Update.LoadPackAsync("coast"), "the server is gone");
            Assert(!tablet.Installed.HasPack("coast"), "a half pack is none");
            AssertEqual("coast", string.Join(" ", tablet.Installed.PacksToLoad), "but it is wanted");

            string third = tablet.Publish(3, "forest", "lake", "sea a", "sea b");
            tablet.Asked();
            AssertOutcome(UpdateResult.Loaded, third, await tablet.OpenAndRunAsync(), "the next start");
            AssertEqual("pointer b3 lake", tablet.Asked(), "does not wait for the pack");
            tablet.Play();
            AssertEqual("coast", string.Join(" ", tablet.Installed.PacksToLoad), "it still knows about it");
            var page = new Page();
            AssertOutcome(UpdateResult.Loaded, "with 1 new", await tablet.Update.LoadPackAsync("coast", page), "it goes on");
            AssertEqual("sea b", tablet.Asked(), "with the rest");
            Assert(page.Told[0] > 0.5f, "and the bar begins where it was: " + page.Told[0]);

            var stopped = new Tablet(temp);
            stopped.Publish(2, "forest", "sea a");
            await stopped.OpenAndRunAsync();
            stopped.Play();
            stopped.Line.Trouble(Tablet.UrlOf("sea a"), 50, IsSilent);
            Task<UpdateOutcome> loading = stopped.Update.LoadPackAsync("coast");
            await Until(() => stopped.Line.Running == 1, "the beginning");
            await stopped.Update.StopAsync();
            AssertOutcome(UpdateResult.Failed, "was stopped", await loading, "the end of the app");
        }

        private static async Task PackOfTheApp(string temp)
        {
            var tablet = new Tablet(temp, true, "sea a");
            tablet.Options.Connection = () => DeviceConnection.None;
            await tablet.OpenAndRunAsync();
            tablet.Play();
            Assert(!tablet.Installed.HasPack("coast"), "the app opens without it");
            tablet.Options.Connection = () => DeviceConnection.WiFi;
            AssertOutcome(UpdateResult.Loaded, "is here", await tablet.Update.LoadPackAsync("coast"), "the first tap");

            tablet.AppVersion = "1.1"; // from the store, and nobody has published anything for it
            tablet.Options.AppVersion = "1.1";
            await tablet.OpenAndRunAsync();
            tablet.Play();
            tablet.Installed.Sweep(); // the old downloads go
            Assert(tablet.Installed.HasPack("coast"), "but not what the new app wants too");

            File.Delete(tablet.PathOf("sea a")); // the same as an app that has the pack in a new form
            await tablet.OpenAndRunAsync();
            tablet.Play();
            AssertEqual("coast", string.Join(" ", tablet.Installed.PacksToLoad), "it is remembered over the update");

            tablet.Options.Origin = "";
            tablet.Open();
            AssertOutcome(UpdateResult.NotAsked, "no server", await tablet.Update.LoadPackAsync("coast"), "an app that asks nobody");
        }

        // The app names the first form of the pack, so that one stays beside the newer one.
        private static async Task<Tablet> WithPackInTwoFormsAsync(string temp)
        {
            var tablet = new Tablet(temp, true, "sea a");
            await tablet.OpenAndRunAsync();
            tablet.Play();
            await tablet.Update.LoadPackAsync("coast");
            tablet.Publish(2, "forest", "lake", "sea b");
            await tablet.OpenAndRunAsync();
            tablet.Play();
            await tablet.OpenAndRunAsync();
            tablet.Play();
            AssertEqual("asked-packs.txt b2 lake note sea a sea b", tablet.Here(), "both forms are here");
            tablet.Asked();
            return tablet;
        }

        private static async Task PackIsGivenUp(string temp)
        {
            Tablet tablet = await WithPackInTwoFormsAsync(temp);
            string inUse = tablet.Installed.Chosen;
            Assert(tablet.Installed.CanGiveUpPack("coast") && !tablet.Installed.CanGiveUpPack("moon"), "only what is a download");
            Assert(!await tablet.Update.GiveUpPackAsync("moon"), "nobody knows it");
            Assert(await tablet.Update.GiveUpPackAsync("coast"), "it is given up");
            for (int start = 0; start <= 2; start++)
            {
                AssertEqual("asked-packs.txt b2 lake note", tablet.Here(), "both forms are gone, start " + start);
                Assert(!tablet.Installed.HasPack("coast") && tablet.Installed.IsGivenUp("coast"), "it is not here, start " + start);
                Assert(tablet.Installed.KnowsPack("coast") && tablet.Installed.SizeOfPack("coast") > 0, "and can be offered again, start " + start);
                AssertEqual(0, tablet.Installed.PacksToLoad.Count, "nobody wants it, start " + start);
                AssertEqual(inUse, tablet.Installed.Chosen, "the content is as good as before, start " + start);
                Assert(!tablet.Installed.IsAnotherWaiting, "and no other one waits, start " + start);
                await tablet.OpenAndRunAsync();
                AssertEqual("pointer", tablet.Asked(), "nothing is loaded, start " + start);
                tablet.Play();
            }

            tablet.Publish(3, "forest", "lake", "sea c");
            AssertOutcome(UpdateResult.Loaded, "with 0 new", await tablet.OpenAndRunAsync(), "an update does not bring it");
            tablet.Play();
            AssertOutcome(UpdateResult.Loaded, "with 1 new", await tablet.Update.LoadPackAsync("coast"), "somebody asks again");
            Assert(tablet.Installed.HasPack("coast") && !tablet.Installed.IsGivenUp("coast"), "it is here");
            tablet.Publish(4, "forest", "lake", "sea d");
            AssertOutcome(UpdateResult.Loaded, "with 1 new", await tablet.OpenAndRunAsync(), "and every update brings it");
            tablet.Play();
            Assert(tablet.Installed.HasPack("coast"), "as before");
        }

        private static async Task PackIsGivenUpBesideAnother(string temp)
        {
            var tablet = new Tablet(temp);
            tablet.Publish(2, "forest", "sea a", "sun x", "sand a");
            await tablet.OpenAndRunAsync();
            tablet.Play();
            await tablet.Update.LoadPackAsync("coast");
            await tablet.Update.LoadPackAsync("desert");
            await tablet.Update.GiveUpPackAsync("coast");
            AssertEqual("asked-packs.txt b2 note sand a sun x", tablet.Here(), "the desert needs the sun");
            Assert(tablet.Installed.HasPack("desert") && !tablet.Installed.HasPack("coast"), "and is whole");
            await tablet.Update.GiveUpPackAsync("desert");
            AssertEqual("asked-packs.txt b2 note", tablet.Here(), "now nobody needs it");
        }

        private static async Task PackIsGivenUpOnItsWay(string temp)
        {
            var tablet = new Tablet(temp);
            tablet.Publish(2, "forest", "sea a", "sea b");
            await tablet.OpenAndRunAsync();
            tablet.Play();
            tablet.Line.Trouble(Tablet.UrlOf("sea b"), 50, IsSilent);
            Task<UpdateOutcome> loading = tablet.Update.LoadPackAsync("coast");
            await Until(() => tablet.Here().Contains("sea a") && tablet.Line.Running == 1, "the first part");
            Task<bool> givenUp = tablet.Update.GiveUpPackAsync("coast");
            Task<UpdateOutcome> again = tablet.Update.LoadPackAsync("coast");
            Assert(await givenUp, "it is given up");
            AssertOutcome(UpdateResult.Failed, "was stopped", await loading, "the first who waited");
            AssertOutcome(UpdateResult.Loaded, "is here", await again, "who asks right after that begins anew");
            Assert(tablet.Installed.HasPack("coast"), "and keeps it");
            await tablet.Update.GiveUpPackAsync("coast");
            AssertEqual("asked-packs.txt b2 note", tablet.Here(), "nothing of it stays");
            AssertEqual(0, tablet.Installed.PacksToLoad.Count, "nobody wants it");
            await tablet.Update.StopAsync();
        }

        private static async Task PackIsGivenUpWhileContentComes(string temp)
        {
            var tablet = new Tablet(temp);
            tablet.Publish(2, "forest", "lake", "sea a");
            await tablet.OpenAndRunAsync();
            tablet.Play();
            await tablet.Update.LoadPackAsync("coast");
            string third = tablet.Publish(3, "forest", "hill", "sea b");
            tablet.Installed.Works();
            Task<UpdateOutcome> update = tablet.Update.RunAsync();
            await Until(() => tablet.Here().Contains("sea b"), "its new form"); // perhaps the update is over then, that is fine too
            await tablet.Update.GiveUpPackAsync("coast");
            AssertOutcome(UpdateResult.Loaded, "is here", await update, "the content comes all the same");
            Assert(!tablet.Here().Contains("sea"), "without the pack: " + tablet.Here());
            tablet.Open();
            AssertEqual(third, tablet.Installed.Chosen, "and is whole");
            Assert(!tablet.Installed.HasPack("coast"), "also at the next start");
        }

        private static async Task PackIsGivenUpInUse(string temp)
        {
            Tablet tablet = await WithPackInTwoFormsAsync(temp);
            string open = Path.GetFileName(tablet.PathOf("sea b"));
            tablet.Installed.IsInUse = file => file == open;
            await tablet.Update.GiveUpPackAsync("coast");
            AssertEqual("asked-packs.txt b2 lake note sea b", tablet.Here(), "somebody still reads that one");
            Assert(!tablet.Installed.HasPack("coast"), "but it is not here any more");
            tablet.Installed.FilesWereClosed();
            Assert(tablet.Here().Contains("sea b"), "it was another file");
            open = "none";
            tablet.Installed.FilesWereClosed();
            AssertEqual("asked-packs.txt b2 lake note", tablet.Here(), "now it is closed");

            tablet = await WithPackInTwoFormsAsync(temp);
            tablet.Installed.IsInUse = _ => true;
            await tablet.Update.GiveUpPackAsync("coast");
            Assert(tablet.Here().Contains("sea a sea b"), "all of it is open, and the app ends");
            tablet.Open();
            AssertEqual("asked-packs.txt b2 lake note", tablet.Here(), "the next start does it");

            tablet = await WithPackInTwoFormsAsync(temp);
            tablet.Installed.IsInUse = _ => true;
            await tablet.Update.GiveUpPackAsync("coast");
            AssertOutcome(UpdateResult.NothingNew, "is here", await tablet.Update.LoadPackAsync("coast"), "asked again before that");
            tablet.Installed.IsInUse = _ => false;
            tablet.Installed.FilesWereClosed();
            Assert(tablet.Installed.HasPack("coast"), "it stays");
        }

        private static async Task PackIsGivenUpAndLaterInTheApp(string temp)
        {
            var before = new Tablet(temp, true, "sea a");
            await before.OpenAndRunAsync();
            before.Play();
            await before.Update.LoadPackAsync("coast");
            Assert(await before.Update.GiveUpPackAsync("coast"), "the first app has it as a download");

            var tablet = new Tablet(temp, "sea a");
            Directory.CreateDirectory(tablet.Places.DownloadsFolder);
            File.Copy(Path.Combine(before.Places.DownloadsFolder, AskedPacks.FileName), Path.Combine(tablet.Places.DownloadsFolder, AskedPacks.FileName));
            await tablet.OpenAndRunAsync();
            tablet.Play();
            Assert(tablet.Installed.HasPack("coast") && !tablet.Installed.IsGivenUp("coast"), "the next one has it inside");

            string newer = tablet.Publish(2, "forest", "lake", "sea b");
            AssertOutcome(UpdateResult.Loaded, "is here", await tablet.OpenAndRunAsync(), "newer content comes");
            tablet.Play();
            AssertEqual(newer, tablet.Installed.Chosen, "and is taken");
            Assert(tablet.Installed.HasPack("coast") && tablet.Here().Contains("sea b"), "with the pack: " + tablet.Here());
            tablet.Asked();
            for (int start = 0; start < 2; start++)
            {
                AssertOutcome(UpdateResult.NothingNew, "is here", await tablet.OpenAndRunAsync(), "start " + start);
                tablet.Play();
                AssertEqual("pointer", tablet.Asked(), "nothing is loaded again, start " + start);
            }
        }

        private static async Task PackIsGivenUpUnfinished(string temp)
        {
            // The app ended while the pack came.
            var tablet = new Tablet(temp);
            tablet.Publish(2, "forest", "sea a", "sea b");
            await tablet.OpenAndRunAsync();
            tablet.Play();
            await tablet.Update.LoadPackAsync("coast");
            File.Move(tablet.PathOf("sea b"), tablet.PathOf("sea b") + ".part");
            Assert(await tablet.Update.GiveUpPackAsync("coast"), "it is given up");
            AssertEqual("asked-packs.txt b2 note", tablet.Here(), "nothing of it stays");

            // It ended while newer content came with the pack, and that content comes after the pack was given up.
            await tablet.Update.LoadPackAsync("coast");
            tablet.Publish(3, "forest", "sea c");
            File.WriteAllBytes(tablet.PathOf("sea c") + ".part", new byte[1000]);
            await tablet.Update.GiveUpPackAsync("coast");
            for (int start = 0; start < 3; start++)
            {
                await tablet.OpenAndRunAsync();
                tablet.Play();
            }
            AssertEqual("asked-packs.txt b3 note", tablet.Here(), "also not in its new form");
        }

        private static async Task PackOfTheAppStays(string temp)
        {
            var tablet = new Tablet(temp, "sea a");
            await tablet.OpenAndRunAsync();
            tablet.Play();
            Assert(tablet.Installed.HasPack("coast") && !tablet.Installed.CanGiveUpPack("coast"), "it lies inside of the app");
            tablet.Publish(2, "forest", "sea b");
            await tablet.OpenAndRunAsync();
            tablet.Play();
            Assert(tablet.Installed.SizeOfPack("coast") > 0, "now it is a download");
            Assert(!await tablet.Update.GiveUpPackAsync("coast") && tablet.Installed.HasPack("coast"), "and stays");
        }

        private static async Task PackIsDamaged(string temp)
        {
            var tablet = new Tablet(temp);
            string second = tablet.Publish(2, "forest", "lake", "sea a");
            await tablet.OpenAndRunAsync();
            tablet.Play();
            await tablet.Update.LoadPackAsync("coast");

            File.WriteAllBytes(tablet.PathOf("sea a"), new byte[7]); // cut off
            await tablet.OpenAndRunAsync();
            AssertEqual(second, tablet.Installed.Begin(), "the content is complete without it");
            AssertEqual("coast", string.Join(" ", tablet.Installed.PacksToLoad), "the pack is not here");
            AssertOutcome(UpdateResult.Loaded, "with 1 new", await tablet.Update.LoadPackAsync("coast"), "and comes again");

            // The app did not say that it works. The next start compares all files that are here, and the one after it loads.
            File.WriteAllBytes(tablet.PathOf("sea a"), new byte[Tablet.BytesOf("sea a").Length]);
            tablet.Open();
            Assert(!File.Exists(tablet.PathOf("sea a")), "damaged, with the right size");
            AssertEqual(second, tablet.Installed.Begin(), "the content is still the same");
            Assert(!await tablet.Installed.LookForDamageAsync(), "a pack that is not here is no damage");
        }

        private static async Task NothingNew(string temp)
        {
            var tablet = new Tablet(temp);
            var page = new Page();
            AssertOutcome(UpdateResult.NothingNew, "'" + tablet.InTheApp + "', and it is here", await tablet.OpenAndRunAsync(page), "the content of the app");
            AssertEqual("pointer", tablet.Asked(), "one request");
            AssertEqual("no folder", tablet.Here(), "nothing is written");
            AssertEqual(0, page.Told.Count, "the bar stands still while only the server is asked");
            Assert(tablet.Update.HasServerAnswered, "now it is known what is wanted");

            string second = tablet.Publish(2, "forest", "lake");
            await tablet.OpenAndRunAsync();
            tablet.Asked();
            AssertOutcome(UpdateResult.NothingNew, second, await tablet.OpenAndRunAsync(), "a downloaded content");
            AssertEqual("pointer", tablet.Asked(), "one request");
            AssertEqual(0L, (await tablet.Update.RunAsync()).Bytes, "and no byte of a content");
        }

        private static async Task OneChangedBundle(string temp)
        {
            var tablet = new Tablet(temp);
            string second = tablet.Publish(2, "forest", "lake"), third = tablet.Publish(3, "forest", "lake", "sea");
            tablet.Name(second);
            AssertOutcome(UpdateResult.Loaded, "'" + second + "' is here with 1 new bundle(s), this session takes it", await tablet.OpenAndRunAsync(), "the first download");
            AssertEqual("pointer b2 lake", tablet.Asked(), "the forest is in the app");

            tablet.Name(third);
            var page = new Page();
            UpdateOutcome outcome = await tablet.OpenAndRunAsync(page);
            AssertOutcome(UpdateResult.Loaded, third, outcome, "the next one");
            AssertEqual("pointer b3 sea", tablet.Asked(), "the lake is here");
            AssertEqual(third, tablet.Installed.Chosen, "the same session takes it");
            AssertEqual(third, tablet.Installed.Begin(), "really");
            long bytes = new FileInfo(Path.Combine(tablet.Places.DownloadsFolder, third)).Length + Tablet.BytesOf("sea").Length;
            AssertEqual(bytes, outcome.Bytes, "the catalog and the sea");
            Assert(page.Told.Count > 5 && page.Told[0] < 0.2f, "the bar moves with the bytes: " + string.Join(", ", page.Told));
            AssertEqual(1f, page.Told[page.Told.Count - 1], "up to its end");

            tablet.Publish(4, "forest", "sea");
            page = new Page();
            outcome = await tablet.OpenAndRunAsync(page);
            AssertOutcome(UpdateResult.Loaded, "with 0 new", outcome, "a content that only leaves something out");
            AssertEqual("pointer b4", tablet.Asked(), "nothing is missing for it");
            AssertEqual("1", string.Join(", ", page.Told), "there was nothing to wait for");
        }

        private static async Task NobodyIsAsked(string temp)
        {
            var tablet = new Tablet(temp);
            string second = tablet.Publish(2, "forest", "lake");
            tablet.Open();
            AssertOutcome(UpdateResult.NotAsked, "Nobody has asked", await tablet.Update.Loading, "before the first call");
            foreach (string origin in new[] { null, "" })
            {
                tablet.Options.Origin = origin;
                AssertOutcome(UpdateResult.NotAsked, "no server", await tablet.OpenAndRunAsync(), "without an address");
            }
            tablet.Options.Origin = "https://cdn";

            tablet.Options.Connection = () => DeviceConnection.None;
            AssertOutcome(UpdateResult.NoConnection, "no connection", await tablet.OpenAndRunAsync(), "in the car");
            tablet.Options.Connection = () => DeviceConnection.MobileData;
            AssertOutcome(UpdateResult.MobileData, "mobile data", await tablet.OpenAndRunAsync(), "it can cost money");
            Assert(!tablet.Update.HasServerAnswered, "so nothing is known about what is wanted");
            AssertEqual(" no folder " + tablet.InTheApp, tablet.Asked() + " " + tablet.Here() + " " + tablet.Installed.Chosen, "nobody was asked, nothing written, the content of the app is there");

            tablet.Options.MayUseMobileData = true;
            AssertOutcome(UpdateResult.Loaded, second, await tablet.OpenAndRunAsync(), "the parents allow it");
        }

        private static async Task SilentServer(string temp)
        {
            var tablet = new Tablet(temp);
            string second = tablet.Publish(2, "forest", "lake");
            tablet.Options.AnswerLimit = s_soon;
            tablet.Line.Trouble(Tablet.PointerUrl, 10, IsSilent);
            AssertOutcome(UpdateResult.NoAnswer, "did not come within 0", await tablet.OpenAndRunAsync(), "nothing comes");
            AssertEqual("pointer " + tablet.InTheApp, tablet.Asked() + " " + tablet.Installed.Chosen, "one request, and the content of the app is there");
            Assert(!tablet.Update.HasServerAnswered, "that was no answer");
            await Until(() => tablet.Line.Running == 0, "the end of the request");

            // The time in all counts here too.
            tablet.Options.AnswerLimit = s_never;
            tablet.Options.TotalLimit = s_soon;
            var answer = new TaskCompletionSource<bool>();
            tablet.Line.Trouble(Tablet.PointerUrl, 10, _ => answer.Task);
            AssertOutcome(UpdateResult.NotInTime, "The server has not answered after 0", await tablet.OpenAndRunAsync(), "the answer comes later");
            answer.SetResult(true);
            AssertOutcome(UpdateResult.Loaded, second, await tablet.Update.Loading, "but it comes");

            foreach (var nothing in new[] { TimeSpan.Zero, TimeSpan.FromMilliseconds(-1), TimeSpan.FromSeconds(-5) })
            {
                tablet = new Tablet(temp);
                second = tablet.Publish(2, "forest", "lake");
                tablet.Options.TotalLimit = nothing;
                AssertOutcome(UpdateResult.NotInTime, "The server has not answered", await tablet.OpenAndRunAsync(), "an app that does not wait at all");
                AssertOutcome(UpdateResult.Loaded, second, await tablet.Update.Loading, "it comes all the same");
            }

            // A pointer that is not there is the page of an error, and a hotel answers everything with its own.
            tablet = new Tablet(temp);
            tablet.Options.AppVersion = "1.1";
            AssertOutcome(UpdateResult.NoAnswer, "remote-catalog-pointer-1.1.txt", await tablet.OpenAndRunAsync(), "nobody has published for this version");
            tablet.Options.AppVersion = "1.0";
            tablet.Server.Put(Tablet.PointerUrl, Payload("<html><body>Welcome to our hotel</body></html>"));
            AssertOutcome(UpdateResult.NoAnswer, "names no catalog", await tablet.OpenAndRunAsync(), "a page of the hotel");
            AssertEqual("no folder", tablet.Here(), "nothing of that is kept");
        }

        private static async Task SlowServer(string temp)
        {
            var tablet = new Tablet(temp);
            string second = tablet.Publish(2, "forest", "lake", "river", "sea", "well", "tree", "rock", "cave");
            var goOn = new TaskCompletionSource<bool>();
            foreach (string bundle in new[] { "lake", "river", "sea", "well" }) tablet.Line.Trouble(Tablet.UrlOf(bundle), 50, _ => goOn.Task);
            int mostAtOnce = 0;
            foreach (string bundle in new[] { "rock", "cave" })
                tablet.Line.Trouble(Tablet.UrlOf(bundle), 50, _ => { mostAtOnce = Math.Max(mostAtOnce, tablet.Line.Running); return Task.Delay(5); });

            tablet.Options.TotalLimit = s_soon;
            var page = new Page();
            UpdateOutcome outcome = await tablet.OpenAndRunAsync(page);
            AssertOutcome(UpdateResult.NotInTime, "'" + second + "' is not here after 0", outcome, "it takes too long");
            Assert(outcome.Bytes > 4 * 50, "so much has come: " + outcome.Bytes);
            AssertEqual("pointer b2 lake river sea well", tablet.Asked(), "four at once");
            Assert(!tablet.Update.Loading.IsCompleted, "it goes on");
            AssertEqual(tablet.InTheApp, tablet.Installed.Begin(), "the app opens with what it has");
            tablet.Installed.Works();

            int told = page.Told.Count;
            goOn.SetResult(true);
            AssertOutcome(UpdateResult.Loaded, "with 7 new bundle(s), the next start takes it", await tablet.Update.Loading, "while somebody plays");
            AssertEqual(1, mostAtOnce, "the last ones come one after the other");
            AssertEqual(told, page.Told.Count, "the loading page is gone, nobody tells it anything");
            tablet.Asked();

            AssertOutcome(UpdateResult.NothingNew, second, await tablet.OpenAndRunAsync(), "the next start");
            AssertEqual("pointer " + second, tablet.Asked() + " " + tablet.Installed.Begin(), "has all of it");
        }

        private static async Task NothingToOpen(string temp)
        {
            var tablet = new Tablet(temp, hasContentInside: false);
            string first = tablet.Publish(1, "forest", "lake");
            tablet.Options.TotalLimit = TimeSpan.FromMilliseconds(1);
            tablet.Line.Trouble(Tablet.UrlOf("lake"), 50, _ => Task.Delay(100));
            AssertOutcome(UpdateResult.Loaded, first, await tablet.OpenAndRunAsync(), "it comes long after the time in all");
            AssertEqual(first, tablet.Installed.Chosen, "and this session takes it");

            // But a silent line does not hold it for ever, and neither does a silent server.
            tablet = new Tablet(temp, hasContentInside: false);
            first = tablet.Publish(1, "forest", "lake");
            tablet.Options.TotalLimit = TimeSpan.FromMilliseconds(1);
            tablet.Options.SilenceLimit = s_soon;
            for (int attempt = 0; attempt < 5; attempt++) tablet.Line.Trouble(Tablet.UrlOf("lake"), 50, IsSilent);
            AssertOutcome(UpdateResult.Failed, "'lake' stalled", await tablet.OpenAndRunAsync(), "the line stands still five times");
            AssertEqual("pointer b1 forest lake lake lake lake lake", tablet.Asked(), "that is often enough");
            Assert(tablet.Installed.Chosen == null, "there is nothing to open");

            tablet.Options.AnswerLimit = s_soon;
            tablet.Line.Trouble(Tablet.PointerUrl, 0, IsSilent);
            AssertOutcome(UpdateResult.NoAnswer, "did not come within 0", await tablet.Update.RunAsync(), "the server is silent now");
            AssertOutcome(UpdateResult.Loaded, first, await tablet.Update.RunAsync(), "somebody tries it again in the same session");
            AssertEqual("pointer pointer b1 lake", tablet.Asked(), "only the lake was missing");
            AssertEqual(first, tablet.Installed.Begin(), "now there is something to open");
        }

        private static async Task LineBreaksInABundle(string temp)
        {
            var tablet = new Tablet(temp);
            string second = tablet.Publish(2, "forest", "lake");
            tablet.Line.Trouble(Tablet.UrlOf("lake"), 50, LineBreaks);
            var page = new Page();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            tablet.Options.RetryPause = TimeSpan.FromMilliseconds(300);
            AssertOutcome(UpdateResult.Loaded, second, await tablet.OpenAndRunAsync(page), "the line breaks once");
            Assert(clock.ElapsedMilliseconds > 290, "a line needs a moment to come back: " + clock.Elapsed);
            tablet.Options.RetryPause = TimeSpan.FromMilliseconds(1);
            AssertEqual("pointer b2 lake lake", tablet.Asked(), "it comes the second time");
            AssertEqual("b2 lake note", tablet.Here(), "whole");

            string third = tablet.Publish(3, "lake", "river", "sea");
            for (int attempt = 0; attempt < 5; attempt++) tablet.Line.Trouble(Tablet.UrlOf("river"), 50, LineBreaks);
            UpdateOutcome outcome = await tablet.OpenAndRunAsync();
            AssertOutcome(UpdateResult.Failed, "'" + third + "' is not here, 1 of 2 new bundle(s) did not come. river: ", outcome, "it always breaks");
            Assert(outcome.Message.Contains("the line broke"), "it says why: " + outcome);
            AssertEqual(second, tablet.Installed.Chosen, "the app goes on with the last content");
            AssertEqual("b2 b3 lake note sea", tablet.Here(), "what has come stays");
            tablet.Asked();
            AssertOutcome(UpdateResult.Loaded, third, await tablet.OpenAndRunAsync(), "the next start");
            AssertEqual("pointer b3 river", tablet.Asked(), "loads only the rest");
        }

        private static async Task TroubleWithTheCatalog(string temp)
        {
            var tablet = new Tablet(temp);
            string second = tablet.Publish(2, "forest", "lake");
            string url = Tablet.UrlOfCatalog(second);
            for (int attempt = 0; attempt < 4; attempt++) tablet.Line.Trouble(url, 10, LineBreaks);
            AssertOutcome(UpdateResult.Loaded, second, await tablet.OpenAndRunAsync(), "the line breaks four times");
            AssertEqual("pointer b2 b2 b2 b2 b2 lake", tablet.Asked(), "it has the same patience as a bundle");

            tablet = new Tablet(temp);
            second = tablet.Publish(2, "forest", "lake");
            url = Tablet.UrlOfCatalog(second);
            for (int attempt = 0; attempt < 5; attempt++) tablet.Line.Trouble(url, 10, LineBreaks);
            AssertOutcome(UpdateResult.Failed, "'" + second + "' could not be loaded: the line broke", await tablet.OpenAndRunAsync(), "and five times");

            tablet.Asked();
            tablet.Options.CatalogLimit = s_soon;
            for (int attempt = 0; attempt < 2; attempt++) tablet.Line.Trouble(url, 10, IsSilent);
            AssertOutcome(UpdateResult.Loaded, second, await tablet.OpenAndRunAsync(), "it stands still twice");
            AssertEqual("pointer b2 b2 b2 lake", tablet.Asked(), "that is tried again too");

            tablet = new Tablet(temp);
            second = tablet.Publish(2, "forest", "lake");
            tablet.Server.Put(Tablet.UrlOfCatalog(second), Tablet.BytesOf("a page of the hotel"));
            AssertOutcome(UpdateResult.Failed, "other bytes than its name says", await tablet.OpenAndRunAsync(), "something else under its name");
            AssertEqual("no folder " + tablet.InTheApp, tablet.Here() + " " + tablet.Installed.Chosen, "nothing of it is kept");
        }

        private static async Task WrongBytes(string temp)
        {
            var tablet = new Tablet(temp);
            string second = tablet.Publish(2, "forest", "lake", "river");
            tablet.Server.Put(Tablet.UrlOf("lake"), Payload("a page of the hotel"));
            var clock = System.Diagnostics.Stopwatch.StartNew();
            AssertOutcome(UpdateResult.Failed, "lake: ", await tablet.OpenAndRunAsync(), "something else under the name of the lake");
            Assert(clock.Elapsed < TimeSpan.FromSeconds(4), "a child waits for this: " + clock.Elapsed);
            AssertEqual("pointer b2 lake river lake", tablet.Asked(), "one more attempt, wrong bytes seldom get better");
            AssertEqual("b2 river", tablet.Here(), "nothing of them is kept");
            AssertEqual(tablet.InTheApp, tablet.Installed.Begin(), "the app goes on with what it has");

            tablet.Server.Put(Tablet.UrlOf("lake"), Tablet.BytesOf("lake"));
            AssertOutcome(UpdateResult.Loaded, second, await tablet.OpenAndRunAsync(), "the owner has repaired it");
            AssertEqual("pointer b2 lake", tablet.Asked(), "the river had come");
        }

        private static async Task ForAnotherApp(string temp)
        {
            var tablet = new Tablet(temp);
            string other = tablet.Publish("2.0", "Android", 9, "forest", "lake");
            AssertOutcome(UpdateResult.Refused, "'" + other + "', which is made for another version", await tablet.OpenAndRunAsync(), "content for the next app");
            tablet.Name("readme.txt");
            AssertOutcome(UpdateResult.Refused, "'readme.txt', which is not the name of a catalog", await tablet.OpenAndRunAsync(), "something else");
            AssertEqual("pointer pointer", tablet.Asked(), "the name says it");

            other = tablet.Publish("1.0", "iOS", 3, "forest", "lake");
            AssertOutcome(UpdateResult.Refused, "'" + other + "' is made for iOS, and this is Android", await tablet.OpenAndRunAsync(), "it lies in the wrong folder");
            AssertEqual("pointer b3", tablet.Asked(), "only the catalog says it, so that one has to come");
            AssertEqual("no folder " + tablet.InTheApp, tablet.Here() + " " + tablet.Installed.Begin(), "nothing is kept of any of them");

            string silent = tablet.Publish("1.0", null, 4, "forest", "lake");
            AssertOutcome(UpdateResult.Loaded, silent, await tablet.OpenAndRunAsync(), "a catalog that does not say for what it is made");
        }

        private static async Task KnownByItsName(string temp)
        {
            var tablet = new Tablet(temp);
            string older = tablet.Publish(0, "forest", "lake"), second = tablet.Publish(2, "forest", "lake"), third = tablet.Publish(3, "forest", "river");
            tablet.Name(older);
            AssertOutcome(UpdateResult.TooOld, "'" + older + "', which is older than the content of the app", await tablet.OpenAndRunAsync(), "from before this app");
            tablet.Name(second);
            await tablet.OpenAndRunAsync();
            tablet.Installed.Begin();
            tablet.Installed.Works();
            tablet.Name(third);
            await tablet.OpenAndRunAsync();
            tablet.Installed.Begin();
            tablet.Asked();

            tablet.Name(second);
            AssertOutcome(UpdateResult.NothingNew, "'" + second + "', so the owner has gone back to it", await tablet.OpenAndRunAsync(), "he has seen his mistake");
            AssertEqual(second, tablet.Installed.Begin(), "the tablet goes back too");
            tablet.Installed.Fails(fileWasDamaged: false);
            AssertOutcome(UpdateResult.KnownAsBad, "'" + second + "', which has not worked", await tablet.OpenAndRunAsync(), "that one does not work either");
            AssertEqual("pointer pointer", tablet.Asked(), "a word of the server is enough for each of these");
        }

        private static async Task NoRoom(string temp)
        {
            var tablet = new Tablet(temp);
            string second = tablet.Publish(2, "forest", "lake", "river");
            tablet.Options.DiskSpace = new FakeDiskSpace { Free = Tablet.BytesOf("lake").Length + 10 };
            AssertOutcome(UpdateResult.NoRoom, "2 of 2 new bundle(s) did not come. lake: The missing content needs", await tablet.OpenAndRunAsync(), "one of them would fit");
            AssertEqual("pointer b2", tablet.Asked(), "but not both, so none is asked for");
            AssertEqual(tablet.InTheApp, tablet.Installed.Begin(), "the app goes on with what it has");

            // It gets full while they come. The reason of that is worth more than the one of the first bundle.
            tablet.Options.DiskSpace = new FakeDiskSpace();
            for (int attempt = 0; attempt < 5; attempt++) tablet.Line.Trouble(Tablet.UrlOf("lake"), 50, LineBreaks);
            tablet.Line.Trouble(Tablet.UrlOf("river"), 50, DiskIsFull);
            AssertOutcome(UpdateResult.NoRoom, "2 of 2 new bundle(s) did not come. river: The device is full", await tablet.OpenAndRunAsync(), "the other one has only a bad line");
            AssertEqual("b2", tablet.Here(), "no piece takes room");

            // Not even the catalog. A file stands where the folder should be.
            tablet = new Tablet(temp);
            second = tablet.Publish(2, "forest", "lake");
            File.WriteAllText(tablet.Places.DownloadsFolder, "");
            AssertOutcome(UpdateResult.NoRoom, "'" + second + "' cannot be kept", await tablet.OpenAndRunAsync(), "nothing can be written");
            AssertEqual("pointer b2", tablet.Asked(), "so no bundle is asked for");
        }

        private static async Task LeavesItsWiFi(string temp)
        {
            var tablet = new Tablet(temp);
            string second = tablet.Publish(2, "forest", "lake");
            var now = DeviceConnection.WiFi;
            int askedOutside = 0;
            tablet.Options.Connection = () =>
            {
                if (now == DeviceConnection.MobileData) askedOutside++;
                return now;
            };
            Task Leaves(CancellationToken stop)
            {
                now = DeviceConnection.MobileData;
                return LineBreaks(stop);
            }

            tablet.Line.Trouble(Tablet.UrlOf("lake"), 50, Leaves);
            AssertOutcome(UpdateResult.MobileData, "lake: The device is on mobile data", await tablet.OpenAndRunAsync(), "in the middle of the lake");
            AssertEqual("pointer b2 lake", tablet.Asked(), "it is not asked for again");
            AssertEqual(1, askedOutside, "and nobody waits for the Wi-Fi to come back");

            now = DeviceConnection.WiFi;
            tablet.Line.Trouble(Tablet.UrlOfCatalog(second), 10, Leaves);
            AssertOutcome(UpdateResult.MobileData, "'" + second + "' could not be loaded: The device is on mobile data", await tablet.OpenAndRunAsync(), "in the middle of the catalog");
            AssertEqual("pointer b2", tablet.Asked(), "nor is that one");

            now = DeviceConnection.WiFi;
            AssertOutcome(UpdateResult.Loaded, second, await tablet.OpenAndRunAsync(), "at home again");
        }

        private static async Task ConnectionComesBack(string temp)
        {
            var tablet = new Tablet(temp);
            string second = tablet.Publish(2, "forest", "lake");
            int away = 0;
            tablet.Options.Connection = () => away-- > 0 ? DeviceConnection.None : DeviceConnection.WiFi;
            tablet.Line.Trouble(Tablet.UrlOf("lake"), 50, stop => { away = 3; return LineBreaks(stop); });
            AssertOutcome(UpdateResult.Loaded, second, await tablet.OpenAndRunAsync(), "behind the next corner");
            AssertEqual("pointer b2 lake lake", tablet.Asked(), "nobody was asked without a connection");

            string third = tablet.Publish(3, "forest", "river");
            tablet.Line.Trouble(Tablet.UrlOf("river"), 50, stop => { away = int.MaxValue; return LineBreaks(stop); });
            AssertOutcome(UpdateResult.NoConnection, "'" + third + "' is not here, 1 of 1 new bundle(s) did not come. river: The device has no connection", await tablet.OpenAndRunAsync(), "it does not come back");
        }

        private static async Task FileGoesMeanwhile(string temp)
        {
            var tablet = new Tablet(temp);
            tablet.Publish(2, "forest", "lake");
            await tablet.OpenAndRunAsync();
            tablet.Asked();

            // The app has found out that the lake is damaged and has deleted it.
            string third = tablet.Publish(3, "forest", "lake", "river");
            Func<CancellationToken, Task> Deletes(string bundle) => _ => { File.Delete(tablet.PathOf(bundle)); return Task.CompletedTask; };
            tablet.Line.Trouble(Tablet.UrlOf("river"), 50, Deletes("lake"));
            var page = new Page();
            AssertOutcome(UpdateResult.Loaded, "'" + third + "' is here with 2 new bundle(s)", await tablet.OpenAndRunAsync(page), "the lake goes while the river comes");
            AssertEqual("pointer b3 river lake", tablet.Asked(), "the catalog has not gone");
            AssertEqual("b2 b3 lake note river", tablet.Here(), "all of it is here");

            // That does not go on for ever.
            string fourth = tablet.Publish(4, "lake", "river", "sea");
            tablet.Line.Trouble(Tablet.UrlOf("sea"), 50, Deletes("lake")).Trouble(Tablet.UrlOf("lake"), 50, Deletes("river"));
            AssertOutcome(UpdateResult.Failed, "'" + fourth + "' is not here, its files do not stay", await tablet.OpenAndRunAsync(), "then the river goes");
            AssertEqual("pointer b4 sea lake", tablet.Asked(), "twice is enough");
            AssertOutcome(UpdateResult.Loaded, fourth, await tablet.OpenAndRunAsync(), "the next start");
            AssertEqual("pointer b4 river", tablet.Asked(), "loads the rest");
        }

        private static async Task Cancelled(string temp)
        {
            foreach (string at in new[] { "the pointer", "the catalog", "a bundle" })
            {
                var tablet = new Tablet(temp);
                string second = tablet.Publish(2, "forest", "lake");
                using var cancelled = new CancellationTokenSource();
                string url = at == "the pointer" ? Tablet.PointerUrl : at == "the catalog" ? Tablet.UrlOfCatalog(second) : Tablet.UrlOf("lake");
                tablet.Line.Trouble(url, 10, async stop =>
                {
                    cancelled.Cancel();
                    try { await IsSilent(stop); }
                    finally { await Task.Delay(20); } // it needs a moment to stop
                });
                tablet.Open();
                Assert(await IsCancelled(tablet.Update.RunAsync(null, cancelled.Token)), "at " + at);
                Assert(tablet.Line.Running == 0 || at != "a bundle", "a bundle has stopped by then"); // the others are left alone, see TimedDownload
                AssertOutcome(UpdateResult.Failed, "stopped", await tablet.Update.Loading, "nobody hears of it, but it has an end: " + at);
                Assert(!tablet.Here().Contains(".part"), "no piece is left: " + tablet.Here());

                await Until(() => tablet.Line.Running == 0, "the end at " + at);
                tablet.Asked();
                Assert(await IsCancelled(tablet.Update.RunAsync(null, cancelled.Token)), "who is cancelled before");
                AssertEqual("", tablet.Asked(), "asks nobody");
                AssertOutcome(UpdateResult.Loaded, second, await tablet.Update.RunAsync(), "somebody else can go on after " + at);
            }
        }

        private static async Task StopsQuietly(string temp)
        {
            foreach (bool isStopped in new[] { false, true })
            {
                var tablet = new Tablet(temp);
                string second = tablet.Publish(2, "forest", "lake");
                tablet.Options.TotalLimit = s_soon;
                using var caller = new CancellationTokenSource();
                var goOn = new TaskCompletionSource<bool>();
                tablet.Line.Trouble(Tablet.UrlOf("lake"), 50, stop => Task.WhenAny(goOn.Task, IsSilent(stop)));
                tablet.Open();
                AssertEqual(UpdateResult.NotInTime, (await tablet.Update.RunAsync(null, caller.Token)).Result, "it goes on");
                caller.Cancel();
                Assert(!tablet.Update.Loading.IsCompleted, "that call is over, so its caller has no say any more");

                if (isStopped)
                {
                    await tablet.Update.StopAsync();
                    AssertOutcome(UpdateResult.Failed, "stopped", await tablet.Update.Loading, "the app closes the session");
                    AssertEqual("0 b2", tablet.Line.Running + " " + tablet.Here(), "nothing is running and no piece is left");
                }
                else
                {
                    goOn.SetResult(true);
                    AssertOutcome(UpdateResult.Loaded, second, await tablet.Update.Loading, "it comes to its end");
                }
            }
        }

        private static async Task SecondCall(string temp)
        {
            var tablet = new Tablet(temp);
            string second = tablet.Publish(2, "forest", "lake");
            tablet.Options.TotalLimit = s_soon;
            var goOn = new TaskCompletionSource<bool>();
            tablet.Line.Trouble(Tablet.UrlOf("lake"), 50, _ => goOn.Task);
            AssertEqual(UpdateResult.NotInTime, (await tablet.OpenAndRunAsync()).Result, "the first one gives up");

            tablet.Options.TotalLimit = s_never;
            var page = new Page();
            Task<UpdateOutcome> again = tablet.Update.RunAsync(page);
            goOn.SetResult(true);
            AssertOutcome(UpdateResult.Loaded, second, await again, "the second one waits for the same loading");
            AssertEqual("pointer b2 lake", tablet.Asked(), "nothing is asked for twice");
            Assert(page.Told.Count > 1 && page.Told[0] >= 0.5f, "its page moves from where the loading stands: " + string.Join(", ", page.Told));

            AssertOutcome(UpdateResult.NothingNew, second, await tablet.Update.RunAsync(), "a later one asks again");
            AssertEqual("pointer", tablet.Asked(), "because the server can name something else by now");
        }

        private static async Task LaterCall(string temp)
        {
            var tablet = new Tablet(temp);
            tablet.Publish(2, "forest", "lake");
            await tablet.OpenAndRunAsync(new Page());

            string third = tablet.Publish(3, "forest", "lake", "sea");
            var page = new Page();
            UpdateOutcome outcome = await tablet.Update.RunAsync(page);
            AssertOutcome(UpdateResult.Loaded, third, outcome, "the owner has published while the app runs");
            Assert(page.Told.Count > 5 && page.Told[0] < 0.2f, "its bar begins at the beginning: " + string.Join(", ", page.Told));
            AssertEqual(new FileInfo(Path.Combine(tablet.Places.DownloadsFolder, third)).Length + Tablet.BytesOf("sea").Length, outcome.Bytes, "nobody counts the lake again");

            tablet.Options.TotalLimit = s_soon;
            tablet.Line.Trouble(Tablet.PointerUrl, 10, IsSilent);
            outcome = await tablet.Update.RunAsync();
            AssertOutcome(UpdateResult.NotInTime, "The server has not answered", outcome, "and nobody speaks of the last content");
            AssertEqual(0L, outcome.Bytes, "or of its bytes");
            await tablet.Update.StopAsync();
        }

        private static async Task AfterTheBeginning(string temp)
        {
            var tablet = new Tablet(temp);
            string second = tablet.Publish(2, "forest", "lake");
            tablet.Open();
            tablet.Installed.Begin();
            AssertOutcome(UpdateResult.Loaded, "the next start takes it", await tablet.Update.RunAsync(), "the content of the app is in use");
            AssertEqual(tablet.InTheApp, tablet.Installed.Chosen, "and stays that");
            tablet.Open();
            AssertEqual(second, tablet.Installed.Chosen, "the next start");
        }

        private static async Task OddErrors(string temp)
        {
            var tablet = new Tablet(temp);
            string second = tablet.Publish(2, "forest", "lake");
            Task Breaks(CancellationToken _) => throw new InvalidOperationException("a mistake in the transport");
            tablet.Line.Trouble(Tablet.PointerUrl, 10, Breaks);
            AssertOutcome(UpdateResult.NoAnswer, "a mistake in the transport", await tablet.OpenAndRunAsync(), "at the pointer");
            for (int attempt = 0; attempt < 5; attempt++) tablet.Line.Trouble(Tablet.UrlOfCatalog(second), 10, Breaks);
            AssertOutcome(UpdateResult.Failed, "a mistake in the transport", await tablet.OpenAndRunAsync(), "at the catalog");
            for (int attempt = 0; attempt < 5; attempt++) tablet.Line.Trouble(Tablet.UrlOf("lake"), 10, Breaks);
            AssertOutcome(UpdateResult.Failed, "a mistake in the transport", await tablet.OpenAndRunAsync(), "at a bundle");
            tablet.Options.Connection = () => throw new InvalidOperationException("a mistake in the device");
            AssertOutcome(UpdateResult.Failed, "a mistake in the device", await tablet.OpenAndRunAsync(), "before all of them");
        }

        private sealed class BrokenPage : IProgress<float>
        {
            public int Told;

            public void Report(float fraction)
            {
                Told++;
                throw new InvalidOperationException("the bar is gone");
            }
        }

        private static async Task PageThrows(string temp)
        {
            var tablet = new Tablet(temp);
            string second = tablet.Publish(2, "forest", "lake", "river");
            var page = new BrokenPage();
            AssertOutcome(UpdateResult.Loaded, second, await tablet.OpenAndRunAsync(page), "the content is not to blame");
            AssertEqual("pointer b2 lake river", tablet.Asked(), "each once");
            AssertEqual("1 the bar is gone", page.Told + " " + s_errorsOfPages.Single().Message, "it is heard, once");

            tablet.Publish(3, "forest", "sea");
            var good = new Page();
            await tablet.Update.RunAsync(good);
            AssertEqual(1f, good.Told.Last(), "the page of the next call has a bar again");
            s_errorsOfPages.Clear();

            tablet.Options.PageHasFailed = null;
            try { tablet.Open(); }
            catch (ArgumentException) { return; }
            Assert(false, "nobody would hear of such an error");
        }

        private static async Task BrokenContent(string temp)
        {
            var tablet = new Tablet(temp);
            string second = tablet.Publish(2, "forest", "lake"), broken = tablet.Publish(3, "forest", "river");
            tablet.Name(second);
            await tablet.OpenAndRunAsync();
            tablet.Installed.Begin();
            tablet.Installed.Works();
            tablet.Installed.Sweep();

            tablet.Name(broken);
            for (int start = 0; start < 2; start++)
            {
                await tablet.OpenAndRunAsync();
                AssertEqual(broken, tablet.Installed.Begin(), "it is new, and it ends the app"); // no word that it works
            }
            tablet.Asked();
            for (int start = 0; start < 3; start++)
            {
                AssertOutcome(UpdateResult.KnownAsBad, broken, await tablet.OpenAndRunAsync(), "the third start and all later ones");
                AssertEqual(second, tablet.Installed.Begin(), "take the last content that has worked");
                tablet.Installed.Works();
                tablet.Installed.Sweep();
            }
            AssertEqual("pointer pointer pointer", tablet.Asked(), "nothing of the broken one is asked for again");
            AssertEqual("b2 lake note", tablet.Here(), "and its files are gone");
        }

        private static async Task OnTheCallersThread(string temp)
        {
            var tablet = new Tablet(temp);
            string second = tablet.Publish(2, "forest", "lake", "river", "sea", "well", "tree");
            var threads = new HashSet<int>();
            tablet.Options.Connection = () =>
            {
                lock (threads) threads.Add(Thread.CurrentThread.ManagedThreadId);
                return DeviceConnection.WiFi;
            };
            tablet.Options.Transport = new WatchedTransport(tablet.Line, threads);
            for (int i = 0; i < 2; i++) tablet.Line.Trouble(Tablet.UrlOf("lake"), 50, LineBreaks);
            AssertOutcome(UpdateResult.Loaded, second, await tablet.OpenAndRunAsync(), "all of it comes");
            AssertEqual("1 " + Thread.CurrentThread.ManagedThreadId, threads.Count + " " + string.Join(", ", threads), "Unity answers its main thread only");
        }

        /// <summary>Remembers on which threads it was asked. It is one of those that say nothing before the end.</summary>
        private sealed class WatchedTransport : IDownloadTransport
        {
            private readonly IDownloadTransport _inner;
            private readonly HashSet<int> _threads;

            public WatchedTransport(IDownloadTransport inner, HashSet<int> threads)
            {
                _inner = inner;
                _threads = threads;
            }

            public Task<byte[]> DownloadBytesAsync(string url, CancellationToken cancellationToken = default) =>
                Watched().DownloadBytesAsync(url, cancellationToken);

            public Task DownloadToFileAsync(string url, string destinationPath, CancellationToken cancellationToken = default) =>
                Watched().DownloadToFileAsync(url, destinationPath, cancellationToken);

            private IDownloadTransport Watched()
            {
                lock (_threads) _threads.Add(Thread.CurrentThread.ManagedThreadId);
                return _inner;
            }
        }
    }
}
