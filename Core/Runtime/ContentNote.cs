using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;

// The tests run the rules on a disk of their own, which gets full and stops at any byte of the note.
[assembly: InternalsVisibleTo("PFound.ContentDelivery.Core.Tests")]

namespace PFound.ContentDelivery.Core
{
    /// <summary>A content that this device has loaded, as the note names it. The default value is none.</summary>
    internal readonly struct NotedContent
    {
        public readonly string Catalog; // the file name of its catalog, which is the name of the content
        public readonly string Hash;    // of that file after the download: a later start sees whether the bytes are the same

        public NotedContent(string catalog, string hash)
        {
            Catalog = catalog;
            Hash = hash;
        }

        public bool IsNone => string.IsNullOrEmpty(Catalog);
    }

    /// <summary>
    /// What a device knows about the contents it has loaded, as plain data. What follows from it is decided in
    /// <see cref="InstalledContent"/>. As a text it has lines with key=value like the pointer files.
    /// </summary>
    internal sealed class ContentNote
    {
        // So many contents with a doubt and so many bad ones are remembered, then the oldest fall out: the note must not grow
        // for ever.
        private const int Remembered = 20;

        public readonly string AppVersion;
        public readonly string CatalogInTheApp; // empty when the app has none

        // They stand in a line: the server has named each of them after the one before it. No content stands at two places.
        public NotedContent Good;  // the last one that has worked
        public NotedContent Trial; // has to show that it works
        public NotedContent Next;  // complete, waits for its first start

        // How much speaks against a content: starts have taken it and have not said that it works. By its name and not beside the
        // trial: it can lose its place in the line and come back, and must not have new starts then. The last one that was
        // taken stands at the end.
        private readonly List<(string Catalog, int Doubt)> _doubts = new List<(string, int)>();
        private readonly List<string> _bad = new List<string>();

        public ContentNote(string appVersion, string catalogInTheApp)
        {
            AppVersion = appVersion;
            CatalogInTheApp = catalogInTheApp;
        }

        /// <summary>What does not work on this device, the oldest first.</summary>
        public IReadOnlyList<string> Bad => _bad;

        /// <summary>The contents against which so much speaks, or more.</summary>
        public IReadOnlyList<string> WithDoubt(int least) =>
            _doubts.FindAll(one => one.Doubt >= least).ConvertAll(one => one.Catalog);

        /// <summary>None is 0. What the numbers mean is decided in <see cref="InstalledContent"/>.</summary>
        public int DoubtOf(string catalog) => _doubts.Find(one => one.Catalog == catalog).Doubt;

        public void SetDoubt(string catalog, int doubt)
        {
            _doubts.RemoveAll(one => one.Catalog == catalog);
            if (doubt > 0) Remember(_doubts, (catalog, doubt));
        }

        public bool IsBad(string catalog) => _bad.Contains(catalog);

        public void CallBad(string catalog)
        {
            SetDoubt(catalog, 0);
            Forget(catalog);
            Remember(_bad, catalog);
        }

        /// <summary>The content with this name, wherever it stands in the line; none when it does not.</summary>
        public NotedContent Find(string catalog) =>
            Good.Catalog == catalog ? Good : Trial.Catalog == catalog ? Trial : Next.Catalog == catalog ? Next : default;

        /// <summary>
        /// Puts the content at the end of the line. When it stands in the line already, it keeps its place. It is not bad any more:
        /// what is loaded gets its starts.
        /// </summary>
        public void Add(NotedContent content)
        {
            _bad.Remove(content.Catalog);
            if (Good.Catalog == content.Catalog) Good = content;
            else if (Trial.Catalog == content.Catalog) Trial = content;
            else Next = content;
        }

        /// <summary>Takes the content out of the line, wherever it stands.</summary>
        public void Forget(string catalog)
        {
            if (Good.Catalog == catalog) Good = default;
            if (Trial.Catalog == catalog) Trial = default;
            if (Next.Catalog == catalog) Next = default;
        }

        private static void Remember<T>(List<T> list, T newest)
        {
            list.Add(newest);
            if (list.Count > Remembered) list.RemoveAt(0);
        }

        public string ToText()
        {
            var text = new StringBuilder();
            Add("app", AppVersion);
            Add("appCatalog", CatalogInTheApp);
            AddContent("good", Good);
            AddContent("trial", Trial);
            AddContent("next", Next);
            foreach (var (catalog, doubt) in _doubts) Add("doubt", doubt + " " + catalog);
            foreach (string catalog in _bad) Add("bad", catalog);
            return text.ToString();

            void Add(string key, string value) => text.Append(key).Append('=').Append(value).Append('\n');

            void AddContent(string key, NotedContent content)
            {
                if (content.IsNone) return;
                Add(key, content.Catalog);
                Add(key + "Hash", content.Hash);
            }
        }

        /// <summary>
        /// Never fails. Another version of this library may have written the text: what it says more is passed over, and what
        /// it does not say is empty.
        /// </summary>
        public static ContentNote FromText(string text)
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            var doubts = new List<(string, int)>();
            var bad = new List<string>();
            foreach (string line in text.Split('\n'))
            {
                int divider = line.IndexOf('='); // the first one: a name can hold more of them
                if (divider < 0) continue;
                string key = line.Substring(0, divider), value = line.Substring(divider + 1);
                if (key == "doubt" && TryReadDoubt(value, out var doubt)) doubts.Add(doubt);
                else if (key == "bad") bad.Add(value);
                else values[key] = value;
            }

            var note = new ContentNote(Value("app"), Value("appCatalog"))
            {
                Good = new NotedContent(Value("good"), Value("goodHash")),
                Trial = new NotedContent(Value("trial"), Value("trialHash")),
                Next = new NotedContent(Value("next"), Value("nextHash")),
            };
            note._doubts.AddRange(doubts);
            note._bad.AddRange(bad);
            return note;

            string Value(string key) => values.TryGetValue(key, out string value) ? value : string.Empty;
        }

        // The number stands first, because a name can hold anything.
        private static bool TryReadDoubt(string value, out (string Catalog, int Doubt) doubt)
        {
            string[] parts = value.Split(new[] { ' ' }, 2);
            bool isNumber = int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int number);
            doubt = (parts[parts.Length - 1], number);
            return isNumber && parts.Length == 2;
        }
    }

    /// <summary>
    /// The note on the disk. The app can end at any moment, also while it writes. The next start then reads the old note or the
    /// new one, never something between them and never none. The last line is the hash of all lines before it, so a note that
    /// was cut off or damaged is not taken for a whole one.
    /// </summary>
    internal sealed class NoteFile
    {
        // Neither the name of a catalog nor a hash, so it is never taken for a file of a content.
        public const string FileName = "installed-content.txt";
        public const string MarkerName = "installed-content.begun";

        private const string HashKey = "hash=";
        private const string NotKnown = ""; // no note has this text

        private readonly IDownloadsFolder _folder;
        private string _onDisk = NotKnown; // the text that the next start would find
        private bool _isUnfinished;        // the only whole note does not have its name yet

        public NoteFile(IDownloadsFolder folder) { _folder = folder; }

        /// <summary>The note that was read last was written for another version of the app.</summary>
        public bool IsOfAnotherVersion { get; private set; }

        /// <summary>
        /// The note of the last start. An empty one when there is none or a damaged one, and when it was written for another
        /// version of the app or with another catalog in it: after an update from the store the content of the app wins.
        /// </summary>
        public ContentNote Read(string appVersion, string catalogInTheApp)
        {
            // A file gets its name in two steps, first the old one goes. When the app has ended between them, only the
            // unfinished note is there, and it is whole.
            bool isThere = TryRead(FileName, out string text);
            _isUnfinished = !isThere && TryRead(UnfinishedFile.NameOf(FileName), out text);

            ContentNote note = isThere || _isUnfinished ? ContentNote.FromText(text) : new ContentNote(appVersion, catalogInTheApp);
            IsOfAnotherVersion = note.AppVersion != appVersion;
            if (IsOfAnotherVersion || note.CatalogInTheApp != catalogInTheApp)
            {
                note = new ContentNote(appVersion, catalogInTheApp);
                _isUnfinished = false; // not worth keeping
            }
            // An old note is as good as an empty one, so it does not have to be replaced. Only one of another version does, or every
            // later start would take itself for the first one of this version.
            _onDisk = IsOfAnotherVersion ? NotKnown : note.ToText();
            return note;
        }

        private bool TryRead(string file, out string text)
        {
            text = string.Empty;
            if (!_folder.TryRead(file, out byte[] bytes)) return false;
            string all = Encoding.UTF8.GetString(bytes);
            int end = all.LastIndexOf(HashKey, StringComparison.Ordinal);
            if (end < 0) return false;
            text = all.Substring(0, end);
            return all == WithHash(text);
        }

        /// <summary>
        /// Writes the note when it has changed. False when that does not work, because the device is full or the folder must not
        /// be written.
        /// </summary>
        public bool TryWrite(ContentNote note)
        {
            string text = note.ToText();
            if (text == _onDisk) return true;

            // The unfinished one is the only whole note. It gets its name before it is written over, or a second end at the wrong
            // moment would leave none.
            if (_isUnfinished && !_folder.TryFinish(FileName)) return false;
            _isUnfinished = false;

            if (!_folder.TryWriteUnfinished(FileName, Encoding.UTF8.GetBytes(WithHash(text)))) return false;
            _isUnfinished = true;
            _onDisk = NotKnown;
            if (!_folder.TryFinish(FileName)) return false;
            _isUnfinished = false;
            _onDisk = text;
            return true;
        }

        /// <summary>
        /// An empty file beside the note: a session has taken the good content and has not said yet how it is. That happens in
        /// every start, and the note itself is only written when there is news.
        /// </summary>
        public bool IsMarked => _folder.TryGetSize(MarkerName, out _);

        public void Mark() => _folder.MakeEmpty(MarkerName);

        public void Unmark()
        {
            if (IsMarked) _folder.Delete(MarkerName);
        }

        /// <summary>Takes away what a write that was cut off has left. When only the unfinished note is whole, it stays.</summary>
        public void DeleteLeftover()
        {
            if (!_isUnfinished) _folder.Delete(UnfinishedFile.NameOf(FileName));
        }

        private static string WithHash(string text) => text + HashKey + ContentHash.Compute(Encoding.UTF8.GetBytes(text)) + "\n";
    }

    /// <summary>
    /// The packs that somebody has asked for on this device, one name in each line. Not in the note: that one is about contents
    /// and begins anew with each version of the app, and a pack stays wanted. Those that somebody has given up stand there too, with
    /// a sign before the name, until somebody asks for them again: so one write changes both.
    /// </summary>
    internal sealed class AskedPacks
    {
        public const string FileName = "asked-packs.txt"; // neither the name of a catalog nor a hash, as with the note

        private const string GivenUpSign = "- ";

        private readonly IDownloadsFolder _folder;
        private readonly List<string> _names = new List<string>();
        private readonly List<string> _givenUp = new List<string>();
        private bool _isOnDisk = true;

        public AskedPacks(IDownloadsFolder folder)
        {
            _folder = folder;
            bool isThere = folder.TryRead(FileName, out byte[] bytes) || folder.TryRead(UnfinishedFile.NameOf(FileName), out bytes);
            if (!isThere) return;
            foreach (string line in Encoding.UTF8.GetString(bytes).Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
                if (line.StartsWith(GivenUpSign, StringComparison.Ordinal)) _givenUp.Add(line.Substring(GivenUpSign.Length));
                else _names.Add(line);
            _givenUp.RemoveAll(_names.Contains); // an earlier version of the app does not know the sign and adds the name below it
        }

        public IReadOnlyList<string> Names => _names;

        public IReadOnlyList<string> GivenUp => _givenUp;

        public void Add(string pack) => Move(pack, _givenUp, _names);

        public void GiveUp(string pack) => Move(pack, _names, _givenUp);

        private void Move(string pack, List<string> from, List<string> to)
        {
            bool isNew = from.Remove(pack);
            if (!to.Contains(pack))
            {
                to.Add(pack);
                isNew = true;
            }
            if (isNew) _isOnDisk = false;
            Write();
        }

        /// <summary>Does nothing when the file says it already. When there was no room before, there may be some now.</summary>
        public void Write()
        {
            if (_isOnDisk) return;
            string text = string.Join("\n", _names.Concat(_givenUp.Select(pack => GivenUpSign + pack)));
            _isOnDisk = _folder.TryWriteUnfinished(FileName, Encoding.UTF8.GetBytes(text)) && _folder.TryFinish(FileName);
        }
    }

    /// <summary>
    /// The folder of the downloads, as far as the note and the rules need it. What does not work there is an answer and no
    /// exception, because a start goes on without it. The real one tells the reason, see <see cref="FileTrouble"/>.
    /// </summary>
    internal interface IDownloadsFolder
    {
        /// <summary>False when the file is not there or cannot be read.</summary>
        bool TryRead(string file, out byte[] bytes);

        /// <summary>False when the file is not there.</summary>
        bool TryGetSize(string file, out long bytes);

        /// <summary>Reads the whole file. False when it is not there or cannot be read.</summary>
        bool TryHash(string file, IContentHasher hasher, out string hash);

        /// <summary>The names of all files that lie directly in the folder.</summary>
        IReadOnlyList<string> Files();

        /// <summary>Writes a file under its unfinished name, see <see cref="UnfinishedFile"/>.</summary>
        bool TryWriteUnfinished(string file, byte[] bytes);

        /// <summary>Gives an unfinished file its name, in place of an older one.</summary>
        bool TryFinish(string file);

        /// <summary>Makes a file without anything in it. When that does not work, there is none.</summary>
        void MakeEmpty(string file);

        /// <summary>What cannot be deleted stays.</summary>
        void Delete(string file);
    }

    internal sealed class DownloadsFolder : IDownloadsFolder
    {
        private readonly string _path;

        public DownloadsFolder(string path) { _path = path; }

        public bool TryRead(string file, out byte[] bytes)
        {
            byte[] read = Array.Empty<byte>();
            bool isRead = File.Exists(PathOf(file)) && Try(PathOf(file), "read", () => read = File.ReadAllBytes(PathOf(file)));
            bytes = read;
            return isRead;
        }

        public bool TryGetSize(string file, out long bytes)
        {
            var info = new FileInfo(PathOf(file));
            bytes = info.Exists ? info.Length : 0;
            return info.Exists;
        }

        public bool TryHash(string file, IContentHasher hasher, out string hash)
        {
            string computed = string.Empty;
            bool isRead = File.Exists(PathOf(file)) && Try(PathOf(file), "read", () => computed = hasher.ComputeFile(PathOf(file)));
            hash = computed;
            return isRead;
        }

        public IReadOnlyList<string> Files()
        {
            var names = new List<string>();
            if (!Directory.Exists(_path)) return names; // nothing was ever loaded
            Try(_path, "read", () =>
            {
                foreach (string path in Directory.GetFiles(_path)) names.Add(Path.GetFileName(path));
            });
            return names;
        }

        public bool TryWriteUnfinished(string file, byte[] bytes) => Try(PathOf(file), "written", () =>
        {
            Directory.CreateDirectory(_path);
            File.WriteAllBytes(UnfinishedFile.NameOf(PathOf(file)), bytes);
        });

        public bool TryFinish(string file) => Try(PathOf(file), "written", () => UnfinishedFile.Finish(PathOf(file)));

        public void MakeEmpty(string file) => Try(PathOf(file), "written", () => File.WriteAllBytes(PathOf(file), Array.Empty<byte>()));

        public void Delete(string file) => FileTrouble.DeleteOrTell(PathOf(file));

        private string PathOf(string file) => Path.Combine(_path, file);

        private static bool Try(string path, string what, Action work)
        {
            try
            {
                work();
                return true;
            }
            catch (Exception e) when (FileError.Is(e))
            {
                FileTrouble.Tell(path, what, e);
                return false;
            }
        }
    }
}
