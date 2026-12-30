using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Content;
using UnityEditor.Build.Pipeline;
using UnityEditor.Build.Pipeline.Interfaces;
using UnityEngine;
using PFound.ContentDelivery.Core;
using PFound.Compression;

namespace PFound.ContentDelivery.Editor
{
    /// <summary>One built bundle's summary line for the build report.</summary>
    public struct BundleReportEntry
    {
        public string Name;
        public string Hash;          // stored (transferred/cached) content hash
        public long StoredSize;      // bytes of the stored object (after our-LZMA, if any)
        public bool Local;           // shipped in StreamingAssets vs uploaded to the CDN
        public string Compression;   // transfer compression of the stored object
    }

    /// <summary>Result of a content build: where the publish-ready files live and the catalog that maps them.</summary>
    public struct ContentBuildReport
    {
        public string PublishDirectory;   // folder of content-addressed REMOTE bundle files, ready to upload
        public string CatalogJson;        // the catalog document IN-MEMORY (no catalog file is written here — the
                                          // config-aware CatalogEditorBuildRunner is the single catalog-file producer)
        public int BundleCount;
        public int LocalBundleCount;      // bundles routed to StreamingAssets (ship in the build)
        public int RemoteBundleCount;     // bundles routed to publish/ (uploaded to the CDN)
        public string StreamingAssetsDirectory; // the folder inside of the app, where Local bundles were written
        public string CatalogVersion;     // content-derived hash stamped into the catalog (its ContentHash)
        public BundleReportEntry[] Bundles; // per-bundle summary (name, hash, stored size, routing)
    }

    /// <summary>
    /// Orchestrates a content build on the Scriptable Build Pipeline (<see cref="ContentPipeline"/>): turns
    /// <see cref="AssetGroup"/>s into AssetBundles, content-addresses each output by its hash (so the remote object
    /// name and the cache file name are the hash), and emits the runtime catalog JSON. Bundle dependency edges come
    /// from SBP's per-bundle results; the runtime walks the closure. SBP gives deterministic hashes, an incremental
    /// build cache, and per-object WriteResults (the basis for a later duplicate/waste analyzer). Editor-only.
    /// </summary>
    public static class BundleBuildPipeline
    {
        /// <summary>Builds for the active editor build target into <paramref name="outputDirectory"/>.</summary>
        public static ContentBuildReport Build(IReadOnlyList<AssetGroup> groups, string outputDirectory) =>
            Build(groups, outputDirectory, EditorUserBuildSettings.activeBuildTarget);

        /// <param name="hasher">
        /// Content hasher for bundle naming; null = xxHash3 (the runtime default). The runtime verifies with the
        /// same algorithm, so this MUST match what the consuming app constructs its source with.
        /// </param>
        /// <param name="compression">
        /// Transfer compression for the stored objects. <c>Lzma</c> (default) builds bundles uncompressed (so our
        /// LZMA is effective) then LZMA-compresses each — smaller downloads than Unity's LZ4; the runtime
        /// decompresses. <c>None</c> keeps Unity's LZ4 chunk compression and stores the bundle as-is.
        /// </param>
        /// <exception cref="ContentDeliveryException">Two bundles would have the same name, or Unity cannot build them.</exception>
        public static ContentBuildReport Build(
            IReadOnlyList<AssetGroup> groups, string outputDirectory, BuildTarget target,
            Core.IContentHasher hasher = null, Core.BundleCompression compression = Core.BundleCompression.Lzma)
        {
            if (groups == null) throw new System.ArgumentNullException(nameof(groups));
            if (string.IsNullOrEmpty(outputDirectory)) throw new System.ArgumentException("Output directory required.", nameof(outputDirectory));
            hasher = hasher ?? new XxHash3ContentHasher();

            var builds = new List<AssetBundleBuild>();
            var addresses = new List<CatalogBuilder.AddressRecord>();
            var bundleLocal = new Dictionary<string, bool>();
            var packMembers = new Dictionary<string, List<string>>(); // pack name → produced bundle names
            CollectBuilds(groups, builds, addresses, bundleLocal, packMembers);

            string staging = Path.Combine(outputDirectory, "staging");
            Directory.CreateDirectory(staging);

            // For our-LZMA we want raw (Uncompressed) bundles so the LZMA pass has uncompressed bytes to work on;
            // for None we keep SBP's LZ4 archive and store the bundle as-is.
            var buildParams = new BundleBuildParameters(target, BuildPipeline.GetBuildTargetGroup(target), staging)
            {
                BundleCompression = compression == Core.BundleCompression.Lzma
                    ? BuildCompression.Uncompressed
                    : BuildCompression.LZ4,
            };
            var buildContent = new BundleBuildContent(builds);
            ReturnCode code = ContentPipeline.BuildAssetBundles(buildParams, buildContent, out IBundleBuildResults results);
            if (code < ReturnCode.Success)
                throw new ContentDeliveryException("SBP build failed (" + code + ").");

            // Stored object per bundle = the bytes we content-address, transfer and cache: the raw bundle, or its
            // LZMA. Hash the STORED bytes (that is what the runtime downloads + verifies).
            var built = new List<CatalogBuilder.BuiltBundle>(builds.Count);
            var storedBytes = new Dictionary<string, byte[]>(builds.Count);
            for (int i = 0; i < builds.Count; i++)
            {
                string name = builds[i].assetBundleName;
                byte[] raw = File.ReadAllBytes(Path.Combine(staging, name));
                byte[] stored = compression == Core.BundleCompression.Lzma ? CompressionCodecs.Default.Compress(raw) : raw;
                storedBytes[name] = stored;
                built.Add(new CatalogBuilder.BuiltBundle
                {
                    Name = name,
                    Hash = hasher.Compute(stored),                 // the transferred/cached-blob hash
                    SizeBytes = stored.Length,
                    UncompressedHash = hasher.Compute(raw),        // names the 1× decompressed cache file at runtime
                    DirectDependencies = results.BundleInfos[name].Dependencies,
                    Local = bundleLocal.TryGetValue(name, out bool local) && local,
                    Compression = compression,
                });
            }

            // Content-derived catalog version: a digest of all bundle hashes, so the version changes iff any
            // bundle content changes (deterministic, no timestamp). The runtime compares it to decide a re-pull.
            string version = Catalog.ComputeContentHash(built.Select(bundle => bundle.Hash), hasher);

            var packs = new List<CatalogBuilder.PackRecord>(packMembers.Count);
            foreach (var kv in packMembers)
                packs.Add(new CatalogBuilder.PackRecord { Name = kv.Key, Bundles = kv.Value.ToArray() });

            string catalogJson = CatalogBuilder.ToJson(addresses, built, packs, version);

            // Publish (remote origin / CDN): only Remote bundles need uploading. Local bundles ship in the build, so they
            // go straight into the folder the app reads them from; written anywhere else first, they would ship twice.
            string publish = Path.Combine(outputDirectory, "publish");
            if (Directory.Exists(publish)) Directory.Delete(publish, true);
            Directory.CreateDirectory(publish);

            string insideApp = ContentPlatform.GetEmbeddedAssetBundlePath(ContentPlatform.EditorPlatformFolder(target));

            int localCount = 0, remoteCount = 0;
            var entries = new BundleReportEntry[built.Count];
            for (int i = 0; i < built.Count; i++)
            {
                byte[] stored = storedBytes[built[i].Name];
                string dest = built[i].Local ? insideApp : publish;
                Directory.CreateDirectory(dest);
                File.WriteAllBytes(Path.Combine(dest, built[i].Hash), stored);
                if (built[i].Local) localCount++; else remoteCount++;
                entries[i] = new BundleReportEntry
                {
                    Name = built[i].Name,
                    Hash = built[i].Hash,
                    StoredSize = stored.Length,
                    Local = built[i].Local,
                    Compression = built[i].Compression.ToString(),
                };
            }

            // The catalog FILE is deliberately NOT written here. The config-aware CatalogEditorBuildRunner is the SINGLE
            // producer of the shipped catalog — one binary .lzma with a config-derived name — for both the embedded
            // package and the publish/CDN dir. This pipeline hands back the catalog DATA (catalogJson) in-memory only,
            // so there is never a stray catalog.json on disk (embedded OR remote).
            AssetDatabase.Refresh();

            return new ContentBuildReport
            {
                PublishDirectory = publish,
                CatalogJson = catalogJson,
                BundleCount = built.Count,
                LocalBundleCount = localCount,
                RemoteBundleCount = remoteCount,
                StreamingAssetsDirectory = insideApp,
                CatalogVersion = version,
                Bundles = entries,
            };
        }

        private static void CollectBuilds(
            IReadOnlyList<AssetGroup> groups, List<AssetBundleBuild> builds,
            List<CatalogBuilder.AddressRecord> addresses, Dictionary<string, bool> bundleLocal,
            Dictionary<string, List<string>> packMembers)
        {
            string sameNames = string.Join("\n", FindSameNames(groups));
            if (sameNames.Length > 0) throw new ContentDeliveryException(sameNames);

            foreach (var group in groups)
                foreach (var (name, entries) in BundlesOf(group))
                {
                    builds.Add(new AssetBundleBuild
                    {
                        assetBundleName = name,
                        assetNames = entries.Select(entry => AssetDatabase.GetAssetPath(entry.Asset)).ToArray(),
                        addressableNames = entries.Select(entry => entry.Address).ToArray(),
                    });
                    foreach (var entry in entries)
                        addresses.Add(new CatalogBuilder.AddressRecord { Address = entry.Address, Bundle = name, Phase = (int)group.Phase, Labels = entry.Labels?.ToArray() });
                    bundleLocal[name] = group.Distribution == DistributionMode.Local;
                    AddToPack(packMembers, group.Pack, name);
                }
        }

        /// <summary>
        /// A sentence for each bundle that would get the name of another one. Unity would make one bundle of the two. Only one of
        /// their groups could then say whether it ships with the app, and the catalog would name one bundle less than its hash is
        /// made of, so no app would take it from the server.
        /// </summary>
        internal static IEnumerable<string> FindSameNames(IEnumerable<AssetGroup> groups)
        {
            // "Forest" and "forest" are the same file on many disks.
            var groupOf = new Dictionary<string, AssetGroup>(System.StringComparer.OrdinalIgnoreCase);
            foreach (var group in groups)
                foreach (var (name, _) in BundlesOf(group))
                    if (!groupOf.TryGetValue(name, out AssetGroup other))
                        groupOf.Add(name, group);
                    else
                        yield return $"Two bundles would have the name '{name}': {Title(other)} and {Title(group)}. " +
                                     (other == group ? "Give one of the two assets another address." : "Give one of the two groups another bundle name.");

            string Title(AssetGroup group) => $"one of the group '{group.name}' ({AssetDatabase.GetAssetPath(group)})";
        }

        // One bundle with all files of the group, or one for each file.
        private static IEnumerable<(string Name, AssetEntry[] Entries)> BundlesOf(AssetGroup group)
        {
            if (group == null || group.Entries == null) yield break;

            string groupBundle = group.ResolveBundleName();
            AssetEntry[] entries = group.Entries.Where(HasContent).ToArray();
            if (group.Packing == BundlePackingMode.PackSeparately)
                foreach (var entry in entries) yield return (PerAssetBundleName(groupBundle, entry.Address), new[] { entry });
            else if (entries.Length > 0)
                yield return (groupBundle, entries);
        }

        // Registers a produced bundle as a member of its group's pack (no-op when the group has no pack; deduped).
        private static void AddToPack(Dictionary<string, List<string>> packMembers, string pack, string bundleName)
        {
            if (string.IsNullOrEmpty(pack)) return;
            if (!packMembers.TryGetValue(pack, out var members))
            {
                members = new List<string>();
                packMembers[pack] = members;
            }
            if (!members.Contains(bundleName)) members.Add(bundleName);
        }

        private static bool HasContent(AssetEntry entry) =>
            entry != null && entry.Asset && !string.IsNullOrEmpty(entry.Address) && !string.IsNullOrEmpty(AssetDatabase.GetAssetPath(entry.Asset));

        /// <summary>Bundle id for a separately-packed asset; shared by the build and the catalog so they agree.</summary>
        public static string PerAssetBundleName(string groupBundle, string address) => groupBundle + "/" + address;
    }
}
