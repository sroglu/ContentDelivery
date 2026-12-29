using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Pipeline;
using UnityEditor.Build.Pipeline.Injector;
using UnityEditor.Build.Pipeline.Interfaces;
using UnityEditor.Build.Pipeline.Tasks;
using UnityEditor.Build.Pipeline.Utilities;
using UnityEditor.Build.Player;
using UnityEngine;
using PFound.ContentDelivery.Core;

namespace PFound.ContentDelivery.Editor
{
    /// <summary>
    /// The runs of Unity's Scriptable Build Pipeline that a content build needs: some that only ask which file needs which, and
    /// one that writes the bundles. All of them share Unity's build cache, so asking again costs next to nothing.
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

            int IBuildTask.Version => 1;
            ReturnCode IBuildTask.Run() => ReturnCode.Success;
        }

        /// <summary>Lets every bundle have a compression of its own. The one of Unity knows a single one for all.</summary>
        private sealed class Parameters : BundleBuildParameters
        {
            private readonly Func<string, BuildCompression> _compressionOf;

            public Parameters(BuildTarget target, string folder, Func<string, BuildCompression> compressionOf)
                : base(target, BuildPipeline.GetBuildTargetGroup(target), folder) => _compressionOf = compressionOf;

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
            }

            // Nothing is written. Without a log from outside the pipeline would leave one in the folder.
            return Run(builds, new Parameters(_target, ContentPipeline.kTempBuildPath, _ => BuildCompression.LZ4), tasks, new BuildLog());
        }

        /// <summary>Writes the bundles into <paramref name="folder"/>.</summary>
        public Findings Write(IEnumerable<AssetBundleBuild> builds, string folder, Func<string, BuildCompression> compressionOf)
        {
            using (new WholeResults())
                return Run(builds, new Parameters(_target, folder, compressionOf),
                    DefaultBuildTasks.Create(DefaultBuildTasks.Preset.AssetBundleCompatible));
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
