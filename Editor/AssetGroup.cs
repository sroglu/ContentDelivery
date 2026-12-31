using System;
using System.Collections.Generic;
using Sirenix.OdinInspector;
using UnityEngine;

namespace PFound.ContentDelivery.Editor
{
    /// <summary>How a group's content reaches the player. The server has it in both cases, and can bring a newer one.</summary>
    public enum DistributionMode
    {
        /// <summary>
        /// Ships inside of the app, so it is there without a network. An app that does not have the newest one inside downloads
        /// it.
        /// </summary>
        Local = 0,

        /// <summary>Only on the server: every app downloads it.</summary>
        Remote = 1,
    }

    /// <summary>How a group's assets are packed into bundles.</summary>
    public enum BundlePackingMode
    {
        /// <summary>All of the group's assets go into one bundle (fewer files, coarser updates).</summary>
        PackTogether = 0,

        /// <summary>Each asset becomes its own bundle (granular updates, more requests).</summary>
        PackSeparately = 1,
    }

    /// <summary>One addressable asset in a group: the asset and the stable string address callers resolve.</summary>
    [Serializable]
    public sealed class AssetEntry
    {
        [HorizontalGroup(0.5f), HideLabel, Required] public UnityEngine.Object Asset;
        [HorizontalGroup(0.5f), HideLabel, Tooltip("Stable load address (unique in a build).")] public string Address;

        [Tooltip("Free-form tags emitted into the catalog; query them at runtime with Catalog.AssetsWithLabel.")]
        public List<string> Labels = new List<string>();
    }

    /// <summary>
    /// Authoring object for a unit of deliverable content: a set of assets with stable addresses, how they
    /// pack into bundles, their distribution channel, and their load phase. The build pipeline turns groups
    /// into bundles + a JSON catalog; nothing here ships in the player (editor assembly). Odin inspector.
    /// </summary>
    [CreateAssetMenu(menuName = "PFound/Content Delivery/Asset Group", fileName = "AssetGroup")]
    public sealed class AssetGroup : ScriptableObject, IContentAuthoringValidation
    {
        [InfoBox("@AuthoringValidation.Errors(this)", InfoMessageType.Error, "@AuthoringValidation.HasErrors(this)")]
        [InfoBox("@AuthoringValidation.Warnings(this)", InfoMessageType.Warning, "@AuthoringValidation.HasWarnings(this)")]
        [InfoBox("Ready — no authoring issues.", InfoMessageType.Info, "@AuthoringValidation.Ready(this)")]
        [FoldoutGroup("Bundle", expanded: true)]
        [Tooltip("Logical bundle id (also the catalog bundle Name). Defaults to the asset file name when empty.")]
        public string BundleName;

        [FoldoutGroup("Bundle")]
        [Tooltip("The folder of its files on the server, only so that a person finds them there. It can lie in another one, 'Places/Forest', and groups can share one. Empty: a " +
                 "folder of its own with the bundle name. A device does not download anything again because of another folder.")]
        public string Folder;

        [FoldoutGroup("Bundle"), CustomValueDrawer(nameof(DrawDistribution))]
        [Tooltip("Local: ships inside of the app, and is updated from the server like everything else. Remote: only on the server.")]
        public DistributionMode Distribution = DistributionMode.Remote;
        [FoldoutGroup("Bundle"), CustomValueDrawer(nameof(DrawPacking))] public BundlePackingMode Packing = BundlePackingMode.PackTogether;

        [FoldoutGroup("Bundle"), CustomValueDrawer(nameof(DrawPhase))]
        [Tooltip("The preload that downloads this group, unless the app has it inside. What it needs comes along, also a bundle of " +
                 "common files. For a Local group it counts after a change, in the apps that have only the old one.")]
        public AssetPhase Phase = AssetPhase.Standard;

        [FoldoutGroup("Bundle")]
        [Tooltip("Optional content-pack id. Bundles from groups sharing this pack name ship/update as one unit " +
                 "(queried at runtime via Catalog.GetPackClosure). Empty = not part of a pack.")]
        public string Pack;

        [FoldoutGroup("Bundle")]
        [Tooltip("Dev-only group: dropped from a production build (BuildScope.ExcludeInProd). Built normally otherwise.")]
        public bool ExcludeInProduction;

        [FoldoutGroup("Bundle")]
        [Tooltip("The bundle of this group also takes the common files, which have no address and are needed by more than one " +
                 "bundle: a Local group those that Local groups need, a Remote one the others. Only one group of a build can " +
                 "do that. Without it, the build makes the bundles 'shared' and 'shared_local' when it needs them.")]
        public bool CollectsShared;

        [FoldoutGroup("Bundle")]
        [Tooltip("Pictures and sounds go into a second bundle '<name>_media'. After a change of a prefab the app then loads " +
                 "only the small bundle again. Not with PackSeparately.")]
        public bool MediaApart;

        [FoldoutGroup("Entries", expanded: true)]
        [ListDrawerSettings(ShowFoldout = false, ListElementLabelName = nameof(AssetEntry.Address))]
        [Tooltip("Each asset + its stable Address (the load key) + optional Labels.")]
        public List<AssetEntry> Entries = new List<AssetEntry>();

        // Plain enum popups — Odin's enum selector opens a window that MissingMethodExceptions on this Unity
        // version. Every enum dropdown in a ContentDelivery SO goes through CustomValueDrawer + EditorGUILayout.
        DistributionMode DrawDistribution(DistributionMode v, GUIContent l) => (DistributionMode)UnityEditor.EditorGUILayout.EnumPopup(l, v);
        BundlePackingMode DrawPacking(BundlePackingMode v, GUIContent l) => (BundlePackingMode)UnityEditor.EditorGUILayout.EnumPopup(l, v);
        AssetPhase DrawPhase(AssetPhase v, GUIContent l) => (AssetPhase)UnityEditor.EditorGUILayout.EnumPopup(l, v);

        /// <summary>The effective bundle id: <see cref="BundleName"/> or the asset's name when unset.</summary>
        public string ResolveBundleName() => string.IsNullOrEmpty(BundleName) ? name : BundleName;

        /// <summary>Inspector self-validation: what would stop a build of this group alone.</summary>
        public IEnumerable<AuthoringIssue> Validate()
        {
            if (Entries.Count == 0 && !CollectsShared)
                yield return AuthoringIssue.Warning("No entries — this group makes no bundle.");
            foreach (string mistake in ProjectFiles.FindMistakes(new[] { this }))
                yield return AuthoringIssue.Error(mistake);
        }
    }
}
