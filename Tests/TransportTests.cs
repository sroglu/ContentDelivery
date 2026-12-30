using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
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
    public sealed class TransportTests
    {
        private string _root;
        private string _origin;
        private string _cache;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Application.temporaryCachePath, "pf_cd_transport_" + Guid.NewGuid().ToString("N"));
            _origin = Path.Combine(_root, "origin");
            _cache = Path.Combine(_root, "cache");
            Directory.CreateDirectory(_origin);
            Directory.CreateDirectory(_cache);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        private string OriginUrl() => new Uri(_origin).AbsoluteUri;

        private string PublishBytes(byte[] bytes)
        {
            string hash = ContentHash.Compute(bytes);
            File.WriteAllBytes(Path.Combine(_origin, hash), bytes); // content-addressed remote object
            return hash;
        }

        [UnityTest]
        public IEnumerator UnityWebRequest_DownloadsBytesOverFileUrl() => UniTask.ToCoroutine(async () =>
        {
            var bytes = Encoding.UTF8.GetBytes("payload-bytes");
            string hash = PublishBytes(bytes);

            var transport = new UnityWebRequestTransport();
            var got = await transport.DownloadBytesAsync(OriginUrl() + "/" + hash);
            Assert.AreEqual(bytes, got);
        });

        [UnityTest]
        public IEnumerator UnityWebRequest_AnEmptyFileHasNoBytes_AndIsNotNull() => UniTask.ToCoroutine(async () =>
        {
            string hash = PublishBytes(Array.Empty<byte>());
            Assert.AreEqual(Array.Empty<byte>(), await new UnityWebRequestTransport().DownloadBytesAsync(OriginUrl() + "/" + hash));
        });

        [UnityTest]
        public IEnumerator Provisioner_DownloadsVerifiesCaches_ThenHitsCache() => UniTask.ToCoroutine(async () =>
        {
            var bytes = Encoding.UTF8.GetBytes("bundle-content-v1");
            string hash = PublishBytes(bytes);
            var bundle = new CatalogBundle { Name = "b", Hash = hash };

            var provisioner = new BundleProvisioner(new UnityWebRequestTransport(), new BundlePlaces(_cache), OriginUrl());

            string path = await provisioner.EnsureBundleAsync(bundle);
            Assert.IsTrue(File.Exists(path));
            Assert.AreEqual(bytes, File.ReadAllBytes(path));

            // Remove the remote object: a cache hit must serve offline with no download.
            File.Delete(Path.Combine(_origin, hash));
            string again = await provisioner.EnsureBundleAsync(bundle);
            Assert.AreEqual(path, again);
            Assert.AreEqual(bytes, File.ReadAllBytes(again));
        });

        [UnityTest]
        public IEnumerator Provisioner_RejectsHashMismatch() => UniTask.ToCoroutine(async () =>
        {
            var bytes = Encoding.UTF8.GetBytes("real-content");
            // Claim a hash that does not match the bytes served at that name.
            string wrongHash = ContentHash.Compute(Encoding.UTF8.GetBytes("something-else"));
            File.WriteAllBytes(Path.Combine(_origin, wrongHash), bytes);

            var bundle = new CatalogBundle { Name = "b", Hash = wrongHash };
            var provisioner = new BundleProvisioner(new UnityWebRequestTransport(), new BundlePlaces(_cache), OriginUrl(), maxAttempts: 1);

            bool threw = false;
            try { await provisioner.EnsureBundleAsync(bundle); }
            catch (ContentDeliveryException) { threw = true; }
            Assert.IsTrue(threw, "a hash mismatch must be rejected, not cached");
            Assert.IsFalse(File.Exists(Path.Combine(_cache, wrongHash)), "rejected bytes must not be cached");
        });

        // ---- a server that is slow, silent or gone ----

        private string FilePath => Path.Combine(_cache, "pack");

        private string[] FilesInCache() => Directory.GetFiles(_cache).Select(Path.GetFileName).ToArray();

        private static byte[] Noise(int size)
        {
            var bytes = new byte[size];
            new System.Random(size).NextBytes(bytes);
            return bytes;
        }

        private static TimeSpan Milliseconds(int count) => TimeSpan.FromMilliseconds(count);

        /// <summary>Returns the bytes, whichever way they come.</summary>
        private async Task<byte[]> Download(
            UnityWebRequestTransport transport, string url, bool toFile, IProgress<long> received = null, CancellationToken cancellationToken = default)
        {
            if (!toFile) return await transport.DownloadBytesAsync(url, received, cancellationToken);
            await transport.DownloadToFileAsync(url, FilePath, received, cancellationToken);
            return File.ReadAllBytes(FilePath);
        }

        // On a busy machine the test server can be late by seconds. What does not come at all has to be a failure soon: a test
        // that hangs keeps the places of its requests, and then all tests after it hang too.
        private static async Task Until(Func<bool> isTrue, string what)
        {
            for (int i = 0; i < 1500 && !isTrue(); i++) await UniTask.Delay(20);
            Assert.IsTrue(isTrue(), what);
        }

        private static async Task<Exception> ErrorOf(Task task)
        {
            await Until(() => task.IsCompleted, "it comes to an end");
            try { await task; }
            catch (Exception e) { return e; }
            Assert.Fail("it did not fail");
            return null;
        }

        private sealed class Listener : IProgress<long>
        {
            private readonly Action<long> _hear;
            public Listener(Action<long> hear) { _hear = hear; }
            public void Report(long bytes) => _hear(bytes);
        }

        [UnityTest]
        public IEnumerator WhatArrives_IsToldWhileItComes([Values] bool toFile) => UniTask.ToCoroutine(async () =>
        {
            using var server = new TestServer { BytesAtOnce = 20000, Pause = Milliseconds(30) };
            var content = Noise(200000);
            server.Put("pack", content);
            var heard = new List<long>();
            var received = new Listener(bytes =>
            {
                heard.Add(bytes);
                CollectionAssert.AreEqual(toFile ? new[] { "pack.tmp" } : new string[0], FilesInCache(), "a file has its name when it is complete");
            });

            Assert.AreEqual(content, await Download(new UnityWebRequestTransport(), server.Url + "pack", toFile, received));

            CollectionAssert.AreEqual(toFile ? new[] { "pack" } : new string[0], FilesInCache());
            Assert.Greater(heard.Count, 1, "it moves: " + string.Join(" ", heard));
            CollectionAssert.IsOrdered(heard);
            CollectionAssert.AllItemsAreUnique(heard, "each time there is more");
            Assert.AreEqual(content.Length, heard.Last(), "all of it at the end");
        });

        [UnityTest]
        public IEnumerator ASilentServer_IsLeftAlone([Values(0, 40000)] int after, [Values] bool toFile) => UniTask.ToCoroutine(async () =>
        {
            using var server = new TestServer { BytesAtOnce = 20000 };
            server.Put("pack", Noise(200000), silentAfter: after);
            var clock = Stopwatch.StartNew();

            var error = await ErrorOf(Download(new UnityWebRequestTransport(Milliseconds(300)), server.Url + "pack", toFile));

            Assert.IsInstanceOf<NetworkException>(error);
            StringAssert.Contains(server.Url + "pack' failed: nothing has arrived for 0", error.Message);
            Assert.Greater(clock.Elapsed, Milliseconds(299), "it gets its time");
            Assert.Less(clock.Elapsed, Milliseconds(5000), "and not more: without a limit it would be the 180 seconds of a test");
            CollectionAssert.IsEmpty(FilesInCache());
        });

        [UnityTest]
        public IEnumerator ASlowServer_IsNotSilent() => UniTask.ToCoroutine(async () =>
        {
            using var server = new TestServer { BytesAtOnce = 1000, Pause = Milliseconds(200) };
            server.Put("pack", Noise(16000)); // 16 times 200
            TimeSpan limit = Milliseconds(3000); // long, because of a server that is late
            var clock = Stopwatch.StartNew();

            Assert.AreEqual(16000, (await Download(new UnityWebRequestTransport(limit), server.Url + "pack", toFile: false)).Length);
            Assert.Greater(clock.Elapsed, limit, "it took longer than a silence may last");
        });

        // An answer that does not say its length is a success for Unity, however much of it is missing. Only the hash knows.
        [UnityTest]
        public IEnumerator ALineThatBreaks_LeavesNothing([Values] bool saysLength) => UniTask.ToCoroutine(async () =>
        {
            using var server = new TestServer { BytesAtOnce = 20000, SaysLength = saysLength };
            var content = Noise(200000);
            var bundle = new CatalogBundle { Name = "b", Hash = ContentHash.Compute(content) };
            server.Put(bundle.Hash, content, breaksAfter: 100000);
            var provisioner = new BundleProvisioner(new UnityWebRequestTransport(), new BundlePlaces(_cache), server.Url, maxAttempts: 2);

            var error = await ErrorOf(provisioner.EnsureBundleAsync(bundle));
            Assert.IsInstanceOf(saysLength ? typeof(NetworkException) : typeof(HashMismatchException), error.InnerException);
            Assert.AreEqual(2, server.Calls);
            CollectionAssert.IsEmpty(FilesInCache());

            server.Put(bundle.Hash, content);
            await provisioner.EnsureBundleAsync(bundle);
            CollectionAssert.AreEqual(new[] { bundle.Hash }, FilesInCache());
        });

        [UnityTest]
        public IEnumerator AFileThatNobodyHas_IsAFailure([Values] bool toFile) => UniTask.ToCoroutine(async () =>
        {
            using var server = new TestServer();
            foreach (var (origin, reason) in new[] { (server.Url, "404"), (OriginUrl() + "/", "failed") })
            {
                var error = await ErrorOf(Download(new UnityWebRequestTransport(), origin + "nobody", toFile));
                Assert.IsInstanceOf<NetworkException>(error);
                StringAssert.Contains(reason, error.Message);
                CollectionAssert.IsEmpty(FilesInCache(), "not even the page that says so");
            }
        });

        // The server is a tool of these tests, and a mistake in it must not look like trouble on the line.
        [UnityTest]
        public IEnumerator AMistakeInTheTestServer_IsInTheLog_AndNobodyWaitsForIt() => UniTask.ToCoroutine(async () =>
        {
            using var server = new TestServer();
            server.Put("pack", null);
            LogAssert.Expect(LogType.Exception, new Regex("NullReferenceException"));
            await Download(new UnityWebRequestTransport(), server.Url + "pack", toFile: false); // an answer that does not end is an error
        });

        [UnityTest]
        public IEnumerator Cancelling_StopsTheRequestAtOnce([Values] bool toFile) => UniTask.ToCoroutine(async () =>
        {
            using var server = new TestServer { BytesAtOnce = 10000, Pause = Milliseconds(20) };
            server.Put("pack", Noise(10000000)); // would take 20 seconds
            using var cancelled = new CancellationTokenSource();
            var sinceThen = new Stopwatch();
            var received = new Listener(bytes =>
            {
                if (bytes < 50000 || cancelled.IsCancellationRequested) return;
                sinceThen.Start();
                cancelled.Cancel();
            });

            var error = await ErrorOf(Download(new UnityWebRequestTransport(), server.Url + "pack", toFile, received, cancelled.Token));
            Assert.IsInstanceOf<OperationCanceledException>(error);
            Assert.Less(sinceThen.Elapsed, Milliseconds(5000));
            CollectionAssert.IsEmpty(FilesInCache());
            await Until(() => server.Running == 0, "the server notices it, because the line is closed");

            Assert.IsInstanceOf<OperationCanceledException>(await ErrorOf(Download(new UnityWebRequestTransport(), server.Url + "pack", toFile, null, cancelled.Token)));
            Assert.AreEqual(1, server.Calls, "who is cancelled before does not ask");
            CollectionAssert.IsEmpty(FilesInCache());
        });

        [Test]
        public void ALimitOfNothing_IsAMistake()
        {
            foreach (int milliseconds in new[] { 0, -1 }) // nobody could answer in time, and it does not mean "no limit"
                Assert.Throws<ArgumentOutOfRangeException>(() => new UnityWebRequestTransport(Milliseconds(milliseconds)));
        }

        /// <summary>As many as may ask a server at once. They wait there until they are cancelled.</summary>
        private async Task<List<Task>> SixAtASilentServer(TestServer server, CancellationToken cancellationToken)
        {
            server.Put("silent", Noise(1000), silentAfter: 0);
            var patient = new UnityWebRequestTransport(TimeSpan.FromHours(1));

            // Of several requests that begin in the same moment, Unity sometimes connects only the first, and the others when
            // something happens there. A silent server lets nothing happen, so each of them waits for the one before.
            var six = new List<Task>();
            for (int i = 0; i < 6; i++)
            {
                six.Add(patient.DownloadToFileAsync(server.Url + "silent", FilePath + i, cancellationToken));
                await Until(() => server.Calls == six.Count, "6 ask at once");
            }
            return six;
        }

        // An iPad sends 6 at once to a server and says nothing about the others, which then look as if it were silent.
        [UnityTest]
        public IEnumerator ManyAtOnce_WaitForTheirTurn_AndThatIsNoSilence() => UniTask.ToCoroutine(async () =>
        {
            using var server = new TestServer();
            server.Put("pack", Noise(1000));
            var patient = new UnityWebRequestTransport(TimeSpan.FromHours(1));
            var impatient = new UnityWebRequestTransport(Milliseconds(300));
            using var stopFirst = new CancellationTokenSource();
            using var stopOne = new CancellationTokenSource();

            var first = await SixAtASilentServer(server, stopFirst.Token);
            var next = impatient.DownloadToFileAsync(server.Url + "silent", FilePath + "next");
            var gone = impatient.DownloadBytesAsync(server.Url + "silent", stopOne.Token);
            await UniTask.Delay(600);
            Assert.IsFalse(next.IsCompleted || gone.IsCompleted, "they wait longer than a silence may last");
            Assert.AreEqual(6, server.Calls, "and have not asked yet");
            Assert.AreEqual(6, FilesInCache().Length, "nor opened a file");

            stopOne.Cancel();
            Assert.IsInstanceOf<OperationCanceledException>(await ErrorOf(gone), "who waits can be cancelled");
            Assert.IsFalse(next.IsCompleted, "the other one goes on waiting");

            var clock = Stopwatch.StartNew();
            stopFirst.Cancel();
            Assert.IsInstanceOf<NetworkException>(await ErrorOf(next), "now it is his turn, and nobody answers him");
            Assert.Greater(clock.Elapsed, Milliseconds(299), "his clock begins with his turn");
            foreach (var one in first) Assert.IsInstanceOf<OperationCanceledException>(await ErrorOf(one));

            for (int i = 0; i < 12; i++)
            {
                var one = patient.DownloadToFileAsync(server.Url + "pack", FilePath + i);
                await Until(() => one.IsCompleted, "however a request ends, the next one gets its place");
                await one;
            }
            Assert.AreEqual(12, FilesInCache().Length);
            Assert.IsTrue(Directory.GetFiles(_cache).All(file => !file.EndsWith(".tmp") && new FileInfo(file).Length == 1000));
        });

        [UnityTest]
        public IEnumerator BesideASilentServer_AFileAndAnotherServerAnswerAtOnce() => UniTask.ToCoroutine(async () =>
        {
            using var silent = new TestServer();
            using var other = new TestServer();
            var content = Noise(1000);
            other.Put("pack", content);
            using var stop = new CancellationTokenSource();
            var six = await SixAtASilentServer(silent, stop.Token);

            foreach (string url in new[] { OriginUrl() + "/" + PublishBytes(content), other.Url + "pack" })
            {
                var one = new UnityWebRequestTransport().DownloadBytesAsync(url);
                await Until(() => one.IsCompleted, url + " does not wait for a server that it does not ask");
                Assert.AreEqual(content, await one);
            }
            Assert.IsTrue(six.All(waiting => !waiting.IsCompleted), "these still wait");

            stop.Cancel();
            foreach (var waiting in six) Assert.IsInstanceOf<OperationCanceledException>(await ErrorOf(waiting));
        });

        [UnityTest]
        public IEnumerator AFullDisk_IsToldAsOne_AndNoOtherTrouble() => UniTask.ToCoroutine(async () =>
        {
            // Unity says nothing about the disk, so a download that breaks off looks the same. The room that is left decides.
            using var server = new TestServer { BytesAtOnce = 20000 };
            server.Put("pack", Noise(200000), breaksAfter: 100000);
            var disk = new FakeDiskSpace { Free = 20000 };
            var transport = new UnityWebRequestTransport(null, disk);

            var error = await ErrorOf(transport.DownloadToFileAsync(server.Url + "pack", FilePath));
            Assert.IsTrue(DiskFull.IsReasonFor(error), error.ToString());
            CollectionAssert.IsEmpty(FilesInCache(), "the piece gives its room back");
            Assert.IsInstanceOf<NetworkException>(await ErrorOf(transport.DownloadBytesAsync(server.Url + "pack")), "without a file it is not the disk");
            disk.Free = 1L << 30;
            Assert.IsInstanceOf<NetworkException>(await ErrorOf(transport.DownloadToFileAsync(server.Url + "pack", FilePath)));

            // Not even the file can be made: on a full disk, or because something is in its way.
            Directory.CreateDirectory(FilePath + ".tmp");
            error = await ErrorOf(transport.DownloadToFileAsync(server.Url + "pack", FilePath));
            Assert.IsInstanceOf<IOException>(error);
            Assert.IsFalse(DiskFull.IsReasonFor(error), error.ToString());
            disk.Free = 0;
            Assert.IsTrue(DiskFull.IsReasonFor(await ErrorOf(transport.DownloadToFileAsync(server.Url + "pack", FilePath))));
        });
    }
}
