using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using PFound.ContentDelivery.Editor;

namespace PFound.ContentDelivery.Tests
{
    /// <summary>
    /// The editor fast-path source: addresses resolve straight to live project assets (no bundle build / download /
    /// cache), the address→path map is built from the authoring <see cref="AssetGroup"/>, and toggling the source
    /// off lets the load chain fall through to the bundle path. The async live-load + sub-asset pick over a real
    /// composite asset are exercised here / manually, same as the sibling bundle suites.
    /// </summary>
    public sealed class EditorFastPathTests
    {
        private const string AssetFolder = "Assets/__pf_cd_fastpath";
        private const string Address = "fastpath/mat";
        private string _matPath;
        private AssetGroup _group;
        private Material _stale;

        [OneTimeSetUp]
        public void CreateProjectAssets()
        {
            if (!AssetDatabase.IsValidFolder(AssetFolder)) AssetDatabase.CreateFolder("Assets", "__pf_cd_fastpath");

            var material = new Material(Shader.Find("Unlit/Color")) { name = "Red" };
            _matPath = AssetFolder + "/Red.mat";
            AssetDatabase.CreateAsset(material, _matPath);

            _group = ScriptableObject.CreateInstance<AssetGroup>();
            _group.BundleName = "fastpath_bundle";
            _group.Entries = new List<AssetEntry> { new AssetEntry { Asset = material, Address = Address } };
            AssetDatabase.CreateAsset(_group, AssetFolder + "/Group.asset");
            AssetDatabase.SaveAssets();

            // An in-memory stand-in for the "built bundle" path, so a fall-through resolves to a DIFFERENT asset.
            _stale = new Material(Shader.Find("Unlit/Color")) { name = "Stale" };
        }

        [OneTimeTearDown]
        public void Cleanup()
        {
            Object.DestroyImmediate(_stale);
            Assert.IsTrue(AssetDatabase.DeleteAsset(AssetFolder), AssetFolder);
        }

        [SetUp]
        public void Reset() => AssetManager.ResetForTests();

        [Test]
        public void Build_MapsAddressToProjectAssetPath()
        {
            var map = EditorAddressMap.Build(new[] { _group });
            Assert.IsTrue(map.TryGetValue(Address, out var path));
            Assert.AreEqual(_matPath, path, "address maps to the live project asset path");
        }

        [UnityTest]
        public IEnumerator Resolve_ReturnsLiveProjectAsset_WithoutBundles() => UniTask.ToCoroutine(async () =>
        {
            var source = new EditorAssetSource(EditorAddressMap.Build(new[] { _group }));

            var loaded = await source.LoadAsync<Material>(Address);
            Assert.IsNotNull(loaded, "address resolves directly to the project asset");
            Assert.AreEqual("Red", loaded.name);
            Assert.AreEqual(AssetDatabase.LoadAssetAtPath<Material>(_matPath), loaded, "it is the live project asset, not a copy");

            var unknown = await source.LoadAsync<Material>("not/authored");
            Assert.IsNull(unknown, "an address absent from the map misses so the chain can fall through");
        });

        [UnityTest]
        public IEnumerator Resolve_AsComponent_IsAnAssertion() => UniTask.ToCoroutine(async () =>
        {
            // The project would serve it, a bundle would not: without the assertion only a build shows the mistake.
            var source = new EditorAssetSource(EditorAddressMap.Build(new[] { _group }));

            LogAssert.Expect(LogType.Assert, new Regex(Regex.Escape(Address) + ".*Transform"));
            await source.LoadAsync<Transform>(Address);

            await source.LoadAsync<Transform>("not/authored"); // not its business: Resources can serve a component
        });

        // The same mistake as in a bundle, and here it is found first.
        [UnityTest]
        public IEnumerator Resolve_AsAnotherType_SaysWhereItLooked() => UniTask.ToCoroutine(async () =>
        {
            AssetManager.RegisterSource(new EditorAssetSource(EditorAddressMap.Build(new[] { _group })), AssetSourcePlace.Project);
            var told = new HeardFailures();
            string reason = $"The open project has no '{Address}' as Texture2D: it should be in '{_matPath}'.";
            LogAssert.Expect(LogType.Error, new Regex(Regex.Escape($"Load failed for '{Address}' as Texture2D: ") + ".*" + Regex.Escape(reason)));
            Assert.IsNull(await AssetManager.LoadAssetAsync<Texture2D>(Address));
            CollectionAssert.AreEqual(new[] { $"{Address}: {reason}" }, told);
        });

        [UnityTest]
        public IEnumerator Toggle_FastPathWins_DisabledFallsThroughToBundlePath() => UniTask.ToCoroutine(async () =>
        {
            bool original = EditorFastPathMode.Enabled;
            try
            {
                // The order of a real start: the fast path registers when Play is pressed, the app its content after that.
                EditorFastPathMode.Enabled = true;
                AssetManager.RegisterSource(StaleBundles());

                var hot = await AssetManager.LoadAssetAsync<Material>(Address);
                Assert.AreEqual("Red", hot.name, "the open project wins, no matter who registers later");

                // Toggle OFF: drops the fast-path source; with the cached entry gone too, the chain falls to the bundle path.
                EditorFastPathMode.Enabled = false;
                AssetManager.UnloadAsset(Address);

                var cold = await AssetManager.LoadAssetAsync<Material>(Address);
                Assert.AreEqual("Stale", cold.name, "with the fast-path off, the bundle path resolves the address");
            }
            finally { EditorFastPathMode.Enabled = original; }
        });

        [UnityTest]
        public IEnumerator Override_StandsBeforeTheOpenProject() => UniTask.ToCoroutine(async () =>
        {
            // A tool that swaps an asset says so with its place; it does not depend on being the last to register.
            AssetManager.RegisterSource(StaleBundles(), AssetSourcePlace.Override);
            AssetManager.RegisterSource(new EditorAssetSource(EditorAddressMap.Build(new[] { _group })), AssetSourcePlace.Project);

            var swapped = await AssetManager.LoadAssetAsync<Material>(Address);
            Assert.AreEqual("Stale", swapped.name);
        });

        // Stand-in for the real bundle source: resolves the same address to the "stale" asset.
        private FakeAssetSource StaleBundles()
        {
            var bundles = new FakeAssetSource();
            bundles.Map[Address] = _stale;
            return bundles;
        }

        [Test]
        public void Enabled_Persists_AndRestores()
        {
            bool original = EditorFastPathMode.Enabled;
            try
            {
                EditorFastPathMode.Enabled = false;
                Assert.IsFalse(EditorFastPathMode.Enabled);
                EditorFastPathMode.Enabled = true;
                Assert.IsTrue(EditorFastPathMode.Enabled);
            }
            finally { EditorFastPathMode.Enabled = original; }
        }
    }
}
