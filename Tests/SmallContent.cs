using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using PFound.ContentDelivery.Core;
using PFound.ContentDelivery.Editor;
using PFound.ContentDelivery.Transport;
using static PFound.ContentDelivery.Tests.TestTools;
using Object = UnityEngine.Object;

namespace PFound.ContentDelivery.Tests
{
    /// <summary>
    /// For tests with real builds: makes small files, builds them, opens the finished bundles as an app does, and takes
    /// everything away in the end.
    /// </summary>
    public abstract class SmallContent
    {
        protected const string Folder = "Assets/__pf_cd_small";

        /// <summary>A folder outside of the project, for what is built and for what an app stores.</summary>
        protected string Root { get; private set; }

        [OneTimeSetUp]
        public void MakeFolder()
        {
            Root = NewPlace("small");
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets", Path.GetFileName(Folder));
        }

        [OneTimeTearDown]
        public void Cleanup()
        {
            bool isGone = AssetDatabase.DeleteAsset(Folder);
            if (Directory.Exists(Root)) Directory.Delete(Root, true);
            AssetDatabase.Refresh();
            Assert.IsTrue(isGone, Folder);
        }

        // The last of all ends of a test, also after those of the classes above: one that closes what it has started still needs it.
        [UnityTearDown]
        public IEnumerator ForgetWhatWasStarted()
        {
            ForgetTheApp();
            yield break;
        }

        // ----- making files -----

        protected static T Load<T>(string file) where T : Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>($"{Folder}/{file}");
            Assert.IsTrue(asset, file);
            return asset;
        }

        protected static void MakePicture(string name)
        {
            var random = new System.Random(name.Length);
            MakePicture(name, 64, () => new Color32((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256), 255));
        }

        protected static void MakePicture(string name, int size, Func<Color32> pixel)
        {
            var picture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            picture.SetPixels32(Enumerable.Range(0, size * size).Select(_ => pixel()).ToArray());
            File.WriteAllBytes($"{Folder}/{name}.png", picture.EncodeToPNG());
            Object.DestroyImmediate(picture);
            AssetDatabase.ImportAsset($"{Folder}/{name}.png");
        }

        protected static void MakeSprite(string name)
        {
            MakePicture(name);
            TurnIntoSprite(name);
        }

        protected static void TurnIntoSprite(string name, bool hasReadablePixels = false)
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath($"{Folder}/{name}.png");
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.isReadable = hasReadablePixels;
            if (hasReadablePixels) importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
        }

        protected static void MakeSound(string name)
        {
            const int rate = 8000;
            using (var file = new BinaryWriter(File.Create($"{Folder}/{name}.wav")))
            {
                file.Write(Encoding.ASCII.GetBytes("RIFF"));
                file.Write(36 + rate * 2);
                file.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                file.Write(16);
                file.Write((short)1); // PCM
                file.Write((short)1); // one channel
                file.Write(rate);
                file.Write(rate * 2);
                file.Write((short)2);
                file.Write((short)16);
                file.Write(Encoding.ASCII.GetBytes("data"));
                file.Write(rate * 2);
                for (int i = 0; i < rate; i++) file.Write((short)(8000 * Math.Sin(i * 0.3)));
            }
            AssetDatabase.ImportAsset($"{Folder}/{name}.wav");
        }

        protected static void MakeShader(string name)
        {
            File.WriteAllText($"{Folder}/{name}.shader",
                $"Shader \"Hidden/PFoundTests/{name}\" {{ Properties {{ _MainTex (\"Picture\", 2D) = \"white\" {{}} }} " +
                "SubShader { Pass { SetTexture [_MainTex] { combine texture } } } }");
            AssetDatabase.ImportAsset($"{Folder}/{name}.shader");
        }

        protected static void MakeMaterial(string name, Shader shader, Texture picture = null) =>
            AssetDatabase.CreateAsset(new Material(shader) { mainTexture = picture }, $"{Folder}/{name}.mat");

        // Materials with one shader, and each with a picture of its own.
        protected static void MakePainted(params string[] names)
        {
            MakeShader("Painted");
            foreach (string name in names)
            {
                MakePicture(name);
                MakeMaterial(name, Load<Shader>("Painted.shader"), Load<Texture2D>(name + ".png"));
            }
        }

        protected static void Repaint(int scale, params string[] materials)
        {
            foreach (string name in materials) Load<Material>(name + ".mat").mainTextureScale = new Vector2(scale, scale);
            AssetDatabase.SaveAssets();
        }

        protected static string ScriptOf(string prefab) =>
            AssetDatabase.GetAssetPath(MonoScript.FromMonoBehaviour(Load<GameObject>(prefab).GetComponent<ContentDeliveryRuntime>()));

        protected static void MakePrefab(string name, Action<GameObject> fill)
        {
            var made = new GameObject(name);
            fill(made);
            PrefabUtility.SaveAsPrefabAsset(made, $"{Folder}/{name}.prefab");
            Object.DestroyImmediate(made);
        }

        protected static void MakePrefab(string name, params string[] materials) =>
            MakePrefab(name, o => o.AddComponent<MeshRenderer>().sharedMaterials = materials.Select(m => Load<Material>(m + ".mat")).ToArray());

        protected static GameObject Child(GameObject parent)
        {
            var child = new GameObject("picture");
            child.transform.SetParent(parent.transform);
            return child;
        }

        // A clip that holds on to a file, whatever that is.
        protected static AnimationClip MakeClip(string name, Object held)
        {
            var clip = new AnimationClip { legacy = true };
            clip.SetCurve("", typeof(Transform), "localPosition.x", AnimationCurve.Linear(0, 0, 1, name.Length));
            AnimationUtility.SetAnimationEvents(clip, new[] { new AnimationEvent { functionName = name, objectReferenceParameter = held } });
            AssetDatabase.CreateAsset(clip, $"{Folder}/{name}.anim");
            return clip;
        }

        // ----- building -----

        // A build can unload the groups, so every build gets new ones. The address is the name without the ending.
        protected static AssetGroup Group(string name, params string[] files)
        {
            var group = ScriptableObject.CreateInstance<AssetGroup>();
            group.name = group.BundleName = name;
            group.Entries = files.Select(f => new AssetEntry { Asset = Load<Object>(f), Address = Path.GetFileNameWithoutExtension(f) }).ToList();
            return group;
        }

        protected static AssetGroup LocalGroup(string name, params string[] files)
        {
            var group = Group(name, files);
            group.Distribution = DistributionMode.Local;
            return group;
        }

        /// <summary>A whole app build works in the project itself, where a game has its own content. Until the end of the test that is away.</summary>
        internal static PutAside PutContentOfTheGameAside() => new PutAside("Assets/StreamingAssets", "ContentBuild");

        /// <summary>For a whole app build.</summary>
        protected static CatalogEditorConfig MakeConfig(string name, bool isOffline)
        {
            var config = ScriptableObject.CreateInstance<CatalogEditorConfig>();
            config.OfflineBuild = isOffline;
            config.BuildPlatform = (ContentBuildTarget)EditorUserBuildSettings.activeBuildTarget;
            AssetDatabase.CreateAsset(config, $"{Folder}/{name}.asset");
            config.hideFlags = HideFlags.DontUnloadUnusedAsset; // only the test holds it, and a build unloads such an asset
            return config;
        }

        protected ContentBuildReport Build(BundleCompression compression, params AssetGroup[] groups) => BundleBuildPipeline.Build(
            groups, Path.Combine(Root, "output"), EditorUserBuildSettings.activeBuildTarget, null, compression);

        protected static string StopOf(params AssetGroup[] groups) =>
            Assert.Throws<ContentDeliveryException>(() => BundleBuildPipeline.Plan(groups)).Message;

        protected static LayoutBundle Bundle(ContentLayout layout, string name) => layout.Bundles.Single(b => b.Name == name);

        // The files of the project in a bundle, by name.
        protected static string FilesIn(ContentLayout layout, string bundle) => string.Join(", ", Bundle(layout, bundle).Files
            .Where(f => f.CanBeShared).Select(f => Path.GetFileName(f.Path)).OrderBy(f => f, StringComparer.Ordinal));

        protected static string Names(ContentLayout layout) => string.Join(", ", layout.Bundles.Select(b => b.Name));

        // ----- opening -----

        protected string FreshCache() => Path.Combine(Root, "cache", Guid.NewGuid().ToString("N"));

        // The pictures of its materials, and how often each is repeated.
        protected static string PaintOf(GameObject prefab) => string.Join(" ",
            prefab.GetComponent<MeshRenderer>().sharedMaterials.Select(m => $"{m.mainTexture.name}*{m.mainTextureScale.x}"));

        /// <summary>
        /// An app that starts and knows the catalog of this build. What it has inside is from the build that it was installed
        /// with, and a folder is the server; without a value both are from this build. Without a cache it starts for the first
        /// time.
        /// </summary>
        protected RemoteBundleAssetSource App(
            ContentBuildReport report, (Catalog Catalog, string Folder)? installed = null, string server = null, string cache = null)
        {
            var (inside, folder) = installed ?? (CatalogJson.Parse(report.CatalogJson), report.AppDirectory);
            var places = new BundlePlaces(inside, folder, cache ?? FreshCache());
            return new RemoteBundleAssetSource(
                CatalogJson.Parse(report.CatalogJson), new UnityWebRequestTransport(), places, new Uri(server ?? report.PublishDirectory).AbsoluteUri);
        }

        /// <summary>What an app of this build has inside, kept while the next build writes its own.</summary>
        protected (Catalog Catalog, string Folder) Installed(ContentBuildReport report)
        {
            string app = Path.Combine(Root, "app", Guid.NewGuid().ToString("N"));
            CopyFiles(report.AppDirectory, app);
            return (CatalogJson.Parse(report.CatalogJson), app);
        }

        protected static void CopyFiles(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                string copy = Path.Combine(to, Path.GetRelativePath(from, file));
                Directory.CreateDirectory(Path.GetDirectoryName(copy));
                File.Copy(file, copy, overwrite: true);
            }
        }

        /// <summary>The file of a bundle among those for the server.</summary>
        protected static string FileOnServer(string server, Catalog catalog, string bundle) =>
            Path.Combine(server, AssetBundleLayout.NameOnServer(catalog.AllBundles.Single(b => b.Name == bundle)));
    }

    /// <summary>Takes folders of the project away while a test builds into their place, and puts them back as they were.</summary>
    internal sealed class PutAside : IDisposable
    {
        private readonly string[] _paths;

        public PutAside(params string[] folders)
        {
            _paths = folders.Concat(folders.Select(f => f + ".meta")).ToArray();
            PutBack(_paths.Where(path => IsThere(Aside(path)))); // a run before was cut off, and this is what it had put aside
            foreach (string path in _paths)
                if (IsThere(path)) FileUtil.MoveFileOrDirectory(path, Aside(path));
        }

        public void Dispose() => PutBack(_paths);

        // One that is stuck does not keep the others away: they are the content of the game.
        private static void PutBack(IEnumerable<string> paths) =>
            CollectionAssert.IsEmpty(paths.Where(path => !TryPutBack(path)).ToArray(), "not as they were");

        private static bool TryPutBack(string path)
        {
            if (IsThere(path) && !FileUtil.DeleteFileOrDirectory(path)) return false;
            if (IsThere(Aside(path))) FileUtil.MoveFileOrDirectory(Aside(path), path);
            return !IsThere(Aside(path));
        }

        private static string Aside(string path) => path + "_aside~"; // Unity imports nothing with this ending

        private static bool IsThere(string path) => File.Exists(path) || Directory.Exists(path);
    }
}
