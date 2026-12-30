using System;
using System.Collections.Generic;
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
    /// What the inspectors of the build say in red. All of it are mistakes that a build accepts without a word, and that
    /// show up as missing content in the app.
    /// </summary>
    public sealed class AuthoringValidationTests
    {
        private const string Pointer = AssetBundleLayout.EmbeddedCatalogPointerFileName;
        private const string CatalogName = "catalog_test_v1.0_b1_dev_abcd.lzma";

        private readonly List<Object> _made = new List<Object>();
        private string _folder; // in place of the folder inside of the app

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Application.temporaryCachePath, "pf_cd_validation_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var made in _made) Object.DestroyImmediate(made);
            _made.Clear();
            Directory.Delete(_folder, true);
        }

        private T Make<T>() where T : ScriptableObject
        {
            var made = ScriptableObject.CreateInstance<T>();
            _made.Add(made);
            return made;
        }

        private static byte[] SomeCatalog() => CatalogBinary.Write(new Catalog(Array.Empty<CatalogBundle>(), Array.Empty<CatalogAsset>()));

        private static string Join(IEnumerable<AuthoringIssue> issues, MessageType severity) =>
            string.Join("\n", issues.Where(i => i.Severity == severity).Select(i => i.Message));

        [Test]
        public void DeletedGroup_IsAnError()
        {
            var deleted = Make<AssetGroup>();
            var manifest = Make<ContentBuildManifest>();
            manifest.Sets.Add(new ContentSet { Id = "whole", Groups = new List<AssetGroup> { Make<AssetGroup>() } });
            manifest.Sets.Add(new ContentSet { Id = "broken", Groups = new List<AssetGroup> { Make<AssetGroup>(), deleted } });
            manifest.AlwaysIncluded.Add(deleted);
            StringAssert.DoesNotContain("does not exist any more", Join(manifest.Validate(), MessageType.Error));

            Object.DestroyImmediate(deleted);

            string errors = Join(manifest.Validate(), MessageType.Error);
            StringAssert.Contains("ContentSet 'broken' names a group that does not exist any more", errors);
            StringAssert.Contains("AlwaysIncluded names a group that does not exist any more", errors);
            StringAssert.DoesNotContain("'whole'", errors);
        }

        [Test]
        public void MissingOrDamagedCatalog_IsAnErrorOfTheManifest()
        {
            var manifest = Make<ContentBuildManifest>();
            string Errors() => Join(manifest.CompareWithLastBuild(new List<AssetGroup>(), "Android", _folder), MessageType.Error);

            StringAssert.Contains("Embedded catalog not found for platform 'Android'", Errors());

            File.WriteAllText(Path.Combine(_folder, Pointer), CatalogName);
            File.WriteAllText(Path.Combine(_folder, CatalogName), "404: Not Found");
            StringAssert.Contains("Embedded catalog not found for platform 'Android'", Errors());
            StringAssert.Contains(CatalogName, Errors(), "says which file is damaged");

            // A catalog alone is enough: when every group is Remote, no bundle lies beside it.
            File.WriteAllBytes(Path.Combine(_folder, CatalogName), SomeCatalog());
            Assert.AreEqual("", Errors());
        }

        [Test]
        public void OfflineConfig_SaysInRedWhichFileKeepsTheAppFromOpening()
        {
            var config = Make<CatalogEditorConfig>();
            void AssertRed(string file, string when)
            {
                Assert.IsNull(CatalogEditorConfig.LiveEmbeddedCatalog(_folder).FileName, "not shown as the current catalog: " + when);
                config.OfflineBuild = false;
                Assert.IsNull(config.OfflineCatalogError(_folder), "the server can have one: " + when);
                config.OfflineBuild = true;
                StringAssert.Contains("No catalog inside of the app", config.OfflineCatalogError(_folder), when);
                StringAssert.Contains(Path.Combine(_folder, file), config.OfflineCatalogError(_folder), when);
            }

            AssertRed(Pointer, "nothing was built");
            File.WriteAllText(Path.Combine(_folder, Pointer), "\n");
            AssertRed(Pointer, "a pointer that names nothing");
            File.WriteAllText(Path.Combine(_folder, Pointer), CatalogName + "\n");
            AssertRed(CatalogName, "a pointer without its catalog");

            byte[] whole = SomeCatalog();
            foreach (int length in new[] { 0, whole.Length / 2 })
            {
                File.WriteAllBytes(Path.Combine(_folder, CatalogName), whole.Take(length).ToArray());
                AssertRed(CatalogName, "the editor was closed after " + length + " bytes of the catalog");
            }

            File.WriteAllBytes(Path.Combine(_folder, CatalogName), whole);
            Assert.IsNull(config.OfflineCatalogError(_folder));
            Assert.AreEqual(CatalogName, CatalogEditorConfig.LiveEmbeddedCatalog(_folder).FileName);
        }

        [Test]
        public void PlatformWithoutACatalogInside_IsAnErrorInBothInspectors()
        {
            var config = Make<CatalogEditorConfig>();
            config.BuildPlatform = ContentBuildTarget.StandaloneWindows;
            Assume.That(Directory.Exists(ContentPlatform.GetEmbeddedAssetBundlePath(config.PlatformFolder())), Is.False,
                "this project has content for Windows");

            StringAssert.DoesNotContain("No catalog inside of the app", Join(config.Validate(), MessageType.Error), "the server can have one");
            config.OfflineBuild = true;
            StringAssert.Contains("No catalog inside of the app for StandaloneWindows64", Join(config.Validate(), MessageType.Error));

            var manifest = Make<ContentBuildManifest>();
            manifest.Config = config;
            StringAssert.Contains("Embedded catalog not found for platform 'StandaloneWindows64'", Join(manifest.Validate(), MessageType.Error));
        }

        [Test]
        public void CatalogOfTheOtherMode_IsAWarningOfTheManifest()
        {
            File.WriteAllText(Path.Combine(_folder, Pointer), CatalogName); // it says "dev"
            File.WriteAllBytes(Path.Combine(_folder, CatalogName), SomeCatalog());
            var manifest = Make<ContentBuildManifest>();
            manifest.Config = Make<CatalogEditorConfig>();
            string Warnings() => Join(manifest.CompareWithLastBuild(new List<AssetGroup>(), "Android", _folder), MessageType.Warning);

            manifest.Config.Mode = BuildMode.Development;
            Assert.AreEqual("", Warnings());
            manifest.Config.Mode = BuildMode.Production;
            StringAssert.Contains("Last embedded build was 'dev' but Config.Mode is now 'prod'", Warnings());
        }

        private CatalogEditorConfig ConfigAfterBuild(int number)
        {
            var config = Make<CatalogEditorConfig>();
            var fields = new SerializedObject(config);
            fields.FindProperty("_catalogBuildNumber").intValue = number;
            fields.ApplyModifiedPropertiesWithoutUndo();
            return config;
        }

        [Test]
        public void PublishedCatalogWithoutAHigherNumber_IsAnError()
        {
            using var contentOfTheGame = SmallContent.PutContentOfTheGameAside(); // it has a number too
            var config = ConfigAfterBuild(7);
            string Errors() => Join(config.Validate(), MessageType.Error);
            Assert.AreEqual("", Errors(), "the next one is 8");

            foreach (string notHigher in new[] { "7", "5" })
            {
                config.BuildNumberOverride = notHigher;
                StringAssert.Contains("the build number 7 again", Errors());
                StringAssert.Contains("Raise 'Build # override'", Errors());
            }
            config.BuildNumberOverride = "8";
            Assert.AreEqual("", Errors());

            config.ReuseLastBuildNumber = true;
            StringAssert.Contains("the build number 7 again", Errors());
            StringAssert.Contains("Turn 'Reuse last build #' off", Errors());

            config.OfflineBuild = true;
            StringAssert.DoesNotContain("again", Errors(), "nothing is published");
        }

        // The last number lies in the config. A button sets it back, and so does an older config out of git.
        [Test]
        public void NumberThatWasSetBack_IsAnError_WhenTheAppHasAHigherOneInside()
        {
            using var contentOfTheGame = SmallContent.PutContentOfTheGameAside();
            var config = ConfigAfterBuild(0);
            string inside = ContentPlatform.GetEmbeddedAssetBundlePath(config.PlatformFolder());
            Directory.CreateDirectory(inside);
            string BuildInside(string appVersion, int number)
            {
                string name = CatalogNameVersion.Compose("game", appVersion, number, "dev", "abcd");
                File.WriteAllText(Path.Combine(inside, Pointer), name);
                File.WriteAllBytes(Path.Combine(inside, name), SomeCatalog());
                return name;
            }
            string Errors() => Join(config.Validate(), MessageType.Error);
            Assert.AreEqual("", Errors(), "nothing was built yet");

            string catalog = BuildInside(config.AppVersion(), 3);
            StringAssert.Contains("gets the build number 1, and the one inside of the app has 3 already: " + catalog, Errors());
            StringAssert.Contains("Set 'Build # override' to 4", Errors());
            config.BuildNumberOverride = "3";
            StringAssert.Contains("gets the build number 3, and the one inside of the app has 3 already", Errors());
            config.BuildNumberOverride = "4";
            Assert.AreEqual("", Errors());

            config.BuildNumberOverride = "";
            BuildInside("0.0.1", 3);
            Assert.AreEqual("", Errors(), "a new version of the app is newer in any case");
        }

        // Earlier versions had their downloads in two folders below persistentDataPath.
        [TestCase("file://{persistentDataPath}", true)]
        [TestCase("file://{persistentDataPath}/AssetBundles/", true)]
        [TestCase("file://{persistentDataPath}/PFoundContent/cache", true)]
        [TestCase("file://{persistentDataPath}/server", false)]
        [TestCase("file://{PROJECT}", false)]
        [TestCase("https://cdn.example.com/game", false)]
        [TestCase("", false)]
        public void ServerInAFolderThatEveryStartDeletes_IsAnError(string baseUrl, bool isRed)
        {
            using var contentOfTheGame = SmallContent.PutContentOfTheGameAside();
            var config = Make<CatalogEditorConfig>();
            config.Environments.Add(new ContentEnvironmentEntry { Name = "prod", BaseUrl = "https://cdn.example.com" });
            config.Environments.Add(new ContentEnvironmentEntry { Name = "mine", BaseUrl = baseUrl });
            string errors = Join(config.Validate(), MessageType.Error);
            Assert.AreEqual(isRed, errors.Contains("Every start of an app deletes"), errors);
            if (isRed) StringAssert.Contains($"'mine' would lie in file://{Application.persistentDataPath}/", errors);

            config.OfflineBuild = true;
            StringAssert.DoesNotContain("Every start of an app deletes", Join(config.Validate(), MessageType.Error), "nobody asks a server");
        }

        [Test]
        public void ReuseLastBuildNumber_KeepsTheNumber()
        {
            var config = ConfigAfterBuild(7);
            Assert.AreEqual(8, config.ResolveNextBuildNumber(), "the next one");
            config.BuildNumberOverride = "no number";
            StringAssert.Contains("no number", Join(config.Validate(), MessageType.Warning));

            config.ReuseLastBuildNumber = true;
            StringAssert.DoesNotContain("no number", Join(config.Validate(), MessageType.Warning), "nobody reads the override now");
            config.BuildNumberOverride = "12";
            Assert.AreEqual(7, config.ResolveNextBuildNumber(), "the same one again");
        }
    }
}
