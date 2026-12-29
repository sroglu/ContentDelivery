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
            File.WriteAllBytes(Path.Combine(_folder, CatalogName),
                CatalogBinary.Write(new Catalog(Array.Empty<CatalogBundle>(), Array.Empty<CatalogAsset>())));
            Assert.AreEqual("", Errors());
        }

        [Test]
        public void LiveCatalog_IsTheOneTheAppWouldOpen()
        {
            Assert.IsNull(CatalogEditorConfig.LiveEmbeddedCatalogFile(_folder), "nothing was built");

            File.WriteAllText(Path.Combine(_folder, Pointer), "\n");
            Assert.IsNull(CatalogEditorConfig.LiveEmbeddedCatalogFile(_folder), "a pointer that names nothing");

            File.WriteAllText(Path.Combine(_folder, Pointer), CatalogName + "\n");
            Assert.IsNull(CatalogEditorConfig.LiveEmbeddedCatalogFile(_folder), "a pointer without its catalog");

            File.WriteAllText(Path.Combine(_folder, CatalogName), "");
            Assert.AreEqual(CatalogName, CatalogEditorConfig.LiveEmbeddedCatalogFile(_folder));
        }

        [Test]
        public void OfflineConfig_WithoutACatalogInside_IsAnError()
        {
            var config = Make<CatalogEditorConfig>();
            config.BuildPlatform = ContentBuildTarget.StandaloneWindows;
            Assume.That(Directory.Exists(ContentPlatform.GetEmbeddedAssetBundlePath(config.PlatformFolder())), Is.False,
                "this project has content for Windows");

            StringAssert.DoesNotContain("No catalog inside of the app", Join(config.Validate(), MessageType.Error), "the server can have one");
            config.OfflineBuild = true;
            StringAssert.Contains("No catalog inside of the app for StandaloneWindows64", Join(config.Validate(), MessageType.Error));
        }

        [Test]
        public void ReuseLastBuildNumber_KeepsTheNumber()
        {
            var config = Make<CatalogEditorConfig>();
            var fields = new SerializedObject(config);
            fields.FindProperty("_catalogBuildNumber").intValue = 7;
            fields.ApplyModifiedPropertiesWithoutUndo();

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
