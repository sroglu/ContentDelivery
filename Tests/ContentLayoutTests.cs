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
                Piece("shared", "bark.mat"), Piece("shared", "bark.png"), Piece("village", "lamp.prefab"),
            }.Concat(more).ToList());
        }

        [Test]
        public void Needs_IsAnsweredForBundlesAndGroups_AlsoThroughAThird()
        {
            var layout = Layout();
            Assert.IsTrue(layout.Needs("forest", "shared"));
            Assert.IsTrue(layout.Needs("seaside", "shared"));
            Assert.IsFalse(layout.Needs("forest", "seaside"));
            Assert.IsFalse(layout.Needs("shared", "forest"));
            Assert.IsFalse(layout.Needs("village", "shared"));

            // The house needs the picture of the leaf, which is not in the first bundle of the forest.
            var forest = Group("forest", "tree.prefab", "leaf.png");
            forest.MediaApart = true;
            var files = Files().With("house.prefab", "door.prefab").With("door.prefab", "leaf.png");
            var plan = BundlePlanner.Make(new[] { forest, Group("house", "house.prefab"), Group("doors", "door.prefab") }, files);
            layout = new ContentLayout(plan, files, Array.Empty<PackedPiece>());
            CollectionAssert.AreEqual(new[] { "doors", "forest_media" }, layout.Bundles.Single(b => b.Name == "house").AllNeeds);
            Assert.IsTrue(layout.Needs("house", "forest"), "a group stands for all of its bundles");
            Assert.IsTrue(layout.Needs("house", "forest_media"));
        }

        [Test]
        public void UnknownName_IsNoAnswer()
        {
            var layout = Layout();
            StringAssert.Contains("'Forrest'", Assert.Throws<ArgumentException>(() => layout.Needs("Forrest", "seaside")).Message);
            Assert.Throws<ArgumentException>(() => layout.Needs("forest", "Seeside"));

            Assert.AreEqual("shared", layout.BundleOf("Assets/bark.png"));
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
                "  needs forest_media: Assets/tree.prefab needs Assets/leaf.png\n" +
                "  needs shared: Assets/tree.prefab needs Assets/bark.mat\n" +
                "  Assets/leaf.mat\n" +
                "  Shader 'Standard' of Unity\n" +
                "  Assets/tree.prefab = 'tree'\n" +
                "\n" +
                "forest_media: Local\n" +
                "  Assets/leaf.png, needed by forest\n" +
                "\n" +
                "seaside: Remote\n" +
                "  needs shared: Assets/boat.prefab needs Assets/bark.mat\n" +
                "  Shader 'Standard' of Unity\n" +
                "  Assets/boat.prefab = 'boat'\n" +
                "\n" +
                "shared: Local\n" +
                "  Assets/bark.mat, needed by forest, seaside\n" +
                "  Assets/bark.png, needed by forest, seaside\n" +
                "\n" +
                "village: Remote\n" +
                "  Assets/lamp.prefab = 'lamp'\n" +
                "\n" +
                "In more than one bundle, because scripts and parts of Unity cannot be shared:\n" +
                "  Shader 'Standard' of Unity in forest, seaside\n",
                text.Substring(text.IndexOf("forest: ", StringComparison.Ordinal)));
        }

        [Test]
        public void PartOfUnityInTwoBundles_IsListedWithItsSize()
        {
            var copies = Layout(Part("seaside", "Material 'Sprites-Default' of Unity", 90), Part("shared", "Material 'Sprites-Default' of Unity", 90)).Copies;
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
                "- Assets/bark.png in seaside, shared\n" +
                "Give each of them an address in the group that collects the common files (CollectsShared).", message);
        }
    }
}
