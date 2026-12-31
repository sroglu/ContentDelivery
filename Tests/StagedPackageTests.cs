using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using PFound.ContentDelivery.Core;
using PFound.ContentDelivery.Editor;
using static PFound.ContentDelivery.Tests.TestTools;
using Object = UnityEngine.Object;

namespace PFound.ContentDelivery.Tests
{
    /// <summary>
    /// What a build leaves inside of the app: its own bundles, its catalog, the pointer, and nothing from an earlier build.
    /// The app opens exactly that. And what stops a build before it leaves anything. The bundles are plain files here, except
    /// in the tests that call the pipeline itself.
    /// </summary>
    public sealed class StagedPackageTests
    {
        private const string Pointer = AssetBundleLayout.EmbeddedCatalogPointerFileName;
        private static readonly string[] s_lastBuild = { "bundle_of_before", "catalog_of_before.lzma", Pointer };

        private readonly List<AssetGroup> _groups = new List<AssetGroup>();
        private string _root, _built, _inside, _publish;
        private CatalogEditorConfig _config;
        private ContentBuildManifest _manifest;

        [SetUp]
        public void SetUp()
        {
            _root = NewPlace("staged");
            _built = Path.Combine(_root, "built");
            _inside = Path.Combine(_root, "inside");
            _publish = Path.Combine(_root, "publish");
            foreach (string folder in new[] { _built, _inside, _publish }) Directory.CreateDirectory(folder);
            _config = ScriptableObject.CreateInstance<CatalogEditorConfig>();
            _manifest = ScriptableObject.CreateInstance<ContentBuildManifest>();

            // An earlier build: Unity has laid a .meta beside every file.
            foreach (string name in s_lastBuild)
            {
                File.WriteAllText(Path.Combine(_inside, name), "before");
                File.WriteAllText(Path.Combine(_inside, name + ".meta"), "before");
            }
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_config);
            Object.DestroyImmediate(_manifest);
            Directory.Delete(_root, true);
            var stuck = _groups.Select(group => PathOf(group.Entries[0].Address)).Where(path => !AssetDatabase.DeleteAsset(path)).ToArray();
            foreach (var group in _groups) Object.DestroyImmediate(group);
            _groups.Clear();
            CollectionAssert.IsEmpty(stuck, "still in the project");
        }

        private static string[] FilesIn(string folder) =>
            Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/')).ToArray();

        private void AssertTheLastBuildIsWhole() => CollectionAssert.IsSubsetOf(s_lastBuild, FilesIn(_inside), "the last build still opens");

        // A Local bundle and a Remote one, where the pipeline puts them. Offline it makes both of them Local and publishes none.
        private void Stage(bool offline)
        {
            File.WriteAllText(Path.Combine(_built, "local.bundle"), "local");
            if (offline) File.WriteAllText(Path.Combine(_built, "remote.bundle"), "remote");
            else
                foreach (var (folder, name, text) in new[] { ("A", "a_local", "local"), ("B", "b_remote", "remote") })
                    File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(_publish, folder)).FullName, name), text);
            _config.OfflineBuild = offline;

            Stage(new Catalog(
                new[]
                {
                    new CatalogBundle { Name = "a", Folder = "A", Hash = "local", Local = true, SizeBytes = 5 },
                    new CatalogBundle { Name = "b", Folder = "B", Hash = "remote", Local = offline, SizeBytes = 6 },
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
            string ofThisVersion = AssetBundleLayout.RemoteCatalogPointerFileNameFor(_config.AppVersion()), general = AssetBundleLayout.RemoteCatalogPointerFileName;
            CollectionAssert.AreEquivalent(new[] { "A/a_local", "B/b_remote", "Catalogs/" + catalog, ofThisVersion, general }, FilesIn(_publish));
            foreach (string pointer in new[] { ofThisVersion, general })
            {
                RemoteCatalogPointerReader.TryParseCatalogFileName(File.ReadAllText(Path.Combine(_publish, pointer)), out string named);
                Assert.AreEqual(catalog, named, pointer);
            }
        }

        private sealed class HeardUploads : ICdnUploader
        {
            public readonly List<string> Keys = new List<string>();

            public Task UploadFileAsync(string localPath, string remoteKey, CancellationToken cancellationToken = default)
            {
                Keys.Add(remoteKey);
                return Task.CompletedTask;
            }
        }

        [Test]
        public void Upload_NamesTheCatalog_OnlyWhenAllOfItIsThere()
        {
            Stage(offline: false);
            var uploads = new HeardUploads();
            CdnUpload.UploadPublishDirectoryAsync(uploads, _publish).GetAwaiter().GetResult(); // this uploader never waits

            string catalog = OpenAsTheApp().FileName;
            CollectionAssert.AreEquivalent(FilesIn(_publish), uploads.Keys, "every file, once");
            CollectionAssert.AreEquivalent(new[] { "A/a_local", "B/b_remote" }, uploads.Keys.Take(2), "first what the catalog names");
            Assert.AreEqual("Catalogs/" + catalog, uploads.Keys[2], "then the catalog");
            Assert.IsTrue(uploads.Keys.Skip(3).All(AssetBundleLayout.IsRemoteCatalogPointer), "the pointers last");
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
            AssertTheLastBuildIsWhole();
        }

        [Test]
        public void CatalogThatNoAppWouldTake_StopsTheBuild()
        {
            File.WriteAllText(Path.Combine(_publish, "remote"), "remote");
            var catalog = new Catalog(
                new[] { new CatalogBundle { Name = "b", Hash = "remote" } }, Array.Empty<CatalogAsset>(), contentHash: "of_other_bundles");

            var stop = Assert.Throws<ContentDeliveryException>(() => Stage(catalog));
            StringAssert.Contains("other bundles", stop.Message);
            AssertTheLastBuildIsWhole();
            Assert.AreEqual("before", File.ReadAllText(Path.Combine(_inside, Pointer)));
            CollectionAssert.AreEqual(new[] { "remote" }, FilesIn(_publish), "and no pointer names this one for the apps");
        }

        [Test]
        public void OnlineBuildWithoutAFolderForTheServer_Stops()
        {
            var catalog = new Catalog(new[] { new CatalogBundle { Name = "b", Hash = "remote" } }, Array.Empty<CatalogAsset>());
            Assert.Throws<ArgumentNullException>(
                () => CatalogEditorBuildRunner.StagePackage(new ContentBuildReport { AppDirectory = _built }, catalog, _config, _inside),
                "otherwise the server would never name this catalog, and nobody would hear of it");
        }

        [UnityTest]
        public IEnumerator TheButtonThatAsksTheServer_ReadsThePointerOfThisVersion() => UniTask.ToCoroutine(async () =>
        {
            using var server = new TestServer();
            string folder = AssetBundleLayout.PlatformSubPath("iOS") + "/";
            server.Put(folder + AssetBundleLayout.RemoteCatalogPointerFileName, Encoding.UTF8.GetBytes(AssetBundleLayout.CatalogFileNameKey + "=catalog_for_others.lzma"));
            server.Put(folder + AssetBundleLayout.RemoteCatalogPointerFileNameFor(_config.AppVersion()),
                Encoding.UTF8.GetBytes(AssetBundleLayout.CatalogFileNameKey + "=catalog_for_this_app.lzma"));
            _config.Environments.Add(new ContentEnvironmentEntry { Name = "test", BaseUrl = server.Url });

            var asking = _config.CheckRemoteAsync();
            _config.Environments.Clear(); // the inspector is still in use
            var status = await asking;
            StringAssert.Contains("catalog_for_this_app.lzma", status["test / iOS"]);
            StringAssert.Contains("missing", status["test / Android"]);
        });

        // All groups of the build are still without an entry, or their files are gone.
        [TestCase(false)]
        [TestCase(true)]
        public void BuildWithoutABundle_StopsBeforeItReplacesTheLastOne(bool offline)
        {
            var empty = ScriptableObject.CreateInstance<AssetGroup>();
            var report = BundleBuildPipeline.Build(new[] { empty }, Path.Combine(_root, "build"));
            Object.DestroyImmediate(empty);
            _config.OfflineBuild = offline;

            var stop = Assert.Throws<ContentDeliveryException>(() => CatalogEditorBuildRunner.StagePackage(
                report, CatalogJson.Parse(report.CatalogJson), _config, _inside));
            StringAssert.Contains("no bundle", stop.Message);
            AssertTheLastBuildIsWhole();
        }

        [TestCase("pf_cd_same", "pf_cd_same")]
        [TestCase("pf_cd_same", "PF_CD_Same", Description = "the same file on many disks")]
        [TestCase("", "", Description = "both have the name that the create menu gives")]
        public void TwoGroupsWithOneName_StopTheBuild(string first, string second)
        {
            var groups = new[] { TextGroup(first, "one"), TextGroup(second, "two") };
            string output = Path.Combine(_root, "build");

            string stop = Assert.Throws<ContentDeliveryException>(() => BundleBuildPipeline.Build(groups, output)).Message;
            StringAssert.Contains("Two bundles would have the name", stop);
            StringAssert.Contains("another bundle name", stop, "it says what to do");
            Assert.IsFalse(Directory.Exists(Path.Combine(output, "publish")), "nothing is there for an upload");
        }

        [Test]
        public void TwoGroupsWithOneName_AreRedInTheManifest_WhenOneBuildHasBoth()
        {
            _manifest.Sets.Add(new ContentSet { Id = "one", Groups = { TextGroup("pf_cd_same", "one") } });
            _manifest.Sets.Add(new ContentSet { Id = "two", Groups = { TextGroup("pf_cd_same", "two") } });
            bool IsRed() => _manifest.Validate().Any(issue => issue.Severity == MessageType.Error && issue.Message.Contains("Two bundles would have the name 'pf_cd_same'"));

            _manifest.Selection = BuildSelectionMode.AllSets;
            Assert.IsTrue(IsRed());

            _manifest.Selection = BuildSelectionMode.SingleSet;
            _manifest.SelectedSetId = "one";
            Assert.IsFalse(IsRed(), "each set is built alone");
        }

        private AssetGroup TextGroup(string bundleName, string address)
        {
            string path = PathOf(address);
            File.WriteAllText(path, address);
            AssetDatabase.ImportAsset(path);
            var group = ScriptableObject.CreateInstance<AssetGroup>();
            group.name = "AssetGroup";
            group.BundleName = bundleName;
            group.Entries.Add(new AssetEntry { Asset = AssetDatabase.LoadAssetAtPath<TextAsset>(path), Address = address });
            _groups.Add(group);
            return group;
        }

        private static string PathOf(string address) => "Assets/__pf_cd_staged_" + address + ".txt";

        [Test]
        public void ConfigUnloadedByTheBundleBuild_IsTakenFromItsFileAgain()
        {
            const string path = "Assets/__pf_cd_staged_config.asset";
            AssetDatabase.CreateAsset(_config, path);
            bool isGone;
            try
            {
                _config.OfflineBuild = true; // as a script does it, Unity does not know that the config has changed
                var config = _config;
                CatalogEditorBuildRunner.KeepThrough(ref config, () => { Resources.UnloadAsset(_config); return 0; });

                Assert.IsTrue(!_config, "the step has unloaded it, so this is the case");
                Assert.IsTrue(config, "it is there again");
                Assert.IsTrue(config.OfflineBuild, "and says what the build started with");
            }
            finally { isGone = AssetDatabase.DeleteAsset(path); }
            Assert.IsTrue(isGone, path);
        }
    }
}
