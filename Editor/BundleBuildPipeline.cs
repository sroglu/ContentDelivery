using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Pipeline;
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
        public ContentLayout Layout;      // where every file lies and which bundle needs which
        public string LayoutTextFile;     // the same as text for a person
    }

    /// <summary>
    /// Orchestrates a content build on the Scriptable Build Pipeline (<see cref="ContentPipeline"/>): decides in which
    /// bundle every file of the <see cref="AssetGroup"/>s lies (<see cref="BundlePlanner"/>), turns that into
    /// AssetBundles, content-addresses each output by its hash (so the remote object name and the cache file name are
    /// the hash), and emits the runtime catalog JSON. Bundle dependency edges come from SBP's per-bundle results; the
    /// runtime walks the closure. SBP gives deterministic hashes, an incremental build cache, and per-object
    /// WriteResults, from which the <see cref="ContentLayout"/> of the report is made. Editor-only.
    /// </summary>
    public static class BundleBuildPipeline
    {
        /// <summary>Builds for the active editor build target into <paramref name="outputDirectory"/>.</summary>
        public static ContentBuildReport Build(IReadOnlyList<AssetGroup> groups, string outputDirectory) =>
            Build(groups, outputDirectory, EditorUserBuildSettings.activeBuildTarget);

        /// <summary>
        /// Says where every file of these groups would lie, without packing them, so a game can check its groups in a test.
        /// Stops at the same mistakes as a build. Like a build it saves all open changes of assets, and Unity can unload the
        /// groups meanwhile: load them again before they are used once more.
        /// </summary>
        /// <exception cref="ContentDeliveryException">The groups cannot be built. The message says what to do.</exception>
        public static ContentLayout Plan(IReadOnlyList<AssetGroup> groups, BuildTarget target)
        {
            if (groups == null) throw new System.ArgumentNullException(nameof(groups));

            var pipeline = new UnityPipeline(target);
            var files = new ProjectFiles(pipeline);
            BundlePlan plan = BundlePlanner.Make(ProjectFiles.Read(groups), files);
            return LayoutOf(plan, files, pipeline.Ask(files.ToBuilds(plan), withLayout: true));
        }

        /// <summary>Plans for the active editor build target.</summary>
        public static ContentLayout Plan(IReadOnlyList<AssetGroup> groups) =>
            Plan(groups, EditorUserBuildSettings.activeBuildTarget);

        private static ContentLayout LayoutOf(BundlePlan plan, ProjectFiles files, UnityPipeline.Findings run) =>
            new ContentLayout(plan, files, files.PiecesOf(run), files.LackingOf(run));

        /// <param name="hasher">
        /// Content hasher for bundle naming; null = xxHash3 (the runtime default). The runtime verifies with the
        /// same algorithm, so this MUST match what the consuming app constructs its source with.
        /// </param>
        /// <param name="compression">
        /// Transfer compression for the stored objects of Remote bundles. <c>Lzma</c> (default) builds bundles
        /// uncompressed (so our LZMA is effective) then LZMA-compresses each — smaller downloads than Unity's LZ4; the
        /// runtime decompresses. <c>None</c> keeps Unity's LZ4 chunk compression and stores the bundle as-is. Local
        /// bundles are always <c>None</c>: nobody downloads them, and <see cref="ContentCatalogService"/> opens them
        /// where they lie.
        /// </param>
        /// <param name="isOffline">
        /// For an app without a server: every bundle is Local, whatever its group says. Each file lies in the same bundle as in
        /// a build for a server.
        /// </param>
        public static ContentBuildReport Build(
            IReadOnlyList<AssetGroup> groups, string outputDirectory, BuildTarget target,
            Core.IContentHasher hasher = null, Core.BundleCompression compression = Core.BundleCompression.Lzma, bool isOffline = false)
        {
            if (groups == null) throw new System.ArgumentNullException(nameof(groups));
            if (string.IsNullOrEmpty(outputDirectory)) throw new System.ArgumentException("Output directory required.", nameof(outputDirectory));
            hasher = hasher ?? new XxHash3ContentHasher();

            // Everything is read from the groups before the first run of Unity's pipeline, which can unload them.
            var planGroups = ProjectFiles.Read(groups);
            var addresses = CollectAddresses(groups);
            var pipeline = new UnityPipeline(target);
            var files = new ProjectFiles(pipeline);
            BundlePlan plan = BundlePlanner.Make(planGroups, files);
            if (isOffline) foreach (var bundle in plan.Bundles) bundle.Local = true;

            // Empty, because a file of an earlier build can have the name of a folder in this one.
            string staging = Path.Combine(outputDirectory, "staging");
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            Directory.CreateDirectory(staging);

            // For our-LZMA we want raw (Uncompressed) bundles so the LZMA pass has uncompressed bytes to work on;
            // for None we keep SBP's LZ4 archive and store the bundle as-is.
            var compressionOf = plan.Bundles.ToDictionary(b => b.Name, b => b.Local ? Core.BundleCompression.None : compression);
            var written = pipeline.Write(files.ToBuilds(plan), staging,
                name => compressionOf[name] == Core.BundleCompression.Lzma ? BuildCompression.Uncompressed : BuildCompression.LZ4);
            var layout = LayoutOf(plan, files, written);
            foreach (var bundle in layout.Bundles.Where(b => b.RemoteNeeds.Count > 0))
                Debug.LogWarning($"[ContentDelivery] '{bundle.Name}' lies in the app and does not open without the server, because it " +
                                 $"needs {string.Join(", ", bundle.RemoteNeeds)}. The list says which files are the reason.");

            // Stored object per bundle = the bytes we content-address, transfer and cache: the raw bundle, or its
            // LZMA. Hash the STORED bytes (that is what the runtime downloads + verifies).
            var built = new List<CatalogBuilder.BuiltBundle>(plan.Bundles.Count);
            var storedBytes = new Dictionary<string, byte[]>(plan.Bundles.Count);
            foreach (var bundle in plan.Bundles)
            {
                string name = bundle.Name;
                byte[] raw = File.ReadAllBytes(Path.Combine(staging, name));
                byte[] stored = compressionOf[name] == Core.BundleCompression.Lzma ? CompressionCodecs.Default.Compress(raw) : raw;
                storedBytes[name] = stored;
                built.Add(new CatalogBuilder.BuiltBundle
                {
                    Name = name,
                    Hash = hasher.Compute(stored),                 // the transferred/cached-blob hash
                    SizeBytes = stored.Length,
                    UncompressedHash = hasher.Compute(raw),        // names the 1× decompressed cache file at runtime
                    // Unity sorts these by the language of the computer, and the catalog must not depend on that.
                    DirectDependencies = written.Results.BundleInfos[name].Dependencies.OrderBy(d => d, System.StringComparer.Ordinal).ToArray(),
                    Local = bundle.Local,
                    Compression = compressionOf[name],
                });
            }

            var bundleOf = plan.Bundles.SelectMany(b => b.Files).Where(f => f.HasAddress).ToDictionary(f => f.NameInBundle, f => f.Bundle.Name);
            for (int i = 0; i < addresses.Count; i++)
            {
                var record = addresses[i];
                record.Bundle = bundleOf[record.Address];
                addresses[i] = record;
            }

            // Content-derived catalog version: a digest of all bundle hashes, so the version changes iff any
            // bundle content changes (deterministic, no timestamp). The runtime compares it to decide a re-pull.
            string version = Catalog.ComputeContentHash(built.Select(bundle => bundle.Hash), hasher);

            var packs = plan.Bundles.Where(b => !string.IsNullOrEmpty(b.Group.Pack))
                .GroupBy(b => b.Group.Pack).OrderBy(p => p.Key, System.StringComparer.Ordinal)
                .Select(p => new CatalogBuilder.PackRecord { Name = p.Key, Bundles = p.Select(b => b.Name).ToArray() }).ToList();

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

            layout.SetStored(entries);
            string layoutText = Path.Combine(outputDirectory, "content-" + ContentPlatform.EditorPlatformFolder(target) + ".txt");
            File.WriteAllText(layoutText, layout.ToText());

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
                Layout = layout,
                LayoutTextFile = layoutText,
            };
        }

        // The lines of the catalog: by group, and in a group in the order of its author. Their bundle comes from the plan.
        private static List<CatalogBuilder.AddressRecord> CollectAddresses(IReadOnlyList<AssetGroup> groups)
        {
            var addresses = new List<CatalogBuilder.AddressRecord>();
            foreach (var group in groups.OrderBy(g => g.ResolveBundleName(), System.StringComparer.Ordinal))
                foreach (var e in group.Entries)
                    addresses.Add(new CatalogBuilder.AddressRecord { Address = e.Address, Phase = (int)group.Phase, Labels = e.Labels?.ToArray() });
            return addresses;
        }

        /// <summary>Bundle id for a separately-packed asset; shared by the build and the catalog so they agree.</summary>
        public static string PerAssetBundleName(string groupBundle, string address) => groupBundle + "/" + address;
    }
}
