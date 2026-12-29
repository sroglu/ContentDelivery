using System.Collections.Generic;
using System.IO;
using System.Linq;
using PFound.ContentDelivery.Editor;

namespace PFound.ContentDelivery.Tests
{
    /// <summary>Files for a plan without Unity: a file is only a name, and its ending says what it is.</summary>
    internal sealed class NamedFiles : IPlanFiles
    {
        private readonly Dictionary<string, string[]> _needs = new Dictionary<string, string[]>();
        private readonly Dictionary<string, string[]> _rest = new Dictionary<string, string[]>();

        /// <summary>A tree and a boat with the same bark. The leaf belongs to the tree alone.</summary>
        public static NamedFiles Files() => new NamedFiles()
            .With("tree.prefab", "bark.mat", "leaf.mat")
            .With("boat.prefab", "bark.mat")
            .With("bark.mat", "bark.png")
            .With("leaf.mat", "leaf.png");

        /// <summary>A group whose files have their name as address. The rest is as in a new <see cref="AssetGroup"/>.</summary>
        public static PlanGroup Group(string name, params string[] files) => new PlanGroup
        {
            Name = name,
            Bundle = name,
            Phase = AssetPhase.Standard,
            Entries = files.Select(f => new PlanEntry { File = f, Address = Path.GetFileNameWithoutExtension(f) }).ToList(),
        };

        public NamedFiles With(string file, params string[] needs)
        {
            _needs[file] = needs;
            return this;
        }

        /// <summary>What a file needs only when all of it is packed, and not just the part of it that others use.</summary>
        public NamedFiles WithRest(string file, params string[] needs)
        {
            _rest[file] = needs;
            return this;
        }

        public FileKind KindOf(string file)
        {
            switch (Path.GetExtension(file))
            {
                case ".png": case ".wav": case ".atlas": return FileKind.Media;
                case ".unity": return FileKind.Scene;
                case ".cs": return FileKind.Unplaceable;
                default: return FileKind.Plain;
            }
        }

        public string NameOf(string file) => "Assets/" + file;

        // As Unity does it: on through the files without a place, up to those with one.
        public IReadOnlyDictionary<string, IReadOnlyCollection<string>> NeedsOf(IReadOnlyCollection<string> placed)
        {
            var all = new Dictionary<string, IReadOnlyCollection<string>>();
            foreach (string file in placed.Where(f => !f.EndsWith(".empty")))
            {
                var found = new HashSet<string>();
                Follow(_needs, file, found);
                Follow(_rest, file, found);
                all[file] = found;
            }
            return all;

            void Follow(Dictionary<string, string[]> needs, string file, HashSet<string> found)
            {
                if (!needs.TryGetValue(file, out var direct)) return;
                foreach (string need in direct)
                    if (found.Add(need) && !placed.Contains(need)) Follow(_needs, need, found);
            }
        }
    }
}
