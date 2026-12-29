using System;
using System.Collections.Generic;
using System.Linq;
using PFound.ContentDelivery.Core;

namespace PFound.ContentDelivery.Editor
{
    /// <summary>What a file is, as far as its place depends on it.</summary>
    public enum FileKind
    {
        /// <summary>A prefab, a material, a mesh, a shader: everything that is none of the others.</summary>
        Plain,

        /// <summary>A picture or a sound, see <see cref="PlanGroup.MediaApart"/>.</summary>
        Media,

        /// <summary>A scene. Unity never packs one together with other files.</summary>
        Scene,

        /// <summary>A script, a folder or a part of Unity itself. Every bundle that needs it gets its own copy.</summary>
        Unplaceable,
    }

    /// <summary>What the planner asks about files. In a build Unity answers, in a test a few lines do.</summary>
    public interface IPlanFiles
    {
        FileKind KindOf(string file);

        /// <summary>The path of a file, for a message.</summary>
        string NameOf(string file);

        /// <summary>
        /// For each of these files, which are all that have a place, the files it needs. A file without a place is followed to
        /// what it needs itself, a file with a place is not.
        /// </summary>
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> NeedsOf(IReadOnlyCollection<string> placed);
    }

    /// <summary>One line of a group.</summary>
    public struct PlanEntry
    {
        public string File;     // id of the file; empty when there is none
        public string Address;
    }

    /// <summary>An <see cref="AssetGroup"/> without Unity.</summary>
    public sealed class PlanGroup
    {
        public string Name;     // of the group, for a message
        public string Bundle;   // the name of its bundle
        public string Pack;     // the content pack its bundles belong to
        public bool Local;
        public bool Separate;   // every entry is a bundle of its own
        public bool CollectsShared;
        public bool MediaApart;
        public List<PlanEntry> Entries = new List<PlanEntry>();
    }

    /// <summary>A file with a place: it has an address, or more than one bundle needs it.</summary>
    public sealed class PlannedFile
    {
        public string File;
        public string NameInBundle; // the address, else the id: a path would change the bundle when the file is moved
        public bool HasAddress;
        public PlannedBundle Bundle;
    }

    /// <summary>That one bundle needs another one, with the first pair of files that shows it.</summary>
    public sealed class BundleNeed
    {
        public PlannedBundle Bundle; // the needed one
        public string FromFile;
        public string ToFile;
    }

    /// <summary>A bundle, the files that have a place in it, and what it needs.</summary>
    public sealed class PlannedBundle
    {
        public string Name;
        public PlanGroup Group;
        public bool HoldsMedia; // the second bundle of a group with MediaApart
        public bool Local;
        public readonly List<PlannedFile> Files = new List<PlannedFile>();                    // by id
        public readonly List<BundleNeed> Needs = new List<BundleNeed>();                      // directly, by name
        public readonly HashSet<PlannedBundle> AllNeeds = new HashSet<PlannedBundle>();       // also through others
    }

    /// <summary>Where every file of a build lies.</summary>
    public sealed class BundlePlan
    {
        private readonly Dictionary<string, List<PlannedFile>> _users = new Dictionary<string, List<PlannedFile>>(StringComparer.Ordinal);

        /// <summary>By name.</summary>
        public IReadOnlyList<PlannedBundle> Bundles { get; }

        internal BundlePlan(
            IReadOnlyList<PlannedBundle> bundles, IReadOnlyDictionary<string, IReadOnlyCollection<string>> needs)
        {
            Bundles = bundles;
            foreach (var file in bundles.SelectMany(b => b.Files))
                foreach (string needed in needs[file.File])
                {
                    if (!_users.TryGetValue(needed, out var users)) _users[needed] = users = new List<PlannedFile>();
                    users.Add(file);
                }
        }

        /// <summary>The bundles with a file that needs this one, also through other files. By name.</summary>
        public IReadOnlyList<string> WhoNeeds(string file)
        {
            var found = new HashSet<string>(StringComparer.Ordinal);
            var bundles = new SortedSet<string>(StringComparer.Ordinal);
            var next = new Queue<string>();
            next.Enqueue(file);
            while (next.Count > 0)
            {
                if (!_users.TryGetValue(next.Dequeue(), out var users)) continue;
                foreach (var user in users)
                {
                    if (!found.Add(user.File)) continue;
                    bundles.Add(user.Bundle.Name);
                    next.Enqueue(user.File);
                }
            }
            return bundles.ToList();
        }
    }

    /// <summary>
    /// Decides in which bundle every file of a build lies. Files and bundles are only names here, and who needs what is told
    /// from outside (<see cref="IPlanFiles"/>), so the rules can be tested without Unity:
    /// <list type="number">
    /// <item><description>A file with an address lies in the bundle of its group.</description></item>
    /// <item><description>A file without one that a single bundle needs stays with it. Unity packs it there by
    /// itself.</description></item>
    /// <item><description>A file without one that two bundles need gets a place in the shared bundle. Without that, Unity would
    /// pack a copy into both.</description></item>
    /// <item><description>A group with <see cref="PlanGroup.MediaApart"/> has two bundles, one of them for its pictures and
    /// sounds. For rule 2 they count as one.</description></item>
    /// </list>
    /// Everything is ordered by id or by name, so the same content always gives the same bundles.
    /// </summary>
    public sealed class BundlePlanner
    {
        /// <summary>The name of the shared bundle when no group collects the common files.</summary>
        public const string SharedBundle = "shared";

        /// <summary>What <see cref="PlanGroup.MediaApart"/> puts behind the name of the second bundle.</summary>
        public const string MediaSuffix = "_media";

        private readonly IPlanFiles _files;
        private readonly PlanGroup _shared; // its bundle takes the common files
        private readonly List<PlannedBundle> _bundles = new List<PlannedBundle>();
        private readonly SortedDictionary<string, PlannedFile> _placed = new SortedDictionary<string, PlannedFile>(StringComparer.Ordinal);

        private BundlePlanner(IReadOnlyList<PlanGroup> groups, IPlanFiles files)
        {
            _files = files;
            _shared = groups.FirstOrDefault(g => g.CollectsShared) ??
                      new PlanGroup { Name = SharedBundle, Bundle = SharedBundle, CollectsShared = true };

            foreach (var group in groups)
                foreach (var entry in group.Entries)
                {
                    var bundle = group.Separate
                        ? AddBundle(group, BundleBuildPipeline.PerAssetBundleName(group.Bundle, entry.Address), false)
                        : BundleOf(group, group.MediaApart && files.KindOf(entry.File) == FileKind.Media);
                    _placed.Add(entry.File, new PlannedFile
                    {
                        File = entry.File, NameInBundle = entry.Address, HasAddress = true, Bundle = bundle,
                    });
                }
        }

        /// <exception cref="ContentDeliveryException">The content cannot be built like this. The message says what to do.</exception>
        public static BundlePlan Make(IReadOnlyList<PlanGroup> groups, IPlanFiles files)
        {
            StopAt("The content cannot be built", FindMistakes(groups, files));
            return new BundlePlanner(groups, files).Run();
        }

        private BundlePlan Run()
        {
            // A file with a place is packed whole, so it can need more than what was used of it before. That is why this asks
            // again after every change. A file never loses its place, so it ends.
            var needs = _files.NeedsOf(_placed.Keys);
            while (PlaceCommonFiles(needs)) needs = _files.NeedsOf(_placed.Keys);

            foreach (var file in _placed.Values) file.Bundle.Files.Add(file);
            var bundles = _bundles.Where(b => b.Files.Count > 0).OrderBy(b => b.Name, StringComparer.Ordinal).ToList();
            StopAt("The content cannot be built", FindDoubleNames(bundles));

            Connect(bundles, needs);
            StopAt("These bundles need each other in a circle, so the app could open none of them", FindCircles(bundles));

            // Whatever a bundle inside of the app needs has to be there too.
            foreach (var bundle in bundles.Where(b => b.Group == _shared))
                bundle.Local = _shared.Local || bundles.Any(b => b.Local && b.AllNeeds.Contains(bundle));

            return new BundlePlan(bundles, needs);
        }

        // Gives a place to every file that needs one after this answer. True when something changed.
        private bool PlaceCommonFiles(IReadOnlyDictionary<string, IReadOnlyCollection<string>> needs)
        {
            var users = new Dictionary<string, HashSet<PlannedBundle>>(StringComparer.Ordinal);
            foreach (var need in needs)
                foreach (string file in need.Value)
                {
                    bool hasPlace = _placed.TryGetValue(file, out var place);
                    if (hasPlace && place.HasAddress) continue;
                    if (_files.KindOf(file) == FileKind.Unplaceable) continue;
                    if (!users.TryGetValue(file, out var bundles)) users[file] = bundles = new HashSet<PlannedBundle>();
                    bundles.Add(_placed[need.Key].Bundle);
                    if (hasPlace) bundles.Add(place.Bundle); // the one that holds it already counts too
                }

            // First everything is decided, then it is done: the order of the files must not matter.
            var moves = new List<(string File, PlannedBundle Bundle)>();
            foreach (var user in users)
            {
                var bundle = PlaceFor(user.Key, user.Value);
                bool isThere = _placed.TryGetValue(user.Key, out var place)
                    ? place.Bundle == bundle
                    : user.Value.Count == 1 && user.Value.Contains(bundle);
                if (!isThere) moves.Add((user.Key, bundle));
            }
            foreach (var move in moves)
                _placed[move.File] = new PlannedFile { File = move.File, NameInBundle = move.File, Bundle = move.Bundle };
            return moves.Count > 0;
        }

        // The bundle for a file without an address that these bundles need.
        private PlannedBundle PlaceFor(string file, HashSet<PlannedBundle> users)
        {
            var one = users.First();
            bool isCommon = users.Any(b => b != one && (b.Group != one.Group || b.Group.Separate));
            var group = isCommon ? _shared : one.Group;

            // What a picture needs itself (a sprite atlas its sprites) goes with it, or the two bundles would need each other.
            bool isMedia = group.MediaApart &&
                           (_files.KindOf(file) == FileKind.Media || users.Any(b => b.Group == group && b.HoldsMedia));
            if (isMedia) return BundleOf(group, true);
            return isCommon ? BundleOf(group, false) : one;
        }

        private PlannedBundle BundleOf(PlanGroup group, bool holdsMedia) =>
            _bundles.Find(b => b.Group == group && b.HoldsMedia == holdsMedia) ??
            AddBundle(group, holdsMedia ? group.Bundle + MediaSuffix : group.Bundle, holdsMedia);

        private PlannedBundle AddBundle(PlanGroup group, string name, bool holdsMedia)
        {
            var bundle = new PlannedBundle { Name = name, Group = group, HoldsMedia = holdsMedia, Local = group.Local };
            _bundles.Add(bundle);
            return bundle;
        }

        // Which bundle needs which, directly and in all, each with the first pair of files by path.
        private void Connect(List<PlannedBundle> bundles, IReadOnlyDictionary<string, IReadOnlyCollection<string>> needs)
        {
            foreach (var bundle in bundles)
            {
                foreach (var from in bundle.Files.OrderBy(f => _files.NameOf(f.File), StringComparer.Ordinal))
                    foreach (string to in needs[from.File].OrderBy(_files.NameOf, StringComparer.Ordinal))
                    {
                        if (!_placed.TryGetValue(to, out var needed) || needed.Bundle == bundle) continue;
                        if (bundle.Needs.All(n => n.Bundle != needed.Bundle))
                            bundle.Needs.Add(new BundleNeed { Bundle = needed.Bundle, FromFile = from.File, ToFile = to });
                    }
                bundle.Needs.Sort((a, b) => string.CompareOrdinal(a.Bundle.Name, b.Bundle.Name));
            }
            foreach (var bundle in bundles) Collect(bundle, bundle.AllNeeds);
        }

        private static void Collect(PlannedBundle bundle, HashSet<PlannedBundle> all)
        {
            foreach (var need in bundle.Needs)
                if (all.Add(need.Bundle)) Collect(need.Bundle, all);
        }

        /// <summary>
        /// Everything in these groups that a build cannot work with. Each one names the group and the file and says what to do.
        /// </summary>
        public static IEnumerable<string> FindMistakes(IReadOnlyList<PlanGroup> groups, IPlanFiles files)
        {
            foreach (var group in groups)
            {
                if (group.Separate && group.CollectsShared)
                    yield return $"{Title(group)} packs every entry separately, so it has no bundle for the common files. " +
                                 "Take CollectsShared off, or choose PackTogether.";
                if (group.Separate && group.MediaApart)
                    yield return $"{Title(group)} packs every entry separately, so there is nothing to take apart. " +
                                 "Take MediaApart off, or choose PackTogether.";

                for (int i = 0; i < group.Entries.Count; i++)
                {
                    var entry = group.Entries[i];
                    bool hasAddress = !string.IsNullOrWhiteSpace(entry.Address);
                    if (string.IsNullOrEmpty(entry.File))
                        yield return $"{Title(group)}: entry {i + 1}{(hasAddress ? $" ('{entry.Address}')" : "")} has no file. " +
                                     "Choose one, or delete the entry.";
                    else if (files.KindOf(entry.File) == FileKind.Unplaceable)
                        yield return $"{Title(group)}: {files.NameOf(entry.File)} is a script, a folder or a part of Unity, " +
                                     "and a bundle cannot hold that. Delete the entry.";
                    else if (!hasAddress)
                        yield return $"{Title(group)}: {files.NameOf(entry.File)} has no address. " +
                                     "Write one beside it, or delete the entry.";
                }

                string scene = group.Entries.Select(e => e.File).FirstOrDefault(f => IsKind(f, FileKind.Scene));
                string beside = group.Entries.Select(e => e.File).FirstOrDefault(
                    f => IsKind(f, FileKind.Plain) || (IsKind(f, FileKind.Media) && !group.MediaApart));
                if (scene == null || group.Separate) continue;
                if (group.CollectsShared)
                    yield return $"{Title(group)} collects the common files and has the scene {files.NameOf(scene)}. " +
                                 "Unity never packs a scene together with other files, so move the scene to another group.";
                else if (beside != null)
                    yield return $"{Title(group)} has the scene {files.NameOf(scene)} and also {files.NameOf(beside)}. " +
                                 "Unity never packs a scene together with other files, so give the scenes a group of their own.";
            }

            var collectors = groups.Where(g => g.CollectsShared).ToList();
            if (collectors.Count > 1)
                yield return $"{string.Join(" and ", collectors.Select(Title))} all collect the common files. " +
                             "Only one group of a build can, so take CollectsShared off the others.";

            var entries = (from g in groups from e in g.Entries where !string.IsNullOrEmpty(e.File) select (Group: g, Entry: e)).ToList();
            foreach (var same in entries.GroupBy(e => e.Entry.File, StringComparer.Ordinal).Where(s => s.Count() > 1))
                yield return $"{files.NameOf(same.Key)} is in the groups more than once: " +
                             string.Join(", ", same.Select(e => $"as '{e.Entry.Address}' in {Title(e.Group)}")) +
                             ". A file has one place and one address, so delete all of these entries but one.";

            var addresses = entries.Where(e => !string.IsNullOrWhiteSpace(e.Entry.Address))
                .GroupBy(e => e.Entry.Address, StringComparer.Ordinal)
                .Where(s => s.Select(e => e.Entry.File).Distinct().Count() > 1);
            foreach (var same in addresses)
                yield return $"The address '{same.Key}' is used more than once: " +
                             string.Join(", ", same.Select(e => $"{files.NameOf(e.Entry.File)} in {Title(e.Group)}")) +
                             ". Give every file an address of its own.";

            bool IsKind(string file, FileKind kind) => !string.IsNullOrEmpty(file) && files.KindOf(file) == kind;
        }

        private static string Title(PlanGroup group) => $"Group '{group.Name}'";

        // On many disks "Forest" and "forest" are the same file.
        private IEnumerable<string> FindDoubleNames(List<PlannedBundle> bundles) =>
            bundles.GroupBy(b => b.Name, StringComparer.OrdinalIgnoreCase).Where(same => same.Count() > 1).Select(same =>
                $"Two bundles would have the name '{same.Key}': " +
                string.Join(" and ", same.Select(b => b.Group == _shared ? "the one for the common files" : $"one of {Title(b.Group)}")) +
                ". Give a group another bundle name.");

        private IEnumerable<string> FindCircles(List<PlannedBundle> bundles)
        {
            var circle = (from b in bundles from n in b.Needs where n.Bundle.AllNeeds.Contains(b) select (From: b, Need: n)).ToList();
            if (circle.Count == 0) yield break;
            foreach (var (from, need) in circle)
                yield return $"'{from.Name}' needs '{need.Bundle.Name}': " +
                             $"{_files.NameOf(need.FromFile)} needs {_files.NameOf(need.ToFile)}";

            // A common file belongs to nobody, so there it is the other file that has to move.
            var common = circle.FirstOrDefault(c => c.From.Group == _shared && c.Need.Bundle.Group != _shared);
            yield return common.Need == null
                ? "Put the two files of one of these lines into one bundle: the same group, with PackTogether and without MediaApart."
                : $"Move {_files.NameOf(common.Need.ToFile)} from {Title(common.Need.Bundle.Group)} to a group that collects the " +
                  "common files (CollectsShared).";
        }

        private static void StopAt(string what, IEnumerable<string> found)
        {
            var lines = found.ToList();
            if (lines.Count > 0) throw new ContentDeliveryException($"{what}:\n- {string.Join("\n- ", lines)}");
        }
    }
}
