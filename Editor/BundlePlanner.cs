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

        /// <summary>A script, a folder or a part of Unity itself. It is packed beside a file that needs it, so there are copies.</summary>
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
        /// what it needs itself, a file with a place is not. A file that has nothing in it for an app is left out.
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
        public string Folder;   // of its bundles on the server; empty = the name of its bundle
        public string Pack;     // the content pack its bundles belong to
        public bool Local;
        public bool Separate;   // every entry is a bundle of its own
        public bool CollectsShared;
        public bool MediaApart;
        public AssetPhase Phase; // decides nothing here, but the list names it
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
        public bool Local;      // as its group, but an offline build has all of them in the app
        public string Folder => string.IsNullOrEmpty(Group.Folder) ? Group.Bundle : Group.Folder; // on the server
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
    /// <item><description>A file without one that two bundles need gets a place in a shared bundle. Without that, Unity would
    /// pack a copy into both. There can be two shared bundles: a Local one for what a Local group needs, and a Remote one for
    /// the rest. So nothing inside of the app changes when only Remote groups share something new.</description></item>
    /// <item><description>When such a file needs a file with an address itself, it lies in the bundle of that one. In a shared
    /// bundle it could let two bundles need each other. Only the Remote shared bundle may need others, those that are Local.
    /// </description></item>
    /// <item><description>A group with <see cref="PlanGroup.MediaApart"/> has two bundles, one of them for its pictures and
    /// sounds. For rule 2 they count as one.</description></item>
    /// </list>
    /// Everything is ordered by id or by name, so the same content always gives the same bundles.
    /// </summary>
    public sealed class BundlePlanner
    {
        /// <summary>The name of the bundle for what only Remote groups share, when none of them collects the common files.</summary>
        public const string SharedBundle = "shared";

        /// <summary>The name of the bundle for the common files that a Local group needs, when no Local group collects them.</summary>
        public const string LocalSharedBundle = "shared_local";

        /// <summary>What <see cref="PlanGroup.MediaApart"/> puts behind the name of the second bundle.</summary>
        public const string MediaSuffix = "_media";

        private readonly IPlanFiles _files;
        private readonly PlanGroup _shared = new PlanGroup { Name = SharedBundle, Bundle = SharedBundle };
        private readonly PlanGroup _localShared = new PlanGroup { Name = LocalSharedBundle, Bundle = LocalSharedBundle, Local = true };
        private readonly List<PlanGroup> _collectors; // whose bundles take common files, first choice first
        private readonly List<PlannedBundle> _bundles = new List<PlannedBundle>(); // all that can be, and only those with files are built
        private readonly SortedDictionary<string, PlannedFile> _placed = new SortedDictionary<string, PlannedFile>(StringComparer.Ordinal);
        private IReadOnlyDictionary<string, IReadOnlyCollection<string>> _needs; // of every file with a place

        private BundlePlanner(IReadOnlyList<PlanGroup> groups, IPlanFiles files)
        {
            _files = files;
            _collectors = groups.Where(g => g.CollectsShared).Append(_shared).Append(_localShared).ToList();

            foreach (var group in groups.Union(_collectors).Where(g => !g.Separate))
            {
                AddBundle(group, group.Bundle, false);
                if (group.MediaApart) AddBundle(group, group.Bundle + MediaSuffix, true);
            }
            foreach (var group in groups)
                foreach (var entry in group.Entries)
                    _placed.Add(entry.File, new PlannedFile
                    {
                        File = entry.File, NameInBundle = entry.Address, HasAddress = true,
                        Bundle = group.Separate
                            ? AddBundle(group, BundleBuildPipeline.PerAssetBundleName(group.Bundle, entry.Address), false)
                            : BundleOf(group, group.MediaApart && files.KindOf(entry.File) == FileKind.Media),
                    });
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
            do
            {
                _needs = _files.NeedsOf(_placed.Keys);
                StopAt("The content cannot be built", FindEmptyFiles());
                SettleCommonFiles();
            } while (PlaceCommonFiles());

            foreach (var file in _placed.Values) file.Bundle.Files.Add(file);
            var bundles = BundlesWithFiles();
            StopAt("The content cannot be built", FindDoubleNames(bundles)); // once more, now with the common files
            StopAt("The content cannot be built", FindMistakesOnServer(bundles));
            StopAt("These bundles need each other in a circle, so the app could open none of them", FindCircles(bundles));

            Connect(from user in _placed.Values from file in _needs[user.File] where _placed.ContainsKey(file) select (user, _placed[file]));
            return new BundlePlan(bundles, _needs);
        }

        private List<PlannedBundle> BundlesWithFiles()
        {
            var used = new HashSet<PlannedBundle>(_placed.Values.Select(f => f.Bundle));
            return _bundles.Where(used.Contains).OrderBy(b => b.Name, StringComparer.Ordinal).ToList();
        }

        // Gives a place to every file that would be packed twice, or that has to leave its bundle because it is a picture. The
        // next answer decides which place. True when there is a new one.
        private bool PlaceCommonFiles()
        {
            var holders = new Dictionary<string, HashSet<PlannedBundle>>(StringComparer.Ordinal);
            foreach (var user in _placed.Values)
                foreach (string file in _needs[user.File])
                {
                    if (_placed.ContainsKey(file) || _files.KindOf(file) == FileKind.Unplaceable) continue;
                    if (!holders.TryGetValue(file, out var bundles)) holders[file] = bundles = new HashSet<PlannedBundle>();
                    bundles.Add(user.Bundle);
                }

            var found = holders.Where(h => h.Value.Count > 1 || HasToLeave(h.Key, h.Value.First())).Select(h => h.Key).ToList();
            foreach (string file in found) _placed.Add(file, new PlannedFile { File = file, NameInBundle = file });
            return found.Count > 0;

            bool HasToLeave(string file, PlannedBundle bundle) =>
                bundle.Group.MediaApart && !bundle.HoldsMedia && _files.KindOf(file) == FileKind.Media;
        }

        // Chooses the bundle of every file without an address. That depends only on the files with one: which of them need it, and
        // which of them it needs itself.
        private void SettleCommonFiles()
        {
            var users = _placed.Values.Where(f => !f.HasAddress).ToDictionary(f => f, _ => new HashSet<PlannedBundle>());
            var links = new List<(PlannedFile From, PlannedFile To)>();
            foreach (var file in _placed.Values.Where(f => f.HasAddress))
                foreach (var needed in Follow(file).Keys)
                    if (needed.HasAddress) links.Add((file, needed));
                    else users[needed].Add(file.Bundle);
            Connect(links);

            // What a picture needs itself (a sprite atlas its sprites) goes with it, or the two bundles would need each other.
            var needs = users.Keys.ToDictionary(f => f, f => Follow(f).Keys.ToList());
            var media = new HashSet<PlannedFile>(users.Keys.Where(f => _files.KindOf(f.File) == FileKind.Media));
            media.UnionWith(media.ToList().SelectMany(f => needs[f]));

            var row = MakeRow();
            foreach (var file in users.Keys)
                file.Bundle = Choose(users[file], needs[file].Where(f => f.HasAddress).Select(f => f.Bundle).ToList(), media.Contains(file), row);
        }

        // Every file with a place that this one needs, also through others, with the one that led there. An address ends the way.
        private Dictionary<PlannedFile, PlannedFile> Follow(PlannedFile file)
        {
            var found = new Dictionary<PlannedFile, PlannedFile>();
            var next = new Queue<PlannedFile>();
            next.Enqueue(file);
            while (next.Count > 0)
            {
                var from = next.Dequeue();
                foreach (string id in _needs[from.File])
                {
                    if (!_placed.TryGetValue(id, out var needed) || found.ContainsKey(needed)) continue;
                    found.Add(needed, from);
                    if (!needed.HasAddress) next.Enqueue(needed);
                }
            }
            return found;
        }

        // Puts the bundles into a row in which each one stands behind those it needs, and gives their places. A common file goes
        // somewhere between the bundles it needs and those that need it. So all needs go in one direction, and the common files
        // never close a circle that the groups do not have themselves.
        private Dictionary<PlannedBundle, int> MakeRow()
        {
            var row = new Dictionary<PlannedBundle, int>();
            var seen = new HashSet<PlannedBundle>();
            var byName = _bundles.OrderBy(b => b.Group.CollectsShared ? 0 : 1).ThenBy(b => b.Name, StringComparer.Ordinal).ToList();

            // First what the app can open without a server. There the bundle for the Remote groups comes behind it, so what only
            // these need never has to lie in a Local one.
            Add(BundleOf(_localShared, false));
            foreach (var bundle in byName.Where(IsWhole)) Add(bundle);
            Add(BundleOf(_shared, false));
            foreach (var bundle in byName) Add(bundle);
            return row;

            bool IsWhole(PlannedBundle bundle) => bundle.Local && bundle.AllNeeds.All(n => n.Local);

            void Add(PlannedBundle bundle)
            {
                if (!seen.Add(bundle)) return;
                foreach (var need in bundle.Needs) Add(need.Bundle);
                if (bundle.Group.MediaApart && !bundle.HoldsMedia) // its pictures stand right before it, if they can
                {
                    var media = BundleOf(bundle.Group, true);
                    if (!media.AllNeeds.Contains(bundle) && IsWhole(media) == IsWhole(bundle)) Add(media);
                }
                row.Add(bundle, row.Count);
            }
        }

        // The bundle for a file without an address: which bundles need it, which ones it needs, and whether it goes with the pictures.
        private PlannedBundle Choose(HashSet<PlannedBundle> users, List<PlannedBundle> needed, bool isMedia, Dictionary<PlannedBundle, int> row)
        {
            int from = needed.Select(b => row[b]).DefaultIfEmpty(0).Max();
            var first = users.OrderBy(b => row[b]).First(); // it needs none of the other users

            if (users.All(b => b == first || (b.Group == first.Group && !b.Group.Separate)))
            {
                var own = isMedia && first.Group.MediaApart ? BundleOf(first.Group, true) : first;
                return from <= row[own] && row[own] < row[first] ? own : first;
            }

            // The pictures of a user can need the file too.
            int to = users.Min(b => b.Group.MediaApart ? Math.Min(row[BundleOf(b.Group, false)], row[BundleOf(b.Group, true)]) : row[b]);
            bool isLocal = users.Any(b => b.Local);
            foreach (var group in _collectors.Where(g => g.Local == isLocal))
            {
                var main = BundleOf(group, false);
                var home = isMedia && group.MediaApart && row[BundleOf(group, true)] < row[main] ? BundleOf(group, true) : main;
                if (from <= row[home] && row[main] <= to) return home;
            }
            return needed.OrderByDescending(b => row[b]).First();
        }

        private PlannedBundle BundleOf(PlanGroup group, bool holdsMedia) => _bundles.Find(b => b.Group == group && b.HoldsMedia == holdsMedia);

        private PlannedBundle AddBundle(PlanGroup group, string name, bool holdsMedia)
        {
            var bundle = new PlannedBundle { Name = name, Group = group, HoldsMedia = holdsMedia, Local = group.Local };
            _bundles.Add(bundle);
            return bundle;
        }

        // Which bundle needs which, directly and in all, each with the first pair of files by path.
        private void Connect(IEnumerable<(PlannedFile From, PlannedFile To)> links)
        {
            foreach (var bundle in _bundles)
            {
                bundle.Needs.Clear();
                bundle.AllNeeds.Clear();
            }
            foreach (var (from, to) in links.Where(l => l.From.Bundle != l.To.Bundle)
                .OrderBy(l => _files.NameOf(l.From.File), StringComparer.Ordinal).ThenBy(l => _files.NameOf(l.To.File), StringComparer.Ordinal))
                if (from.Bundle.Needs.All(n => n.Bundle != to.Bundle))
                    from.Bundle.Needs.Add(new BundleNeed { Bundle = to.Bundle, FromFile = from.File, ToFile = to.File });
            foreach (var bundle in _bundles) bundle.Needs.Sort((a, b) => string.CompareOrdinal(a.Bundle.Name, b.Bundle.Name));
            foreach (var bundle in _bundles) Collect(bundle, bundle.AllNeeds);
        }

        private static void Collect(PlannedBundle bundle, HashSet<PlannedBundle> all)
        {
            foreach (var need in bundle.Needs)
                if (all.Add(need.Bundle)) Collect(need.Bundle, all);
        }

        /// <summary>
        /// Everything in these groups that a build cannot work with. Each one names the group and the file and says what to do.
        /// Nobody asks here who needs what, so what only the common files bring is found by the plan itself.
        /// </summary>
        public static IReadOnlyList<string> FindMistakes(IReadOnlyList<PlanGroup> groups, IPlanFiles files)
        {
            List<string> mistakes = FindMistakesInGroups(groups, files).ToList();
            if (mistakes.Count > 0) return mistakes; // such a file has no place yet, and so no bundle with a name

            var planner = new BundlePlanner(groups, files);
            List<PlannedBundle> bundles = planner.BundlesWithFiles();
            mistakes.AddRange(planner.FindDoubleNames(bundles));
            return mistakes.Count > 0 ? mistakes : FindMistakesOnServer(bundles).ToList();
        }

        private static IEnumerable<string> FindMistakesInGroups(IReadOnlyList<PlanGroup> groups, IPlanFiles files)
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

        // Only an entry can be like that. What Unity names as needed by another file always has something in it for an app.
        private IEnumerable<string> FindEmptyFiles() => _placed.Values.Where(f => !_needs.ContainsKey(f.File)).Select(f =>
            $"{Title(f.Bundle.Group)}: {_files.NameOf(f.File)} has nothing in it that an app can load. Delete the entry.");

        // The name of a bundle is the name of a file. On many disks "Forest" and "forest" are the same file, and no name can be a
        // file and a folder at once.
        private IEnumerable<string> FindDoubleNames(List<PlannedBundle> bundles)
        {
            var byName = new Dictionary<string, PlannedBundle>(StringComparer.OrdinalIgnoreCase);
            foreach (var bundle in bundles)
                if (byName.TryGetValue(bundle.Name, out var same))
                    yield return $"Two bundles would have the name '{same.Name}': {Who(same)} and {Who(bundle)}. {WhatToDo(same, bundle)}";
                else
                    byName.Add(bundle.Name, bundle);

            foreach (var bundle in bundles)
                for (int slash = bundle.Name.IndexOf('/'); slash >= 0; slash = bundle.Name.IndexOf('/', slash + 1))
                    if (byName.TryGetValue(bundle.Name.Substring(0, slash), out var file))
                        yield return $"'{file.Name}' would be a file and a folder at once: {Who(file)} has this name, and " +
                                     $"{Who(bundle)} is '{bundle.Name}'. {WhatToDo(file, bundle)}";

            string Who(PlannedBundle bundle) =>
                IsMade(bundle) ? "the bundle for the common files" :
                bundle.Group.Separate ? $"the bundle of '{_placed.Values.First(f => f.Bundle == bundle).NameInBundle}' in {Title(bundle.Group)}" : $"the bundle of {Title(bundle.Group)}";

            string WhatToDo(PlannedBundle one, PlannedBundle other)
            {
                if (one.Group == other.Group) return "Give one of the two another address.";
                if (!IsMade(one) && !IsMade(other)) return "Give one of the two groups another bundle name.";
                var (made, group) = IsMade(one) ? (one, other.Group) : (other, one.Group);
                return "Give the group another bundle name" +
                       (group.Local == made.Local && !group.Separate ? ", or let it collect the common files (CollectsShared)." : ".");
            }

            bool IsMade(PlannedBundle bundle) => bundle.Group == _shared || bundle.Group == _localShared;
        }

        // On the server a person has to find his way, and a disk may see no difference between capitals and small letters.
        private static IEnumerable<string> FindMistakesOnServer(List<PlannedBundle> bundles)
        {
            var files = new Dictionary<string, PlannedBundle>(StringComparer.OrdinalIgnoreCase);
            var folders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var bundle in bundles)
            {
                string folder = AssetBundleLayout.SafeFolder(bundle.Folder), file = AssetBundleLayout.SafeName(bundle.Name);
                if (string.Equals(folder.Split('/')[0], AssetBundleLayout.CatalogsFolder, StringComparison.OrdinalIgnoreCase))
                    yield return $"'{bundle.Name}' would lie in the folder '{folder}' on the server, and that is the one of the catalogs. " +
                                 $"Give {Title(bundle.Group)} another folder.";

                if (!folders.TryGetValue(folder, out string spelling)) folders.Add(folder, folder);
                else if (spelling != folder)
                    yield return $"The folders '{spelling}' and '{folder}' on the server differ only in capitals. Write them in one way.";

                if (files.TryGetValue(folder + "/" + file, out var same))
                    yield return $"The bundles '{same.Name}' and '{bundle.Name}' would both be called '{folder}/{file}' on the server. Give one another name.";
                else
                    files.Add(folder + "/" + file, bundle);
            }
        }

        private IEnumerable<string> FindCircles(List<PlannedBundle> bundles)
        {
            var circle = (from b in bundles from n in b.Needs where n.Bundle.AllNeeds.Contains(b) select (From: b, Need: n)).ToList();
            if (circle.Count == 0) yield break;
            foreach (var (from, need) in circle)
                yield return $"'{from.Name}' needs '{need.Bundle.Name}': " +
                             $"{_files.NameOf(need.FromFile)} needs {_files.NameOf(need.ToFile)}{Between(need)}";
            yield return "Put the two files of one of these lines into one bundle: the same group, with PackTogether and without MediaApart.";
        }

        // The common files that lead from the one to the other, as words for a message.
        private string Between(BundleNeed need)
        {
            var from = _placed[need.FromFile];
            var before = Follow(from);
            var names = new List<string>();
            for (var file = before[_placed[need.ToFile]]; file != from; file = before[file]) names.Insert(0, _files.NameOf(file.File));
            return names.Count == 0 ? "" : $" through {string.Join(", ", names)}";
        }

        private static void StopAt(string what, IEnumerable<string> found)
        {
            var lines = found.ToList();
            if (lines.Count > 0) throw new ContentDeliveryException($"{what}:\n- {string.Join("\n- ", lines)}");
        }
    }
}
