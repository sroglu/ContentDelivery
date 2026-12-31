using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build.Content;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.U2D;
using PFound.ContentDelivery.Core;
using PFound.ContentDelivery.Editor;
using BuildCompression = UnityEngine.BuildCompression;
using Object = UnityEngine.Object;

namespace PFound.ContentDelivery.Tests
{
    /// <summary>
    /// Real builds of a few small files that need each other: in which bundle each one lies, and that an app gets all of it back
    /// out of the finished bundles. The rules themselves are tested in <see cref="BundlePlannerTests"/>.
    /// </summary>
    public sealed class SharedPackTests : SmallContent
    {
        // tree.prefab                  boat.prefab (with knob.prefab in it)          lake.unity, hill.unity
        //   own.mat -> own.png           common.mat -> common.png, Painted.shader      common.mat
        //   common.mat -> ...            icon.png                                      ground.mat
        //   icon.png                     a script
        //   song.wav
        //   a script
        [OneTimeSetUp]
        public void MakeFiles()
        {
            MakePainted("common", "own");
            MakeSprite("icon");
            MakeSound("song");
            MakeMaterial("ground", Load<Shader>("Painted.shader"));
            AssetDatabase.CreateAsset(new SpriteAtlas(), Folder + "/icons.spriteatlas");

            MakePrefab("knob", "common");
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

        private static AssetGroup[] Forest_Seaside_Camp() => new[]
        {
            LocalGroup("forest", "tree.prefab"), Group("seaside", "boat.prefab"), Group("camp", "lake.unity", "hill.unity"),
        };

        // The tests have no reference to the package of the pipeline, so what they need of it is called by its name.
        private static Type Pipeline(string name) =>
            Type.GetType($"UnityEditor.Build.Pipeline.{name}, Unity.ScriptableBuildPipeline.Editor", throwOnError: true);

        // The cache of the project stays as it is: in a game it is large, and the next build would take long without it. Unity
        // works on the cache in the background after a build, so this waits for that before the folder is moved.
        private static T WithEmptyBuildCache<T>(Func<T> build)
        {
            var wait = Type.GetType("ThreadingManager, Unity.ScriptableBuildPipeline.Editor", throwOnError: true)
                .GetMethod("WaitForOutstandingTasks", BindingFlags.Static | BindingFlags.NonPublic);
            wait.Invoke(null, null);
            using (new PutAside("Library/BuildCache"))
            {
                Pipeline("Utilities.BuildCache").GetMethod("PurgeCache").Invoke(null, new object[] { false }); // forgets what was read of it
                T made = build();
                wait.Invoke(null, null);
                return made;
            }
        }

        // The build as it was before there was a plan: the files of one group straight into Unity's pipeline.
        private string HashOfDirectBuild(BuildCompression compression, string bundle, params string[] files)
        {
            var build = new AssetBundleBuild
            {
                assetBundleName = bundle,
                assetNames = files.Select(f => $"{Folder}/{f}").ToArray(),
                addressableNames = files.Select(Path.GetFileNameWithoutExtension).ToArray(),
            };
            string folder = Path.Combine(Root, "direct");
            var target = EditorUserBuildSettings.activeBuildTarget;
            object parameters = Activator.CreateInstance(
                Pipeline("BundleBuildParameters"), target, BuildPipeline.GetBuildTargetGroup(target), folder);
            parameters.GetType().GetProperty("BundleCompression").SetValue(parameters, compression);
            parameters.GetType().GetProperty("ContentBuildFlags").SetValue(parameters, ContentBuildFlags.StripUnityVersion);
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

            Assert.AreEqual("camp, forest, seaside, shared_local", Names(layout));
            Assert.AreEqual("Painted.shader, common.mat, common.png, icon.png", FilesIn(layout, "shared_local"));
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
            Assert.AreEqual("camp Lzma, forest None, seaside Lzma, shared_local None",
                string.Join(", ", report.Bundles.Select(b => $"{b.Name} {b.Compression}")));

            var source = App(report);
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
        });

        [Test]
        public void MediaApart_MovesPicturesAndSounds_AndTheAddressesStay()
        {
            var forest = Group("forest", "tree.prefab", "own.png", "icons.spriteatlas");
            forest.MediaApart = true;
            forest.Pack = "outside";
            forest.Phase = AssetPhase.Early;
            forest.Entries[1].Labels.Add("postcard");
            var report = Build(BundleCompression.None, forest, Group("seaside", "boat.prefab"));

            Assert.AreEqual("forest, forest_media, seaside, shared", Names(report.Layout));
            Assert.AreEqual("own.mat, tree.prefab", FilesIn(report.Layout, "forest"));
            Assert.AreEqual("icons.spriteatlas, own.png, song.wav", FilesIn(report.Layout, "forest_media"));
            Assert.AreEqual("Painted.shader, common.mat, common.png, icon.png", FilesIn(report.Layout, "shared"), "common pictures are not its own");

            var catalog = CatalogJson.Parse(report.CatalogJson);
            CollectionAssert.AreEquivalent(
                new[] { "tree in forest, 100", "own in forest_media, 100 postcard", "icons in forest_media, 100", "boat in seaside, 200" },
                catalog.AllAssets.Select(a => $"{a.Address} in {a.Bundle}, {string.Join(" ", a.Labels.Prepend(a.Phase.ToString()))}"),
                "a file without an address has no line, and the others have the phase and the labels of their group");
            CollectionAssert.AreEqual(new[] { "forest", "forest_media" }, catalog.AllPacks.Single(p => p.Name == "outside").Bundles);
        }

        [Test]
        public void Scenes_FindTheirCommonFiles()
        {
            var report = Build(BundleCompression.None, Forest_Seaside_Camp());
            CollectionAssert.AreEqual(new[] { "shared_local" }, Bundle(report.Layout, "camp").AllNeeds);
            foreach (var scene in Bundle(report.Layout, "camp").Files.Where(f => f.Path.EndsWith(".unity")))
                Assert.Greater(scene.Size, 0, "the objects of a scene count as the scene");

            var camp = AssetBundle.LoadFromFile(FileOnServer(report.PublishDirectory, CatalogJson.Parse(report.CatalogJson), "camp"));
            try { CollectionAssert.AreEquivalent(new[] { "lake", "hill" }, camp.GetAllScenePaths()); }
            finally { camp.Unload(true); }
        }

        [Test]
        public void SameContent_GivesTheSameNames_FromAnEmptyCacheAndInAnyOrder()
        {
            var first = Build(BundleCompression.Lzma, Forest_Seaside_Camp());
            var turned = Forest_Seaside_Camp().Reverse().ToArray();
            turned[0].Entries.Reverse();
            var second = WithEmptyBuildCache(() => Build(BundleCompression.Lzma, turned));

            CollectionAssert.AreEqual(first.Bundles.Select(b => $"{b.Name} {b.Hash}"), second.Bundles.Select(b => $"{b.Name} {b.Hash}"));
            Assert.AreEqual(first.CatalogVersion, second.CatalogVersion);
            Assert.AreEqual(first.Layout.ToText(), second.Layout.ToText());
        }

        [Test]
        public void ABundle_DoesNotSayWhichUnityHasMadeIt()
        {
            var report = Build(BundleCompression.None, Forest_Seaside_Camp());
            var catalog = CatalogJson.Parse(report.CatalogJson);
            foreach (var bundle in catalog.AllBundles)
            {
                string text = Encoding.ASCII.GetString(File.ReadAllBytes(FileOnServer(report.PublishDirectory, catalog, bundle.Name)));
                StringAssert.StartsWith("UnityFS", text, bundle.Name);
                Assert.IsFalse(text.Contains(Application.unityVersion),
                    $"{bundle.Name}: the next patch of Unity would give it another name, and every player would load it again");
            }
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
            string[] stuck;
            try
            {
                var after = Build(BundleCompression.None, Forest_Seaside_Camp());
                Assert.AreEqual("shared_local", after.Layout.BundleOf(elsewhere + "/common.mat"));
                Assert.AreEqual(before.CatalogJson, after.CatalogJson);
            }
            finally
            {
                stuck = moved.Where(file => AssetDatabase.MoveAsset($"{elsewhere}/{file}", $"{Folder}/{file}") != "").ToArray();
                if (stuck.Length == 0) AssetDatabase.DeleteAsset(elsewhere);
            }
            CollectionAssert.IsEmpty(stuck, "the next tests miss these");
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
            Assert.AreEqual(Path.Combine(Root, "output", $"content-{platform}.txt"), report.LayoutTextFile);
            string text = File.ReadAllText(report.LayoutTextFile);
            Assert.AreEqual(report.Layout.ToText(), text);

            Assert.IsFalse(report.Layout.Needs("forest", "seaside"));
            Assert.IsTrue(report.Layout.Needs("forest", "shared_local"));
            Assert.AreEqual("shared_local", report.Layout.BundleOf(Folder + "/common.png"));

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
            StringAssert.Contains($"  needs shared_local: {Folder}/boat.prefab needs {Folder}/common.mat\n", text);
            StringAssert.Contains($"KB  {Folder}/tree.prefab = 'tree'\n", text);
            StringAssert.Contains($"KB  {Folder}/common.mat, needed by camp, forest, seaside\n", text);

            // Both prefabs have the script, and show a sprite with the material that Unity brings along.
            foreach (string copy in new[] { ScriptOf("tree.prefab"), "Material 'Sprites-Default' of Unity" })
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

            var source = App(report);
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
        public void NamesThatTheDiskCannotHold_StopTheBuild()
        {
            // "shared/knob" would lie in a folder where the bundle for the common files is a file.
            var separate = Group("shared", "knob.prefab", "ground.mat");
            separate.Packing = BundlePackingMode.PackSeparately;
            StringAssert.Contains("'shared' would be a file and a folder at once: the bundle for the common files has this name, and " +
                                  "the bundle of 'ground' in Group 'shared' is 'shared/ground'. Give the group another bundle name.", StopOf(separate));
        }

        [Test]
        public void QuickLookAtCommonFiles_NamesTheBundlesAsTheBuildDoes()
        {
            var village = Group("village", "tree.prefab", "boat.prefab");
            village.Packing = BundlePackingMode.PackSeparately;
            var common = BundleDuplicateAnalyzer.Analyze(new[] { village }).Single(file => file.Asset == Folder + "/common.mat");
            CollectionAssert.AreEqual(new[] { "village/boat", "village/tree" }, common.Bundles);
            CollectionAssert.IsSubsetOf(common.Bundles, BundleBuildPipeline.Plan(new[] { village }).Bundles.Select(b => b.Name));
        }

        [Test]
        public void AnotherWayOfPacking_WorksInTheFolderOfTheLastBuild()
        {
            AssetGroup Village(BundlePackingMode packing)
            {
                var village = Group("village", "own.mat", "ground.mat");
                village.Packing = packing;
                return village;
            }
            // A file 'village', then a folder with this name, then the file again.
            Assert.AreEqual("village", Names(Build(BundleCompression.None, Village(BundlePackingMode.PackTogether)).Layout));
            Assert.AreEqual("shared, village/ground, village/own", Names(Build(BundleCompression.None, Village(BundlePackingMode.PackSeparately)).Layout));
            Assert.AreEqual("village", Names(Build(BundleCompression.None, Village(BundlePackingMode.PackTogether)).Layout));
        }

        [Test]
        public void ReportAsJson_NamesTheCopies_AndTheFieldForMistakesStaysEmpty()
        {
            string json = ContentBuildReportExporter.ToJson(Build(BundleCompression.None, Forest_Seaside_Camp()), prettyPrint: false);
            StringAssert.Contains("\"duplicateDependencies\":[]", json);
            StringAssert.Contains("{\"asset\":\"Material 'Sprites-Default' of Unity\",\"bundles\":[\"forest\",\"seaside\"]}", json);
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
