using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.U2D;
using PFound.ContentDelivery.Core;
using PFound.ContentDelivery.Editor;
using PFound.ContentDelivery.Transport;
using BuildCompression = UnityEngine.BuildCompression;
using Object = UnityEngine.Object;

namespace PFound.ContentDelivery.Tests
{
    /// <summary>
    /// Real builds of a few small files that need each other: in which bundle each one lies, and that an app gets all of it back
    /// out of the finished bundles. The rules themselves are tested in <see cref="BundlePlannerTests"/>.
    /// </summary>
    public sealed class SharedPackTests
    {
        private const string Folder = "Assets/__pf_cd_shared";

        private string _root;
        private string[] _insideBefore; // what the project had in StreamingAssets, where the build puts Local bundles

        // tree.prefab                  boat.prefab (with knob.prefab in it)          lake.unity, hill.unity
        //   own.mat -> own.png           common.mat -> common.png, Painted.shader      common.mat
        //   common.mat -> ...            icon.png                                      ground.mat
        //   icon.png                     a script
        //   song.wav
        //   a script
        [OneTimeSetUp]
        public void MakeFiles()
        {
            _root = Path.Combine(Application.temporaryCachePath, "pf_cd_shared_" + Guid.NewGuid().ToString("N"));
            _insideBefore = InsideTheApp();
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets", Path.GetFileName(Folder));

            foreach (string name in new[] { "common", "own", "icon" }) MakePicture(name);
            var importer = (TextureImporter)AssetImporter.GetAtPath(Folder + "/icon.png");
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.SaveAndReimport();
            MakeSound("song");
            File.WriteAllText(Folder + "/Painted.shader",
                "Shader \"Hidden/PFoundTests/Painted\" { Properties { _MainTex (\"Picture\", 2D) = \"white\" {} } " +
                "SubShader { Pass { SetTexture [_MainTex] { combine texture } } } }");
            AssetDatabase.ImportAsset(Folder + "/Painted.shader");

            foreach (string name in new[] { "common", "own", "ground" })
                AssetDatabase.CreateAsset(new Material(Load<Shader>("Painted.shader")), $"{Folder}/{name}.mat");
            AssetDatabase.CreateAsset(new SpriteAtlas(), Folder + "/icons.spriteatlas");
            Load<Material>("common.mat").mainTexture = Load<Texture2D>("common.png");
            Load<Material>("own.mat").mainTexture = Load<Texture2D>("own.png");

            MakePrefab("knob", o => o.AddComponent<MeshRenderer>().sharedMaterial = Load<Material>("common.mat"));
            MakePrefab("tree", o =>
            {
                o.AddComponent<MeshRenderer>().sharedMaterials = new[] { Load<Material>("common.mat"), Load<Material>("own.mat") };
                o.AddComponent<AudioSource>().clip = Load<AudioClip>("song.wav");
                o.AddComponent<ContentDeliveryRuntime>(); // any script will do, it does not run here
                Child(o).AddComponent<SpriteRenderer>().sprite = Load<Sprite>("icon.png");
            });
            MakePrefab("boat", o =>
            {
                o.AddComponent<ContentDeliveryRuntime>();
                ((GameObject)PrefabUtility.InstantiatePrefab(Load<GameObject>("knob.prefab"))).transform.SetParent(o.transform);
                Child(o).AddComponent<SpriteRenderer>().sprite = Load<Sprite>("icon.png");
            });
            foreach (string name in new[] { "lake", "hill" })
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
                new GameObject(name).AddComponent<MeshRenderer>().sharedMaterials =
                    new[] { Load<Material>("common.mat"), Load<Material>("ground.mat") };
                EditorSceneManager.SaveScene(scene, $"{Folder}/{name}.unity");
            }
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
            AssetDatabase.SaveAssets();
        }

        [OneTimeTearDown]
        public void Cleanup()
        {
            AssetDatabase.DeleteAsset(Folder);
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
            foreach (string path in InsideTheApp().Except(_insideBefore)) FileUtil.DeleteFileOrDirectory(path);
            AssetDatabase.Refresh();
        }

        private static string[] InsideTheApp() => Directory.GetFileSystemEntries(Application.dataPath, "StreamingAssets*")
            .Concat(Directory.Exists(Application.streamingAssetsPath)
                ? Directory.GetFileSystemEntries(Application.streamingAssetsPath, "*", SearchOption.AllDirectories)
                : Array.Empty<string>()).ToArray();

        // ----- making files -----

        private static T Load<T>(string file) where T : Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>($"{Folder}/{file}");
            Assert.IsTrue(asset, file);
            return asset;
        }

        private static void MakePicture(string name)
        {
            var random = new System.Random(name.Length);
            var picture = new Texture2D(64, 64, TextureFormat.RGBA32, false);
            picture.SetPixels32(Enumerable.Range(0, 64 * 64)
                .Select(_ => new Color32((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256), 255)).ToArray());
            File.WriteAllBytes($"{Folder}/{name}.png", picture.EncodeToPNG());
            Object.DestroyImmediate(picture);
            AssetDatabase.ImportAsset($"{Folder}/{name}.png");
        }

        private static void MakeSound(string name)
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

        private static void MakePrefab(string name, Action<GameObject> fill)
        {
            var made = new GameObject(name);
            fill(made);
            PrefabUtility.SaveAsPrefabAsset(made, $"{Folder}/{name}.prefab");
            Object.DestroyImmediate(made);
        }

        private static GameObject Child(GameObject parent)
        {
            var child = new GameObject("picture");
            child.transform.SetParent(parent.transform);
            return child;
        }

        // A clip that holds on to a file, whatever that is.
        private static void MakeClip(string name, Object held)
        {
            var clip = new AnimationClip { legacy = true };
            clip.SetCurve("", typeof(Transform), "localPosition.x", AnimationCurve.Linear(0, 0, 1, name.Length));
            AnimationUtility.SetAnimationEvents(clip, new[] { new AnimationEvent { functionName = name, objectReferenceParameter = held } });
            AssetDatabase.CreateAsset(clip, $"{Folder}/{name}.anim");
        }

        // ----- building -----

        // A build can unload the groups, so every build gets new ones. The address is the name without the ending.
        private static AssetGroup Group(string name, params string[] files)
        {
            var group = ScriptableObject.CreateInstance<AssetGroup>();
            group.name = group.BundleName = name;
            group.Entries = files.Select(f => new AssetEntry { Asset = Load<Object>(f), Address = Path.GetFileNameWithoutExtension(f) }).ToList();
            return group;
        }

        private static AssetGroup[] Forest_Seaside_Camp()
        {
            var forest = Group("forest", "tree.prefab");
            forest.Distribution = DistributionMode.Local;
            return new[] { forest, Group("seaside", "boat.prefab"), Group("camp", "lake.unity", "hill.unity") };
        }

        private ContentBuildReport Build(BundleCompression compression, params AssetGroup[] groups) => BundleBuildPipeline.Build(
            groups, Path.Combine(_root, "output"), EditorUserBuildSettings.activeBuildTarget, null, compression);

        private static string StopOf(params AssetGroup[] groups) =>
            Assert.Throws<ContentDeliveryException>(() => BundleBuildPipeline.Plan(groups)).Message;

        private static LayoutBundle Bundle(ContentLayout layout, string name) => layout.Bundles.Single(b => b.Name == name);

        // The files of the project in a bundle, by name.
        private static string FilesIn(ContentLayout layout, string bundle) => string.Join(", ", Bundle(layout, bundle).Files
            .Where(f => f.CanBeShared).Select(f => Path.GetFileName(f.Path)).OrderBy(f => f, StringComparer.Ordinal));

        private static string Names(ContentLayout layout) => string.Join(", ", layout.Bundles.Select(b => b.Name));

        // The tests have no reference to the package of the pipeline, so what they need of it is called by its name.
        private static Type Pipeline(string name) =>
            Type.GetType($"UnityEditor.Build.Pipeline.{name}, Unity.ScriptableBuildPipeline.Editor", throwOnError: true);

        private static void EmptyBuildCache() =>
            Pipeline("Utilities.BuildCache").GetMethod("PurgeCache").Invoke(null, new object[] { false });

        // The build as it was before there was a plan: the files of one group straight into Unity's pipeline.
        private string HashOfDirectBuild(BuildCompression compression, string bundle, params string[] files)
        {
            var build = new AssetBundleBuild
            {
                assetBundleName = bundle,
                assetNames = files.Select(f => $"{Folder}/{f}").ToArray(),
                addressableNames = files.Select(Path.GetFileNameWithoutExtension).ToArray(),
            };
            string folder = Path.Combine(_root, "direct");
            var target = EditorUserBuildSettings.activeBuildTarget;
            object parameters = Activator.CreateInstance(
                Pipeline("BundleBuildParameters"), target, BuildPipeline.GetBuildTargetGroup(target), folder);
            parameters.GetType().GetProperty("BundleCompression").SetValue(parameters, compression);
            object content = Activator.CreateInstance(Pipeline("BundleBuildContent"), new object[] { new[] { build } });
            var types = new[]
            {
                Pipeline("Interfaces.IBundleBuildParameters"), Pipeline("Interfaces.IBundleBuildContent"),
                Pipeline("Interfaces.IBundleBuildResults").MakeByRefType(),
            };
            object code = Pipeline("ContentPipeline").GetMethod("BuildAssetBundles", types).Invoke(null, new[] { parameters, content, null });
            Assert.GreaterOrEqual((int)code, 0, code.ToString());
            return new XxHash3ContentHasher().Compute(File.ReadAllBytes(Path.Combine(folder, bundle)));
        }

        // ----- tests -----

        [Test]
        public void CommonFiles_AreWrittenOnce_AndTheOthersStay()
        {
            var layout = Build(BundleCompression.None, Forest_Seaside_Camp()).Layout;

            Assert.AreEqual("camp, forest, seaside, shared", Names(layout));
            Assert.AreEqual("Painted.shader, common.mat, common.png, icon.png", FilesIn(layout, "shared"));
            Assert.AreEqual("own.mat, own.png, song.wav, tree.prefab", FilesIn(layout, "forest"));
            Assert.AreEqual("boat.prefab", FilesIn(layout, "seaside"), "the prefab inside of it is baked in");
            Assert.AreEqual("ground.mat, hill.unity, lake.unity", FilesIn(layout, "camp"), "both scenes need the ground");
            Assert.IsNull(layout.BundleOf(Folder + "/knob.prefab"));
        }

        [Test]
        public void CommonFileWithMoreInIt_BringsThatAlong()
        {
            // The kit is one file with two materials. Both prefabs use the first one. As a common file it is packed whole, and
            // only then the picture of the second one is needed twice: by the kit and by the village.
            AssetDatabase.CreateAsset(new Material(Load<Shader>("Painted.shader")), Folder + "/kit.mat");
            AssetDatabase.AddObjectToAsset(new Material(Load<Material>("own.mat")) { name = "second" }, Folder + "/kit.mat");
            AssetDatabase.SaveAssets();
            foreach (string name in new[] { "tent", "hut" })
                MakePrefab(name, o => o.AddComponent<MeshRenderer>().sharedMaterial = Load<Material>("kit.mat"));

            var layout = Build(BundleCompression.None,
                Group("forest", "tent.prefab"), Group("seaside", "hut.prefab"), Group("village", "own.mat")).Layout;
            Assert.AreEqual("Painted.shader, kit.mat, own.png", FilesIn(layout, "shared"));
            Assert.AreEqual("own.mat", FilesIn(layout, "village"));
        }

        [UnityTest]
        public IEnumerator PrefabsFromTheFinishedBundles_HaveEverything_AndHoldTheSameMaterial() => UniTask.ToCoroutine(async () =>
        {
            // The forest is in the app, so what it shares is there too, and both are light. The seaside comes from the server.
            var report = Build(BundleCompression.Lzma, Forest_Seaside_Camp());
            Assert.AreEqual("camp Lzma, forest None, seaside Lzma, shared None",
                string.Join(", ", report.Bundles.Select(b => $"{b.Name} {b.Compression}")));
            var shared = report.Bundles.Single(b => b.Name == "shared");
            Assert.IsTrue(shared.Local);

            var source = new RemoteBundleAssetSource(
                CatalogJson.Parse(report.CatalogJson), new UnityWebRequestTransport(), Path.Combine(_root, "cache"),
                new Uri(report.PublishDirectory).AbsoluteUri, localBaseUrl: new Uri(report.StreamingAssetsDirectory).AbsoluteUri);
            var tree = await source.LoadAsync<GameObject>("tree");
            var boat = await source.LoadAsync<GameObject>("boat");
            try
            {
                var bark = tree.GetComponent<MeshRenderer>().sharedMaterials[0];
                Assert.AreEqual("common", bark.name);
                Assert.AreEqual("common", bark.mainTexture.name);
                Assert.AreEqual("Hidden/PFoundTests/Painted", bark.shader.name);
                Assert.AreEqual("own", tree.GetComponent<MeshRenderer>().sharedMaterials[1].mainTexture.name);
                Assert.AreEqual("song", tree.GetComponent<AudioSource>().clip.name);
                Assert.IsTrue(tree.GetComponent<ContentDeliveryRuntime>() && boat.GetComponent<ContentDeliveryRuntime>());

                Assert.AreSame(bark, boat.GetComponentInChildren<MeshRenderer>().sharedMaterial, "one material, not a copy for each");
                var icon = tree.GetComponentInChildren<SpriteRenderer>().sprite;
                Assert.AreEqual(64, icon.texture.width);
                Assert.AreSame(icon, boat.GetComponentInChildren<SpriteRenderer>().sprite);
            }
            finally
            {
                source.Release("tree");
                source.Release("boat");
            }

            var inPlace = AssetBundle.LoadFromFile(Path.Combine(report.StreamingAssetsDirectory, shared.Hash));
            Assert.IsTrue(inPlace, "the app opens a Local bundle where it lies, without a copy");
            inPlace.Unload(true);
        });

        [Test]
        public void MediaApart_MovesPicturesAndSounds_AndTheAddressesStay()
        {
            var forest = Group("forest", "tree.prefab", "own.png", "icons.spriteatlas");
            forest.MediaApart = true;
            forest.Pack = "outside";
            var report = Build(BundleCompression.None, forest, Group("seaside", "boat.prefab"));

            Assert.AreEqual("forest, forest_media, seaside, shared", Names(report.Layout));
            Assert.AreEqual("own.mat, tree.prefab", FilesIn(report.Layout, "forest"));
            Assert.AreEqual("icons.spriteatlas, own.png, song.wav", FilesIn(report.Layout, "forest_media"));
            Assert.AreEqual("Painted.shader, common.mat, common.png, icon.png", FilesIn(report.Layout, "shared"), "common pictures are not its own");

            var catalog = CatalogJson.Parse(report.CatalogJson);
            CollectionAssert.AreEquivalent(new[] { "tree in forest", "own in forest_media", "icons in forest_media", "boat in seaside" },
                catalog.AllAssets.Select(a => $"{a.Address} in {a.Bundle}"), "a file without an address has no line");
            CollectionAssert.AreEqual(new[] { "forest", "forest_media" }, catalog.AllPacks.Single(p => p.Name == "outside").Bundles);
        }

        [Test]
        public void Scenes_FindTheirCommonFiles()
        {
            var report = Build(BundleCompression.None, Forest_Seaside_Camp());
            CollectionAssert.AreEqual(new[] { "shared" }, Bundle(report.Layout, "camp").AllNeeds);
            foreach (var scene in Bundle(report.Layout, "camp").Files.Where(f => f.Path.EndsWith(".unity")))
                Assert.Greater(scene.Size, 0, "the objects of a scene count as the scene");

            var camp = AssetBundle.LoadFromFile(Path.Combine(report.PublishDirectory, Bundle(report.Layout, "camp").Hash));
            try { CollectionAssert.AreEquivalent(new[] { "lake", "hill" }, camp.GetAllScenePaths()); }
            finally { camp.Unload(true); }
        }

        [Test]
        public void SameContent_GivesTheSameNames_FromAnEmptyCacheAndInAnyOrder()
        {
            var first = Build(BundleCompression.Lzma, Forest_Seaside_Camp());
            EmptyBuildCache();
            var turned = Forest_Seaside_Camp().Reverse().ToArray();
            turned[0].Entries.Reverse();
            var second = Build(BundleCompression.Lzma, turned);

            CollectionAssert.AreEqual(first.Bundles.Select(b => $"{b.Name} {b.Hash}"), second.Bundles.Select(b => $"{b.Name} {b.Hash}"));
            Assert.AreEqual(first.CatalogVersion, second.CatalogVersion);
            Assert.AreEqual(first.Layout.ToText(), second.Layout.ToText());
        }

        [Test]
        public void NeededBundles_StandInTheSameOrderOnEveryComputer()
        {
            // For a person, and for Unity, "a" comes before "B".
            var report = Build(BundleCompression.None, Group("one", "tree.prefab"), Group("a", "own.mat"), Group("B", "common.mat"));
            CollectionAssert.AreEqual(new[] { "B", "a", "shared" },
                CatalogJson.Parse(report.CatalogJson).AllBundles.Single(b => b.Name == "one").Dependencies);
        }

        [Test]
        public void MovedCommonFile_ChangesNoName()
        {
            var before = Build(BundleCompression.None, Forest_Seaside_Camp());
            string elsewhere = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder(Folder, "elsewhere"));
            string[] moved = { "common.mat", "common.png", "icon.png", "Painted.shader" };
            foreach (string file in moved) Assert.AreEqual("", AssetDatabase.MoveAsset($"{Folder}/{file}", $"{elsewhere}/{file}"));
            try
            {
                var after = Build(BundleCompression.None, Forest_Seaside_Camp());
                Assert.AreEqual("shared", after.Layout.BundleOf(elsewhere + "/common.mat"));
                Assert.AreEqual(before.CatalogJson, after.CatalogJson);
            }
            finally
            {
                foreach (string file in moved) AssetDatabase.MoveAsset($"{elsewhere}/{file}", $"{Folder}/{file}");
                AssetDatabase.DeleteAsset(elsewhere);
            }
        }

        [Test]
        public void OneGroup_IsPackedAsBefore()
        {
            string[] files = { "tree.prefab", "common.png", "boat.prefab" };
            string NewWay(BundleCompression compression, params string[] group) =>
                CatalogJson.Parse(Build(compression, Group("one", group)).CatalogJson).AllBundles.Single().UncompressedHash;

            Assert.AreEqual(HashOfDirectBuild(BuildCompression.LZ4, "one", files), NewWay(BundleCompression.None, files));
            Assert.AreEqual(HashOfDirectBuild(BuildCompression.Uncompressed, "one", files), NewWay(BundleCompression.Lzma, files));
            Assert.AreEqual(HashOfDirectBuild(BuildCompression.LZ4, "one", "lake.unity"), NewWay(BundleCompression.None, "lake.unity"));
        }

        [Test]
        public void SettingsOfThePipeline_StayAsTheyWere()
        {
            const string file = "ProjectSettings/ScriptableBuildPipeline.json";
            string Settings() => File.Exists(file) ? File.ReadAllText(file) : "no file";
            string before = Settings();
            Build(BundleCompression.None, Group("village", "own.mat"));
            Assert.AreEqual(before, Settings(), "a build switches one of them for itself, and nobody wants that in the next commit");
        }

        [Test]
        public void List_IsTheSameAsTextAndAsData()
        {
            var report = Build(BundleCompression.None, Forest_Seaside_Camp());
            string platform = ContentPlatform.EditorPlatformFolder(EditorUserBuildSettings.activeBuildTarget);
            Assert.AreEqual(Path.Combine(_root, "output", $"content-{platform}.txt"), report.LayoutTextFile);
            string text = File.ReadAllText(report.LayoutTextFile);
            Assert.AreEqual(report.Layout.ToText(), text);

            Assert.IsFalse(report.Layout.Needs("forest", "seaside"));
            Assert.IsTrue(report.Layout.Needs("forest", "shared"));
            Assert.AreEqual("shared", report.Layout.BundleOf(Folder + "/common.png"));

            var catalog = CatalogJson.Parse(report.CatalogJson);
            foreach (var entry in report.Bundles)
            {
                var bundle = Bundle(report.Layout, entry.Name);
                CollectionAssert.AreEqual(catalog.AllBundles.Single(b => b.Name == entry.Name).Dependencies, bundle.AllNeeds,
                    "what Unity has found while packing");
                Assert.AreEqual((entry.Hash, entry.StoredSize, entry.Local), (bundle.Hash, bundle.StoredSize, bundle.Local));
                StringAssert.Contains($"\n{entry.Name}: {(entry.Local ? "Local" : "Remote")}, ", text);
                StringAssert.Contains($"file {entry.Hash}\n", text);
                CollectionAssert.IsOrdered(bundle.Files.Select(f => -f.Size).ToArray(), "largest first");
            }
            StringAssert.Contains($"  needs shared: {Folder}/boat.prefab needs {Folder}/common.mat\n", text);
            StringAssert.Contains($"KB  {Folder}/tree.prefab = 'tree'\n", text);
            StringAssert.Contains($"KB  {Folder}/common.mat, needed by camp, forest, seaside\n", text);

            // Both prefabs have the script, and show a sprite with the material that Unity brings along.
            string script = AssetDatabase.GetAssetPath(
                MonoScript.FromMonoBehaviour(Load<GameObject>("tree.prefab").GetComponent<ContentDeliveryRuntime>()));
            foreach (string copy in new[] { script, "Material 'Sprites-Default' of Unity" })
            {
                CollectionAssert.AreEqual(new[] { "forest", "seaside" }, report.Layout.Copies.Single(c => c.Name == copy).Bundles);
                StringAssert.Contains($"KB  {copy} in forest, seaside\n", text);
                Assert.IsNull(report.Layout.BundleOf(copy), "in two bundles, so in none of them");
            }
        }

        [Test]
        public void PlanAlone_SaysTheSameAsTheBuild()
        {
            // Everything but the sizes, and what is ordered by them.
            string Say(ContentLayout layout) =>
                string.Join("\n", layout.Bundles.Select(b =>
                    $"{b.Name} of {b.Group}, Local {b.Local}, needs {string.Join(", ", b.AllNeeds)}\n" +
                    string.Join("\n", b.Needs.Select(n => $"  {n.Bundle}: {n.FromFile} {n.ToFile}")) + "\n" +
                    string.Join("\n", b.Files.OrderBy(f => f.Path, StringComparer.Ordinal)
                        .Select(f => $"  {f.Path} '{f.Address}' {f.CanBeShared} {string.Join(", ", f.NeededBy)}")))) + "\n" +
                string.Join("\n", layout.Copies.OrderBy(c => c.Name, StringComparer.Ordinal).Select(c => $"{c.Name} in {string.Join(", ", c.Bundles)}"));

            AssetGroup[] Groups()
            {
                var groups = Forest_Seaside_Camp();
                groups[0].MediaApart = true;
                return groups;
            }

            var plan = BundleBuildPipeline.Plan(Groups());
            Assert.AreEqual(Say(plan), Say(Build(BundleCompression.None, Groups()).Layout));
            StringAssert.StartsWith("Bundles: 5. This is only a plan", plan.ToText());
        }

        [UnityTest]
        public IEnumerator ShaderOfAPackage_IsSharedToo() => UniTask.ToCoroutine(async () =>
        {
            // Unity.Collections brings this package along, and the module needs that one. So every project has the shader.
            const string path = "Packages/com.unity.test-framework.performance/Editor/TestReportGraph/TestReportShader.shader";
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assert.IsTrue(shader, path);
            string shaderName = shader.name;
            foreach (string name in new[] { "flag1", "flag2" }) AssetDatabase.CreateAsset(new Material(shader), $"{Folder}/{name}.mat");

            var report = Build(BundleCompression.None, Group("one", "flag1.mat"), Group("two", "flag2.mat"));
            Assert.AreEqual("shared", report.Layout.BundleOf(path));

            var source = new RemoteBundleAssetSource(CatalogJson.Parse(report.CatalogJson), new UnityWebRequestTransport(),
                Path.Combine(_root, "cache"), new Uri(report.PublishDirectory).AbsoluteUri);
            var flag = await source.LoadAsync<Material>("flag1");
            try { Assert.AreEqual(shaderName, flag.shader.name); }
            finally { source.Release("flag1"); }
        });

        [Test]
        public void MistakesOfTheGroups_StopTheBuild_AndStandInTheInspector()
        {
            var forest = Group("forest", "tree.prefab", "own.mat");
            forest.Entries[1].Address = "";
            forest.Entries.Add(new AssetEntry { Address = "gone" });
            string[] expected =
            {
                $"Group 'forest': {Folder}/own.mat has no address. Write one beside it, or delete the entry.",
                "Group 'forest': entry 3 ('gone') has no file. Choose one, or delete the entry.",
            };
            CollectionAssert.AreEqual(expected, forest.Validate().Select(i => i.Message));
            string message = StopOf(forest);
            foreach (string line in expected) StringAssert.Contains(line, message);
            Assert.Throws<ContentDeliveryException>(() => Build(BundleCompression.None, forest));

            // Two groups that are right alone and wrong together: only the manifest and the build can see it.
            AssetGroup[] Both()
            {
                var both = new[] { Group("forest", "tree.prefab"), Group("seaside", "boat.prefab") };
                both[1].Entries[0].Address = "tree";
                both[0].CollectsShared = both[1].CollectsShared = true;
                return both;
            }
            string doubleAddress = $"The address 'tree' is used more than once: {Folder}/tree.prefab in Group 'forest', {Folder}/boat.prefab in Group 'seaside'.";
            StringAssert.Contains(doubleAddress, StopOf(Both()));
            StringAssert.Contains("Group 'forest' and Group 'seaside' all collect the common files.", StopOf(Both()));

            var manifest = ScriptableObject.CreateInstance<ContentBuildManifest>();
            manifest.Sets.Add(new ContentSet { Id = "all", Groups = Both().ToList() });
            Assert.IsEmpty(manifest.Sets[0].Groups.SelectMany(g => g.Validate()));
            StringAssert.Contains(doubleAddress, string.Join("\n", manifest.Validate().Select(i => i.Message)));
            Object.DestroyImmediate(manifest);
        }

        [Test]
        public void GroupWithoutEntries_MakesNoBundle()
        {
            var empty = Group("empty");
            Assert.AreEqual("No entries — this group makes no bundle.", empty.Validate().Single().Message);
            var report = Build(BundleCompression.None, empty);
            Assert.AreEqual(0, report.BundleCount);
            StringAssert.StartsWith("Bundles: 0", File.ReadAllText(report.LayoutTextFile));

            var collects = Group("collects");
            collects.CollectsShared = true;
            Assert.IsEmpty(collects.Validate(), "it is there for the files of the others");
        }

        [Test]
        public void SceneThatIsNotSaved_IsNamedAsTheReason()
        {
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.NewScene(NewSceneSetup.EmptyScene));
            try { StringAssert.Contains("changes that are not saved", StopOf(Group("forest", "tree.prefab"))); }
            finally { EditorSceneManager.NewScene(NewSceneSetup.EmptyScene); }
        }

        [Test]
        public void GroupThatIsGone_StopsTheBuild()
        {
            var gone = Group("forest", "tree.prefab");
            Object.DestroyImmediate(gone);
            StringAssert.Contains("does not exist any more", StopOf(Group("seaside", "boat.prefab"), gone));
        }

        [Test]
        public void Circle_StopsTheBuild_AndInOneGroupItIsNone()
        {
            MakePrefab("ship", o => { });
            MakeClip("sail", Load<GameObject>("ship.prefab"));
            MakePrefab("ship", o => o.AddComponent<Animation>().clip = Load<AnimationClip>("sail.anim"));

            string message = StopOf(Group("forest", "ship.prefab"), Group("seaside", "sail.anim"));
            StringAssert.Contains($"'forest' needs 'seaside': {Folder}/ship.prefab needs {Folder}/sail.anim", message);
            StringAssert.Contains($"'seaside' needs 'forest': {Folder}/sail.anim needs {Folder}/ship.prefab", message);

            Assert.AreEqual("sail.anim, ship.prefab", FilesIn(BundleBuildPipeline.Plan(new[] { Group("one", "ship.prefab", "sail.anim") }), "one"));
        }
    }
}
