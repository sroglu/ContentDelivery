using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using PFound.ContentDelivery.Core;
using PFound.ContentDelivery.Transport;

namespace PFound.ContentDelivery.Tests
{
    /// <summary>
    /// Covers phased preload (G1). Bundles here are arbitrary
    /// content-addressed byte payloads, not real AssetBundles — a preload operates purely at the
    /// provision (download → verify → cache) layer, below any AssetBundle load, so no bundle build is needed.
    /// The origin is a local directory served over file://, exactly as a CDN would.
    /// </summary>
    public sealed class DistributionPhaseTests
    {
        private string _root;
        private string _remote;   // CDN stand-in
        private string _cache;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Application.temporaryCachePath, "pf_cd_dist_" + Guid.NewGuid().ToString("N"));
            _remote = Path.Combine(_root, "remote");
            _cache = Path.Combine(_root, "cache");
            Directory.CreateDirectory(_remote);
            Directory.CreateDirectory(_cache);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        private static string Url(string dir) => new Uri(dir).AbsoluteUri;

        private static string Publish(string originDir, byte[] bytes)
        {
            string hash = ContentHash.Compute(bytes);
            File.WriteAllBytes(Path.Combine(originDir, hash), bytes); // content-addressed object
            return hash;
        }

        [UnityTest]
        public IEnumerator Preload_ProvisionsOnlyUpToPhase_AndWalksDependencies() => UniTask.ToCoroutine(async () =>
        {
            // shared ← essential (Essential), standard (Standard). Preloading Essential must bring down the
            // essential bundle AND its shared dependency, but NOT the standard-phase bundle.
            byte[] sharedBytes = Encoding.UTF8.GetBytes("shared-dep");
            byte[] essBytes = Encoding.UTF8.GetBytes("boot-content");
            byte[] stdBytes = Encoding.UTF8.GetBytes("world-content");
            string sharedHash = Publish(_remote, sharedBytes);
            string essHash = Publish(_remote, essBytes);
            string stdHash = Publish(_remote, stdBytes);

            var catalog = new Catalog(
                new[]
                {
                    new CatalogBundle { Name = "shared", Hash = sharedHash, Dependencies = Array.Empty<string>() },
                    new CatalogBundle { Name = "essential", Hash = essHash, Dependencies = new[] { "shared" } },
                    new CatalogBundle { Name = "standard", Hash = stdHash, Dependencies = Array.Empty<string>() },
                },
                new[]
                {
                    new CatalogAsset { Address = "boot/ui", Bundle = "essential", AssetName = "boot/ui", Phase = (int)AssetPhase.Essential },
                    new CatalogAsset { Address = "world/level", Bundle = "standard", AssetName = "world/level", Phase = (int)AssetPhase.Standard },
                });

            // Payloads here are published via the SHA-256 ContentHash helper, so pin the source to SHA-256
            // (the app default is xxHash3; the build pipeline names with the same hasher the source verifies with).
            var source = new RemoteBundleAssetSource(
                catalog, new UnityWebRequestTransport(), new BundlePlaces(_cache), Url(_remote), new Sha256ContentHasher());

            await source.PreloadAsync(AssetPhase.Essential);
            Assert.IsTrue(File.Exists(Path.Combine(_cache, essHash)), "essential bundle should be provisioned");
            Assert.IsTrue(File.Exists(Path.Combine(_cache, sharedHash)), "essential's dependency should be provisioned too");
            Assert.IsFalse(File.Exists(Path.Combine(_cache, stdHash)), "standard-phase content must NOT be provisioned by an Essential preload");

            await source.PreloadAsync(AssetPhase.Standard);
            Assert.IsTrue(File.Exists(Path.Combine(_cache, stdHash)), "standard content provisions once its phase is preloaded");
        });

        [UnityTest]
        public IEnumerator Preload_SaysHowItEnded() => UniTask.ToCoroutine(async () =>
        {
            byte[] forest = Encoding.UTF8.GetBytes("the forest with its trees"), lake = Encoding.UTF8.GetBytes("the lake");
            var catalog = new Catalog(
                new[]
                {
                    new CatalogBundle { Name = "forest", Hash = Publish(_remote, forest), SizeBytes = forest.Length },
                    new CatalogBundle { Name = "lake", Hash = Publish(_remote, lake), SizeBytes = lake.Length },
                },
                new[]
                {
                    new CatalogAsset { Address = "forest", Bundle = "forest", AssetName = "forest", Phase = (int)AssetPhase.Essential },
                    new CatalogAsset { Address = "lake", Bundle = "lake", AssetName = "lake", Phase = (int)AssetPhase.Essential },
                });
            var disk = new FakeDiskSpace { Free = forest.Length + lake.Length - 1 };
            var source = new RemoteBundleAssetSource(
                catalog, new UnityWebRequestTransport(), new BundlePlaces(_cache), Url(_remote), new Sha256ContentHasher(), disk);

            foreach (string name in new[] { "forest", "lake" })
                LogAssert.Expect(LogType.Error, new Regex($"The bundle '{name}' did not come.*bytes, and only"));
            var result = await source.PreloadAsync(AssetPhase.Essential);
            Assert.AreEqual(2, result.Failed, "one byte is missing, so nothing is downloaded");
            CollectionAssert.AreEqual(new[] { "forest", "lake" }, result.Failures.Select(failure => failure.Bundle.Name));
            Assert.IsInstanceOf<NotEnoughDiskCapacityException>(result.Failures[0].Error);
            CollectionAssert.IsEmpty(Directory.GetFiles(_cache));

            disk.Free = long.MaxValue;
            float last = 0;
            result = await source.PreloadAsync(AssetPhase.Essential, new Bar(now => last = now.Fraction));
            Assert.AreEqual(2, result.Succeeded);
            CollectionAssert.IsEmpty(result.Failures);
            Assert.AreEqual(forest.Length + lake.Length, result.BytesProvisioned);
            Assert.AreEqual(1f, last, "the bar is full");

            result = await source.PreloadAsync((int)AssetPhase.Essential);
            Assert.AreEqual(0, result.Succeeded + result.Failed + result.Failures.Length, "there is nothing left to do");

            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            foreach (string file in Directory.GetFiles(_cache)) File.Delete(file);
            var (isCancelled, _) = await source.PreloadAsync(AssetPhase.Essential, null, cancelled.Token).SuppressCancellationThrow();
            Assert.IsTrue(isCancelled, "that is no result");
        });

        private sealed class Bar : IProgress<SchedulerProgress>
        {
            private readonly Action<SchedulerProgress> _show;
            public Bar(Action<SchedulerProgress> show) { _show = show; }
            public void Report(SchedulerProgress progress) => _show(progress);
        }

        [UnityTest]
        public IEnumerator PreloadSequential_EssentialCompletesBeforeStandardBegins() => UniTask.ToCoroutine(async () =>
        {
            // essential ← shared (Essential phase); standard (Standard phase). A sequential preload must finish
            // every Essential-phase download before it starts the Standard-phase one.
            byte[] sharedBytes = Encoding.UTF8.GetBytes("shared-dep-seq");
            byte[] essBytes = Encoding.UTF8.GetBytes("boot-content-seq");
            byte[] stdBytes = Encoding.UTF8.GetBytes("world-content-seq");
            string sharedHash = Publish(_remote, sharedBytes);
            string essHash = Publish(_remote, essBytes);
            string stdHash = Publish(_remote, stdBytes);

            var catalog = new Catalog(
                new[]
                {
                    new CatalogBundle { Name = "shared", Hash = sharedHash, Dependencies = Array.Empty<string>() },
                    new CatalogBundle { Name = "essential", Hash = essHash, Dependencies = new[] { "shared" } },
                    new CatalogBundle { Name = "standard", Hash = stdHash, Dependencies = Array.Empty<string>() },
                },
                new[]
                {
                    new CatalogAsset { Address = "boot/ui", Bundle = "essential", AssetName = "boot/ui", Phase = (int)AssetPhase.Essential },
                    new CatalogAsset { Address = "world/level", Bundle = "standard", AssetName = "world/level", Phase = (int)AssetPhase.Standard },
                });

            var recorder = new RecordingTransport(new UnityWebRequestTransport());
            var source = new RemoteBundleAssetSource(
                catalog, recorder, new BundlePlaces(_cache), Url(_remote), new Sha256ContentHasher());

            await source.PreloadPhasesSequentialAsync(AssetPhase.Standard);

            int essIndex = recorder.IndexOfHash(essHash);
            int sharedIndex = recorder.IndexOfHash(sharedHash);
            int stdIndex = recorder.IndexOfHash(stdHash);

            Assert.GreaterOrEqual(essIndex, 0, "essential bundle was fetched");
            Assert.GreaterOrEqual(sharedIndex, 0, "shared dependency was fetched");
            Assert.GreaterOrEqual(stdIndex, 0, "standard bundle was fetched");
            Assert.Greater(stdIndex, essIndex, "Standard must be fetched AFTER the Essential bundle");
            Assert.Greater(stdIndex, sharedIndex, "Standard must be fetched AFTER Essential's dependency");
        });

        /// <summary>Wraps a transport and records the order of fetches, so a test can assert provisioning sequence.</summary>
        private sealed class RecordingTransport : IDownloadTransport
        {
            private readonly IDownloadTransport _inner;
            public readonly List<string> Fetches = new List<string>(); // URLs, in call order

            public RecordingTransport(IDownloadTransport inner) { _inner = inner; }

            public Task<byte[]> DownloadBytesAsync(string url, CancellationToken cancellationToken = default)
            {
                Fetches.Add(url);
                return _inner.DownloadBytesAsync(url, cancellationToken);
            }

            public Task DownloadToFileAsync(string url, string destinationPath, CancellationToken cancellationToken = default)
            {
                Fetches.Add(url);
                return _inner.DownloadToFileAsync(url, destinationPath, cancellationToken);
            }

            /// <summary>Index of the first fetch whose URL ends with <paramref name="hash"/> (content-addressed name), or -1.</summary>
            public int IndexOfHash(string hash)
            {
                for (int i = 0; i < Fetches.Count; i++)
                    if (Fetches[i].EndsWith(hash, StringComparison.Ordinal)) return i;
                return -1;
            }
        }
    }
}
