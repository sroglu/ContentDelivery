using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using PFound.ContentDelivery.Core;

namespace PFound.ContentDelivery.Tests
{
    public sealed class AssetManagerTests
    {
        [SetUp]
        public void Reset()
        {
            AssetManager.DeferredUnloadFrames = 0; // back to immediate-unload for each test
            AssetManager.ResetForTests(onlyFakes: true);
        }

        [TearDown]
        public void Cleanup() => AssetManager.DeferredUnloadFrames = 0;

        [UnityTest]
        public IEnumerator Load_ResolvesCachesAndRefCounts() => UniTask.ToCoroutine(async () =>
        {
            var fake = new FakeAssetSource();
            fake.Add("a");
            AssetManager.RegisterSource(fake);

            var first = await AssetManager.LoadAssetAsync<TestAsset>("a");
            Assert.IsNotNull(first);
            Assert.IsTrue(AssetManager.IsAssetLoaded("a"));
            Assert.AreEqual(1, fake.LoadCalls);

            // Second load is a cache hit: no new source call, ref-count now 2.
            await AssetManager.LoadAssetAsync<TestAsset>("a").Task;
            Assert.AreEqual(1, fake.LoadCalls);

            AssetManager.UnloadAsset("a");
            Assert.IsTrue(AssetManager.IsAssetLoaded("a"), "still one reference outstanding");
            AssetManager.UnloadAsset("a");
            Assert.IsFalse(AssetManager.IsAssetLoaded("a"), "last reference released");
            CollectionAssert.Contains(fake.Released, "a", "source.Release called when ref-count hit zero");
        });

        [UnityTest]
        public IEnumerator Miss_IsNotCachedAndStaysRetryable() => UniTask.ToCoroutine(async () =>
        {
            var fake = new FakeAssetSource(); // resolves nothing
            AssetManager.RegisterSource(fake);

            var missing = await AssetManager.LoadAssetAsync<TestAsset>("ghost");
            Assert.IsNull(missing);
            Assert.IsFalse(AssetManager.IsAssetLoaded("ghost"));

            // A miss must not be pinned: a retry actually hits the source again.
            await AssetManager.LoadAssetAsync<TestAsset>("ghost").Task;
            Assert.AreEqual(2, fake.LoadCalls);
        });

        [UnityTest]
        public IEnumerator CleanMiss_IsFailedWithoutError_AndAwaitReturnsNull() => UniTask.ToCoroutine(async () =>
        {
            AssetManager.RegisterSource(new FakeAssetSource()); // resolves nothing

            var handle = AssetManager.LoadAssetAsync<TestAsset>("ghost");
            var result = await handle; // a clean miss returns null, does NOT throw
            Assert.IsNull(result);
            Assert.AreEqual(AssetLoadingStatus.Failed, handle.Status, "a miss is terminal-Failed");
            Assert.IsTrue(handle.IsDone);
        });

        [UnityTest]
        public IEnumerator SourceThrows_IsFailed_AndAwaitRethrows() => UniTask.ToCoroutine(async () =>
        {
            AssetManager.RegisterSource(new ThrowingAssetSource());
            // Who awaits the task sees no error, so the reason has to be in the log.
            LogAssert.Expect(LogType.Error, new Regex("Load failed for 'boom' as TestAsset: .*InvalidOperationException: source failure for boom.*\n.* at .*ThrowingAssetSource"));

            var handle = AssetManager.LoadAssetAsync<TestAsset>("boom");
            await handle.Task; // the bridge completes on the terminal state without throwing
            Assert.AreEqual(AssetLoadingStatus.Failed, handle.Status);

            bool rethrew = false;
            try { await handle; } // awaiting the value rethrows the captured source exception
            catch (System.InvalidOperationException) { rethrew = true; }
            Assert.IsTrue(rethrew, "a pipeline error surfaces when the handle is awaited for its value");
        });

        [UnityTest]
        public IEnumerator SourceRegisteredDuringALoad_IsNotAskedToRelease() => UniTask.ToCoroutine(async () =>
        {
            var gate = new UniTaskCompletionSource();
            var slow = new FakeAssetSource { Gate = gate.Task };
            slow.Add("a");
            AssetManager.RegisterSource(slow);
            var handle = AssetManager.LoadAssetAsync<TestAsset>("a");

            var later = new FakeAssetSource();
            AssetManager.RegisterSource(later); // stands before the slow one now
            gate.TrySetResult();
            Assert.IsNotNull(await handle);

            AssetManager.UnloadAsset("a");
            CollectionAssert.Contains(slow.Released, "a", "the source that gave the asset lets it go");
            CollectionAssert.IsEmpty(later.Released);
        });

        // A source that keeps everybody waiting until the gate opens. It is the only one that is asked.
        private static FakeAssetSource SlowSource(out UniTaskCompletionSource gate)
        {
            gate = new UniTaskCompletionSource();
            var slow = new FakeAssetSource { Gate = gate.Task };
            AssetManager.ResetForTests();
            AssetManager.UnregisterSource(AssetManager.Sources[0]);
            AssetManager.RegisterSource(slow);
            return slow;
        }

        [Test]
        public void AHundredAtOnce_MakeOneLoad_AndTheLastReleaseFreesItOnce()
        {
            var slow = SlowSource(out var gate);
            var asset = slow.Add("a");
            var handles = new AsyncAssetLoadHandle<TestAsset>[100];
            for (int i = 0; i < handles.Length; i++)
                handles[i] = AssetManager.LoadAssetAsync<TestAsset>("a", new AssetLoaderId("loader " + i % 7));

            Assert.AreEqual(100, AssetManager.RefCount("a"), "everybody holds it from the request on");
            Assert.AreEqual(15, AssetManager.RefCountFor("a", new AssetLoaderId("loader 0")));
            Assert.IsFalse(AssetManager.IsAssetLoaded("a"), "it is not there yet");
            Assert.AreEqual(0, ContentMemoryReporter.Capture().TotalLoadedAssets, "so it is not in the report");

            gate.TrySetResult();
            foreach (var handle in handles)
            {
                Assert.IsTrue(handle.IsDone, "all are done in the moment in which the source is, not a frame later");
                Assert.AreSame(asset, handle.Result);
            }
            Assert.AreEqual(1, slow.LoadCalls, "one load for all");
            Assert.IsTrue(AssetManager.LoadAssetAsync<TestAsset>("a").IsDone, "what is there is given at once");
            AssetManager.UnloadAsset("a");

            for (int i = 1; i < handles.Length; i++) handles[i].Release();
            Assert.IsTrue(AssetManager.IsAssetLoaded("a"), "one still holds it");
            CollectionAssert.IsEmpty(slow.Released);
            handles[0].Release();
            Assert.IsFalse(AssetManager.IsAssetLoaded("a"));
            CollectionAssert.AreEqual(new[] { "a" }, slow.Released, "freed once");
        }

        [UnityTest]
        public IEnumerator AnErrorReachesAllWhoWait_IsLoggedOnce_AndTheNextRequestWorks() => UniTask.ToCoroutine(async () =>
        {
            var slow = SlowSource(out var gate);
            slow.Add("a");
            slow.Error = new System.IO.IOException("the line broke");
            var handles = new[]
            {
                AssetManager.LoadAssetAsync<TestAsset>("a"),
                AssetManager.LoadAssetAsync<TestAsset>("a"),
                AssetManager.LoadAssetAsync<TestAsset>("a", new AssetLoaderId("other")),
            };
            var copy = AssetManager.InstantiateAsync<TestAsset>("a");

            LogAssert.Expect(LogType.Error, new Regex("Load failed for 'a' as TestAsset: .*the line broke")); // a second one would fail the test
            gate.TrySetResult();
            foreach (var handle in handles)
            {
                Assert.AreEqual(AssetLoadingStatus.Failed, handle.Status);
                Assert.AreSame(slow.Error, await ErrorOf(handle));
            }
            try { await copy; Assert.Fail("a copy of nothing"); }
            catch (System.IO.IOException) { }
            Assert.AreEqual(1, slow.LoadCalls, "one load for all");
            Assert.AreEqual(0, AssetManager.RefCount("a"), "nothing is kept");

            slow.Error = null;
            Assert.IsNotNull(await AssetManager.LoadAssetAsync<TestAsset>("a"), "the next request tries again");
            foreach (var handle in handles) handle.Release();
            Assert.AreEqual(1, AssetManager.RefCount("a"), "a failed load has nothing to give back");
        });

        [UnityTest]
        public IEnumerator LoadFailed_IsRaisedOnceForALoad_BeforeThoseWhoWaitHearOfIt() => UniTask.ToCoroutine(async () =>
        {
            var slow = SlowSource(out var gate);
            slow.Add("a");
            slow.Error = new System.IO.IOException("the line broke");
            var told = new HeardFailures();
            var handles = Enumerable.Range(0, 20).Select(i => AssetManager.LoadAssetAsync<TestAsset>("a", new AssetLoaderId("loader " + i))).ToArray();
            var statusThen = AssetLoadingStatus.NotLoaded;
            System.Exception reasonThen = null;
            AssetManager.LoadFailed += (address, reason) => (statusThen, reasonThen) = (handles[0].Status, reason);

            LogAssert.Expect(LogType.Error, new Regex("Load failed for 'a'"));
            gate.TrySetResult();
            CollectionAssert.AreEqual(new[] { "a: the line broke" }, told, "once for all twenty");
            Assert.AreEqual(AssetLoadingStatus.LoadingAsset, statusThen, "nobody had heard of it yet");
            Assert.AreSame(reasonThen, await ErrorOf(handles[0]));

            slow.Error = null;
            Assert.IsNotNull(await AssetManager.LoadAssetAsync<TestAsset>("a"));
            Assert.IsNull(await AssetManager.LoadAssetAsync<TestAsset>("ghost"));
            CollectionAssert.AreEqual(new[] { "a: the line broke", "ghost: nobody has it" }, told, "an address that nobody knows is told too");
            Assert.IsNull(await AssetManager.InstantiateAsync<TestAsset>("ghost"));
            Assert.AreEqual(3, told.Count, "that was another load");
        });

        [Test]
        public void LoadFailed_IsNotRaised_ForWhatWasGivenBackOrCancelled_NorForTheWrongType()
        {
            var slow = SlowSource(out var gate);
            slow.Add("a");
            var told = new HeardFailures();
            AssetManager.LoadAssetAsync<TestAsset>("ghost").Release();
            var asset = AssetManager.LoadAssetAsync<TestAsset>("a");
            var wrong = AssetManager.LoadAssetAsync<Material>("a");
            LogAssert.Expect(LogType.Error, new Regex("'a' is loaded as TestAsset and asked for as Material"));
            gate.TrySetResult();
            Assert.IsNotNull(asset.Result);
            Assert.AreEqual(AssetLoadingStatus.Failed, wrong.Status);
            CollectionAssert.IsEmpty(told, "nobody waited for the ghost, and the asset is there");

            slow = SlowSource(out gate);
            told = new HeardFailures();
            slow.Error = new System.IO.IOException("the line broke");
            AssetManager.LoadAssetAsync<TestAsset>("b").Release();
            gate.TrySetResult(); // and nothing in the log: an error there would fail the test

            var stops = new UniTaskCompletionSource();
            var closed = new FakeClosableSource { Gate = stops.Task, Error = new System.OperationCanceledException() };
            AssetManager.RegisterSource(closed);
            var cancelled = Ask("b");
            closed.CloseAsync().Forget(); // by the game itself, that waits for it
            stops.TrySetResult();
            Assert.AreEqual(AssetLoadingStatus.Failed, cancelled.Status, "it has ended");
            CollectionAssert.IsEmpty(told);
        }

        [UnityTest]
        public IEnumerator AMissWithAReason_IsToldWhenNobodyElseHasTheAsset() => UniTask.ToCoroutine(async () =>
        {
            var behind = Source("a");
            foreach (var source in new[] { behind, new FakeKnowingSource("the second one"), new FakeKnowingSource("the first one") }) AssetManager.RegisterSource(source);
            var told = new HeardFailures();
            Assert.AreSame(behind.Map["a"], await Ask("a"), "those behind are still asked");
            CollectionAssert.IsEmpty(told);

            LogAssert.Expect(LogType.Error, new Regex("Load failed for 'b' as TestAsset: .*the first one has lost it"));
            Assert.IsNull(await Ask("b"), "who waits gets nothing, and no error");
            CollectionAssert.AreEqual(new[] { "b: the first one has lost it" }, told);
        });

        [UnityTest]
        public IEnumerator AMissWithAReason_IsForgottenWhenTheContentChanges() => UniTask.ToCoroutine(async () =>
        {
            var isClosed = new UniTaskCompletionSource();
            var old = new FakeClosableSource { Closing = isClosed.Task }; // the change takes its time
            var gate = new UniTaskCompletionSource();
            AssetManager.RegisterSource(old);
            AssetManager.RegisterSource(new FakeKnowingSource("a tool") { Gate = gate.Task }, AssetSourcePlace.Override);
            var told = new HeardFailures();
            var waits = Ask("a");
            var change = AssetManager.ReplaceSourceAsync(old, new FakeAssetSource());
            AssetManager.UnregisterSource(AssetManager.Sources[0]);
            gate.TrySetResult(); // it answers now, but its load does not count any more
            isClosed.TrySetResult();
            await change;
            Assert.IsNull(await waits);
            CollectionAssert.AreEqual(new[] { "a: nobody has it" }, told, "that is what the new load has found");
        });

        // It has a time limit of its own, and what .NET throws then looks like a wish of somebody.
        [UnityTest]
        public IEnumerator ASourceThatGivesUpByItself_HasFailedLikeAnyOther([Values] bool canBeClosed) => UniTask.ToCoroutine(async () =>
        {
            var source = canBeClosed ? new FakeClosableSource() : new FakeAssetSource();
            source.Error = new System.Threading.Tasks.TaskCanceledException("no answer in 5 seconds");
            source.Gate = UniTask.DelayFrame(1); // of an error that comes at once UniTask keeps only that it was a cancellation
            AssetManager.RegisterSource(source);
            var told = new HeardFailures();
            LogAssert.Expect(LogType.Error, new Regex("Load failed for 'a' as TestAsset: .*has given up: no answer in 5 seconds"));
            var error = await ErrorOf(Ask("a"));
            Assert.IsTrue(error is ContentDeliveryException { Retryable: true } && error.InnerException == source.Error, "no cancellation, which many swallow");
            CollectionAssert.AreEqual(new[] { $"a: {source.GetType().Name} has given up: no answer in 5 seconds" }, told);
        });

        [UnityTest]
        public IEnumerator LoadFailed_AListenerThatThrows_DisturbsNobody() => UniTask.ToCoroutine(async () =>
        {
            var slow = SlowSource(out var gate);
            slow.Error = new System.IO.IOException("the line broke");
            var before = new HeardFailures();
            AssetManager.LoadFailed += (_, _) => throw new System.InvalidOperationException("a mistake of the game");
            var after = new HeardFailures();
            var handle = AssetManager.LoadAssetAsync<TestAsset>("a");

            LogAssert.Expect(LogType.Error, new Regex("Load failed for 'a'"));
            LogAssert.Expect(LogType.Exception, new Regex("a mistake of the game"));
            gate.TrySetResult();
            Assert.AreSame(slow.Error, await ErrorOf(handle), "who waits gets the reason of the load");
            Assert.AreEqual(1, before.Count);
            Assert.AreEqual(1, after.Count, "and the next listener hears of it too");
        });

        private static async UniTask<System.Exception> ErrorOf(AsyncAssetLoadHandle<TestAsset> handle)
        {
            try { await handle; }
            catch (System.Exception e) { return e; }
            return null;
        }

        [Test]
        public void UnloadedWhileItLoads_ComesForNobody_AndIsFreed()
        {
            var slow = SlowSource(out var gate);
            slow.Add("a");
            slow.Add("b");
            var other = new AssetLoaderId("other");
            var alone = AssetManager.LoadAssetAsync<TestAsset>("a");
            var left = AssetManager.LoadAssetAsync<TestAsset>("b");
            var stays = AssetManager.LoadAssetAsync<TestAsset>("b", other);
            var released = AssetManager.LoadAssetAsync<TestAsset>("b", other);

            AssetManager.UnloadAsset("a");
            AssetManager.UnloadAsset("b");
            released.Release();
            CollectionAssert.IsEmpty(slow.Released, "there is nothing to free yet");
            gate.TrySetResult();

            Assert.AreEqual(AssetLoadingStatus.Failed, alone.Status, "it ends");
            Assert.IsNull(alone.Result, "without an asset, which is freed already");
            Assert.IsFalse(AssetManager.IsAssetLoaded("a"));
            CollectionAssert.AreEqual(new[] { "a" }, slow.Released);

            Assert.IsNull(left.Result);
            Assert.IsNull(released.Result);
            Assert.IsNotNull(stays.Result, "the one who did not unload it gets it");
            Assert.AreEqual(1, AssetManager.RefCount("b"));
        }

        [UnityTest]
        public IEnumerator UnloadedWhileItLoads_AndTheSourceCannotReleaseIt_IsLogged() => UniTask.ToCoroutine(async () =>
        {
            var slow = SlowSource(out var gate);
            slow.Add("a");
            slow.ReleaseError = new System.IO.IOException("it is stuck");
            var handle = AssetManager.LoadAssetAsync<TestAsset>("a");
            handle.Release();

            LogAssert.Expect(LogType.Error, new Regex("FakeAssetSource could not release 'a': .*it is stuck")); // nobody else hears of it
            gate.TrySetResult();
            Assert.AreEqual(AssetLoadingStatus.Failed, handle.Status);
            Assert.IsNull(await ErrorOf(handle), "the load itself was fine");
        });

        [Test]
        public void UnloadedWhileItLoads_WithAGraceWindow_StaysForTheWindow()
        {
            AssetManager.DeferredUnloadFrames = 2;
            var slow = SlowSource(out var gate);
            slow.Add("a");
            slow.Add("b");
            AssetManager.LoadAssetAsync<TestAsset>("a").Release();
            AssetManager.LoadAssetAsync<TestAsset>("b").Release();
            AssetManager.FlushDeferredUnloads();
            gate.TrySetResult();

            Assert.IsTrue(AssetManager.IsAssetLoaded("a"), "the window begins when it is there");
            Assert.IsTrue(AssetManager.LoadAssetAsync<TestAsset>("b").IsDone, "asked for again in time");
            AssetManager.PumpDeferredUnloads(Time.frameCount + 2);
            Assert.IsFalse(AssetManager.IsAssetLoaded("a"));
            Assert.IsTrue(AssetManager.IsAssetLoaded("b"));
            CollectionAssert.AreEqual(new[] { "a" }, slow.Released);
            Assert.AreEqual(2, slow.LoadCalls, "one load for each");
        }

        [Test]
        public void AnotherTypeThanTheLoadedOne_IsAnErrorWithBothNames_AndHoldsNothing()
        {
            var slow = SlowSource(out var gate);
            slow.Add("a");
            var both = new Regex("'a' is loaded as TestAsset and asked for as Material");

            var first = AssetManager.LoadAssetAsync<TestAsset>("a");
            var waits = AssetManager.LoadAssetAsync<Material>("a");
            var above = AssetManager.LoadAssetAsync<ScriptableObject>("a");
            LogAssert.Expect(LogType.Error, both);
            gate.TrySetResult();
            Assert.IsNotNull(first.Result);
            Assert.IsNotNull(above.Result, "a TestAsset is a ScriptableObject");
            Assert.IsNull(waits.Result);
            Assert.AreEqual(AssetLoadingStatus.Failed, waits.Status);
            Assert.AreEqual(2, AssetManager.RefCount("a"), "the wrong one holds nothing");

            LogAssert.Expect(LogType.Error, both);
            var late = AssetManager.LoadAssetAsync<Material>("a");
            Assert.IsNull(late.Result);
            waits.Release();
            late.Release();
            Assert.AreEqual(2, AssetManager.RefCount("a"), "and gives nothing back");
            Assert.AreEqual(1, slow.LoadCalls);
        }

        [Test]
        public void WhatAnotherTypeDoesNotFind_IsStillLookedForAsTheOwnType()
        {
            var slow = SlowSource(out var gate);
            slow.Add("a");
            slow.Add("b");
            var wrong = AssetManager.LoadAssetAsync<Material>("a"); // the source has no Material there
            var right = AssetManager.LoadAssetAsync<TestAsset>("a");
            var rightToo = AssetManager.LoadAssetAsync<TestAsset>("a");
            var wrongAgain = AssetManager.LoadAssetAsync<Material>("b");
            var unloaded = AssetManager.LoadAssetAsync<TestAsset>("b");
            unloaded.Release();

            gate.TrySetResult();
            Assert.IsNull(wrong.Result);
            Assert.IsNotNull(right.Result);
            Assert.AreSame(right.Result, rightToo.Result);
            Assert.AreEqual(2, AssetManager.RefCount("a"));
            Assert.IsNull(wrongAgain.Result);
            Assert.IsNull(unloaded.Result, "who has let go does not start a new load");
            Assert.IsFalse(AssetManager.IsAssetLoaded("b"));
            Assert.AreEqual(3, slow.LoadCalls, "twice for a, once for b");
        }

        [Test]
        public void AMissIsOneLoadForAllWhoWait()
        {
            var slow = SlowSource(out var gate);
            for (int i = 0; i < 10; i++) AssetManager.LoadAssetAsync<TestAsset>("ghost");
            gate.TrySetResult();
            Assert.AreEqual(1, slow.LoadCalls);
            Assert.AreEqual(0, AssetManager.RefCount("ghost"));
        }

        [Test]
        public void AHandleGivesBackOnce_AndOnlyWhatItsLoaderHolds()
        {
            var fake = new FakeAssetSource();
            fake.Add("a");
            AssetManager.RegisterSource(fake);
            var first = AssetManager.LoadAssetAsync<TestAsset>("a");
            var second = AssetManager.LoadAssetAsync<TestAsset>("a");

            first.Release();
            first.Release();
            AssetManager.UnloadAsset("a", new AssetLoaderId("somebody who holds nothing"));
            Assert.IsTrue(AssetManager.IsAssetLoaded("a"), "the second one still holds it");
            AssetManager.UnloadAsset("a"); // the other way to give back the same reference
            Assert.IsFalse(AssetManager.IsAssetLoaded("a"));
            second.Release();
            CollectionAssert.AreEqual(new[] { "a" }, fake.Released, "freed once");
        }

        [UnityTest]
        public IEnumerator SourceRegisteredDuringALoad_IsAskedToo_AndNoneTwice() => UniTask.ToCoroutine(async () =>
        {
            var slow = SlowSource(out var gate); // has nothing
            var before = AssetManager.LoadAssetAsync<TestAsset>("a");
            var later = new FakeAssetSource();
            later.Add("a");
            AssetManager.RegisterSource(later); // stands before the slow one now
            var after = AssetManager.LoadAssetAsync<TestAsset>("a"); // alone it would have found it

            gate.TrySetResult();
            Assert.IsNotNull(await after);
            Assert.AreSame(after.Result, before.Result);
            Assert.AreEqual(1, slow.LoadCalls);
            Assert.AreEqual(1, later.LoadCalls);
        });

        // ----- other content: who is asked, and when. With real bundles: ContentChangeTests -----

        private static FakeAssetSource Source(params string[] addresses)
        {
            var source = new FakeAssetSource();
            foreach (string address in addresses) source.Add(address);
            return source;
        }

        private static AsyncAssetLoadHandle<TestAsset> Ask(string address) => AssetManager.LoadAssetAsync<TestAsset>(address);

        private static async UniTask<System.Exception> ErrorOf(UniTask change)
        {
            try { await change; }
            catch (System.Exception e) { return e; }
            return null;
        }

        [UnityTest]
        public IEnumerator AChange_KeepsWhatCameFromInFront_AndAsksNextBeforeThoseBehind() => UniTask.ToCoroutine(async () =>
        {
            var front = Source("tool");
            var old = Source("a");
            var behind = Source("b", "c");
            foreach (var source in new[] { behind, old, front }) AssetManager.RegisterSource(source); // the last one is asked first
            foreach (string address in new[] { "tool", "a", "b", "c" }) Assert.IsNotNull(await Ask(address), address);

            var next = Source("tool", "a", "b");
            await AssetManager.ReplaceSourceAsync(old, next);
            CollectionAssert.AreEqual(new IAssetSource[] { front, next, behind }, AssetManager.Sources.Take(3), "it stands where the old one stood");
            Assert.IsTrue(Ask("tool").IsDone, "it was there all the time");
            Assert.AreEqual(2, AssetManager.RefCount("tool"));
            Assert.AreSame(next.Map["a"], await Ask("a"));
            Assert.AreSame(next.Map["b"], await Ask("b"), "it has it too, and is asked first");
            Assert.AreSame(behind.Map["c"], await Ask("c"), "what it does not have comes from there as before");
        });

        [UnityTest]
        public IEnumerator AChange_ASourceBehind_HearsOneReleaseForEachAssetThatItGave([Values] bool whileItLoads) => UniTask.ToCoroutine(async () =>
        {
            var gate = new UniTaskCompletionSource();
            var behind = Source("b");
            if (whileItLoads) behind.Gate = gate.Task;
            var old = Source();
            AssetManager.RegisterSource(behind);
            AssetManager.RegisterSource(old);
            var first = Ask("b");
            await AssetManager.ReplaceSourceAsync(old, Source());
            var second = Ask("b");
            gate.TrySetResult();
            await second;
            Assert.AreEqual(2, behind.LoadCalls, "asked again, because next could have had it");
            Assert.AreEqual(whileItLoads ? 1 : 0, behind.Released.Count, "only what has come for nobody");

            first.Release();
            Assert.AreEqual(1, behind.Released.Count);
            Assert.IsTrue(AssetManager.IsAssetLoaded("b"), "the second one is still in use");
            second.Release();
            CollectionAssert.AreEqual(new[] { "b", "b" }, behind.Released);
        });

        [UnityTest]
        public IEnumerator AChange_NextIsNotAskedBeforeTheOldOneIsClosed() => UniTask.ToCoroutine(async () =>
        {
            var answers = new UniTaskCompletionSource();
            var isClosed = new UniTaskCompletionSource();
            var front = new FakeAssetSource { Gate = answers.Task }; // has nothing
            var old = new FakeClosableSource { Closing = isClosed.Task };
            var next = Source("a", "b");
            AssetManager.RegisterSource(front, AssetSourcePlace.Override);
            AssetManager.RegisterSource(old);

            var before = Ask("a"); // waits in front
            var change = AssetManager.ReplaceSourceAsync(old, next);
            var during = Ask("b");
            answers.TrySetResult();
            Assert.AreEqual((0, 0), (old.LoadCalls, next.LoadCalls), "the old one is not in use any more, and the next one cannot open its bundles yet");
            await UniTask.DelayFrame(10);
            Assert.AreEqual(0, next.LoadCalls, "however long it takes");
            isClosed.TrySetResult();
            await change;
            Assert.AreSame(next.Map["a"], await before);
            Assert.AreSame(next.Map["b"], await during);
            Assert.AreEqual((0, 2), (old.LoadCalls, next.LoadCalls));
        });

        [UnityTest]
        public IEnumerator AChangeDuringAChange_WaitsUntilBothAreClosed() => UniTask.ToCoroutine(async () =>
        {
            var isClosed = new UniTaskCompletionSource();
            var old = new FakeClosableSource { Closing = isClosed.Task };
            var between = new FakeClosableSource();
            var last = Source("a");
            AssetManager.RegisterSource(old);
            var first = AssetManager.ReplaceSourceAsync(old, between);
            var second = AssetManager.ReplaceSourceAsync(between, last);
            var waits = Ask("a");
            await UniTask.DelayFrame(10); // more than the second one needs for itself
            Assert.AreEqual(0, last.LoadCalls, "the bundles of the first one are still open");
            isClosed.TrySetResult();
            await UniTask.WhenAll(first, second);
            Assert.AreSame(last.Map["a"], await waits);
        });

        [UnityTest]
        public IEnumerator AChange_NobodyWaitsForASourceThatDoesNotAnswer() => UniTask.ToCoroutine(async () =>
        {
            var slow = SlowSource(out var gate); // nobody can stop its loads
            slow.Add("a");
            slow.Add("b");
            var next = Source("a", "b");
            var waits = Ask("a");
            Ask("b").Release();
            await AssetManager.ReplaceSourceAsync(slow, next);
            Assert.AreSame(next.Map["a"], waits.Result);
            Assert.AreSame(next.Map["b"], Ask("b").Result, "nor does who asks later");
            Assert.AreEqual(2, next.LoadCalls);

            gate.TrySetResult();
            CollectionAssert.AreEquivalent(new[] { "a", "b" }, slow.Released, "what it brings all the same goes back to it");
            Assert.IsTrue(AssetManager.IsAssetLoaded("a") && AssetManager.IsAssetLoaded("b"), "and the others stay");
            CollectionAssert.IsEmpty(next.Released);
        });

        // The old source answers late, while next is asked for the same address and the same wrong type.
        [UnityTest]
        public IEnumerator AChange_TheEndOfAnOldLoad_DoesNotDisturbTheOneThatRuns() => UniTask.ToCoroutine(async () =>
        {
            var slow = SlowSource(out var gate); // has nothing
            var nextGate = new UniTaskCompletionSource();
            var next = Source("a");
            next.Gate = nextGate.Task;
            AssetManager.LoadAssetAsync<Material>("b").Release();
            var wrong = AssetManager.LoadAssetAsync<Material>("a");
            await AssetManager.ReplaceSourceAsync(slow, next);
            gate.TrySetResult();
            var right = Ask("a"); // waits for the load that looks for a Material
            var ghost = Ask("b");
            nextGate.TrySetResult();
            Assert.IsNull(wrong.Result);
            Assert.AreSame(next.Map["a"], right.Result, "the Material was not found, so it is looked for as its own type");
            Assert.AreEqual((AssetLoadingStatus.Failed, 3), (ghost.Status, next.LoadCalls), "nobody had asked next for b as another type");
        });

        [UnityTest]
        public IEnumerator AChange_AnErrorOfALoadThatBeginsAgain_IsNoFailure_ButInTheLog() => UniTask.ToCoroutine(async () =>
        {
            var slow = SlowSource(out var gate);
            slow.Error = new System.InvalidOperationException("a mistake in the code");
            var next = Source("a");
            var told = new HeardFailures();
            var waits = Ask("a");
            await AssetManager.ReplaceSourceAsync(slow, next);
            LogAssert.Expect(LogType.Warning, new Regex("The content was changed while 'a' was loading.*InvalidOperationException: a mistake in the code"));
            gate.TrySetResult();
            Assert.AreSame(next.Map["a"], await waits);
            CollectionAssert.IsEmpty(told);
        });

        [UnityTest]
        public IEnumerator AChange_WhatIsCancelledWithIt_IsNotInTheLog() => UniTask.ToCoroutine(async () =>
        {
            var slow = SlowSource(out var gate);
            slow.Error = new System.OperationCanceledException(); // a game stops its own source, which the module cannot close
            var waits = Ask("a");
            await AssetManager.ReplaceSourceAsync(slow, Source("a"));
            using var log = new HeardInTheLog();
            gate.TrySetResult();
            CollectionAssert.IsEmpty(log.Texts);
            Assert.IsNotNull(waits.Result);
        });

        [UnityTest]
        public IEnumerator AChange_WhenTheClosingFails_ItIsTold_AndNobodyWaitsForEver() => UniTask.ToCoroutine(async () =>
        {
            var old = new FakeClosableSource { ClosingError = new System.IO.IOException("it is stuck") };
            var next = Source("a");
            AssetManager.RegisterSource(old);
            var change = AssetManager.ReplaceSourceAsync(old, next);
            Assert.AreSame(old.ClosingError, await ErrorOf(change));
            Assert.AreSame(next.Map["a"], Ask("a").Result, "the next one is in use, and at once");
        });

        [UnityTest]
        public IEnumerator AChange_NeedsASourceInUseAndANewOne() => UniTask.ToCoroutine(async () =>
        {
            var old = Source("a");
            var other = Source();
            var closed = new FakeClosableSource();
            await closed.CloseAsync();
            AssetManager.RegisterSource(old);
            AssetManager.RegisterSource(other);
            await Ask("a");
            foreach (var (from, to) in new (IAssetSource, IAssetSource)[] { (null, Source()), (old, null), (Source(), Source()), (old, old), (old, other), (old, closed) })
                Assert.IsInstanceOf<System.ArgumentException>(await ErrorOf(AssetManager.ReplaceSourceAsync(from, to)));
            Assert.IsTrue(AssetManager.IsAssetLoaded("a"), "nothing has changed");
            CollectionAssert.AreEqual(new IAssetSource[] { other, old }, AssetManager.Sources.Take(2));
        });

        [Test]
        public void AfterAReset_NothingOfTheTestsBeforeIsLeft([Values] bool hasAnError)
        {
            // One has failed in the middle of a change whose source never closes.
            var old = new FakeClosableSource { Closing = new UniTaskCompletionSource().Task };
            AssetManager.RegisterSource(old);
            AssetManager.ReplaceSourceAsync(old, new FakeAssetSource()).Forget();
            Reset();
            // And one while a load runs. Its source has nothing, so the load would go on to the next source.
            var slow = SlowSource(out var gate);
            if (hasAnError) slow.Error = new System.IO.IOException("trouble of the test before");
            Ask("a");
            Reset();

            var source = Source("a");
            AssetManager.RegisterSource(source);
            var told = new HeardFailures();
            Assert.AreSame(source.Map["a"], Ask("a").Result, "at once");
            gate.TrySetResult(); // and nothing in the log: an error there would fail the test
            Assert.AreEqual(1, source.LoadCalls, "nobody else has asked it");
            CollectionAssert.IsEmpty(told);
        }

        // With real bundles. A test resets at its end, and the next one at its beginning.
        [UnityTest]
        public IEnumerator AfterAReset_NothingIsLoadedBeforeTheFilesOfTheTestBeforeAreClosed() => UniTask.ToCoroutine(async () =>
        {
            var isClosed = new UniTaskCompletionSource();
            var old = new FakeClosableSource { Closing = isClosed.Task };
            AssetManager.RegisterSource(old);
            var change = AssetManager.ReplaceSourceAsync(old, Source("a"));
            for (int i = 0; i < 2; i++) AssetManager.ResetForTests();
            var source = Source("a");
            AssetManager.RegisterSource(source);
            var waits = Ask("a");
            await UniTask.DelayFrame(10);
            Assert.AreEqual(0, source.LoadCalls);
            isClosed.TrySetResult();
            await change;
            Assert.AreSame(source.Map["a"], await waits);
        });

        // Without a loader: all who ask are one owner, and a copy is one of its own.
        [UnityTest]
        public IEnumerator UnloadAsset_DoesNotTakeWhatACopyStandsOn([Values] bool withAChange) => UniTask.ToCoroutine(async () =>
        {
            var old = Source("prefab");
            var next = Source("prefab");
            AssetManager.RegisterSource(old);
            var copy = await AssetManager.InstantiateAsync<TestAsset>("prefab");
            AssetManager.UnloadAsset("prefab");
            Assert.AreEqual(1, AssetManager.RefCountFor("prefab", AssetLoaderId.Global), "the copy has it, and the report counts it as before");

            if (withAChange) await AssetManager.ReplaceSourceAsync(old, next);
            await Ask("prefab");
            AssetManager.UnloadAsset("prefab"); // for the line before
            CollectionAssert.AreEqual(withAChange ? new[] { "prefab" } : new string[0], next.Released);
            CollectionAssert.IsEmpty(old.Released, "the copy is still there");
            AssetManager.Destroy(copy);
            CollectionAssert.AreEqual(new[] { "prefab" }, old.Released);
            Assert.IsFalse(AssetManager.IsAssetLoaded("prefab"), "nothing stays open");
        });

        [UnityTest]
        public IEnumerator AChange_WhatGoesWrongAfterItIsNews() => UniTask.ToCoroutine(async () =>
        {
            var old = new FakeAssetSource { Error = new System.IO.IOException("trouble of the old one") };
            AssetManager.RegisterSource(old);
            LogAssert.Expect(LogType.Error, new Regex("Load failed for 'a' .*trouble of the old one"));
            await ErrorOf(Ask("a"));
            await AssetManager.ReplaceSourceAsync(old, new FakeAssetSource { Error = new System.IO.IOException("trouble of the next one") });
            LogAssert.Expect(LogType.Error, new Regex("Load failed for 'a' .*trouble of the next one")); // without a pause
            await ErrorOf(Ask("a"));
        });

        [UnityTest]
        public IEnumerator AChange_GivesBackTheAtlasesThatUnityHasAskedFor() => UniTask.ToCoroutine(async () =>
        {
            var old = Source("ui", "a");
            AssetManager.RegisterSource(old);
            await AssetManager.LoadAssetAsync<TestAsset>("ui", SpriteAtlasBinder.AtlasLoader);
            await Ask("a");
            await AssetManager.ReplaceSourceAsync(old, Source("ui"));
            CollectionAssert.AreEqual(new[] { "ui" }, old.Released, "the binder never does that. Everybody else gives back his own");
        });

        [UnityTest]
        public IEnumerator PerLoader_RefCounts_AreIndependent() => UniTask.ToCoroutine(async () =>
        {
            var fake = new FakeAssetSource();
            fake.Add("shared");
            AssetManager.RegisterSource(fake);

            var a = new AssetLoaderId("loaderA");
            var b = new AssetLoaderId("loaderB");

            await AssetManager.LoadAssetAsync<TestAsset>("shared", a).Task;
            await AssetManager.LoadAssetAsync<TestAsset>("shared", b).Task;
            Assert.AreEqual(1, fake.LoadCalls, "the second loader is a cache hit on the same address");
            Assert.AreEqual(1, AssetManager.RefCountFor("shared", a));
            Assert.AreEqual(1, AssetManager.RefCountFor("shared", b));

            // Loader A releasing must not free the asset while B still holds it.
            AssetManager.UnloadAsset("shared", a);
            Assert.AreEqual(0, AssetManager.RefCountFor("shared", a));
            Assert.IsTrue(AssetManager.IsAssetLoaded("shared"), "loaderB's reference keeps it resident");
            CollectionAssert.DoesNotContain(fake.Released, "shared");

            AssetManager.UnloadAsset("shared", b);
            Assert.IsFalse(AssetManager.IsAssetLoaded("shared"), "last owner released → freed");
            CollectionAssert.Contains(fake.Released, "shared");
        });

        [UnityTest]
        public IEnumerator Instantiate_HoldsRef_DestroyReleases() => UniTask.ToCoroutine(async () =>
        {
            var fake = new FakeAssetSource();
            fake.Add("prefab");
            AssetManager.RegisterSource(fake);

            var instance = await AssetManager.InstantiateAsync<TestAsset>("prefab");
            Assert.IsNotNull(instance);
            Assert.IsTrue(AssetManager.IsAssetLoaded("prefab"), "instance holds a reference on its source asset");

            AssetManager.Destroy(instance);
            Assert.IsFalse(AssetManager.IsAssetLoaded("prefab"), "destroying the instance releases the reference");
            CollectionAssert.Contains(fake.Released, "prefab");
        });

        [UnityTest]
        public IEnumerator TotalRefCount_SumsAcrossOwners() => UniTask.ToCoroutine(async () =>
        {
            var fake = new FakeAssetSource();
            fake.Add("x");
            AssetManager.RegisterSource(fake);

            Assert.AreEqual(0, AssetManager.RefCount("x"), "unresident address reports zero");
            await AssetManager.LoadAssetAsync<TestAsset>("x", new AssetLoaderId("a")).Task;
            await AssetManager.LoadAssetAsync<TestAsset>("x", new AssetLoaderId("b")).Task;
            Assert.AreEqual(2, AssetManager.RefCount("x"), "total counts both owners");
        });

        [UnityTest]
        public IEnumerator DeferredUnload_KeepsResidentThenReleasesOnPump() => UniTask.ToCoroutine(async () =>
        {
            AssetManager.DeferredUnloadFrames = 2;
            var fake = new FakeAssetSource();
            fake.Add("d");
            AssetManager.RegisterSource(fake);

            await AssetManager.LoadAssetAsync<TestAsset>("d").Task;
            int frame = Time.frameCount;
            AssetManager.UnloadAsset("d");

            Assert.IsTrue(AssetManager.IsAssetLoaded("d"), "kept resident during the grace window");
            CollectionAssert.DoesNotContain(fake.Released, "d", "source not released yet");

            AssetManager.PumpDeferredUnloads(frame + 1); // still inside the window
            Assert.IsTrue(AssetManager.IsAssetLoaded("d"));

            AssetManager.PumpDeferredUnloads(frame + 2); // window elapsed
            Assert.IsFalse(AssetManager.IsAssetLoaded("d"), "released once the window elapsed");
            CollectionAssert.Contains(fake.Released, "d");
        });

        [UnityTest]
        public IEnumerator DeferredUnload_ReloadWithinWindowRevives() => UniTask.ToCoroutine(async () =>
        {
            AssetManager.DeferredUnloadFrames = 3;
            var fake = new FakeAssetSource();
            fake.Add("r");
            AssetManager.RegisterSource(fake);

            await AssetManager.LoadAssetAsync<TestAsset>("r").Task;
            int frame = Time.frameCount;
            AssetManager.UnloadAsset("r");            // queued for deferred release

            await AssetManager.LoadAssetAsync<TestAsset>("r").Task; // re-load within the window revives it
            Assert.AreEqual(1, fake.LoadCalls, "revived from cache — no reload");

            AssetManager.PumpDeferredUnloads(frame + 10); // well past the window
            Assert.IsTrue(AssetManager.IsAssetLoaded("r"), "revived entry is not released");
            CollectionAssert.DoesNotContain(fake.Released, "r");
        });

        [UnityTest]
        public IEnumerator LowMemory_FlushesDeferredResidency() => UniTask.ToCoroutine(async () =>
        {
            AssetManager.DeferredUnloadFrames = 100; // long window — only a flush should release it
            var fake = new FakeAssetSource();
            fake.Add("m");
            AssetManager.RegisterSource(fake);

            await AssetManager.LoadAssetAsync<TestAsset>("m").Task;
            AssetManager.UnloadAsset("m");
            Assert.IsTrue(AssetManager.IsAssetLoaded("m"), "still within the long grace window");

            AssetManager.HandleLowMemory(); // releases non-pinned residency immediately
            Assert.IsFalse(AssetManager.IsAssetLoaded("m"), "deferred residency flushed under memory pressure");
            CollectionAssert.Contains(fake.Released, "m");
        });
    }
}
