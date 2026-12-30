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
    /// of the app (<see cref="ContentPlatform.GetEmbeddedAssetBundlePath"/>) that the runtime reads: the Local
    /// bundles, the catalog under the config's file name, and the embedded-catalog pointer file
    /// (<see cref="AssetBundleLayout.EmbeddedCatalogPointerFileName"/>).
    /// The <see cref="CatalogEditorConfig.OfflineBuild"/> switch makes every bundle Local, so the app has all of them inside, and
    /// nothing is published. Without it every bundle is published. Editor-only.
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

            BuildTarget target = config.BuildPlatform.ToBuildTarget();
            var report = KeepThrough(ref config, () =>
                BundleBuildPipeline.Build(groups, OutputDirectory, target, hasher: null, isOffline: config.OfflineBuild));

            Catalog parsed = CatalogJson.Parse(report.CatalogJson);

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

            StagePackage(report, catalog, config, ContentPlatform.GetEmbeddedAssetBundlePath(config.PlatformFolder()));
            DeleteWhatEarlierVersionsLeft();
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

        /// <summary>Publishes a prior online build via an app-provided uploader.</summary>
        public static async System.Threading.Tasks.Task UploadAsync(CatalogEditorConfig config, ICdnUploader uploader, string publishDirectory)
        {
            if (config.OfflineBuild) { Debug.Log("[ContentDelivery] OfflineBuild — nothing to upload."); return; }
            await CdnUpload.UploadPublishDirectoryAsync(uploader, publishDirectory);
        }

        /// <summary>
        /// Removes the staged embedded package for a platform (bundles + catalog + pointer), and what earlier versions of this
        /// library have left in the app.
        /// </summary>
        public static void ClearEmbedded(string platformFolder)
        {
            string dir = ContentPlatform.GetEmbeddedAssetBundlePath(platformFolder);
            DeleteFolder(dir);
            DeleteWhatEarlierVersionsLeft();
            AssetDatabase.Refresh();
            Debug.Log($"[ContentDelivery] Cleared embedded package: {dir}");
        }

        // They put the Local bundles right into the folder of this library, and once more into a package for each platform beside
        // it. Nobody opens these any more, and every app would take them along. The pointer shows that a package is ours.
        private static void DeleteWhatEarlierVersionsLeft()
        {
            string content = ContentDeliveryPaths.StreamingAssetsContentDirectory;
            if (Directory.Exists(content)) FolderSweep.KeepOnly(content, new HashSet<string> { AssetBundleLayout.AssetBundlesFolder });

            string packages = Path.Combine(Application.streamingAssetsPath, AssetBundleLayout.AssetBundlesFolder);
            if (!Directory.Exists(packages)) return;
            foreach (string package in Directory.GetDirectories(packages))
                if (File.Exists(Path.Combine(package, AssetBundleLayout.EmbeddedCatalogPointerFileName))) DeleteFolder(package);
        }

        // With its .meta, otherwise Unity makes the folder again.
        private static void DeleteFolder(string folder)
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            string meta = folder + ".meta";
            if (File.Exists(meta)) File.Delete(meta);
        }

        // ----- staging -----

        /// <summary>
        /// Makes <paramref name="embeddedDir"/> the package inside of the app: the bundles of
        /// this build that ship, the single binary .lzma catalog, its pointer, and nothing else. Online, the same catalog
        /// also goes into the publish/CDN dir. A bundle that ships and was not built stops this, before anything of the
        /// last package is deleted: otherwise only the app would miss it. So does a catalog that no app would take from the
        /// server.
        /// </summary>
        internal static void StagePackage(ContentBuildReport report, Catalog catalog, CatalogEditorConfig config, string embeddedDir)
        {
            // ONE catalog file, produced HERE — the single catalog-file producer for the whole pipeline. PFound binary
            // form, LZMA-compressed, named with its content hash last: catalog_<gameId>_v<ver>_b<build>_<dev|prod>_<hash>.lzma.
            // The SAME bytes go to the embedded package AND (online) the publish/CDN dir, so no .json catalog exists
            // anywhere. Runtime reads it via CatalogCodec (auto-detects LZMA → PFCB binary).
            byte[] stored = CompressionCodecs.Default.Compress(CatalogBinary.Write(catalog));
            string catalogFileName = config.CatalogFileName(new XxHash3ContentHasher().Compute(stored));

            var shipped = new List<string>();
            foreach (var bundle in catalog.AllBundles)
            {
                if (!bundle.Local) continue;

                string file = AssetBundleLayout.NameInTheApp(bundle), built = Path.Combine(report.AppDirectory, file);
                if (!File.Exists(built)) throw new FileNotFoundException($"The build has no file of the Local bundle '{bundle.Name}': '{built}'.", built);
                shipped.Add(file);
            }

            // Opened as an app opens it. An app only says in its log that a catalog is wrong, and goes on with the one inside of it.
            CatalogCodec.DecodeChecked(stored, catalogFileName, new XxHash3ContentHasher(), CatalogJson.ParseUtf8);

            // Bundles and catalogs are named after their content, so a build does not overwrite the files of the one before.
            // Left here, all of them would be shipped with the app, for nobody.
            Directory.CreateDirectory(embeddedDir);
            FolderSweep.KeepOnly(embeddedDir, new HashSet<string>(shipped) { catalogFileName, AssetBundleLayout.EmbeddedCatalogPointerFileName });
            foreach (string file in shipped)
                File.Copy(Path.Combine(report.AppDirectory, file), Path.Combine(embeddedDir, file), overwrite: true);

            // The catalog + a bare-name pointer the embedded reader consumes.
            File.WriteAllBytes(Path.Combine(embeddedDir, catalogFileName), stored);
            File.WriteAllText(Path.Combine(embeddedDir, AssetBundleLayout.EmbeddedCatalogPointerFileName), catalogFileName);

            // Publish/CDN dir (online only): the SAME single .lzma catalog beside the bundles, plus the remote
            // pointers naming it — so the runtime resolver discovers the catalog by name (RemoteCatalogPointerReader),
            // never having to predict the hash-stamped file name. A ContentSession asks for the pointer of its version, the
            // older ways to start ask for the general one.
            if (!config.OfflineBuild && !string.IsNullOrEmpty(report.PublishDirectory))
            {
                Directory.CreateDirectory(report.PublishDirectory);
                File.WriteAllBytes(Path.Combine(report.PublishDirectory, catalogFileName), stored);
                foreach (string pointer in new[]
                         {
                             AssetBundleLayout.RemoteCatalogPointerFileNameFor(config.AppVersion()), AssetBundleLayout.RemoteCatalogPointerFileName,
                         })
                    File.WriteAllText(
                        Path.Combine(report.PublishDirectory, pointer), $"{AssetBundleLayout.CatalogFileNameKey}={catalogFileName}");
            }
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
