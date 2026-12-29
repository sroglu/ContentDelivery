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

        [Test]
        public void SharedBundle_IsLocalWhenALocalBundleNeedsIt()
        {
            var forest = Group("forest", "tree.prefab");
            var village = Group("village", "hut.prefab");
            var house = Group("house");
            house.CollectsShared = house.MediaApart = true;
            string LocalOnes() => string.Join(", ", BundlePlanner
                .Make(new[] { forest, Group("seaside", "boat.prefab"), village, house }, Files())
                .Bundles.Where(b => b.Local).Select(b => b.Name));

            Assert.AreEqual("", LocalOnes());
            village.Local = true;
            Assert.AreEqual("village", LocalOnes(), "it needs nothing of the others");
            forest.Local = true;
            Assert.AreEqual("forest, house, house_media, village", LocalOnes(), "the pictures are needed through the material");
            forest.Local = village.Local = false;
            house.Local = true;
            Assert.AreEqual("house, house_media", LocalOnes());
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
                "forest: tree.prefab='tree' -> forest_media, shared | forest_media: leaf.png, postcard.png='postcard', song.wav='song' | " +
                "seaside: boat.prefab='boat' -> shared | shared: bark.mat, bark.png", Text(plan));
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
        public void CircleThroughACommonFile_TellsWhichFileHasToMove_AndItsAdviceWorks()
        {
            // The bark is common, and its picture has an address in the forest.
            Assert.AreEqual(
                "These bundles need each other in a circle, so the app could open none of them:\n" +
                "- 'forest' needs 'shared': Assets/tree.prefab needs Assets/bark.mat\n" +
                "- 'shared' needs 'forest': Assets/bark.mat needs Assets/bark.png\n" +
                "- Move Assets/bark.png from Group 'forest' to a group that collects the common files (CollectsShared).",
                StopOf(Files(), Group("forest", "tree.prefab", "bark.png"), Group("seaside", "boat.prefab")));

            var house = Group("house", "bark.png");
            house.CollectsShared = true;
            Assert.AreEqual("forest: tree.prefab='tree' -> house | house: bark.mat, bark.png='bark' | seaside: boat.prefab='boat' -> house",
                PlanOf(Files(), Group("forest", "tree.prefab"), Group("seaside", "boat.prefab"), house));
        }

        [Test]
        public void CircleInsideOfOneGroup_IsNamed_AndItsAdviceWorks()
        {
            var files = new NamedFiles().With("tree.prefab", "icons.atlas").With("icons.atlas", "drawings.psb");
            var forest = Group("forest", "tree.prefab", "drawings.psb");
            forest.MediaApart = true;
            StringAssert.Contains("'forest_media' needs 'forest': Assets/icons.atlas needs Assets/drawings.psb", StopOf(files, forest));
            StringAssert.Contains("without MediaApart", StopOf(files, forest));

            forest.MediaApart = false;
            Assert.AreEqual("forest: drawings.psb='drawings', tree.prefab='tree'", PlanOf(files, forest));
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
        public void TwoBundlesWithOneName_StopTheBuild_OnlyWhenBothAreMade()
        {
            StringAssert.Contains("Two bundles would have the name 'Forest': one of Group 'Forest' and one of Group 'forest'.",
                StopOf(Files(), Group("Forest", "tree.prefab"), Group("forest", "boat.prefab", "lamp.prefab")));

            // A group may have the name of the shared bundle as long as nothing is shared.
            Assert.AreEqual("shared: tree.prefab='tree'", PlanOf(Files(), Group("shared", "tree.prefab")));
            StringAssert.Contains("Two bundles would have the name 'shared': one of Group 'shared' and the one for the common files.",
                StopOf(Files(), Group("shared", "tree.prefab"), Group("seaside", "boat.prefab")));
        }
    }
}
