using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace PFound.ContentDelivery.Tests
{
    /// <summary>
    /// The folder for downloads. That it is not in the backup of an Android device or of an iPad can only be seen on one.
    /// </summary>
    public sealed class DownloadsFolderTests
    {
        private string _root;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Application.temporaryCachePath, "pf_cd_downloads_" + Guid.NewGuid().ToString("N"));
            foreach (string file in new[]
            {
                "AssetBundles/Android/a1", "AssetBundles/iOS/b2", "PFoundContent/cache/c3", // of earlier versions
                "PFoundContent/Android/d4", "save.json", "Pictures/AssetBundles/e5",
            })
            {
                string path = Path.Combine(_root, file);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, "content");
            }
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_root, true);

        private string[] Files() => Directory.GetFiles(_root, "*", SearchOption.AllDirectories)
            .Select(path => path.Substring(_root.Length + 1).Replace('\\', '/')).OrderBy(path => path, StringComparer.Ordinal).ToArray();

        // Here it is the real folder of the project. It is left as a start of the app leaves it.
        [Test]
        public void ThereIsOne_ForEveryoneWhoNamesNoOther()
        {
            string content = Path.Combine(Application.persistentDataPath, "PFoundContent"), earlier = Path.Combine(content, "cache");
            bool wasThere = Directory.Exists(content);
            Directory.CreateDirectory(earlier);
            Assert.AreEqual(Path.Combine(content, "Android"), ContentPlatform.DownloadsFolder("Android"));
            Assert.AreEqual(Path.Combine(content, ContentPlatform.ActivePlatformFolder()), ContentPlatform.DownloadsFolder());
            Assert.IsFalse(Directory.Exists(earlier), "whoever asks for it takes the one of earlier versions away");
            if (!wasThere) Directory.Delete(content);

            Assert.AreEqual(Path.Combine(content, "Android"),
                RemoteCatalogResolver.Normalize(new ContentServiceOptions { PlatformFolder = "Android" }).CacheDirectory);
        }

        [Test]
        public void DownloadsOfEarlierVersions_AreDeleted_AndNothingElse()
        {
            // Somebody can have put files of his own there, a server for a test. Then he finds in the log who has taken them.
            foreach (string folder in new[] { Path.Combine(_root, "AssetBundles"), Path.Combine(_root, "PFoundContent", "cache") })
                LogAssert.Expect(LogType.Log, new Regex("Deleted '" + Regex.Escape(folder) + "'"));

            for (int start = 1; start <= 2; start++) // the second one finds nothing
            {
                ContentPlatform.DeleteDownloadsOfEarlierVersions(_root);
                CollectionAssert.AreEqual(new[] { "PFoundContent/Android/d4", "Pictures/AssetBundles/e5", "save.json" }, Files());
                Assert.IsFalse(Directory.Exists(Path.Combine(_root, "AssetBundles")));
            }
        }

        [Test]
        public void WhatCannotBeDeleted_IsAWarning_AndTheRestIsDeleted()
        {
            string locked = Path.Combine(_root, "AssetBundles", "iOS");
            File.SetAttributes(locked, FileAttributes.ReadOnly); // takes the right to delete in it
            try
            {
                LogAssert.Expect(LogType.Warning, new Regex("stay in '" + Regex.Escape(Path.Combine(_root, "AssetBundles"))));
                ContentPlatform.DeleteDownloadsOfEarlierVersions(_root);
                CollectionAssert.Contains(Files(), "AssetBundles/iOS/b2");
                CollectionAssert.DoesNotContain(Files(), "PFoundContent/cache/c3");
            }
            finally { File.SetAttributes(locked, FileAttributes.Normal); }
        }
    }
}
