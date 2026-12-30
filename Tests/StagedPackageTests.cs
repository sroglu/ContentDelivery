using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using PFound.ContentDelivery.Core;
using PFound.ContentDelivery.Editor;
using Object = UnityEngine.Object;

namespace PFound.ContentDelivery.Tests
{
    /// <summary>
    /// What a build leaves inside of the app: its own bundles, its catalog, the pointer, and nothing from an earlier build.
    /// The app opens exactly that. The bundles are plain files here, the build itself is not run.
    /// </summary>
    public sealed class StagedPackageTests
    {
        private const string Pointer = AssetBundleLayout.EmbeddedCatalogPointerFileName;

        private string _root, _built, _inside, _publish;
        private CatalogEditorConfig _config;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Application.temporaryCachePath, "pf_cd_staged_" + Guid.NewGuid().ToString("N"));
            _built = Path.Combine(_root, "built");
            _inside = Path.Combine(_root, "inside");
            _publish = Path.Combine(_root, "publish");
            foreach (string folder in new[] { _built, _inside, _publish }) Directory.CreateDirectory(folder);
            _config = ScriptableObject.CreateInstance<CatalogEditorConfig>();

            // An earlier build: Unity has laid a .meta beside every file.
            foreach (string name in new[] { "bundle_of_before", "catalog_of_before.lzma", Pointer })
            {
                File.WriteAllText(Path.Combine(_inside, name), "before");
                File.WriteAllText(Path.Combine(_inside, name + ".meta"), "before");
            }
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_config);
            Directory.Delete(_root, true);
        }

        private static string[] FilesIn(string folder) =>
            Directory.GetFileSystemEntries(folder).Select(Path.GetFileName).ToArray();

        // A Local bundle and a Remote one, where the pipeline puts them. Offline it makes both of them Local and publishes none.
        private void Stage(bool offline)
        {
            File.WriteAllText(Path.Combine(_built, "local.bundle"), "local");
            if (offline) File.WriteAllText(Path.Combine(_built, "remote.bundle"), "remote");
            else foreach (string name in new[] { "local", "remote" }) File.WriteAllText(Path.Combine(_publish, name), name);
            _config.OfflineBuild = offline;

            Stage(new Catalog(
                new[]
                {
                    new CatalogBundle { Name = "a", Hash = "local", Local = true, SizeBytes = 5 },
                    new CatalogBundle { Name = "b", Hash = "remote", Local = offline, SizeBytes = 6 },
                },
                Array.Empty<CatalogAsset>()));
        }

        private void Stage(Catalog catalog) => CatalogEditorBuildRunner.StagePackage(
            new ContentBuildReport { AppDirectory = _built, PublishDirectory = _publish }, catalog, _config, _inside);

        private EmbeddedCatalogResult OpenAsTheApp()
        {
            var read = EmbeddedCatalogReader.ReadAsync(_inside).GetAwaiter().GetResult();
            Assert.IsTrue(read.Found, read.Problem);
            return read;
        }

        [Test]
        public void OnlineBuild_ShipsOnlyWhatIsLocal()
        {
            Stage(offline: false);

            var opened = OpenAsTheApp();
            Assert.AreEqual("a", opened.Catalog.AllBundles.Single(bundle => bundle.Local).Name, "the other one comes from the server");
            string catalog = opened.FileName;
            CollectionAssert.AreEquivalent(new[] { "local.bundle", catalog, Pointer, Pointer + ".meta" }, FilesIn(_inside));
            CollectionAssert.AreEquivalent(
                new[] { "local", "remote", catalog, AssetBundleLayout.RemoteCatalogPointerFileName }, FilesIn(_publish));
        }

        [Test]
        public void OfflineBuild_ShipsEverything()
        {
            Stage(offline: true);

            var opened = OpenAsTheApp();
            CollectionAssert.AreEquivalent(
                new[] { "local.bundle", "remote.bundle", opened.FileName, Pointer, Pointer + ".meta" }, FilesIn(_inside));
            CollectionAssert.IsEmpty(FilesIn(_publish), "there is no server");
            foreach (var bundle in opened.Catalog.AllBundles)
            {
                Assert.IsTrue(bundle.Local, bundle.Name + ": there is no server to ask");
                Assert.AreEqual(new FileInfo(Path.Combine(_inside, bundle.Hash + ".bundle")).Length, bundle.SizeBytes, bundle.Name);
            }
        }

        [Test]
        public void MissingBundle_StopsTheBuild([Values] bool offline)
        {
            _config.OfflineBuild = offline;

            var stop = Assert.Throws<FileNotFoundException>(() => Stage(new Catalog(
                new[] { new CatalogBundle { Name = "a", Hash = "never_written", Local = true } }, Array.Empty<CatalogAsset>())));
            StringAssert.Contains("never_written", stop.Message);
            CollectionAssert.IsSubsetOf(new[] { "bundle_of_before", "catalog_of_before.lzma", Pointer }, FilesIn(_inside), "the last build still opens");
        }

        [Test]
        public void ConfigUnloadedByTheBundleBuild_IsTakenFromItsFileAgain()
        {
            const string path = "Assets/__pf_cd_staged_config.asset";
            AssetDatabase.CreateAsset(_config, path);
            try
            {
                _config.OfflineBuild = true; // as a script does it, Unity does not know that the config has changed
                var config = _config;
                CatalogEditorBuildRunner.KeepThrough(ref config, () => { Resources.UnloadAsset(_config); return 0; });

                Assert.IsTrue(!_config, "the step has unloaded it, so this is the case");
                Assert.IsTrue(config, "it is there again");
                Assert.IsTrue(config.OfflineBuild, "and says what the build started with");
            }
            finally { AssetDatabase.DeleteAsset(path); }
        }
    }
}
