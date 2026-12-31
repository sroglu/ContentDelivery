using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PFound.ContentDelivery.Core;
using PFound.Compression;

namespace PFound.ContentDelivery.Core.Tests
{
    /// <summary>
    /// Standalone mono/csc runner for the pure-C# delivery core: catalog resolution + the
    /// download/verify/cache/retry orchestration, driven by an in-memory catalog, a FakeTransport,
    /// and a temp cache directory — no Unity, no network.
    /// </summary>
    internal static class Program
    {
        private static int s_passed;
        private static int s_failed;

        private static int Main()
        {
            var temp = Path.Combine(Path.GetTempPath(), "pf_content_tests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                Run("Catalog resolves address to asset and bundle", () => Catalog_Resolve());
                Run("Catalog AssetsWithLabel returns only tagged assets", () => Catalog_AssetsWithLabel());
                Run("GetPackClosure unions members deps-first + dedups + throws on unknown", () => Catalog_PackClosure());
                Run("ContentEnvironments resolves active + by-name origin and fails fast", () => Environments_Resolve());
                Run("PhasesUpTo is distinct ascending + AssetsInPhase slices exactly", () => Catalog_PhaseSlicing());
                Run("GetBundleClosure orders dependencies first", () => Closure_DepsFirst());
                Run("GetBundleClosure dedups shared dependencies", () => Closure_Dedup());
                Run("GetBundleClosure throws on cycle", () => Closure_Cycle());
                Run("GetBundleClosure throws on missing bundle", () => Closure_Missing());
                Run("A bundle has one name on the server, one among the downloads and one inside of the app", () => Places_Names());
                Run("A file beside the bundles is a bundle, a catalog or neither of them", () => Places_BundleOrCatalog());
                Run("A bundle is looked for in the app, then among the downloads, and is missing otherwise", () => Places_InThisOrder(temp));
                Run("What lies in the app is known from its own catalog, whatever a catalog of the server says", () => Places_OnlyTheAppKnowsWhatItHas(temp));
                Run("An app without content inside has only downloads", () => Places_NothingInTheApp(temp));
                Run("The catalog of the app says how large the files in it are, not the one of the server", () => Places_SizeInTheApp(temp));
                Run("EnsureBundle opens what the app has inside where it lies: nobody is asked and nothing is written", () => Ensure_OpensInTheApp(temp));
                Run("EnsureBundle fetches a Local bundle that this app does not have from the server", () => Ensure_LocalButNotInThisApp(temp));
                Run("EnsureBundle without a server says at once that the bundle is nowhere", () => Ensure_WithoutServer(temp));
                Run("EnsureBundle downloads, verifies and caches", () => Ensure_DownloadsAndCaches(temp));
                Run("EnsureBundle second call is a cache hit (no download)", () => Ensure_CacheHit(temp));
                Run("EnsureBundle reuses a pre-populated cache offline", () => Ensure_OfflineCache(temp));
                Run("EnsureBundle retries then succeeds", () => Ensure_RetrySucceeds(temp));
                Run("EnsureBundle fails after max attempts", () => Ensure_FailsAfterMax(temp));
                Run("EnsureBundle rejects a hash mismatch", () => Ensure_HashMismatch(temp));
                Run("EnsureBundle trusts a present cache file by its content-addressed name", () => Ensure_TrustsCacheByName(temp));
                Run("EnsureClosure provisions every bundle deps-first", () => Ensure_Closure(temp));
                Run("EnsureBundle decompresses an LZMA bundle + caches", () => Ensure_DecompressesLzmaBundle(temp));
                Run("EnsureBundle writes a plain bundle under another name until it is checked", () => Ensure_OtherNameUntilChecked(temp));
                Run("EnsureBundle: a line that breaks in the middle, once and always", () => Ensure_LineBreaks(temp));
                Run("EnsureBundle: wrong bytes, once and always", () => Ensure_WrongBytes(temp));
                Run("EnsureBundle: no room is told before the download, or as soon as the disk is full, and not tried again", () => Ensure_NoRoom(temp));
                Run("EnsureBundle: while something is in the way nobody is asked for a bundle", () => Ensure_Obstacle(temp));
                Run("EnsureBundle: the right bytes that are no archive are damaged, and neither too large nor worth a second attempt", () => Ensure_NoArchive(temp));
                Run("EnsureBundle: cancelled in the middle, it has stopped and leaves nothing", () => Ensure_CancelledInTheMiddle(temp));
                Run("EnsureBundle: what an earlier run has left is deleted and never used", () => Ensure_Leftovers(temp));
                Run("EnsureBundle: a file that somebody else puts there while the download runs is not touched", () => Ensure_SomebodyElseIsFaster(temp));
                Run("EnsureBundle: a transport that gives up by itself has failed and is not cancelled", () => Ensure_TransportGivesUp(temp));
                Run("EnsureBundle tells how much has arrived, also without a transport that can be watched", () => Ensure_TellsWhatArrives(temp));
                Run("The file of a transport gets its name when it is whole, and one that fails leaves nothing", () => TransportFile_WholeOrNothing(temp));
                Run("The free room is asked for the disk of the folder, and a full disk is known by its error", () => DiskSpace_OfTheFolder(temp));
                Run("LZMA round-trips empty + tiny inputs", () => Lzma_RoundTripEdge());
                Run("LZMA round-trips + compresses repetitive data", () => Lzma_RoundTripCompressible());
                Run("LZMA round-trips random (incompressible) data", () => Lzma_RoundTripRandom());
                Run("LZMA streams across the sliding-window wrap (> DictSize)", () => Lzma_WrapsWindow());
                Run("LZMA pooled decoders decompress concurrently + correctly", () => Lzma_PooledConcurrent());
                Run("Scheduler provisions all bundles (balanced) + reports progress", () => Scheduler_Balanced(temp));
                Run("Scheduler provisions all bundles (sequential)", () => Scheduler_Sequential(temp));
                Run("Scheduler retries transient failures within its budget", () => Scheduler_RetriesTransient(temp));
                Run("Scheduler disk-capacity precheck rejects an impossible total", () => Scheduler_DiskPrecheck(temp));
                Run("Scheduler retries corrupt bytes under the integrity budget then fails", () => Scheduler_IntegrityRetries(temp));
                Run("Scheduler stall watchdog abandons a hung attempt then succeeds", () => Scheduler_StallWatchdog(temp));
                Run("Scheduler feeds the speed meter Good/Bad classification", () => Scheduler_FeedsSpeedMeter(temp));
                Run("Scheduler counts the bytes on their way, up to their sum and never back", () => Scheduler_CountsBytes(temp));
                Run("Scheduler counts bundles for a loading bar when a size is not known", () => Scheduler_UnknownSizes(temp));
                Run("Scheduler names the bundles that failed and their last errors", () => Scheduler_NamesFailures(temp));
                Run("Scheduler downloads all that is missing or nothing when there is no room", () => Scheduler_NoRoom(temp));
                Run("Scheduler: what a run that was cut off has left is gone before the room is measured", () => Scheduler_LeftoversMakeRoom(temp));
                Run("Scheduler: a bundle that is on its way needs room only for the rest of it", () => Scheduler_RoomForTheRest(temp));
                Run("Scheduler: a cancelled run ends when all its downloads have stopped", () => Scheduler_Cancelled(temp));
                Run("Scheduler: a slow download is not a stalled one, and a stalled one has ended before the next attempt", () => Scheduler_StallIsSilence(temp));
                Run("Scheduler: a bundle that somebody else downloads is no stalled one as long as its bytes come", () => Scheduler_HearsTheOtherDownload(temp));
                Run("Scheduler: slowed down, it brings one bundle after the other, and what is on its way comes to its end", () => Scheduler_SlowsDown(temp));
                Run("Scheduler asks before each attempt whether something is in the way", () => Scheduler_Obstacle(temp));
                Run("The content of a catalog is downloaded, without what the app has inside, and the result names what failed", () => Content_OfACatalog(temp));
                Run("The content of a catalog comes pack by pack, each missing bundle once and after those that it needs", () => Content_InThisOrder(temp));
                Run("SpeedMeter raises only on Good/Bad transitions (direct rate)", () => SpeedMeter_DirectTransitions());
                Run("SpeedMeter cumulative sampling honours the check interval", () => SpeedMeter_IntervalGating());
                Run("DeferredUnloadQueue releases after the frame window", () => DeferredQueue_ReleasesAfterFrames());
                Run("DeferredUnloadQueue cancel prevents a pending release", () => DeferredQueue_CancelRevives());
                Run("DeferredUnloadQueue flush releases everything at once", () => DeferredQueue_Flush());
                Run("CatalogBinary round-trips bundles, assets, deps, flags + version", () => CatalogBinary_RoundTrips());
                Run("CatalogBinary rejects non-catalog bytes", () => CatalogBinary_RejectsBadMagic());
                Run("CatalogBinary says how large each bundle is, and reads files that do not say it", () => CatalogBinary_Sizes());
                Run("The hash of a catalog changes with every bundle and with their order", () => Catalog_ContentHash());
                Run("Scheduler asks the transport on its caller's thread only, several at a time, also for retries", () => Scheduler_StaysOnCallersThread(temp));
                Run("EnsureBundle checks and unpacks beside the caller's thread", () => Ensure_ChecksBesideTheCaller(temp));
                Run("EnsureBundle of one bundle by many at once fetches it once and fails nobody", () => Ensure_SameBundleAtOnce(temp));
                Run("EnsureBundle waits for the download that runs, and takes over when that one is cancelled", () => Ensure_TakesTurns(temp));
                Run("EnsureBundle of one bundle by many at once: an error reaches all, and the next request tries again", () => Ensure_ErrorReachesAll(temp));
                Run("EnsureBundle tells what arrives also to those who wait, on their own thread and until they leave", () => Ensure_TellsThoseWhoWait(temp));
                Run("CatalogCodec says of every damaged file that it is damaged", () => CatalogCodec_DamagedFile());
                Run("A downloaded catalog opens only with the bytes and the bundles it was built with", () => CatalogCodec_ChecksBothHashes());
                Run("A downloaded catalog gives its bundles file names and never a path", () => CatalogCodec_NamesNoPath());
                Run("A catalog name says its version, whatever its game and its hash look like", () => CatalogName_SaysItsVersion());
                Run("A catalog is newer by the version of the app first, then by its number", () => CatalogName_Order());
                Run("A leftover that cannot be deleted is told once for each file, with the reason", () => FileTrouble_ToldOnce(temp));
                Run("A download that fails is told with its own error, also when its piece cannot be deleted", () => TransportFile_StuckPiece(temp));
                Run("Each name of an unfinished file leads to the name of the finished one", () => UnfinishedFile_Names());
                Run("A pointer names a file in its folder and never a path", () => Pointer_NamesNoPath());
                Run("The apps of each version have a pointer of their own", () => Pointer_ForOneVersion());
                Run("Newest catalog is downloaded, then opened from the cache", () => Acquire_DownloadsThenOpensCached(temp));
                Run("Newest catalog is the one inside of the app: nothing is downloaded", () => Acquire_EmbeddedIsNewest(temp));
                Run("No answer, no file or a damaged file open the catalog inside of the app and say why", () => Acquire_FallsBackToEmbedded(temp));
                Run("The same failures stay failures when the app has no catalog inside", () => Acquire_FailsWithoutEmbedded(temp));
                Run("A damaged catalog in the cache is fetched again in the same start", () => Acquire_DamagedCopyHeals(temp));
                Run("A catalog that cannot be kept in the cache opens all the same", () => Acquire_CannotKeepTheCopy(temp));
                Run("A pointer with a path opens the catalog inside of the app and touches no file", () => Acquire_PathInPointer(temp));
                Run("Without a server address the catalog inside of the app opens and nobody is asked", () => Acquire_WithoutServer(temp));
                Run("A catalog older than the app is not taken, a newer one is", () => Acquire_OlderThanApp(temp));
                Run("A server that names no catalog is not asked for one", () => Acquire_ServerNamesNone(temp));
                Run("A page of the network is no catalog, also when it is JSON", () => Acquire_PageInsteadOfAnAnswer(temp));
                Run("Opening a catalog throws a cancellation by the caller and no other", () => Acquire_Cancellation(temp));
                Run("Two failures on the way to a catalog are both told", () => Acquire_TellsBothReasons(temp));
                Run("A silent server costs the start of an app a limited time, for the pointer and for the catalog", () => Acquire_TimeLimits(temp));
                Run("RankedList puts a later item before its equals, never before a lower rank", () => RankedList_Order());
                Run("FolderSweep keeps exactly the named files and folders and their .meta files", () => FolderSweep_KeepsOnlyNamed(temp));
                Run("A damaged bundle that does not open is deleted and fetched again, a whole one stays", () => DeleteDamaged_OnlyWrongBytes(temp));
                Run("A bundle that cannot be read is deleted too, but not when the app has too many files open", () => DeleteDamaged_NotReadable(temp));
                Run("A damaged bundle that cannot be deleted stays, and the reason is told", () => DeleteDamaged_NotDeletable(temp));
                Run("A deletion and a download that wait for each other keep their errors for themselves", () => DeleteDamaged_KeepsItsErrors(temp));
                Run("The bundles inside of the app are never deleted, and only a damaged one is called damaged", () => DeleteDamaged_NotInsideOfTheApp(temp));
                Run("SharedLoads: a hundred at once make one load, the last one closes it, once", () => SharedLoads_ManyAtOnce());
                Run("SharedLoads: an error reaches all, nothing is kept, the next request works", () => SharedLoads_ErrorReachesAll());
                Run("SharedLoads: what is not there is not kept", () => SharedLoads_NothingFound());
                Run("SharedLoads: given back while it loads is given back", () => SharedLoads_GivenBackWhileLoading());
                Run("SharedLoads: who holds two gives back one of them, by its reference a certain one", () => SharedLoads_OneOfTwo());
                Run("SharedLoads: nobody gives back more than he holds", () => SharedLoads_OnlyWhatIsHeld());
                Run("SharedLoads: an unused thing waits for its closing and can be asked for again", () => SharedLoads_ClosedLater());
                Run("SharedLoads: a load that fails is told once, before those who wait hear of it", () => SharedLoads_FailureIsToldOnce());
                Run("SharedLoads: what was cancelled or is not waited for any more has not failed", () => SharedLoads_NoFailure());
                Run("SharedLoads: what is set aside is loaded anew, and who holds it keeps it until he gives it back", () => SharedLoads_SetAside());
                Run("SharedLoads: what is set aside and not held is closed", () => SharedLoads_SetAsideUnused());
                Run("SharedLoads: a load that runs when others are set aside begins again, and nobody hears of the first one", () => SharedLoads_BeginsAgain());
                Run("SharedLoads: the load that begins again does not wait for the first one", () => SharedLoads_AnOldLoadThatHangs());
                Run("SharedLoads: who holds the old and the new one gives back the old one first, or all of them, or a certain one", () => SharedLoads_OldOneFirst());
                Run("GrowingPause: what happens in every frame is told ever more seldom, and each word counts the silent ones", () => GrowingPause_EveryFrame());
                Run("GrowingPause: each key has its own, and a new trouble is told at once", () => GrowingPause_Forgets());
                Run("ClosableWork: closing asks all work to stop, waits for the last of it and lets nothing new begin", () => ClosableWork_Closes());
                InstalledContentTests.RunAll(temp);
                ContentUpdateTests.RunAll(temp);
            }
            finally
            {
                Directory.Delete(temp, true);
            }

            Console.WriteLine();
            Console.WriteLine(s_failed == 0
                ? "ALL PASSED (" + s_passed + ")"
                : (s_passed + " passed, " + s_failed + " FAILED"));
            return s_failed == 0 ? 0 : 1;
        }

        // ---- tests -------------------------------------------------------------------------------

        private static void Catalog_Resolve()
        {
            var catalog = MakeCatalog();
            Assert(catalog.TryResolveAsset("ui/hud", out var asset), "address resolves");
            AssertEqual("bundle-ui", asset.Bundle, "asset bundle");
            AssertEqual("HUD", asset.AssetName, "asset name");
            Assert(!catalog.TryResolveAsset("nope", out _), "unknown address fails");
        }

        private static void Catalog_AssetsWithLabel()
        {
            var assets = new[]
            {
                new CatalogAsset { Address = "a", Bundle = "b", Labels = new[] { "ui", "boot" } },
                new CatalogAsset { Address = "b", Bundle = "b", Labels = new[] { "ui" } },
                new CatalogAsset { Address = "c", Bundle = "b" }, // no labels (default empty)
            };
            var catalog = new Catalog(Array.Empty<CatalogBundle>(), assets);

            var ui = new List<string>();
            foreach (var a in catalog.AssetsWithLabel("ui")) ui.Add(a.Address);
            ui.Sort();
            AssertEqual(2, ui.Count, "two assets tagged ui");
            AssertEqual("a", ui[0], "ui includes a");
            AssertEqual("b", ui[1], "ui includes b");

            var boot = new List<CatalogAsset>(catalog.AssetsWithLabel("boot"));
            AssertEqual(1, boot.Count, "one asset tagged boot");
            AssertEqual("a", boot[0].Address, "boot is a");

            AssertEqual(0, new List<CatalogAsset>(catalog.AssetsWithLabel("missing")).Count, "unknown label is empty");
            AssertEqual(0, new List<CatalogAsset>(catalog.AssetsWithLabel("UI")).Count, "label match is case-sensitive");
        }

        private static void Catalog_PackClosure()
        {
            // ui → shared, world → shared : the pack {ui, world} must provision shared once, deps-first.
            var bundles = new[]
            {
                new CatalogBundle { Name = "shared", Hash = "hs" },
                new CatalogBundle { Name = "ui", Hash = "hu", Dependencies = new[] { "shared" } },
                new CatalogBundle { Name = "world", Hash = "hw", Dependencies = new[] { "shared" } },
            };
            var packs = new[]
            {
                new CatalogPack { Name = "boot", Bundles = new[] { "ui", "world" } },
            };
            var catalog = new Catalog(bundles, Array.Empty<CatalogAsset>(), null, packs);

            Assert(catalog.TryGetPack("boot", out var boot), "pack resolves");
            AssertEqual(2, boot.Bundles.Length, "pack member count");

            var closure = catalog.GetPackClosure("boot");
            var names = new List<string>();
            foreach (var b in closure) names.Add(b.Name);
            AssertEqual(3, names.Count, "shared appears once across both members");
            AssertEqual(1, names.FindAll(n => n == "shared").Count, "shared deduped");
            Assert(names.IndexOf("shared") < names.IndexOf("ui"), "shared before ui (deps-first)");
            Assert(names.IndexOf("shared") < names.IndexOf("world"), "shared before world (deps-first)");

            AssertThrows<InvalidOperationException>(() => catalog.GetPackClosure("ghost"), "unknown pack throws");
        }

        private static void Environments_Resolve()
        {
            var origins = new[]
            {
                new KeyValuePair<string, string>("dev", "https://dev.cdn/content"),
                new KeyValuePair<string, string>("staging", "https://staging.cdn/content"),
                new KeyValuePair<string, string>("prod", "https://cdn/content"),
            };
            var env = new ContentEnvironments(origins, "staging");

            AssertEqual("staging", env.Active, "active env tracked");
            AssertEqual("https://staging.cdn/content", env.ResolveRemoteBaseUrl(), "active origin resolves");
            AssertEqual("https://cdn/content", env.ResolveRemoteBaseUrl("prod"), "by-name origin resolves");
            Assert(env.TryGetOrigin("dev", out var dev) && dev == "https://dev.cdn/content", "TryGetOrigin hit");
            Assert(!env.TryGetOrigin("qa", out _), "TryGetOrigin miss");
            AssertEqual(3, new List<string>(env.Names).Count, "all environments listed");

            AssertThrows<InvalidOperationException>(() => env.ResolveRemoteBaseUrl("qa"), "unknown env throws");
            // Fail-fast: an active environment that isn't configured is rejected at construction.
            AssertThrows<ArgumentException>(
                () => new ContentEnvironments(origins, "qa"), "active-not-configured rejected at ctor");
        }

        private static void Catalog_PhaseSlicing()
        {
            var assets = new[]
            {
                new CatalogAsset { Address = "boot", Bundle = "b", Phase = 0 },     // Essential
                new CatalogAsset { Address = "hud",  Bundle = "b", Phase = 100 },   // Early
                new CatalogAsset { Address = "hud2", Bundle = "b", Phase = 100 },   // Early (same phase)
                new CatalogAsset { Address = "lvl",  Bundle = "b", Phase = 200 },   // Standard
                new CatalogAsset { Address = "cosmo", Bundle = "b", Phase = 300 },  // Deferred (above the cap)
            };
            var catalog = new Catalog(new[] { new CatalogBundle { Name = "b", Hash = "h" } }, assets);

            var phases = new List<int>(catalog.PhasesUpTo(200));
            AssertEqual(3, phases.Count, "distinct phases up to Standard (Deferred excluded)");
            AssertEqual(0, phases[0], "ascending: Essential first");
            AssertEqual(100, phases[1], "ascending: Early second");
            AssertEqual(200, phases[2], "ascending: Standard third");

            AssertEqual(2, new List<CatalogAsset>(catalog.AssetsInPhase(100)).Count, "two assets at Early exactly");
            AssertEqual(1, new List<CatalogAsset>(catalog.AssetsInPhase(0)).Count, "one asset at Essential exactly");
            AssertEqual(0, new List<CatalogAsset>(catalog.AssetsInPhase(150)).Count, "no asset at an unused phase value");
        }

        private static void Closure_DepsFirst()
        {
            var catalog = MakeCatalog();
            var closure = catalog.GetBundleClosure("bundle-ui");
            // bundle-ui depends on bundle-shared → shared must come first
            AssertEqual(2, closure.Count, "closure size");
            AssertEqual("bundle-shared", closure[0].Name, "dependency first");
            AssertEqual("bundle-ui", closure[1].Name, "dependent last");
        }

        private static void Closure_Dedup()
        {
            var bundles = new[]
            {
                new CatalogBundle { Name = "a", Hash = "ha", Dependencies = new[] { "c" } },
                new CatalogBundle { Name = "b", Hash = "hb", Dependencies = new[] { "c" } },
                new CatalogBundle { Name = "root", Hash = "hr", Dependencies = new[] { "a", "b" } },
                new CatalogBundle { Name = "c", Hash = "hc" },
            };
            var catalog = new Catalog(bundles, Array.Empty<CatalogAsset>());
            var closure = catalog.GetBundleClosure("root");
            AssertEqual(4, closure.Count, "shared dep appears once");
            AssertEqual("c", closure[0].Name, "shared dep first");
            AssertEqual("root", closure[closure.Count - 1].Name, "root last");
        }

        private static void Closure_Cycle()
        {
            var bundles = new[]
            {
                new CatalogBundle { Name = "x", Hash = "hx", Dependencies = new[] { "y" } },
                new CatalogBundle { Name = "y", Hash = "hy", Dependencies = new[] { "x" } },
            };
            var catalog = new Catalog(bundles, Array.Empty<CatalogAsset>());
            AssertThrows<InvalidOperationException>(() => catalog.GetBundleClosure("x"), "cycle throws");
        }

        private static void Closure_Missing()
        {
            var bundles = new[] { new CatalogBundle { Name = "x", Hash = "hx", Dependencies = new[] { "ghost" } } };
            var catalog = new Catalog(bundles, Array.Empty<CatalogAsset>());
            AssertThrows<InvalidOperationException>(() => catalog.GetBundleClosure("x"), "missing dep throws");
        }

        // ---- where a bundle is ---------------------------------------------------------------------

        // The folder of an app on Android, in which .NET finds nothing.
        private const string Package = "jar:file:///data/app/game/base.apk!/assets/PFoundContent/AssetBundles/Android";

        private static Catalog CatalogOf(params CatalogBundle[] bundles) => new Catalog(bundles, Array.Empty<CatalogAsset>());

        private static void Places_Names()
        {
            var plain = new CatalogBundle { Name = "plain", Hash = "a1", UncompressedHash = "a1" };
            var packed = new CatalogBundle { Name = "packed", Hash = "b2", UncompressedHash = "c3", Compression = BundleCompression.Lzma };
            var early = new CatalogBundle { Name = "early", Hash = "d4" }; // a catalog that names only one hash

            string All(Func<CatalogBundle, string> name) => name(plain) + " " + name(packed) + " " + name(early);
            AssertEqual("a1 b2 d4", All(AssetBundleLayout.NameOnServer), "the bytes that are sent, in a catalog without folders");
            AssertEqual("a1 c3 d4", All(AssetBundleLayout.NameOfDownload), "the bytes that Unity opens");
            AssertEqual("a1.bundle c3.bundle d4.bundle", All(AssetBundleLayout.NameInTheApp), "the same with the ending that Android leaves alone");

            foreach (var (folder, name, onServer) in new[]
            {
                ("Seaside", "Camp_Seaside_media", "Seaside/Camp_Seaside_media_b2"),
                ("cards", "cards/fox 1", "cards/cards-fox-1_b2"), // of a group that packs every entry separately
                ("Göl & Sea", "été?#%", "G-l---Sea/-t----_b2"),
                ("Places/Forest", "Camp_Forest", "Places/Forest/Camp_Forest_b2"),
                ("../..", "..", "-./-./-._b2"), // nobody leads the app out of the folder of its server
            })
            {
                packed.Folder = folder;
                packed.Name = name;
                AssertEqual(onServer, AssetBundleLayout.NameOnServer(packed), "a person finds it");
                AssertEqual(Uri.EscapeDataString(onServer).Replace("%2F", "/"), onServer, "and it can stand in an address as it is");
                AssertEqual("c3 c3.bundle", AssetBundleLayout.NameOfDownload(packed) + " " + AssetBundleLayout.NameInTheApp(packed), "a device has no folders");
            }
            AssertEqual("Catalogs/catalog_a.lzma", AssetBundleLayout.CatalogOnServer("catalog_a.lzma"), "the catalogs have a folder of their own");
        }

        private static void Places_BundleOrCatalog()
        {
            foreach (var (name, isBundle, isCatalog) in new[]
            {
                ("00112233aabbccdd", true, false), ("00112233aabbccdd.bundle", true, false), ("00112233aabbccdd.bundle.meta", false, false),
                ("catalog_camp_v1.0_b7_prod_70.lzma", false, true), ("Catalog.JSON", false, true), ("the_catalog", true, false),
                (AssetBundleLayout.EmbeddedCatalogPointerFileName, false, false), (AssetBundleLayout.RemoteCatalogPointerFileName, false, false),
            })
            {
                AssertEqual(isBundle, AssetBundleLayout.IsShippableBundle(name), "is a bundle: " + name);
                AssertEqual(isBundle, AssetBundleLayout.IsShippableBundle("catalog/" + name), "wherever it lies: " + name);
                AssertEqual(isCatalog, AssetBundleLayout.IsCatalog(name), "is a catalog: " + name);
            }
        }

        private static void Places_InThisOrder(string root)
        {
            string downloads = Path.Combine(Fresh(root), "not there yet");
            var inside = new CatalogBundle { Name = "inside", Hash = "a1", Local = true };
            var remote = new CatalogBundle { Name = "remote", Hash = "b2", UncompressedHash = "c3", Compression = BundleCompression.Lzma };
            var places = new BundlePlaces(CatalogOf(inside, remote), Package, downloads);

            AssertEqual(BundlePlace.InTheApp, places.Find(inside, out string path), "the app has it");
            AssertEqual(Package + "/a1.bundle", path, "and it is opened there");
            AssertEqual(BundlePlace.Missing, places.Find(remote, out path), "nobody has it");
            AssertEqual(Path.Combine(downloads, "c3"), path, "there its download goes");
            Assert(places.IsMissing(remote) && !places.IsMissing(inside), "the short question has the same answer");
            Assert(!Directory.Exists(downloads), "a question makes no folder");

            Directory.CreateDirectory(downloads);
            File.WriteAllText(Path.Combine(downloads, "b2"), "as it was sent");
            File.WriteAllText(Path.Combine(downloads, "c3.part"), "half a bun");
            Assert(places.IsMissing(remote), "only the finished file counts");
            File.WriteAllText(path, "as Unity opens it");
            AssertEqual(BundlePlace.Downloaded, places.Find(remote, out string found), "now it is there");
            AssertEqual(path, found, "where the download was to go");
            Assert(!places.IsMissing(remote) && !places.IsInTheApp(remote), "but not in the app");

            File.WriteAllText(Path.Combine(downloads, "a1"), "a copy");
            places.Find(inside, out path);
            AssertEqual(Package + "/a1.bundle", path, "the app comes first");
        }

        private static void Places_OnlyTheAppKnowsWhatItHas(string root)
        {
            var places = new BundlePlaces(
                CatalogOf(new CatalogBundle { Name = "menu", Hash = "a1", Local = true }, new CatalogBundle { Name = "forest", Hash = "b2" }),
                Package, Fresh(root));

            // The catalogs of the server name bundles for a newer app. This app is older.
            Assert(places.IsMissing(new CatalogBundle { Name = "menu", Hash = "a2", Local = true }), "it has changed since");
            Assert(places.IsMissing(new CatalogBundle { Name = "lake", Hash = "c3", Local = true }), "it is new since");
            Assert(places.IsMissing(new CatalogBundle { Name = "forest", Hash = "b2", Local = true }), "newer apps have it inside, this one has not");
            Assert(places.IsInTheApp(new CatalogBundle { Name = "menu", Hash = "a1" }), "newer apps have it no longer inside, this one has");
            Assert(places.IsInTheApp(new CatalogBundle { Name = "start", Hash = "a1", Local = true }), "the bytes count and not the name");
        }

        private static void Places_NothingInTheApp(string root)
        {
            var bundle = new CatalogBundle { Name = "menu", Hash = "a1", Local = true };
            string downloads = Fresh(root);
            foreach (var places in new[] { new BundlePlaces(downloads), new BundlePlaces(null, Package, downloads) })
            {
                Assert(!places.IsInTheApp(bundle) && places.IsMissing(bundle), "no catalog says that it is inside");
                places.Find(bundle, out string path);
                AssertEqual(Path.Combine(downloads, "a1"), path, "so it has to be downloaded");
            }
            AssertThrows<ArgumentNullException>(() => new BundlePlaces(null), "without a folder nobody can download");
            AssertThrows<ArgumentNullException>(() => new BundlePlaces(CatalogOf(bundle), null, downloads), "who has bundles inside says where");
        }

        private static void Places_SizeInTheApp(string root)
        {
            var stored = new CatalogBundle { Name = "forest", Hash = "a1", UncompressedHash = "a1", Local = true, SizeBytes = 500 };
            var other = new CatalogBundle { Name = "lake", Hash = "b1", UncompressedHash = "b1", SizeBytes = 70 };
            var places = new BundlePlaces(CatalogOf(stored, other), Package, Fresh(root));

            // The same bundle, and the group is only on the server by now: packed for the way it is smaller.
            var packed = new CatalogBundle { Name = "forest", Hash = "a2", UncompressedHash = "a1", Compression = BundleCompression.Lzma, SizeBytes = 200 };
            foreach (var bundle in new[] { stored, packed })
                AssertEqual("True 500", places.TryGetSizeInTheApp(bundle, out long bytes) + " " + bytes, "of the file that lies there");
            Assert(!places.TryGetSizeInTheApp(other, out _), "it is not there");
        }

        private static void Ensure_OpensInTheApp(string root)
        {
            string downloads = Path.Combine(Fresh(root), "downloads");
            var server = new FakeTransport();
            var bundles = PublishWithSizes(server, 100, 200);
            bundles[0].Local = bundles[1].Local = true;
            var places = new BundlePlaces(CatalogOf(bundles.ToArray()), Package, downloads);
            var provisioner = new BundleProvisioner(server, places, "https://cdn/", diskSpace: new FakeDiskSpace { Free = 0 });

            AssertEqual(Package + "/" + bundles[0].Hash + ".bundle", Wait(provisioner.EnsureBundleAsync(bundles[0])), "there it is opened");
            var progress = new Heard<SchedulerProgress>();
            var result = OneThread.Run(() => new DownloadScheduler(provisioner).ProvisionAsync(bundles, progress));
            AssertEqual("2 0", result.Succeeded + " " + result.Failed, "a device without any room can open them");
            AssertEqual(1f, progress.All[progress.All.Count - 1].Fraction, "and the bar is full");
            AssertEqual(0, server.Calls, "nobody is asked");
            Assert(!Directory.Exists(downloads), "and nothing is written, not even a folder");
        }

        private static void Ensure_LocalButNotInThisApp(string root)
        {
            string downloads = Fresh(root);
            var server = new FakeTransport();
            var yesterday = PublishWithSizes(server, 100)[0];
            var today = PublishWithSizes(server, 100, 200)[1];
            yesterday.Local = today.Local = true;
            var provisioner = new BundleProvisioner(server, new BundlePlaces(CatalogOf(yesterday), Package, downloads), "https://cdn/");

            AssertEqual(Path.Combine(downloads, today.Hash), Wait(provisioner.EnsureBundleAsync(today)), "it is a download like any other");
            AssertEqual(1, server.Calls, "from the server");
            AssertEqual(today.Hash, FilesIn(downloads), "and stays");
            Wait(provisioner.EnsureBundleAsync(today));
            AssertEqual(1, server.Calls, "for the next time");
        }

        private static void Ensure_WithoutServer(string root)
        {
            string downloads = Fresh(root);
            var bundle = new CatalogBundle { Name = "forest", Hash = "a1", Local = true };
            foreach (string address in new[] { null, "", new RemoteContentConfig("", "Android", null).ResolveContentUrl() })
            {
                var line = new FakeTransport();
                var provisioner = new BundleProvisioner(line, new BundlePlaces(downloads), address);
                var error = Catch<ContentDeliveryException>(() => Wait(provisioner.EnsureBundleAsync(bundle)), "it is nowhere");
                Assert(!error.Retryable && error.Message.Contains("'forest'") && error.Message.Contains("no server address"), "the reason, and not: " + error.Message);

                var scheduler = new DownloadScheduler(provisioner, new DownloadSchedulerOptions { RetryBackoff = TimeSpan.FromHours(1) });
                AssertEqual(1, OneThread.Run(() => scheduler.ProvisionAsync(new[] { bundle })).Failed, "a preload does not wait for another attempt");
                AssertEqual(0, line.Calls, "and nobody is asked");
            }

            File.WriteAllText(Path.Combine(downloads, "a1"), "from the time when there was one");
            Wait(new BundleProvisioner(new FakeTransport(), new BundlePlaces(downloads), "").EnsureBundleAsync(bundle)); // what is here opens
        }

        private static void Ensure_DownloadsAndCaches(string root)
        {
            var dir = Fresh(root);
            byte[] payload = Payload("hello-bundle");
            string hash = ContentHash.Compute(payload);
            var bundle = new CatalogBundle { Name = "b", Hash = hash };
            var transport = new FakeTransport();
            transport.Put(Url(hash), payload);
            var provisioner = new BundleProvisioner(transport, new BundlePlaces(dir), "https://cdn/");

            string path = Wait(provisioner.EnsureBundleAsync(bundle));
            Assert(File.Exists(path), "cache file written");
            AssertEqual(hash, ContentHash.ComputeFile(path), "cached content matches hash");
            AssertEqual(1, transport.Calls, "downloaded once");
        }

        private static void Ensure_CacheHit(string root)
        {
            var dir = Fresh(root);
            byte[] payload = Payload("cache-hit");
            string hash = ContentHash.Compute(payload);
            var bundle = new CatalogBundle { Name = "b", Hash = hash };
            var transport = new FakeTransport();
            transport.Put(Url(hash), payload);
            var provisioner = new BundleProvisioner(transport, new BundlePlaces(dir), "https://cdn/");

            Wait(provisioner.EnsureBundleAsync(bundle));
            Wait(provisioner.EnsureBundleAsync(bundle));
            AssertEqual(1, transport.Calls, "second call served from cache");
        }

        private static void Ensure_OfflineCache(string root)
        {
            var dir = Fresh(root);
            byte[] payload = Payload("offline");
            string hash = ContentHash.Compute(payload);
            File.WriteAllBytes(Path.Combine(dir, hash), payload); // pre-populate cache
            var bundle = new CatalogBundle { Name = "b", Hash = hash };
            var transport = new FakeTransport(); // nothing registered → would throw if hit
            var provisioner = new BundleProvisioner(transport, new BundlePlaces(dir), "https://cdn/");

            string path = Wait(provisioner.EnsureBundleAsync(bundle));
            Assert(File.Exists(path), "served from pre-populated cache");
            AssertEqual(0, transport.Calls, "no download when cache valid");
        }

        private static void Ensure_RetrySucceeds(string root)
        {
            var dir = Fresh(root);
            byte[] payload = Payload("flaky");
            string hash = ContentHash.Compute(payload);
            var bundle = new CatalogBundle { Name = "b", Hash = hash };
            var transport = new FakeTransport { FailFirst = 2 };
            transport.Put(Url(hash), payload);
            var provisioner = new BundleProvisioner(transport, new BundlePlaces(dir), "https://cdn/", maxAttempts: 3);

            string path = Wait(provisioner.EnsureBundleAsync(bundle));
            Assert(File.Exists(path), "succeeds on third attempt");
            AssertEqual(3, transport.Calls, "two failures then success");
        }

        private static void Ensure_FailsAfterMax(string root)
        {
            var dir = Fresh(root);
            byte[] payload = Payload("never");
            string hash = ContentHash.Compute(payload);
            var bundle = new CatalogBundle { Name = "b", Hash = hash };
            var transport = new FakeTransport { FailFirst = 99 };
            transport.Put(Url(hash), payload);
            var provisioner = new BundleProvisioner(transport, new BundlePlaces(dir), "https://cdn/", maxAttempts: 3);

            AssertThrows<ContentDeliveryException>(() => Wait(provisioner.EnsureBundleAsync(bundle)), "gives up after max");
            AssertEqual(3, transport.Calls, "tried exactly maxAttempts times");
        }

        private static void Ensure_HashMismatch(string root)
        {
            var dir = Fresh(root);
            var bundle = new CatalogBundle { Name = "b", Hash = "expected-hash-that-wont-match" };
            var transport = new FakeTransport();
            transport.Put(Url(bundle.Hash), Payload("wrong-bytes"));
            var provisioner = new BundleProvisioner(transport, new BundlePlaces(dir), "https://cdn/", maxAttempts: 2);

            AssertThrows<ContentDeliveryException>(() => Wait(provisioner.EnsureBundleAsync(bundle)), "mismatch rejected");
            Assert(!File.Exists(Path.Combine(dir, bundle.Hash)), "corrupt bytes not cached");
        }

        private static void Ensure_TrustsCacheByName(string root)
        {
            var dir = Fresh(root);
            byte[] real = Payload("real");
            string hash = ContentHash.Compute(real);
            // A file present under its content-addressed name is trusted as-is: the per-launch re-hash of large
            // bundles was deliberately dropped (atomic writes already guarantee a present file is complete), so
            // the provisioner serves it without touching the network or re-hashing.
            File.WriteAllBytes(Path.Combine(dir, hash), Payload("stale-but-present"));
            var bundle = new CatalogBundle { Name = "b", Hash = hash };
            var transport = new FakeTransport();
            transport.Put(Url(hash), real); // available — but must NOT be used
            var provisioner = new BundleProvisioner(transport, new BundlePlaces(dir), "https://cdn/");

            string path = Wait(provisioner.EnsureBundleAsync(bundle));
            Assert(File.Exists(path), "present cache file is served");
            AssertEqual(0, transport.Calls, "trusted by content-addressed name → no re-download, no re-hash");
        }

        private static void Ensure_Closure(string root)
        {
            var dir = Fresh(root);
            byte[] sharedBytes = Payload("shared");
            byte[] uiBytes = Payload("ui");
            string sharedHash = ContentHash.Compute(sharedBytes);
            string uiHash = ContentHash.Compute(uiBytes);
            var bundles = new[]
            {
                new CatalogBundle { Name = "bundle-shared", Hash = sharedHash },
                new CatalogBundle { Name = "bundle-ui", Hash = uiHash, Dependencies = new[] { "bundle-shared" } },
            };
            var catalog = new Catalog(bundles, Array.Empty<CatalogAsset>());
            var transport = new FakeTransport();
            transport.Put(Url(sharedHash), sharedBytes);
            transport.Put(Url(uiHash), uiBytes);
            var provisioner = new BundleProvisioner(transport, new BundlePlaces(dir), "https://cdn/");

            var paths = Wait(provisioner.EnsureClosureAsync(catalog.GetBundleClosure("bundle-ui")));
            AssertEqual(2, paths.Count, "both bundles provisioned");
            AssertEqual(2, transport.Calls, "each bundle downloaded once");
            foreach (var p in paths) Assert(File.Exists(p), "closure file exists");
        }

        // ---- fixtures ----------------------------------------------------------------------------

        private static Catalog MakeCatalog()
        {
            var bundles = new[]
            {
                new CatalogBundle { Name = "bundle-shared", Hash = "h-shared" },
                new CatalogBundle { Name = "bundle-ui", Hash = "h-ui", Dependencies = new[] { "bundle-shared" } },
            };
            var assets = new[]
            {
                new CatalogAsset { Address = "ui/hud", Bundle = "bundle-ui", AssetName = "HUD", Phase = 0 },
            };
            return new Catalog(bundles, assets);
        }

        private static string Url(string hash) => "https://cdn/" + hash;
        internal static byte[] Payload(string s) => System.Text.Encoding.UTF8.GetBytes(s);

        /// <summary>Nobody can make or delete files in it until this is disposed.</summary>
        internal sealed class ReadOnlyFolder : IDisposable
        {
            private readonly string _folder;

            public ReadOnlyFolder(string folder)
            {
                _folder = folder;
                File.SetAttributes(folder, FileAttributes.ReadOnly);
            }

            public void Dispose() => File.SetAttributes(_folder, FileAttributes.Normal);
        }

        private static string Fresh(string root)
        {
            var dir = Path.Combine(root, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        /// <summary>
        /// In-memory transport: a url→bytes map, a call counter, optional N-failures-first, optional N-hangs-first
        /// (each hangs until the token cancels — the stall watchdog), and a global corrupt-bytes toggle.
        /// </summary>
        internal sealed class FakeTransport : IDownloadTransport
        {
            private readonly Dictionary<string, byte[]> _content = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            public readonly ConcurrentQueue<string> Asked = new ConcurrentQueue<string>(); // the addresses, in this order
            public int Calls;
            public int FailFirst;
            public int HangFirst;
            public int CorruptFirst; // the first so many times return bytes that will NOT match the expected hash
            public bool Corrupt;     // always

            public void Put(string url, byte[] bytes) => _content[url] = bytes;

            public async Task<byte[]> DownloadBytesAsync(string url, CancellationToken cancellationToken = default)
            {
                int call = Interlocked.Increment(ref Calls);
                Asked.Enqueue(url);
                if (call <= HangFirst) await Task.Delay(System.Threading.Timeout.Infinite, cancellationToken);
                if (call <= FailFirst) throw new IOException("simulated transient failure");
                if (Corrupt || call <= CorruptFirst) return Payload("corrupt-bytes-that-will-not-match-" + call);
                if (!_content.TryGetValue(url, out var bytes)) throw new IOException("404 " + url);
                return bytes;
            }

            public async Task DownloadToFileAsync(string url, string destinationPath, CancellationToken cancellationToken = default) =>
                File.WriteAllBytes(destinationPath, await DownloadBytesAsync(url, cancellationToken));
        }

        /// <summary>
        /// A server behind a bad line. A few bytes come at a time and are told, and every download can have a trouble of its
        /// own: what happens after so many bytes. As a real transport it writes under another name and leaves nothing behind
        /// when it fails.
        /// </summary>
        internal sealed class BadLine : IDownloadProgressTransport
        {
            private readonly IDownloadTransport _server;
            private readonly Queue<(int After, Func<CancellationToken, Task> Happens)> _troubles =
                new Queue<(int, Func<CancellationToken, Task>)>();
            private readonly List<(string Url, int After, Func<CancellationToken, Task> Happens)> _troublesOfFiles =
                new List<(string, int, Func<CancellationToken, Task>)>();
            private int _running;

            public BadLine(IDownloadTransport server) { _server = server; }

            public int BytesAtOnce = 10;
            public TimeSpan Pause; // after each of them
            public int Running => Volatile.Read(ref _running);

            /// <summary>For the next download that has none yet.</summary>
            public BadLine Trouble(int after, Func<CancellationToken, Task> happens)
            {
                _troubles.Enqueue((after, happens));
                return this;
            }

            /// <summary>For the next download of this file, whatever comes before it.</summary>
            public BadLine Trouble(string url, int after, Func<CancellationToken, Task> happens)
            {
                _troublesOfFiles.Add((url, after, happens));
                return this;
            }

            private (int After, Func<CancellationToken, Task> Happens) TakeTroubleOf(string url)
            {
                int own = _troublesOfFiles.FindIndex(trouble => trouble.Url == url);
                if (own < 0) return _troubles.Count > 0 ? _troubles.Dequeue() : (int.MaxValue, null);
                var (_, after, happens) = _troublesOfFiles[own];
                _troublesOfFiles.RemoveAt(own);
                return (after, happens);
            }

            public Task<byte[]> DownloadBytesAsync(string url, CancellationToken cancellationToken = default) =>
                DownloadBytesAsync(url, null, cancellationToken);

            public Task DownloadToFileAsync(string url, string destinationPath, CancellationToken cancellationToken = default) =>
                DownloadToFileAsync(url, destinationPath, null, cancellationToken);

            public async Task<byte[]> DownloadBytesAsync(string url, IProgress<long> received, CancellationToken cancellationToken)
            {
                using var bytes = new MemoryStream();
                await ReceiveAsync(url, bytes, received, cancellationToken);
                return bytes.ToArray();
            }

            public Task DownloadToFileAsync(string url, string destinationPath, IProgress<long> received, CancellationToken cancellationToken) =>
                TransportFile.WriteAsync(destinationPath, async path =>
                {
                    using var file = new FileStream(path, FileMode.Create);
                    await ReceiveAsync(url, file, received, cancellationToken);
                });

            private async Task ReceiveAsync(string url, Stream into, IProgress<long> received, CancellationToken cancellationToken)
            {
                Interlocked.Increment(ref _running);
                try
                {
                    var (after, happens) = TakeTroubleOf(url);
                    byte[] all = await _server.DownloadBytesAsync(url, cancellationToken);
                    for (int sent = 0; sent < all.Length;)
                    {
                        if (sent >= after)
                        {
                            await happens(cancellationToken);
                            after = int.MaxValue;
                        }
                        cancellationToken.ThrowIfCancellationRequested();
                        int count = Math.Min(BytesAtOnce, all.Length - sent);
                        into.Write(all, sent, count);
                        into.Flush(); // it takes room now, and not when the file is closed
                        sent += count;
                        if (received != null) received.Report(sent);
                        if (Pause > TimeSpan.Zero) await Task.Delay(Pause, cancellationToken);
                        else await Task.Yield();
                    }
                }
                finally { Interlocked.Decrement(ref _running); }
            }
        }

        // What can happen to a download.
        internal static Task LineBreaks(CancellationToken _) => throw new NetworkException("the line broke");
        internal static Task IsSilent(CancellationToken cancellationToken) => Task.Delay(Timeout.Infinite, cancellationToken);
        private static async Task StopsLate(CancellationToken cancellationToken)
        {
            try { await IsSilent(cancellationToken); }
            finally { await Task.Delay(30); }
        }
        internal static Task DiskIsFull(CancellationToken _) => throw new IOException("Disk full. Path /cache/x", unchecked((int)0x80070027)); // as Unity's .NET says it

        /// <summary>A device with so much room, or one that does not say it.</summary>
        internal sealed class FakeDiskSpace : IDiskSpace
        {
            public long? Free;
            public bool TryGetFree(string folder, out long bytes)
            {
                bytes = Free ?? 0;
                return Free.HasValue;
            }
        }

        /// <summary>A device with nothing on it but one folder. Every file takes room, also a half one.</summary>
        private sealed class SmallDisk : IDiskSpace
        {
            private readonly string _folder;
            private readonly long _size;

            public SmallDisk(string folder, long size)
            {
                _folder = folder;
                _size = size;
            }

            public long Free
            {
                get
                {
                    long free = _size;
                    foreach (string path in Directory.GetFiles(_folder)) free -= new FileInfo(path).Length;
                    return free;
                }
            }

            public bool TryGetFree(string folder, out long bytes)
            {
                bytes = Free;
                return true;
            }
        }

        private sealed class Heard<T> : IProgress<T>
        {
            public readonly List<T> All = new List<T>();
            public readonly HashSet<int> Threads = new HashSet<int>();

            public void Report(T progress)
            {
                lock (All)
                {
                    All.Add(progress);
                    Threads.Add(Thread.CurrentThread.ManagedThreadId);
                }
            }
        }

        private static string FilesIn(string folder) => NamesOf(Directory.GetFiles(folder));

        private static string NamesOf(IEnumerable<string> paths)
        {
            var names = new List<string>();
            foreach (string path in paths) names.Add(Path.GetFileName(path));
            names.Sort(StringComparer.Ordinal);
            return string.Join(", ", names);
        }

        private static TException Catch<TException>(Action action, string what) where TException : Exception
        {
            TException caught = null;
            AssertThrows<TException>(() =>
            {
                try { action(); }
                catch (TException e) { caught = e; throw; }
            }, what);
            return caught;
        }

        // ---- harness -----------------------------------------------------------------------------

        // What never ends is a failure too. Without a limit the run would stand still and say nothing.
        private static readonly TimeSpan s_longestWait = TimeSpan.FromSeconds(60);

        internal static T Wait<T>(Task<T> task)
        {
            Wait((Task)task);
            return task.Result;
        }

        private static void Wait(Task task)
        {
            if (Task.WaitAny(new[] { task }, s_longestWait) < 0) throw new TimeoutException("it does not end");
            try { task.GetAwaiter().GetResult(); }
            catch (AggregateException e) when (e.InnerException != null) { throw e.InnerException; }
        }

        // For what happens on its own while a test goes on. A few steps of a test need far less.
        internal static async Task Until(Func<bool> isSo, string what)
        {
            for (var clock = System.Diagnostics.Stopwatch.StartNew(); !isSo(); await Task.Delay(1))
                Assert(clock.Elapsed < TimeSpan.FromSeconds(10), "never came: " + what);
        }

        internal static void Run(string name, Action test)
        {
            try
            {
                test();
                s_passed++;
                Console.WriteLine("  PASS  " + name);
            }
            catch (Exception e)
            {
                s_failed++;
                Console.WriteLine("  FAIL  " + name + "  -> " + e.Message);
            }
        }

        private static void Ensure_DecompressesLzmaBundle(string root)
        {
            var dir = Fresh(root);
            byte[] raw = Payload("the original uncompressed bundle bytes — repeated repeated repeated repeated");
            byte[] stored = CompressionCodecs.Default.Compress(raw);   // the transferred object is the LZMA blob
            string hash = ContentHash.Compute(stored);        // names the remote object
            string rawHash = ContentHash.Compute(raw);        // names the 1× decompressed cache file
            var bundle = new CatalogBundle { Name = "b", Hash = hash, UncompressedHash = rawHash, Compression = BundleCompression.Lzma };
            var transport = new FakeTransport();
            transport.Put(Url(hash), stored);
            var provisioner = new BundleProvisioner(transport, new BundlePlaces(dir), "https://cdn/");

            string path = Wait(provisioner.EnsureBundleAsync(bundle));
            AssertEqual(Path.Combine(dir, rawHash), path, "loadable cache file named by the uncompressed hash");
            byte[] loaded = File.ReadAllBytes(path);
            Assert(loaded.Length == raw.Length, "decompressed length matches the raw bundle");
            for (int i = 0; i < raw.Length; i++) Assert(loaded[i] == raw[i], "decompressed bytes match the raw bundle");
            Assert(!File.Exists(Path.Combine(dir, hash)), "compressed blob is NOT persisted (cache stays 1×)");

            Wait(provisioner.EnsureBundleAsync(bundle));
            AssertEqual(1, transport.Calls, "decompressed bundle served from cache on the second call (no re-download)");
        }

        private static void Lzma_RoundTripEdge()
        {
            foreach (var data in new[] { new byte[0], new byte[] { 7 }, new byte[] { 1, 2, 3 }, new byte[2000] })
                Assert(LzmaRoundTrips(data), "round-trip identity for edge input len=" + data.Length);
        }

        private static void Lzma_RoundTripCompressible()
        {
            var data = new byte[8000];
            for (int i = 0; i < data.Length; i++) data[i] = (byte)("ABCABC"[i % 6]);
            byte[] comp = CompressionCodecs.Default.Compress(data);
            Assert(LzmaRoundTrips(data), "round-trip identity for repetitive data");
            Assert(comp.Length < data.Length / 4, "repetitive data should compress well (got " + comp.Length + ")");
        }

        private static void Lzma_RoundTripRandom()
        {
            var rng = new Random(987);
            var data = new byte[16000];
            rng.NextBytes(data);
            Assert(LzmaRoundTrips(data), "round-trip identity for random data");
        }

        private static void CatalogBinary_RoundTrips()
        {
            var bundles = new[]
            {
                new CatalogBundle { Name = "shared", Hash = "hs", Dependencies = Array.Empty<string>(), Local = true, Compression = BundleCompression.None },
                new CatalogBundle { Name = "ui", Folder = "Interface", Hash = "hu", Dependencies = new[] { "shared" }, Local = false, Compression = BundleCompression.Lzma },
            };
            var assets = new[]
            {
                new CatalogAsset { Address = "ui/menu", Bundle = "ui", AssetName = "MainMenu", Phase = 100, Labels = new[] { "ui", "boot" } },
                new CatalogAsset { Address = "ui/bare", Bundle = "ui", AssetName = "Bare", Phase = 0 }, // default (empty) labels
            };
            var packs = new[] { new CatalogPack { Name = "core", Bundles = new[] { "ui", "shared" } } };
            var back = CatalogBinary.Read(CatalogBinary.Write(new Catalog(bundles, assets, "v-bin-1", packs)));

            AssertEqual("v-bin-1", back.ContentHash, "content hash preserved");
            Assert(back.TryGetPack("core", out var core), "pack survives the round-trip");
            AssertEqual(2, core.Bundles.Length, "pack member count preserved");
            AssertEqual("ui", core.Bundles[0], "pack member order preserved");
            AssertEqual("shared", core.Bundles[1], "second pack member preserved");
            Assert(back.TryResolveAsset("ui/menu", out var a), "asset resolves");
            AssertEqual("ui", a.Bundle, "asset bundle preserved");
            AssertEqual("MainMenu", a.AssetName, "alias asset name preserved");
            AssertEqual(100, a.Phase, "phase preserved");
            AssertEqual(2, a.Labels.Length, "labels preserved");
            AssertEqual("ui", a.Labels[0], "first label preserved");
            AssertEqual("boot", a.Labels[1], "second label preserved");
            Assert(back.TryResolveAsset("ui/bare", out var bare) && bare.Labels.Length == 0, "absent labels read back as empty, not null");
            Assert(back.TryGetBundle("ui", out var ui), "bundle present");
            AssertEqual("hu", ui.Hash, "hash preserved");
            AssertEqual("Interface", ui.Folder, "folder on the server preserved");
            AssertEqual(BundleCompression.Lzma, ui.Compression, "compression flag preserved");
            Assert(!ui.Local, "remote flag preserved");
            Assert(back.TryGetBundle("shared", out var sh) && sh.Local, "local flag preserved");
            var closure = back.GetBundleClosure("ui");
            AssertEqual("shared", closure[0].Name, "dependencies survived (deps-first)");
            AssertEqual("ui", closure[1].Name, "closure order preserved");
        }

        private static void CatalogBinary_RejectsBadMagic()
        {
            AssertThrows<ContentDeliveryException>(
                () => CatalogBinary.Read(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }), "non-catalog bytes rejected");
        }

        private static void CatalogBinary_Sizes()
        {
            var bundles = new[]
            {
                new CatalogBundle { Name = "large", Hash = "hl", SizeBytes = 5L << 30 }, // more than an int can count
                new CatalogBundle { Name = "small", Hash = "hs", SizeBytes = 12 },
            };
            byte[] file = CatalogBinary.Write(new Catalog(bundles, Array.Empty<CatalogAsset>(), "v"));
            AssertEqual("large=5368709120 small=12", SizesOf(CatalogBinary.Read(file)), "each bundle has its size");

            // An earlier build ends before the folders (here two empty ones, a byte each), a still earlier one before the sizes. What comes before them must stay as it is: an app with an earlier module
            // reads new catalogs too, and does not look any further.
            AssertEqual("large=5368709120 small=12", SizesOf(CatalogBinary.Read(file.AsSpan(0, file.Length - 2).ToArray())), "without folders");
            byte[] earlier = file.AsSpan(0, file.Length - 2 - bundles.Length * sizeof(long)).ToArray();
            AssertEqual("large=0 small=0", SizesOf(CatalogBinary.Read(earlier)), "the sizes are not known");
            AssertEqual(4, (int)file[4], "the format version that the earlier reader asks for");
        }

        private static string SizesOf(Catalog catalog)
        {
            var all = new List<string>();
            foreach (var bundle in catalog.AllBundles) all.Add(bundle.Name + "=" + bundle.SizeBytes);
            return string.Join(" ", all);
        }

        private static void Catalog_ContentHash()
        {
            var hasher = new Sha256ContentHasher();
            // This is how the build has always made it. With any other input no published catalog would open any more.
            AssertEqual(hasher.Compute(Payload("aa;bb;")), Catalog.ComputeContentHash(new[] { "aa", "bb" }, hasher), "the hash of two bundles");
            var all = new HashSet<string>();
            foreach (var hashes in new[] { new string[0], new[] { "aa" }, new[] { "aa", "bb" }, new[] { "bb", "aa" }, new[] { "aab", "b" }, new[] { "aa", "bb", "aa" } })
                Assert(all.Add(Catalog.ComputeContentHash(hashes, hasher)), "another content has another hash: " + string.Join(" ", hashes));
        }

        private static List<CatalogBundle> PublishBundles(FakeTransport transport, int n)
        {
            var bundles = new List<CatalogBundle>(n);
            for (int i = 0; i < n; i++)
            {
                byte[] payload = Payload("scheduler-bundle-" + i + "-" + new string((char)('a' + i), 50));
                string hash = ContentHash.Compute(payload);
                transport.Put(Url(hash), payload);
                bundles.Add(new CatalogBundle { Name = "b" + i, Hash = hash });
            }
            return bundles;
        }

        private static void Scheduler_Balanced(string root)
        {
            var dir = Fresh(root);
            var transport = new FakeTransport();
            var bundles = PublishBundles(transport, 7);
            var scheduler = new DownloadScheduler(new BundleProvisioner(transport, new BundlePlaces(dir), "https://cdn/"),
                new DownloadSchedulerOptions { MaxConcurrency = 3, RetryBackoff = TimeSpan.Zero });

            var progress = new Heard<SchedulerProgress>();
            var result = Wait(scheduler.ProvisionAsync(bundles, progress));

            AssertEqual(7, result.Succeeded, "all bundles provisioned");
            AssertEqual(0, result.Failed, "none failed");
            Assert(result.BytesProvisioned > 0, "bytes provisioned tracked");
            AssertEqual(7, progress.All.Max(p => p.Completed), "progress reached the total");
            foreach (var p in result.Paths) Assert(p != null && File.Exists(p), "each path cached");
        }

        private static void Scheduler_Sequential(string root)
        {
            var dir = Fresh(root);
            var transport = new FakeTransport();
            var bundles = PublishBundles(transport, 4);
            var scheduler = new DownloadScheduler(new BundleProvisioner(transport, new BundlePlaces(dir), "https://cdn/"),
                new DownloadSchedulerOptions { Concurrency = SchedulerConcurrency.Sequential, RetryBackoff = TimeSpan.Zero });

            var result = Wait(scheduler.ProvisionAsync(bundles));
            AssertEqual(4, result.Succeeded, "all bundles provisioned sequentially");
            AssertEqual(4, transport.Calls, "one download per bundle");
        }

        private static void Scheduler_RetriesTransient(string root)
        {
            var dir = Fresh(root);
            var transport = new FakeTransport { FailFirst = 2 }; // first two attempts throw, third succeeds
            var bundles = PublishBundles(transport, 1);
            // provisioner gives up after 1 internal attempt → the scheduler's budget drives the retries.
            var scheduler = new DownloadScheduler(new BundleProvisioner(transport, new BundlePlaces(dir), "https://cdn/", maxAttempts: 1),
                new DownloadSchedulerOptions { MaxItemRetries = 5, RetryBackoff = TimeSpan.Zero });

            var result = Wait(scheduler.ProvisionAsync(bundles));
            AssertEqual(1, result.Succeeded, "succeeded after retrying the transient failures");
            AssertEqual(3, transport.Calls, "two failures then a success");
        }

        private static void Scheduler_DiskPrecheck(string root)
        {
            var dir = Fresh(root);
            var transport = new FakeTransport();
            var bundles = PublishBundles(transport, 1);
            var scheduler = new DownloadScheduler(new BundleProvisioner(transport, new BundlePlaces(dir), "https://cdn/"),
                new DownloadSchedulerOptions { EstimatedTotalBytes = long.MaxValue / 2 });

            AssertThrows<NotEnoughDiskCapacityException>(
                () => Wait(scheduler.ProvisionAsync(bundles)), "an impossible disk estimate is rejected up front");
        }

        private static void Scheduler_IntegrityRetries(string root)
        {
            var dir = Fresh(root);
            byte[] payload = Payload("integrity");
            string hash = ContentHash.Compute(payload);
            var bundles = new[] { new CatalogBundle { Name = "b", Hash = hash } };
            var transport = new FakeTransport { Corrupt = true }; // every fetch returns bytes that fail the hash
            transport.Put(Url(hash), payload);
            // provisioner gives up after 1 internal attempt so the scheduler's integrity budget drives the retries.
            var scheduler = new DownloadScheduler(new BundleProvisioner(transport, new BundlePlaces(dir), "https://cdn/", maxAttempts: 1),
                new DownloadSchedulerOptions
                {
                    MaxItemRetries = 10,          // a big TRANSIENT budget must NOT be used for corrupt bytes
                    MaxIntegrityRetries = 3,
                    IntegrityRetryBackoff = TimeSpan.Zero,
                    RetryBackoff = TimeSpan.Zero,
                });

            var result = Wait(scheduler.ProvisionAsync(bundles));
            AssertEqual(0, result.Succeeded, "corrupt bundle never provisions");
            AssertEqual(1, result.Failed, "reported as failed");
            AssertEqual(3, transport.Calls, "tried exactly the integrity budget (not the larger transient budget)");
        }

        private static void Scheduler_StallWatchdog(string root)
        {
            var dir = Fresh(root);
            byte[] payload = Payload("stall-then-ok");
            string hash = ContentHash.Compute(payload);
            var bundles = new[] { new CatalogBundle { Name = "b", Hash = hash } };
            var transport = new FakeTransport { HangFirst = 1 }; // first attempt hangs; second returns good bytes
            transport.Put(Url(hash), payload);
            var scheduler = new DownloadScheduler(new BundleProvisioner(transport, new BundlePlaces(dir), "https://cdn/", maxAttempts: 1),
                new DownloadSchedulerOptions
                {
                    StallTimeout = TimeSpan.FromMilliseconds(150),
                    MaxItemRetries = 3,
                    RetryBackoff = TimeSpan.Zero,
                });

            var result = Wait(scheduler.ProvisionAsync(bundles));
            AssertEqual(1, result.Succeeded, "recovered after the stall watchdog abandoned the hung attempt");
            AssertEqual(2, transport.Calls, "one hung attempt (timed out) then one good attempt");
        }

        private static void Scheduler_FeedsSpeedMeter(string root)
        {
            var dir = Fresh(root);
            var transport = new FakeTransport();
            var bundles = PublishBundles(transport, 3);
            // A threshold above any achievable in-memory rate is impossible to beat → the meter must flip to Bad.
            var meter = new DownloadSpeedMeter(double.MaxValue);
            bool wentBad = false;
            meter.BadDetected += () => wentBad = true;
            var scheduler = new DownloadScheduler(new BundleProvisioner(transport, new BundlePlaces(dir), "https://cdn/"),
                new DownloadSchedulerOptions { RetryBackoff = TimeSpan.Zero, SpeedMeter = meter });

            var result = Wait(scheduler.ProvisionAsync(bundles));
            AssertEqual(3, result.Succeeded, "all provisioned");
            Assert(wentBad, "the speed meter was fed and classified the (sub-threshold) rate as Bad");

            // The first bytes come after a wait for the server. A fast connection does not begin as a bad one because of that.
            var line = new BadLine(transport) { BytesAtOnce = 1000 }.Trouble(0, _ => Task.Delay(50));
            var good = new DownloadSpeedMeter(100000);
            bool hasChanged = false;
            good.RatingChanged += _ => hasChanged = true;
            result = Wait(new DownloadScheduler(new BundleProvisioner(line, new BundlePlaces(dir), "https://cdn/"), new DownloadSchedulerOptions { SpeedMeter = good })
                .ProvisionAsync(PublishWithSizes(transport, 1000000)));
            Assert(result.Succeeded == 1 && good.LastBytesPerSecond > 100000, "it was fast: " + good.LastBytesPerSecond);
            Assert(!hasChanged, "and never told as a slow one");
        }

        /// <summary>As the main thread of Unity: what was awaited comes back to the one thread that runs the loop.</summary>
        internal sealed class OneThread : SynchronizationContext
        {
            private readonly BlockingCollection<(SendOrPostCallback Call, object State)> _waiting =
                new BlockingCollection<(SendOrPostCallback, object)>();

            public override void Post(SendOrPostCallback call, object state) => _waiting.Add((call, state));

            public static T Run<T>(Func<Task<T>> start)
            {
                var before = Current;
                var loop = new OneThread();
                SetSynchronizationContext(loop);
                try
                {
                    Task<T> task = start();
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    while (!task.IsCompleted && clock.Elapsed < s_longestWait)
                        if (loop._waiting.TryTake(out var next, 5)) next.Call(next.State);
                    return Program.Wait(task);
                }
                finally { SetSynchronizationContext(before); }
            }
        }

        /// <summary>Needs a moment for each download, as a network does. Remembers who asked, and how many ran at once.</summary>
        private sealed class SlowTransport : IDownloadTransport
        {
            private readonly IDownloadTransport _inner;
            private int _running;
            public readonly HashSet<int> Threads = new HashSet<int>();
            public int MostAtOnce;

            public SlowTransport(IDownloadTransport inner) { _inner = inner; }

            public async Task<byte[]> DownloadBytesAsync(string url, CancellationToken cancellationToken = default)
            {
                lock (Threads)
                {
                    Threads.Add(Thread.CurrentThread.ManagedThreadId);
                    MostAtOnce = Math.Max(MostAtOnce, ++_running);
                }
                try
                {
                    await Task.Delay(20, cancellationToken);
                    return await _inner.DownloadBytesAsync(url, cancellationToken);
                }
                finally { lock (Threads) _running--; }
            }

            public async Task DownloadToFileAsync(string url, string destinationPath, CancellationToken cancellationToken = default) =>
                File.WriteAllBytes(destinationPath, await DownloadBytesAsync(url, cancellationToken));
        }

        /// <summary>Remembers on which threads it had to check something, and calls the test each time.</summary>
        private sealed class WatchedHasher : IContentHasher
        {
            private readonly Sha256ContentHasher _inner = new Sha256ContentHasher();
            private readonly Action _onCheck;
            public readonly ConcurrentBag<int> Threads = new ConcurrentBag<int>();

            public WatchedHasher() : this(() => { }) { }
            public WatchedHasher(Action onCheck) { _onCheck = onCheck; }

            public string Compute(byte[] data) => _inner.Compute(data);
            public string ComputeFile(string path) { Check(); return _inner.ComputeFile(path); }
            public bool Verify(byte[] data, string expectedHash) { Check(); return _inner.Verify(data, expectedHash); }

            private void Check()
            {
                Threads.Add(Thread.CurrentThread.ManagedThreadId);
                _onCheck();
            }
        }

        private static void Scheduler_StaysOnCallersThread(string root)
        {
            var dir = Fresh(root);
            var content = new FakeTransport { FailFirst = 2 };
            var bundles = PublishBundles(content, 8);
            var transport = new SlowTransport(content);
            var scheduler = new DownloadScheduler(new BundleProvisioner(transport, new BundlePlaces(dir), "https://cdn/", maxAttempts: 1),
                new DownloadSchedulerOptions { MaxConcurrency = 3, RetryBackoff = TimeSpan.FromMilliseconds(1) });

            var result = OneThread.Run(() => scheduler.ProvisionAsync(bundles));

            AssertEqual(8, result.Succeeded, "all bundles provisioned, two of them at the second attempt");
            AssertEqual(10, content.Calls, "eight downloads and two retries");
            AssertEqual(3, transport.MostAtOnce, "as many at once as allowed");
            AssertEqual(1, transport.Threads.Count, "one thread asked the transport");
            Assert(transport.Threads.Contains(Thread.CurrentThread.ManagedThreadId), "it is the thread of the caller");
        }

        private static List<CatalogBundle> PublishWithSizes(FakeTransport server, params int[] sizes)
        {
            var bundles = new List<CatalogBundle>();
            foreach (int size in sizes)
            {
                byte[] content = Payload(new string((char)('a' + bundles.Count), size));
                server.Put(Url(ContentHash.Compute(content)), content);
                bundles.Add(new CatalogBundle { Name = "b" + bundles.Count, Hash = ContentHash.Compute(content), SizeBytes = size });
            }
            return bundles;
        }

        private static void Scheduler_CountsBytes(string root)
        {
            foreach (int atOnce in new[] { 1, 3 })
            {
                var dir = Fresh(root);
                var server = new FakeTransport();
                var bundles = PublishWithSizes(server, 1000, 50, 300, 70);
                Wait(new BundleProvisioner(server, new BundlePlaces(dir), "https://cdn/").EnsureBundleAsync(bundles[3])); // it is there already
                // The first one breaks off three times, so that its bytes begin again in the provisioner and in the scheduler.
                var line = new BadLine(server) { BytesAtOnce = 100 };
                line.Trouble(700, LineBreaks);
                if (atOnce == 1) line.Trouble(300, LineBreaks).Trouble(900, LineBreaks);
                var scheduler = new DownloadScheduler(new BundleProvisioner(line, new BundlePlaces(dir), "https://cdn/", maxAttempts: 2),
                    new DownloadSchedulerOptions { MaxConcurrency = atOnce, RetryBackoff = TimeSpan.Zero });

                var progress = new Heard<SchedulerProgress>();
                var result = OneThread.Run(() => scheduler.ProvisionAsync(bundles, progress));

                AssertEqual(4, result.Succeeded, "all of them");
                AssertEqual(1420L, result.BytesProvisioned, "every byte once");
                var before = new SchedulerProgress();
                foreach (var now in progress.All)
                {
                    AssertEqual(1420L, now.TotalBytes, "the sum is known from the beginning");
                    Assert(now.BytesProvisioned >= before.BytesProvisioned && now.Completed >= before.Completed, "nothing goes back");
                    Assert(now.Fraction >= before.Fraction && now.Fraction <= 1f, "nor does the bar: " + now.Fraction);
                    before = now;
                }
                AssertEqual(1f, before.Fraction, "the bar is full at the end");
                AssertEqual(4, before.Completed, "and says so");
                Assert(progress.All[0].Completed == 0 && progress.All[0].BytesProvisioned <= 300, "it moves before the first one is finished");
                if (atOnce == 1)
                    AssertEqual("100 200 300 400 500 600 700 800 900 1000 1000 1050 1050 1150 1250 1350 1350 1420",
                        string.Join(" ", progress.All.ConvertAll(p => p.BytesProvisioned)), "each byte that is new, and each end");
            }

            // Wrong bytes can be more than the bundle has. The bar does not go over its end, and does not come back from there.
            var liar = new FakeTransport { CorruptFirst = 1 };
            var both = PublishWithSizes(liar, 20, 80);
            var bytes = new Heard<SchedulerProgress>();
            Wait(new DownloadScheduler(new BundleProvisioner(new BadLine(liar), new BundlePlaces(Fresh(root)), "https://cdn/"),
                new DownloadSchedulerOptions { Concurrency = SchedulerConcurrency.Sequential }).ProvisionAsync(both, bytes));
            AssertEqual("10 20 20 30 40 50 60 70 80 90 100 100", string.Join(" ", bytes.All.ConvertAll(p => p.BytesProvisioned)), "more than 20 came at first");
        }

        private static void Scheduler_UnknownSizes(string root)
        {
            var server = new FakeTransport();
            var bundles = PublishWithSizes(server, 200, 200);
            bundles[1].SizeBytes = 0; // a catalog of an earlier build
            var scheduler = new DownloadScheduler(new BundleProvisioner(new BadLine(server) { BytesAtOnce = 100 }, new BundlePlaces(Fresh(root)), "https://cdn/"),
                new DownloadSchedulerOptions { Concurrency = SchedulerConcurrency.Sequential });

            var progress = new Heard<SchedulerProgress>();
            var result = OneThread.Run(() => scheduler.ProvisionAsync(bundles, progress));

            AssertEqual("100 200 200 300 400 400", string.Join(" ", progress.All.ConvertAll(p => p.BytesProvisioned)), "the bytes are counted all the same");
            AssertEqual("0 0 0.5 0.5 0.5 1", string.Join(" ", progress.All.ConvertAll(p => p.Fraction.ToString(CultureInfo.InvariantCulture))), "the bar goes by the finished ones");
            foreach (var p in progress.All) AssertEqual(0L, p.TotalBytes, "nobody knows the sum");
            AssertEqual(400L, result.BytesProvisioned, "what has arrived");
            AssertEqual(0f, new SchedulerProgress().Fraction, "of nothing there is nothing to divide");
        }

        private static void Scheduler_NamesFailures(string root)
        {
            var server = new FakeTransport();
            var bundles = PublishWithSizes(server, 30, 30, 30, 30);
            bundles[1].Hash = "nobody-has-this";
            server.Put(Url(bundles[3].Hash), Payload("other bytes than its name says"));
            var scheduler = new DownloadScheduler(new BundleProvisioner(server, new BundlePlaces(Fresh(root)), "https://cdn/", maxAttempts: 2),
                new DownloadSchedulerOptions { MaxItemRetries = 2, RetryBackoff = TimeSpan.Zero, IntegrityRetryBackoff = TimeSpan.Zero });

            var progress = new Heard<SchedulerProgress>();
            var result = OneThread.Run(() => scheduler.ProvisionAsync(bundles, progress));

            AssertEqual("2 2", result.Succeeded + " " + result.Failed, "two of four");
            Assert(result.Paths[0] != null && result.Paths[1] == null && result.Paths[2] != null && result.Paths[3] == null, "the others are there");
            AssertEqual(2, result.Failures.Length, "each has its entry");
            Assert(result.Failures[0].Bundle == bundles[1] && result.Failures[1].Bundle == bundles[3], "in the order of the input");
            Assert(result.Failures[1].Error.InnerException is HashMismatchException, "with its reason");
            string line = result.Failures[0].ToString();
            Assert(line.StartsWith("b1: ") && line.Contains("https://cdn/nobody-has-this") && line.Contains("404"), "a line for a log says all of it, and not: " + line);
            Assert(progress.All[progress.All.Count - 1].Fraction < 1f, "the bar does not say that all is there");

            var all = OneThread.Run(() => scheduler.ProvisionAsync(new[] { bundles[0] }));
            AssertEqual(0, all.Failures.Length, "without a failure there is an empty list");
            AssertEqual(0, OneThread.Run(() => scheduler.ProvisionAsync(new CatalogBundle[0])).Failures.Length, "without a bundle too");
        }

        private static void Content_OfACatalog(string root)
        {
            var server = new FakeTransport();
            var bundles = new List<CatalogBundle>();
            foreach (string name in new[] { "inside", "forest", "lake" })
            {
                byte[] content = Payload(name);
                server.Put(ServerFolder + ContentHash.Compute(content), content);
                bundles.Add(new CatalogBundle { Name = name, Hash = ContentHash.Compute(content), SizeBytes = content.Length, Local = name != "forest" });
            }
            bundles[1].Dependencies = new[] { "inside" };
            var catalog = new Catalog(bundles, Array.Empty<CatalogAsset>());
            var space = new FakeDiskSpace { Free = 9 }; // the forest and the lake need 10
            var remote = new RemoteContentConfig("https://cdn", "Android", null);
            var downloader = new CatalogContentDownloader( // the lake is new since the app was built
                server, new BundlePlaces(CatalogOf(bundles[0]), Package, Fresh(root)), remote, new Sha256ContentHasher(), diskSpace: space);

            var result = Wait(downloader.DownloadCatalogContentAsync(catalog));
            AssertEqual("2 0 2", result.Requested + " " + result.Succeeded + " " + result.Failed, "no room for both");
            AssertEqual("forest lake", string.Join(" ", Array.ConvertAll(result.Failures, failure => failure.Bundle.Name)), "it says which ones");
            Assert(result.Failures[0].Error is NotEnoughDiskCapacityException, "and why, and not: " + result.Failures[0]);
            AssertEqual(0, server.Calls, "nothing was asked for");

            space.Free = 10;
            result = Wait(downloader.DownloadCatalogContentAsync(catalog));
            AssertEqual("2 2 0", result.Requested + " " + result.Succeeded + " " + result.Failed, "now it fits");
            AssertEqual(0, result.Failures.Length, "nothing failed");
            result = Wait(downloader.DownloadCatalogContentAsync(catalog));
            Assert(result.Skipped && result.Failures.Length == 0, "nothing is missing any more");
            AssertEqual(2, server.Calls, "one download for each");

            var nothingInside = new CatalogContentDownloader(server, new BundlePlaces(Fresh(root)), remote, new Sha256ContentHasher());
            AssertEqual(3, Wait(nothingInside.DownloadCatalogContentAsync(catalog)).Succeeded, "an app that has nothing inside needs them all");
        }

        private static void Content_InThisOrder(string root)
        {
            CatalogBundle Bundle(string name, params string[] needs) => new CatalogBundle { Name = name, Hash = "hash-of-" + name, Dependencies = needs };
            CatalogPack Pack(string name, params string[] bundles) => new CatalogPack { Name = name, Bundles = bundles };

            var menu = Bundle("menu");
            var sky = Bundle("sky", "rain");
            menu.Local = true;
            var places = new BundlePlaces(CatalogOf(menu), Package, Fresh(root));
            File.WriteAllText(places.PathOfDownload(sky), "it is there, but not what it needs");
            var catalog = new Catalog(
                new[]
                {
                    Bundle("hut", "wood"), sky, Bundle("tree", "leaves"), Bundle("bush", "leaves", "menu"), menu,
                    Bundle("rope"), Bundle("rain"), Bundle("leaves"), Bundle("wood"),
                },
                Array.Empty<CatalogAsset>(), packs: new[] { Pack("forest", "tree", "bush"), Pack("garden", "bush", "menu") });

            var queue = new CatalogContentDownloader(new FakeTransport(), places, new RemoteContentConfig("https://cdn", "Android", null), new Sha256ContentHasher())
                .BuildDownloadQueue(catalog);
            AssertEqual("leaves tree bush, wood hut rope rain", string.Join(" ", queue.Take(3).Select(b => b.Name)) + ", " + string.Join(" ", queue.Skip(3).Select(b => b.Name)),
                "the packs, then the others in the order of the catalog, and nothing that is there");
        }

        private static void Scheduler_NoRoom(string root)
        {
            var dir = Fresh(root);
            var server = new FakeTransport();
            var bundles = PublishWithSizes(server, 100, 200, 300, 50);
            var space = new FakeDiskSpace();
            var line = new BadLine(server);
            bundles[3].Local = true;
            var provisioner = new BundleProvisioner(line, new BundlePlaces(CatalogOf(bundles[3]), Package, dir), "https://cdn/", diskSpace: space);
            var scheduler = new DownloadScheduler(provisioner, new DownloadSchedulerOptions { RetryBackoff = TimeSpan.Zero });
            Wait(provisioner.EnsureBundleAsync(bundles[0]));

            space.Free = 499; // each of the two that are missing fits, both do not
            var result = OneThread.Run(() => scheduler.ProvisionAsync(bundles));
            AssertEqual(1, server.Calls, "nothing was asked for");
            AssertEqual("2 2", result.Succeeded + " " + result.Failed, "the ones that are there need no room, in the app and among the downloads");
            foreach (var failure in result.Failures)
                Assert(failure.Error is NotEnoughDiskCapacityException && failure.Error.Message.Contains("500"), "the reason, and not: " + failure);

            space.Free = 500;
            line.Trouble(20, DiskIsFull); // another app was faster
            result = OneThread.Run(() => scheduler.ProvisionAsync(bundles));
            AssertEqual("3 1", result.Succeeded + " " + result.Failed, "one of them still found room");
            Assert(result.Failures[0].Error is NotEnoughDiskCapacityException, "the reason, and not: " + result.Failures[0]);
            AssertEqual(3, server.Calls, "it is not tried again");

            result = OneThread.Run(() => scheduler.ProvisionAsync(bundles));
            AssertEqual(4, result.Succeeded, "as soon as there is room, the rest comes");
        }

        private static void Scheduler_LeftoversMakeRoom(string root)
        {
            // The app was closed when 60 of 80 bytes were there. The device has room for the bundle, but not beside this piece.
            foreach (string ending in new[] { ".part", ".part.tmp", ".tmp" })
                foreach (long estimate in new[] { 0, 90 })
                {
                    var dir = Fresh(root);
                    var server = new FakeTransport();
                    var bundles = PublishWithSizes(server, 80);
                    File.WriteAllBytes(Path.Combine(dir, bundles[0].Hash + ending), new byte[60]);
                    var provisioner = new BundleProvisioner(server, new BundlePlaces(dir), "https://cdn/", diskSpace: new SmallDisk(dir, 100));

                    var result = OneThread.Run(() =>
                        new DownloadScheduler(provisioner, new DownloadSchedulerOptions { EstimatedTotalBytes = estimate }).ProvisionAsync(bundles));
                    AssertEqual("1 0", result.Succeeded + " " + result.Failed, "it comes: " + string.Join(", ", result.Failures));
                    AssertEqual(1, server.Calls, "with one download");
                    AssertEqual(bundles[0].Hash, FilesIn(dir), "and nothing else is there");
                }

            // Also when there is no room for all of it: a full device does not keep what nobody can use.
            var folder = Fresh(root);
            var asked = new FakeTransport();
            var both = PublishWithSizes(asked, 80, 30);
            File.WriteAllBytes(Path.Combine(folder, both[0].Hash + ".part.tmp"), new byte[60]);
            File.WriteAllBytes(Path.Combine(folder, both[1].Hash), new byte[30]); // this one is there, and so is a piece of it
            File.WriteAllBytes(Path.Combine(folder, both[1].Hash + ".part"), new byte[5]);
            File.WriteAllBytes(Path.Combine(folder, "of-another-content.part"), new byte[1]);
            var full = new DownloadScheduler(new BundleProvisioner(asked, new BundlePlaces(folder), "https://cdn/", diskSpace: new SmallDisk(folder, 100)));
            var refused = OneThread.Run(() => full.ProvisionAsync(both));
            AssertEqual("1 1", refused.Succeeded + " " + refused.Failed, "80 are missing, 69 are free");
            AssertEqual("b0: The missing content needs 80 bytes, and only 69 are free.", refused.Failures[0].ToString(), "it says so");
            AssertEqual(0, asked.Calls, "nothing was asked for");
            string left = both[1].Hash + ", of-another-content.part";
            AssertEqual(left, FilesIn(folder), "only the pieces of this content are gone");
        }

        private static void Scheduler_RoomForTheRest(string root)
        {
            // A load has 50 of 60 bytes when a run asks for the same bundle and another one. The device has room for 100.
            foreach (var (other, fits) in new[] { (40, true), (41, false) })
            {
                var dir = Fresh(root);
                var server = new FakeTransport();
                var bundles = PublishWithSizes(server, 60, other);
                var disk = new SmallDisk(dir, 100);
                var goesOn = new TaskCompletionSource<bool>();
                var line = new BadLine(server).Trouble(50, _ => goesOn.Task);
                var provisioner = new BundleProvisioner(line, new BundlePlaces(dir), "https://cdn/", diskSpace: disk);

                OneThread.Run(async () =>
                {
                    var load = provisioner.EnsureBundleAsync(bundles[0]);
                    await Until(() => disk.Free == 50, "50 bytes of it");
                    var run = new DownloadScheduler(provisioner).ProvisionAsync(bundles);
                    AssertEqual(!fits, run.IsCompleted, "only what does not fit has failed at once");
                    AssertEqual(1, line.Running - (fits ? 1 : 0), "the load goes on");
                    goesOn.SetResult(true);

                    Assert(File.Exists(await load), "and brings it");
                    var result = await run;
                    AssertEqual(fits ? "2 0" : "0 2", result.Succeeded + " " + result.Failed, "with the other one: " + string.Join(", ", result.Failures));
                    AssertEqual(fits ? 2 : 1, server.Calls, "each is fetched once, and nothing that does not fit");
                    if (!fits) AssertEqual("b1: The missing content needs 51 bytes, and only 50 are free.", result.Failures[1].ToString(), "10 of the one and 41 of the other");
                    return true;
                });
            }
        }

        private static void Scheduler_Cancelled(string root)
        {
            // In the middle of three downloads, and in the wait before the next attempt.
            foreach (bool isWaiting in new[] { false, true })
            {
                var dir = Fresh(root);
                var server = new FakeTransport();
                var bundles = PublishWithSizes(server, 90, 90, 90, 90, 90);
                using var cancelled = new CancellationTokenSource();
                var line = new BadLine(server);
                if (isWaiting) line.Trouble(0, LineBreaks);
                line.Trouble(50, StopsLate).Trouble(80, StopsLate).Trouble(0, StopsLate);
                var scheduler = new DownloadScheduler(new BundleProvisioner(line, new BundlePlaces(dir), "https://cdn/", maxAttempts: 1),
                    new DownloadSchedulerOptions { MaxConcurrency = 3, RetryBackoff = TimeSpan.FromHours(1) });

                OneThread.Run(async () =>
                {
                    var run = scheduler.ProvisionAsync(bundles, null, cancelled.Token);
                    await Task.Delay(50);
                    AssertEqual(isWaiting ? 2 : 3, line.Running, "they are in the middle");
                    cancelled.Cancel();
                    Assert(!run.IsCompleted, "the downloads need a moment to stop");
                    Assert(await IsCancelled(run), "the caller has cancelled, so he hears that and nothing of failures");
                    AssertEqual(0, line.Running, "by then nothing is running any more");
                    AssertEqual(3, server.Calls, "and nothing new was begun");
                    AssertEqual("", FilesIn(dir), "nothing half is left");
                    Assert(await IsCancelled(scheduler.ProvisionAsync(bundles, null, cancelled.Token)), "who is cancelled before begins nothing");
                    AssertEqual(3, server.Calls, "at all");
                    return true;
                });
            }
        }

        private static void Scheduler_StallIsSilence(string root)
        {
            var options = new DownloadSchedulerOptions { StallTimeout = TimeSpan.FromMilliseconds(600), RetryBackoff = TimeSpan.Zero };
            var server = new FakeTransport();
            var bundles = PublishWithSizes(server, 400);
            var slow = new BadLine(server) { Pause = TimeSpan.FromMilliseconds(20) }; // 40 times
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var result = OneThread.Run(() =>
                new DownloadScheduler(new BundleProvisioner(slow, new BundlePlaces(Fresh(root)), "https://cdn/"), options).ProvisionAsync(bundles));
            Assert(clock.Elapsed > options.StallTimeout, "it takes longer than the limit");
            AssertEqual("1 1", result.Succeeded + " " + server.Calls, "but bytes come all the time, so it goes on");

            options.StallTimeout = TimeSpan.FromMilliseconds(100);
            options.MaxItemRetries = 2;
            int mostAtOnce = 0;
            BadLine silent = null;
            Task FallsSilent(CancellationToken cancellationToken)
            {
                mostAtOnce = Math.Max(mostAtOnce, silent.Running);
                return StopsLate(cancellationToken);
            }
            silent = new BadLine(server).Trouble(50, FallsSilent).Trouble(70, FallsSilent);
            var dir = Fresh(root);
            result = OneThread.Run(() =>
                new DownloadScheduler(new BundleProvisioner(silent, new BundlePlaces(dir), "https://cdn/"), options).ProvisionAsync(bundles));
            AssertEqual("0, ", silent.Running + ", " + FilesIn(dir), "the run ends when its last download has stopped and its piece is gone");
            AssertEqual("1 3", result.Failed + " " + server.Calls, "both attempts fell silent");
            Assert(result.Failures[0].Error is NetworkException && result.Failures[0].Error.Message.Contains("'b0' stalled"), "it says so, and not: " + result.Failures[0]);
            AssertEqual(1, mostAtOnce, "the second one began when the first had ended");

            // All of these say that there is no limit. A timer only counts up to 24 days.
            foreach (var none in new[] { TimeSpan.Zero, TimeSpan.FromDays(25), TimeSpan.MaxValue })
            {
                options.StallTimeout = none;
                int calls = server.Calls;
                result = OneThread.Run(() =>
                    new DownloadScheduler(new BundleProvisioner(new BadLine(server), new BundlePlaces(Fresh(root)), "https://cdn/"), options).ProvisionAsync(bundles));
                AssertEqual("1 1", result.Succeeded + " " + (server.Calls - calls), "a limit of " + none + ": " + string.Join(", ", result.Failures));
            }
        }

        private static void Scheduler_HearsTheOtherDownload(string root)
        {
            var server = new FakeTransport();
            var bundles = PublishWithSizes(server, 400);
            var slow = new BadLine(server) { Pause = TimeSpan.FromMilliseconds(20) }; // 40 times
            var provisioner = new BundleProvisioner(slow, new BundlePlaces(Fresh(root)), "https://cdn/");
            var options = new DownloadSchedulerOptions { StallTimeout = TimeSpan.FromMilliseconds(600), MaxItemRetries = 1 };
            OneThread.Run(async () =>
            {
                var progress = new Heard<SchedulerProgress>();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var load = provisioner.EnsureBundleAsync(bundles[0]); // does not want to know how much has arrived
                var result = await new DownloadScheduler(provisioner, options).ProvisionAsync(bundles, progress);
                Assert(clock.Elapsed > options.StallTimeout, "it takes longer than the limit");
                AssertEqual("1 0 1", result.Succeeded + " " + result.Failed + " " + server.Calls, "but its bytes come all the time: " + string.Join(", ", result.Failures));
                Assert(File.Exists(await load), "and it is one download for both");
                Assert(progress.All.Exists(p => p.Completed == 0 && p.Fraction > 0.2f && p.Fraction < 0.8f), "a loading bar moves meanwhile");
                return true;
            });

            // It does not wait for ever when the other one falls silent, and does not stop it either.
            var goesOn = new TaskCompletionSource<bool>();
            var silent = new BadLine(server).Trouble(200, _ => goesOn.Task);
            provisioner = new BundleProvisioner(silent, new BundlePlaces(Fresh(root)), "https://cdn/");
            options.StallTimeout = TimeSpan.FromMilliseconds(100);
            OneThread.Run(async () =>
            {
                var load = provisioner.EnsureBundleAsync(bundles[0]);
                var result = await new DownloadScheduler(provisioner, options).ProvisionAsync(bundles);
                Assert(result.Failed == 1 && result.Failures[0].Error.Message.Contains("'b0' stalled"), "nothing arrives any more: " + string.Join(", ", result.Failures));
                AssertEqual("1 2", silent.Running + " " + server.Calls, "the other one still tries");
                goesOn.SetResult(true);
                Assert(File.Exists(await load), "and has it in the end");
                return true;
            });
        }

        private static void Scheduler_SlowsDown(string root)
        {
            var server = new FakeTransport();
            var bundles = PublishWithSizes(server, 30, 30, 30, 30, 30, 30);
            var line = new BadLine(server);
            var goOn = new[] { new TaskCompletionSource<bool>(), new TaskCompletionSource<bool>(), new TaskCompletionSource<bool>() };
            foreach (var it in goOn) line.Trouble(10, _ => it.Task);
            int mostAtOnce = 0;
            Task Count(CancellationToken _)
            {
                mostAtOnce = Math.Max(mostAtOnce, line.Running);
                return Task.Delay(5);
            }
            for (int i = goOn.Length; i < bundles.Count; i++) line.Trouble(10, Count);
            var scheduler = new DownloadScheduler(new BundleProvisioner(line, new BundlePlaces(Fresh(root)), "https://cdn/"), new DownloadSchedulerOptions { MaxConcurrency = 3 });

            var result = OneThread.Run(async () =>
            {
                var run = scheduler.ProvisionAsync(bundles);
                await Until(() => line.Running == 3, "three at once");
                scheduler.SlowDown();
                goOn[1].SetResult(true);
                goOn[2].SetResult(true);
                await Until(() => line.Running == 1, "the end of two of them");
                await Task.Delay(20);
                AssertEqual(3, server.Calls, "nothing new comes in their places");
                goOn[0].SetResult(true);
                return await run;
            });
            AssertEqual("6 0", result.Succeeded + " " + result.Failed, "all of them come: " + string.Join(", ", result.Failures));
            AssertEqual(1, mostAtOnce, "the rest one after the other");
        }

        private static void Scheduler_Obstacle(string root)
        {
            var dir = Fresh(root);
            var server = new FakeTransport();
            var bundles = PublishWithSizes(server, 30, 30, 30);
            Wait(new BundleProvisioner(server, new BundlePlaces(dir), "https://cdn/").EnsureBundleAsync(bundles[1]));

            // A tablet leaves its Wi-Fi in the middle of the first one.
            bool isOverWiFi = true;
            var threads = new HashSet<int>();
            var line = new BadLine(server).Trouble(10, stop => { isOverWiFi = false; return LineBreaks(stop); });
            var options = new DownloadSchedulerOptions
            {
                Concurrency = SchedulerConcurrency.Sequential,
                RetryBackoff = TimeSpan.FromMilliseconds(1),
                FindObstacle = () =>
                {
                    threads.Add(Thread.CurrentThread.ManagedThreadId);
                    return isOverWiFi ? null : new ContentDeliveryException("only over Wi-Fi");
                },
            };
            var result = OneThread.Run(() =>
                new DownloadScheduler(new BundleProvisioner(line, new BundlePlaces(dir), "https://cdn/", maxAttempts: 1), options).ProvisionAsync(bundles));
            AssertEqual("b0: only over Wi-Fi, b2: only over Wi-Fi", string.Join(", ", result.Failures), "no second attempt, and b1 is there already");
            AssertEqual(2, server.Calls, "once for b1 and once for b0");
            AssertEqual("1 " + Thread.CurrentThread.ManagedThreadId, threads.Count + " " + string.Join(", ", threads), "Unity answers its main thread only");

            // An error that can pass is one attempt like others.
            int asked = 0;
            options.FindObstacle = () => ++asked == 1 ? new NetworkException("not yet") : null;
            result = OneThread.Run(() =>
                new DownloadScheduler(new BundleProvisioner(server, new BundlePlaces(dir), "https://cdn/", maxAttempts: 1), options).ProvisionAsync(bundles));
            AssertEqual("3 3", result.Succeeded + " " + asked, "two for b0 and one for b2: " + string.Join(", ", result.Failures));

            // Nobody waits for a better line as long as there is no room.
            asked = 0;
            options.FindObstacle = () => { asked++; return new NetworkException("not now"); };
            var full = new BundleProvisioner(
                server, new BundlePlaces(Fresh(root)), "https://cdn/", maxAttempts: 1, diskSpace: new FakeDiskSpace { Free = 89 });
            result = OneThread.Run(() => new DownloadScheduler(full, options).ProvisionAsync(bundles));
            AssertEqual("3 0", result.Failed + " " + asked, "without room for all of them: " + string.Join(", ", result.Failures));
            foreach (BundleFailure failure in result.Failures) Assert(failure.Error is NotEnoughDiskCapacityException, "the reason, and not: " + failure);
        }

        private static void Ensure_ChecksBesideTheCaller(string root)
        {
            var dir = Fresh(root);
            var transport = new FakeTransport();
            var bundles = PublishBundles(transport, 2);
            var hasher = new WatchedHasher();
            var provisioner = new BundleProvisioner(transport, new BundlePlaces(dir), "https://cdn/", hasher: hasher);

            var paths = OneThread.Run(() => provisioner.EnsureClosureAsync(bundles));

            foreach (var path in paths) Assert(File.Exists(path), "each bundle is in the cache");
            AssertEqual(2, hasher.Threads.Count, "each bundle was checked");
            foreach (int thread in hasher.Threads)
                Assert(thread != Thread.CurrentThread.ManagedThreadId, "the check does not hold up the thread of the caller");
        }

        private static void Ensure_SameBundleAtOnce(string root)
        {
            var dir = Fresh(root);
            var raw = new byte[200 * 1024];
            new Random(5).NextBytes(raw);
            var transport = new FakeTransport();
            var bundles = PublishBothKinds(transport, raw);

            // A preload and a load, each with a provisioner of its own on the same cache.
            var hasher = new WatchedHasher();
            var provisioners = new[]
            {
                new BundleProvisioner(transport, new BundlePlaces(dir), "https://cdn/", maxAttempts: 1, hasher: hasher),
                new BundleProvisioner(transport, new BundlePlaces(dir), "https://cdn/", maxAttempts: 1, hasher: hasher),
            };
            var paths = OneThread.Run(() =>
            {
                var all = new List<Task<string>>();
                for (int i = 0; i < 40; i++) all.Add(provisioners[i % 2].EnsureBundleAsync(bundles[i / 2 % 2]));
                return Task.WhenAll(all);
            });

            foreach (string path in new HashSet<string>(paths))
                AssertEqual(ContentHash.Compute(raw), ContentHash.Compute(File.ReadAllBytes(path)), "complete and right");
            AssertEqual(2, transport.Calls, "each bundle was fetched once, the others found it");
            AssertEqual(2, hasher.Threads.Count, "and checked once");
            AssertEqual(2, Directory.GetFiles(dir).Length, "two bundles and nothing half written");
        }

        private static void Ensure_TakesTurns(string root)
        {
            var dir = Fresh(root);
            var transport = new FakeTransport { HangFirst = 1 };
            var bundles = PublishBundles(transport, 2);
            var provisioner = new BundleProvisioner(transport, new BundlePlaces(dir), "https://cdn/", maxAttempts: 1);

            OneThread.Run(async () =>
            {
                using var first = new CancellationTokenSource();
                using var second = new CancellationTokenSource();
                var hangs = provisioner.EnsureBundleAsync(bundles[0], first.Token);
                var leaves = provisioner.EnsureBundleAsync(bundles[0], second.Token);
                var waits = provisioner.EnsureBundleAsync(bundles[0]);
                var other = provisioner.EnsureBundleAsync(bundles[1]);

                Assert(File.Exists(await other), "another bundle does not wait");
                second.Cancel();
                Assert(await IsCancelled(leaves), "who waits can leave");
                Assert(!hangs.IsCompleted, "and the download goes on");
                AssertEqual(2, transport.Calls, "one for each bundle");

                first.Cancel();
                Assert(await IsCancelled(hangs), "now the download is cancelled");
                Assert(File.Exists(await waits), "so the one who still waits fetches it himself");
                AssertEqual(3, transport.Calls, "with one download");
                return true;
            });
        }

        private static void Ensure_ErrorReachesAll(string root)
        {
            var dir = Fresh(root);
            var transport = new FakeTransport { FailFirst = 3 };
            var bundle = PublishBundles(transport, 1)[0];
            var slow = new SlowTransport(transport);
            var preload = new BundleProvisioner(slow, new BundlePlaces(dir), "https://cdn/"); // three attempts for each download
            var load = new BundleProvisioner(slow, new BundlePlaces(dir), "https://cdn/");

            OneThread.Run(async () =>
            {
                var all = new List<Task<string>>();
                for (int i = 0; i < 6; i++) all.Add((i % 2 == 0 ? preload : load).EnsureBundleAsync(bundle));
                var errors = new HashSet<Exception>();
                foreach (var one in all)
                {
                    try { await one; }
                    catch (RetryCountExceededException e) { errors.Add(e); }
                }
                Assert(all.TrueForAll(one => one.IsFaulted), "nobody gets a bundle");
                AssertEqual(1, errors.Count, "one error for all");
                AssertEqual(3, transport.Calls, "nobody has tried it again behind the others and kept them waiting");

                Assert(File.Exists(await load.EnsureBundleAsync(bundle)), "the next request works");
                AssertEqual(4, transport.Calls, "with a download of its own");
                return true;
            });
        }

        private static void Ensure_TellsThoseWhoWait(string root)
        {
            foreach (var (dir, server, bundle) in BothKinds(root))
            {
                var goesOn = new TaskCompletionSource<bool>();
                var line = new BadLine(server) { BytesAtOnce = 100, Pause = TimeSpan.FromMilliseconds(1) }
                    .Trouble(300, LineBreaks).Trouble(200, _ => goesOn.Task);
                var provisioner = new BundleProvisioner(line, new BundlePlaces(dir), "https://cdn/");

                OneThread.Run(async () =>
                {
                    // This one has no thread of its own to come back to, so its bytes arrive on any.
                    var first = Task.Run(() => provisioner.EnsureBundleAsync(bundle));
                    await Until(() => server.Calls == 2, "the second attempt");

                    using var cancelled = new CancellationTokenSource();
                    Heard<long> waits = new Heard<long>(), leaves = new Heard<long>();
                    var waiting = provisioner.EnsureBundleAsync(bundle, waits, CancellationToken.None);
                    var leaving = provisioner.EnsureBundleAsync(bundle, leaves, cancelled.Token);
                    await Until(() => leaves.All.Contains(200), "200 bytes, told to one who waits");
                    cancelled.Cancel();
                    Assert(await IsCancelled(leaving), "who waits can leave");
                    int told = leaves.All.Count;

                    goesOn.SetResult(true);
                    AssertEqual(await first, await waiting, "one file for both");
                    AssertEqual(2, server.Calls, "of the second attempt");
                    AssertEqual((long)bundle.SizeBytes, waits.All[waits.All.Count - 1], "it was told all of it");
                    var ascending = new List<long>(waits.All);
                    ascending.RemoveAll(bytes => bytes == 300); // what the first attempt had, when it came before the second one began
                    ascending.Sort();
                    AssertEqual(string.Join(" ", ascending), string.Join(" ", waits.All.FindAll(bytes => bytes != 300)), "one number after the other");
                    AssertEqual(1, waits.Threads.Count, "on one thread");
                    Assert(waits.Threads.Contains(Thread.CurrentThread.ManagedThreadId), "it is the one that asked");
                    AssertEqual(told, leaves.All.Count, "who has left hears nothing any more");
                    return true;
                });
            }
        }

        // A plain bundle and a packed one: they come in two ways, and the same can happen to both. Each has an empty folder and a
        // server of its own.
        private static IEnumerable<(string Dir, FakeTransport Server, CatalogBundle Bundle)> BothKinds(string root)
        {
            foreach (int kind in new[] { 0, 1 })
            {
                var server = new FakeTransport();
                yield return (Fresh(root), server, PublishBothKinds(server)[kind]);
            }
        }

        private static CatalogBundle[] PublishBothKinds(FakeTransport server)
        {
            var raw = new byte[500];
            new Random(11).NextBytes(raw);
            return PublishBothKinds(server, raw);
        }

        private static CatalogBundle[] PublishBothKinds(FakeTransport server, byte[] raw, string unpackedHash = "unpacked")
        {
            byte[] packed = CompressionCodecs.Default.Compress(raw);
            server.Put(Url(ContentHash.Compute(raw)), raw);
            server.Put(Url(ContentHash.Compute(packed)), packed);
            return new[]
            {
                new CatalogBundle { Name = "plain", Hash = ContentHash.Compute(raw), SizeBytes = raw.Length },
                new CatalogBundle { Name = "packed", Hash = ContentHash.Compute(packed), UncompressedHash = unpackedHash, Compression = BundleCompression.Lzma, SizeBytes = packed.Length },
            };
        }

        private static void Ensure_OtherNameUntilChecked(string root)
        {
            foreach (var (dir, server, bundle) in BothKinds(root))
            {
                bool isPlain = bundle.Compression == BundleCompression.None;
                string during = null;
                var line = new BadLine(server).Trouble(100, _ => { during = FilesIn(dir); return Task.CompletedTask; });
                string whileChecked = null;
                var hasher = new WatchedHasher(() => whileChecked = FilesIn(dir));
                var provisioner = new BundleProvisioner(line, new BundlePlaces(dir), "https://cdn/", hasher: hasher);

                string path = Wait(provisioner.EnsureBundleAsync(bundle));
                string name = Path.GetFileName(path);
                AssertEqual(isPlain ? name + ".part.tmp" : "", during, "while it comes: a file that says so, or only memory");
                AssertEqual(isPlain ? name + ".part" : "", whileChecked, "while it is checked it has not its name yet");
                AssertEqual(name, FilesIn(dir), "then it has, and nothing else is there");
            }
        }

        private static void Ensure_LineBreaks(string root)
        {
            foreach (var (dir, server, bundle) in BothKinds(root))
            {
                var always = new BadLine(server).Trouble(50, LineBreaks).Trouble(0, LineBreaks).Trouble(490, LineBreaks);
                var error = Catch<RetryCountExceededException>(
                    () => Wait(new BundleProvisioner(always, new BundlePlaces(dir), "https://cdn/").EnsureBundleAsync(bundle)), "three times is enough");
                AssertEqual("the line broke", error.InnerException.Message, "it says why");
                AssertEqual("", FilesIn(dir), "nothing half is left");

                var once = new BadLine(server).Trouble(490, LineBreaks);
                string path = Wait(new BundleProvisioner(once, new BundlePlaces(dir), "https://cdn/").EnsureBundleAsync(bundle));
                AssertEqual(500, File.ReadAllBytes(path).Length, "the second attempt brings all of it");
                AssertEqual(Path.GetFileName(path), FilesIn(dir), "and nothing else is there");
                AssertEqual(5, server.Calls, "three attempts, then two");
            }
        }

        private static void Ensure_WrongBytes(string root)
        {
            foreach (var (dir, server, bundle) in BothKinds(root))
            {
                server.Corrupt = true;
                var provisioner = new BundleProvisioner(new BadLine(server), new BundlePlaces(dir), "https://cdn/");

                var error = Catch<RetryCountExceededException>(() => Wait(provisioner.EnsureBundleAsync(bundle)), "never the right ones");
                Assert(error.InnerException is HashMismatchException, "it says why, and not " + error.InnerException);
                AssertEqual("", FilesIn(dir), "wrong bytes do not stay");

                server.Corrupt = false;
                server.CorruptFirst = server.Calls + 1;
                string path = Wait(provisioner.EnsureBundleAsync(bundle));
                AssertEqual(5, server.Calls, "three attempts, then one with wrong bytes and one with right ones");
                AssertEqual(500, File.ReadAllBytes(path).Length, "they are complete");
                AssertEqual(Path.GetFileName(path), FilesIn(dir), "nothing else is there");
            }
        }

        private static void Ensure_Obstacle(string root)
        {
            foreach (int i in new[] { 0, 1 })
            {
                var server = new FakeTransport();
                var bundle = PublishBothKinds(server)[i];
                Exception obstacle = new ContentDeliveryException("not now", retryable: false);
                var provisioner = new BundleProvisioner(server, new BundlePlaces(Fresh(root)), "https://cdn/", findObstacle: () => obstacle);
                AssertEqual("not now", Catch<ContentDeliveryException>(() => Wait(provisioner.EnsureBundleAsync(bundle)), "something is in the way").Message, "it says what");
                AssertEqual(0, server.Calls, "nobody is asked");

                obstacle = null;
                string path = Wait(provisioner.EnsureBundleAsync(bundle));
                obstacle = new ContentDeliveryException("not now", retryable: false);
                AssertEqual(path, Wait(provisioner.EnsureBundleAsync(bundle)), "what is here needs no download");
            }
        }

        private static void Ensure_NoRoom(string root)
        {
            foreach (var (dir, server, bundle) in BothKinds(root))
            {
                var space = new FakeDiskSpace { Free = bundle.SizeBytes - 1 };
                var line = new BadLine(server);
                var provisioner = new BundleProvisioner(line, new BundlePlaces(dir), "https://cdn/", diskSpace: space);

                var before = Catch<NotEnoughDiskCapacityException>(() => Wait(provisioner.EnsureBundleAsync(bundle)), "one byte is missing");
                Assert(before.Message.Contains("'" + bundle.Name + "'") && before.Message.Contains((bundle.SizeBytes - 1).ToString()),
                    "it says for what and how much there is, and not: " + before.Message);
                AssertEqual(0, server.Calls, "nothing was asked for");

                // Another app can take the room, a catalog of an earlier build does not know the size, a device does not say its room.
                foreach (var (size, free) in new[] { (bundle.SizeBytes, (long?)bundle.SizeBytes + 1000), (0, 1000), (bundle.SizeBytes, null) })
                {
                    bundle.SizeBytes = size;
                    space.Free = free;
                    int calls = server.Calls;
                    line.Trouble(100, DiskIsFull);
                    var during = Catch<NotEnoughDiskCapacityException>(() => Wait(provisioner.EnsureBundleAsync(bundle)), "full in the middle");
                    AssertEqual(bundle.Name + ": The device is full, the bundle '" + bundle.Name + "' does not fit. Disk full. Path /cache/x",
                        new BundleFailure(bundle, during).ToString(), "a line in the log says so, and the reason once");
                    AssertEqual(calls + 1, server.Calls, "a second attempt would not find more room");
                    AssertEqual("", FilesIn(dir), "the room that it took is free again");
                }

                space.Free = Math.Max(bundle.SizeBytes, 500); // packed, noise is a little larger than it is
                Assert(File.Exists(Wait(provisioner.EnsureBundleAsync(bundle))), "it just fits");
            }

            // Packed it fits, unpacked it does not.
            var folder = Fresh(root);
            var content = new FakeTransport();
            var packed = PublishBothKinds(content)[1];
            byte[] small = CompressionCodecs.Default.Compress(new byte[10000]);
            packed.Hash = ContentHash.Compute(small);
            packed.SizeBytes = small.Length;
            content.Put(Url(packed.Hash), small);
            var unpacks = new BundleProvisioner(content, new BundlePlaces(folder), "https://cdn/", diskSpace: new FakeDiskSpace { Free = 9999 });
            var error = Catch<NotEnoughDiskCapacityException>(() => Wait(unpacks.EnsureBundleAsync(packed)), "one byte is missing");
            Assert(error.Message.Contains("10000"), "it says what it needs, and not: " + error.Message);
            AssertEqual("", FilesIn(folder), "nothing was begun");
        }

        // The build has packed it wrongly, or not at all. In what it says of its size stands anything then.
        private static void Ensure_NoArchive(string root)
        {
            foreach (byte[] stored in new[] { Payload("short"), Payload("UnityFS\0 a bundle that nobody has packed") })
                foreach (long? free in new long?[] { null, 1L << 40 })
                {
                    var dir = Fresh(root);
                    var server = new FakeTransport();
                    var bundle = new CatalogBundle { Name = "b", Hash = ContentHash.Compute(stored), UncompressedHash = "unpacked", Compression = BundleCompression.Lzma };
                    server.Put(Url(bundle.Hash), stored);
                    var provisioner = new BundleProvisioner(server, new BundlePlaces(dir), "https://cdn/", diskSpace: new FakeDiskSpace { Free = free });

                    AssertThrows<DecompressionFailedException>(() => Wait(provisioner.EnsureBundleAsync(bundle)), stored.Length + " bytes, room: " + free);
                    AssertEqual(1, server.Calls, "the next download would bring the same bytes");
                    AssertEqual("", FilesIn(dir), "nothing stays");
                }
        }

        private static void Ensure_CancelledInTheMiddle(string root)
        {
            foreach (var (dir, server, bundle) in BothKinds(root))
            {
                using var cancelled = new CancellationTokenSource();
                bool hasStopped = false;
                // It needs a moment to stop, as a real one does.
                var line = new BadLine(server).Trouble(100, async _ => { cancelled.Cancel(); await Task.Delay(30); hasStopped = true; });
                var provisioner = new BundleProvisioner(line, new BundlePlaces(dir), "https://cdn/");

                OneThread.Run(async () =>
                {
                    Assert(await IsCancelled(provisioner.EnsureBundleAsync(bundle, cancelled.Token)), "that is no failure");
                    Assert(hasStopped && line.Running == 0, "the download is over by then");
                    AssertEqual("", FilesIn(dir), "and leaves nothing");
                    AssertEqual(1, server.Calls, "it is not tried again");
                    return true;
                });
                Assert(File.Exists(Wait(provisioner.EnsureBundleAsync(bundle))), "the next request works");
            }
        }

        private static void Ensure_Leftovers(string root)
        {
            foreach (bool isRight in new[] { false, true })
                foreach (var (dir, server, bundle) in BothKinds(root))
                {
                    var provisioner = new BundleProvisioner(new BadLine(server), new BundlePlaces(dir), "https://cdn/");
                    string path = provisioner.GetCachePath(bundle);
                    byte[] left = isRight ? Wait(server.DownloadBytesAsync(Url(PublishBothKinds(server)[0].Hash))) : Payload("half a bun");
                    foreach (string ending in new[] { ".part", ".part.tmp", ".tmp" }) File.WriteAllBytes(path + ending, left);
                    File.WriteAllBytes(path + "0.part", left); // of another bundle, which may be on its way just now
                    int calls = server.Calls;

                    Wait(provisioner.EnsureBundleAsync(bundle));
                    AssertEqual(calls + 1, server.Calls, "it is fetched, even when the piece looks complete: nobody knows how it was written");
                    AssertEqual(500, File.ReadAllBytes(path).Length, "all of it");
                    AssertEqual(Path.GetFileName(path) + ", " + Path.GetFileName(path) + "0.part", FilesIn(dir), "the pieces are gone");
                }

            // They go before the room is measured, because they take some of it.
            var folder = Fresh(root);
            var plain = PublishBothKinds(new FakeTransport())[0];
            File.WriteAllText(Path.Combine(folder, plain.Hash + ".part"), "half a bun");
            var full = new BundleProvisioner(new FakeTransport(), new BundlePlaces(folder), "https://cdn/", diskSpace: new FakeDiskSpace { Free = 1 });
            AssertThrows<NotEnoughDiskCapacityException>(() => Wait(full.EnsureBundleAsync(plain)), "no room for the whole");
            AssertEqual("", FilesIn(folder), "but the old piece is gone");
        }

        // On a computer two programs can have the same folder: the editor and the app, or the app twice.
        private static void Ensure_SomebodyElseIsFaster(string root)
        {
            foreach (var (dir, server, bundle) in BothKinds(root))
            {
                string path = null;
                var line = new BadLine(server).Trouble(100, _ => { File.WriteAllText(path, "from the other one"); return Task.CompletedTask; });
                var provisioner = new BundleProvisioner(line, new BundlePlaces(dir), "https://cdn/");
                path = provisioner.GetCachePath(bundle);

                Wait(provisioner.EnsureBundleAsync(bundle));
                Assert(File.ReadAllText(path) == "from the other one", "it may be open, so it stays");
                AssertEqual(Path.GetFileName(path), FilesIn(dir), "and the download leaves nothing");
            }
        }

        private static void Ensure_TransportGivesUp(string root)
        {
            var bundle = new CatalogBundle { Name = "b", Hash = "h" };
            var error = Catch<RetryCountExceededException>(
                () => Wait(new BundleProvisioner(new GivingUpTransport(), new BundlePlaces(Fresh(root)), "https://cdn/").EnsureBundleAsync(bundle)),
                "nobody has cancelled, so nobody may see a cancellation");
            AssertEqual("gave up", error.InnerException.Message, "it says why");
        }

        private static void Ensure_TellsWhatArrives(string root)
        {
            foreach (var (dir, server, bundle) in BothKinds(root))
            {
                var line = new BadLine(server) { BytesAtOnce = 200 }.Trouble(400, LineBreaks);

                var heard = new Heard<long>();
                Wait(new BundleProvisioner(line, new BundlePlaces(dir), "https://cdn/").EnsureBundleAsync(bundle, heard, CancellationToken.None));
                string end = bundle.SizeBytes + ", " + bundle.SizeBytes; // the transport and then the one who has the file
                AssertEqual("200, 400, 200, 400, " + end, string.Join(", ", heard.All), "as it comes, from the beginning for each attempt");

                var atTheEnd = new Heard<long>();
                Wait(new BundleProvisioner(server, new BundlePlaces(Fresh(root)), "https://cdn/").EnsureBundleAsync(bundle, atTheEnd, CancellationToken.None));
                AssertEqual(bundle.SizeBytes.ToString(), string.Join(", ", atTheEnd.All), "a transport that cannot be watched: all of it at once");
            }
        }

        private static void TransportFile_WholeOrNothing(string root)
        {
            string folder = Path.Combine(Fresh(root), "not there yet"), path = Path.Combine(folder, "pack");
            Wait(TransportFile.WriteAsync(path, Payload("old")));
            AssertThere("pack", "old", "a transport that has all bytes at once");
            Wait(TransportFile.WriteAsync(path, async given =>
            {
                File.WriteAllText(given, "half");
                await Task.Yield();
                AssertThere("pack, pack.tmp", "old", "while the new one comes");
                File.WriteAllText(given, "new");
            }));
            AssertThere("pack", "new", "it takes the place of the older one");

            foreach (Func<string, Task> fails in new Func<string, Task>[]
            {
                given => throw new NetworkException("before the first byte"),
                async given =>
                {
                    File.WriteAllText(given, "half");
                    await Task.Yield();
                    throw new NetworkException("in the middle");
                },
            })
            {
                AssertThrows<NetworkException>(() => Wait(TransportFile.WriteAsync(path, fails)), "the error is told to the one who asked");
                AssertThere("pack", "new", "nothing of it is left, and the older one stays");
            }

            void AssertThere(string files, string whole, string when)
            {
                AssertEqual(files, FilesIn(folder), when);
                AssertEqual(whole, File.ReadAllText(path), when);
            }
        }

        /// <summary>What <see cref="FileTrouble"/> tells from now on, like in an app that has just begun.</summary>
        internal static ConcurrentQueue<string> HearFileTrouble()
        {
            var told = new ConcurrentQueue<string>();
            FileTrouble.TellTo(told.Enqueue);
            return told;
        }

        private static void FileTrouble_ToldOnce(string root)
        {
            string folder = Fresh(root), lake = Path.Combine(folder, "lake"), sea = Path.Combine(folder, "sea");
            var told = HearFileTrouble();
            foreach (string piece in new[] { lake + ".part", lake + ".part.tmp", sea + ".tmp" }) File.WriteAllText(piece, "half");

            using (new ReadOnlyFolder(folder))
            {
                for (int time = 1; time <= 3; time++) UnfinishedFile.Delete(lake);
                AssertEqual("lake.part.tmp, lake.part", string.Join(", ", told.Select(text => Path.GetFileName(text.Split('\'')[1]))), "each file once");
                Assert(told.All(text => text.Contains("' cannot be deleted: Access to the path")), "with its reason, and not: " + told.First());
                UnfinishedFile.Delete(sea);
                AssertEqual(3, told.Count, "another file is news");

                told = HearFileTrouble();
                UnfinishedFile.Delete(sea);
                AssertEqual(1, told.Count, "and so is the same one when the app runs anew");
            }
            UnfinishedFile.Delete(lake);
            UnfinishedFile.Delete(sea);
            AssertEqual("", FilesIn(folder), "now they can go");
            UnfinishedFile.Delete(Path.Combine(folder, "not there", "lake"));
            AssertEqual(1, told.Count, "what is not there is no trouble");
        }

        private static void TransportFile_StuckPiece(string root)
        {
            string folder = Fresh(root), path = Path.Combine(folder, "pack");
            var told = HearFileTrouble();
            ReadOnlyFolder locked = null;
            AssertThrows<NetworkException>(() => Wait(TransportFile.WriteAsync(path, given =>
            {
                File.WriteAllText(given, "half");
                locked = new ReadOnlyFolder(folder);
                throw new NetworkException("the line broke");
            })), "who has asked hears why there is no file");
            locked.Dispose();
            AssertEqual("pack.tmp", FilesIn(folder), "the piece could not be deleted");
            Assert(told.Single().StartsWith("'" + path + ".tmp' cannot be deleted: ", StringComparison.Ordinal), "and that is told too");
        }

        private static void DiskSpace_OfTheFolder(string root)
        {
            Assert(new DriveDiskSpace().TryGetFree(Path.Combine(Fresh(root), "not", "there", "yet"), out long free) && free > 0, "a computer says it");

            Assert(DiskFull.IsReasonFor(DiskFull.Error("full")), "the one we make");
            foreach (int number in new[] { unchecked((int)0x80070070), unchecked((int)0x80070027) })
                Assert(DiskFull.IsReasonFor(new IOException("full", number)), "the ones .NET makes");
            Assert(!DiskFull.IsReasonFor(new IOException("a broken block")), "another trouble with a file");
            Assert(!DiskFull.IsReasonFor(new NetworkException("no answer")), "and one with the network");
        }

        internal static async Task<bool> IsCancelled(Task task)
        {
            try { await task; return false; }
            catch (OperationCanceledException) { return true; }
        }

        private static void DeleteDamaged_OnlyWrongBytes(string root)
        {
            var dir = Fresh(root);
            byte[] raw = Payload("the bundle as Unity opens it, as Unity opens it, as Unity opens it");
            var transport = new FakeTransport();
            var bundles = PublishBothKinds(transport, raw, unpackedHash: "1" + ContentHash.Compute(raw).Substring(1));
            var hasher = new WatchedHasher();
            var provisioner = new BundleProvisioner(transport, new BundlePlaces(dir), "https://cdn/", hasher: hasher);

            string path = Wait(provisioner.EnsureBundleAsync(bundles[0]));
            Assert(!OneThread.Run(() => provisioner.DeleteDamagedAsync(bundles[0])).Retryable, "the bytes are right, others would not come");
            Assert(File.Exists(path), "so it stays");

            File.WriteAllBytes(path, Payload("half a bun"));
            Assert(OneThread.Run(() => provisioner.DeleteDamagedAsync(bundles[0])).Retryable, "these are not its bytes");
            Assert(!File.Exists(path), "so it goes");
            foreach (int thread in hasher.Threads)
                Assert(thread != Thread.CurrentThread.ManagedThreadId, "reading it does not hold up the thread of the caller");

            AssertEqual(path, Wait(provisioner.EnsureBundleAsync(bundles[0])), "the next request fetches it");
            AssertEqual(ContentHash.Compute(raw), ContentHash.ComputeFile(path), "whole");
            AssertEqual(2, transport.Calls, "one download for each time that it was missing");

            Assert(OneThread.Run(() => provisioner.DeleteDamagedAsync(bundles[1])).Retryable, "what is not there at all is fetched too");
            string unpacked = Wait(provisioner.EnsureBundleAsync(bundles[1]));
            Assert(OneThread.Run(() => provisioner.DeleteDamagedAsync(bundles[1])).Retryable, "a packed one is known by its unpacked bytes, here they are others");
            Assert(!File.Exists(unpacked), "so it goes too");
        }

        /// <summary>Reads a file of the cache as the test says: from a storage that is broken, or that somebody has locked. A
        /// download that is not finished it reads as it is.</summary>
        private sealed class FakeReader : IContentHasher
        {
            private readonly Sha256ContentHasher _inner = new Sha256ContentHasher();
            private readonly Func<string, string> _read;

            public FakeReader(Func<string, string> read) { _read = read; }

            public string Compute(byte[] data) => _inner.Compute(data);
            public string ComputeFile(string path) => path.EndsWith(".part", StringComparison.Ordinal) ? _inner.ComputeFile(path) : _read(path);
            public bool Verify(byte[] data, string expectedHash) => _inner.Verify(data, expectedHash);
        }

        private static void DeleteDamaged_NotReadable(string root)
        {
            foreach (var error in new Exception[] { new IOException("a broken block"), new UnauthorizedAccessException("not for you") })
            {
                var transport = new FakeTransport();
                var bundle = PublishBundles(transport, 1)[0];
                var provisioner = new BundleProvisioner(transport, new BundlePlaces(Fresh(root)), "https://cdn/", hasher: new FakeReader(_ => throw error));
                string path = Wait(provisioner.EnsureBundleAsync(bundle));

                var (retryable, why) = Wait(provisioner.DeleteDamagedAsync(bundle));
                Assert(retryable && !File.Exists(path), "what nobody can read is of no use");
                Assert(why.Contains("cannot be read (" + error.Message + ")"), "the reason is told, and not: " + why);
                AssertEqual(path, Wait(provisioner.EnsureBundleAsync(bundle)), "the next request works");
                AssertEqual(2, transport.Calls, "it has fetched it again");
            }

            // This error says nothing about the file, only that the app has to close some others first.
            var content = new FakeTransport();
            var whole = PublishBundles(content, 1)[0];
            var busy = new BundleProvisioner(content, new BundlePlaces(Fresh(root)), "https://cdn/",
                hasher: new FakeReader(_ => throw new IOException("Too many open files", unchecked((int)0x80070004))));
            string stays = Wait(busy.EnsureBundleAsync(whole));
            var end = Wait(busy.DeleteDamagedAsync(whole));
            Assert(File.Exists(stays), "without internet a whole bundle would be lost");
            Assert(end.Retryable, "it opens as soon as others are closed");
            Assert(end.Why.Contains("Too many open files"), "the reason is told, and not: " + end.Why);
        }

        private static void DeleteDamaged_NotDeletable(string root)
        {
            var dir = Fresh(root);
            var transport = new FakeTransport();
            var bundle = PublishBundles(transport, 1)[0];
            var provisioner = new BundleProvisioner(transport, new BundlePlaces(dir), "https://cdn/");
            string path = Wait(provisioner.EnsureBundleAsync(bundle));
            File.WriteAllBytes(path, Payload("half a bun"));

            using (new ReadOnlyFolder(dir))
            {
                var (retryable, why) = Wait(provisioner.DeleteDamagedAsync(bundle));
                Assert(!retryable && File.Exists(path), "it is still there");
                Assert(why.Contains("has wrong bytes and cannot be deleted: Access to the path"), "the reason is told, and not: " + why);
            }

            Assert(Wait(provisioner.DeleteDamagedAsync(bundle)).Retryable, "the next one who cannot open it tries again");
        }

        private static void DeleteDamaged_KeepsItsErrors(string root)
        {
            var transport = new FakeTransport { FailFirst = 1 };
            var bundle = PublishBundles(transport, 1)[0];
            var provisioner = new BundleProvisioner(new SlowTransport(transport), new BundlePlaces(Fresh(root)), "https://cdn/", maxAttempts: 1,
                hasher: new FakeReader(path =>
                {
                    File.Delete(path);
                    throw new InvalidOperationException("a mistake in the code");
                }));

            OneThread.Run(async () =>
            {
                var download = provisioner.EnsureBundleAsync(bundle);
                var (retryable, why) = await provisioner.DeleteDamagedAsync(bundle);
                Assert(download.IsFaulted, "the download has failed");
                Assert(retryable && why.Contains("is gone"), "the deletion tells only of the file, and not: " + why);
                return download.Exception;
            });

            string damaged = Wait(provisioner.EnsureBundleAsync(bundle));
            OneThread.Run(async () =>
            {
                var deletion = provisioner.DeleteDamagedAsync(bundle);
                Assert(SpinWait.SpinUntil(() => !File.Exists(damaged), 5000), "it works beside this thread");
                // Its turn is not over yet, for that it needs this thread.
                AssertEqual(damaged, await provisioner.EnsureBundleAsync(bundle), "who waited for a deletion fetches the bundle");
                Assert(deletion.IsFaulted, "however that ended");
                return deletion.Exception;
            });
        }

        private static void DeleteDamaged_NotInsideOfTheApp(string root)
        {
            string inside = Fresh(root), right = ContentHash.Compute(Payload("right"));
            var bundle = new CatalogBundle { Name = "b", Hash = "of the packed one", UncompressedHash = right, Local = true };
            string path = Path.Combine(inside, right + ".bundle");
            var hasher = new WatchedHasher();

            (bool Retryable, string Why) LookIn(string folder, IContentHasher reader) => OneThread.Run(() =>
                new BundleProvisioner(new FakeTransport(), new BundlePlaces(CatalogOf(bundle), folder, Fresh(root)), "https://cdn/", hasher: reader)
                    .DeleteDamagedAsync(bundle));

            void AssertDamaged(string finding, (bool Retryable, string Why) end)
            {
                Assert(!end.Retryable, "no other request brings another file");
                Assert(end.Why.Contains(finding) && end.Why.Contains("The app itself is damaged"), "it says what is broken, and not: " + end.Why);
            }

            // Then Unity has another reason, and who installs the app again gains nothing.
            File.WriteAllBytes(path, Payload("right"));
            var whole = LookIn(inside, hasher);
            Assert(!whole.Retryable && whole.Why.Contains("has the right bytes") && !whole.Why.Contains("damaged"), "it is whole, and not: " + whole.Why);
            var busy = LookIn(inside, new FakeReader(_ => throw new IOException("Too many open files", unchecked((int)0x80070004))));
            Assert(busy.Retryable, "it opens as soon as others are closed");
            Assert(busy.Why.Contains("Too many open files") && !busy.Why.Contains("damaged"), "that says nothing about the file, and not: " + busy.Why);

            AssertDamaged("cannot be read (a broken block)", LookIn(inside, new FakeReader(_ => throw new IOException("a broken block"))));
            File.WriteAllBytes(path, Payload("wrong"));
            AssertDamaged("has wrong bytes", LookIn(inside, hasher));
            Assert(File.Exists(path), "it stays");
            File.Delete(path);
            AssertDamaged("cannot be read (Could not find file", LookIn(inside, hasher));
            foreach (int thread in hasher.Threads)
                Assert(thread != Thread.CurrentThread.ManagedThreadId, "reading it does not hold up the thread of the caller");

            // In the package of an Android app .NET finds no file. That must not count as gone, and nobody can say which of the two it is.
            var (retryable, why) = LookIn(Package, hasher);
            Assert(!retryable && why.Contains("open already") && why.Contains("the app itself is damaged"), "it names both reasons, and not: " + why);
        }

        // ---- the newest catalog ------------------------------------------------------------------

        private const string ShippedName = "catalog_game_v1.0_b5_dev_aaaa.lzma"; // inside of the app
        private const string OlderName = "catalog_game_v1.0_b4_dev_cccc.lzma";
        private const string NameWithoutHash = "catalog_game_v1.0_b6_dev.lzma"; // the config does not know the hash
        private const string ServerFolder = "https://cdn/AssetBundles/Android/";

        private static string UrlOfCatalog(string file) => ServerFolder + "Catalogs/" + file;
        private static readonly string NewerName = NameOf("1.0", 6, CatalogFile("newer"));

        // A catalog that is known by the name of its bundle.
        private static Catalog CatalogOf(string mark, string contentHash = null, string uncompressedHash = null)
        {
            var bundle = new CatalogBundle { Name = mark, Hash = "file-of-" + mark, UncompressedHash = uncompressedHash };
            return new Catalog(new[] { bundle }, Array.Empty<CatalogAsset>(),
                contentHash ?? Catalog.ComputeContentHash(new[] { bundle.Hash }, new Sha256ContentHasher()));
        }

        private static string MarkOf(Catalog catalog)
        {
            foreach (var bundle in catalog.AllBundles) return bundle.Name;
            return null;
        }

        private static byte[] CatalogFile(string mark) =>
            CompressionCodecs.Default.Compress(CatalogBinary.Write(CatalogOf(mark)));

        private static string NameOf(string appVersion, int build, byte[] file) =>
            CatalogNameVersion.Compose("game", appVersion, build, "dev", ContentHash.Compute(file));

        private static void CatalogCodec_DamagedFile()
        {
            foreach (byte[] whole in new[] { CatalogFile("some"), CatalogBinary.Write(CatalogOf("some")) })
                for (int length = 0; length <= whole.Length / 2; length++)
                    AssertThrows<ContentDeliveryException>(
                        () => CatalogCodec.Decode(whole.AsSpan(0, length).ToArray(), _ => null), "the first " + length + " bytes of a catalog");
        }

        // As Unity's JSON reads a document that speaks of something else: everything is missing, and that is no error.
        private static Catalog ReadForeignJson(byte[] _) => new Catalog(Array.Empty<CatalogBundle>(), Array.Empty<CatalogAsset>());

        private static Catalog DecodeChecked(byte[] file, string name) =>
            CatalogCodec.DecodeChecked(file, name, new Sha256ContentHasher(), ReadForeignJson);

        private static void CatalogCodec_ChecksBothHashes()
        {
            foreach (byte[] file in new[] { CatalogFile("some"), CatalogBinary.Write(CatalogOf("some")) })
            {
                string name = NameOf("1.0", 6, file);
                AssertEqual("some", MarkOf(DecodeChecked(file, name)), "the file that was built");
                AssertEqual("some", MarkOf(DecodeChecked(file, NameWithoutHash)), "also under a name that does not know the hash");
                for (int i = 0; i < file.Length; i++)
                {
                    file[i] ^= 1;
                    AssertThrows<ContentDeliveryException>(() => DecodeChecked(file, name), "one wrong bit in byte " + i);
                    file[i] ^= 1;
                }
                AssertThrows<ContentDeliveryException>(() => DecodeChecked(file, NewerName), "the file of another name");
            }

            byte[] others = CatalogBinary.Write(CatalogOf("some", contentHash: Catalog.ComputeContentHash(new[] { "file-of-others" }, new Sha256ContentHasher())));
            AssertThrows<ContentDeliveryException>(() => DecodeChecked(others, NameWithoutHash), "the name knows nothing, but the catalog is not the one of these bundles");
            AssertThrows<ContentDeliveryException>(() => DecodeChecked(others, NameOf("1.0", 6, others)), "also with a name that fits");
            AssertEqual("some", MarkOf(DecodeChecked(CatalogBinary.Write(CatalogOf("some", contentHash: "")), "catalog.json")), "an old one without any hash");
        }

        private static void CatalogCodec_NamesNoPath()
        {
            // The bundles are written into the cache under these names.
            foreach (string path in new[] { "../../save.dat", "..\\save.dat", "/etc/hosts", "C:save.dat", ".." })
            {
                byte[] unpacked = CatalogBinary.Write(CatalogOf("some", uncompressedHash: path)), stored = CatalogBinary.Write(CatalogOf("/../" + path));
                AssertThrows<ContentDeliveryException>(() => DecodeChecked(unpacked, NameOf("1.0", 6, unpacked)), "the name of the unpacked file is a path: " + path);
                AssertThrows<ContentDeliveryException>(() => DecodeChecked(stored, NameOf("1.0", 6, stored)), "the name of the stored file is a path: " + path);
            }
            AssertEqual("some", MarkOf(DecodeChecked(CatalogBinary.Write(CatalogOf("some", uncompressedHash: "0011")), "catalog.lzma")), "a file name");
        }

        private static void CatalogName_SaysItsVersion()
        {
            foreach (string name in new[] { ShippedName, NewerName, OlderName })
                Assert(CatalogNameVersion.Parse(name).Parsed, "the names of these tests say their version: " + name);

            // A game and a hash can look like a version or like a number.
            foreach (string game in new[] { "game", "mini_game", "my_b2", "my_v2", "big_v2_b3" })
                foreach (string mode in new[] { null, "dev", "prod" })
                    foreach (string hash in mode == null ? new string[] { null } : new[] { null, "0011223344556677", "b3f0123456789abc", "b000000000000012" })
                    {
                        string name = CatalogNameVersion.Compose(game, "1.10", 7, mode, hash);
                        var version = CatalogNameVersion.Parse(name);
                        Assert(version.Parsed, "says its version: " + name);
                        AssertEqual("1.10", version.AppVersion, "version of the app in " + name);
                        AssertEqual(7, version.Build, "number in " + name);
                        AssertEqual(mode, version.Mode, "mode in " + name);
                        AssertEqual(hash, version.Hash, "hash in " + name);
                    }

            AssertEqual(7, CatalogNameVersion.Parse("catalog_game_v1.0_b7.json").Build, "the form before .lzma");
            foreach (string name in new[] { null, "", "catalog.json", "catalog_v42.json", "catalog_game_b7.lzma", "catalog_game_v_b7.lzma", "catalog_game_v1.0_b.lzma", "catalog_game_v1.0_beta.lzma" })
                Assert(!CatalogNameVersion.Parse(name).Parsed, "says no version: '" + name + "'");
        }

        private static void CatalogName_Order()
        {
            var ascending = new[]
            {
                new CatalogNameVersion("0.9", 50), new CatalogNameVersion("1.9", 7), new CatalogNameVersion("1.9", 8), new CatalogNameVersion("1.9", 10),
                new CatalogNameVersion("1.10", 1), new CatalogNameVersion("1.10.1", 0), new CatalogNameVersion("2.0", 0),
            };
            for (int i = 0; i < ascending.Length; i++)
                for (int k = 0; k < ascending.Length; k++)
                {
                    AssertEqual(Math.Sign(i.CompareTo(k)), Math.Sign(ascending[i].CompareTo(ascending[k])), ascending[i] + " against " + ascending[k]);
                    AssertEqual(i < k, ascending[i].IsOlderThan(ascending[k]), ascending[i] + " older than " + ascending[k]);
                }

            foreach (CatalogNameVersion version in ascending)
                Assert(!version.IsOlderThan(CatalogNameVersion.None) && !CatalogNameVersion.None.IsOlderThan(version), "nobody knows how old a name without a version is");
        }

        private static void UnfinishedFile_Names()
        {
            foreach (string file in new[] { "00112233445566ff", NewerName })
            {
                // Ours, the one that a transport makes of it, and the one of earlier versions.
                foreach (string piece in new[] { UnfinishedFile.NameOf(file), UnfinishedFile.NameOf(file) + ".tmp", file + ".tmp" })
                    AssertEqual(file, UnfinishedFile.FinishedNameOf(piece), "what becomes of " + piece);
                AssertEqual(file, UnfinishedFile.FinishedNameOf(file), "a finished file has its name");
            }
        }

        private static void Pointer_NamesNoPath()
        {
            string key = AssetBundleLayout.CatalogFileNameKey + "=";
            foreach (string name in new[] { NewerName, "catalog_v42.json", "catalog..old.lzma", ".hidden" })
            {
                Assert(RemoteCatalogPointerReader.TryParseCatalogFileName("# of today\n" + key + name + "\n", out string read), "a file name: " + name);
                AssertEqual(name, read, "as it stands there");
            }

            // None of them is the name of a file, and most of them lead to another folder, some only on Windows.
            foreach (string path in new[] { "../../save.dat", "..\\..\\save.dat", "/etc/hosts", "Android/" + NewerName, "C:save.dat", "..", ".", "" })
            {
                Assert(!RemoteCatalogPointerReader.TryParseCatalogFileName(key + path, out string read), "not a file name: " + path);
                AssertEqual(null, read, "nothing that a caller could take for one");

                var pointer = Wait(new RemoteCatalogPointerReader(ServerNaming(path)).TryReadPointerAsync("https://cdn", "Android"));
                Assert(!pointer.Resolved && pointer.CatalogFileName == null, "such a pointer names no catalog: " + path);
                Assert(pointer.Error.Contains("names no catalog") && pointer.Error.Contains(path), "and says what it names, but it says '" + pointer.Error + "'");
            }
        }

        private static void Pointer_ForOneVersion()
        {
            foreach (var (version, file) in new[]
            {
                ("1.0", "remote-catalog-pointer-1.0.txt"), ("2_0 beta", "remote-catalog-pointer-2-0-beta.txt"), ("", "remote-catalog-pointer-0.txt"),
            })
            {
                AssertEqual(file, AssetBundleLayout.RemoteCatalogPointerFileNameFor(version), "it spells the version as the names of the catalogs do");
                Assert(AssetBundleLayout.IsRemoteCatalogPointer(file) && !AssetBundleLayout.IsShippableBundle("Android/" + file), "it is no bundle: " + file);
            }
            Assert(AssetBundleLayout.IsRemoteCatalogPointer(AssetBundleLayout.RemoteCatalogPointerFileName), "the general one is a pointer too");
            foreach (string other in new[]
            {
                AssetBundleLayout.EmbeddedCatalogPointerFileName, AssetBundleLayout.RemoteCatalogPointerFileName + ".meta", NewerName, "00112233445566ff", "",
            })
                Assert(!AssetBundleLayout.IsRemoteCatalogPointer(other), "no pointer on the server: '" + other + "'");

            var server = ServerNaming(OlderName);
            var reader = new RemoteCatalogPointerReader(server);
            Assert(!Wait(reader.TryReadPointerAsync("https://cdn", "Android", "1.1", default)).Resolved,
                "nothing is published for this version, and the general pointer can name the content of another one");
            server.Put(ServerFolder + AssetBundleLayout.RemoteCatalogPointerFileNameFor("1.1"), Payload(AssetBundleLayout.CatalogFileNameKey + "=" + NewerName));
            AssertEqual(NewerName, Wait(reader.TryReadPointerAsync("https://cdn", "Android", "1.1", default)).CatalogFileName, "the one of the version");
            AssertEqual(OlderName, Wait(reader.TryReadPointerAsync("https://cdn", "Android")).CatalogFileName, "the general one");
            AssertEqual(3, server.Calls, "each time one file was asked for");
        }

        /// <summary>A server whose pointer names this catalog. The catalog itself is only there when the test puts it.</summary>
        private static FakeTransport ServerNaming(string catalog)
        {
            var server = new FakeTransport();
            server.Put(ServerFolder + AssetBundleLayout.RemoteCatalogPointerFileName,
                Payload(AssetBundleLayout.CatalogFileNameKey + "=" + catalog));
            return server;
        }

        private static AcquiredCatalog Acquire(
            IDownloadTransport server, string cache, string shipped = ShippedName, string origin = "https://cdn", string nameInConfig = null,
            CancellationToken cancellationToken = default, TimeSpan? pointerTimeLimit = null, TimeSpan? catalogTimeLimit = null)
        {
            var acquirer = new CatalogAcquirer(server, cache, new Sha256ContentHasher(), ReadForeignJson, pointerTimeLimit, catalogTimeLimit);
            return Wait(acquirer.AcquireAsync(
                new RemoteContentConfig(origin, "Android", nameInConfig),
                shipped == null ? null : CatalogOf("shipped"), shipped, cancellationToken));
        }

        private static void AssertShippedOpens(AcquiredCatalog opened, string reason, string when, string shipped = ShippedName)
        {
            Assert(opened.Catalog != null, "a catalog opens: " + when);
            AssertEqual("shipped", MarkOf(opened.Catalog), "it is the one inside of the app: " + when);
            AssertEqual(CatalogSource.Embedded, opened.Source, "and the source says so: " + when);
            Assert(opened.Problem != null && opened.Problem.Contains(reason) && opened.Problem.Contains(shipped),
                "the problem names '" + reason + "' and what is used instead: " + when + ", but it is '" + opened.Problem + "'");
        }

        private static void AssertNewestOpens(AcquiredCatalog opened, CatalogSource source, string when)
        {
            Assert(opened.Catalog != null, "a catalog opens: " + when + ", but the problem is '" + opened.Problem + "'");
            AssertEqual("newer", MarkOf(opened.Catalog), "it is the newest one: " + when);
            AssertEqual(source, opened.Source, "where it comes from: " + when);
        }

        // Everything that can go wrong between the server and the app, with a word that has to be in the reason.
        private static IEnumerable<(string When, FakeTransport Server, string Reason)> BrokenServers()
        {
            byte[] good = CatalogFile("newer"), unpacked = CatalogBinary.Write(CatalogOf("newer")), oneBit = CatalogFile("newer");
            oneBit[oneBit.Length / 2] ^= 1;
            yield return ("no answer", new FakeTransport(), "404");
            var silent = new FakeTransport();
            silent.Put(ServerFolder + AssetBundleLayout.RemoteCatalogPointerFileName, null); // UnityWebRequest has no bytes then
            yield return ("an answer without content", silent, AssetBundleLayout.RemoteCatalogPointerFileName);
            yield return ("the named file is missing", ServerNaming(NewerName), "404");
            foreach (var (when, damaged) in new[]
            {
                ("an empty file", new byte[0]),
                ("a page of the network instead of the file", Payload("<html><body>Please log in to this network</body></html>")),
                ("half of the file", good.AsSpan(0, good.Length / 2).ToArray()),
                ("half of a file without compression", unpacked.AsSpan(0, unpacked.Length / 2).ToArray()),
                ("one wrong bit", oneBit),
                ("another catalog under this name", CatalogFile("another")),
            })
            {
                var server = ServerNaming(NewerName);
                server.Put(UrlOfCatalog(NewerName), damaged);
                yield return (when, server, NewerName);
            }
        }

        private static void Acquire_DownloadsThenOpensCached(string root)
        {
            var cache = Path.Combine(Fresh(root), "not", "there", "yet");
            var server = ServerNaming(NewerName);
            server.Put(UrlOfCatalog(NewerName), CatalogFile("newer"));

            var first = Acquire(server, cache);
            AssertEqual("newer", MarkOf(first.Catalog), "the catalog the server names");
            AssertEqual(CatalogSource.Download, first.Source, "downloaded the first time");
            AssertEqual(null, first.Problem, "nothing went wrong");

            var second = Acquire(server, cache);
            AssertEqual("newer", MarkOf(second.Catalog), "the same catalog");
            AssertEqual(CatalogSource.Cached, second.Source, "from the cache the second time");
            AssertEqual(null, second.Problem, "nothing went wrong");
            AssertEqual(3, server.Calls, "two pointers and one catalog");
            AssertEqual(NewerName, FilesIn(cache), "the cache has the catalog and nothing else");
        }

        private static void Acquire_EmbeddedIsNewest(string root)
        {
            var server = ServerNaming(ShippedName);
            var opened = Acquire(server, Fresh(root));
            AssertEqual("shipped", MarkOf(opened.Catalog), "the one inside of the app");
            AssertEqual(CatalogSource.Embedded, opened.Source, "opened directly");
            AssertEqual(null, opened.Problem, "nothing went wrong");
            AssertEqual(1, server.Calls, "only the pointer was read");
        }

        private static void Acquire_FallsBackToEmbedded(string root)
        {
            foreach (var (when, server, reason) in BrokenServers())
                foreach (string nameInConfig in new[] { null, NewerName, ShippedName })
                {
                    var cache = Fresh(root);
                    AssertShippedOpens(Acquire(server, cache, nameInConfig: nameInConfig), reason, when);
                    AssertEqual(0, Directory.GetFiles(cache).Length, "nothing broken is kept: " + when);
                }
        }

        private static void Acquire_FailsWithoutEmbedded(string root)
        {
            foreach (var (when, server, reason) in BrokenServers())
                foreach (string nameInConfig in new[] { null, NewerName })
                {
                    var opened = Acquire(server, Fresh(root), shipped: null, nameInConfig: nameInConfig);
                    Assert(opened.Catalog == null, "no catalog: " + when);
                    AssertEqual(CatalogSource.Download, opened.Source, "it should have come from the server: " + when);
                    Assert(opened.Problem.Contains(reason), "the problem says why: " + when + ", but it is '" + opened.Problem + "'");
                }
        }

        private static void Acquire_DamagedCopyHeals(string root)
        {
            // The app of an earlier version was closed while it wrote the catalog. Or the storage has lost a bit: such a catalog
            // still opens, and names a bundle that nobody has.
            byte[] good = CatalogFile("newer"), half = good.AsSpan(0, good.Length / 2).ToArray(), otherBit = CatalogFile("newes");
            foreach (var (damaged, shipped) in new[] { (half, ShippedName), (half, null), (otherBit, ShippedName), (otherBit, null) })
            {
                var cache = Fresh(root);
                var copy = Path.Combine(cache, NewerName);
                File.WriteAllBytes(copy, damaged);
                var server = ServerNaming(NewerName);

                var silent = Acquire(server, cache, shipped);
                Assert(silent.Problem.Contains(copy) && silent.Problem.Contains("404"),
                    "the copy is damaged and the server does not have it: both are told, but it is '" + silent.Problem + "'");
                AssertEqual(shipped == null ? null : "shipped", silent.Catalog == null ? null : MarkOf(silent.Catalog), "what opens then");

                server.Put(UrlOfCatalog(NewerName), good);
                var healed = Acquire(server, cache, shipped);
                AssertNewestOpens(healed, CatalogSource.Download, "a damaged copy and a server that answers");
                Assert(healed.Problem != null && healed.Problem.Contains(copy), "the log says that the copy was damaged, but it is '" + healed.Problem + "'");

                var next = Acquire(server, cache, shipped);
                AssertNewestOpens(next, CatalogSource.Cached, "the start after that");
                AssertEqual(null, next.Problem, "the good copy has taken the place of the damaged one");
            }
        }

        private static void Acquire_CannotKeepTheCopy(string root)
        {
            var server = ServerNaming(NewerName);
            server.Put(UrlOfCatalog(NewerName), CatalogFile("newer"));
            foreach (string shipped in new[] { ShippedName, null })
            {
                // A file stands where the folder has to be: as on a full disk, nothing can be written.
                var cache = Path.Combine(Fresh(root), "taken");
                File.WriteAllText(cache, "no folder");

                var opened = Acquire(server, cache, shipped);
                AssertNewestOpens(opened, CatalogSource.Download, "the copy cannot be written");
                Assert(opened.Problem != null && opened.Problem.Contains(Path.Combine(cache, NewerName)),
                    "the problem says what could not be written, but it is '" + opened.Problem + "'");
            }

            // It is written under another name, so an app that is closed in the middle leaves no half of a catalog.
            var folder = Fresh(root);
            Directory.CreateDirectory(Path.Combine(folder, NewerName + ".part")); // here it cannot
            AssertNewestOpens(Acquire(server, folder), CatalogSource.Download, "the place for the unfinished copy is taken");
            AssertEqual("", FilesIn(folder), "nothing was written under the name of the catalog");
            Directory.Delete(Path.Combine(folder, NewerName + ".part"));
            Directory.CreateDirectory(Path.Combine(folder, NewerName)); // and here it cannot get its name
            AssertNewestOpens(Acquire(server, folder), CatalogSource.Download, "the place for the copy is taken");
            AssertEqual("", FilesIn(folder), "the unfinished copy is gone again");
        }

        private static void Acquire_PathInPointer(string root)
        {
            foreach (string shipped in new[] { ShippedName, null })
            {
                var folder = Fresh(root);
                var cache = Path.Combine(folder, "AssetBundles", "Android");
                Directory.CreateDirectory(cache);
                var save = Path.Combine(folder, "save.dat");
                File.WriteAllText(save, "the stickers of the player");

                foreach (string path in new[] { "../../save.dat", "../../evil.lzma", save })
                {
                    var server = ServerNaming(path);
                    server.Put(UrlOfCatalog(path), CatalogFile("evil"));

                    var opened = Acquire(server, cache, shipped);
                    if (shipped == null) Assert(opened.Catalog == null && opened.Problem.Contains("names no catalog"), "nothing opens: " + path);
                    else AssertShippedOpens(opened, "names no catalog", path);
                    AssertEqual(1, server.Calls, "only the pointer is asked for: " + path);
                }

                AssertEqual("the stickers of the player", File.ReadAllText(save), "a file outside of the cache is not touched");
                AssertEqual(1, Directory.GetFiles(folder).Length, "and none is written there");
            }
        }

        private static void Acquire_WithoutServer(string root)
        {
            var server = new FakeTransport();
            foreach (string origin in new[] { null, string.Empty })
            {
                var opened = Acquire(server, Fresh(root), origin: origin, nameInConfig: NewerName);
                AssertEqual("shipped", MarkOf(opened.Catalog), "the one inside of the app is the required one");
                AssertEqual(CatalogSource.Embedded, opened.Source, "opened directly");
                AssertEqual(null, opened.Problem, "that is no problem");

                foreach (string nameInConfig in new[] { null, NewerName })
                {
                    var nothing = Acquire(server, Fresh(root), shipped: null, origin: origin, nameInConfig: nameInConfig);
                    Assert(nothing.Catalog == null, "no server and nothing inside of the app: there is no catalog");
                    Assert(nothing.Problem.Contains("no server address"), "the problem says so, but it is '" + nothing.Problem + "'");
                }

                var cache = Fresh(root);
                File.WriteAllBytes(Path.Combine(cache, NewerName), CatalogFile("newer"));
                AssertNewestOpens(Acquire(server, cache, shipped: null, origin: origin, nameInConfig: NewerName), CatalogSource.Cached, "a copy of an earlier start");
                File.WriteAllBytes(Path.Combine(cache, NewerName), new byte[0]);
                var damaged = Acquire(server, cache, shipped: null, origin: origin, nameInConfig: NewerName);
                Assert(damaged.Catalog == null && damaged.Problem.Contains(NewerName) && damaged.Problem.Contains("no server address"),
                    "a damaged copy and nobody to ask: both are told, but it is '" + damaged.Problem + "'");
            }
            AssertEqual(0, server.Calls, "nobody was asked");
        }

        private static void Acquire_OlderThanApp(string root)
        {
            // The hash at the end can begin with the letter of the number.
            const string olderB = "catalog_game_v1.0_b4_dev_b3f0123456789abc.lzma", shippedB = "catalog_game_v1.0_b5_dev_b5aa.lzma";
            foreach (string older in new[] { OlderName, olderB, "catalog_game_v0.9_b99_dev_dddd.lzma" })
                foreach (string shipped in new[] { ShippedName, shippedB })
                {
                    var server = ServerNaming(older);
                    server.Put(UrlOfCatalog(older), CatalogFile("older"));
                    AssertShippedOpens(Acquire(server, Fresh(root), shipped), older, older + " against " + shipped, shipped);
                    AssertEqual(1, server.Calls, "the older one is not downloaded: " + older + " against " + shipped);
                }

            foreach (string newer in new[] { NewerName, NameOf("1.0", 10, CatalogFile("newer")), NameOf("1.1", 0, CatalogFile("newer")) })
                foreach (string shipped in new[] { ShippedName, shippedB })
                {
                    var server = ServerNaming(newer);
                    server.Put(UrlOfCatalog(newer), CatalogFile("newer"));
                    AssertNewestOpens(Acquire(server, Fresh(root), shipped), CatalogSource.Download, newer + " against " + shipped);
                }
        }

        private static void Acquire_ServerNamesNone(string root)
        {
            var server = new FakeTransport();
            server.Put(ServerFolder + AssetBundleLayout.RemoteCatalogPointerFileName, Payload("# nothing published yet"));

            AssertShippedOpens(Acquire(server, Fresh(root)), "names no catalog", "a pointer without a name");
            var nothing = Acquire(server, Fresh(root), shipped: null, nameInConfig: string.Empty);
            Assert(nothing.Catalog == null && nothing.Problem.Contains("names no catalog"), "the problem says so, but it is '" + nothing.Problem + "'");
            AssertEqual(2, server.Calls, "only the pointer is asked for, a folder is not");

            server.Put(UrlOfCatalog(NewerName), CatalogFile("newer"));
            var byConfig = Acquire(server, Fresh(root), nameInConfig: NewerName);
            AssertEqual("newer", MarkOf(byConfig.Catalog), "a server without a pointer still serves the catalog the config names");
        }

        // The Wi-Fi of a hotel answers every question with a page of its own, as long as nobody has logged in.
        private static void Acquire_PageInsteadOfAnAnswer(string root)
        {
            foreach (string page in new[] { "<html><body>Please log in</body></html>", "{}", "{\"error\":\"please log in\"}" })
            {
                var hotel = new FakeTransport();
                foreach (string url in new[] { ServerFolder + AssetBundleLayout.RemoteCatalogPointerFileName, UrlOfCatalog(NameWithoutHash) })
                    hotel.Put(url, Payload(page));
                var cache = Fresh(root);
                AssertShippedOpens(Acquire(hotel, cache, nameInConfig: NameWithoutHash), NameWithoutHash, page);
                Assert(Acquire(hotel, cache, shipped: null, nameInConfig: NameWithoutHash).Catalog == null, "with nothing inside of the app, nothing opens: " + page);
                AssertEqual(4, hotel.Calls, "each time the pointer and the catalog: " + page);
                AssertEqual("", FilesIn(cache), "the page is not kept: " + page);
            }
        }

        private static void Acquire_Cancellation(string root)
        {
            var server = ServerNaming(NewerName);
            server.Put(UrlOfCatalog(NewerName), CatalogFile("newer"));
            foreach (int answers in new[] { 0, 1 }) // while the pointer comes, and while the catalog comes
                using (var cancelled = new CancellationTokenSource())
                {
                    var line = new BadLine(server);
                    for (int i = 0; i < answers; i++) line.Trouble(int.MaxValue, null);
                    line.Trouble(20, stop => { cancelled.Cancel(); return IsSilent(stop); });
                    var cache = Fresh(root);
                    AssertThrows<OperationCanceledException>(
                        () => Acquire(line, cache, cancellationToken: cancelled.Token), "the caller gives up after " + answers + " answers");
                    AssertEqual("", FilesIn(cache), "nothing is kept");
                }

            AssertShippedOpens(Acquire(new GivingUpTransport(), Fresh(root), nameInConfig: NewerName), "gave up", "the transport gives up");
        }

        /// <summary>Does not answer from a certain request on, and does not listen when somebody cancels.</summary>
        private sealed class DeafTransport : IDownloadTransport
        {
            private readonly IDownloadTransport _server;
            private int _answers;

            public DeafTransport(IDownloadTransport server, int answers) { _server = server; _answers = answers; }

            public Task<byte[]> DownloadBytesAsync(string url, CancellationToken cancellationToken = default) =>
                _answers-- > 0 ? _server.DownloadBytesAsync(url, cancellationToken) : new TaskCompletionSource<byte[]>().Task;

            public Task DownloadToFileAsync(string url, string destinationPath, CancellationToken cancellationToken = default) =>
                throw new NotSupportedException();
        }

        private static void Acquire_TimeLimits(string root)
        {
            TimeSpan soon = TimeSpan.FromMilliseconds(50), never = TimeSpan.FromHours(1);
            var server = ServerNaming(NewerName);
            server.Put(UrlOfCatalog(NewerName), CatalogFile("newer"));

            // The pointer does not come, then the catalog does not come. Each has a limit of its own.
            foreach (var (answers, pointer, catalog) in new[] { (0, soon, never), (1, never, soon) })
            {
                var deaf = Acquire(new DeafTransport(server, answers), Fresh(root), pointerTimeLimit: pointer, catalogTimeLimit: catalog);
                AssertShippedOpens(deaf, "did not come within 0", "a transport that never ends");
                Assert(deaf.Problem.Contains(answers == 0 ? AssetBundleLayout.RemoteCatalogPointerFileName : NewerName), "it says what did not come, and not: " + deaf.Problem);

                var line = new BadLine(server);
                for (int i = 0; i < answers; i++) line.Trouble(int.MaxValue, null);
                line.Trouble(20, IsSilent);
                AssertShippedOpens(Acquire(line, Fresh(root), pointerTimeLimit: pointer, catalogTimeLimit: catalog), "did not come within 0", "it falls silent in the middle");
                Wait(Until(() => line.Running == 0, "the download is cancelled then"));
            }

            // One that ends with an error when it is cancelled has nobody any more who looks at it. Apps report such errors.
            var forgotten = new List<Exception>();
            EventHandler<UnobservedTaskExceptionEventArgs> hear = (_, e) => { lock (forgotten) forgotten.Add(e.Exception); };
            TaskScheduler.UnobservedTaskException += hear;
            for (int i = 0; i < 10; i++)
                Acquire(new BadLine(server).Trouble(0, async stop => { while (!stop.IsCancellationRequested) await Task.Delay(1); throw new IOException("closed"); }),
                    Fresh(root), pointerTimeLimit: TimeSpan.FromMilliseconds(5));
            for (int i = 0; i < 5; i++) { Thread.Sleep(10); GC.Collect(); GC.WaitForPendingFinalizers(); }
            TaskScheduler.UnobservedTaskException -= hear;
            AssertEqual(0, forgotten.Count, "nobody hears of it");

            // "Without a limit" is a very long one. A timer only counts up to 24 days.
            foreach (var limit in new[] { never, TimeSpan.FromDays(25), TimeSpan.MaxValue })
            {
                var inTime = new BadLine(server) { Pause = TimeSpan.FromMilliseconds(1) };
                AssertNewestOpens(Acquire(inTime, Fresh(root), pointerTimeLimit: limit, catalogTimeLimit: limit), CatalogSource.Download, "slow, but in time: " + limit);
            }

            using (var cancelled = new CancellationTokenSource(20))
                AssertThrows<OperationCanceledException>(
                    () => Acquire(new DeafTransport(server, 0), Fresh(root), cancellationToken: cancelled.Token), "the caller does not wait for the limit");

            // Who shares out his time can have none left for this.
            foreach (var none in new[] { TimeSpan.Zero, TimeSpan.FromSeconds(-5) })
            {
                int calls = server.Calls;
                AssertShippedOpens(Acquire(server, Fresh(root), pointerTimeLimit: none), "no time is left", "for the pointer: " + none);
                AssertEqual(calls, server.Calls, "then nobody is asked");
                AssertShippedOpens(Acquire(server, Fresh(root), catalogTimeLimit: none), "no time is left", "for the catalog: " + none);
                AssertEqual(calls + 1, server.Calls, "only for the pointer");
            }

            var watch = System.Diagnostics.Stopwatch.StartNew();
            var one = new RemoteCatalogPointerReader(new DeafTransport(server, 0), soon);
            Assert(!Wait(one.TryReadPointerAsync("https://cdn", "Android")).Resolved && watch.Elapsed < TimeSpan.FromSeconds(5), "the reader alone has a limit too");
        }

        private static void Acquire_TellsBothReasons(string root)
        {
            var server = new FakeTransport();
            server.Put(UrlOfCatalog(NewerName), Payload("rubbish"));
            string problem = Acquire(server, Fresh(root), shipped: null, nameInConfig: NewerName).Problem;
            Assert(problem.Contains(AssetBundleLayout.RemoteCatalogPointerFileName), "why the name of the config was tried, but it is '" + problem + "'");
            Assert(problem.Contains(NewerName), "and why that one did not open, but it is '" + problem + "'");
        }

        /// <summary>A transport with a time limit of its own, which ends as a cancellation nobody asked for.</summary>
        private sealed class GivingUpTransport : IDownloadTransport
        {
            public Task<byte[]> DownloadBytesAsync(string url, CancellationToken cancellationToken = default) =>
                Task.FromException<byte[]>(new OperationCanceledException("gave up"));

            public Task DownloadToFileAsync(string url, string destinationPath, CancellationToken cancellationToken = default) =>
                DownloadBytesAsync(url, cancellationToken);
        }

        private static void RankedList_Order()
        {
            var line = new RankedList<string>();
            line.Add("last", 9);
            line.Add("project", 1);
            line.Add("server", 5);
            line.Add("newer server", 5);
            line.Add("first", 0);
            AssertEqual("first, project, newer server, server, last", string.Join(", ", line), "by rank, a later one before its equals");

            Assert(line.Remove("project"), "it was there");
            Assert(!line.Remove("project"), "and is not any more");
            line.Add("project again", 1);
            AssertEqual("first, project again, newer server, server, last", string.Join(", ", line), "an item that comes back goes to its rank");
            AssertEqual("project again", line[1], "readable by index");
            AssertEqual(5, line.Count, "none is lost");

            line.Add("server", 9); // a second place, by mistake
            Assert(line.Replace("server", "other server"), "it was there");
            AssertEqual("first, project again, newer server, other server, other server, last", string.Join(", ", line), "in every place of the old one");
            Assert(!line.Replace("server", "third server"), "and is nowhere any more");
            line.Add("newest server", 5);
            AssertEqual("newest server", line[2], "the ranks have stayed: " + string.Join(", ", line));
            Assert(line.HasRank(5) && !line.HasRank(4), "the ranks that are there");

            line.Clear();
            Assert(!line.HasRank(5), "none after a clear");
            line.Add("only", 3);
            AssertEqual("only", string.Join(", ", line), "empty after a clear");
        }

        private static void FolderSweep_KeepsOnlyNamed(string root)
        {
            var dir = Fresh(root);
            foreach (string name in new[]
            {
                "pack1", "pack1.meta", "pointer.txt",            // of this build; Unity has not seen the pointer yet
                "old", "old.meta", "catalog_old.lzma", "gone.meta", "Other.meta", "Kept.meta",
            })
                File.WriteAllText(Path.Combine(dir, name), name);
            foreach (string folder in new[] { "Other", "Kept" })
            {
                Directory.CreateDirectory(Path.Combine(dir, folder, "deep"));
                File.WriteAllText(Path.Combine(dir, folder, "deep", "pack1"), "a file of the same name somewhere else");
            }

            FolderSweep.KeepOnly(dir, new HashSet<string> { "pack1", "pointer.txt", "not written", "Kept" });

            AssertEqual("Kept, Kept.meta, pack1, pack1.meta, pointer.txt", NamesOf(Directory.GetFileSystemEntries(dir)), "the build and nothing else");
            AssertEqual("pack1", File.ReadAllText(Path.Combine(dir, "pack1")), "what stays is not touched");
            Assert(File.Exists(Path.Combine(dir, "Kept", "deep", "pack1")), "and a folder keeps all that is in it");
        }

        /// <summary>A thing that comes when the test says so. Counts how often it was loaded and closed, and hears of failures.</summary>
        private sealed class SlowThing
        {
            private readonly Queue<TaskCompletionSource<string>> _running = new Queue<TaskCompletionSource<string>>();
            public readonly SharedLoads<string, string, string> Loads;
            public readonly List<string> Unused = new List<string>();
            public readonly List<Exception> Failures = new List<Exception>();
            public readonly List<string> Overtaken = new List<string>();
            public int Loaded, Closed;

            public SlowThing(bool isClosedLater = false)
            {
                Loads = new SharedLoads<string, string, string>(
                    (key, thing) => Closed++, isClosedLater ? Unused.Add : (Action<string>)null, (key, e) => Overtaken.Add(key + ": " + e.Message));
            }

            public SharedLoads<string, string, string>.Reference Take(string owner) => Loads.Take("key", owner, Load, Failures.Add);

            private Task<string> Load()
            {
                Loaded++;
                var load = new TaskCompletionSource<string>();
                _running.Enqueue(load);
                return load.Task;
            }

            /// <summary>The oldest load that still runs. From now on the one after it is the oldest.</summary>
            public TaskCompletionSource<string> TakeOutTheOldest() => _running.Dequeue();
            public void Comes(string thing) => TakeOutTheOldest().SetResult(thing);
            public void Fails(Exception e) => TakeOutTheOldest().SetException(e);
        }

        private static void SharedLoads_ManyAtOnce()
        {
            var slow = new SlowThing();
            var references = new List<SharedLoads<string, string, string>.Reference>();
            for (int i = 0; i < 100; i++) references.Add(slow.Take("owner " + i % 7));
            var waiting = references.ConvertAll(reference => reference.GetAsync());

            Assert(!slow.Loads.IsLoaded("key") && !slow.Loads.Loaded.Any(), "it is not there yet");
            AssertEqual(100, slow.Loads.CountOf("key"), "and everybody holds it already");
            slow.Comes("thing");
            foreach (var one in waiting) AssertEqual("thing", Wait(one), "all get it");
            AssertEqual(1, slow.Loaded, "one load for all");

            var late = slow.Take("late").GetAsync();
            Assert(late.IsCompleted, "what is there is given without waiting");
            AssertEqual("thing", Wait(late), "and it is the same thing");
            slow.Loads.GiveBack("key", "late");

            for (int i = 0; i < 99; i++) { references[i].GiveBack(); references[i].GiveBack(); }
            AssertEqual(0, slow.Closed, "one holds it still, however often the others give back");
            references[99].GiveBack();
            references[99].GiveBack();
            AssertEqual(1, slow.Closed, "the last one closes it, once");
            Assert(!slow.Loads.IsLoaded("key"), "it is gone");

            slow.Take("owner 1");
            AssertEqual(2, slow.Loaded, "who asks now loads it again");

            int closed = 0;
            var quick = new SharedLoads<string, string, string>((key, thing) => closed++);
            var atOnce = quick.Take("key", "owner", () => Task.FromResult("thing"));
            AssertEqual("thing", Wait(atOnce.GetAsync()), "a load that ends at once");
            AssertEqual(0, closed, "is held by the one who asked");
        }

        private static void SharedLoads_ErrorReachesAll()
        {
            var slow = new SlowThing();
            SharedLoads<string, string, string>.Reference again = null;
            async Task<string> AskAgain(Task<string> first)
            {
                try { return await first; }
                catch (IOException)
                {
                    again = slow.Take("a"); // at once, before the others have heard of the error
                    return await again.GetAsync();
                }
            }
            var references = new[] { slow.Take("a"), slow.Take("a"), slow.Take("b") };
            var stubborn = AskAgain(references[0].GetAsync());
            var second = references[1].GetAsync();
            var third = references[2].GetAsync();

            slow.Fails(new IOException("the line broke"));
            AssertThrows<IOException>(() => Wait(second), "the second hears of it");
            AssertThrows<IOException>(() => Wait(third), "the third too");
            AssertEqual(2, slow.Loaded, "only the one that asked again made a second load");
            AssertEqual(1, slow.Loads.CountOf("key"), "nothing is kept of the first one");

            foreach (var old in references) old.GiveBack();
            Assert(!again.IsGivenBack, "what the failed ones give back is not taken from the new one");
            slow.Comes("thing");
            AssertEqual("thing", Wait(stubborn), "the next request works");
            AssertEqual(0, slow.Closed, "and holds it");
            again.GiveBack();
            AssertEqual(1, slow.Closed, "until it is given back");
        }

        private static void SharedLoads_NothingFound()
        {
            var slow = new SlowThing();
            var first = slow.Take("a").GetAsync();
            var second = slow.Take("b").GetAsync();
            slow.Comes(null);
            AssertEqual(null, Wait(first), "there is no such thing");
            AssertEqual(null, Wait(second), "for nobody");
            AssertEqual(0, slow.Loads.CountOf("key"), "nobody holds it");
            AssertEqual(1, slow.Loaded, "one load for both");

            var later = slow.Take("a").GetAsync();
            slow.Comes("thing");
            AssertEqual("thing", Wait(later), "now there is one");
            AssertEqual(0, slow.Closed, "and there was nothing to close before");
        }

        private static void SharedLoads_GivenBackWhileLoading()
        {
            var alone = new SlowThing();
            var reference = alone.Take("a");
            var waiting = reference.GetAsync();
            reference.GiveBack();
            AssertEqual(0, alone.Closed, "there is nothing to close yet");
            alone.Comes("thing");
            AssertEqual(1, alone.Closed, "nobody wants it, so it does not stay open");
            AssertEqual(null, Wait(waiting), "and it is not handed out closed");
            AssertEqual(0, new List<KeyValuePair<string, string>>(alone.Loads.Loaded).Count, "nothing is left");

            var shared = new SlowThing();
            var gone = shared.Take("a").GetAsync();
            shared.Take("gone altogether");
            var stays = shared.Take("b").GetAsync();
            Assert(shared.Loads.GiveBack("key", "a"), "by the owner and not by the reference");
            shared.Loads.GiveBackAll("gone altogether");
            shared.Comes("thing");
            AssertEqual(null, Wait(gone), "he has given it back");
            AssertEqual("thing", Wait(stays), "the other one still wants it");
            AssertEqual(0, shared.Closed, "and holds it");
            AssertEqual(1, shared.Loads.CountOf("key"), "he alone");

            var wantedAgain = new SlowThing();
            wantedAgain.Take("a").GiveBack();
            var second = wantedAgain.Take("a").GetAsync();
            wantedAgain.Comes("thing");
            AssertEqual("thing", Wait(second), "asked for again while it still loads");
            AssertEqual(1, wantedAgain.Loaded, "the load that runs is good enough");
            AssertEqual(0, wantedAgain.Closed, "and it stays open");
        }

        private static void SharedLoads_OneOfTwo()
        {
            var byOwner = new SlowThing();
            var first = byOwner.Take("a").GetAsync();
            var second = byOwner.Take("a").GetAsync();
            byOwner.Loads.GiveBack("key", "a");
            byOwner.Comes("thing");
            AssertEqual("thing", Wait(first), "nobody knows which one he meant");
            AssertEqual("thing", Wait(second), "so both of them have it");
            AssertEqual(1, byOwner.Loads.CountOf("key"), "with the one that he still holds");

            var byReference = new SlowThing();
            var ends = byReference.Take("a");
            var stays = byReference.Take("a");
            ends.GiveBack();
            byReference.Comes("thing");
            AssertEqual(null, Wait(ends.GetAsync()), "this is the one he meant");
            AssertEqual("thing", Wait(stays.GetAsync()), "and this one he wants");
            AssertEqual(1, byReference.Loads.CountOf("key"), "and holds");
        }

        private static void SharedLoads_OnlyWhatIsHeld()
        {
            var slow = new SlowThing();
            slow.Take("a");
            slow.Take("a");
            slow.Take("b");
            slow.Comes("thing");

            Assert(!slow.Loads.GiveBack("key", "c"), "he holds nothing");
            Assert(!slow.Loads.GiveBack("other key", "a"), "nobody has asked for that");
            Assert(slow.Loads.GiveBack("key", "a"), "the first of two");
            Assert(slow.Loads.GiveBack("key", "a"), "the second");
            Assert(!slow.Loads.GiveBack("key", "a"), "there is no third");
            AssertEqual(0, slow.Closed, "the one of the other owner was not touched");
            AssertEqual("b", string.Join(", ", slow.Loads.OwnersOf("key").Keys), "he holds it still");

            slow.Take("b");
            slow.Loads.GiveBackAll("b");
            AssertEqual(1, slow.Closed, "all of his at once, and it is closed once");
            slow.Loads.GiveBackAll("b");
            AssertEqual(1, slow.Closed, "a second time changes nothing");
        }

        private static void SharedLoads_ClosedLater()
        {
            var slow = new SlowThing(isClosedLater: true);
            var reference = slow.Take("a");
            reference.GiveBack();
            slow.Loads.CloseUnused("key");
            AssertEqual(0, slow.Unused.Count, "nothing is unused as long as it loads");
            slow.Comes("thing");
            AssertEqual(1, slow.Unused.Count, "now it is there, and nobody holds it");
            Assert(slow.Loads.IsLoaded("key"), "it is not closed by itself");

            var again = slow.Take("a");
            slow.Loads.CloseUnused("key");
            AssertEqual(0, slow.Closed, "it was asked for again, so it stays");
            AssertEqual(1, slow.Loaded, "without a new load");

            again.GiveBack();
            AssertEqual(2, slow.Unused.Count, "unused again");
            slow.Loads.CloseUnused("key");
            slow.Loads.CloseUnused("key");
            AssertEqual(1, slow.Closed, "closed, once");
        }

        private static void SharedLoads_FailureIsToldOnce()
        {
            var slow = new SlowThing();
            int toldBefore = -1;
            async Task<string> Listen(Task<string> load)
            {
                try { return await load; }
                finally { toldBefore = slow.Failures.Count; }
            }
            var first = Listen(slow.Take("a").GetAsync());
            for (int i = 0; i < 19; i++) slow.Take("a");
            var reason = new IOException("the line broke");
            slow.Fails(reason);
            AssertThrows<IOException>(() => Wait(first), "who waits gets the reason");
            AssertEqual(1, slow.Failures.Count, "it is told once for all twenty");
            Assert(ReferenceEquals(reason, slow.Failures[0]), "with the reason itself");
            AssertEqual(1, toldBefore, "and before the first of them hears of it");

            var nothing = slow.Take("a").GetAsync();
            slow.Comes(null);
            AssertEqual(null, Wait(nothing), "there is no such thing");
            AssertEqual(2, slow.Failures.Count, "that is told too");
            AssertEqual(null, slow.Failures[1], "without an error");

            slow.Take("a");
            slow.Comes("thing");
            AssertEqual(2, slow.Failures.Count, "a load that works is not told");

            // The one who is told can ask again, and gets a new load and not the one that has just failed.
            var loads = new SharedLoads<string, string, string>((key, thing) => { });
            Task<string> again = null;
            loads.Take("key", "a", () => Task.FromResult<string>(null),
                _ => again = loads.Take("key", "a", () => Task.FromResult("thing")).GetAsync());
            AssertEqual("thing", Wait(again), "the next one works");
        }

        private static void SharedLoads_NoFailure()
        {
            var slow = new SlowThing();
            var cancelled = slow.Take("a").GetAsync();
            slow.Fails(new OperationCanceledException());
            AssertThrows<OperationCanceledException>(() => Wait(cancelled), "who waits hears of it");
            AssertEqual(0, slow.Failures.Count, "cancelled is not failed");

            slow.Take("a").GiveBack();
            slow.Fails(new IOException("the line broke"));
            slow.Take("a").GiveBack();
            slow.Comes(null);
            AssertEqual(0, slow.Failures.Count, "nobody waits for it any more");

            slow.Take("a").GiveBack();
            slow.Take("b");
            slow.Fails(new IOException("the line broke"));
            AssertEqual(1, slow.Failures.Count, "one of the two still waits");
        }

        /// <summary>Things with a number for each load, and a list of those that were closed.</summary>
        private sealed class Numbered
        {
            public readonly SharedLoads<string, string, string> Loads;
            public readonly List<string> Closed = new List<string>(), Unused = new List<string>();
            private int _loaded;

            public Numbered(bool isClosedLater = false)
            {
                Loads = new SharedLoads<string, string, string>((key, thing) => Closed.Add(thing), isClosedLater ? Unused.Add : (Action<string>)null);
            }

            public SharedLoads<string, string, string>.Reference Take(string key, string owner) =>
                Loads.Take(key, owner, () => Task.FromResult(key + ++_loaded));

            public string ClosedOnes => string.Join(", ", Closed);

            public string HeldOnes
            {
                get
                {
                    var held = new List<string>();
                    foreach (var (key, thing, owners) in Loads.StillHeld) held.Add(key + "/" + thing + " of " + string.Join(" and ", owners.Keys));
                    held.Sort(StringComparer.Ordinal);
                    return string.Join(", ", held);
                }
            }
        }

        private static void SharedLoads_SetAside()
        {
            var things = new Numbered(isClosedLater: true);
            var ann = things.Take("a", "ann");
            things.Take("a", "ben");
            var other = things.Take("b", "ann");
            things.Loads.SetAside(thing => thing == "a1");
            Assert(!things.Loads.IsLoaded("a") && things.Loads.CountOf("a") == 0, "nobody would get it any more");
            Assert(things.Loads.IsLoaded("b"), "the other one was not meant");
            AssertEqual("a1", Wait(ann.GetAsync()), "who has it keeps it");
            AssertEqual("a/a1 of ann and ben", things.HeldOnes, "and that can be seen");

            var next = things.Take("a", "cleo");
            AssertEqual("a3", Wait(next.GetAsync()), "the next request gets a new one");
            AssertEqual("cleo", string.Join(", ", things.Loads.OwnersOf("a").Keys), "which has nothing to do with those who hold the old one");
            AssertEqual("a3", string.Join(", ", new List<KeyValuePair<string, string>>(things.Loads.Loaded).FindAll(p => p.Key == "a").ConvertAll(p => p.Value)), "it is the one that is there");

            ann.GiveBack();
            ann.GiveBack();
            AssertEqual("", things.ClosedOnes, "ben has the old one still");
            Assert(things.Loads.GiveBack("a", "ben"), "he gives it back without a reference");
            AssertEqual("a1", things.ClosedOnes, "the last one closes it");
            AssertEqual("", string.Join(", ", things.Unused), "at once: nobody can ask for it again");
            Assert(!things.Loads.GiveBack("a", "ben"), "he holds nothing of the new one");
            AssertEqual("", things.HeldOnes, "nothing is left of the old one");
            AssertEqual(1, things.Loads.CountOf("a"), "and the new one was never touched");

            // A second time, while one is still held from the first time.
            things.Loads.SetAside(thing => thing == "a3");
            things.Take("a", "dan");
            things.Loads.SetAside(_ => true);
            AssertEqual("a/a3 of cleo, a/a4 of dan, b/b2 of ann", things.HeldOnes, "several of one key too");
            other.GiveBack();
            next.GiveBack();
            things.Loads.GiveBackAll("dan");
            AssertEqual("a1, b2, a3, a4", things.ClosedOnes, "each is closed once, by the one who had it");
        }

        private static void SharedLoads_SetAsideUnused()
        {
            var things = new Numbered(isClosedLater: true);
            things.Take("a", "ann").GiveBack();
            AssertEqual("a", string.Join(", ", things.Unused), "it waits for its closing");
            things.Loads.SetAside(_ => true);
            AssertEqual("a1", things.ClosedOnes, "that comes now, there is nothing to wait for");
            AssertEqual("", things.HeldOnes, "nobody holds it");
            things.Loads.CloseUnused("a");
            AssertEqual("a1", things.ClosedOnes, "when the wait would have been over nothing is left to close");
        }

        private static void SharedLoads_BeginsAgain()
        {
            // The first load brings something, that is closed.
            var slow = new SlowThing();
            var ann = slow.Take("ann").GetAsync();
            slow.Loads.SetAside(_ => throw new InvalidOperationException("there is nothing to ask about"));
            AssertEqual(2, slow.Loaded, "it is loaded again");
            AssertEqual(1, slow.Loads.CountOf("key"), "for the one who waits");
            var ben = slow.Take("ben").GetAsync();
            slow.Comes("first");
            Assert(!ann.IsCompleted && !slow.Loads.IsLoaded("key"), "nobody gets the first one");
            AssertEqual(1, slow.Closed, "it is closed");
            slow.Comes("second");
            AssertEqual("second and second", Wait(ann) + " and " + Wait(ben), "for those who waited before and since");
            AssertEqual(1, slow.Closed, "that one stays");

            // The first load fails, the second is outdated too, and the third finds nothing.
            slow = new SlowThing();
            ann = slow.Take("ann").GetAsync();
            slow.Loads.SetAside(_ => true);
            slow.Fails(new InvalidOperationException("the first one"));
            slow.Loads.SetAside(_ => true);
            AssertEqual(3, slow.Loaded, "as often as it takes");
            slow.Comes(null);
            AssertEqual(0, slow.Failures.Count, "nothing has failed yet");
            slow.Comes(null);
            AssertEqual(null, Wait(ann), "this one counts");
            AssertEqual(1, slow.Failures.Count, "and is told");
            AssertEqual("key: the first one", string.Join(", ", slow.Overtaken), "the error of the first one is not lost, but it is no failure");
            AssertEqual(0, slow.Closed, "there was nothing to close");

            // The first load is cancelled, which a change does to most of them.
            slow = new SlowThing();
            ann = slow.Take("ann").GetAsync();
            slow.Loads.SetAside(_ => true);
            slow.Fails(new OperationCanceledException());
            slow.Comes("second");
            AssertEqual("second", Wait(ann), "it begins again like any other");
            AssertEqual(0, slow.Overtaken.Count, "and that is no error");

            // Nobody waits any more.
            slow = new SlowThing();
            var reference = slow.Take("ann");
            ann = reference.GetAsync();
            reference.GiveBack();
            slow.Loads.SetAside(_ => true);
            AssertEqual(null, Wait(ann), "she has given it back");
            AssertEqual(1, slow.Loaded, "so it is not loaded again");
            slow.Fails(new InvalidOperationException("the first one"));
            Assert(slow.Loads.CountOf("key") == 0 && slow.Failures.Count == 0, "nothing is left of it");
            AssertEqual(1, slow.Overtaken.Count, "but its error");

            // The first load has ended already when somebody looks, but it was overtaken before.
            var closed = new List<string>();
            var loads = new SharedLoads<string, string, string>((key, thing) => closed.Add(thing));
            int loaded = 0;
            var quick = loads.Take("key", "ann", () =>
            {
                if (++loaded == 1) loads.SetAside(_ => true);
                return Task.FromResult("thing " + loaded);
            });
            AssertEqual("thing 2", Wait(quick.GetAsync()), "she gets the next one");
            AssertEqual("thing 1", string.Join(", ", closed), "and that one is closed");
        }

        private static void SharedLoads_AnOldLoadThatHangs()
        {
            var slow = new SlowThing();
            var ann = slow.Take("ann").GetAsync();
            slow.Loads.SetAside(_ => true);
            var hangs = slow.TakeOutTheOldest();
            slow.Comes("second");
            AssertEqual("second", Wait(ann), "she does not wait for the first one");
            AssertEqual("second", Wait(slow.Take("ben").GetAsync()), "nor does who asks later");
            hangs.SetResult("first");
            AssertEqual(1, slow.Closed, "when it comes after all, it is closed");
            Assert(slow.Loads.IsLoaded("key") && slow.Loads.CountOf("key") == 2, "and the one that everybody has stays");

            // Nobody waited for it when it was set aside.
            slow = new SlowThing();
            slow.Take("ann").GiveBack();
            slow.Loads.SetAside(_ => true);
            hangs = slow.TakeOutTheOldest();
            var ben = slow.Take("ben").GetAsync();
            slow.Comes("second");
            AssertEqual("second", Wait(ben), "who asks now gets a load of his own");
            hangs.SetException(new InvalidOperationException("the first one"));
            AssertEqual("key: the first one", string.Join(", ", slow.Overtaken), "that one failed much later");
            Assert(slow.Failures.Count == 0 && slow.Loads.IsLoaded("key"), "which changes nothing for him");
        }

        private static void SharedLoads_OldOneFirst()
        {
            var things = new Numbered();
            things.Take("a", "ann");
            things.Loads.SetAside(_ => true);
            things.Take("a", "ann");
            things.Loads.GiveBack("a", "ann");
            AssertEqual("a1", things.ClosedOnes, "the old one");
            things.Loads.GiveBack("a", "ann");
            AssertEqual("a1, a2", things.ClosedOnes, "then the new one");

            things.Take("a", "ann");
            things.Loads.SetAside(_ => true);
            var certain = things.Take("a", "ann");
            certain.GiveBack();
            AssertEqual("a1, a2, a4", things.ClosedOnes, "by its reference the one that is meant");
            things.Take("a", "ann");
            things.Take("a", "ben");
            things.Loads.GiveBackAllSetAside("ann");
            AssertEqual("a1, a2, a4, a3", things.ClosedOnes, "only what was set aside");
            AssertEqual(2, things.Loads.CountOf("a"), "the new one has both");

            things.Loads.SetAside(_ => true);
            things.Take("a", "ann");
            things.Loads.GiveBackAll("ann");
            AssertEqual("a1, a2, a4, a3, a6", things.ClosedOnes, "all of hers, and of the old one only hers");
            AssertEqual("a/a5 of ben", things.HeldOnes, "he has it still");

            things.Take("b", "ann");
            things.Loads.SetAside(_ => true);
            things.Take("a", "ann");
            Assert(things.Loads.GiveBack("a", "ann"), "she has one, though the old one of this key is his, and her old one has another key");
            AssertEqual("a1, a2, a4, a3, a6, a8", things.ClosedOnes, "that one");
            AssertEqual("a/a5 of ben, b/b7 of ann", things.HeldOnes, "the old ones are still held");

            var twice = new Numbered();
            twice.Take("a", "ann");
            twice.Take("a", "ann");
            twice.Loads.SetAside(_ => true);
            twice.Loads.GiveBack("a", "ann");
            AssertEqual("", twice.ClosedOnes, "she has asked twice, so she has it still");
            twice.Loads.GiveBack("a", "ann");
            AssertEqual("a1", twice.ClosedOnes, "now nobody has it");
            for (int i = 0; i < 2; i++)
            {
                twice.Take("a", "ann");
                twice.Loads.SetAside(_ => true);
            }
            twice.Loads.GiveBack("a", "ann");
            AssertEqual("a1, a2", twice.ClosedOnes, "of two that were set aside the older one");
        }

        private static void GrowingPause_EveryFrame()
        {
            var pause = new GrowingPause<string>();
            var told = new List<int>();
            int silentInAll = 0;
            const int framesPerSecond = 32; // a power of two, so that the times are exact
            for (int frame = 0; frame <= 200 * framesPerSecond; frame++)
            {
                if (!pause.IsOver("pack", (double)frame / framesPerSecond, out int silent)) continue;
                told.Add(frame / framesPerSecond);
                silentInAll += silent;
            }
            AssertEqual("0, 1, 3, 7, 15, 31, 63, 123, 183", string.Join(", ", told), "the seconds in which it was told");
            AssertEqual(183 * framesPerSecond - 8, silentInAll, "every other time was counted, up to the last word");
        }

        private static void GrowingPause_Forgets()
        {
            var pause = new GrowingPause<string>();
            Assert(pause.IsOver("a", 100, out _), "the first time");
            Assert(!pause.IsOver("a", 100, out _), "in the same moment");
            Assert(pause.IsOver("b", 100, out _), "another one has nothing to do with it");
            Assert(pause.IsOver("a", 101, out int silent), "somebody tries again a second later");
            AssertEqual(1, silent, "one time was silent");
            Assert(!pause.IsOver("a", 102, out _), "the pause is longer now");
            Assert(pause.IsSilent("a", 102.9), "so there is no need to try it again");
            Assert(!pause.IsSilent("a", 103) && !pause.IsSilent("new", 103), "until there is a word for it");
            Assert(pause.IsOver("a", 103, out silent), "two seconds");
            AssertEqual(2, silent, "it counts from the last word on, also what was not tried");

            pause.Forget("a");
            Assert(pause.IsOver("a", 103, out silent), "it had worked, so this is a new trouble");
            AssertEqual(0, silent, "which was never silent");
            Assert(!pause.IsOver("a", 103.5, out _), "and has a pause of its own");
            Assert(pause.IsOver("a", 104, out _), "which begins with one second again");
            pause.Clear();
            Assert(pause.IsOver("a", 104, out _) && pause.IsOver("b", 104, out _), "nothing is left of any of them");
        }

        private static void ClosableWork_Closes()
        {
            var idle = new ClosableWork("the shop");
            idle.Begin().Dispose();
            Assert(!idle.IsClosed && !idle.Closing.IsCancellationRequested, "nobody has closed it, however little it has to do");
            Assert(idle.CloseAsync().IsCompleted && idle.IsClosed, "nothing runs, so it is closed at once");

            var work = new ClosableWork("the shop");
            work.Begin().Dispose(); // ended long before the closing, and says nothing about it
            var first = work.Begin();
            var second = work.Begin();
            var stopped = Task.Delay(Timeout.Infinite, work.Closing);
            var closed = work.CloseAsync();
            var closedAgain = work.CloseAsync();
            Assert(work.IsClosed, "who wants to use it is told so from now on, not only when the last work has ended");
            Assert(stopped.IsCanceled, "what waits for something is told to stop");
            var late = Catch<ObjectDisposedException>(() => work.Begin(), "nothing new begins");
            Assert(late.Message.Contains("is closed") && late.Message.Contains("the shop"), "who comes later is told why: " + late.Message);

            first.Dispose();
            Assert(!closed.IsCompleted, "the second one still runs");
            second.Dispose();
            Assert(closed.IsCompleted && closedAgain.IsCompleted, "that was the last one");
            Assert(work.CloseAsync().IsCompleted, "and it stays closed");
        }

        private static void SpeedMeter_DirectTransitions()
        {
            var meter = new DownloadSpeedMeter(1000); // 1000 B/s threshold
            int changes = 0; DownloadSpeedRating lastRating = DownloadSpeedRating.Good;
            int bad = 0, good = 0;
            meter.RatingChanged += r => { changes++; lastRating = r; };
            meter.BadDetected += () => bad++;
            meter.GoodDetected += () => good++;

            AssertEqual(DownloadSpeedRating.Good, meter.Rating, "starts optimistic (Good)");
            meter.Sample(2000);  // still good — no transition
            AssertEqual(0, changes, "no event while staying Good");
            meter.Sample(500);   // Good → Bad
            AssertEqual(1, changes, "one transition to Bad");
            AssertEqual(1, bad, "BadDetected fired");
            AssertEqual(DownloadSpeedRating.Bad, lastRating, "rating is Bad");
            meter.Sample(400);   // still bad — no transition
            AssertEqual(1, changes, "no event while staying Bad");
            meter.Sample(5000);  // Bad → Good
            AssertEqual(2, changes, "one transition back to Good");
            AssertEqual(1, good, "GoodDetected fired");
        }

        private static void SpeedMeter_IntervalGating()
        {
            var meter = new DownloadSpeedMeter(1000) { CheckInterval = 1.0 };
            int bad = 0;
            meter.BadDetected += () => bad++;

            meter.Sample(0.0, 0);      // seed baseline (no classification)
            meter.Sample(0.5, 100);    // 0.5s elapsed < interval → ignored (a burst can't flip it)
            AssertEqual(0, bad, "sub-interval reading ignored");
            meter.Sample(2.0, 300);    // now 2.0s since baseline, 300 bytes → 150 B/s < 1000 → Bad
            AssertEqual(1, bad, "slow sustained rate classified Bad once the interval elapsed");
        }

        private static void DeferredQueue_ReleasesAfterFrames()
        {
            var q = new DeferredUnloadQueue<int>(frames: 2);
            var released = new List<int>();
            q.Enqueue(7, currentFrame: 100);
            q.Pump(101, released.Add);  // 1 frame later — still in the grace window
            AssertEqual(0, released.Count, "not released before the window elapses");
            Assert(q.IsQueued(7), "still queued");
            q.Pump(102, released.Add);  // 2 frames later — due
            AssertEqual(1, released.Count, "released once the window elapses");
            AssertEqual(7, released[0], "released the right key");
            Assert(!q.IsQueued(7), "dropped from the queue after release");
        }

        private static void DeferredQueue_CancelRevives()
        {
            var q = new DeferredUnloadQueue<int>(frames: 2);
            var released = new List<int>();
            q.Enqueue(5, 100);
            Assert(q.Cancel(5), "cancel reports a pending release existed");
            q.Pump(200, released.Add); // long past the window
            AssertEqual(0, released.Count, "a cancelled (re-acquired) key is never released");
            AssertEqual(0, q.Count, "queue empty after cancel");
        }

        private static void DeferredQueue_Flush()
        {
            var q = new DeferredUnloadQueue<int>(frames: 100);
            var released = new List<int>();
            q.Enqueue(1, 0); q.Enqueue(2, 0); q.Enqueue(3, 0);
            q.Flush(released.Add); // even well within the window, flush releases everything now
            released.Sort();
            AssertEqual(3, released.Count, "flush released all pending keys");
            AssertEqual(0, q.Count, "queue empty after flush");
        }

        private static void Lzma_PooledConcurrent()
        {
            // Distinct payloads compressed once, then decompressed many times concurrently through the decoder +
            // buffer pools, alternating the array and stream entry points. A pooling/reset bug shows as corruption.
            var rng = new Random(555);
            const int n = 24;
            var raws = new byte[n][];
            var comps = new byte[n][];
            for (int i = 0; i < n; i++)
            {
                raws[i] = new byte[2000 + i * 137];
                rng.NextBytes(raws[i]);
                for (int j = 0; j < 300 && j < raws[i].Length; j++) raws[i][j] = (byte)(i & 0xFF); // compressible head
                comps[i] = CompressionCodecs.Default.Compress(raws[i]);
            }

            int failures = 0;
            var tasks = new List<Task>();
            for (int t = 0; t < 64; t++)
            {
                int idx = t % n;
                bool stream = (t & 1) == 0;
                tasks.Add(Task.Run(() =>
                {
                    byte[] got;
                    if (stream)
                    {
                        using (var ms = new MemoryStream())
                        {
                            Lzma.DecompressInto(comps[idx], ms);
                            got = ms.ToArray();
                        }
                    }
                    else got = CompressionCodecs.Default.Decompress(comps[idx]);

                    if (got.Length != raws[idx].Length) { Interlocked.Increment(ref failures); return; }
                    for (int k = 0; k < got.Length; k++)
                        if (got[k] != raws[idx][k]) { Interlocked.Increment(ref failures); return; }
                }));
            }
            Task.WaitAll(tasks.ToArray());
            Assert(failures == 0, "all concurrent pooled decompressions correct (failures=" + failures + ")");
        }

        private static void Lzma_WrapsWindow()
        {
            // Output larger than the 4 MB DictSize forces the decoder's circular window to wrap + flush mid-stream;
            // a wrap bug shows as corruption past the boundary. Repetitive content compresses fast and yields long
            // matches that span the boundary.
            var data = new byte[5 * 1024 * 1024];
            for (int i = 0; i < data.Length; i++) data[i] = (byte)("PFoundContentDelivery"[i % 21]);
            Assert(LzmaRoundTrips(data), "round-trip identity across the window wrap (output > DictSize)");
        }

        private static bool LzmaRoundTrips(byte[] data)
        {
            byte[] back = CompressionCodecs.Default.Decompress(CompressionCodecs.Default.Compress(data));
            if (back.Length != data.Length) return false;
            for (int i = 0; i < data.Length; i++) if (back[i] != data[i]) return false;
            return true;
        }

        internal static void Assert(bool condition, string what)
        {
            if (!condition) throw new Exception("assertion failed: " + what);
        }

        internal static void AssertEqual<T>(T expected, T actual, string what)
        {
            if (!Equals(expected, actual))
                throw new Exception("expected <" + expected + "> but got <" + actual + "> for " + what);
        }

        internal static void AssertThrows<TException>(Action action, string what) where TException : Exception
        {
            try { action(); }
            catch (TException) { return; }
            catch (Exception e) { throw new Exception("expected " + typeof(TException).Name + " but got " + e.GetType().Name + " for " + what); }
            throw new Exception("expected " + typeof(TException).Name + " but nothing was thrown for " + what);
        }
    }
}
