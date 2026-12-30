using System;
using System.Linq;
using NUnit.Framework;
using PFound.ContentDelivery.Core;
using PFound.ContentDelivery.Editor;
using static PFound.ContentDelivery.Tests.NamedFiles;

namespace PFound.ContentDelivery.Tests
{
    /// <summary>
    /// What <see cref="ContentLayout"/> makes of a plan and of the pieces that Unity has packed. The pieces are made up here, so
    /// that a mistake can be among them.
    /// </summary>
    public sealed class ContentLayoutTests
    {
        private const string Shader = "Shader 'Standard' of Unity";

        private static PackedPiece Piece(string bundle, string file, long size = 0) =>
            new PackedPiece { Bundle = bundle, File = file, Name = "Assets/" + file, Size = size };

        private static PackedPiece Part(string bundle, string name, long size = 0) =>
            new PackedPiece { Bundle = bundle, File = "", Name = name, Size = size };

        // The forest is Local and has its pictures apart. It shares the bark with the seaside. The village stands alone.
        private static ContentLayout Layout(params PackedPiece[] more)
        {
            var forest = Group("forest", "tree.prefab");
            forest.MediaApart = forest.Local = true;
            var plan = BundlePlanner.Make(new[] { forest, Group("seaside", "boat.prefab"), Group("village", "lamp.prefab") }, Files());
            return new ContentLayout(plan, Files(), new[]
            {
                Piece("forest", "tree.prefab", 10), Piece("forest", "leaf.mat", 30), Part("forest", Shader, 5), Part("forest", Shader, 6),
                Piece("forest_media", "leaf.png"), Piece("seaside", "boat.prefab"), Part("seaside", Shader, 5),
                Piece("shared_local", "bark.mat"), Piece("shared_local", "bark.png"), Piece("village", "lamp.prefab"),
            }.Concat(more).ToList(), Array.Empty<LackingPiece>());
        }

        private static ContentLayout LayoutOf(NamedFiles files, params PlanGroup[] groups) =>
            new ContentLayout(BundlePlanner.Make(groups, files), files, Array.Empty<PackedPiece>(), Array.Empty<LackingPiece>());

        [Test]
        public void Needs_IsAnsweredForBundlesAndGroups_AlsoThroughAThird()
        {
            var layout = Layout();
            Assert.IsTrue(layout.Needs("forest", "shared_local"));
            Assert.IsTrue(layout.Needs("seaside", "shared_local"));
            Assert.IsFalse(layout.Needs("forest", "seaside"));
            Assert.IsFalse(layout.Needs("shared_local", "forest"));
            Assert.IsFalse(layout.Needs("village", "shared_local"));

            // The house needs the picture of the leaf, which is not in the first bundle of the forest.
            var forest = Group("forest", "tree.prefab", "leaf.png");
            forest.MediaApart = true;
            var files = Files().With("house.prefab", "door.prefab").With("door.prefab", "leaf.png");
            layout = LayoutOf(files, forest, Group("house", "house.prefab"), Group("doors", "door.prefab"));
            CollectionAssert.AreEqual(new[] { "doors", "forest_media" }, layout.Bundles.Single(b => b.Name == "house").AllNeeds);
            Assert.IsTrue(layout.Needs("house", "forest"), "a group stands for all of its bundles");
            Assert.IsTrue(layout.Needs("house", "forest_media"));
        }

        [Test]
        public void UnknownName_IsNoAnswer()
        {
            var layout = Layout();
            Assert.AreEqual(
                "No bundle has the name 'Forrest', and no group has it as its bundle name. " +
                "The bundles are: forest, forest_media, seaside, shared_local, village.",
                Assert.Throws<ArgumentException>(() => layout.Needs("Forrest", "seaside")).Message);
            Assert.Throws<ArgumentException>(() => layout.Needs("forest", "Seeside"));

            Assert.AreEqual("shared_local", layout.BundleOf("Assets/bark.png"));
            Assert.AreEqual("forest", layout.BundleOf("Assets/leaf.mat"), "without an address, found in what was packed");
            Assert.IsNull(layout.BundleOf("Assets/nowhere.png"));
            Assert.IsNull(layout.BundleOf(Shader), "it is in two bundles and belongs to none");
        }

        [Test]
        public void Text_IsForAPerson()
        {
            string text = Layout().ToText();
            Assert.AreEqual("Bundles: 5. This is only a plan, so there are no sizes.\n", text.Substring(0, text.IndexOf('\n') + 1));
            Assert.AreEqual(
                "forest: Local\n" +
                "  loaded from phase Standard on by an app that does not have it inside\n" +
                "  needs forest_media: Assets/tree.prefab needs Assets/leaf.png\n" +
                "  needs shared_local: Assets/tree.prefab needs Assets/bark.mat\n" +
                "  Assets/leaf.mat\n" +
                "  Shader 'Standard' of Unity\n" +
                "  Assets/tree.prefab = 'tree'\n" +
                "\n" +
                "forest_media: Local\n" +
                "  loaded from phase Standard on by an app that does not have it inside, because forest needs it\n" +
                "  Assets/leaf.png, needed by forest\n" +
                "\n" +
                "seaside: Remote\n" +
                "  loaded from phase Standard on\n" +
                "  needs shared_local: Assets/boat.prefab needs Assets/bark.mat\n" +
                "  Shader 'Standard' of Unity\n" +
                "  Assets/boat.prefab = 'boat'\n" +
                "\n" +
                "shared_local: Local\n" +
                "  loaded from phase Standard on by an app that does not have it inside, because forest needs it\n" +
                "  Assets/bark.mat, needed by forest, seaside\n" +
                "  Assets/bark.png, needed by forest, seaside\n" +
                "\n" +
                "village: Remote\n" +
                "  loaded from phase Standard on\n" +
                "  Assets/lamp.prefab = 'lamp'\n" +
                "\n" +
                "In more than one bundle, because scripts and parts of Unity cannot be shared:\n" +
                "  Shader 'Standard' of Unity in forest, seaside\n",
                text.Substring(text.IndexOf("forest: ", StringComparison.Ordinal)));
        }

        [Test]
        public void PartOfUnityInTwoBundles_IsListedWithItsSize()
        {
            var copies = Layout(Part("seaside", "Material 'Sprites-Default' of Unity", 90), Part("shared_local", "Material 'Sprites-Default' of Unity", 90)).Copies;
            CollectionAssert.AreEqual(new[] { "Material 'Sprites-Default' of Unity", Shader }, copies.Select(c => c.Name).ToArray(), "largest first");
            Assert.AreEqual(11, copies[1].Size, "the largest copy, with all of its pieces");
            CollectionAssert.AreEqual(new[] { "forest", "seaside" }, copies[1].Bundles);
        }

        [Test]
        public void FileOfTheProjectInTwoBundles_StopsTheBuild()
        {
            // The plan has put the bark into the shared bundle. Unity has packed it into the seaside as well.
            string message = Assert.Throws<ContentDeliveryException>(() => Layout(Piece("seaside", "bark.png"))).Message;
            Assert.AreEqual(
                "These files were packed into more than one bundle:\n" +
                "- Assets/bark.png in seaside, shared_local\n" +
                "Give each of them an address in one of the groups.", message);
        }

        [Test]
        public void SomethingNeededThatIsInNoBundle_StopsTheBuild()
        {
            var plan = BundlePlanner.Make(new[] { Group("forest", "tree.prefab") }, Files());
            string message = Assert.Throws<ContentDeliveryException>(() => new ContentLayout(plan, Files(), Array.Empty<PackedPiece>(), new[]
            {
                new LackingPiece { File = "tree.prefab", Name = Shader }, new LackingPiece { File = "leaf.mat", Name = Shader },
                new LackingPiece { File = "tree.prefab", Name = Shader },
            })).Message;
            Assert.AreEqual(
                "These files need something that is in no bundle, so an app would show them broken:\n" +
                "- Assets/leaf.mat needs Shader 'Standard' of Unity\n" +
                "- Assets/tree.prefab needs Shader 'Standard' of Unity\n" +
                "This is a mistake of ContentDelivery and not of the groups. Do not ship this content before it is repaired.", message);
        }

        [Test]
        public void SharedBundle_ComesWithTheFirstGroupThatNeedsIt()
        {
            // The seaside has to be there first, and the bark comes along. The village needs the seaside, and that changes nothing for it.
            var forest = Group("forest", "tree.prefab");
            var seaside = Group("seaside", "boat.prefab");
            var village = Group("village", "hut.prefab");
            forest.Phase = AssetPhase.Early;
            seaside.Phase = AssetPhase.Essential;
            village.Phase = AssetPhase.Deferred;
            var layout = LayoutOf(Files().With("hut.prefab", "boat.prefab"), forest, seaside, village);
            Assert.AreEqual("forest Early forest, seaside Essential seaside, shared Essential seaside, village Deferred village",
                string.Join(", ", layout.Bundles.Select(b => $"{b.Name} {b.Phase} {b.PhaseOf}")));
            StringAssert.Contains("shared: Remote\n  loaded from phase Essential on, because seaside needs it\n", layout.ToText());

            // What an early group needs comes early too, whatever its own group says.
            layout = LayoutOf(Files().With("tree.prefab", "lamp.prefab"), forest, Group("lamps", "lamp.prefab"));
            StringAssert.Contains("lamps: Remote\n  loaded from phase Early on, because forest needs it\n", layout.ToText());
        }

        [Test]
        public void LocalBundleThatNeedsARemoteOne_IsNamed()
        {
            var forest = Group("forest", "tree.prefab");
            forest.Local = true;
            var layout = LayoutOf(Files().With("bark.mat", "wood.png"), forest, Group("paints", "bark.mat"), Group("pictures", "wood.png"));
            CollectionAssert.AreEqual(new[] { "paints", "pictures" }, layout.Bundles[0].RemoteNeeds);
            Assert.IsEmpty(layout.Bundles[1].RemoteNeeds, "a Remote bundle comes from the server itself");
            StringAssert.Contains(
                "forest: Local\n  loaded from phase Standard on by an app that does not have it inside\n" +
                "  does not open without the server, because it needs paints, pictures\n", layout.ToText());
        }
    }
}
