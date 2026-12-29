using System.Collections;
using System.Text.RegularExpressions;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;
using UnityEngine.TestTools;

namespace PFound.ContentDelivery.Tests
{
    public sealed class AssetLoaderTests
    {
        [SetUp]
        public void Reset() => AssetManager.ResetForTests();

        [UnityTest]
        public IEnumerator Dispose_ReleasesOwnedAddresses() => UniTask.ToCoroutine(async () =>
        {
            var fake = new FakeAssetSource();
            fake.Add("a");
            fake.Add("b");
            AssetManager.RegisterSource(fake);

            var loader = new AssetLoader(new FixedString64Bytes("owner"));
            await loader.LoadAssetAsync<TestAsset>("a").Task;
            await loader.LoadAssetAsync<TestAsset>("b").Task;
            Assert.IsTrue(AssetManager.IsAssetLoaded("a"));
            Assert.IsTrue(AssetManager.IsAssetLoaded("b"));

            loader.Dispose();
            Assert.IsFalse(AssetManager.IsAssetLoaded("a"));
            Assert.IsFalse(AssetManager.IsAssetLoaded("b"));
        });

        [UnityTest]
        public IEnumerator UnloadAsset_ReleasesSingleAddress() => UniTask.ToCoroutine(async () =>
        {
            var fake = new FakeAssetSource();
            fake.Add("a");
            AssetManager.RegisterSource(fake);

            var loader = new AssetLoader(new FixedString64Bytes("owner"));
            await loader.LoadAssetAsync<TestAsset>("a").Task;
            loader.UnloadAsset("a");
            Assert.IsFalse(AssetManager.IsAssetLoaded("a"));
            loader.Dispose(); // double-release must not throw
        });

        [UnityTest]
        public IEnumerator Dispose_DestroysInstancesAndReleasesTheirRefs() => UniTask.ToCoroutine(async () =>
        {
            var fake = new FakeAssetSource();
            fake.Add("prefab");
            AssetManager.RegisterSource(fake);

            var loader = new AssetLoader(new FixedString64Bytes("owner"));
            var instance = await loader.InstantiateAsync<TestAsset>("prefab");
            Assert.IsNotNull(instance);
            Assert.IsTrue(AssetManager.IsAssetLoaded("prefab"));

            loader.Dispose();
            Assert.IsFalse(AssetManager.IsAssetLoaded("prefab"), "instance ref released on dispose");
            CollectionAssert.Contains(fake.Released, "prefab");
        });

        private static AssetLoader NewLoader() => new AssetLoader(new FixedString64Bytes("owner"));

        [Test]
        public void WhatWasLoadedTwice_IsGivenBackTwice()
        {
            var fake = new FakeAssetSource();
            fake.Add("a");
            fake.Add("b");
            AssetManager.RegisterSource(fake);

            var loader = NewLoader();
            loader.LoadAssetAsync<TestAsset>("a");
            loader.LoadAssetAsync<TestAsset>("a");
            loader.UnloadAsset("a");
            Assert.IsTrue(AssetManager.IsAssetLoaded("a"), "the second load holds it");
            loader.UnloadAsset("a");
            Assert.IsFalse(AssetManager.IsAssetLoaded("a"));

            loader.LoadAssetAsync<TestAsset>("b");
            loader.LoadAssetAsync<TestAsset>("b");
            loader.Dispose();
            Assert.IsFalse(AssetManager.IsAssetLoaded("b"), "Dispose gives back both");
            CollectionAssert.AreEqual(new[] { "a", "b" }, fake.Released);
        }

        [Test]
        public void WhatASourceCannotRelease_IsLogged_AndDisposeGivesBackTheRest()
        {
            var fake = new FakeAssetSource { ReleaseError = new System.IO.IOException("it is stuck") };
            fake.Add("a");
            fake.Add("b");
            AssetManager.RegisterSource(fake);
            var loader = NewLoader();
            loader.LoadAssetAsync<TestAsset>("a");
            loader.LoadAssetAsync<TestAsset>("b");

            LogAssert.Expect(LogType.Error, new Regex("FakeAssetSource could not release 'a': .*it is stuck"));
            LogAssert.Expect(LogType.Error, new Regex("FakeAssetSource could not release 'b': .*it is stuck"));
            loader.Dispose();
            CollectionAssert.AreEqual(new[] { "a", "b" }, fake.Released, "each of them was asked for");
            Assert.IsFalse(AssetManager.IsAssetLoaded("a"));
            Assert.IsFalse(AssetManager.IsAssetLoaded("b"));
        }

        [UnityTest]
        public IEnumerator DisposedWhileItLoads_LeavesNothingBehind() => UniTask.ToCoroutine(async () =>
        {
            var gate = new UniTaskCompletionSource();
            var slow = new FakeAssetSource { Gate = gate.Task };
            slow.Add("a");
            slow.Add("prefab");
            AssetManager.RegisterSource(slow);
            int before = Resources.FindObjectsOfTypeAll<TestAsset>().Length;

            var loader = NewLoader();
            var handle = loader.LoadAssetAsync<TestAsset>("a");
            var copy = loader.InstantiateAsync<TestAsset>("prefab");
            loader.Dispose();
            gate.TrySetResult();

            Assert.IsNull(await handle);
            Assert.IsNull(await copy);
            Assert.AreEqual(before, Resources.FindObjectsOfTypeAll<TestAsset>().Length, "no copy was made");
            Assert.AreEqual(0, AssetManager.RefCount("a"));
            Assert.AreEqual(0, AssetManager.RefCount("prefab"));
            CollectionAssert.AreEquivalent(new[] { "a", "prefab" }, slow.Released);
        });

        [Test]
        public void LoadersWithTheSameName_GiveBackOnlyTheirOwn()
        {
            var fake = new FakeAssetSource();
            fake.Add("a");
            AssetManager.RegisterSource(fake);
            var one = NewLoader();
            var other = NewLoader();
            var handle = one.LoadAssetAsync<TestAsset>("a");
            other.LoadAssetAsync<TestAsset>("a");
            Assert.AreEqual(2, AssetManager.RefCountFor("a", new AssetLoaderId("owner")), "the report counts by name");

            one.Dispose();
            one.Dispose();
            Assert.AreEqual(1, AssetManager.RefCount("a"), "the other one still needs it");

            one.LoadAssetAsync<TestAsset>("a"); // a loader can be used again
            handle.Release();
            other.Dispose();
            Assert.AreEqual(1, AssetManager.RefCount("a"), "a handle from before does not touch the new use");
            one.Dispose();
            CollectionAssert.AreEqual(new[] { "a" }, fake.Released, "freed once");
        }

        [UnityTest]
        public IEnumerator UnloadAsset_DoesNotTakeWhatAnInstanceStandsOn() => UniTask.ToCoroutine(async () =>
        {
            var fake = new FakeAssetSource();
            fake.Add("prefab");
            AssetManager.RegisterSource(fake);
            var loader = NewLoader();
            var instance = await loader.InstantiateAsync<TestAsset>("prefab");

            loader.UnloadAsset("prefab");
            Assert.IsTrue(AssetManager.IsAssetLoaded("prefab"), "the instance needs it");
            loader.Destroy(instance);
            Assert.IsFalse(AssetManager.IsAssetLoaded("prefab"));

            Object.DestroyImmediate(await loader.InstantiateAsync<TestAsset>("prefab")); // as a scene does with all that is in it
            loader.Dispose();
            Assert.IsFalse(AssetManager.IsAssetLoaded("prefab"), "Dispose gives back for an instance that is gone too");
        });
    }
}
