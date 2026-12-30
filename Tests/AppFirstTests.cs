using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using PFound.ContentDelivery.Core;

namespace PFound.ContentDelivery.Tests
{
    /// <summary>
    /// The way of real bundles: from the build into the app and onto the server, and from there to whoever loads them. An app
    /// looks inside of itself first, then among its downloads, then on the server.
    /// </summary>
    public sealed class AppFirstTests : SmallContent
    {
        [OneTimeSetUp]
        public void MakeFiles()
        {
            MakeShader("Painted");
            foreach (string name in new[] { "bark", "sail" })
            {
                MakePicture(name);
                MakeMaterial(name, Load<Shader>("Painted.shader"), Load<Texture2D>(name + ".png"));
            }
            MakePrefab("tree", "bark");
            MakePrefab("boat", "sail");
        }

        private static string[] NamesIn(string folder) =>
            Directory.GetFileSystemEntries(folder, "*", SearchOption.AllDirectories).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();

        private static string PictureOf(GameObject prefab) => prefab.GetComponent<MeshRenderer>().sharedMaterial.mainTexture.name;

        [Test]
        public void ABuild_WritesNothingIntoTheProject_AndSaysHowLargeAndHowGenuineItIs()
        {
            string[] InTheProject() => Directory.Exists(Application.streamingAssetsPath) ? NamesIn(Application.streamingAssetsPath) : Array.Empty<string>();
            string[] before = InTheProject();
            var report = Build(BundleCompression.Lzma, LocalGroup("forest", "tree.prefab"), Group("seaside", "boat.prefab"));
            CollectionAssert.AreEqual(before, InTheProject(), "what lies there ships, and only the package belongs there");

            var catalog = CatalogJson.Parse(report.CatalogJson);
            var local = catalog.AllBundles.Where(b => b.Local).ToList();
            CollectionAssert.AreEquivalent(local.Select(b => b.Hash + ".bundle"), NamesIn(report.AppDirectory));
            CollectionAssert.AreEquivalent(catalog.AllBundles.Except(local).Select(b => b.Hash), NamesIn(report.PublishDirectory));

            foreach (var bundle in catalog.AllBundles)
            {
                string file = bundle.Local ? Path.Combine(report.AppDirectory, bundle.Hash + ".bundle") : Path.Combine(report.PublishDirectory, bundle.Hash);
                Assert.AreEqual(new FileInfo(file).Length, bundle.SizeBytes, bundle.Name);
            }
            Assert.AreEqual(Catalog.ComputeContentHash(catalog.AllBundles.Select(b => b.Hash), new XxHash3ContentHasher()), catalog.ContentHash, "what the app compares");
        }

        [UnityTest]
        public IEnumerator WhatTheAppHasInside_IsOpenedThere_AndNothingIsWritten() => UniTask.ToCoroutine(async () =>
        {
            var report = Build(BundleCompression.Lzma, LocalGroup("forest", "tree.prefab"), LocalGroup("seaside", "boat.prefab"));
            var app = Installed(report);
            foreach (var bundle in app.Catalog.AllBundles) bundle.SizeBytes += 1000; // to see who is asked for the size
            string downloads = Path.Combine(Root, "downloads_of_nobody");
            var source = App(report, app, server: Path.Combine(Root, "no_server"), cache: downloads);

            var preload = await source.PreloadAsync(AssetPhase.Deferred);
            Assert.AreEqual(0, preload.Succeeded + preload.Failed, "there is nothing to load before");
            Assert.AreEqual("bark", PictureOf(await source.LoadAsync<GameObject>("tree")));
            Assert.AreEqual("sail", PictureOf(await source.LoadAsync<GameObject>("boat")));

            var open = source.SnapshotBundleRows();
            Assert.AreEqual("forest, seaside, shared_local", string.Join(", ", open.Select(row => row.Name).OrderBy(name => name)));
            foreach (var row in open)
                Assert.AreEqual(new FileInfo(Path.Combine(app.Folder, row.Hash + ".bundle")).Length + 1000, row.SizeOnDisk,
                    "the catalog says it, in the package of an Android app .NET finds no file");
            foreach (string address in new[] { "tree", "boat" }) source.Release(address);
            Assert.IsFalse(Directory.Exists(downloads), "not even a folder");
        });

        [UnityTest]
        public IEnumerator ADamagedApp_SaysSo_AndNothingInItIsDeleted([Values] bool isThere) => UniTask.ToCoroutine(async () =>
        {
            var report = Build(BundleCompression.None, LocalGroup("forest", "tree.prefab"));
            var app = Installed(report);
            string file = Directory.GetFiles(app.Folder).Single(), downloads = Path.Combine(Root, "downloads_of_a_damaged_app");
            if (isThere) File.WriteAllText(file, "this is no bundle"); else File.Delete(file);
            var source = App(report, app, cache: downloads);

            LogAssert.Expect(LogType.Error, new Regex("Failed to read data for the AssetBundle '" + Path.GetFileName(file))); // Unity itself
            try
            {
                await source.LoadAsync<GameObject>("tree");
                Assert.Fail("it did not fail");
            }
            catch (ContentDeliveryException error)
            {
                StringAssert.Contains($"'forest' at '{file}'", error.Message);
                StringAssert.Contains("The app itself is damaged", error.Message);
                Assert.IsFalse(error.Retryable, "the next request finds the same file");
            }
            Assert.AreEqual(isThere, File.Exists(file), "it stays");
            Assert.IsFalse(Directory.Exists(downloads), "and nothing is written");
            await UniTask.Yield(); // the line in the log comes a moment later
        });

        [Test]
        public void TheSynchronousService_LooksInTheSamePlaces()
        {
            var report = Build(BundleCompression.None, LocalGroup("forest", "tree.prefab"), Group("seaside", "boat.prefab"));
            var app = Installed(report);
            string downloads = Path.Combine(Root, "downloads_of_the_service");
            var service = ContentCatalogService.Initialize(
                "small", app.Catalog, new ContentServiceOptions { PlatformFolder = app.Folder, CacheDirectory = downloads });
            Assert.AreEqual("bark", PictureOf(service.LoadAsset<GameObject>("tree")));
            service.Unload("tree");

            var seaside = report.Bundles.Single(b => b.Name == "seaside");
            Directory.CreateDirectory(downloads);
            File.Copy(Path.Combine(report.PublishDirectory, seaside.Hash), Path.Combine(downloads, seaside.Hash));
            Assert.AreEqual("sail", PictureOf(service.LoadAsset<GameObject>("boat")));
            service.Unload("boat");
        }
    }
}
