using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PFound.ContentDelivery.Core;
using PFound.ContentDelivery.Editor;
using static PFound.ContentDelivery.Tests.NamedFiles;

namespace PFound.ContentDelivery.Tests
{
    /// <summary>The rules of <see cref="BundlePlanner"/> without Unity, with files that are only names.</summary>
    public sealed class BundlePlannerTests
    {
        private static PlanGroup In(string folder, PlanGroup group)
        {
            group.Folder = folder;
            return group;
        }

        [Test]
        public void EveryBundle_HasAFolderOnTheServer_WithoutAWordOfTheAuthor()
        {
            var forest = Group("forest", "tree.prefab", "postcard.png");
            forest.MediaApart = true;
            var plan = BundlePlanner.Make(new[] { forest, Group("seaside", "boat.prefab"), In("common", Group("village", "lamp.prefab")) }, Files());
            CollectionAssert.IsSubsetOf(
                new[] { "forest in forest", "forest_media in forest", "seaside in seaside", "shared in shared", "village in common" },
                plan.Bundles.Select(b => $"{b.Name} in {b.Folder}"));
            CollectionAssert.AllItemsAreNotNull(plan.Bundles.Select(b => b.Folder));
        }

        [Test]
        public void FoldersThatWouldMakeAMess_StopTheBuild()
        {
            StringAssert.EndsWith("The folders 'Common' and 'common' on the server differ only in capitals. Write them in one way.",
                StopOf(Files(), In("Common", Group("forest", "tree.prefab")), In("common", Group("village", "lamp.prefab"))));
            StringAssert.EndsWith("The bundles 'a b' and 'a-b' would both be called 'common/a-b' on the server. Give one another name.",
                StopOf(Files(), In("common", Group("a b", "tree.prefab")), In("common", Group("a-b", "lamp.prefab"))));
            StringAssert.Contains("that is the one of the catalogs", StopOf(Files(), In("catalogs/old", Group("forest", "tree.prefab"))));
        }

        // One bundle after the other with its files, and behind the arrow the bundles it needs directly.
        private static string Text(BundlePlan plan) => string.Join(" | ", plan.Bundles.Select(b =>
            $"{b.Name}: {string.Join(", ", b.Files.Select(f => f.HasAddress ? $"{f.File}='{f.NameInBundle}'" : f.File))}" +
            (b.Needs.Count > 0 ? " -> " + string.Join(", ", b.Needs.Select(n => n.Bundle.Name)) : "")));

        private static string PlanOf(NamedFiles files, params PlanGroup[] groups) => Text(BundlePlanner.Make(groups, files));

        private static string StopOf(NamedFiles files, params PlanGroup[] groups) =>
            Assert.Throws<ContentDeliveryException>(() => BundlePlanner.Make(groups, files)).Message;

        [Test]
        public void FileThatOneBundleNeeds_StaysWithIt()
        {
            Assert.AreEqual("forest: tree.prefab='tree'", PlanOf(Files(), Group("forest", "tree.prefab")));
            Assert.AreEqual("", PlanOf(Files(), Group("empty")), "a group without entries makes no bundle, as before");
        }

        [Test]
        public void FileThatTwoBundlesNeed_GoesToTheSharedBundle_UnderItsId()
        {
            var plan = BundlePlanner.Make(new[] { Group("forest", "tree.prefab"), Group("seaside", "boat.prefab") }, Files());

            Assert.AreEqual("forest: tree.prefab='tree' -> shared | seaside: boat.prefab='boat' -> shared | shared: bark.mat, bark.png",
                Text(plan));
            Assert.AreEqual("bark.mat", plan.Bundles[2].Files[0].NameInBundle);
            Assert.AreEqual("tree.prefab", plan.Bundles[0].Needs[0].FromFile);
            Assert.AreEqual("bark.mat", plan.Bundles[0].Needs[0].ToFile);
            CollectionAssert.AreEqual(new[] { "forest", "seaside", "shared" }, plan.WhoNeeds("bark.png"), "the prefabs need it through the material");
            CollectionAssert.AreEqual(new[] { "forest" }, plan.WhoNeeds("leaf.png"));
        }

        [Test]
        public void CommonFileThatNeedsMoreWhenItIsPackedWhole_IsAskedAgain()
        {
            // Both use a part of the kit. Its other part needs the moss, and so far only the hut has that.
            var files = new NamedFiles().With("tree.prefab", "kit.fbx").With("boat.prefab", "kit.fbx").WithRest("kit.fbx", "moss.mat")
                .With("hut.prefab", "moss.mat");
            Assert.AreEqual(
                "forest: tree.prefab='tree' -> shared | seaside: boat.prefab='boat' -> shared | shared: kit.fbx, moss.mat | " +
                "village: hut.prefab='hut' -> shared",
                PlanOf(files, Group("forest", "tree.prefab"), Group("seaside", "boat.prefab"), Group("village", "hut.prefab")));
        }

        [Test]
        public void GroupThatCollects_TakesTheCommonFilesBesideItsOwn()
        {
            var house = Group("house", "door.prefab");
            house.CollectsShared = true;
            // The knob is needed by the house itself and by one other. The lock is needed by the house alone.
            var files = Files().With("door.prefab", "knob.mat", "lock.mat").With("oar.prefab", "knob.mat");
            Assert.AreEqual(
                "forest: tree.prefab='tree' -> house | house: bark.mat, bark.png, door.prefab='door', knob.mat | " +
                "seaside: boat.prefab='boat', oar.prefab='oar' -> house",
                PlanOf(files, Group("forest", "tree.prefab"), Group("seaside", "boat.prefab", "oar.prefab"), house));
        }

        // The bark is needed in the app, because the tree is there. Only groups from the server share the sail.
        private static NamedFiles BarkAndSail() =>
            Files().With("boat.prefab", "bark.mat", "sail.mat").With("hut.prefab", "sail.mat");

        [Test]
        public void WhatALocalGroupNeeds_HasASharedBundleOfItsOwn_InTheApp()
        {
            var forest = Group("forest", "tree.prefab");
            forest.Local = true;
            var plan = BundlePlanner.Make(new[] { forest, Group("seaside", "boat.prefab"), Group("village", "hut.prefab") }, BarkAndSail());
            Assert.AreEqual(
                "forest: tree.prefab='tree' -> shared_local | seaside: boat.prefab='boat' -> shared, shared_local | shared: sail.mat | " +
                "shared_local: bark.mat, bark.png | village: hut.prefab='hut' -> shared", Text(plan));
            CollectionAssert.AreEqual(new[] { "forest", "shared_local" }, plan.Bundles.Where(b => b.Local).Select(b => b.Name));

            // The picture of the sail is in the app. The sail stays on the server, so it can change without a new app.
            forest.Entries.Add(new PlanEntry { File = "sail.png", Address = "sail" });
            Assert.AreEqual(
                "forest: sail.png='sail', tree.prefab='tree' -> shared_local | seaside: boat.prefab='boat' -> shared, shared_local | " +
                "shared: sail.mat -> forest | shared_local: bark.mat, bark.png | village: hut.prefab='hut' -> shared",
                PlanOf(BarkAndSail().With("sail.mat", "sail.png"), forest, Group("seaside", "boat.prefab"), Group("village", "hut.prefab")));
        }

        [Test]
        public void GroupThatCollects_TakesOnlyWhatFitsItsDistribution_AndKeepsThat()
        {
            var forest = Group("forest", "tree.prefab");
            var house = Group("house", "door.prefab");
            forest.Local = house.CollectsShared = true;
            PlanGroup[] all = { forest, Group("seaside", "boat.prefab"), Group("village", "hut.prefab"), house };
            Assert.AreEqual(
                "forest: tree.prefab='tree' -> shared_local | house: door.prefab='door', sail.mat | " +
                "seaside: boat.prefab='boat' -> house, shared_local | shared_local: bark.mat, bark.png | village: hut.prefab='hut' -> house",
                PlanOf(BarkAndSail(), all));
            Assert.IsFalse(BundlePlanner.Make(all, BarkAndSail()).Bundles.Single(b => b.Name == "house").Local);

            house.Local = true;
            Assert.AreEqual(
                "forest: tree.prefab='tree' -> house | house: bark.mat, bark.png, door.prefab='door' | " +
                "seaside: boat.prefab='boat' -> house, shared | shared: sail.mat | village: hut.prefab='hut' -> shared",
                PlanOf(BarkAndSail(), all));
        }

        [Test]
        public void MediaApart_PutsPicturesAndSoundsOfThisGroupIntoASecondBundle()
        {
            var forest = Group("forest", "tree.prefab", "postcard.png", "song.wav");
            forest.MediaApart = forest.Local = true;
            forest.Pack = "camping";
            var plan = BundlePlanner.Make(new[] { forest, Group("seaside", "boat.prefab") }, Files());

            // The picture of the bark is common, so it is nobody's own. The picture of the leaf has no address but is apart all the same.
            Assert.AreEqual(
                "forest: tree.prefab='tree' -> forest_media, shared_local | forest_media: leaf.png, postcard.png='postcard', song.wav='song' | " +
                "seaside: boat.prefab='boat' -> shared_local | shared_local: bark.mat, bark.png", Text(plan));
            var media = plan.Bundles[1];
            Assert.IsTrue(media.HoldsMedia && media.Local && media.Group.Pack == "camping", "the same content pack and distribution");
        }

        [Test]
        public void MediaApartOfTheGroupThatCollects_HoldsTheCommonPictures()
        {
            var house = Group("house");
            house.CollectsShared = house.MediaApart = true;
            Assert.AreEqual(
                "forest: tree.prefab='tree' -> house | house: bark.mat -> house_media | house_media: bark.png | " +
                "seaside: boat.prefab='boat' -> house",
                PlanOf(Files(), Group("forest", "tree.prefab"), Group("seaside", "boat.prefab"), house));
        }

        [Test]
        public void WhatAPictureNeeds_LiesBesideIt()
        {
            // An atlas needs the file with its drawings, and the prefab needs that too. Apart, the two bundles would need each other.
            var files = new NamedFiles().With("tree.prefab", "drawings.psb").With("drawings.psb", "icons.atlas").With("icons.atlas", "drawings.psb");
            var forest = Group("forest", "tree.prefab");
            forest.MediaApart = true;
            Assert.AreEqual("forest: tree.prefab='tree' -> forest_media | forest_media: drawings.psb, icons.atlas", PlanOf(files, forest));
        }

        [Test]
        public void PackSeparately_SharesBetweenItsOwnEntries()
        {
            var forest = Group("forest", "tree.prefab", "boat.prefab");
            forest.Separate = true;
            Assert.AreEqual("forest/boat: boat.prefab='boat' -> shared | forest/tree: tree.prefab='tree' -> shared | shared: bark.mat, bark.png",
                PlanOf(Files(), forest));
        }

        [Test]
        public void ScriptThatTwoBundlesNeed_HasNoPlace()
        {
            var files = new NamedFiles().With("tree.prefab", "sway.cs").With("boat.prefab", "sway.cs");
            Assert.AreEqual("forest: tree.prefab='tree' | seaside: boat.prefab='boat'",
                PlanOf(files, Group("forest", "tree.prefab"), Group("seaside", "boat.prefab")));
        }

        [Test]
        public void SameContent_GivesTheSamePlan_InAnyOrder()
        {
            var files = Files().With("hut.prefab", "bark.png", "leaf.mat");
            PlanGroup[] Groups() => new[]
            {
                Group("forest", "tree.prefab", "postcard.png", "axe.prefab"), Group("seaside", "boat.prefab"), Group("village", "hut.prefab"),
            };
            string expected = PlanOf(files, Groups());

            var turned = Groups().Reverse().ToArray();
            foreach (var group in turned) group.Entries.Reverse();
            Assert.AreEqual(expected, PlanOf(files, turned));
        }

        [Test]
        public void Circle_NamesBothFilesOfEveryLine_AndItsAdviceWorks()
        {
            var files = new NamedFiles().With("tree.prefab", "boat.prefab").With("oar.prefab", "leaf.mat");
            Assert.AreEqual(
                "These bundles need each other in a circle, so the app could open none of them:\n" +
                "- 'forest' needs 'seaside': Assets/tree.prefab needs Assets/boat.prefab\n" +
                "- 'seaside' needs 'forest': Assets/oar.prefab needs Assets/leaf.mat\n" +
                "- Put the two files of one of these lines into one bundle: the same group, with PackTogether and without MediaApart.",
                StopOf(files, Group("forest", "tree.prefab", "leaf.mat"), Group("seaside", "boat.prefab", "oar.prefab"), Group("village", "hut.prefab")));

            Assert.AreEqual("forest: tree.prefab='tree' -> seaside | seaside: boat.prefab='boat', leaf.mat='leaf', oar.prefab='oar'",
                PlanOf(files, Group("forest", "tree.prefab"), Group("seaside", "boat.prefab", "oar.prefab", "leaf.mat")));
        }

        [Test]
        public void CommonFileThatNeedsOneWithAnAddress_LiesBesideThatOne()
        {
            // The bark is common, and its picture has an address in the forest. In a shared bundle the bark would need the forest,
            // and the forest needs the bark.
            Assert.AreEqual("forest: bark.mat, bark.png='bark', tree.prefab='tree' | seaside: boat.prefab='boat' -> forest",
                PlanOf(Files(), Group("forest", "tree.prefab", "bark.png"), Group("seaside", "boat.prefab")));

            // Whoever needs the bark needs its picture too, so nobody opens a bundle more than without this.
            Assert.AreEqual("forest: tree.prefab='tree' -> pictures | pictures: bark.mat, bark.png='bark' | seaside: boat.prefab='boat' -> pictures",
                PlanOf(Files(), Group("forest", "tree.prefab"), Group("seaside", "boat.prefab"), Group("pictures", "bark.png")));

            // An atlas with an address needs the drawings that are in it, and so does a prefab of another group.
            var files = new NamedFiles().With("tree.prefab", "red.png").With("icons.atlas", "red.png", "blue.png").With("red.png", "icons.atlas");
            Assert.AreEqual("forest: tree.prefab='tree' -> ui | ui: icons.atlas='icons', red.png",
                PlanOf(files, Group("forest", "tree.prefab"), Group("ui", "icons.atlas")));
        }

        [Test]
        public void CircleThroughACommonFile_NamesThatFileToo_AndItsAdviceWorks()
        {
            // The kit belongs to both, and one of its pictures has an address here and the other one there.
            var files = new NamedFiles().With("tree.prefab", "kit.mat").With("boat.prefab", "kit.mat").With("kit.mat", "leaf.png", "sail.png");
            Assert.AreEqual(
                "These bundles need each other in a circle, so the app could open none of them:\n" +
                "- 'forest' needs 'seaside': Assets/tree.prefab needs Assets/sail.png through Assets/kit.mat\n" +
                "- 'seaside' needs 'forest': Assets/boat.prefab needs Assets/leaf.png through Assets/kit.mat\n" +
                "- Put the two files of one of these lines into one bundle: the same group, with PackTogether and without MediaApart.",
                StopOf(files, Group("forest", "tree.prefab", "leaf.png"), Group("seaside", "boat.prefab", "sail.png")));

            Assert.AreEqual("forest: kit.mat, leaf.png='leaf', sail.png='sail', tree.prefab='tree' | seaside: boat.prefab='boat' -> forest",
                PlanOf(files, Group("forest", "tree.prefab", "leaf.png", "sail.png"), Group("seaside", "boat.prefab")));
        }

        [Test]
        public void CircleInsideOfOneGroup_IsNamed_AndItsAdviceWorks()
        {
            var files = new NamedFiles().With("tree.prefab", "icons.atlas").With("icons.atlas", "drawings.psb");
            var forest = Group("forest", "tree.prefab", "icons.atlas", "drawings.psb");
            forest.MediaApart = true;
            StringAssert.Contains("'forest_media' needs 'forest': Assets/icons.atlas needs Assets/drawings.psb", StopOf(files, forest));
            StringAssert.Contains("without MediaApart", StopOf(files, forest));

            forest.MediaApart = false;
            Assert.AreEqual("forest: drawings.psb='drawings', icons.atlas='icons', tree.prefab='tree'", PlanOf(files, forest));
        }

        [Test]
        public void EntryWithoutFileOrAddress_StopsTheBuild()
        {
            var forest = Group("forest", "tree.prefab", "boat.prefab");
            forest.Entries.Add(new PlanEntry { File = "", Address = "gone" });
            forest.Entries.Add(new PlanEntry { File = "", Address = "" });
            forest.Entries.Add(new PlanEntry { File = "leaf.mat", Address = " " });
            forest.Entries.Add(new PlanEntry { File = "sway.cs", Address = "sway" });
            Assert.AreEqual(
                "The content cannot be built:\n" +
                "- Group 'forest': entry 3 ('gone') has no file. Choose one, or delete the entry.\n" +
                "- Group 'forest': entry 4 has no file. Choose one, or delete the entry.\n" +
                "- Group 'forest': Assets/leaf.mat has no address. Write one beside it, or delete the entry.\n" +
                "- Group 'forest': Assets/sway.cs is a script, a folder or a part of Unity, and a bundle cannot hold that. Delete the entry.",
                StopOf(Files(), forest));
        }

        [Test]
        public void SameAddressOrSameFileTwice_StopsTheBuild()
        {
            var forest = Group("forest", "a/tree.prefab", "leaf.mat");
            var seaside = Group("seaside", "b/tree.prefab", "leaf.mat");
            seaside.Entries[1] = new PlanEntry { File = "leaf.mat", Address = "palm" };
            Assert.AreEqual(
                "The content cannot be built:\n" +
                "- Assets/leaf.mat is in the groups more than once: as 'leaf' in Group 'forest', as 'palm' in Group 'seaside'. " +
                "A file has one place and one address, so delete all of these entries but one.\n" +
                "- The address 'tree' is used more than once: Assets/a/tree.prefab in Group 'forest', Assets/b/tree.prefab in Group 'seaside'. " +
                "Give every file an address of its own.",
                StopOf(Files(), forest, seaside));
        }

        [Test]
        public void SwitchesThatDoNotFit_StopTheBuild()
        {
            var one = Group("one");
            var two = Group("two");
            one.CollectsShared = two.CollectsShared = true;
            StringAssert.Contains("Group 'one' and Group 'two' all collect the common files.", StopOf(Files(), one, two));

            var separate = Group("separate", "tree.prefab");
            separate.Separate = separate.CollectsShared = separate.MediaApart = true;
            StringAssert.Contains("Take CollectsShared off, or choose PackTogether.", StopOf(Files(), separate));
            StringAssert.Contains("Take MediaApart off, or choose PackTogether.", StopOf(Files(), separate));
        }

        [Test]
        public void SceneBesideOtherFiles_StopsTheBuild()
        {
            StringAssert.Contains("Group 'camp' has the scene Assets/lake.unity and also Assets/tree.prefab.",
                StopOf(Files(), Group("camp", "tree.prefab", "lake.unity")));

            var camp = Group("camp", "lake.unity", "postcard.png");
            StringAssert.Contains("Group 'camp' has the scene Assets/lake.unity and also Assets/postcard.png.", StopOf(Files(), camp));
            camp.MediaApart = true;
            Assert.AreEqual("camp: lake.unity='lake' | camp_media: postcard.png='postcard'", PlanOf(Files(), camp));

            camp.CollectsShared = true;
            StringAssert.Contains("Group 'camp' collects the common files and has the scene Assets/lake.unity.", StopOf(Files(), camp));
        }

        [Test]
        public void EntryWithNothingForAnApp_StopsTheBuild()
        {
            Assert.AreEqual(
                "The content cannot be built:\n- Group 'forest': Assets/notes.empty has nothing in it that an app can load. Delete the entry.",
                StopOf(Files(), Group("forest", "tree.prefab", "notes.empty")));
        }

        [Test]
        public void TwoBundlesWithOneName_StopTheBuild_OnlyWhenBothAreMade()
        {
            StringAssert.EndsWith(
                "Two bundles would have the name 'Forest': the bundle of Group 'Forest' and the bundle of Group 'forest'. " +
                "Give one of the two groups another bundle name.",
                StopOf(Files(), Group("Forest", "tree.prefab"), Group("forest", "boat.prefab", "lamp.prefab")));

            // A group may have the name of the shared bundle as long as nothing is shared, or when it is the shared bundle.
            var shared = Group("shared", "tree.prefab");
            Assert.AreEqual("shared: tree.prefab='tree'", PlanOf(Files(), shared));
            StringAssert.EndsWith(
                "Two bundles would have the name 'shared': the bundle of Group 'shared' and the bundle for the common files. " +
                "Give the group another bundle name, or let it collect the common files (CollectsShared).",
                StopOf(Files(), shared, Group("seaside", "boat.prefab")));
            shared.CollectsShared = true;
            Assert.AreEqual("seaside: boat.prefab='boat' -> shared | shared: bark.mat, bark.png, tree.prefab='tree'",
                PlanOf(Files(), shared, Group("seaside", "boat.prefab")));

            // A Local group takes nothing that only groups from the server share, so this would not help it.
            var local = Group("shared", "lamp.prefab");
            local.Local = true;
            StringAssert.EndsWith("Give the group another bundle name.", StopOf(Files(), local, Group("forest", "tree.prefab"), Group("seaside", "boat.prefab")));
        }

        // The inspector looks for mistakes every time it is drawn, and the answer of Unity takes too long for that.
        private sealed class FilesWithoutAnswers : IPlanFiles
        {
            public FileKind KindOf(string file) => Files().KindOf(file);
            public string NameOf(string file) => Files().NameOf(file);
            public IReadOnlyDictionary<string, IReadOnlyCollection<string>> NeedsOf(IReadOnlyCollection<string> placed) =>
                throw new AssertionException("Unity was asked");
        }

        [Test]
        public void BundlesWithOneName_AreSeenBeforeAnybodyAsksUnity()
        {
            string[] MistakesOf(params PlanGroup[] groups) => BundlePlanner.FindMistakes(groups, new FilesWithoutAnswers()).ToArray();

            CollectionAssert.AreEqual(
                new[]
                {
                    "Two bundles would have the name 'Forest': the bundle of Group 'Forest' and the bundle of Group 'forest'. " +
                    "Give one of the two groups another bundle name.",
                },
                MistakesOf(Group("Forest", "tree.prefab"), Group("forest", "boat.prefab"), Group("forest"))); // the last one is empty, so it makes none

            var pictures = Group("forest", "postcard.png");
            pictures.MediaApart = true;
            StringAssert.StartsWith("Two bundles would have the name 'forest_media'", MistakesOf(pictures, Group("forest_media", "tree.prefab")).Single());

            var separate = Group("forest", "tree.prefab", "boat.prefab");
            separate.Separate = true;
            separate.Entries[1] = new PlanEntry { File = "boat.prefab", Address = "Tree" };
            StringAssert.EndsWith(
                "the bundle of 'Tree' in Group 'forest' and the bundle of 'tree' in Group 'forest'. Give one of the two another address.",
                MistakesOf(separate).Single());
        }

        [Test]
        public void BundleWhoseNameIsTheFolderOfAnother_StopsTheBuild()
        {
            var separate = Group("shared", "tree.prefab", "boat.prefab");
            separate.Separate = true;
            StringAssert.Contains(
                "'shared' would be a file and a folder at once: the bundle for the common files has this name, and the bundle of 'tree' in " +
                "Group 'shared' is 'shared/tree'. Give the group another bundle name.\n", StopOf(Files(), separate) + "\n");

            var screens = Group("ui", "panel.prefab", "knob.prefab");
            screens.Separate = true;
            screens.Entries[0] = new PlanEntry { File = "panel.prefab", Address = "panel" };
            screens.Entries[1] = new PlanEntry { File = "knob.prefab", Address = "panel/knob" };
            StringAssert.EndsWith(
                "'ui/panel' would be a file and a folder at once: the bundle of 'panel' in Group 'ui' has this name, and the bundle of " +
                "'panel/knob' in Group 'ui' is 'ui/panel/knob'. Give one of the two another address.", StopOf(Files(), screens));
        }

        /// <summary>
        /// The rules together, on contents that nobody has thought of: files that need each other at random, in groups with switches
        /// at random. What the plan promises is looked up here in another way than the planner goes.
        /// </summary>
        [Test]
        public void RandomContents_KeepWhatThePlanPromises()
        {
            int planned = 0, stopped = 0;
            for (int seed = 0; seed < 3000; seed++)
            {
                var content = new RandomContent(new System.Random(seed));
                if (content.HasCircle())
                {
                    StringAssert.StartsWith("These bundles need each other in a circle", StopOf(content.Files, content.Groups.ToArray()), content.ToString());
                    stopped++;
                    continue;
                }
                BundlePlan plan = null;
                Assert.DoesNotThrow(() => plan = BundlePlanner.Make(content.Groups, content.Files), $"the groups have no circle, the plan has made it\n{content}");
                planned++;
                string about = $"seed {seed}\n{content}\n{Text(plan)}";
                Assert.IsFalse(plan.Bundles.Any(b => b.AllNeeds.Contains(b)), "a circle " + about);

                var bundleOf = plan.Bundles.SelectMany(b => b.Files).ToDictionary(f => f.File, f => f.Bundle);
                var packedInto = content.Files.NeedsOf(bundleOf.Keys)
                    .SelectMany(user => user.Value.Where(f => !bundleOf.ContainsKey(f)).Select(f => (File: f, Bundle: bundleOf[user.Key])));
                foreach (var file in packedInto.GroupBy(p => p.File))
                    Assert.AreEqual(1, file.Select(p => p.Bundle).Distinct().Count(), $"{file.Key} is packed twice {about}");

                // Only what the groups themselves need from each other can make the app depend on the server.
                if (!content.HasLocalGroupThatNeedsARemoteOne())
                    Assert.IsFalse(plan.Bundles.Any(b => b.Local && b.AllNeeds.Any(n => !n.Local)), "Local needs Remote " + about);

                content.Groups.Reverse();
                foreach (var group in content.Groups) group.Entries.Reverse();
                Assert.AreEqual(Text(plan), PlanOf(content.Files, content.Groups.ToArray()), "another order " + about);
            }
            Assert.Greater(planned, 500);
            Assert.Greater(stopped, 100);
        }

        private sealed class RandomContent
        {
            public readonly NamedFiles Files = new NamedFiles();
            public readonly List<PlanGroup> Groups = new List<PlanGroup>();
            private readonly Dictionary<string, List<string>> _needs = new Dictionary<string, List<string>>();

            public RandomContent(System.Random random)
            {
                for (int i = random.Next(1, 6); i > 0; i--)
                    Groups.Add(new PlanGroup
                    {
                        Name = "g" + i, Bundle = "g" + i, Local = random.Next(3) == 0, Separate = random.Next(5) == 0, MediaApart = random.Next(3) == 0,
                    });
                foreach (var group in Groups) group.MediaApart &= !group.Separate;
                var collector = Groups[random.Next(Groups.Count)];
                collector.CollectsShared = !collector.Separate && random.Next(2) == 0;

                string[] endings = { ".prefab", ".mat", ".png", ".atlas", ".fbx" };
                for (int i = random.Next(2, 9); i > 0; i--)
                {
                    string file = "own" + i + endings[random.Next(endings.Length)];
                    _needs[file] = new List<string>();
                    Groups[random.Next(Groups.Count)].Entries.Add(new PlanEntry { File = file, Address = "own" + i });
                }
                for (int i = random.Next(1, 9); i > 0; i--) _needs["common" + i + endings[random.Next(endings.Length)]] = new List<string>();
                foreach (var (file, needs) in _needs.Select(n => (n.Key, n.Value)))
                {
                    needs.AddRange(_needs.Keys.Where(f => f != file && random.Next(_needs.Count) < 2));
                    Files.With(file, needs.ToArray());
                }
            }

            private PlanGroup GroupOf(string file) => Groups.Find(g => g.Entries.Exists(e => e.File == file));

            private string BundleOf(string file)
            {
                var group = GroupOf(file);
                return group.Separate ? group.Name + "/" + file : group.MediaApart && Files.KindOf(file) == FileKind.Media ? group.Name + "_media" : group.Name;
            }

            // From one file with an address to another, through files without one.
            private IEnumerable<(string From, string To)> Links()
            {
                foreach (string from in _needs.Keys.Where(f => GroupOf(f) != null))
                {
                    var seen = new HashSet<string>();
                    var next = new Stack<string>(_needs[from]);
                    while (next.Count > 0)
                    {
                        string to = next.Pop();
                        if (!seen.Add(to)) continue;
                        if (GroupOf(to) != null) yield return (from, to);
                        else foreach (string file in _needs[to]) next.Push(file);
                    }
                }
            }

            public bool HasLocalGroupThatNeedsARemoteOne() => Links().Any(l => GroupOf(l.From).Local && !GroupOf(l.To).Local);

            // Takes away the bundles that need nothing any more, until there are none. What stays is a circle.
            public bool HasCircle()
            {
                var links = Links().Select(l => (From: BundleOf(l.From), To: BundleOf(l.To))).Where(l => l.From != l.To).ToList();
                while (links.RemoveAll(l => links.All(other => other.From != l.To)) > 0) { }
                return links.Count > 0;
            }

            public override string ToString() =>
                string.Join("\n", Groups.Select(g => $"{g.Name}{(g.Local ? " Local" : "")}{(g.Separate ? " Separate" : "")}" +
                                                     $"{(g.MediaApart ? " MediaApart" : "")}{(g.CollectsShared ? " CollectsShared" : "")}: " +
                                                     string.Join(", ", g.Entries.Select(e => e.File)))) + "\n" +
                string.Join("\n", _needs.Select(n => $"{n.Key} needs {string.Join(", ", n.Value)}"));
        }
    }
}
