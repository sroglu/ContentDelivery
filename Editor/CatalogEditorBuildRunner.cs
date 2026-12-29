using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using PFound.Compression;
using PFound.ContentDelivery.Core;

namespace PFound.ContentDelivery.Editor
{
    /// <summary>
    /// One-click Build / Clear for the app-driven content package, driven by a <see cref="CatalogEditorConfig"/>.
    /// It reuses the existing <see cref="BundleBuildPipeline"/> (SBP) for the heavy build, then stages the package inside
    /// of the app (<see cref="ContentPlatform.GetEmbeddedAssetBundlePath"/>) that the runtime reads: the build-embedded
    /// bundles, the catalog under the config's file name, and the embedded-catalog pointer file
    /// (<see cref="AssetBundleLayout.EmbeddedCatalogPointerFileName"/>).
    /// The <see cref="CatalogEditorConfig.OfflineBuild"/> switch forces every bundle Local (uncompressed so
    /// it is directly <c>LoadFromFile</c>-able) and rewrites the catalog to zero remote entries. Editor-only.
    /// Upload is delegated to an app-provided <see cref="ICdnUploader"/> (the config's index selects which).
    /// </summary>
    public static class CatalogEditorBuildRunner
    {
        private const string OutputFolderName = "ContentBuild";

        /// <summary>The raw build output directory (<c>&lt;projectRoot&gt;/ContentBuild</c>) — bundles + catalog before staging.</summary>
        public static string OutputDirectory => Path.Combine(Directory.GetParent(Application.dataPath).FullName, OutputFolderName);

        [MenuItem("PFound/Content Delivery/App Build (from Catalog Editor Config)")]
        public static void BuildFromConfigMenu()
        {
            var config = FindConfig();
            if (config == null)
            {
                Debug.LogWarning("[ContentDelivery] No CatalogEditorConfig asset found — create one (PFound/Content Delivery/Catalog Editor Config).");
                return;
            }
            Build(config);
        }

        [MenuItem("PFound/Content Delivery/App Clear Embedded Package")]
        public static void ClearEmbeddedMenu()
        {
            var config = FindConfig();
            string platform = config != null ? config.PlatformFolder() : ContentPlatform.ActivePlatformFolder();
            ClearEmbedded(platform);
        }

        /// <summary>Builds content per <paramref name="config"/> (all project groups) and stages the embedded package.</summary>
        public static ContentBuildReport Build(CatalogEditorConfig config)
        {
            var groups = GatherGroups(config);
            return Build(config, groups);
        }

        /// <summary>Builds an EXPLICIT group set (the manifest is the caller); config supplies platform/env/offline.</summary>
        public static ContentBuildReport Build(CatalogEditorConfig config, IReadOnlyList<AssetGroup> groups)
        {
            // Production drops dev-only groups (AssetGroup.ExcludeInProduction) HERE — the single choke, so BOTH the
            // manifest build and the raw Build(config) / App Build menu honor config.Mode uniformly (dev-only content
            // never leaks into a production build regardless of which entry point ran).
            if (groups != null && config.Mode == BuildMode.Production)
                groups = BuildScopeFilter.Apply(groups, BuildScope.ExcludeInProd);

            if (groups == null || groups.Count == 0)
            {
                Debug.LogWarning("[ContentDelivery] No groups to build.");
                return default;
            }

            // Offline packages must be directly loadable from StreamingAssets, so build UNCOMPRESSED (Unity LZ4);
            // online builds keep the LZMA transfer form the runtime decompresses into its cache.
            var compression = config.OfflineBuild ? BundleCompression.None : BundleCompression.Lzma;

            BuildTarget target = config.BuildPlatform.ToBuildTarget();
            var report = KeepThrough(ref config, () =>
                BundleBuildPipeline.Build(groups, OutputDirectory, target, hasher: null, compression: compression));

            // Offline forces every bundle Local (the offline catalog has zero remote entries); otherwise the
            // pipeline's catalog passes through.
            Catalog parsed = CatalogJson.Parse(report.CatalogJson);
            if (config.OfflineBuild) parsed = ForceAllLocal(parsed);

            // The number is a part of the catalog's name, so it is settled before anything is named. Normally it is one more
            // than the last, and an app takes this catalog for the newer one. With ReuseLastBuildNumber it stays the same, and
            // only the hash at the end of the name tells the builds apart.
            config.CommitBuildNumber(config.ResolveNextBuildNumber());

            // ONE SOURCE: the catalog's content metadata is filled from the SAME config values that compose the file
            // name (CatalogFileName) — so the name tokens and the content fields can never disagree.
            Catalog catalog = new Catalog(
                parsed.AllBundles, parsed.AllAssets, parsed.ContentHash, parsed.AllPacks,
                appVersion: config.AppVersion(), buildNumber: config.CatalogBuildNumber,
                platform: config.PlatformFolder(), mode: config.ModeToken());

            StagePackage(report, catalog, config);

            AssetDatabase.Refresh();
            string mode = config.Mode == BuildMode.Production ? "prod" : "dev";
            Debug.Log($"[ContentDelivery] Built {report.BundleCount} bundle(s) [{groups.Count} group(s), {mode}, {(config.OfflineBuild ? "OFFLINE" : "online")}] → embedded {config.PlatformFolder()}.");
            return report;
        }

        /// <summary>
        /// Runs <paramref name="step"/> and hands <paramref name="config"/> back as it was before. A bundle build can unload
        /// every asset that only a local variable holds, the config too (seen in batch mode), and leaves a destroyed object.
        /// So the config is taken from its file again. The file is written first, because a script may have changed the
        /// config in memory only: an offline build would go on as an online one.
        /// </summary>
        internal static T KeepThrough<T>(ref CatalogEditorConfig config, Func<T> step)
        {
            string path = AssetDatabase.GetAssetPath(config);
            EditorUtility.SetDirty(config);
            AssetDatabase.SaveAssetIfDirty(config);
            T result = step();
            if (!config) config = AssetDatabase.LoadAssetAtPath<CatalogEditorConfig>(path);
            return result;
        }

        /// <summary>Publishes the online (remote) portion of a prior build via an app-provided uploader.</summary>
        public static async System.Threading.Tasks.Task UploadAsync(CatalogEditorConfig config, ICdnUploader uploader, string publishDirectory)
        {
            if (config.OfflineBuild) { Debug.Log("[ContentDelivery] OfflineBuild — nothing to upload."); return; }
            await CdnUpload.UploadPublishDirectoryAsync(uploader, publishDirectory);
        }

        /// <summary>Removes the staged embedded package for a platform (bundles + catalog + pointer).</summary>
        public static void ClearEmbedded(string platformFolder)
        {
            string dir = ContentPlatform.GetEmbeddedAssetBundlePath(platformFolder);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            string meta = dir + ".meta";
            if (File.Exists(meta)) File.Delete(meta);
            AssetDatabase.Refresh();
            Debug.Log($"[ContentDelivery] Cleared embedded package: {dir}");
        }

        // ----- staging -----

        /// <summary>
        /// Makes the folder in which the pipeline has put the Local bundles the package inside of the app: the bundles of
        /// this build that ship, the single binary .lzma catalog, its pointer, and nothing else. Online, the same catalog
        /// also goes into the publish/CDN dir. A bundle that ships and is not there stops the build, before anything of the
        /// last one is deleted: otherwise only the app would miss it.
        /// </summary>
        internal static void StagePackage(ContentBuildReport report, Catalog catalog, CatalogEditorConfig config)
        {
            string embeddedDir = report.StreamingAssetsDirectory;
            Directory.CreateDirectory(embeddedDir);

            // ONE catalog file, produced HERE — the single catalog-file producer for the whole pipeline. PFound binary
            // form, LZMA-compressed, named with its content hash last: catalog_<gameId>_v<ver>_b<build>_<dev|prod>_<hash>.lzma.
            // The SAME bytes go to the embedded package AND (online) the publish/CDN dir, so no .json catalog exists
            // anywhere. Runtime reads it via CatalogCodec (auto-detects LZMA → PFCB binary).
            byte[] stored = CompressionCodecs.Default.Compress(CatalogBinary.Write(catalog));
            string catalogFileName = config.CatalogFileName(new XxHash3ContentHasher().Compute(stored));

            // Offline every bundle ships with the app, online only the Local ones, which the pipeline has put here already.
            var package = new HashSet<string> { catalogFileName, AssetBundleLayout.EmbeddedCatalogPointerFileName };
            foreach (var entry in report.Bundles)
            {
                if (!entry.Local && !config.OfflineBuild) continue;

                string inside = Path.Combine(embeddedDir, entry.Hash);
                if (!entry.Local) File.Copy(Path.Combine(report.PublishDirectory, entry.Hash), inside, true);
                else if (!File.Exists(inside)) throw new FileNotFoundException($"The Local bundle '{entry.Name}' is not inside of the app: '{inside}'.", inside);
                package.Add(entry.Hash);
            }

            // Bundles and catalogs are named after their content, so a build does not overwrite the files of the one before.
            // Left here, all of them would be shipped with the app, for nobody.
            FolderSweep.KeepOnly(embeddedDir, package);

            // The catalog + a bare-name pointer the embedded reader consumes.
            File.WriteAllBytes(Path.Combine(embeddedDir, catalogFileName), stored);
            File.WriteAllText(Path.Combine(embeddedDir, AssetBundleLayout.EmbeddedCatalogPointerFileName), catalogFileName);

            // Publish/CDN dir (online only): the SAME single .lzma catalog beside the remote bundles, plus a remote
            // pointer naming it — so the runtime resolver discovers the catalog by name (RemoteCatalogPointerReader),
            // never having to predict the hash-stamped file name.
            if (!config.OfflineBuild && !string.IsNullOrEmpty(report.PublishDirectory))
            {
                Directory.CreateDirectory(report.PublishDirectory);
                File.WriteAllBytes(Path.Combine(report.PublishDirectory, catalogFileName), stored);
                File.WriteAllText(
                    Path.Combine(report.PublishDirectory, AssetBundleLayout.RemoteCatalogPointerFileName),
                    $"{AssetBundleLayout.CatalogFileNameKey}={catalogFileName}");
            }
        }

        // Rewrites every bundle as Local — the offline catalog has zero remote entries.
        private static Catalog ForceAllLocal(Catalog catalog)
        {
            var bundles = new List<CatalogBundle>();
            foreach (var b in catalog.AllBundles)
                bundles.Add(new CatalogBundle
                {
                    Name = b.Name, Hash = b.Hash, UncompressedHash = b.UncompressedHash,
                    Dependencies = b.Dependencies, Local = true, Compression = b.Compression,
                });
            return new Catalog(bundles, new List<CatalogAsset>(catalog.AllAssets), catalog.ContentHash, new List<CatalogPack>(catalog.AllPacks));
        }

        // ----- group gathering -----

        private static List<AssetGroup> GatherGroups(CatalogEditorConfig config) => ContentDeliveryMenu.LoadAllGroups();

        private static CatalogEditorConfig FindConfig()
        {
            foreach (string guid in AssetDatabase.FindAssets("t:" + nameof(CatalogEditorConfig)))
            {
                var cfg = AssetDatabase.LoadAssetAtPath<CatalogEditorConfig>(AssetDatabase.GUIDToAssetPath(guid));
                if (cfg != null) return cfg;
            }
            return null;
        }
    }
}
