using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace PFound.ContentDelivery.Editor
{
    /// <summary>Editor entry points for the content build. Gathers <see cref="AssetGroup"/>s and applies a build scope.</summary>
    public static class ContentDeliveryMenu
    {
        [MenuItem("PFound/Content Delivery/Build Content (All Groups)")]
        public static void BuildAllGroups() => BuildWithScope(BuildScope.AllGroups);

        /// <summary>Shows in which bundle every file would lie, without a build.</summary>
        [MenuItem("PFound/Content Delivery/Plan Content (All Groups, No Build)")]
        public static void PlanAllGroups()
        {
            string list = Path.Combine(CatalogEditorBuildRunner.OutputDirectory, "content-plan.txt");
            Directory.CreateDirectory(CatalogEditorBuildRunner.OutputDirectory);
            File.WriteAllText(list, BundleBuildPipeline.Plan(LoadAllGroups()).ToText());
            EditorUtility.OpenWithDefaultApp(list);
        }

        /// <summary>Gathers all groups, narrows them to <paramref name="scope"/>, and builds for the active target.</summary>
        public static void BuildWithScope(BuildScope scope)
        {
            var selected = scope == BuildScope.OnlySelected ? SelectedGroups() : null;
            var groups = BuildScopeFilter.Apply(LoadAllGroups(), scope, selected);
            if (groups.Count == 0)
            {
                Debug.LogWarning($"[ContentDelivery] No AssetGroup in scope {scope} — nothing to build.");
                return;
            }

            var report = BundleBuildPipeline.Build(groups, CatalogEditorBuildRunner.OutputDirectory);

            // Post-process: a JSON build report next to the published bundles, with what still lies in more than one bundle.
            var copies = report.Layout.Copies
                .Select(c => new DuplicateDependency { Asset = c.Name, Bundles = c.Bundles.ToArray() }).ToList();
            string reportPath = ContentBuildReportExporter.Write(report, copies, report.PublishDirectory);

            Debug.Log($"[ContentDelivery] Built {report.BundleCount} bundle(s) [{scope}] → {report.PublishDirectory}\nReport: {reportPath}\n" +
                      $"Where every file lies: {report.LayoutTextFile}\n" +
                      "(Raw bundle build — no catalog file is staged here; run App Build to produce the shipped .lzma catalog.)");
        }

        /// <summary>The <see cref="AssetGroup"/>s currently selected in the Project window.</summary>
        private static HashSet<AssetGroup> SelectedGroups()
        {
            var set = new HashSet<AssetGroup>();
            foreach (var g in Selection.GetFiltered<AssetGroup>(SelectionMode.Assets)) set.Add(g);
            return set;
        }

        /// <summary>All <see cref="AssetGroup"/> assets in the project.</summary>
        public static List<AssetGroup> LoadAllGroups()
        {
            var groups = new List<AssetGroup>();
            foreach (string guid in AssetDatabase.FindAssets("t:" + nameof(AssetGroup)))
            {
                var group = AssetDatabase.LoadAssetAtPath<AssetGroup>(AssetDatabase.GUIDToAssetPath(guid));
                if (group != null) groups.Add(group);
            }
            return groups;
        }
    }
}
