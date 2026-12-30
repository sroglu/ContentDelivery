using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using PFound.ContentDelivery.Core;
using PFound.ContentDelivery.Editor;
using Object = UnityEngine.Object;

namespace PFound.ContentDelivery.Tests
{
    /// <summary>
    /// The content is changed while the app runs. Two builds with the same bundles and addresses: in the first one every
    /// picture is red, in the second one blue. So the bundle with the pictures has other bytes, and the one with the prefabs
    /// has the same ones.
    /// </summary>
    public sealed class ContentChangeTests : SmallContent
    {
        private static readonly string[] Pictures = { "hero", "sun", "moon", "star", "cloud" };

        private sealed class Content
        {
            public ContentBuildReport Report;
            public string Server; // the folder with its files

            public string FileOf(string bundle) => Path.Combine(Server, Report.Bundles.Single(b => b.Name == bundle).Hash);
        }

        private Content _red, _blue;

        [OneTimeSetUp]
        public void BuildBoth()
        {
            _red = Make(Color.red);
            _blue = Make(Color.blue);
            Assert.AreNotEqual(Path.GetFileName(_red.FileOf("core")), Path.GetFileName(_blue.FileOf("core")), "other pictures");
            Assert.AreEqual(Path.GetFileName(_red.FileOf("yard")), Path.GetFileName(_blue.FileOf("yard")), "the same prefabs");
        }

        private Content Make(Color color)
        {
            foreach (string name in Pictures) Paint(name, color);
            MakePrefab("hut", hut => hut.AddComponent<SpriteRenderer>().sprite = Load<Sprite>("hero.png"));

            var report = Build(BundleCompression.None, Group("core", Pictures.Select(p => p + ".png").ToArray()), Group("yard", "hut.prefab"));
            string server = Path.Combine(Root, "server_" + ColorUtility.ToHtmlStringRGB(color));
            FileUtil.CopyFileOrDirectory(report.PublishDirectory, server); // the next build writes its own files there
            return new Content { Report = report, Server = server };
        }

        private static void Paint(string name, Color color)
        {
            string path = $"{Folder}/{name}.png";
            var picture = new Texture2D(16, 16);
            picture.SetPixels(Enumerable.Repeat(color, 16 * 16).ToArray());
            File.WriteAllBytes(path, picture.EncodeToPNG());
            Object.DestroyImmediate(picture);
            AssetDatabase.ImportAsset(path);

            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.isReadable = true;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
        }

        // The reason why the bundles of a content have to be closed before the next one opens its own.
        [Test]
        public void UnityOpensNoSecondBundleOfTheSameName_NotEvenOneWithOtherBytes()
        {
            var first = AssetBundle.LoadFromFile(_red.FileOf("core"));
            LogAssert.Expect(LogType.Error, new Regex("another AssetBundle with the same files is already loaded"));
            Assert.IsNull(AssetBundle.LoadFromFile(_blue.FileOf("core")));

            first.Unload(false);
            var second = AssetBundle.LoadFromFile(_blue.FileOf("core"));
            Assert.IsNotNull(second, "it opens as soon as the other one is closed");
            second.Unload(true);
        }
    }
}
