using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Content;
using UnityEngine;
using UnityEngine.U2D;
using PFound.ContentDelivery.Core;

namespace PFound.ContentDelivery.Editor
{
    /// <summary>
    /// The part of the plan that asks Unity. A file is named by its GUID, which stays the same when the file is moved. Which
    /// file needs which comes from Unity's own pipeline, so it is what the build will do and not a guess.
    /// </summary>
    internal sealed class ProjectFiles : IPlanFiles
    {
        private readonly UnityPipeline _pipeline;
        private readonly Dictionary<string, FileKind> _kinds = new Dictionary<string, FileKind>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _names = new Dictionary<string, string>(StringComparer.Ordinal);

        public ProjectFiles(UnityPipeline pipeline) => _pipeline = pipeline;

        /// <summary>
        /// The groups as the planner knows them. Nothing of Unity is left in them: a run of the pipeline can unload every asset
        /// that only a variable holds, the groups too (seen in batch mode).
        /// </summary>
        public static List<PlanGroup> Read(IReadOnlyList<AssetGroup> groups)
        {
            if (groups.Any(g => !g))
                throw new ContentDeliveryException(
                    "One of the asset groups of this build does not exist any more. Take it out of the build, or load it again.");
            return groups.Select(Read).ToList();
        }

        private static PlanGroup Read(AssetGroup group) => new PlanGroup
        {
            Name = group.name.Length > 0 ? group.name : group.BundleName, // a group made by a script can have no name
            Bundle = group.ResolveBundleName(),
            Folder = group.Folder,
            Pack = group.Pack,
            Local = group.Distribution == DistributionMode.Local,
            Separate = group.Packing == BundlePackingMode.PackSeparately,
            CollectsShared = group.CollectsShared,
            MediaApart = group.MediaApart,
            Phase = group.Phase,
            Entries = group.Entries.Select(e => new PlanEntry { File = IdOf(e.Asset), Address = e.Address }).ToList(),
        };

        // An asset whose file was deleted, or that was never saved, has no GUID.
        private static string IdOf(UnityEngine.Object asset) =>
            asset && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string guid, out long _) ? guid : "";

        /// <summary>What would stop a build of these groups, see <see cref="BundlePlanner.FindMistakes"/>.</summary>
        public static IEnumerable<string> FindMistakes(IReadOnlyList<AssetGroup> groups) =>
            BundlePlanner.FindMistakes(Read(groups), new ProjectFiles(new UnityPipeline(EditorUserBuildSettings.activeBuildTarget)));

        public string NameOf(string file)
        {
            if (!_names.TryGetValue(file, out string name)) _names[file] = name = AssetDatabase.GUIDToAssetPath(file);
            return name;
        }

        public FileKind KindOf(string file)
        {
            if (!_kinds.TryGetValue(file, out var kind)) _kinds[file] = kind = FindKind(NameOf(file));
            return kind;
        }

        private static FileKind FindKind(string path)
        {
            // Unity's pipeline packs what exists on the disk. The parts of Unity have a path, but there is no file.
            if (!File.Exists(path) || path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) return FileKind.Unplaceable;
            var type = AssetDatabase.GetMainAssetTypeAtPath(path);
            if (type == typeof(MonoScript)) return FileKind.Unplaceable;
            if (type == typeof(SceneAsset)) return FileKind.Scene;

            // A CustomRenderTexture is painted by a material, so it stays with the materials.
            bool isMedia = type == typeof(AudioClip) || type == typeof(Sprite) || type == typeof(SpriteAtlas) ||
                           (typeof(Texture).IsAssignableFrom(type) && type != typeof(CustomRenderTexture));
            return isMedia ? FileKind.Media : FileKind.Plain;
        }

        public IReadOnlyDictionary<string, IReadOnlyCollection<string>> NeedsOf(IReadOnlyCollection<string> placed)
        {
            var needs = new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.Ordinal);
            if (placed.Count == 0) return needs;

            // The answer depends on which files have a place and not on where it is, so each one is a bundle of its own here.
            var builds = placed.Select(file => new AssetBundleBuild
            {
                assetBundleName = file, assetNames = new[] { NameOf(file) }, addressableNames = new[] { file },
            });
            var found = _pipeline.Ask(builds, withLayout: false).Dependencies;
            foreach (var asset in found.AssetInfo.Where(a => a.Value.includedObjects.Count > 0))
                needs[asset.Key.ToString()] = FilesOf(asset.Value.referencedObjects);
            foreach (var scene in found.SceneInfo) needs[scene.Key.ToString()] = FilesOf(scene.Value.referencedObjects);
            return needs;
        }

        // What Unity makes itself for a build, like the picture of a sprite atlas, is in no file of the project.
        private static List<string> FilesOf(IEnumerable<ObjectIdentifier> objects) =>
            objects.Select(o => o.guid).Distinct().Where(guid => !guid.Empty()).Select(guid => guid.ToString()).ToList();

        /// <summary>The bundles of a plan, as Unity takes them.</summary>
        public List<AssetBundleBuild> ToBuilds(BundlePlan plan) => plan.Bundles.Select(bundle => new AssetBundleBuild
        {
            assetBundleName = bundle.Name,
            assetNames = bundle.Files.Select(f => NameOf(f.File)).ToArray(),
            addressableNames = bundle.Files.Select(f => f.NameInBundle).ToArray(),
        }).ToList();

        /// <summary>What lies in the bundles: after a build what was written, after a plan what would be.</summary>
        public List<PackedPiece> PiecesOf(UnityPipeline.Findings run)
        {
            // Unity makes one part for a bundle, or one for every scene in it. What it makes for such a part itself is the scene.
            var sceneOf = run.Dependencies.SceneInfo.Keys.ToDictionary(scene => run.Layout.AssetToFiles[scene][0], scene => scene.ToString());
            var pieces = new List<PackedPiece>();
            foreach (var part in run.Layout.FileToBundle)
                foreach (var file in run.ContentOf(part.Key).GroupBy(o => o.Object.guid)) // one question for a file with thousands of objects
                {
                    string id = file.Key.ToString();
                    if (HasFile(file.Key)) Add(KindOf(id) == FileKind.Unplaceable ? "" : id, NameOf(id), file.Sum(o => o.Size));
                    else
                        foreach (var (thing, size) in file)
                            if (!IsMadeByUnity(thing)) Add("", NameInUnity(thing), size);
                            else if (sceneOf.TryGetValue(part.Key, out string scene)) Add(scene, NameOf(scene), size);
                            // In a bundle of files it is the table of contents.

                    void Add(string placeable, string name, long size) =>
                        pieces.Add(new PackedPiece { Bundle = part.Value, File = placeable, Name = name, Size = size });
                }
            return pieces;
        }

        /// <summary>What Unity has left out of the bundles although a file needs it. There should be nothing.</summary>
        public List<LackingPiece> LackingOf(UnityPipeline.Findings run) => run.Lacking().Select(l => new LackingPiece
        {
            File = l.File.ToString(),
            Name = HasFile(l.Object.guid) ? NameOf(l.Object.guid.ToString()) : NameInUnity(l.Object),
        }).ToList();

        private bool HasFile(GUID guid) => !guid.Empty() && File.Exists(NameOf(guid.ToString()));

        private static bool IsMadeByUnity(ObjectIdentifier thing) =>
            thing.guid.Empty() && thing.filePath.StartsWith("temp:", StringComparison.Ordinal);

        private static string NameInUnity(ObjectIdentifier part)
        {
            var loaded = ObjectIdentifier.ToObject(part);
            return loaded ? $"{loaded.GetType().Name} '{loaded.name}' of Unity" : $"object {part.localIdentifierInFile} of {part.filePath}";
        }
    }
}
