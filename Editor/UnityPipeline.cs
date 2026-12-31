using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Content;
using UnityEditor.Build.Pipeline;
using UnityEditor.Build.Pipeline.Injector;
using UnityEditor.Build.Pipeline.Interfaces;
using UnityEditor.Build.Pipeline.Tasks;
using UnityEditor.Build.Pipeline.Utilities;
using UnityEditor.Build.Player;
using UnityEditor.Build.Utilities;
using UnityEngine;
using PFound.ContentDelivery.Core;

namespace PFound.ContentDelivery.Editor
{
    /// <summary>
    /// The runs of Unity's Scriptable Build Pipeline that a content build needs: some that only ask which file needs which, and
    /// one that writes the bundles. All of them share Unity's build cache, so a file is only looked at again when it has changed.
    /// With thousands of files even that takes seconds for every run.
    /// </summary>
    internal sealed class UnityPipeline
    {
        /// <summary>The last task of a run: keeps what the tasks before it found out.</summary>
        internal sealed class Findings : IBuildTask
        {
#pragma warning disable 649 // the pipeline fills them
            [InjectContext(ContextUsage.In)] private IDependencyData _dependencies;
            [InjectContext(ContextUsage.In)] private IBundleWriteData _layout;
#pragma warning restore 649

            public IDependencyData Dependencies => _dependencies;
            public IBundleWriteData Layout => _layout;
            public IBundleBuildResults Results;
            public bool IsWritten;

            /// <summary>
            /// The objects in a part of a bundle, with their size: after a build what was written, without one what would be.
            /// </summary>
            public IEnumerable<(ObjectIdentifier Object, long Size)> ContentOf(string part) => IsWritten
                ? Results.WriteResults[part].serializedObjects.Select(o => (o.serializedObject, (long)(o.header.size + o.rawData.size)))
                : Layout.FileToObjects[part].Select(o => (o, 0L));

            /// <summary>What was left out although a file needs it, see <see cref="FindLacking"/>.</summary>
            public IEnumerable<(GUID File, ObjectIdentifier Object)> Lacking()
            {
                var content = Layout.FileToObjects.Keys.ToDictionary(p => p, p => new HashSet<ObjectIdentifier>(ContentOf(p).Select(o => o.Object)));
                return FindLacking(Dependencies, Layout, content).Select(l => (l.File, l.Object));
            }

            int IBuildTask.Version => 1;
            ReturnCode IBuildTask.Run() => ReturnCode.Success;
        }

        /// <summary>
        /// Puts back what Unity takes away too much. Its packing leaves a script or a part of Unity out of a bundle when a file
        /// that is needed there needs it as well, and does not look whether that one still has it. In a chain over three bundles,
        /// or in a ring, nobody has it in the end, and the app gets a null.
        /// </summary>
        private sealed class KeepNeededParts : IBuildTask
        {
#pragma warning disable 649 // the pipeline fills them
            [InjectContext(ContextUsage.In)] private IDependencyData _dependencies;
            [InjectContext] private IBundleWriteData _layout;
#pragma warning restore 649

            int IBuildTask.Version => 1;

            ReturnCode IBuildTask.Run()
            {
                var content = _layout.FileToObjects.ToDictionary(p => p.Key, p => new HashSet<ObjectIdentifier>(p.Value));
                foreach (var (part, _, thing) in FindLacking(_dependencies, _layout, content))
                    if (content[part].Add(thing)) _layout.FileToObjects[part].Add(thing);
                return ReturnCode.Success;
            }
        }

        // Every object that a file needs and that is neither in its own part of a bundle nor in one that this part can reach.
        // Unity calls such a part a file: a bundle has one, or one for every scene in it.
        private static IEnumerable<(string Part, GUID File, ObjectIdentifier Object)> FindLacking(
            IDependencyData dependencies, IBundleWriteData layout, IReadOnlyDictionary<string, HashSet<ObjectIdentifier>> content)
        {
            foreach (var files in layout.AssetToFiles.GroupBy(a => a.Value[0]).OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                var reachable = files.SelectMany(a => a.Value).Distinct().ToList();
                foreach (var file in files.OrderBy(a => a.Key))
                {
                    IEnumerable<ObjectIdentifier> needed = dependencies.SceneInfo.TryGetValue(file.Key, out var scene)
                        ? scene.referencedObjects : dependencies.AssetInfo[file.Key].referencedObjects.AsEnumerable();
                    foreach (var thing in needed)
                    {
                        // These resources of Unity are in every app.
                        if (thing.filePath.Equals(CommonStrings.UnityDefaultResourcePath, StringComparison.OrdinalIgnoreCase)) continue;
                        if (!reachable.Any(p => content[p].Contains(thing))) yield return (files.Key, file.Key, thing);
                    }
                }
            }
        }

        /// <summary>
        /// Lets every bundle have a compression of its own. The one of Unity knows a single one for all. And the bundles do not say
        /// which Unity has made them: otherwise the next patch of Unity gives each of them another name, and every player loads
        /// again what has not changed. Unity does not need it to open a bundle.
        /// </summary>
        private sealed class Parameters : BundleBuildParameters
        {
            private readonly Func<string, BuildCompression> _compressionOf;

            public Parameters(BuildTarget target, string folder, Func<string, BuildCompression> compressionOf)
                : base(target, BuildPipeline.GetBuildTargetGroup(target), folder)
            {
                _compressionOf = compressionOf;
                ContentBuildFlags |= ContentBuildFlags.StripUnityVersion;
            }

            public override BuildCompression GetCompressionForIdentifier(string bundle) => _compressionOf(bundle);
        }

        /// <summary>
        /// Without this, Unity keeps only the first object of every file in its results. The only public switch for it saves
        /// itself into ProjectSettings, so that file is put back as it was.
        /// </summary>
        private sealed class WholeResults : IDisposable
        {
            private const string SettingsFile = "ProjectSettings/ScriptableBuildPipeline.json";
            private readonly bool _wasSlim = ScriptableBuildPipeline.slimWriteResults;
            private readonly bool _hadFile = File.Exists(SettingsFile);
            private readonly string _settings;

            public WholeResults()
            {
                if (_hadFile) _settings = File.ReadAllText(SettingsFile);
                ScriptableBuildPipeline.slimWriteResults = false;
            }

            public void Dispose()
            {
                if (!_wasSlim) return; // nothing was switched
                ScriptableBuildPipeline.slimWriteResults = true;
                if (_hadFile) File.WriteAllText(SettingsFile, _settings);
                else File.Delete(SettingsFile);
            }
        }

        private readonly BuildTarget _target;
        private TypeDB _types; // of the scripts of the player: compiled by the first run and handed on to the others

        public UnityPipeline(BuildTarget target) => _target = target;

        /// <summary>Asks what these files need. With <paramref name="withLayout"/> also what would be packed into which bundle.</summary>
        public Findings Ask(IEnumerable<AssetBundleBuild> builds, bool withLayout)
        {
            var tasks = new List<IBuildTask>
            {
                new SwitchToBuildPlatform(),
                new RebuildSpriteAtlasCache(),
                new BuildPlayerScripts(),
                new CalculateSceneDependencyData(),
                new CalculateCustomDependencyData(),
                new CalculateAssetDependencyData(),
            };
            if (withLayout)
            {
                tasks.Add(new StripUnusedSpriteSources());
                tasks.Add(new GenerateBundlePacking());
                tasks.Add(new KeepNeededParts());
            }

            // Nothing is written. Without a log from outside the pipeline would leave one in the folder.
            return Run(builds, new Parameters(_target, ContentPipeline.kTempBuildPath, _ => BuildCompression.LZ4), tasks, new BuildLog());
        }

        /// <summary>Writes the bundles into <paramref name="folder"/>.</summary>
        public Findings Write(IEnumerable<AssetBundleBuild> builds, string folder, Func<string, BuildCompression> compressionOf)
        {
            var tasks = DefaultBuildTasks.Create(DefaultBuildTasks.Preset.AssetBundleCompatible);
            tasks.Insert(tasks.IndexOf(tasks.Single(t => t is GenerateBundlePacking)) + 1, new KeepNeededParts());
            using (new WholeResults())
            {
                var findings = Run(builds, new Parameters(_target, folder, compressionOf), tasks);
                findings.IsWritten = true;
                return findings;
            }
        }

        private Findings Run(
            IEnumerable<AssetBundleBuild> builds, Parameters parameters, IList<IBuildTask> tasks, params IContextObject[] more)
        {
            var findings = new Findings();
            tasks.Add(findings);
            parameters.ScriptInfo = _types;
            ReturnCode code = ContentPipeline.BuildAssetBundles(
                parameters, new BundleBuildContent(builds), out findings.Results, tasks, more);
            if (code == ReturnCode.UnsavedChanges)
                throw new ContentDeliveryException("An open scene has changes that are not saved. Save it and build again.");
            if (code < ReturnCode.Success)
                throw new ContentDeliveryException("SBP build failed (" + code + "). The console says why.");
            _types = parameters.ScriptInfo;
            return findings;
        }
    }
}
