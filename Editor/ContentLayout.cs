using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using PFound.ContentDelivery.Core;

namespace PFound.ContentDelivery.Editor
{
    /// <summary>One thing in a bundle: a file of the project, a script, or a part of Unity itself.</summary>
    public sealed class LayoutFile
    {
        public string Path;                     // for a part of Unity its type and name
        public string Address;                  // empty when it has none
        public bool CanBeShared;                // false for scripts and parts of Unity: every bundle has its own copy
        public long Size;                       // bytes before the packing; 0 in a plan
        public IReadOnlyList<string> NeededBy;  // the other bundles that need it, also through other files
    }

    /// <summary>That a bundle needs another one, with the first pair of files that is the reason.</summary>
    public sealed class LayoutNeed
    {
        public string Bundle;
        public string FromFile;
        public string ToFile;
    }

    /// <summary>One bundle of a build.</summary>
    public sealed class LayoutBundle
    {
        public string Name;
        public string Group;                    // the bundle name of the group it belongs to
        public bool Local;
        public AssetPhase Phase;                // a preload of this phase or of a later one loads it, unless the app has it inside
        public string PhaseOf;                  // the bundle that is the reason for the phase: itself, or one that needs it
        public string Hash;                     // the name of its file; empty in a plan
        public long StoredSize;                 // the bytes of its file; 0 in a plan
        public IReadOnlyList<LayoutNeed> Needs; // directly, by name
        public IReadOnlyList<string> AllNeeds;  // every bundle that has to be open before it, by name
        public IReadOnlyList<string> RemoteNeeds; // for a Local bundle those of them that are Remote: without a server it does not open
        public IReadOnlyList<LayoutFile> Files; // largest first
    }

    /// <summary>A script or a part of Unity that lies in more than one bundle.</summary>
    public sealed class LayoutCopies
    {
        public string Name;
        public long Size;                       // of the largest copy; 0 in a plan
        public IReadOnlyList<string> Bundles;   // by name
    }

    /// <summary>A piece of a bundle, as Unity has packed it.</summary>
    public struct PackedPiece
    {
        public string Bundle;
        public string File;                     // id of the file; empty for scripts and parts of Unity
        public string Name;                     // the path, or what Unity calls it
        public long Size;
    }

    /// <summary>Something that a file needs and that is in no bundle where the file could find it.</summary>
    public struct LackingPiece
    {
        public string File;                     // id of the file that needs it
        public string Name;                     // the path of what it needs, or what Unity calls it
    }

    /// <summary>
    /// Where every file of a build lies, and which bundle needs which. A test of a game asks it
    /// (<c>Assert.IsFalse(layout.Needs("Forest", "Seaside"))</c>), a person reads it as text (<see cref="ToText"/>).
    /// </summary>
    public sealed class ContentLayout
    {
        private bool _isPacked;

        /// <summary>By name.</summary>
        public IReadOnlyList<LayoutBundle> Bundles { get; }

        /// <summary>The scripts and parts of Unity that lie in more than one bundle, largest first.</summary>
        public IReadOnlyList<LayoutCopies> Copies { get; }

        /// <exception cref="ContentDeliveryException">
        /// Something that a file needs was packed nowhere, or a file that can be shared was packed into two bundles all the
        /// same. This looks at what was packed and not at the plan, so it also finds a mistake of the plan.
        /// </exception>
        public ContentLayout(
            BundlePlan plan, IPlanFiles files, IReadOnlyCollection<PackedPiece> packed, IReadOnlyCollection<LackingPiece> lacking)
        {
            if (lacking.Count > 0)
                throw new ContentDeliveryException(
                    "These files need something that is in no bundle, so an app would show them broken:\n" +
                    string.Join("\n", lacking.Select(l => $"- {files.NameOf(l.File)} needs {l.Name}").Distinct().OrderBy(l => l, StringComparer.Ordinal)) +
                    "\nThis is a mistake of ContentDelivery and not of the groups. Do not ship this content before it is repaired.");

            var repeated = packed.GroupBy(p => p.Name, StringComparer.Ordinal)
                .Select(pieces => (
                    First: pieces.First(),
                    Bundles: pieces.GroupBy(p => p.Bundle, StringComparer.Ordinal).OrderBy(b => b.Key, StringComparer.Ordinal).ToList()))
                .Where(thing => thing.Bundles.Count > 1).ToList();

            var avoidable = repeated.Where(thing => thing.First.File.Length > 0)
                .Select(thing => $"- {thing.First.Name} in {string.Join(", ", thing.Bundles.Select(b => b.Key))}")
                .OrderBy(line => line, StringComparer.Ordinal).ToList();
            if (avoidable.Count > 0)
                throw new ContentDeliveryException(
                    $"These files were packed into more than one bundle:\n{string.Join("\n", avoidable)}\n" +
                    "Give each of them an address in one of the groups.");

            Copies = repeated
                .Select(thing => new LayoutCopies
                {
                    Name = thing.First.Name,
                    Size = thing.Bundles.Max(b => b.Sum(p => p.Size)),
                    Bundles = thing.Bundles.Select(b => b.Key).ToList(),
                })
                .OrderByDescending(c => c.Size).ThenBy(c => c.Name, StringComparer.Ordinal).ToList();

            var pieceOf = packed.ToLookup(p => p.Bundle, StringComparer.Ordinal);
            Bundles = plan.Bundles
                .Select(bundle =>
                {
                    var first = FirstToAsk(plan, bundle);
                    return new LayoutBundle
                    {
                        Name = bundle.Name,
                        Group = bundle.Group.Bundle,
                        Local = bundle.Local,
                        Phase = first.Group.Phase,
                        PhaseOf = first.Name,
                        Hash = "",
                        Needs = bundle.Needs
                            .Select(n => new LayoutNeed
                            {
                                Bundle = n.Bundle.Name, FromFile = files.NameOf(n.FromFile), ToFile = files.NameOf(n.ToFile),
                            }).ToList(),
                        AllNeeds = NamesOf(bundle.AllNeeds),
                        RemoteNeeds = NamesOf(bundle.AllNeeds.Where(n => bundle.Local && !n.Local)),
                        Files = FilesOf(bundle, pieceOf[bundle.Name], plan, files),
                    };
                }).ToList();
        }

        private static List<string> NamesOf(IEnumerable<PlannedBundle> bundles) =>
            bundles.Select(b => b.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();

        // A preload goes by the phase of what has an address, and takes everything along that this needs. So a bundle can come
        // with an earlier phase than its own, and the shared one has none of its own.
        private static PlannedBundle FirstToAsk(BundlePlan plan, PlannedBundle bundle) => plan.Bundles
            .Where(b => (b == bundle || b.AllNeeds.Contains(bundle)) && b.Files.Any(f => f.HasAddress))
            .OrderBy(b => b.Group.Phase).ThenBy(b => b == bundle ? 0 : 1).First();

        private static List<LayoutFile> FilesOf(
            PlannedBundle bundle, IEnumerable<PackedPiece> pieces, BundlePlan plan, IPlanFiles files)
        {
            var addresses = bundle.Files.Where(f => f.HasAddress).ToDictionary(f => f.File, f => f.NameInBundle, StringComparer.Ordinal);

            // The files with a place come from the plan as well: before the packing there is no piece of a scene.
            return bundle.Files.Select(f => new PackedPiece { File = f.File, Name = files.NameOf(f.File) }).Concat(pieces)
                .GroupBy(p => p.Name, StringComparer.Ordinal)
                .Select(thing =>
                {
                    string file = thing.First().File;
                    return new LayoutFile
                    {
                        Path = thing.Key,
                        Address = addresses.TryGetValue(file, out string address) ? address : "",
                        CanBeShared = file.Length > 0,
                        Size = thing.Sum(p => p.Size),
                        NeededBy = plan.WhoNeeds(file).Where(b => b != bundle.Name).ToList(),
                    };
                })
                .OrderByDescending(f => f.Size).ThenBy(f => f.Path, StringComparer.Ordinal).ToList();
        }

        // The files of the bundles are made after they were packed, so their names and sizes come last.
        internal void SetStored(IEnumerable<BundleReportEntry> entries)
        {
            _isPacked = true;
            foreach (var entry in entries)
            {
                var bundle = Bundles.First(b => b.Name == entry.Name);
                bundle.Hash = entry.Hash;
                bundle.StoredSize = entry.StoredSize;
            }
        }

        /// <summary>
        /// Whether the first one can only be opened after the other one, also when a third one is the reason. Both are the name of
        /// a bundle, or the bundle name of a group. That stands for all bundles of the group (MediaApart and PackSeparately make
        /// more than one).
        /// </summary>
        /// <exception cref="ArgumentException">Nothing has this name. A "no" would hide a wrong name in a test.</exception>
        public bool Needs(string bundleOrGroup, string other)
        {
            var others = Find(other);
            return Find(bundleOrGroup).Any(b => others.Any(o => b.AllNeeds.Contains(o.Name)));
        }

        private List<LayoutBundle> Find(string bundleOrGroup)
        {
            var found = Bundles.Where(b => b.Group == bundleOrGroup).ToList();
            if (found.Count == 0) found = Bundles.Where(b => b.Name == bundleOrGroup).ToList();
            if (found.Count == 0)
                throw new ArgumentException(
                    $"No bundle has the name '{bundleOrGroup}', and no group has it as its bundle name. " +
                    $"The bundles are: {string.Join(", ", Bundles.Select(b => b.Name))}.");
            return found;
        }

        /// <summary>The bundle that holds this file of the project; null when it is in none.</summary>
        public string BundleOf(string path) =>
            Bundles.Where(b => b.Files.Any(f => f.CanBeShared && f.Path == path)).Select(b => b.Name).FirstOrDefault();

        /// <summary>The list for a person. The same content always gives the same text.</summary>
        public string ToText()
        {
            var text = new StringBuilder();
            long local = Bundles.Where(b => b.Local).Sum(b => b.StoredSize), remote = Bundles.Where(b => !b.Local).Sum(b => b.StoredSize);
            text.Append(_isPacked
                ? $"Bundles: {Bundles.Count}, {Size(local + remote)}. Local {Size(local)}, Remote {Size(remote)}.\n"
                : $"Bundles: {Bundles.Count}. This is only a plan, so there are no sizes.\n");
            text.Append(
                "\nA file with an address (= '...') is in the bundle of its group. A file without one is in the only bundle that needs\n" +
                "it, or in a shared bundle when more than one does. When it needs a file with an address itself, it can be in the\n" +
                "bundle of that one. \"needs\" names the first pair of files that is the reason; one of them can need the other through\n" +
                "a third file. The size of a bundle is that of its file, the sizes of what is in it are from before the packing.\n");

            foreach (var bundle in Bundles)
            {
                text.Append($"\n{bundle.Name}: {(bundle.Local ? "Local" : "Remote")}");
                if (_isPacked) text.Append($", {Size(bundle.StoredSize)}, file {bundle.Hash}");
                text.Append('\n');

                text.Append($"  loaded from phase {bundle.Phase} on{(bundle.Local ? " by an app that does not have it inside" : "")}" +
                            $"{(bundle.PhaseOf == bundle.Name ? "" : $", because {bundle.PhaseOf} needs it")}\n");
                if (bundle.RemoteNeeds.Count > 0)
                    text.Append($"  does not open without the server, because it needs {string.Join(", ", bundle.RemoteNeeds)}\n");
                foreach (var need in bundle.Needs)
                    text.Append($"  needs {need.Bundle}: {need.FromFile} needs {need.ToFile}\n");
                var through = bundle.AllNeeds.Except(bundle.Needs.Select(n => n.Bundle)).ToList();
                if (through.Count > 0) text.Append($"  needs through them: {string.Join(", ", through)}\n");

                foreach (var file in bundle.Files)
                {
                    text.Append($"  {Column(file.Size)}{file.Path}");
                    if (file.Address.Length > 0) text.Append($" = '{file.Address}'");
                    if (file.NeededBy.Count > 0) text.Append($", needed by {string.Join(", ", file.NeededBy)}");
                    text.Append('\n');
                }
            }

            if (Copies.Count > 0) text.Append("\nIn more than one bundle, because scripts and parts of Unity cannot be shared:\n");
            foreach (var copy in Copies) text.Append($"  {Column(copy.Size)}{copy.Name} in {string.Join(", ", copy.Bundles)}\n");
            return text.ToString();
        }

        private string Column(long bytes) => _isPacked ? Size(bytes).PadLeft(9) + "  " : "";

        private static string Size(long bytes)
        {
            const double kilo = 1024, mega = kilo * kilo;
            return bytes < mega
                ? (bytes / kilo).ToString("0.0", CultureInfo.InvariantCulture) + " KB"
                : (bytes / mega).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        }
    }
}
