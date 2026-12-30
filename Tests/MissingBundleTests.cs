using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.U2D;
using PFound.ContentDelivery.Core;
using PFound.ContentDelivery.Transport;

namespace PFound.ContentDelivery.Tests
{
    /// <summary>
    /// A bundle does not come and many assets need it: what the game hears, and what is in the log. That is counted, because it
    /// is written on the main thread and a player pays for it.
    /// </summary>
    public sealed class MissingBundleTests
    {
        private const string Hash = "0123456789abcdef";
        private static readonly string[] Addresses = Enumerable.Range(0, 120).Select(i => $"camping/props/thing_{i}").ToArray();

        private string _root;
        private readonly List<(string Address, Exception Reason)> _failed = new List<(string, Exception)>();

        [SetUp]
        public void Begin()
        {
            _root = Path.Combine(Application.temporaryCachePath, "pf_cd_missing_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _failed.Clear();
            AssetManager.ResetForTests();
            AssetManager.LoadFailed += (address, reason) => _failed.Add((address.Value, reason));
        }

        [TearDown]
        public void End()
        {
            AssetManager.ResetForTests();
            Directory.Delete(_root, true);
        }

        private string Server => new Uri(Path.Combine(_root, "server")).AbsoluteUri; // there is nothing in it
        private string CachedFile => Path.Combine(_root, "cache", Hash);

        // All addresses need one bundle, which does not come: it is missing on the server, or the device has no room for it. Every
        // second one lies in another bundle that needs it, like a place that needs the common pictures.
        // Without room each load fails at once, before the next one is asked for.
        private RemoteBundleAssetSource RegisterSource(bool hasRoom)
        {
            var catalog = new Catalog(
                new[]
                {
                    new CatalogBundle { Name = "core", Hash = Hash, SizeBytes = 1000, Dependencies = Array.Empty<string>() },
                    new CatalogBundle { Name = "yard", Hash = "fedcba9876543210", SizeBytes = 1000, Dependencies = new[] { "core" } },
                },
                Addresses.Select((a, i) => new CatalogAsset { Address = a, Bundle = i % 2 == 0 ? "core" : "yard", AssetName = a }).ToArray());
            var source = new RemoteBundleAssetSource(catalog, new UnityWebRequestTransport(), new BundlePlaces(Path.Combine(_root, "cache")), Server,
                diskSpace: new FakeDiskSpace { Free = hasRoom ? 1 << 30 : 10 });
            AssetManager.RegisterSource(source);
            return source;
        }

        private static async UniTask Ask(params string[] addresses)
        {
            var handles = addresses.Select(a => AssetManager.LoadAssetAsync<GameObject>(a)).ToArray();
            await UniTask.WhenAll(handles.Select(h => h.Task));
            Assert.IsTrue(handles.All(h => h.Status == AssetLoadingStatus.Failed));
        }

        private static string LineOf(string address, string type = "GameObject") =>
            $"[ContentDelivery] Load failed for '{address}' as {type}: the bundle 'core' did not come.";

        [UnityTest]
        public IEnumerator IsToldOnceWithItsStory_AndEachAddressInOneShortLine([Values] bool hasRoom) => UniTask.ToCoroutine(async () =>
        {
            RegisterSource(hasRoom);
            using var log = new HeardInTheLog();
            await Ask(Addresses.Concat(Addresses).ToArray()); // 240 requests

            string story = log.Texts[0];
            StringAssert.StartsWith("[ContentDelivery] The bundle 'core' did not come.", story, "the first one, before all that need it");
            string firstLine = story.Split('\n')[0]; // more is not seen in a console or by a test of a game
            StringAssert.Contains($"'{CachedFile}'", firstLine, "the place on the device");
            StringAssert.Contains(hasRoom ? $"'{Server}/{Hash}'" : "needs 1000 bytes, and only 10 are free", firstLine);
            if (hasRoom) StringAssert.Contains("404", firstLine, "the last error");

            CollectionAssert.AreEqual(Addresses.Select(a => LineOf(a)), log.Texts.Skip(1), "each address once, in one line");
            Assert.IsTrue(log.Types.All(type => type == LogType.Error));
            Assert.IsTrue(log.Stacks.All(stack => stack == ""), "a stack is longer than all the rest");
            int letters = log.Texts.Sum(text => text.Length);
            int lines = log.Texts.Sum(text => text.Split('\n').Length);
            Debug.Log($"[ContentDelivery] {log.Texts.Count} messages with {lines} lines and {letters} letters, {story.Length} of them for the bundle.");
            Assert.Less(lines, 200);
            Assert.Less(letters, 30000);

            CollectionAssert.AreEquivalent(hasRoom ? Addresses : Addresses.Concat(Addresses), _failed.Select(f => f.Address), "one event for each load");
            Assert.AreEqual(hasRoom ? typeof(RetryCountExceededException) : typeof(NotEnoughDiskCapacityException), _failed[0].Reason.GetType(), "a game can tell them apart");
        });

        [UnityTest]
        public IEnumerator AskedForAgainAndAgain_IsToldAgainAfterAPause() => UniTask.ToCoroutine(async () =>
        {
            RegisterSource(hasRoom: false);
            using var log = new HeardInTheLog();
            await Ask(Addresses[0]);
            Assert.AreEqual(2, log.Texts.Count, "the bundle and the address");
            await Ask(Addresses[0], Addresses[0]);
            Assert.AreEqual(2, log.Texts.Count, "nothing new");
            await Ask(Addresses[1]);
            CollectionAssert.AreEqual(new[] { LineOf(Addresses[1]) }, log.Texts.Skip(2), "another address that needs it has a word of its own");

            await UniTask.WaitForSeconds(1.1f, ignoreTimeScale: true);
            await Ask(Addresses[0]);
            Assert.AreEqual(5, log.Texts.Count, "somebody tries again a little later, and hears of both again");
            StringAssert.EndsWith(" (+3 since this was last said)", log.Texts[3].Split('\n')[0], "the bundle, in the line that a console shows");
            Assert.AreEqual(LineOf(Addresses[0]) + " (+2 since this was last said)", log.Texts[4]);
            Assert.AreEqual(5, _failed.Count, "the event leaves nothing out");
        });

        [UnityTest]
        public IEnumerator APreloadTellsItToo_AndTheLoadsAfterItDoNotTellItAgain() => UniTask.ToCoroutine(async () =>
        {
            var source = RegisterSource(hasRoom: false);
            using var log = new HeardInTheLog();
            var result = await source.PreloadAsync(AssetPhase.Deferred);
            Assert.AreEqual(2, result.Failed);
            Assert.AreEqual(2, log.Texts.Count, "each bundle has a story of its own");
            StringAssert.StartsWith("[ContentDelivery] The bundle 'core' did not come.", log.Texts[0]);
            StringAssert.StartsWith("[ContentDelivery] The bundle 'yard' did not come.", log.Texts[1]);
            Assert.IsTrue(log.Stacks.All(stack => stack == ""));

            await source.PreloadAsync(AssetPhase.Deferred);
            await Ask(Addresses[0]);
            CollectionAssert.AreEqual(new[] { LineOf(Addresses[0]) }, log.Texts.Skip(2), "only the address is news");
        });

        // Unity asks for an atlas by itself, and nobody waits for the answer.
        [UnityTest]
        public IEnumerator AnAtlasThatNeedsIt_HasOneShortLineToo() => UniTask.ToCoroutine(async () =>
        {
            RegisterSource(hasRoom: false);
            var menu = new SpriteAtlas();
            AssetManager.RegisterSource(new FakeAssetSource { Map = { ["menu"] = menu } });
            var given = new List<SpriteAtlas>();
            using var log = new HeardInTheLog();
            SpriteAtlasBinder.Enable();
            foreach (string tag in new[] { "menu", Addresses[0], Addresses[1], "ghost" }) SpriteAtlasBinder.OnAtlasRequested(tag, given.Add);
            await AssetManager.LoadAssetAsync<SpriteAtlas>("ghost"); // the same load as the last of them
            await UniTask.Yield();
            SpriteAtlasBinder.Disable();

            CollectionAssert.AreEqual(new[] { menu }, given, "for the others the request stays open");
            Assert.AreEqual(4, log.Texts.Count, "the bundle, the two that need it, and the one that nobody knows");
            CollectionAssert.AreEqual(new[] { LineOf(Addresses[0], "SpriteAtlas"), LineOf(Addresses[1], "SpriteAtlas") }, log.Texts.Skip(1).Take(2));
            Assert.IsTrue(log.Stacks.Take(3).All(stack => stack == ""));
            StringAssert.StartsWith("[ContentDelivery] SpriteAtlas 'ghost' could not be resolved", log.Texts[3], "nothing else would say it");
        });
    }
}
