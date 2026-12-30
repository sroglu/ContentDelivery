using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PFound.Compression;
using static PFound.ContentDelivery.Core.Tests.Program;

namespace PFound.ContentDelivery.Core.Tests
{
    /// <summary>
    /// Which content a start takes: every rule alone, every promise alone, all promises together in thousands of lives of a
    /// tablet as chance wants them, and whole starts with real files.
    /// </summary>
    internal static class InstalledContentTests
    {
        public static void RunAll(string temp)
        {
            Program.Run("ContentNote: its text says everything, and nothing in a text can break the reading", Note_Text);
            Program.Run("ContentNote: a note that is cut off or changed at any byte is an empty one", NoteFile_OnlyWholeOnes);
            Program.Run("ContentNote: the app ends at any moment of two writes, and the old or the new note is there", NoteFile_EndsAnywhere);
            Program.Run("ContentNote: a full disk keeps the old note, and the next write works again", NoteFile_NoRoom);
            Program.Run("ContentNote: it remembers the last twenty contents with a doubt and the last twenty bad ones", Note_RemembersTwenty);

            Program.Run("InstalledContent: a new device takes the content of the app", Open_NewDevice);
            Program.Run("InstalledContent: another version of the app, or another catalog in it, forgets everything", Open_AnotherApp);
            Program.Run("InstalledContent: the newest complete content is chosen, an incomplete one keeps its place", Choose_NewestComplete);
            Program.Run("InstalledContent: complete is a right catalog and every bundle with its size, here or in the app", Choose_Complete);
            Program.Run("InstalledContent: two starts without the word are bad, also when the next content waits already", Choose_TwoStarts);
            Program.Run("InstalledContent: a start on trial is counted on the disk before it begins", Begin_CountsFirst);
            Program.Run("InstalledContent: when the note cannot be written, nothing on trial is taken", Begin_NotCounted);
            Program.Run("InstalledContent: there is room again in the same start, and nothing false is noted and nothing lost", Begin_RoomAgain);
            Program.Run("InstalledContent: a content that has worked can end the app later, and four such starts are enough", Good_EndsTheApp);
            Program.Run("InstalledContent: a start with a good content leaves an empty file until the word, and nothing else", Good_Marker);
            Program.Run("InstalledContent: the app is closed at any moment of a start with a good content, and it is one start", Good_ClosedAnywhere);
            Program.Run("InstalledContent: after a start without the word all bytes are compared, and a damaged file comes again", Open_DamagedFile);
            Program.Run("InstalledContent: a damaged file that cannot be deleted makes no content bad, another one is taken until it is gone", Open_StuckFile);
            Program.Run("InstalledContent: a start that ends in the background counts half", Background_CountsHalf);
            Program.Run("InstalledContent: the background says nothing before the beginning, after the word and about the app", Background_NothingToCount);
            Program.Run("InstalledContent: the app ends while it notes the background, or the disk is full", Background_NotWritten);
            Program.Run("InstalledContent: every answer to a name of the server", Judge_EveryAnswer);
            Program.Run("InstalledContent: a name is compared with the version of the app, however that is written", Judge_Versions);
            Program.Run("InstalledContent: only what the clean-up knows as a catalog is ever loaded", Judge_OddNames);
            Program.Run("InstalledContent: the server goes back, to each place in the line and to what is not known", Judge_GoesBack);
            Program.Run("InstalledContent: what the server takes back while it runs does not become good", Judge_WhileItRuns);
            Program.Run("InstalledContent: the chosen content can have lost a file when the server names it", Judge_LostAFile);
            Program.Run("InstalledContent: what is ready is taken at once, after the beginning at the next start", Ready_NowOrNext);
            Program.Run("InstalledContent: an app with its own content hears of a good download that is here", AnotherWaits_WithTheContentOfTheApp);
            Program.Run("InstalledContent: the app ends anywhere while a pack is given up, and then it is whole or gone", GiveUpPack_EndsAnywhere);
            Program.Run("InstalledContent: a pack is given up on a full device, and asked for again", GiveUpPack_FullDisk);
            Program.Run("InstalledContent: the app ends anywhere while a pack is given up on a full device, and it stays given up", GiveUpPack_FullDiskEndsAnywhere);
            Program.Run("InstalledContent: a pack is given up on a full device while it is in use, and noted when it is closed", GiveUpPack_FullDiskInUse);
            Program.Run("InstalledContent: a pack that stands in the note as wanted and as given up is wanted", GiveUpPack_BothInTheNote);
            Program.Run("InstalledContent: a pack that is given up is not here, also when the device does not delete its file", GiveUpPack_StuckFile);
            Program.Run("InstalledContent: what is ready too late, or was not asked for, is not taken", Ready_NotAskedFor);
            Program.Run("InstalledContent: what is not complete is not ready, and says so", Ready_NotComplete);
            Program.Run("InstalledContent: what works is good and is not counted any more", Works_IsGood);
            Program.Run("InstalledContent: what does not work is bad, and the content of the app goes on", Fails_IsBad);
            Program.Run("InstalledContent: a damaged file allows one more start, and three more of a good content", Fails_DamagedFile);
            Program.Run("InstalledContent: before a content is given up, all its files are compared", LookForDamage_BeforeItIsGivenUp);
            Program.Run("InstalledContent: the clean-up keeps what is needed and what is not ours", Sweep_KeepsWhatIsNeeded);
            Program.Run("InstalledContent: the clean-up keeps an unfinished note that is the only one", Sweep_OnlyUnfinishedNote);
            Program.Run("InstalledContent: the clean-up deletes no bundle when it cannot know who needs it", Sweep_CatalogNotReadable);
            Program.Run("InstalledContent: the clean-up keeps what the note on a full disk still names, and makes room", Sweep_FullDisk);
            Program.Run("InstalledContent: a catalog is kept whole or not at all, and only the one that is wanted", Keep_WholeOrNot);
            Program.Run("InstalledContent: bundles are only loaded for a catalog that is wanted and lies in its place", MissingBundles_CatalogFirst);
            Program.Run("InstalledContent: a bundle with a wrong size is loaded again", MissingBundles_WrongSize);
            Program.Run("InstalledContent: a wrong size in a catalog takes no file away from another content", MissingBundles_WrongSizeInCatalog);
            Program.Run("InstalledContent: calls in a wrong order are told", WrongOrder);
            Program.Run("InstalledContent: an app without content inside", NothingInside);
            Program.Run("InstalledContent: an app without content inside never gives up the last content that it has", NothingInside_NeverEmpty);
            Program.Run("InstalledContent: what takes long is done beside the thread of the caller", BesideTheCaller);

            Program.Run("Promise: there is always a complete content to take, whatever files are gone", Promise_AlwaysComplete);
            Program.Run("Promise: broken content is taken twice at most, once when the app can say it, four times when it hangs, and is never loaded again", Promise_BrokenContent);
            Program.Run("Promise: the newest content is taken by the start that finds it, or by the next one", Promise_NewestContent);
            Program.Run("Promise: the devices go back with the server", Promise_GoBack);
            Program.Run("Promise: no file in use is deleted, and after the word nothing is left that nobody needs", Promise_Files);
            Program.Run("Promise: a start without news writes nothing", Promise_WritesNothing);
            Program.Run("Promise: an app that is closed at any moment leaves the content that does not work", Promise_ClosedAnywhere);

            Program.Run("Promises: all of them hold after every step of thousands of lives in which everything goes wrong", Promises_InEveryLife);

            Program.Run("InstalledContent, real files: a new content comes, works, and the old one goes", () => RealFiles_NewContent(temp));
            Program.Run("InstalledContent, real files: every state in which an end can leave the note", () => RealFiles_NoteAfterAnEnd(temp));
            Program.Run("InstalledContent, real files: a folder that must not be written", () => RealFiles_NotWritable(temp));
            Program.Run("InstalledContent, real files: a damaged file that cannot be deleted", () => RealFiles_StuckFile(temp));
            Program.Run("InstalledContent, real files: what the disk refuses is told, each file once", () => RealFiles_WhatIsRefused(temp));
        }

        // ---- a tablet without files --------------------------------------------------------------

        /// <summary>The app has ended, by itself or because somebody has closed it.</summary>
        private sealed class AppEnded : Exception { }

        /// <summary>
        /// The folder of the downloads in memory. It can refuse to be written, and the app can end at every moment in which
        /// something changes.
        /// </summary>
        private sealed class FakeDisk : IDownloadsFolder
        {
            public enum Trouble
            {
                None,
                NoRoom,         // a file is written up to its middle
                NoFlush,        // a finished file does not get to the storage
                NoRename,       // the old file is gone, and the new one does not get its name
            }

            public const int NeverEnds = int.MaxValue;

            public readonly Dictionary<string, byte[]> Stored = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            public readonly HashSet<string> Stuck = new HashSet<string>(StringComparer.Ordinal); // files that it does not delete
            public Trouble Has;
            public int MomentsLeft = NeverEnds;                       // until the app ends
            public Func<int, int> CutAt = length => length / 2;       // so many bytes are there in the middle of a write
            public Action<string> Deleting = _ => { };
            public int Writes;                                        // of files that are not empty
            public int Refused;                                       // so many of them have not worked
            public int MadeEmpty;
            public int Hashed;

            public void Moment()
            {
                if (MomentsLeft != NeverEnds && MomentsLeft-- <= 0) throw new AppEnded();
            }

            /// <summary>Does something in an app that ends after so many moments, if it is not done before.</summary>
            public void EndAfter(int moments, Action act)
            {
                MomentsLeft = moments;
                try { act(); }
                catch (AppEnded) { }
                MomentsLeft = NeverEnds;
            }

            public bool TryRead(string file, out byte[] bytes) => Stored.TryGetValue(file, out bytes);

            public bool TryGetSize(string file, out long bytes)
            {
                bool isThere = Stored.TryGetValue(file, out byte[] stored);
                bytes = isThere ? stored.Length : 0;
                return isThere;
            }

            public bool TryHash(string file, IContentHasher hasher, out string hash)
            {
                Hashed++;
                bool isThere = Stored.TryGetValue(file, out byte[] stored);
                hash = isThere ? hasher.Compute(stored) : string.Empty;
                return isThere;
            }

            public IReadOnlyList<string> Files() => new List<string>(Stored.Keys);

            public void PutBack(IReadOnlyDictionary<string, byte[]> files)
            {
                Stored.Clear();
                foreach (var file in files) Stored.Add(file.Key, file.Value);
            }

            public bool TryWriteUnfinished(string file, byte[] bytes)
            {
                Writes++;
                Moment();
                Stored[UnfinishedFile.NameOf(file)] = bytes.Take(CutAt(bytes.Length)).ToArray();
                Moment();
                if (Has == Trouble.NoRoom) return Refuse();
                Stored[UnfinishedFile.NameOf(file)] = bytes;
                Moment();
                return true;
            }

            // In the steps of UnfinishedFile.Finish.
            public bool TryFinish(string file)
            {
                Writes++;
                if (Has == Trouble.NoFlush || !Stored.TryGetValue(UnfinishedFile.NameOf(file), out byte[] bytes)) return Refuse();
                Stored.Remove(file);
                Moment();
                if (Has == Trouble.NoRename) return Refuse();
                Stored.Remove(UnfinishedFile.NameOf(file));
                Stored[file] = bytes;
                Moment();
                return true;
            }

            private bool Refuse()
            {
                Refused++;
                return false;
            }

            public void MakeEmpty(string file)
            {
                Moment();
                if (Has == Trouble.NoRoom) return;
                MadeEmpty++;
                Stored[file] = Array.Empty<byte>();
                Moment();
            }

            public void Delete(string file)
            {
                Moment();
                if (Stored.ContainsKey(file)) Deleting(file);
                if (!Stuck.Contains(file)) Stored.Remove(file);
            }
        }

        /// <summary>The digits of the bytes are their hash. So no two files have the same one.</summary>
        private sealed class DigitHasher : IContentHasher
        {
            private const string Digits = "0123456789abcdef";

            public string Compute(byte[] data)
            {
                var digits = new char[2 * data.Length];
                for (int i = 0; i < digits.Length; i++) digits[i] = Digits[i % 2 == 0 ? data[i / 2] >> 4 : data[i / 2] & 15];
                return new string(digits).PadLeft(16, '0');
            }

            public string ComputeFile(string path) => throw new NotSupportedException();
            public bool Verify(byte[] data, string expectedHash) => Compute(data) == expectedHash;
        }

        private static readonly IContentHasher Hasher = new DigitHasher();

        /// <summary>A content as the owner makes it. The file of its catalog holds only its name.</summary>
        private class Content
        {
            public readonly string Name;
            public readonly Catalog Catalog;

            public Content(string name, IEnumerable<CatalogBundle> bundles, params CatalogPack[] packs)
            {
                Name = name;
                Catalog = new Catalog(bundles, Array.Empty<CatalogAsset>(), null, packs);
            }

            public byte[] File => BytesOf(Name);
            public string Hash => HashOf(Name);
            public IEnumerable<string> BundleFiles => Catalog.AllBundles.Select(bundle => bundle.Hash);
            public override string ToString() => Name;
        }

        // What a file is called in the tests is also what stands in it. A bundle lies there under the hash of that.
        private static byte[] BytesOf(string name) => Encoding.UTF8.GetBytes(name);

        private static string HashOf(string name) => Hasher.Compute(BytesOf(name));

        private static CatalogBundle Bundle(string name) =>
            new CatalogBundle { Name = name, Hash = HashOf(name), SizeBytes = BytesOf(name).Length };

        /// <summary>A tablet with an app. The forest is inside of the app, every newer content brings a lake of its own.</summary>
        private sealed class Tablet
        {
            public readonly FakeDisk Disk = new FakeDisk();
            public string AppVersion = "1.0";
            public Content InTheApp;
            private readonly Dictionary<string, Content> _contents = new Dictionary<string, Content>();

            public Tablet() { InTheApp = Make(3, "forest"); }

            public Content Make(int build) => Make(build, "forest", "lake" + build);

            public Content Make(int build, params string[] bundles) =>
                Make("catalog_camp_v1.0_b" + build + "_prod_" + (build % 16).ToString("x") + "0.lzma", bundles.Select(Bundle));

            public Content Make(string name, IEnumerable<CatalogBundle> bundles) => Add(new Content(name, bundles));

            public Content Add(Content content) => _contents[content.Name] = content;

            /// <summary>As the next start does it.</summary>
            public InstalledContent Open() => OpenWith(Decode);

            public InstalledContent OpenWith(Func<byte[], Catalog> decode) =>
                new InstalledContent(Disk, AppVersion, InTheApp.Name, new DownloadedFiles(Disk, IsInTheApp, decode, Hasher));

            private Catalog Decode(byte[] bytes) => _contents.TryGetValue(Encoding.UTF8.GetString(bytes), out Content content)
                ? content.Catalog : throw new ContentDeliveryException("These bytes are no catalog.");

            private bool IsInTheApp(CatalogBundle bundle) => InTheApp.BundleFiles.Contains(bundle.Hash);

            public ContentNote Note => new NoteFile(Disk).Read(AppVersion, InTheApp.Name);

            /// <summary>Brings the tablet into a state that would take many starts.</summary>
            public void Write(Action<ContentNote> change)
            {
                ContentNote note = Note;
                change(note);
                var file = new NoteFile(Disk);
                file.Read(AppVersion, InTheApp.Name);
                Assert(file.TryWrite(note), "the note is written");
            }

            /// <summary>Lays all its files there and says where it stands in the line.</summary>
            public NotedContent Bring(Content content)
            {
                Disk.Stored[content.Name] = content.File;
                foreach (CatalogBundle bundle in content.Catalog.AllBundles)
                    if (!IsInTheApp(bundle)) Disk.Stored[bundle.Hash] = BytesOf(bundle.Name);
                return new NotedContent(content.Name, content.Hash);
            }

            /// <summary>Returns whether it is ready then.</summary>
            public bool Load(InstalledContent session, Content content)
            {
                Fetch(session, content);
                return session.Ready(content.Name);
            }

            public void Fetch(InstalledContent session, Content content)
            {
                session.Keep(content.Name, content.File);
                foreach (CatalogBundle bundle in session.MissingBundles(content.Name, content.Catalog))
                    Disk.Stored[bundle.Hash] = BytesOf(bundle.Name);
            }

            /// <summary>The server names a content in time, and it is loaded in time.</summary>
            public InstalledContent Start(Content named)
            {
                InstalledContent session = Open();
                if (session.Judge(named.Name) == ContentVerdict.Load) Load(session, named);
                session.Begin();
                return session;
            }

            public InstalledContent StartWithoutInternet()
            {
                InstalledContent session = Open();
                session.Begin();
                return session;
            }

            /// <summary>The content of this start is good afterwards.</summary>
            public void StartThatWorks(Content named)
            {
                InstalledContent session = Start(named);
                session.Works();
                session.Sweep();
            }
        }

        /// <summary>So much speaks against the content for the start that comes next, before that one is counted itself.</summary>
        private static int DoubtInTheNextStart(Tablet tablet, Content good)
        {
            InstalledContent next = tablet.Open();
            next.Judge(tablet.Make(9).Name); // it does not get here, and what this start knows is written with the first beginning
            next.Begin();
            int doubt = tablet.Note.DoubtOf(good.Name);
            return doubt == 0 ? 0 : doubt - AStartOfGood;
        }

        /// <summary>How often it is taken when each of these starts ends without the word.</summary>
        private static int StartsWith(Content content, Func<InstalledContent> start)
        {
            const int ForEver = 20;
            int starts = 0;
            while (starts < ForEver && start().Chosen == content.Name) starts++;
            return starts;
        }

        private static IReadOnlyList<CatalogBundle> MissingBundles(this InstalledContent session, string catalog, Catalog opened) =>
            session.MissingBundlesAsync(catalog, opened).GetAwaiter().GetResult();

        private static string Missing(InstalledContent session, Content content) =>
            string.Join(" ", session.MissingBundles(content.Name, content.Catalog).Select(bundle => bundle.Name));

        // ---- the note ----------------------------------------------------------------------------

        private static void Note_Text()
        {
            var note = new ContentNote("1.0 (b=2)", "catalog_app.lzma")
            {
                Good = new NotedContent("catalog_a=1.lzma", "aa"),
                Trial = new NotedContent("catalog_b.lzma", "bb"),
                Next = new NotedContent("catalog_c.lzma", "cc"),
            };
            note.SetDoubt("4 names = 1 doubt", 4);
            foreach (int doubt in new[] { 2, 7 }) note.SetDoubt("y", doubt);
            note.SetDoubt("z", 3);
            note.CallBad("z");

            ContentNote read = ContentNote.FromText(note.ToText());
            AssertEqual(note.ToText(), read.ToText(), "nothing is lost");
            AssertEqual("1.0 (b=2) catalog_app.lzma", read.AppVersion + " " + read.CatalogInTheApp, "the app");
            AssertEqual("catalog_a=1.lzma aa", read.Good.Catalog + " " + read.Good.Hash, "a name with the sign that divides");
            AssertEqual("4 7 0", read.DoubtOf("4 names = 1 doubt") + " " + read.DoubtOf("y") + " " + read.DoubtOf("z"), "the doubts by name");
            AssertEqual("y", string.Join(" ", read.WithDoubt(5)), "and by how large they are");
            Assert(read.IsBad("z") && !read.IsBad("y"), "the bad ones");

            // Written by another version of this library.
            read = ContentNote.FromText("app=1.0\nnobody knows this line\n=\ncolour=blue\ngood=catalog_a.lzma\n\n" +
                "doubt=\ndoubt=4\ndoubt=x y\ndoubt=-4 y\ndoubt=99999999999 y\ndoubt=4 y\n");
            AssertEqual("1.0 catalog_a.lzma", read.AppVersion + " " + read.Good.Catalog, "what it knows");
            AssertEqual("y 4", string.Join(" ", read.WithDoubt(0)) + " " + read.DoubtOf("y"), "only what is a doubt");
            Assert(read.Good.Hash.Length == 0 && read.CatalogInTheApp.Length == 0 && read.Trial.IsNone, "the rest is empty");
            Assert(ContentNote.FromText("").Good.IsNone, "nothing at all");
        }

        private static byte[] WholeNote(string text) =>
            Encoding.UTF8.GetBytes(text + "hash=" + ContentHash.Compute(Encoding.UTF8.GetBytes(text)) + "\n");

        private static void NoteFile_OnlyWholeOnes()
        {
            var tablet = new Tablet();
            tablet.Write(note => note.CallBad("broken"));
            byte[] whole = tablet.Disk.Stored[NoteFile.FileName];
            Assert(tablet.Note.IsBad("broken"), "the whole one is read");

            for (int length = 0; length < whole.Length; length++)
                AssertEmpty(whole.Take(length).ToArray(), "cut off after " + length + " bytes");
            for (int at = 0; at < whole.Length; at++)
            {
                var changed = (byte[])whole.Clone();
                changed[at] ^= 1;
                AssertEmpty(changed, "another byte at " + at);
            }
            foreach (string text in new[] { "hash=", "hash=\n", "{\"error\":\"please log in\"}", "\0\0\0\0\0\0\0\0" })
                AssertEmpty(Encoding.UTF8.GetBytes(text), text);
            foreach (string text in new[] { "", "\n", "something else\n", "bad=broken\n" })
                AssertEmpty(WholeNote(text), "whole, but not for this app: " + text);

            void AssertEmpty(byte[] bytes, string what)
            {
                tablet.Disk.Stored[NoteFile.FileName] = bytes;
                AssertEqual(new ContentNote("1.0", tablet.InTheApp.Name).ToText(), tablet.Note.ToText(), what);
                Assert(tablet.Open().IsContentOfTheApp, what + ": the content of the app is taken");
            }
        }

        private static void NoteFile_EndsAnywhere()
        {
            const int All = 6;     // more moments than a write has
            const int OldIsGone = 3; // the moment in which the old note is deleted and the new one does not have its name yet
            foreach (int cut in new[] { 0, 1, 100, int.MaxValue })
                for (int first = 0; first <= All; first++)
                    for (int second = 0; second <= All; second++)
                    {
                        var tablet = new Tablet();
                        tablet.Disk.CutAt = length => Math.Min(length, cut);
                        tablet.Write(note => note.CallBad("one"));

                        WriteUntil(tablet, first, "two");
                        ContentNote before = tablet.Note;
                        Assert(before.IsBad("one"), "the old note or the new one after moment " + first);
                        AssertEqual(first >= OldIsGone, before.IsBad("two"), "the new one as soon as the old one is gone, moment " + first);

                        // The first end can have left only an unfinished note. The next write must not destroy that one.
                        WriteUntil(tablet, second, "three");
                        foreach (string bad in before.Bad)
                            Assert(tablet.Note.IsBad(bad), bad + " is not lost, after the moments " + first + " and " + second);
                    }

            // Within one start: the new note does not get its name, the old one is gone already, and the app ends in the next write.
            for (int moment = 0; moment <= 2 * All; moment++)
            {
                var disk = new FakeDisk { Has = FakeDisk.Trouble.NoRename };
                var file = new NoteFile(disk);
                ContentNote note = file.Read("1.0", "app");
                note.CallBad("one");
                Assert(!file.TryWrite(note), "it has no name");

                disk.Has = FakeDisk.Trouble.None;
                note.CallBad("two");
                disk.EndAfter(moment, () => file.TryWrite(note));
                Assert(new NoteFile(disk).Read("1.0", "app").IsBad("one"), "the only whole one is not written over, moment " + moment);
            }

            void WriteUntil(Tablet tablet, int moment, string bad) =>
                tablet.Disk.EndAfter(moment, () => tablet.Write(note => note.CallBad(bad)));
        }

        private static void NoteFile_NoRoom()
        {
            foreach (FakeDisk.Trouble trouble in new[] { FakeDisk.Trouble.NoRoom, FakeDisk.Trouble.NoFlush, FakeDisk.Trouble.NoRename })
            {
                var disk = new FakeDisk();
                var file = new NoteFile(disk);
                ContentNote note = file.Read("1.0", "app");
                note.CallBad("one");
                Assert(file.TryWrite(note), "there is room");

                disk.Has = trouble;
                note.CallBad("two");
                Assert(!file.TryWrite(note), trouble + ": it says so");
                Assert(new NoteFile(disk).Read("1.0", "app").IsBad("one"), trouble + ": what was known is still known");
                note.SetDoubt("three", 1);
                Assert(!file.TryWrite(note), trouble + ": and says so again");
                Assert(new NoteFile(disk).Read("1.0", "app").IsBad("one"), trouble + ": it is not lost by the second try");

                // Back to what was written last. Nobody knows what is on the disk now, so it has to be written.
                note = ContentNote.FromText("app=1.0\nappCatalog=app\nbad=one\n");
                disk.Has = FakeDisk.Trouble.None;
                Assert(file.TryWrite(note), trouble + ": there is room again");
                AssertEqual(note.ToText(), new NoteFile(disk).Read("1.0", "app").ToText(), trouble + ": the disk has the last one");
            }
        }

        private static void Note_RemembersTwenty()
        {
            var note = new ContentNote("1.0", "app");
            for (int i = 1; i <= 21; i++) note.SetDoubt("tried" + i, i);
            for (int i = 1; i <= 21; i++) note.CallBad("bad" + i);
            AssertEqual("20 0 21", note.WithDoubt(1).Count + " " + note.DoubtOf("tried1") + " " + note.DoubtOf("tried21"), "the oldest doubt is gone");
            AssertEqual("20 False True", note.Bad.Count + " " + note.IsBad("bad1") + " " + note.IsBad("bad21"), "the oldest bad one is gone");

            // The same with a tablet: the first bad one of twenty is still ignored, and nothing else in the note is lost by it.
            var tablet = new Tablet();
            for (int build = 4; build < 24; build++) Assert(tablet.Start(tablet.Make(build)).Fails(fileWasDamaged: false), "none of them works");
            AssertEqual(ContentVerdict.KnownAsBad, tablet.Open().Judge(tablet.Make(4).Name), "the first of twenty");
        }

        // ---- the rules ---------------------------------------------------------------------------

        // So much speaks against a content after a start that has not said that it works. Two starts of a new one are enough, and
        // four of one that has worked before.
        private const int AStart = 4, AStartOfGood = 2;

        private static void Open_NewDevice()
        {
            var tablet = new Tablet();
            InstalledContent session = tablet.Open();
            AssertEqual(tablet.InTheApp.Name, session.Chosen, "there is only this one");
            Assert(session.IsContentOfTheApp && !session.IsOnTrial, "and it does not have to show that it works");
            Assert(!session.IsFirstStartOfThisVersion, "nobody knows that: a start without news writes nothing");
            Assert(session.ChosenDownload == null, "the app has its catalog already");
            AssertEqual(tablet.InTheApp.Name, session.Begin(), "taken");
            session.Works();
            session.Sweep();
            AssertEqual(0, tablet.Disk.Stored.Count, "nothing is written");
        }

        private static void Open_AnotherApp()
        {
            foreach (bool isNewVersion in new[] { true, false })
            {
                var tablet = new Tablet();
                Content good = tablet.Make(4), broken = tablet.Make(5), waits = tablet.Make(6);
                tablet.StartThatWorks(good);
                tablet.Start(broken).Fails(fileWasDamaged: false);
                InstalledContent session = tablet.StartWithoutInternet();
                AssertEqual(ContentVerdict.Load, session.Judge(waits.Name), "it comes while the session runs");
                tablet.Load(session, waits);
                AssertEqual(waits.Name, tablet.Open().Chosen, "the same app would take it");

                if (isNewVersion) tablet.AppVersion = "1.1";
                else tablet.InTheApp = tablet.Make("catalog_camp_v1.0_b3_prod_ff.lzma", new[] { Bundle("forest"), Bundle("lake5") });
                session = tablet.Open();
                Assert(session.IsContentOfTheApp, "the content of the new app wins");
                AssertEqual(isNewVersion, session.IsFirstStartOfThisVersion, "with the same version an earlier start can have loaded something for it");
                if (!isNewVersion)
                {
                    AssertEqual(ContentVerdict.Load, session.Judge(broken.Name), "nothing is known as bad any more");
                    tablet.Load(session, broken);
                    AssertEqual(broken.Name, session.Chosen, "all its bundles are here");
                }
                session.Begin();
                session.Works();
                session.Sweep();
                AssertFiles(tablet, isNewVersion ? new[] { NoteFile.FileName } : new[] { NoteFile.FileName, broken.Name },
                    "the old contents go, and the lake that is in the app now");
                Assert(!tablet.Open().IsFirstStartOfThisVersion, "the second one is not the first, though nothing was new");
            }
        }

        private static Tablet WithThreeContents(out Content good, out Content trial, out Content next)
        {
            var tablet = new Tablet();
            Content g = tablet.Make(4), t = tablet.Make(5), n = tablet.Make(6);
            tablet.Write(note =>
            {
                note.Good = tablet.Bring(g);
                note.Trial = tablet.Bring(t);
                note.Next = tablet.Bring(n);
            });
            good = g;
            trial = t;
            next = n;
            return tablet;
        }

        private static void Choose_NewestComplete()
        {
            Tablet tablet = WithThreeContents(out Content good, out Content trial, out Content next);
            byte[] lake6 = tablet.Disk.Stored[HashOf("lake6")];

            tablet.Disk.Stored.Remove(HashOf("lake6"));
            InstalledContent session = tablet.Open();
            AssertEqual(trial.Name, session.Chosen, "the next one misses a bundle");
            Assert(session.IsOnTrial, "it has not worked yet");
            Assert(session.ChosenDownload == trial.Catalog, "whoever takes it does not have to open the file again");
            session.Begin();
            AssertEqual(next.Name, tablet.Note.Next.Catalog, "the incomplete one keeps its place");

            tablet.Disk.Stored.Remove(trial.Name);
            session = tablet.Open();
            AssertEqual(good.Name, session.Chosen, "the trial misses its catalog");
            Assert(!session.IsOnTrial, "this one has worked");

            tablet.Disk.Stored.Remove(HashOf("lake4"));
            Assert(tablet.Open().IsContentOfTheApp, "none of them is complete");

            tablet.Disk.Stored[HashOf("lake6")] = lake6;
            session = tablet.Open();
            AssertEqual(next.Name, session.Chosen, "it is complete again");
            Assert(session.IsOnTrial, "now it has to show that it works");
            session.Begin();
            ContentNote note = tablet.Note;
            AssertEqual(next.Name, note.Trial.Catalog, "it has taken the place of the trial");
            Assert(note.Next.IsNone && note.Bad.Count == 0, "the older trial is forgotten and not bad");
            AssertEqual(AStart, note.DoubtOf(trial.Name), "but its start is remembered");
        }

        private static void Choose_Complete()
        {
            var tablet = new Tablet();
            var unknown = new CatalogBundle { Name = "unknown", Hash = HashOf("unknown") };
            var packed = new CatalogBundle
            {
                Name = "packed", Hash = HashOf("download"), UncompressedHash = HashOf("unpacked"),
                Compression = BundleCompression.Lzma, SizeBytes = 7,
            };
            Content content = tablet.Make("catalog_camp_v1.0_b9_prod_90.lzma", new[] { Bundle("forest"), Bundle("lake9"), unknown, packed });
            tablet.Write(note => note.Good = new NotedContent(content.Name, content.Hash));

            void AssertChosen(bool isComplete, string what) => AssertEqual(!isComplete, tablet.Open().IsContentOfTheApp, what);

            AssertChosen(false, "nothing is there");
            tablet.Disk.Stored[content.Name] = content.File;
            tablet.Disk.Stored[HashOf("lake9")] = new byte[5];
            tablet.Disk.Stored[HashOf("unknown")] = new byte[0];
            tablet.Disk.Stored[HashOf("unpacked")] = new byte[100];
            AssertChosen(true, "the forest is in the app, nobody knows the size of two others, and the lake has the right one");

            foreach (string bundle in new[] { "lake9", "unknown", "unpacked" })
            {
                byte[] bytes = tablet.Disk.Stored[HashOf(bundle)];
                tablet.Disk.Stored.Remove(HashOf(bundle));
                AssertChosen(false, bundle + " is missing");
                tablet.Disk.Stored[UnfinishedFile.NameOf(HashOf(bundle))] = bytes;
                AssertChosen(false, bundle + " is not finished");
                tablet.Disk.Stored[HashOf(bundle)] = bytes;
            }
            foreach (int size in new[] { 0, 4, 6 })
            {
                tablet.Disk.Stored[HashOf("lake9")] = new byte[size];
                AssertChosen(false, "a wrong size: " + size);
            }
            tablet.Disk.Stored[HashOf("lake9")] = new byte[5];
            AssertChosen(true, "all is right again");
            AssertThrows<InvalidOperationException>(
                () => tablet.OpenWith(_ => throw new InvalidOperationException("a mistake in the code")), "that is no damaged file, so it is told");

            tablet.Disk.Stored[content.Name] = tablet.Make(8, "forest").File;
            AssertChosen(false, "a catalog that opens but has other bytes than after the download");
            tablet.Disk.Stored[content.Name] = Encoding.UTF8.GetBytes("does not open");
            AssertChosen(false, "a damaged catalog");
        }

        private static void Choose_TwoStarts()
        {
            var tablet = new Tablet();
            Content good = tablet.Make(4), broken = tablet.Make(5), next = tablet.Make(6);
            tablet.StartThatWorks(good);
            AssertEqual(broken.Name, tablet.Start(broken).Chosen, "the first start");
            InstalledContent session = tablet.StartWithoutInternet();
            AssertEqual(broken.Name, session.Chosen, "the second one");
            AssertEqual(ContentVerdict.Load, session.Judge(next.Name), "the next content comes during that");
            tablet.Load(session, next);

            session = tablet.Open();
            AssertEqual(next.Name, session.Chosen, "the third start takes the next one");
            AssertEqual(ContentVerdict.KnownAsBad, session.Judge(broken.Name), "the broken one is bad and not only forgotten");
            tablet.Disk.Stored.Remove(HashOf("lake6"));
            AssertEqual(good.Name, tablet.Open().Chosen, "without a next one the last that has worked");
        }

        private static void Begin_CountsFirst()
        {
            var tablet = new Tablet();
            Content content = tablet.Make(4);
            tablet.Start(content);
            AssertEqual(AStart, tablet.Note.DoubtOf(content.Name), "it is on the disk before the first start touches anything");
            InstalledContent session = tablet.StartWithoutInternet();
            AssertEqual(content.Name, session.Chosen, "the second start");
            AssertEqual(2 * AStart, tablet.Note.DoubtOf(content.Name), "counted too");

            session.Works();
            tablet.Disk.Writes = 0;
            tablet.StartWithoutInternet();
            AssertEqual("0 0", tablet.Note.DoubtOf(content.Name) + " " + tablet.Disk.Writes, "what has worked does not need the note for it");
        }

        private static void Begin_NotCounted()
        {
            foreach (FakeDisk.Trouble trouble in new[] { FakeDisk.Trouble.NoRoom, FakeDisk.Trouble.NoFlush, FakeDisk.Trouble.NoRename })
                foreach (bool hasGood in new[] { true, false })
                {
                    var tablet = new Tablet();
                    Content good = tablet.Make(4), trial = tablet.Make(5);
                    if (hasGood) tablet.StartThatWorks(good);
                    InstalledContent session = tablet.Open();
                    session.Judge(trial.Name);
                    tablet.Load(session, trial);
                    AssertEqual(trial.Name, session.Chosen, "it is ready");

                    tablet.Disk.Has = trouble;
                    string expected = hasGood ? good.Name : tablet.InTheApp.Name;
                    AssertEqual(expected, session.Begin(), trouble + ": nobody would count, so the next in the line is taken");
                    AssertEqual(expected, session.Chosen, "and that is what it says");
                    Assert(session.ChosenDownload == (hasGood ? good.Catalog : null), "with its catalog");
                    session.Works();
                    session.Sweep();

                    tablet.Disk.Has = FakeDisk.Trouble.None;
                    AssertEqual(trial.Name, tablet.StartWithoutInternet().Chosen, trouble + ": it is still there when the device has room");

                    // A good content after a damaged file is counted too, so it needs the note as well.
                    if (!hasGood) continue;
                    tablet = new Tablet();
                    tablet.StartThatWorks(good = tablet.Make(4));
                    tablet.StartWithoutInternet().Fails(fileWasDamaged: true);
                    session = tablet.Open();
                    Assert(session.Chosen == good.Name && session.IsOnTrial, "it has to show again that it works");
                    tablet.Disk.Has = trouble;
                    AssertEqual(tablet.InTheApp.Name, session.Begin(), trouble + ": it is not taken either");
                }
        }

        private static void Begin_RoomAgain()
        {
            var tablet = new Tablet();
            Content good = tablet.Make(4), next = tablet.Make(5);
            tablet.StartThatWorks(good);
            for (int start = 1; start <= 2; start++)
            {
                InstalledContent session = tablet.Open();
                session.Judge(next.Name);
                if (start == 1) tablet.Fetch(session, next);
                tablet.Disk.Has = FakeDisk.Trouble.NoRoom;
                if (start == 1) Assert(session.Ready(next.Name), "only the memory knows that it is on trial");
                AssertEqual(good.Name, session.Begin(), "nobody would count, start " + start);
                session.Works();
                tablet.Disk.Has = FakeDisk.Trouble.None;
                session.Sweep();
                AssertEqual(0, tablet.Note.DoubtOf(next.Name), "it was never taken, start " + start);
            }
            AssertEqual(next.Name, tablet.StartWithoutInternet().Chosen, "its files are here, and it has all its starts");

            // The same when it waits for the next start.
            tablet = new Tablet();
            tablet.StartThatWorks(tablet.Make(4));
            InstalledContent running = tablet.StartWithoutInternet();
            running.Judge((next = tablet.Make(5)).Name);
            tablet.Fetch(running, next);
            tablet.Disk.Has = FakeDisk.Trouble.NoRoom;
            Assert(running.Ready(next.Name), "its files are here");
            running.Works();
            tablet.Disk.Has = FakeDisk.Trouble.None;
            running.Sweep();
            AssertEqual(next.Name, tablet.StartWithoutInternet().Chosen, "its files are here too");
        }

        private static void Good_EndsTheApp()
        {
            // No file is damaged. Perhaps the tablet has got another version of its system.
            var tablet = new Tablet();
            Content first = tablet.Make(4), second = tablet.Make(5);
            tablet.StartThatWorks(first);
            AssertStarts(first, 4, "a good one");
            AssertEqual(tablet.InTheApp.Name, tablet.StartWithoutInternet().Chosen, "then something else is taken");
            AssertEqual(ContentVerdict.KnownAsBad, tablet.Open().Judge(first.Name), "and it is not loaded again");

            // One start that works, and nothing is held against it any more.
            tablet.StartThatWorks(second);
            for (int start = 1; start <= 3; start++) tablet.StartWithoutInternet();
            tablet.StartThatWorks(second);
            AssertStarts(second, 4, "from the beginning");

            // The doubt belongs to the content and not to its place. A newer one works, and then the owner goes back.
            tablet = new Tablet();
            tablet.StartThatWorks(first = tablet.Make(4));
            for (int start = 1; start <= 2; start++) tablet.StartWithoutInternet();
            tablet.StartThatWorks(second = tablet.Make(5));
            InstalledContent session = tablet.Start(first);
            AssertEqual(first.Name, session.Chosen, "it is new again and has two starts behind it, but it has never failed twice as a new one");
            session.Works();
            Assert(tablet.Note.Good.Catalog == first.Name && tablet.Note.DoubtOf(first.Name) == 0, "it works again");

            void AssertStarts(Content content, int expected, string what)
            {
                for (int start = 1; start <= expected; start++)
                    AssertEqual(content.Name, tablet.StartWithoutInternet().Chosen, what + ", start " + start);
            }
        }

        private static void Good_Marker()
        {
            var tablet = new Tablet();
            Content good = tablet.Make(4);
            tablet.StartThatWorks(good);
            string[] files = Files();
            tablet.Disk.Writes = 0;
            InstalledContent session = tablet.Open();
            AssertFiles(tablet, files, "it is only open");
            session.Begin();
            AssertFiles(tablet, files.Append(NoteFile.MarkerName), "it has begun");
            session.Works();
            AssertFiles(tablet, files, "it has said the word");
            AssertEqual(0, tablet.Disk.Writes, "the note is as it was");
            foreach (string way in new[] { "home", "failure" })
            {
                session = tablet.StartWithoutInternet();
                if (way == "home") session.GoesToBackground();
                else session.Fails(fileWasDamaged: true);
                AssertFiles(tablet, files, "now the note says it, " + way);
                tablet.StartThatWorks(good);
            }

            // There is no room even for an empty file. The child gets the content it had, and nobody counts.
            tablet.Disk.Has = FakeDisk.Trouble.NoRoom;
            for (int start = 1; start <= 9; start++) AssertEqual(good.Name, tablet.StartWithoutInternet().Chosen, "a full disk, start " + start);
            tablet.Disk.Has = FakeDisk.Trouble.None;
            AssertEqual(0, DoubtInTheNextStart(tablet, good), "it was not counted");

            // After one that was counted a full disk is another matter: it needs the note again.
            tablet.StartThatWorks(good);
            tablet.StartWithoutInternet();
            tablet.Disk.Has = FakeDisk.Trouble.NoRoom;
            for (int start = 1; start <= 9; start++)
                AssertEqual(tablet.InTheApp.Name, tablet.StartWithoutInternet().Chosen, "nobody could count that it ends the app, start " + start);
            session = tablet.StartWithoutInternet();
            session.Works();
            tablet.Disk.Has = FakeDisk.Trouble.None;
            Assert(tablet.Disk.Stored.ContainsKey(NoteFile.MarkerName), "the note does not know about that start");
            session.Sweep();
            AssertFiles(tablet, files, "there is room again, and now it does");
            AssertEqual(AStartOfGood, DoubtInTheNextStart(tablet, good), "it is still that one start");

            // What it says about a content that is not good any more does not count.
            tablet.StartThatWorks(good);
            tablet.StartWithoutInternet();
            tablet.AppVersion = "1.1";
            tablet.StartWithoutInternet();
            AssertFiles(tablet, files, "after an update of the app");
            Content newer = tablet.Make("catalog_camp_v1.1_b5_prod_50.lzma", new[] { Bundle("lake4") });
            tablet.StartThatWorks(newer);
            session = tablet.StartWithoutInternet();
            session.Judge(tablet.InTheApp.Name); // the owner goes back, and then the app ends
            tablet.StartWithoutInternet();
            Assert(!tablet.Disk.Stored.ContainsKey(NoteFile.MarkerName) && tablet.Note.DoubtOf(newer.Name) == 0, "after the owner has gone back");

            string[] Files() => tablet.Disk.Stored.Keys.ToArray();
        }

        private static void Good_ClosedAnywhere()
        {
            const int All = 12; // more moments than each of these calls has
            const int None = 0, Half = AStartOfGood / 2, One = AStartOfGood;
            foreach (var (what, before, call, was, becomes) in new (string, Action<InstalledContent>, Action<InstalledContent>, int, int)[]
            {
                ("Begin", session => { }, session => session.Begin(), None, One),
                ("GoesToBackground", session => session.Begin(), session => session.GoesToBackground(), One, Half),
                ("ComesToFront", session => { session.Begin(); session.GoesToBackground(); }, session => session.ComesToFront(), Half, One),
                ("Works", session => session.Begin(), session => session.Works(), One, None),
                ("Fails", session => session.Begin(), session => session.Fails(fileWasDamaged: true), One, One),
            })
                foreach (bool isSecond in new[] { false, true }) // the start before has ended without the word too
                {
                    bool hasChanged = false;
                    for (int moment = 0; moment <= All; moment++)
                    {
                        var tablet = new Tablet();
                        Content good = tablet.Make(4);
                        tablet.StartThatWorks(good);
                        if (isSecond) tablet.StartWithoutInternet();
                        InstalledContent running = tablet.Open();
                        before(running);
                        tablet.Disk.EndAfter(moment, () => call(running));

                        // The word clears the start before too. Every other call knows of it all the time.
                        int first = isSecond ? One : None, after = what == "Works" ? becomes : first + becomes;
                        int noted = tablet.Note.DoubtOf(good.Name), doubt = DoubtInTheNextStart(tablet, good);
                        hasChanged |= doubt == after;
                        string where = what + ", moment " + moment + ", the second one: " + isSecond;
                        AssertEqual(hasChanged ? after : first + was, doubt, where);
                        if (noted > 0) AssertEqual(noted, doubt, where + ": the note is newer than the empty file");
                    }
                    Assert(hasChanged, what + " has come to its end");
                }
        }

        private static void Open_DamagedFile()
        {
            foreach (bool hasWorked in new[] { false, true })
            {
                string what = "had worked: " + hasWorked;
                var tablet = new Tablet();
                Content content = tablet.Make(4, "forest", "lake", "river");
                if (hasWorked) tablet.StartThatWorks(content);

                // The disk changes the lake, its size stays, and the app ends when it opens it. That once, and it comes again.
                tablet.Start(content);
                tablet.Disk.Stored[HashOf("lake")] = BytesOf("l?ke");
                InstalledContent session = tablet.Open();
                Assert(session.IsContentOfTheApp, what + ": not with a damaged file");
                Assert(!tablet.Disk.Stored.ContainsKey(HashOf("lake")) && tablet.Disk.Stored.ContainsKey(HashOf("river")), what + ": only the damaged one has gone");
                AssertEqual(ContentVerdict.Load, session.Judge(content.Name), what + ": it is not to blame");
                session.Keep(content.Name, content.File);
                AssertEqual("lake", Missing(session, content), what + ": the river is all right, and the forest is in the app");
                tablet.StartThatWorks(content);
                Assert(tablet.Note.Good.Catalog == content.Name && tablet.Note.DoubtOf(content.Name) == 0, what + ": it works again");

                // When it works nobody reads all of it.
                tablet.Disk.Hashed = 0;
                tablet.StartThatWorks(content);
                AssertEqual(0, tablet.Disk.Hashed, what + ": that would take too long for every start");

                // The disk does it in every start.
                tablet = new Tablet();
                content = tablet.Make(4, "lake", "river");
                if (hasWorked) tablet.StartThatWorks(content);
                int starts = StartsWith(content, () =>
                {
                    InstalledContent started = tablet.Start(content);
                    tablet.Disk.Stored[HashOf("lake")] = BytesOf("l?ke");
                    return started;
                });
                AssertEqual(hasWorked ? 4 : 2, starts, what + ": not for ever");
            }

            // Two contents need the sea, and the disk damages it in the second start of the new one. That one is given up, but the
            // good one must not be taken with the same damaged file.
            var both = new Tablet();
            both.StartThatWorks(both.Make(4, "sea", "lake4"));
            Content trial = both.Make(5, "sea", "lake5");
            both.Start(trial);
            both.Start(trial);
            both.Disk.Stored[HashOf("sea")] = BytesOf("s?a");
            Assert(both.Open().IsContentOfTheApp, "both have lost the sea");

            // The owner has taken it back after such a start. When he names it again its files still lie there, and since then nobody
            // has looked at them.
            var late = new Tablet();
            Content back = late.Make(4, "lake", "river");
            late.Start(back);
            late.Start(late.InTheApp);
            late.Disk.Stored[HashOf("lake")] = BytesOf("l?ke");
            InstalledContent again = late.Open();
            AssertEqual(ContentVerdict.Load, again.Judge(back.Name), "it was forgotten");
            again.Keep(back.Name, back.File);
            AssertEqual("lake", Missing(again, back), "all bytes are compared here too");
        }

        private static void Open_StuckFile()
        {
            foreach (bool hasWorked in new[] { false, true })
            {
                var tablet = new Tablet();
                Content older = tablet.Make(4), content = tablet.Make(5, "lake", "river"), newer = tablet.Make(6, "lake", "sea");
                tablet.StartThatWorks(older);
                if (hasWorked) tablet.StartThatWorks(content);
                tablet.Start(content); // the app ends when it opens the lake
                tablet.Disk.Stored[HashOf("lake")] = BytesOf("l?ke");
                tablet.Disk.Stuck.Add(HashOf("lake"));

                string instead = hasWorked ? tablet.InTheApp.Name : older.Name;
                for (int start = 1; start <= 9; start++)
                {
                    string what = "had worked: " + hasWorked + ", start " + start;
                    InstalledContent session = tablet.Open();
                    AssertEqual(instead, session.Chosen, what + ": not with a damaged file");

                    // The server names another one that needs it, and then this one. Of that one all the rest is here.
                    tablet.Disk.Stored[HashOf("sea")] = BytesOf("sea");
                    foreach (Content named in new[] { newer, content })
                    {
                        AssertEqual(ContentVerdict.Load, session.Judge(named.Name), what + ": it is not to blame");
                        session.Keep(named.Name, named.File);
                        AssertEqual("lake", Missing(session, named), what + ": this one is in the way");
                        Assert(!session.Ready(named.Name), what + ": and as long as it is, nothing is ready");
                    }
                    AssertEqual(instead, session.Begin(), what);
                    AssertEqual(hasWorked ? AStartOfGood : AStart, tablet.Note.DoubtOf(content.Name), what + ": only the start that has taken it counts");
                    session.Works();
                    session.Sweep();
                }

                tablet.Disk.Stuck.Clear();
                tablet.StartThatWorks(content);
                Assert(tablet.Note.Good.Catalog == content.Name && tablet.Note.DoubtOf(content.Name) == 0, "it is deleted, comes again and works");

                // The disk deletes it later in the same session, and the download brings the right one.
                tablet.Start(content);
                tablet.Disk.Stored[HashOf("lake")] = BytesOf("l?ke");
                tablet.Disk.Stuck.Add(HashOf("lake"));
                InstalledContent late = tablet.Open();
                late.Judge(content.Name);
                late.Keep(content.Name, content.File);
                AssertEqual("lake", Missing(late, content), "it is still there");
                tablet.Disk.Stored[HashOf("lake")] = BytesOf("lake");
                Assert(late.Ready(content.Name), "now it has the right bytes");
                AssertEqual(content.Name, late.Begin(), "so it is taken");
                late.Works();

                tablet.Disk.Hashed = 0;
                tablet.StartThatWorks(newer);
                AssertEqual(0, tablet.Disk.Hashed, "what was only missing is not read again: whoever has loaded it has compared it");
            }
        }

        private static void Background_CountsHalf()
        {
            // How each start ends: the app crashes, or the child goes home and the system ends the app there, or the child has been
            // away and the app crashes after that.
            foreach (var (hasWorked, ends, taken) in new[]
            {
                (false, "crash crash", 2), (false, "home home home home", 4), (false, "home home crash", 3), (false, "home crash home", 3),
                (false, "crash home home", 3), (false, "home crash crash", 3), (false, "back back", 2), (false, "back home home", 3),
                (true, "crash crash crash crash", 4), (true, "home home home home home home home home", 8), (true, "back back back back", 4),
                (true, "home home crash crash crash", 5), (true, "crash home crash home crash", 5), (true, "back home crash crash crash", 5),
            })
            {
                var tablet = new Tablet();
                Content good = tablet.Make(4), next = tablet.Make(5);
                tablet.StartThatWorks(good);
                if (hasWorked) tablet.StartThatWorks(next);
                int starts = 0;
                foreach (string end in (ends + " crash crash crash").Split(' '))
                {
                    InstalledContent session = tablet.Start(next);
                    if (session.Chosen != next.Name) break;
                    starts++;
                    if (end != "crash") session.GoesToBackground();
                    if (end == "back") session.ComesToFront();
                }
                string what = ends + ", had worked: " + hasWorked;
                AssertEqual(taken, starts, what);
                AssertEqual(hasWorked ? tablet.InTheApp.Name : good.Name, tablet.Open().Chosen, what + ": the last one that has worked");
                AssertEqual(ContentVerdict.KnownAsBad, tablet.Open().Judge(next.Name), what);
            }

            // A fine content. The child goes home from the loading page three times, and nothing is held against it later.
            var patient = new Tablet();
            Content fine = patient.Make(4);
            for (int start = 1; start <= 3; start++)
            {
                InstalledContent session = patient.Start(fine);
                AssertEqual(fine.Name, session.Chosen, "start " + start);
                for (int i = 0; i < 5; i++) // from one app to the other and back
                {
                    session.ComesToFront(); // Unity says this at the beginning too
                    session.GoesToBackground();
                    session.GoesToBackground();
                }
                AssertEqual(start * AStart / 2, patient.Note.DoubtOf(fine.Name), "however often it was, start " + start);
            }
            patient.StartThatWorks(fine);
            Assert(patient.Note.Good.Catalog == fine.Name && patient.Note.DoubtOf(fine.Name) == 0, "it has worked");

            // The loading page goes on behind another app, and so the session begins there.
            Content late = patient.Make(5);
            InstalledContent behind = patient.Open();
            behind.Judge(late.Name);
            patient.Load(behind, late);
            behind.GoesToBackground();
            behind.Begin();
            AssertEqual(AStart / 2, patient.Note.DoubtOf(late.Name), "nobody has seen it yet");
            behind.ComesToFront();
            AssertEqual(AStart, patient.Note.DoubtOf(late.Name), "now it counts");
        }

        private static void Background_NothingToCount()
        {
            var tablet = new Tablet();
            InstalledContent session = tablet.Open();
            ComeAndGo(session);
            session.Begin();
            ComeAndGo(session);
            session.Works();
            ComeAndGo(session);
            AssertEqual("0 0", tablet.Disk.Writes + " " + tablet.Disk.MadeEmpty, "with the content of the app nothing is ever written");

            Content good = tablet.Make(4), next = tablet.Make(5);
            tablet.StartThatWorks(good);
            tablet.Disk.Writes = 0;
            session = tablet.Open();
            ComeAndGo(session);
            session.Begin();
            session.ComesToFront(); // Unity says this at the beginning of every app
            Assert(tablet.Disk.Writes == 0 && tablet.Disk.Stored.ContainsKey(NoteFile.MarkerName), "it was there all the time, and that is no news");
            session.Works();
            ComeAndGo(session);
            AssertEqual("0 0", tablet.Note.DoubtOf(good.Name) + " " + tablet.Disk.Writes, "a good one works again, and that is no news either");

            // The child is away while the new content is loaded, and is back when the session begins.
            session = tablet.Open();
            session.Judge(next.Name);
            ComeAndGo(session);
            tablet.Load(session, next);
            AssertEqual(next.Name, session.Begin(), "it is taken");
            AssertEqual(AStart, tablet.Note.DoubtOf(next.Name), "the start before it was taken does not count");
            session.Works();
            tablet.Disk.Writes = 0;
            ComeAndGo(session);
            AssertEqual("0 0", tablet.Note.DoubtOf(next.Name) + " " + tablet.Disk.Writes, "it has worked");

            // The session goes on with the content of the app.
            session.Fails(fileWasDamaged: true);
            tablet.Disk.Writes = 0;
            ComeAndGo(session);
            AssertEqual(AStartOfGood + " 0", tablet.Note.DoubtOf(next.Name) + " " + tablet.Disk.Writes, "that one cannot fail");

            void ComeAndGo(InstalledContent running)
            {
                running.GoesToBackground();
                running.ComesToFront();
            }
        }

        private static void Background_NotWritten()
        {
            const int All = 6; // more moments than a write has
            foreach (bool comesBack in new[] { false, true })
                for (int moment = 0; moment <= All; moment++)
                {
                    var tablet = new Tablet();
                    Content next = tablet.Make(4);
                    InstalledContent session = tablet.Start(next);
                    if (comesBack) session.GoesToBackground();
                    tablet.Disk.EndAfter(moment, comesBack ? session.ComesToFront : session.GoesToBackground);
                    int doubt = tablet.Note.DoubtOf(next.Name);
                    Assert(doubt == AStart || doubt == AStart / 2, "it counts whole or half, moment " + moment + ", back: " + comesBack);
                    AssertEqual(next.Name, tablet.Open().Chosen, "it has a start left, moment " + moment + ", back: " + comesBack);
                }

            foreach (FakeDisk.Trouble trouble in new[] { FakeDisk.Trouble.NoRoom, FakeDisk.Trouble.NoFlush })
            {
                var tablet = new Tablet();
                Content next = tablet.Make(4);
                InstalledContent session = tablet.Start(next);
                tablet.Disk.Has = trouble;
                session.GoesToBackground();
                AssertEqual(AStart, tablet.Note.DoubtOf(next.Name), trouble + ": the start was counted before, and that stays");
                tablet.Disk.Has = FakeDisk.Trouble.None;
                session.ComesToFront();
                session.Works();
                AssertEqual(0, tablet.Note.DoubtOf(next.Name), trouble + ": it works");

                // Only the empty file speaks against a good one, and going home takes it away.
                session = tablet.StartWithoutInternet();
                tablet.Disk.Has = trouble;
                session.GoesToBackground();
                tablet.Disk.Has = FakeDisk.Trouble.None;
                AssertEqual(0, DoubtInTheNextStart(tablet, next), trouble + ": this is no crash, so nothing is held against it");
            }
        }

        private static void Judge_EveryAnswer()
        {
            Tablet tablet = WithThreeContents(out Content good, out Content trial, out Content next);
            tablet.Write(note => note.CallBad(tablet.Make(7).Name));
            Answer(ContentVerdict.NothingNew, next, "it is chosen");
            tablet.Disk.Stored.Remove(HashOf("lake6"));
            Answer(ContentVerdict.Load, next, "it misses a bundle");
            Answer(ContentVerdict.WentBack, trial, "it is chosen, but the server had a newer one");
            Answer(ContentVerdict.WentBack, good, "it is still here");
            Answer(ContentVerdict.WentBack, tablet.InTheApp, "it is always here");
            Answer(ContentVerdict.KnownAsBad, tablet.Make(7), "it did not work");
            Answer(ContentVerdict.OlderThanTheApp, tablet.Make(2), "the one in the app has the number 3");
            Answer(ContentVerdict.Load, tablet.Make(8), "it is new");
            Answer(ContentVerdict.ForAnotherApp, tablet.Make("catalog_camp_v1.1_b9_prod_90.lzma", new[] { Bundle("forest") }), "for a newer app");
            Answer(ContentVerdict.ForAnotherApp, tablet.Make("catalog_camp_v0.9_b9_prod_90.lzma", new[] { Bundle("forest") }), "for an older app");
            Answer(ContentVerdict.Load, tablet.Make("catalog_free.lzma", new[] { Bundle("forest") }), "a name without a version");

            var fresh = new Tablet();
            AssertEqual(ContentVerdict.NothingNew, fresh.Open().Judge(fresh.InTheApp.Name), "the server has what the app has");
            AssertEqual(ContentVerdict.OlderThanTheApp, fresh.Open().Judge(fresh.Make(2).Name), "nobody has published since");
            Content same = fresh.Make("catalog_camp_v1.0_b3_prod_ee.lzma", new[] { Bundle("lake") });
            AssertEqual(ContentVerdict.Load, fresh.Open().Judge(same.Name), "the same number is not older");
            AssertThrows<ArgumentException>(() => fresh.Open().Judge(""), "no name");

            void Answer(ContentVerdict expected, Content named, string why)
            {
                var before = new Dictionary<string, byte[]>(tablet.Disk.Stored);
                AssertEqual(expected, tablet.Open().Judge(named.Name), named.Name + ", " + why);
                tablet.Disk.PutBack(before);
            }
        }

        private static void Judge_Versions()
        {
            var bundles = new[] { Bundle("forest") };
            foreach (var (app, name, expected) in new[]
            {
                ("1.0", "catalog_camp_v1.0.0_b9_prod_90.lzma", ContentVerdict.Load),
                ("1.0", "catalog_camp_v1.00_b9_prod_90.lzma", ContentVerdict.Load),
                ("1.0", "catalog_camp_v1.0.1_b9_prod_90.lzma", ContentVerdict.ForAnotherApp),
                ("1.0 beta_2", "catalog_camp_v1.0-beta-2_b9_prod_90.lzma", ContentVerdict.Load),
                ("1.0 beta_2", "catalog_camp_v1.0-beta-1_b9_prod_90.lzma", ContentVerdict.ForAnotherApp),
                ("", "catalog_camp_v0_b9_prod_90.lzma", ContentVerdict.Load),
            })
            {
                var tablet = new Tablet { AppVersion = app };
                tablet.InTheApp = tablet.Make(CatalogNameVersion.Compose("camp", app, 3), bundles);
                AssertEqual(expected, tablet.Open().Judge(tablet.Make(name, bundles).Name), "'" + app + "' and " + name);
            }

            // What is inside of the app belongs to it, whatever its name says.
            var odd = new Tablet { AppVersion = "2.0" };
            AssertEqual(ContentVerdict.NothingNew, odd.Open().Judge(odd.InTheApp.Name), "made for 1.0 and shipped with 2.0");
        }

        private static void Judge_OddNames()
        {
            // The pointer of the server names a file and no path, more is not known about it. Whatever it is: what a start takes
            // stays as long as it is needed, and what does not work goes.
            foreach (string name in new[]
            {
                "catalog_camp_v1.0_b7_prod_70.lzma.part", "catalog_camp_v1.0_b7_prod_70.lzma.tmp", "catalog_camp_v1.0_b7_prod_70.lzma.part.tmp",
                "CATALOG_CAMP_V1.0_B7.LZMA", "x", HashOf("sea"), NoteFile.FileName, UnfinishedFile.NameOf(NoteFile.FileName),
                "catalog", "catalog.json", "catalog_kampçı_v1.0_b7_prod_70.lzma", "catalog_a=b_v1.0_b7.lzma", "catalog of the owner",
            })
            {
                var tablet = new Tablet();
                Content named = tablet.Make(name, new[] { Bundle("lake") });
                InstalledContent session = tablet.Start(named);
                bool isTaken = name.StartsWith("catalog", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".part") && !name.EndsWith(".tmp");
                AssertEqual(isTaken ? ContentVerdict.NothingNew : ContentVerdict.NoCatalog, session.Judge(name), name);
                AssertEqual(isTaken, session.Chosen == name, "only then it is loaded, " + name);
                session.Works();
                session.Sweep();
                AssertEqual(isTaken, tablet.Disk.Stored.ContainsKey(HashOf("lake")), "its bundle while it is in use, " + name);
                session = tablet.StartWithoutInternet();
                AssertEqual(isTaken, session.Chosen == name, "the next start has it too, " + name);
                session.Fails(fileWasDamaged: false);
                session.Works();
                session.Sweep();
                Assert(tablet.Disk.Stored.Keys.All(file => file == NoteFile.FileName), "nothing of it is left, " + name);
            }

            // The one in the app never lies among the downloads.
            var odd = new Tablet();
            odd.InTheApp = odd.Make("what we have shipped", new[] { Bundle("forest") });
            AssertEqual(ContentVerdict.NothingNew, odd.Open().Judge(odd.InTheApp.Name), "it may be called as it likes");
        }

        private static void Judge_GoesBack()
        {
            // To the last one that has worked.
            Tablet tablet = WithThreeContents(out Content good, out Content trial, out Content next);
            InstalledContent session = tablet.Open();
            AssertEqual(next.Name, session.Chosen, "the newest");
            AssertEqual(ContentVerdict.WentBack, session.Judge(good.Name), "nothing has to be loaded");
            AssertEqual(good.Name, session.Chosen, "this session goes back");
            AssertEqual(good.Name, tablet.StartWithoutInternet().Chosen, "and stays there without the server");
            session = tablet.Open();
            AssertEqual(ContentVerdict.Load, session.Judge(next.Name), "the others are forgotten and not bad");

            // The last one that has worked has lost a file.
            tablet = WithThreeContents(out good, out _, out next);
            tablet.Disk.Stored.Remove(HashOf("lake4"));
            session = tablet.Open();
            AssertEqual(ContentVerdict.Load, session.Judge(good.Name), "it has to be loaded again");
            Assert(session.IsContentOfTheApp, "what was taken back is not taken in the meantime");
            tablet.Load(session, good);
            AssertEqual(good.Name, session.Begin(), "loaded in time");

            // To the one on trial, while a newer one is there but not complete.
            tablet = WithThreeContents(out good, out trial, out next);
            byte[] lake6 = tablet.Disk.Stored[HashOf("lake6")];
            tablet.Disk.Stored.Remove(HashOf("lake6"));
            session = tablet.Open();
            AssertEqual(ContentVerdict.WentBack, session.Judge(trial.Name), "there was a newer one");
            tablet.Disk.Stored[HashOf("lake6")] = lake6;
            AssertEqual(trial.Name, tablet.Open().Chosen, "that one does not come back by itself");

            // To the content of the app, and to one from before the app was built.
            foreach (int build in new[] { 3, 2 })
            {
                tablet = new Tablet();
                session = tablet.Start(good = tablet.Make(5));
                session.Works();
                tablet.Disk.Stored.Remove(HashOf("lake5"));
                Assert(!session.IsAnotherWaiting, "a lost file is no news, number " + build);
                session.Judge((build == 3 ? tablet.InTheApp : tablet.Make(build)).Name);
                Assert(session.Chosen == good.Name && session.IsAnotherWaiting, "a session that runs says that another one goes back, number " + build);

                tablet = WithThreeContents(out good, out _, out _);
                Content named = build == 3 ? tablet.InTheApp : tablet.Make(build);
                session = tablet.Open();
                AssertEqual(build == 3 ? ContentVerdict.WentBack : ContentVerdict.OlderThanTheApp, session.Judge(named.Name), "number " + build);
                Assert(session.IsContentOfTheApp, "taken at once, number " + build);
                session = tablet.StartWithoutInternet();
                Assert(session.IsContentOfTheApp, "also by the next start, number " + build);
                AssertEqual(ContentVerdict.Load, session.Judge(good.Name), "nothing is bad, number " + build);
            }

            // To one that the device does not have. It takes a while to load it, and what came later is not tried until then.
            foreach (bool isOlder in new[] { true, false })
            {
                tablet = new Tablet();
                good = tablet.Make(5);
                trial = tablet.Make(7);
                Content named = tablet.Make(isOlder ? 6 : 8);
                tablet.StartThatWorks(good);
                tablet.Start(trial);
                session = tablet.Open();
                AssertEqual(ContentVerdict.Load, session.Judge(named.Name), "it is not here");
                AssertEqual(isOlder ? good.Name : trial.Name, session.Chosen, "a newer one is no reason to give up the trial, older: " + isOlder);
                AssertEqual(isOlder ? good.Name : trial.Name, tablet.Open().Chosen, "the next start knows it too, older: " + isOlder);
            }

            // One that has worked stays until the older one is here, and gives way then.
            tablet = new Tablet();
            good = tablet.Make(7);
            Content older = tablet.Make(6);
            tablet.StartThatWorks(good);
            session = tablet.Open();
            AssertEqual(ContentVerdict.Load, session.Judge(older.Name), "it is older than the download, and loaded all the same");
            AssertEqual(good.Name, session.Chosen, "as long as it is not here");
            tablet.Load(session, older);
            AssertEqual(older.Name, session.Begin(), "now it is");
        }

        private static void Judge_WhileItRuns()
        {
            foreach (string back in new[] { "app", "good", "unknown" })
            {
                var tablet = new Tablet();
                Content good = tablet.Make(4), trial = tablet.Make(6), unknown = tablet.Make(5);
                tablet.StartThatWorks(good);
                InstalledContent session = tablet.Start(trial);

                Content named = back == "app" ? tablet.InTheApp : back == "good" ? good : unknown;
                AssertEqual(back == "unknown" ? ContentVerdict.Load : ContentVerdict.WentBack, session.Judge(named.Name), back);
                AssertEqual(trial.Name, session.Chosen, "a session keeps what it has begun with");
                session.Works();
                session.Sweep();
                Assert(tablet.Disk.Stored.ContainsKey(HashOf("lake6")), "its files stay until it ends");

                AssertEqual(back == "app" ? tablet.InTheApp.Name : good.Name, tablet.Open().Chosen, "the next one goes back to: " + back);
                AssertEqual(0, tablet.Note.DoubtOf(trial.Name), "it has worked, so nothing is held against it");
            }
        }

        private static void Judge_LostAFile()
        {
            foreach (bool isRunning in new[] { false, true })
            {
                string what = "the session runs: " + isRunning;
                var tablet = new Tablet();
                Content good = tablet.Make(4, "lake", "river");
                tablet.StartThatWorks(good);
                CatalogBundle lake = Bundle("lake");
                lake.SizeBytes++;
                Content next = tablet.Make("catalog_camp_v1.0_b5_prod_50.lzma", new[] { lake });

                // Nobody sees the damage before the next content is loaded, whose catalog has another size of the same bundle.
                tablet.Disk.Stored[HashOf("lake")] = BytesOf("l?ke");
                InstalledContent session = tablet.Open();
                AssertEqual(good.Name, session.Chosen, what + ": it looks whole");
                if (isRunning) session.Begin();
                session.Judge(next.Name);
                session.Keep(next.Name, next.File);
                AssertEqual("lake", Missing(session, next), what + ": the damaged one is deleted");

                // The owner goes back while it is loaded.
                AssertEqual(ContentVerdict.Load, session.Judge(good.Name), what + ": the good one has no lake now");
                session.Keep(good.Name, good.File);
                AssertEqual("lake", Missing(session, good), what);
                Assert(tablet.Load(session, good), what + ": it is whole again");
                AssertEqual(good.Name, tablet.StartWithoutInternet().Chosen, what + ", and the next start has it");

                // Somebody clears the folder between two words of the server.
                session = tablet.Open();
                if (isRunning) session.Begin();
                AssertEqual(ContentVerdict.NothingNew, session.Judge(good.Name), what);
                tablet.Disk.Stored.Remove(HashOf("river"));
                AssertEqual(ContentVerdict.Load, session.Judge(good.Name), what + ": the river is gone");
                AssertEqual(isRunning, session.Chosen == good.Name, what + ": before it is taken it can still be left out");
            }
        }

        private static void Ready_NowOrNext()
        {
            var tablet = new Tablet();
            Content first = tablet.Make(4), second = tablet.Make(5);
            InstalledContent session = tablet.Open();
            session.Judge(first.Name);
            Assert(session.IsContentOfTheApp, "not here yet");
            tablet.Load(session, first);
            Assert(session.Chosen == first.Name && session.IsOnTrial, "taken in the same start");
            AssertEqual(first.Name, tablet.Open().Chosen, "also when the app ends before the session begins");
            Assert(!session.IsAnotherWaiting, "this session can still take what comes");
            session.Begin();
            session.Works();

            session.Judge(second.Name);
            Assert(!session.IsAnotherWaiting, "it is not here yet");
            tablet.Load(session, second);
            AssertEqual(first.Name, session.Chosen, "a session that runs keeps its content");
            Assert(session.IsAnotherWaiting, "and says that there is news");
            AssertEqual(ContentVerdict.NothingNew, session.Judge(second.Name), "the server is asked once more");
            Assert(session.IsAnotherWaiting, "it still waits");
            session.Works();
            session.Sweep();
            AssertEqual(second.Name, tablet.Open().Chosen, "the next one takes it");
            AssertEqual(first.Name, tablet.Note.Good.Catalog, "and has a way back");

            // The app asks the server once more when the last file has come, and only then it says that all is ready.
            tablet = new Tablet();
            tablet.StartThatWorks(first = tablet.Make(4));
            byte[] lake = tablet.Disk.Stored[HashOf("lake4")];
            tablet.Disk.Stored.Remove(HashOf("lake4"));
            session = tablet.Open();
            AssertEqual(ContentVerdict.Load, session.Judge(first.Name), "a bundle is gone");
            tablet.Disk.Stored[HashOf("lake4")] = lake;
            AssertEqual(ContentVerdict.NothingNew, session.Judge(first.Name), "it is here again");
            AssertEqual(first.Name, session.Chosen, "so it is taken");
            Assert(!session.Ready(first.Name), "nobody waits for it any more");
            AssertEqual(first.Name, session.Begin(), "and nothing takes it away again");
        }

        private static void AnotherWaits_WithTheContentOfTheApp()
        {
            // A newer one did not work, and the one before it is still good.
            var tablet = new Tablet();
            Content good = tablet.Make(4), broken = tablet.Make(5);
            tablet.StartThatWorks(good);
            InstalledContent session = tablet.Start(broken);
            session.Fails(fileWasDamaged: false);
            Assert(session.IsContentOfTheApp && session.IsAnotherWaiting, "the good one is still here");
            AssertEqual(ContentVerdict.KnownAsBad, session.Judge(broken.Name), "nobody has taken it back yet");
            Assert(session.IsAnotherWaiting, "that changes nothing");
            session.Judge(good.Name);
            Assert(session.IsAnotherWaiting, "also when the owner has gone back to it");
            session = tablet.Open();
            AssertEqual(good.Name, session.Begin(), "that is what the next session takes");
            Assert(!session.IsAnotherWaiting, "and then nothing waits");

            // The good one does not work any more either. Then nothing is left.
            session.Fails(fileWasDamaged: false);
            Assert(!session.IsAnotherWaiting, "both are bad");

            // The owner takes everything back.
            tablet = new Tablet();
            tablet.StartThatWorks(good = tablet.Make(4));
            session = tablet.Start(tablet.Make(5));
            session.Fails(fileWasDamaged: false);
            session.Judge(tablet.InTheApp.Name);
            Assert(!session.IsAnotherWaiting, "the content of the app is the one that is wanted");

            // A file was missing at the start, and comes while the app runs. The content stands in the line as good or on trial.
            foreach (bool hasWorked in new[] { true, false })
            {
                tablet = new Tablet();
                session = tablet.Start(good = tablet.Make(4));
                if (hasWorked) session.Works();
                tablet.Disk.Stored.Remove(HashOf("lake4"));
                session = tablet.StartWithoutInternet();
                Assert(session.IsContentOfTheApp && !session.IsAnotherWaiting, "it is not whole, has worked: " + hasWorked);
                AssertEqual(ContentVerdict.Load, session.Judge(good.Name), "the file is missing");
                Assert(tablet.Load(session, good) && session.IsAnotherWaiting, "now it is whole, has worked: " + hasWorked);
                session = tablet.Open();
                AssertEqual(good.Name, session.Begin(), "the next session takes it, has worked: " + hasWorked);
                Assert(!session.IsAnotherWaiting, "and then nothing waits, has worked: " + hasWorked);
            }

            // A start of the good one did not say that it works, and now the device is full: its starts cannot be counted, so nobody takes
            // it. An app that began anew for it would do that after every question.
            tablet = new Tablet();
            tablet.StartThatWorks(good = tablet.Make(4));
            tablet.StartWithoutInternet();
            tablet.Disk.Has = FakeDisk.Trouble.NoRoom;
            for (int start = 1; start <= 3; start++)
            {
                session = tablet.Start(good);
                Assert(session.IsContentOfTheApp && !session.IsAnotherWaiting, "a full disk, start " + start);
                AssertEqual(ContentVerdict.NothingNew, session.Judge(good.Name), "it is here");
                Assert(!session.IsAnotherWaiting, "nor after a question, start " + start);
            }
            tablet.Disk.Has = FakeDisk.Trouble.None;
            AssertEqual(good.Name, tablet.Start(good).Chosen, "with room it is taken");

            // The same with one that is on trial and nothing good before it.
            tablet = new Tablet();
            session = tablet.Open();
            session.Judge((good = tablet.Make(4)).Name);
            tablet.Fetch(session, good);
            tablet.Disk.Has = FakeDisk.Trouble.NoRoom;
            Assert(session.Ready(good.Name), "only the memory knows it");
            session.Begin();
            Assert(session.IsContentOfTheApp && !session.IsAnotherWaiting, "on trial and a full disk");
        }

        private static Tablet WithTheSea(out Content good)
        {
            var tablet = new Tablet();
            good = tablet.Add(new Content(tablet.Make(4).Name, new[] { "forest", "lake4", "sea", "waves", "fish" }.Select(Bundle),
                new CatalogPack { Name = "coast", Bundles = new[] { "sea", "waves", "fish" } }));
            tablet.StartThatWorks(good);
            InstalledContent session = tablet.StartWithoutInternet();
            foreach (CatalogBundle bundle in session.AskForPack("coast")) tablet.Disk.Stored[bundle.Hash] = BytesOf(bundle.Name);
            Assert(session.HasPack("coast"), "it is here");
            session.Works();
            return tablet;
        }

        private static int PartsOfTheSea(Tablet tablet) => new[] { "sea", "waves", "fish" }.Count(name => tablet.Disk.Stored.ContainsKey(HashOf(name)));

        private static void GiveUpPack_EndsAnywhere()
        {
            bool wasWhole = false, wasGone = false;
            for (int moments = 0; moments < 12; moments++)
            {
                Tablet tablet = WithTheSea(out Content good);
                InstalledContent session = tablet.StartWithoutInternet();
                tablet.Disk.EndAfter(moments, () => session.GiveUpPack("coast"));

                session = tablet.StartWithoutInternet();
                int parts = PartsOfTheSea(tablet);
                string when = "the app ended after " + moments + " moments, and " + parts + " parts are here";
                Assert(parts == 0 || parts == 3, when);
                AssertEqual(parts == 3, session.HasPack("coast"), when);
                AssertEqual(parts == 0, session.IsGivenUp("coast"), when);
                AssertEqual(0, session.PacksToLoad.Count, when);
                AssertEqual(good.Name, session.Chosen, when);
                wasWhole |= parts == 3;
                wasGone |= parts == 0;
            }
            Assert(wasWhole && wasGone, "the moments go from before the first step to after the last one");
        }

        private static void GiveUpPack_FullDisk()
        {
            // The first note does not fit, the one after the deletion does.
            Tablet tablet = WithTheSea(out Content good);
            InstalledContent session = tablet.StartWithoutInternet();
            tablet.Disk.Has = FakeDisk.Trouble.NoRoom;
            tablet.Disk.Deleting = _ => tablet.Disk.Has = FakeDisk.Trouble.None;
            Assert(session.GiveUpPack("coast"), "a full device is why somebody does it");
            session = tablet.StartWithoutInternet();
            Assert(session.IsGivenUp("coast") && session.PacksToLoad.Count == 0 && PartsOfTheSea(tablet) == 0, "it is noted now");

            // It is asked for again, and that is only noted when it has come.
            tablet.Disk.Has = FakeDisk.Trouble.NoRoom;
            tablet.Disk.Deleting = _ => { };
            foreach (CatalogBundle bundle in session.AskForPack("coast")) tablet.Disk.Stored[bundle.Hash] = BytesOf(bundle.Name);
            tablet.Disk.Has = FakeDisk.Trouble.None;
            session.NoteAskedPacks();
            session = tablet.StartWithoutInternet();
            Assert(session.HasPack("coast") && session.Chosen == good.Name, "the next start does not delete it");
        }

        private static void GiveUpPack_FullDiskEndsAnywhere()
        {
            bool wasGone = false;
            for (int moments = 0; moments < 14; moments++)
            {
                Tablet tablet = WithTheSea(out _);
                InstalledContent session = tablet.StartWithoutInternet();
                tablet.Disk.Has = FakeDisk.Trouble.NoRoom;
                tablet.Disk.Deleting = _ => tablet.Disk.Has = FakeDisk.Trouble.None;
                tablet.Disk.EndAfter(moments, () => session.GiveUpPack("coast"));
                int left = PartsOfTheSea(tablet);
                tablet.Disk.Has = FakeDisk.Trouble.None;
                session = tablet.StartWithoutInternet();
                // Only between the first file and the note it can still come back: there was no room to write anything before that.
                if (left < 2) AssertEqual(0, session.PacksToLoad.Count, "the app ended after " + moments + " moments, with " + left + " parts left");
                wasGone |= session.IsGivenUp("coast") && PartsOfTheSea(tablet) == 0;
            }
            Assert(wasGone, "the moments go to after the last step");
        }

        private static void GiveUpPack_FullDiskInUse()
        {
            Tablet tablet = WithTheSea(out _);
            InstalledContent session = tablet.StartWithoutInternet();
            session.IsInUse = _ => true;
            tablet.Disk.Has = FakeDisk.Trouble.NoRoom;
            tablet.Disk.Deleting = _ => tablet.Disk.Has = FakeDisk.Trouble.None;
            Assert(session.GiveUpPack("coast"), "it is given up");
            AssertEqual(3, PartsOfTheSea(tablet), "all of it is open");
            session.IsInUse = _ => false;
            session.FilesWereClosed();
            AssertEqual(0, PartsOfTheSea(tablet), "it is closed");
            session = tablet.StartWithoutInternet();
            Assert(session.IsGivenUp("coast") && session.PacksToLoad.Count == 0, "the next start knows it");
        }

        private static void GiveUpPack_BothInTheNote()
        {
            Tablet tablet = WithTheSea(out _);
            tablet.Disk.Stored[AskedPacks.FileName] = BytesOf("- coast\ncoast");
            InstalledContent session = tablet.StartWithoutInternet();
            Assert(session.HasPack("coast") && !session.IsGivenUp("coast") && PartsOfTheSea(tablet) == 3, "nothing is deleted");
        }

        private static void GiveUpPack_StuckFile()
        {
            Tablet tablet = WithTheSea(out _);
            InstalledContent session = tablet.StartWithoutInternet();
            tablet.Disk.Stuck.Add(HashOf("sea"));
            session.GiveUpPack("coast");
            Assert(!session.HasPack("coast") && PartsOfTheSea(tablet) == 1, "it is not here, whatever lies there");
            tablet.Disk.Stuck.Clear();
            tablet.StartWithoutInternet();
            AssertEqual(0, PartsOfTheSea(tablet), "the next start tries again");
        }

        private static void Ready_NotAskedFor()
        {
            var tablet = new Tablet();
            Content first = tablet.Make(4), second = tablet.Make(5);
            InstalledContent session = tablet.Open();
            tablet.Bring(first);
            Assert(!session.Ready(first.Name), "it is here, but the server has not named it");
            Assert(session.IsContentOfTheApp && tablet.Note.Next.IsNone, "so it is not taken");

            session.Judge(first.Name);
            session.Judge(second.Name);
            Assert(!tablet.Load(session, first), "the server has named another one since");
            Assert(session.IsContentOfTheApp, "so it is not taken either");
            Assert(tablet.Load(session, second), "that one is wanted");
            AssertEqual(second.Name, session.Chosen, "and taken");

            session.Judge(tablet.InTheApp.Name);
            Assert(!tablet.Load(session, second), "the server has gone back since");
            Assert(session.IsContentOfTheApp, "also when all of it is here");

            // The content in use is taken back and named again. While it is loaded, the app says that it does not work.
            tablet = new Tablet();
            session = tablet.Start(first = tablet.Make(4));
            session.Judge(tablet.InTheApp.Name);
            AssertEqual(ContentVerdict.Load, session.Judge(first.Name), "it was forgotten");
            session.Fails(fileWasDamaged: false);
            tablet.Disk.Stored.Remove(HashOf("lake4"));
            AssertEqual("", Missing(session, first), "nothing is loaded for what does not work");
            tablet.Bring(first);
            Assert(!session.Ready(first.Name) && tablet.Open().IsContentOfTheApp, "and it is not taken again");
            session.Works();
            session.Sweep();
            Assert(!tablet.Disk.Stored.ContainsKey(HashOf("lake4")), "nobody needs its files");
        }

        private static void Ready_NotComplete()
        {
            var tablet = new Tablet();
            Content good = tablet.Make(4), waits = tablet.Make(5), newer = tablet.Make(6);
            tablet.StartThatWorks(good);
            InstalledContent session = tablet.StartWithoutInternet();
            session.Judge(waits.Name);
            Assert(tablet.Load(session, waits), "all of it is here");

            // A still newer one comes in the same session, but not the whole of it.
            session.Judge(newer.Name);
            session.Keep(newer.Name, newer.File);
            AssertEqual("lake6", Missing(session, newer), "this has to be loaded, and is not");
            Assert(!session.Ready(newer.Name), "it is not complete");
            session.Works();
            session.Sweep();
            Assert(tablet.Disk.Stored.ContainsKey(newer.Name), "the loading can go on");
            AssertEqual(waits.Name, tablet.Open().Chosen, "the one that waits is not pushed out by it");

            // The rest has come, and the disk has damaged the catalog in the meantime.
            tablet.Bring(newer);
            tablet.Disk.Stored[newer.Name] = BytesOf("damaged");
            Assert(!session.Ready(newer.Name), "the next start could not open it");
            AssertEqual("", Missing(session, newer), "no bundle has to be loaded again");
            Assert(session.Keep(newer.Name, newer.File) && session.Ready(newer.Name), "only the catalog");
            AssertEqual(newer.Name, tablet.Open().Chosen, "and the next start takes it");

            // Two contents need the sea. It is damaged but has its size, so it counts as here when the loading begins. Then the
            // first screen of the one in use does not open.
            tablet = new Tablet();
            Content next = tablet.Make(5, "sea", "lake5");
            tablet.StartThatWorks(tablet.Make(4, "sea", "lake4"));
            tablet.Disk.Stored[HashOf("sea")] = BytesOf("s?a");
            session = tablet.Open();
            session.Judge(next.Name);
            session.Keep(next.Name, next.File);
            AssertEqual("lake5", Missing(session, next), "the sea is here");
            session.Begin();
            tablet.Disk.Stored.Remove(HashOf("sea")); // BundleProvisioner.DeleteDamagedAsync
            session.Fails(fileWasDamaged: true);
            tablet.Disk.Stored[HashOf("lake5")] = BytesOf("lake5");
            Assert(!session.Ready(next.Name), "the sea is gone");
            AssertEqual("sea", Missing(session, next), "so it is loaded in this session and not in some later one");
            tablet.Disk.Stored[HashOf("sea")] = BytesOf("sea");
            Assert(session.Ready(next.Name), "now it is complete");
            AssertEqual(next.Name, tablet.Open().Chosen, "and the next start takes it");
        }

        private static void Works_IsGood()
        {
            var tablet = new Tablet();
            Content first = tablet.Make(4), second = tablet.Make(5);
            InstalledContent session = tablet.Start(first);
            session.Works();
            Assert(!session.IsOnTrial, "it has shown that it works");
            ContentNote note = tablet.Note;
            Assert(note.Good.Catalog == first.Name && note.Trial.IsNone && note.DoubtOf(first.Name) == 0, "good, and the count has ended");
            tablet.Disk.Writes = 0;
            session.Works();
            AssertEqual(0, tablet.Disk.Writes, "said twice, written once");

            // The app is closed in the first start of the second content. That one gets its other start, and then works.
            tablet.Start(second);
            session = tablet.StartWithoutInternet();
            AssertEqual(second.Name, session.Chosen, "its second start");
            session.Works();
            note = tablet.Note;
            Assert(note.Good.Catalog == second.Name && note.DoubtOf(second.Name) == 0 && note.Bad.Count == 0, "nothing is held against it");

            // It loses a bundle and gets it back. It is still the last one that has worked, so there is a way back from the next one.
            tablet.Disk.Stored.Remove(HashOf("lake5"));
            session = tablet.Start(second);
            Assert(session.Chosen == second.Name && !session.IsOnTrial, "it does not have to show again that it works");
            session.Works();
            Content broken = tablet.Make(6);
            for (int start = 0; start < 2; start++) AssertEqual(broken.Name, tablet.Start(broken).Chosen, "and the app ends");
            AssertEqual(second.Name, tablet.Open().Chosen, "and not the content of the app");
        }

        private static void Fails_IsBad()
        {
            var tablet = new Tablet();
            Content good = tablet.Make(4), broken = tablet.Make(5), next = tablet.Make(6);
            tablet.StartThatWorks(good);
            InstalledContent session = tablet.Start(broken);
            AssertEqual(ContentVerdict.Load, session.Judge(next.Name), "the next one comes in the same session");
            tablet.Load(session, next);

            Assert(session.Fails(fileWasDamaged: false), "something has changed");
            Assert(session.IsContentOfTheApp && !session.IsOnTrial, "the session goes on with the content of the app");
            Assert(session.ChosenDownload == null, "and not with the catalog of the broken one");
            Assert(!session.Fails(fileWasDamaged: false), "there is nothing behind that one");
            AssertEqual(ContentVerdict.KnownAsBad, session.Judge(broken.Name), "it is not loaded again");
            AssertThrows<InvalidOperationException>(session.Sweep, "nothing is deleted before the content of the app works");
            session.Works();
            session.Sweep();
            Assert(!tablet.Disk.Stored.ContainsKey(broken.Name) && tablet.Disk.Stored.ContainsKey(HashOf("lake6")), "only the broken one goes");

            session = tablet.StartWithoutInternet();
            AssertEqual(next.Name, session.Chosen, "the one that waited has not lost its place");
            session.Fails(fileWasDamaged: false);
            session = tablet.StartWithoutInternet();
            AssertEqual(good.Name, session.Chosen, "the last one that has worked");
            session.Works();
            session.Fails(fileWasDamaged: false);
            AssertThrows<InvalidOperationException>(session.Sweep, "that word was for the other content");
            Assert(tablet.StartWithoutInternet().IsContentOfTheApp, "also a good one can be found bad later");
        }

        private static void Fails_DamagedFile()
        {
            foreach (bool hasWorked in new[] { false, true })
                foreach (bool isDeleted in new[] { false, true })
                {
                    string what = "had worked: " + hasWorked + ", the file could be deleted: " + isDeleted;
                    var tablet = new Tablet();
                    Content content = tablet.Make(4);
                    if (hasWorked) tablet.StartThatWorks(content);

                    // The disk damages the bundle in every start, and the server names the content each time.
                    int starts = 0;
                    for (int i = 0; i < 8; i++)
                    {
                        InstalledContent session = tablet.Start(content);
                        if (session.Chosen == content.Name)
                        {
                            starts++;
                            if (isDeleted) tablet.Disk.Stored.Remove(HashOf("lake4"));
                            Assert(session.Fails(fileWasDamaged: true), what);
                        }
                        Assert(session.IsContentOfTheApp, what);
                        session.Works();
                        session.Sweep();
                    }
                    AssertEqual(hasWorked ? 4 : 2, starts, what);
                    AssertEqual(ContentVerdict.KnownAsBad, tablet.Open().Judge(content.Name), what);

                    // Damaged only once.
                    tablet = new Tablet();
                    if (hasWorked) tablet.StartThatWorks(content = tablet.Make(4));
                    tablet.Start(content = tablet.Make(4)).Fails(fileWasDamaged: true);
                    if (isDeleted) tablet.Disk.Stored.Remove(HashOf("lake4"));
                    AssertEqual(hasWorked ? AStartOfGood : AStart, tablet.Note.DoubtOf(content.Name), what + ": this start counts");
                    tablet.StartThatWorks(content);
                    Assert(tablet.Note.Good.Catalog == content.Name && tablet.Note.DoubtOf(content.Name) == 0, what + ": it has worked again");
                }

            // A later screen finds the damage. What was before the word does not count any more.
            var late = new Tablet();
            Content good = late.Make(4), next = late.Make(5);
            late.Start(good); // the app has ended
            InstalledContent running = late.Start(good);
            running.Works();
            running.Fails(fileWasDamaged: true);
            AssertEqual(AStartOfGood, late.Note.DoubtOf(good.Name), "only this start");

            // The disk is full, and so the good one is taken instead of one on trial. That one has a doubt, the good one has none.
            late.StartThatWorks(good);
            late.Start(next);
            running = late.Open();
            late.Disk.Has = FakeDisk.Trouble.NoRoom;
            AssertEqual(good.Name, running.Begin(), "nobody would count");
            late.Disk.Has = FakeDisk.Trouble.None;
            running.Fails(fileWasDamaged: true);
            AssertEqual(AStartOfGood + " " + AStart, late.Note.DoubtOf(good.Name) + " " + late.Note.DoubtOf(next.Name), "each has its own");
        }

        private static void LookForDamage_BeforeItIsGivenUp()
        {
            foreach (string damage in new[] { "none", "changed", "gone", "catalog" })
            {
                var tablet = new Tablet();
                Content good = tablet.Make(4), content = tablet.Make(5, "forest", "lake", "river");
                tablet.StartThatWorks(good);
                InstalledContent session = tablet.Open();
                AssertThrows<InvalidOperationException>(() => Look(session), "nothing was taken yet");
                session.Judge(content.Name);
                tablet.Load(session, content);
                session.Begin();
                if (damage == "changed") tablet.Disk.Stored[HashOf("lake")] = BytesOf("l?ke");
                else if (damage == "gone") tablet.Disk.Stored.Remove(HashOf("lake"));
                else if (damage == "catalog") tablet.Disk.Stored[content.Name] = BytesOf("damaged");

                bool isDamaged = Look(session);
                AssertEqual(damage != "none", isDamaged, damage);
                AssertEqual(damage == "none" || damage == "catalog", tablet.Disk.Stored.ContainsKey(HashOf("lake")), damage + ": only what is damaged goes");
                Assert(tablet.Disk.Stored.ContainsKey(HashOf("river")), damage + ": the river is all right");
                session.Fails(isDamaged);
                session = tablet.Open();
                AssertEqual(good.Name, session.Chosen, damage + ": the last one that has worked");
                AssertEqual(damage == "none" ? ContentVerdict.KnownAsBad : ContentVerdict.Load, session.Judge(content.Name), damage);
                if (damage == "none") continue;
                session.Keep(content.Name, content.File);
                AssertEqual(damage == "catalog" ? "" : "lake", Missing(session, content), damage + ": only this comes again");
            }

            // What lies inside of the app is not compared, nobody could repair it.
            var fresh = new Tablet();
            InstalledContent running = fresh.StartWithoutInternet();
            Assert(!Look(running) && fresh.Disk.Hashed == 0, "the content of the app is never to blame");

            bool Look(InstalledContent session) => session.LookForDamageAsync().GetAwaiter().GetResult();
        }

        private static void Sweep_KeepsWhatIsNeeded()
        {
            Tablet tablet = WithThreeContents(out Content good, out Content trial, out Content next);
            tablet.Disk.Stored.Remove(HashOf("lake6")); // the next one is incomplete and keeps its place
            Content old = tablet.Make(1, "lake1", "lake5"), loaded = tablet.Make(7, "forest", "lake4", "lake7", "sea"), notYet = tablet.Make(8);
            tablet.Bring(old);
            var others = new[]
            {
                "installed-content.txt.backup", "readme.txt", "deadbeef", "0123456789abcdef.txt", "remote-catalog-pointer.txt", HashOf("lake") + "g",
            };
            foreach (string file in others) tablet.Disk.Stored[file] = new byte[1];
            var ours = new[]
            {
                HashOf("left"), HashOf("left") + ".part", HashOf("left") + ".part.tmp", HashOf("left") + ".tmp", new string('a', 64),
                "catalog_old.json", "catalog_camp.lzma.part", HashOf("lake4") + ".part", good.Name + ".tmp", NoteFile.FileName + ".part",
            };
            foreach (string file in ours) tablet.Disk.Stored[file] = new byte[1];

            InstalledContent session = tablet.Open();
            AssertEqual(trial.Name, session.Begin(), "the lake of the next one is missing");
            AssertEqual(ContentVerdict.Load, session.Judge(loaded.Name), "it is loaded while the session runs");
            session.Keep(loaded.Name, loaded.File);
            tablet.Disk.Stored[loaded.Name + ".part"] = new byte[1]; // once more
            AssertEqual("lake7 sea", Missing(session, loaded), "the rest is here");
            tablet.Disk.Stored[HashOf("lake7")] = BytesOf("lake7");
            tablet.Disk.Stored[HashOf("sea") + ".part"] = new byte[1]; // on its way

            AssertThrows<InvalidOperationException>(session.Sweep, "not before the word");
            Assert(tablet.Disk.Stored.ContainsKey(old.Name), "nothing is gone");
            session.Works();
            session.Sweep();
            var expected = new List<string>(others)
            {
                NoteFile.FileName, trial.Name, HashOf("lake5"), next.Name,
                loaded.Name, loaded.Name + ".part", HashOf("lake4"), HashOf("lake7"), HashOf("sea") + ".part",
            };
            AssertFiles(tablet, expected, "the good one was replaced by the trial, and the loaded one needs its lake");

            // The next start knows nothing of the download that has broken off.
            tablet.StartThatWorks(trial);
            AssertFiles(tablet, others.Concat(new[] { NoteFile.FileName, trial.Name, HashOf("lake5") }), "the server has gone back from the next one");

            // Its catalog is still on its way, so nothing is there for it yet.
            session = tablet.StartWithoutInternet();
            AssertEqual(ContentVerdict.Load, session.Judge(notYet.Name), "new");
            tablet.Disk.Stored[notYet.Name + ".part"] = new byte[1];
            tablet.Bring(old);
            session.Works();
            session.Sweep();
            AssertFiles(tablet, others.Concat(new[] { NoteFile.FileName, trial.Name, HashOf("lake5"), notYet.Name + ".part" }), "the old one goes all the same");
        }

        private static void Sweep_OnlyUnfinishedNote()
        {
            // The app has ended before the new note had its name. The old one is gone or damaged, and this start has nothing to write.
            string unfinished = UnfinishedFile.NameOf(NoteFile.FileName);
            foreach (bool isDamaged in new[] { false, true })
            {
                var tablet = new Tablet();
                Content good = tablet.Make(4);
                tablet.StartThatWorks(good);
                tablet.Disk.Stored[unfinished] = tablet.Disk.Stored[NoteFile.FileName];
                tablet.Disk.Stored.Remove(NoteFile.FileName);
                if (isDamaged) tablet.Disk.Stored[NoteFile.FileName] = new byte[9];

                string[] expected = tablet.Disk.Stored.Keys.ToArray();
                for (int start = 0; start < 2; start++)
                {
                    InstalledContent session = tablet.StartWithoutInternet();
                    AssertEqual(good.Name, session.Chosen, "it is read, start " + start + ", damaged: " + isDamaged);
                    session.Works();
                    session.Sweep();
                    AssertFiles(tablet, expected, "and it stays, start " + start + ", damaged: " + isDamaged);
                }

                // Nobody needs it when it was written for another app.
                tablet.AppVersion = "1.1";
                tablet.StartThatWorks(tablet.InTheApp);
                AssertFiles(tablet, new[] { NoteFile.FileName }, "after an update there is a new one, damaged: " + isDamaged);
            }
        }

        private static void AssertFiles(Tablet tablet, IEnumerable<string> expected, string what) =>
            AssertNames(expected, tablet.Disk.Stored.Keys, what);

        private static void AssertNames(IEnumerable<string> expected, IEnumerable<string> there, string what) =>
            AssertEqual(
                string.Join("\n", expected.OrderBy(name => name, StringComparer.Ordinal)),
                string.Join("\n", there.OrderBy(name => name, StringComparer.Ordinal)), what);

        private static void Sweep_CatalogNotReadable()
        {
            var tablet = new Tablet();
            Content good = tablet.Make(4), trial = tablet.Make(5), old = tablet.Make(1);
            tablet.StartThatWorks(good);
            tablet.Start(trial);
            tablet.Disk.Stored[good.Name] = Encoding.UTF8.GetBytes("damaged");
            tablet.Bring(old);

            // The trial does not work yet, and the content of the app is in use: nobody can say what the good one needs.
            tablet.Disk.Stored.Remove(HashOf("lake5"));
            InstalledContent session = tablet.StartWithoutInternet();
            Assert(session.IsContentOfTheApp, "none is complete");
            session.Works();
            session.Sweep();
            Assert(tablet.Disk.Stored.ContainsKey(HashOf("lake4")), "its bundle can be all that is left of it");
            Assert(tablet.Disk.Stored.ContainsKey(HashOf("lake1")), "nobody knows whom this one belongs to");
            Assert(!tablet.Disk.Stored.ContainsKey(old.Name), "but a catalog that nobody has noted goes");
        }

        private static void Sweep_FullDisk()
        {
            var tablet = new Tablet();
            Content good = tablet.Make(4), trial = tablet.Make(5), old = tablet.Make(1);
            tablet.StartThatWorks(good);
            InstalledContent session = tablet.Start(trial);
            tablet.Bring(old);
            tablet.Disk.Has = FakeDisk.Trouble.NoRoom;
            session.Works();
            AssertEqual(good.Name, tablet.Note.Good.Catalog, "the disk does not know that the trial has worked");
            session.Sweep();
            Assert(tablet.Disk.Stored.ContainsKey(HashOf("lake4")), "for the next start the old one is still the last that has worked");
            Assert(!tablet.Disk.Stored.ContainsKey(HashOf("lake1")), "what nobody needs makes room");

            // The room that this has made is used at once.
            tablet.Bring(old);
            tablet.Disk.Deleting = _ => tablet.Disk.Has = FakeDisk.Trouble.None;
            session.Sweep();
            AssertEqual(trial.Name, tablet.Note.Good.Catalog, "now the word is written");
            session.Sweep();
            Assert(!tablet.Disk.Stored.ContainsKey(HashOf("lake4")), "and nobody needs the old one any more");
        }

        private static void MissingBundles_WrongSize()
        {
            var tablet = new Tablet();
            Content content = tablet.Make(4, "forest", "lake4", "sea", "river");
            tablet.StartThatWorks(content);
            tablet.Disk.Stored[HashOf("lake4")] = new byte[2]; // cut off by the disk
            tablet.Disk.Stored.Remove(HashOf("sea"));

            InstalledContent session = tablet.Open();
            AssertEqual(ContentVerdict.Load, session.Judge(content.Name), "it is not complete");
            session.Keep(content.Name, content.File);
            AssertEqual("lake4 sea", Missing(session, content), "one is gone, and one is damaged");
            Assert(!tablet.Disk.Stored.ContainsKey(HashOf("lake4")), "whoever loads it would trust the file by its name");
            Assert(tablet.Disk.Stored.ContainsKey(HashOf("river")), "the others are not touched");
            tablet.Load(session, content);
            AssertEqual(content.Name, session.Begin(), "all is here again");
        }

        private static void Keep_WholeOrNot()
        {
            var tablet = new Tablet();
            Content first = tablet.Make(4), second = tablet.Make(5);
            InstalledContent session = tablet.Open();
            Assert(!session.Keep(first.Name, first.File), "the server has not named it");
            session.Judge(first.Name);
            session.Judge(second.Name);
            Assert(!session.Keep(first.Name, first.File), "the server has named something else while it came");
            AssertEqual(0, tablet.Disk.Stored.Count, "nothing is written for nothing");

            foreach (FakeDisk.Trouble trouble in new[] { FakeDisk.Trouble.NoRoom, FakeDisk.Trouble.NoFlush, FakeDisk.Trouble.NoRename })
            {
                tablet.Disk.Has = trouble;
                Assert(!session.Keep(second.Name, second.File), trouble + ": it says that it is not there");
                AssertEqual(0, tablet.Disk.Stored.Count, trouble + ": and leaves nothing that takes room");
                Assert(!session.Ready(second.Name), trouble + ": nothing is ready");
                AssertThrows<InvalidOperationException>(() => Missing(session, second), trouble + ": and no bundle may come before it");
            }

            tablet.Disk.Has = FakeDisk.Trouble.None;
            Assert(session.Keep(second.Name, second.File), "there is room again");
            AssertFiles(tablet, new[] { second.Name }, "whole, under its name");
            AssertEqual(ContentVerdict.Load, session.Judge(second.Name), "the server says the same once more");
            AssertEqual("lake5", Missing(session, second), "its catalog is still here");
            tablet.Disk.Stored[HashOf("lake5")] = BytesOf("lake5");
            Assert(session.Ready(second.Name), "all of it is here");
            Assert(!session.Keep(second.Name, second.File), "nobody waits for it any more");
        }

        private static void MissingBundles_CatalogFirst()
        {
            var tablet = new Tablet();
            Content first = tablet.Make(4), second = tablet.Make(5);
            InstalledContent session = tablet.Open();
            AssertEqual("", Missing(session, first), "the server has not named it");
            session.Judge(first.Name);
            AssertThrows<InvalidOperationException>(() => Missing(session, first), "the clean-up would not know whom its bundles belong to");
            AssertThrows<ArgumentNullException>(() => session.MissingBundles(first.Name, null), "nobody has opened it");

            // The server names something else while the catalog comes. That is no mistake of the caller.
            session.Judge(second.Name);
            AssertEqual("", Missing(session, first), "it is not wanted any more");
            session.Keep(second.Name, second.File);
            AssertEqual("lake5", Missing(session, second), "but this one is");
        }

        private static void MissingBundles_WrongSizeInCatalog()
        {
            foreach (int wrong in new[] { -1, 1 })
                foreach (bool isRunning in new[] { false, true })
                {
                    string what = "the size is wrong by " + wrong + ", the session runs: " + isRunning;
                    var tablet = new Tablet();
                    Content good = tablet.Make(4, "forest", "lake", "sea");
                    tablet.StartThatWorks(good);
                    CatalogBundle sea = Bundle("sea");
                    sea.SizeBytes += wrong;
                    Content next = tablet.Make("catalog_camp_v1.0_b5_prod_50.lzma", new[] { Bundle("forest"), sea, Bundle("river") });

                    InstalledContent session = tablet.Open();
                    if (isRunning) session.Begin();
                    AssertEqual(ContentVerdict.Load, session.Judge(next.Name), what);
                    session.Keep(next.Name, next.File);
                    AssertEqual("river", Missing(session, next), what + ": the sea is here");

                    // The line breaks.
                    if (!isRunning) AssertEqual(good.Name, session.Begin(), what);
                    session.Works();
                    AssertEqual(good.Name, tablet.Open().Chosen, what + ": it still has all its files");

                    // The disk changes the sea, and its size stays. The good one looks whole, but the new one looks at the bytes.
                    tablet.Disk.Stored[HashOf("sea")] = BytesOf("s?a");
                    session = tablet.Open();
                    AssertEqual(good.Name, session.Chosen, what + ": it looks whole");
                    session.Judge(next.Name);
                    session.Keep(next.Name, next.File);
                    AssertEqual("sea river", Missing(session, next), what);
                    Assert(session.IsContentOfTheApp, what + ": then the sea is gone for all who need it");

                    tablet.StartThatWorks(next);
                    AssertEqual(next.Name, tablet.Open().Chosen, what + ": the new one is complete when the rest is here, also for the next start");
                    tablet.Disk.Stored[HashOf("sea")] = BytesOf("s?a");
                    Assert(tablet.Open().IsContentOfTheApp, what + ": other bytes are found when the size does not fit");
                }
        }

        private static void WrongOrder()
        {
            var tablet = new Tablet();
            InstalledContent session = tablet.Open();
            AssertThrows<InvalidOperationException>(session.Works, "nothing was taken yet");
            AssertThrows<InvalidOperationException>(() => session.Fails(fileWasDamaged: false), "nothing was taken yet");
            AssertThrows<InvalidOperationException>(session.Sweep, "nothing has worked yet");
            session.Begin();
            AssertThrows<InvalidOperationException>(() => session.Begin(), "a session begins once");
            AssertThrows<InvalidOperationException>(session.Sweep, "nothing has worked yet");

            var places = new BundlePlaces("f");
            Func<byte[], Catalog> decode = CatalogBinary.Read;
            var hasher = new Sha256ContentHasher();
            AssertThrows<ArgumentNullException>(() => InstalledContent.Open(null, "1.0", "c", decode, hasher), "no folder");
            AssertThrows<ArgumentNullException>(() => InstalledContent.Open(places, null, "c", decode, hasher), "no version");
            AssertThrows<ArgumentNullException>(() => InstalledContent.Open(places, "1.0", "c", null, hasher), "nobody opens a catalog");
            AssertThrows<ArgumentNullException>(() => InstalledContent.Open(places, "1.0", "c", decode, null), "nobody compares");
        }

        private static void NothingInside()
        {
            var tablet = new Tablet();
            tablet.InTheApp = tablet.Make("", new CatalogBundle[0]);
            Content first = tablet.Make(4), second = tablet.Make(5);
            InstalledContent session = tablet.Open();
            Assert(session.Chosen == null && session.IsContentOfTheApp && !session.IsOnTrial, "there is nothing to open");
            AssertEqual(ContentVerdict.Load, session.Judge(first.Name), "nothing is older than nothing");
            Assert(session.Begin() == null, "a session without content");
            session.Works();

            tablet.StartThatWorks(first);
            session = tablet.Start(second);
            AssertEqual(second.Name, session.Chosen, "taken like in every app");
            session.Fails(fileWasDamaged: false);
            Assert(session.Chosen == null, "there is no other one behind it in this session");
            session.Works(); // the first screen has come after all
            session.Sweep();
            AssertFiles(tablet, new[] { NoteFile.FileName, first.Name, second.Name, HashOf("forest"), HashOf("lake4"), HashOf("lake5") },
                "so the app goes on with it and needs its files");
            AssertEqual(first.Name, tablet.Open().Chosen, "the next start has the last one that has worked");

            AssertEqual(ContentVerdict.KnownAsBad, tablet.Open().Judge(second.Name), "and can do without the one that has failed");
            tablet.StartThatWorks(first);
            AssertFiles(tablet, new[] { NoteFile.FileName, first.Name, HashOf("forest"), HashOf("lake4") }, "then its files go");
        }

        private static Tablet WithNothingInside(out Content first, out Content second)
        {
            var tablet = new Tablet();
            tablet.InTheApp = tablet.Make("", new CatalogBundle[0]);
            first = tablet.Make(4);
            second = tablet.Make(5);
            return tablet;
        }

        private static void NothingInside_NeverEmpty()
        {
            // The very first content does not get to its first screen, again and again: a child closes the app at its loading page.
            Tablet tablet = WithNothingInside(out Content first, out Content second);
            AssertEqual(first.Name, tablet.Start(first).Chosen, "loaded in the first start");
            AssertStarts(first, "the first one");
            tablet.Disk.Writes = 0;
            AssertStarts(first, "once more");
            AssertEqual(0, tablet.Disk.Writes, "after some starts nothing changes any more, so nothing is written");
            AssertEqual(ContentVerdict.NothingNew, tablet.Open().Judge(first.Name), "it is not loaded again either");

            // The app itself says that it does not work. This session has nothing else, but the next one can try it once more.
            InstalledContent session = tablet.StartWithoutInternet();
            Assert(session.Fails(fileWasDamaged: false) && session.Chosen == null, "nothing is behind it");
            AssertStarts(first, "after that word");

            // Something else comes and works. Now the device can do without the first one, and that at once.
            session = tablet.Start(second);
            AssertEqual(second.Name, session.Chosen, "the newer one gets its starts");
            session.Works();
            AssertEqual(ContentVerdict.KnownAsBad, session.Judge(first.Name), "so much spoke against it");
            AssertStarts(second, "the last one that has worked is never given up");
            session = tablet.StartWithoutInternet();
            session.Fails(fileWasDamaged: false);
            AssertEqual(second.Name, tablet.Open().Chosen, "not even when the app says it");

            // A damaged file is found all the same.
            tablet.Disk.Stored[HashOf("lake5")] = BytesOf("l?ke5");
            session = tablet.Open();
            Assert(session.Chosen == null, "not with a damaged file");
            AssertEqual(ContentVerdict.Load, session.Judge(second.Name), "it comes again");
            session.Keep(second.Name, second.File);
            AssertEqual("lake5", Missing(session, second), "and only that file");

            // The last start has taken the good one, and a file of it is damaged. The one on trial is only given up for a whole one.
            tablet = WithNothingInside(out first, out second);
            Content good = first, trial = second;
            tablet.Write(note =>
            {
                note.Good = tablet.Bring(good);
                note.Trial = tablet.Bring(trial);
                note.SetDoubt(trial.Name, 2 * AStart);
                note.SetDoubt(good.Name, AStartOfGood);
            });
            AssertEqual(good.Name, tablet.Open().Chosen, "the good one is whole");
            tablet.Disk.Stored[HashOf("lake4")] = BytesOf("l?ke4");
            AssertEqual(trial.Name, tablet.Open().Chosen, "the good one is damaged");

            // What was given up for another one is taken again when that one is lost.
            tablet = WithNothingInside(out first, out second);
            tablet.StartThatWorks(first);
            for (int start = 1; start <= 2; start++) AssertEqual(second.Name, tablet.Start(second).Chosen, "on trial, start " + start);
            session = tablet.Start(second);
            AssertEqual(first.Name, session.Chosen, "the last one that has worked");
            AssertEqual(ContentVerdict.KnownAsBad, session.Judge(second.Name), "as long as that one is here");
            tablet.Disk.Stored.Remove(HashOf("lake4"));
            tablet.Disk.Stored[second.Name] = second.File;
            tablet.Disk.Stored[HashOf("lake5")] = BytesOf("l?ke5"); // it lies there from before
            session = tablet.Open();
            Assert(session.Chosen == null, "nothing is whole");
            AssertEqual(ContentVerdict.Load, session.Judge(second.Name), "better than nothing");
            session.Keep(second.Name, second.File);
            AssertEqual("lake5", Missing(session, second), "nobody has looked at its files since");
            tablet.Disk.Stored[HashOf("lake5")] = BytesOf("lake5");
            Assert(session.Ready(second.Name) && session.Chosen == second.Name, "the app opens something");
            AssertEqual(0, tablet.Note.Bad.Count, "it is not bad any more");
            AssertStarts(second, "it is the only one now");

            // Nobody can count the start, and there is nothing else to take.
            foreach (FakeDisk.Trouble trouble in new[] { FakeDisk.Trouble.NoRoom, FakeDisk.Trouble.NoFlush, FakeDisk.Trouble.NoRename })
                foreach (bool hasWorked in new[] { false, true })
                {
                    tablet = WithNothingInside(out first, out _);
                    if (hasWorked) tablet.StartThatWorks(first);
                    tablet.Start(first).Fails(fileWasDamaged: false);
                    session = tablet.Open();
                    Assert(session.IsOnTrial, "it has to show that it works");
                    tablet.Disk.Has = trouble;
                    AssertEqual(first.Name, session.Begin(), trouble + ", had worked: " + hasWorked);
                }

            void AssertStarts(Content content, string what)
            {
                for (int start = 1; start <= 9; start++)
                    AssertEqual(content.Name, tablet.StartWithoutInternet().Chosen, what + ", start " + start);
            }
        }

        private static void BesideTheCaller()
        {
            string temp = Path.Combine(Path.GetTempPath(), "installed_threads_" + Guid.NewGuid().ToString("N"));
            try
            {
                var app = new RealApp(temp);
                string second = app.Publish(2, "lake", "sea");
                app.Start(second); // and the app ends, so the next start compares its files
                app.Hasher.Threads.Clear();
                using var stop = new CancellationTokenSource();
                stop.Cancel();
                AssertThrows<OperationCanceledException>(() => app.OpenAsync(stop.Token).GetAwaiter().GetResult(), "an app that closes waits for nothing");
                AssertEqual(0, app.Hasher.Threads.Count, "and nothing is compared any more");
                Program.OneThread.Run(async () =>
                {
                    int own = Thread.CurrentThread.ManagedThreadId;
                    InstalledContent session = await app.OpenAsync();
                    Assert(app.Hasher.Threads.Count > 0 && !app.Hasher.Threads.Contains(own), "opening compares a whole content");
                    AssertEqual(own, Thread.CurrentThread.ManagedThreadId, "and the caller goes on where it was");
                    session.Begin();
                    app.Hasher.Threads.Clear();
                    Assert(!await session.LookForDamageAsync(), "nothing is damaged");
                    Assert(app.Hasher.Threads.Count > 0 && !app.Hasher.Threads.Contains(own), "and so does the last look");

                    // The next start loads what was damaged, and compares the rest once more.
                    session.Works();
                    session = await app.OpenAsync();
                    session.Begin();
                    session.Fails(fileWasDamaged: true);
                    File.Delete(app.PathOf(app.FileOf("lake")));
                    session = await app.OpenAsync();
                    AssertEqual(ContentVerdict.Load, session.Judge(second), "a file is missing");
                    byte[] file = app.Server.Files[second];
                    session.Keep(second, file);
                    app.Hasher.ThreadsOfFiles.Clear(); // the catalogs are small, and not only this one is opened here
                    Catalog opened = CatalogCodec.Decode(file, _ => throw new FormatException("no JSON here"));
                    AssertEqual("lake", (await session.MissingBundlesAsync(second, opened)).Single().Name, "only that one");
                    Assert(app.Hasher.ThreadsOfFiles.Count > 0 && !app.Hasher.ThreadsOfFiles.Contains(own), "the sea is compared beside it too");
                    Task cancelled = session.MissingBundlesAsync(second, opened, stop.Token);
                    await Task.WhenAny(cancelled);
                    Assert(cancelled.IsCanceled, "who does not wait any more hears that");
                    return true;
                });
            }
            finally { Directory.Delete(temp, recursive: true); }
        }

        // ---- the promises ------------------------------------------------------------------------

        private static void Promise_AlwaysComplete()
        {
            Tablet tablet = WithThreeContents(out Content good, out Content trial, out Content next);
            var all = new Dictionary<string, byte[]>(tablet.Disk.Stored);
            string[] files = all.Keys.Where(name => name != NoteFile.FileName).ToArray();
            AssertEqual(6, files.Length, "three catalogs and three lakes");
            for (int gone = 0; gone < 1 << files.Length; gone++)
                foreach (bool isDamaged in new[] { false, true })
                {
                    tablet.Disk.PutBack(all);
                    for (int i = 0; i < files.Length; i++)
                    {
                        if ((gone & 1 << i) == 0) continue;
                        if (isDamaged) tablet.Disk.Stored[files[i]] = new byte[1];
                        else tablet.Disk.Stored.Remove(files[i]);
                    }
                    InstalledContent session = tablet.Open();
                    string chosen = session.Chosen;
                    Content expected = new[] { next, trial, good }.FirstOrDefault(IsWhole) ?? tablet.InTheApp;
                    AssertEqual(expected.Name, chosen, "without the files " + Convert.ToString(gone, 2) + ", damaged: " + isDamaged);
                    AssertEqual(chosen, session.Begin(), "and it is taken");
                }

            bool IsWhole(Content content) =>
                tablet.Disk.Stored.TryGetValue(content.Name, out byte[] file) && file.SequenceEqual(content.File) &&
                content.BundleFiles.All(name => name == HashOf("forest") || tablet.Disk.Stored.TryGetValue(name, out byte[] bundle) && bundle.Length > 1);
        }

        private static void Promise_BrokenContent()
        {
            foreach (string end in new[] { "the app ends", "the app says it", "it hangs, and the child goes home" })
                foreach (bool hasGood in new[] { false, true })
                {
                    string what = end + ", there was a good one: " + hasGood;
                    var tablet = new Tablet();
                    Content good = tablet.Make(4), broken = tablet.Make(5);
                    if (hasGood) tablet.StartThatWorks(good);

                    int starts = 0;
                    var loaded = new List<int>();
                    for (int start = 1; start <= 8; start++)
                    {
                        InstalledContent session = tablet.Open();
                        ContentVerdict verdict = session.Judge(broken.Name);
                        if (verdict == ContentVerdict.Load)
                        {
                            loaded.Add(start);
                            tablet.Load(session, broken);
                        }
                        if (session.Begin() == broken.Name)
                        {
                            starts++;
                            if (end == "it hangs, and the child goes home") session.GoesToBackground();
                            if (end != "the app says it") continue; // the app has ended
                            session.Fails(fileWasDamaged: false);
                            Assert(session.IsContentOfTheApp, what + ": the child plays with the content of the app");
                        }
                        else AssertEqual(hasGood ? good.Name : tablet.InTheApp.Name, session.Chosen, what + ": the last one that has worked");
                        session.Works();
                        session.Sweep();
                    }
                    AssertEqual(end == "the app says it" ? 1 : end == "the app ends" ? 2 : 4, starts, what);
                    AssertEqual("1", string.Join(" ", loaded), what + ": loaded once and never again");
                }

            // By a way around: each time that another content takes its place, it is named and loaded again.
            var around = new Tablet();
            Content first = around.Make(5), second = around.Make(6);
            var taken = new List<string>();
            foreach (Content named in new[] { first, second, first, second, first, second, first })
            {
                string chosen = around.Start(named).Chosen; // and the app ends
                taken.Add(chosen == first.Name ? "first" : chosen == second.Name ? "second" : "app");
            }
            AssertEqual("first second first second app app app", string.Join(" ", taken), "two starts for each, and not two each time");
        }

        private static void Promise_NewestContent()
        {
            var tablet = new Tablet();
            for (int build = 4; build < 8; build++)
            {
                Content content = tablet.Make(build);
                AssertEqual(content.Name, tablet.Start(content).Chosen, "in time: by the start that finds it");
            }

            Content slow = tablet.Make(8);
            InstalledContent session = tablet.Open();
            AssertEqual(ContentVerdict.Load, session.Judge(slow.Name), "new");
            Assert(session.Begin() != slow.Name, "too slow for this one");
            session.Works();
            tablet.Load(session, slow);
            session.Sweep();
            AssertEqual(slow.Name, tablet.StartWithoutInternet().Chosen, "by the next one, also without internet");

            // The line is so slow that a start brings two bundles, one before the clean-up and one after it.
            Content large = tablet.Make(9, "part1", "part2", "part3", "part4", "part5", "part6");
            var loaded = new List<string>();
            while (tablet.Open().Chosen != large.Name && loaded.Count < 20)
            {
                session = tablet.StartWithoutInternet();
                session.Judge(large.Name);
                session.Keep(large.Name, large.File);
                LoadOne();
                session.Works();
                session.Sweep();
                LoadOne();
                session.Ready(large.Name);
            }
            AssertEqual("part1 part2 part3 part4 part5 part6", string.Join(" ", loaded), "what has come stays, and nothing is loaded twice");

            void LoadOne()
            {
                CatalogBundle bundle = session.MissingBundles(large.Name, large.Catalog)[0];
                tablet.Disk.Stored[bundle.Hash] = BytesOf(bundle.Name);
                loaded.Add(bundle.Name);
            }
        }

        private static void Promise_GoBack()
        {
            // The owner publishes 4, 5 and 6 and goes back from there, on devices that have worked with all of them.
            foreach (int back in new[] { 5, 4, 3, 2 })
            {
                var tablet = new Tablet();
                for (int build = 4; build <= 6; build++) tablet.StartThatWorks(tablet.Make(build));
                Content named = back == 3 ? tablet.InTheApp : tablet.Make(back);
                string expected = back >= 4 ? named.Name : tablet.InTheApp.Name;
                AssertEqual(expected, tablet.Start(named).Chosen, "back to " + back);
                AssertEqual(expected, tablet.StartWithoutInternet().Chosen, "and it stays there, " + back);
                Content newer = tablet.Make(7);
                AssertEqual(newer.Name, tablet.Start(newer).Chosen, "until something new comes, after " + back);
            }
        }

        private static void Promise_Files()
        {
            // The server names something else in every start, and every third download is ready when the session runs already.
            var tablet = new Tablet();
            var random = new Random(1);
            for (int start = 0; start < 200; start++)
            {
                Content named = tablet.Make(random.Next(4, 12));
                InstalledContent session = tablet.Open();
                bool isLoaded = session.Judge(named.Name) != ContentVerdict.Load;
                if (!isLoaded && random.Next(3) > 0)
                {
                    tablet.Load(session, named);
                    isLoaded = true;
                }
                string[] inUse = session.Begin() == tablet.InTheApp.Name
                    ? new string[0] : new[] { session.Chosen, HashOf("lake" + CatalogNameVersion.Parse(session.Chosen).Build) };
                tablet.Disk.Deleting = file => Assert(!inUse.Contains(file), file + " is in use");
                session.Works();
                if (!isLoaded) tablet.Load(session, named);
                session.Sweep();
                foreach (string file in inUse) Assert(tablet.Disk.Stored.ContainsKey(file), file + " is still there");

                var needed = new[] { session.Chosen, tablet.Note.Good.Catalog, tablet.Note.Next.Catalog }
                    .Where(name => !string.IsNullOrEmpty(name) && name != tablet.InTheApp.Name).Distinct().ToList();
                Assert(tablet.Note.Trial.IsNone, "nothing is on trial after the word");
                AssertFiles(tablet, needed.Concat(needed.Select(name => HashOf("lake" + CatalogNameVersion.Parse(name).Build)))
                    .Concat(tablet.Disk.Stored.ContainsKey(NoteFile.FileName) ? new[] { NoteFile.FileName } : new string[0]), "start " + start);
            }
        }

        private static void Promise_WritesNothing()
        {
            var tablet = new Tablet();
            Content content = tablet.Make(4), bad = tablet.Make(5), older = tablet.Make(2);
            AssertQuiet(tablet.InTheApp, "nothing was ever loaded");
            AssertQuiet(older, "the server has only an older one");
            tablet.StartThatWorks(content);
            AssertQuiet(content, "the same content again");
            tablet.Start(bad).Fails(fileWasDamaged: false);
            AssertQuiet(bad, "the server still names what does not work here");
            tablet.AppVersion = "1.1";
            tablet.StartWithoutInternet(); // this one writes the note anew
            AssertQuiet(content, "an update of the app, and nothing new for it");

            void AssertQuiet(Content named, string what)
            {
                foreach (bool hasInternet in new[] { true, false })
                {
                    tablet.Disk.Writes = tablet.Disk.MadeEmpty = 0;
                    InstalledContent session = tablet.Open();
                    if (hasInternet) session.Judge(named.Name);
                    session.Begin();
                    AssertEqual(session.IsContentOfTheApp ? 0 : 1, tablet.Disk.MadeEmpty, what + ": only a downloaded one leaves the empty file");
                    session.Works();
                    session.Sweep();
                    AssertEqual(0, tablet.Disk.Writes, what + ", internet: " + hasInternet);
                    Assert(!tablet.Disk.Stored.ContainsKey(NoteFile.MarkerName), what + ": and that has gone");
                }
            }
        }

        private static void Promise_ClosedAnywhere()
        {
            // The content ends the app, and in the first three starts somebody closes it even before that, at each moment of each start.
            const int All = 20; // more moments than a start has
            int most = 0;
            for (int first = 0; first <= All; first++)
                for (int second = 0; second <= All; second++)
                    for (int third = 0; third <= All; third += 3)
                    {
                        var tablet = new Tablet();
                        Content good = tablet.Make(4), broken = tablet.Make(5);
                        tablet.StartThatWorks(good);
                        int starts = 0;
                        foreach (int moments in new[] { first, second, third, FakeDisk.NeverEnds, FakeDisk.NeverEnds, FakeDisk.NeverEnds })
                        {
                            tablet.Disk.EndAfter(moments, () =>
                            {
                                InstalledContent session = tablet.Start(broken);
                                if (session.Chosen == broken.Name) starts++;
                                else session.Works();
                            });
                        }
                        most = Math.Max(most, starts);
                        string what = "closed at the moments " + first + ", " + second + " and " + third;
                        Assert(starts <= 2, what + ": taken " + starts + " times");
                        AssertEqual(good.Name, tablet.StartWithoutInternet().Chosen, what);
                    }
            AssertEqual(2, most, "the content was tried at all");
        }

        // ---- the life of a tablet, as chance wants it ---------------------------------------------

        private const string
            AlwaysComplete = "There is always a content to take, and it is complete",
            NeverAgain = "Broken content is taken twice at most, once when the app can say it, more often only when the child goes home or it has worked before, and is never loaded again",
            Newest = "The newest content is taken by the start that finds it in time, otherwise by the next one",
            GoesBack = "The devices go back with the server",
            Files = "No file in use is deleted, and after the word nothing is left that nobody needs",
            Quiet = "A start without news writes nothing, and only an empty file until the word when it takes a downloaded content",
            NoCircle = "The third start at the latest takes something else than the content that does not work, the fifth when it has worked before, and twice as many when the child goes home each time",
            NotDamaged = "After a start without the word no content is taken with a damaged file",
            NeverEmpty = "An app without content inside always opens something, when the server answers or as long as its last content lies there";

        private static void Promises_InEveryLife()
        {
            const int Lives = 3000;
            var broken = new ConcurrentBag<int>();
            var seen = new ConcurrentDictionary<string, int>();
            int next = -1;
            void LiveUntilNoneIsLeft()
            {
                for (int seed = Interlocked.Increment(ref next); seed < Lives; seed = Interlocked.Increment(ref next))
                {
                    var life = new Life(seed, isTold: false);
                    try { life.Run(); }
                    catch (Exception) { broken.Add(seed); }
                    foreach (var what in life.Seen) seen.AddOrUpdate(what.Key, what.Value, (_, sum) => sum + what.Value);
                }
            }
            // Threads of their own: each life waits for work that a thread of the pool does, and a Parallel.For takes all of them.
            Thread[] threads = Enumerable.Range(0, Environment.ProcessorCount).Select(_ => new Thread(LiveUntilNoneIsLeft)).ToArray();
            foreach (Thread thread in threads) thread.Start();
            foreach (Thread thread in threads) thread.Join();

            if (!broken.IsEmpty)
            {
                var life = new Life(broken.Min(), isTold: true); // the same life once more, and it tells what happens
                try { life.Run(); }
                catch (Exception e)
                {
                    throw new Exception(broken.Count + " of " + Lives + " lives. " + e + "\nSeed " + broken.Min() + ":\n" + life.History);
                }
                throw new Exception(broken.Count + " of " + Lives + " lives, but seed " + broken.Min() + " is fine when it runs alone");
            }

            // A life in which nothing happens breaks no promise either.
            foreach (string what in Life.HasToBeSeen) AssertSeen(what, Lives / 30);
            foreach (string what in Life.HasToBeSeenNowAndThen) AssertSeen(what, Lives / 500);

            void AssertSeen(string what, int least) =>
                Assert(seen.TryGetValue(what, out int times) && times >= least, "this happens too seldom to be tested: " + what);
        }

        /// <summary>
        /// One tablet with its owner and its server. The owner publishes fine and broken contents and goes back, the line breaks,
        /// the disk runs full and damages files, a child closes the app or goes home and the system ends it there, an update comes
        /// from the store, and what has always worked does not work any more: chance decides all of it.
        /// Beside the rules an account is kept of what has really happened with each content. After every step the promises are
        /// checked against this account and not against the note.
        /// </summary>
        private sealed class Life
        {
            private enum Kind { Works, SaysNo, EndsTheApp, Hangs }

            private sealed class Published : Content
            {
                public readonly int Version; // of the app that it was made for, 0 when its name does not say it
                public readonly int Number;  // higher than that of everything before it
                public Kind Kind;

                public bool IsWanted;  // the server has named it, it was here, and the server has not gone back since
                public bool HasWorked; // so the note can have it as the good one
                public int Doubt;      // so much speaks against it for certain, after the starts that have not said that it works
                public int MostDoubt;  // and so much at most, because an end or a full disk can leave it uncertain
                public int DoubtBefore, MostDoubtBefore; // this start
                public bool IsBad;     // for certain
                public bool MayBeBad;  // an app without content inside has perhaps given it up for another one

                public Published(string name, IEnumerable<CatalogBundle> bundles, Kind kind, int version, int number) : base(name, bundles)
                {
                    Kind = kind;
                    Version = version;
                    Number = number;
                }

                public bool CanBeBad => IsBad || MayBeBad || MostDoubt >= Enough;

                public void Forget()
                {
                    IsWanted = HasWorked = IsBad = MayBeBad = false;
                    Doubt = MostDoubt = 0;
                }

                public override string ToString() => Name + " (" + Kind + ")";
            }

            public static readonly string[] HasToBeSeen =
            {
                "new content taken by the start that finds it", "new content taken by a later start", "broken content taken twice",
                "the app says no", "a damaged file", "a good content damaged", "gone back", "gone back by loading it", "gone back to the app",
                "never loaded again", "for another app", "not counted, so not taken", "ended in the middle of the note", "only an unfinished note",
                "a start without news", "cleaned up", "the last good one taken again", "taken back while it runs",
                "taken although its catalog says a wrong size", "a damaged file deleted before the download",
                "ended by the system in the background", "back from the background", "hanging content taken four times",
                "a good content does not work any more",
                "a damaged file of a good content ends the app", "a damaged file found after a start without the word",
                "a damaged file that cannot be deleted", "not ready, because a damaged file is in the way",
                "a start that writes only the empty file", "nothing inside, and nothing loaded yet", "nothing else is left, so taken again",
                "the first start of another version", "given up, and used all the same",
            };

            public static readonly string[] HasToBeSeenNowAndThen =
            {
                "a file has gone while the others were loaded", "a good content that ends the app taken four times",
                "a good content that hangs taken eight times", "the empty file is lost", "nothing else is left, so taken without a count",
                "nothing else is left any more, so loaded again",
            };

            private static readonly string[] Shared = { "forest", "lake", "river" };

            private const int Enough = 2 * AStart;

            public readonly Dictionary<string, int> Seen = new Dictionary<string, int>();
            private readonly StringBuilder _history = new StringBuilder();
            private readonly bool _isTold;
            private readonly bool _hasContentInside;
            private readonly Random _random;
            private readonly Tablet _tablet = new Tablet();
            private readonly FakeDisk _disk;

            // The owner and his server.
            private readonly List<Published> _published = new List<Published>(); // the contents of his apps too
            private int _version = 1;
            private Published _inTheApp; // without a name when there is nothing
            private Published _named;
            private Published _namedBefore;
            private int _quietStarts; // so long the owner does nothing, and no file is damaged

            // The account of what the tablet has to know.
            private Published _due;      // what the server has said last, as far as it could be followed
            private Published _lastGood; // the content of the app when there is no other one
            private bool _isCertain;     // the note was written each time, so the two above stand in it
            private bool _isSettled;     // what is due has worked, so the same word again is no news

            // This start. The names are empty when there is none.
            private string _heard;   // what the server has said last
            private string _loading;
            private bool _isKept;    // its catalog, since the server has named it
            private string _failed;  // what was in use until the app has said that it does not work
            private Published _inUse;
            private Published _givenUp; // still in use, because the app has nothing else inside
            private bool _hasBegun;
            private bool _waitsForTheWord; // the content in use has not shown yet that it works, and this start is counted
            private bool _wasSettled;      // before it began: without the word that is news for the next start
            private bool _hasNews;
            private readonly HashSet<string> _inTheWay = new HashSet<string>(); // damaged files that it wanted to delete and could not

            public Life(int seed, bool isTold)
            {
                _random = new Random(seed);
                _hasContentInside = seed % 4 > 0;
                _isTold = isTold;
                _disk = _tablet.Disk;
                _disk.CutAt = length => _random.Next(length + 1);
                _named = _namedBefore = Publish(Kind.Works, _version); // from before the app was built
                BuildApp();
            }

            public string History => _history.ToString();

            public void Run()
            {
                for (int i = 0; i < 30; i++)
                {
                    _quietStarts--;
                    if (Chance(3)) PublishOrGoBack();
                    if (Chance(20)) UpdateApp();
                    if (Chance(20)) UpdateSystem();
                    if (_quietStarts < 0 && Chance(3)) DamageFile();
                    if (Chance(5)) _disk.Stuck.Clear();
                    if (Chance(_disk.Has == FakeDisk.Trouble.None ? 10 : 2)) ChangeDisk();
                    Start();
                }
                EndWell();
            }

            private bool Chance(int oneOf) => _random.Next(oneOf) == 0;

            private void Tell(string what, object about)
            {
                if (_isTold) _history.Append(what).Append(' ').Append(about).Append('\n');
            }

            private void See(string what)
            {
                Seen.TryGetValue(what, out int times);
                Seen[what] = times + 1;
            }

            // ---- between two starts

            private void PublishOrGoBack()
            {
                if (_quietStarts > 0) return;
                Published before = _namedBefore;
                _namedBefore = _named;
                bool isNew = _published.Count < 20 && Chance(2); // the note does not remember more
                if (isNew)
                {
                    Kind kind = Chance(2) ? Kind.Works : (Kind)_random.Next(1, 4);
                    _named = Publish(kind, Chance(8) ? _version + 1 : Chance(8) ? 0 : _version);
                }
                else if (Chance(2)) _named = before;
                else
                {
                    bool isForAny = Chance(20);
                    List<Published> all = _published.FindAll(content => isForAny || content.Version == _version || content.Version == 0);
                    if (all.Count > 0) _named = all[_random.Next(all.Count)]; // none is for this version when the app itself has none
                }
                Tell(isNew ? "The owner publishes" : "The owner goes back to", _named);
            }

            private Published Publish(Kind kind, int version)
            {
                int number = _published.Count + 1;
                var bundles = new List<CatalogBundle> { Bundle("only" + number), Bundle("also" + number) };
                foreach (string shared in Shared)
                    if (Chance(2)) bundles.Add(Bundle(shared));
                foreach (CatalogBundle bundle in bundles)
                    if (Chance(15)) bundle.SizeBytes += Chance(2) ? 1 : -1; // a mistake in the catalog, the bundle is all right
                if (Chance(2)) bundles.Add(new CatalogBundle { Name = "size not known", Hash = HashOf("size not known") });

                string name = version > 0 ? CatalogNameVersion.Compose("camp", version + ".0", number, "prod") : "catalog_free" + number + ".lzma";
                var content = new Published(name, bundles, kind, version, number);
                _tablet.Add(content);
                _published.Add(content);
                return content;
            }

            private void UpdateApp()
            {
                if (!_hasContentInside || !Chance(3)) _version++; // otherwise only the content inside is another one
                BuildApp();
            }

            // The tablet gets another version of its system, and what has always worked there does not work with it.
            private void UpdateSystem()
            {
                if (_lastGood == _inTheApp) return;
                _lastGood.Kind = (Kind)_random.Next(1, 4);
                _quietStarts = 10; // or something else would nearly always end the row of its starts
                Tell("The system of the tablet is a new one, and different is now", _lastGood);
                See("a good content does not work any more");
            }

            private void BuildApp()
            {
                _inTheApp = _hasContentInside
                    ? Publish(Kind.Works, _version) : new Published("", Array.Empty<CatalogBundle>(), Kind.Works, _version, number: 0);
                _tablet.AppVersion = _version + ".0";
                _tablet.InTheApp = _inTheApp;
                Tell("The store brings the app with", _inTheApp);
                ForgetAll();
            }

            // The note is empty now.
            private void ForgetAll()
            {
                foreach (Published content in _published) content.Forget();
                _inTheApp.IsWanted = _inTheApp.HasWorked = true;
                _due = _lastGood = _inTheApp;
                _isCertain = _isSettled = true;
            }

            private void DamageFile()
            {
                if (_disk.Stored.Count == 0) return;
                string file = _disk.Stored.Keys.ElementAt(_random.Next(_disk.Stored.Count));
                string shared = HashOf(Shared[_random.Next(Shared.Length)]);
                if (Chance(2) && _disk.Stored.ContainsKey(shared)) file = shared; // more than one content can need it
                byte[] bytes = _disk.Stored[file];
                int damage = _random.Next(6); // most of the time the size stays, and that is hard to find out
                Tell(damage == 0 ? "The disk loses" : damage == 1 ? "The disk cuts" : "The disk changes", file);
                if (file.StartsWith(NoteFile.FileName, StringComparison.Ordinal))
                {
                    _disk.Stored.Remove(NoteFile.FileName);
                    _disk.Stored.Remove(UnfinishedFile.NameOf(NoteFile.FileName));
                    ForgetAll();
                }
                else _isSettled = false;
                if (file == NoteFile.MarkerName) // for a good content it is all that is known about the last start
                {
                    foreach (Published content in _published) content.Doubt = 0;
                    See("the empty file is lost");
                }

                if (damage == 0 || bytes.Length == 0) _disk.Stored.Remove(file);
                else if (damage == 1) _disk.Stored[file] = bytes.Take(bytes.Length / 2).ToArray();
                else _disk.Stored[file] = bytes.Select((value, at) => at == bytes.Length - 1 ? (byte)(value + 1) : value).ToArray();

                bool isBundle = file.All(Uri.IsHexDigit);
                if (isBundle && Chance(3)) _disk.Stuck.Add(file);
            }

            private void ChangeDisk()
            {
                bool isWell = _disk.Has == FakeDisk.Trouble.None;
                _disk.Has = isWell ? (FakeDisk.Trouble)_random.Next(1, 4) : FakeDisk.Trouble.None;
                Tell("The disk has", _disk.Has);
            }

            // ---- a start

            private void Start()
            {
                _disk.MomentsLeft = Chance(4) ? _random.Next(40) : FakeDisk.NeverEnds;
                _disk.Writes = _disk.Refused = _disk.MadeEmpty = 0;
                _hasBegun = _waitsForTheWord = false;
                _givenUp = _inTheApp;
                var note = new NoteFile(_disk);
                note.Read(_version + ".0", _inTheApp.Name);
                if (note.IsOfAnotherVersion) See("the first start of another version");
                _hasNews = !_isSettled || note.IsOfAnotherVersion;
                _heard = _loading = _failed = string.Empty;
                _inTheWay.Clear();
                foreach (Published content in _published)
                {
                    content.DoubtBefore = content.Doubt;
                    content.MostDoubtBefore = content.MostDoubt;
                }
                _disk.Deleting = file => CheckDeletedToLoad(file, "a damaged file found after a start without the word");
                try
                {
                    InstalledContent session = _tablet.Open();
                    GiveUp();
                    _disk.Deleting = file => CheckDeletedToLoad(file, "a damaged file deleted before the download");
                    Session(session);
                    Tell("  It is closed.", "");
                }
                catch (AppEnded)
                {
                    Tell("  The app ends.", "");
                    if (_disk.Stored.ContainsKey(UnfinishedFile.NameOf(NoteFile.FileName)))
                        See(_disk.Stored.ContainsKey(NoteFile.FileName) ? "ended in the middle of the note" : "only an unfinished note");
                }
                _disk.MomentsLeft = FakeDisk.NeverEnds;
                _disk.Deleting = _ => { };
                if (_hasNews) return;
                Assert(_disk.Writes == 0 && _disk.MadeEmpty <= 1, Quiet);
                See("a start without news");
                if (_disk.MadeEmpty == 1) See("a start that writes only the empty file");
            }

            private void GiveUp()
            {
                foreach (Published content in _published)
                {
                    content.IsBad |= content.Doubt >= Enough && IsAnotherLeft(content);
                    content.MayBeBad |= content.MostDoubt >= Enough && IsAnotherPerhapsLeft(content);
                }
            }

            // The app can take something else than this content, for certain. Only then a content can be bad.
            private bool IsAnotherLeft(Published content) =>
                _hasContentInside || (_isCertain && _lastGood != _inTheApp && _lastGood != content && IsComplete(_lastGood));

            private bool IsAnotherPerhapsLeft(Published content) => !_hasContentInside && (!_isCertain || IsAnotherLeft(content));

            // Somebody may use it just now, or need it at the next start. Not when it is damaged, then it is of no use to anybody.
            private void CheckDeletedToLoad(string file, string what)
            {
                if (file == NoteFile.MarkerName || UnfinishedFile.FinishedNameOf(file) != file) return;
                Assert(IsDamaged(file), Files + ", but " + file + " was, and it was all right");
                See(what);
                if (!_disk.Stuck.Contains(file)) return;
                _inTheWay.Add(file);
                See("a damaged file that cannot be deleted");
            }

            private void Session(InstalledContent session)
            {
                Tell("A start, chosen is", session.Chosen);
                CheckFirstChoice(session);

                // The loading page waits for the server, but not for ever. What comes later is for the next start.
                using IEnumerator<bool> update = Update(session).GetEnumerator();
                bool goesOn = !Chance(4);
                while (goesOn && !Chance(5)) goesOn = update.MoveNext();
                if (Chance(15)) GoHome(session);
                Begin(session);
                if (_disk.Has != FakeDisk.Trouble.None && Chance(3)) ChangeDisk();
                while (goesOn && Chance(2)) goesOn = update.MoveNext();
                OpenFirstScreen(session);
                while (goesOn && Chance(2)) goesOn = update.MoveNext();
                if (Chance(15)) GoHome(session);
                CleanUp(session);
                while (goesOn && !Chance(10)) goesOn = update.MoveNext();
            }

            // The app stands still in the background. The system ends it there, or the child comes back.
            private void GoHome(InstalledContent session)
            {
                Tell("  The child goes home.", "");
                CountAgain(session.GoesToBackground, partOf: 2);
                if (Chance(3))
                {
                    See("ended by the system in the background");
                    throw new AppEnded();
                }

                Tell("  The child comes back.", "");
                See("back from the background");
                CountAgain(session.ComesToFront, partOf: 1);
            }

            private void CountAgain(Action call, int partOf)
            {
                if (!_waitsForTheWord)
                {
                    call();
                    return;
                }

                _hasNews = true;
                int least = _inUse.DoubtBefore + LeastOfAStart(_inUse) / partOf, most = _inUse.MostDoubtBefore + MostOfAStart(_inUse) / partOf;
                // The app can end in here, so the old count holds or the new one. And when the note is refused, nothing is left of
                // a start that only the empty file has counted.
                bool canBeLost = _inUse.HasWorked && _disk.Has != FakeDisk.Trouble.None;
                _inUse.Doubt = canBeLost ? _inUse.DoubtBefore : Math.Min(_inUse.Doubt, least);
                _inUse.MostDoubt = Math.Max(_inUse.MostDoubt, most);
                int refused = _disk.Refused;
                call();
                if (_disk.Refused > refused) return;
                _inUse.Doubt = least;
                _inUse.MostDoubt = most;
            }

            // So much a start without the word speaks against a content. It is less when that one stands in the note as the good one.
            private int LeastOfAStart(Published content) =>
                content == _inTheApp ? 0 : content == _lastGood || (content.HasWorked && !_isCertain) ? AStartOfGood : AStart;

            private int MostOfAStart(Published content) =>
                content == _inTheApp ? 0 : content == _lastGood && _isCertain ? AStartOfGood : AStart;

            // What the start before has left, and what was damaged since.
            private void CheckFirstChoice(InstalledContent session)
            {
                CheckChoice(session);
                if (!_isCertain) return;

                Published chosen = Named(session.Chosen);
                if (_due.IsWanted && !_due.CanBeBad && IsComplete(_due))
                    Assert(chosen == _due, (_due == _inTheApp || _due == _lastGood ? GoesBack : Newest) + ", and that is " + _due);
                if (!_hasContentInside && chosen == _inTheApp)
                {
                    foreach (Published content in new[] { _due, _lastGood })
                        Assert(content == _inTheApp || !content.IsWanted || content.IsBad || content.MayBeBad || !IsComplete(content), NeverEmpty + ": " + content);
                    if (_due == _inTheApp) See("nothing inside, and nothing loaded yet");
                }
                if (!_due.IsBad || _lastGood.CanBeBad) return;
                Assert(chosen == (IsComplete(_lastGood) ? _lastGood : _inTheApp), "Then the last content that has worked is taken, " + _lastGood);
                if (chosen != _inTheApp) See("the last good one taken again");
            }

            private void CheckChoice(InstalledContent session)
            {
                Published chosen = Named(session.Chosen);
                CheckTaken(chosen);
                Assert(session.ChosenDownload == (chosen == _inTheApp ? null : chosen.Catalog), "Whoever takes it gets its catalog, " + chosen);
                Assert(!_isCertain || chosen.IsWanted, GoesBack + ", and " + chosen + " was taken back");
            }

            private void CheckTaken(Published content)
            {
                Assert(IsComplete(content), AlwaysComplete);
                Assert(!content.IsBad, content.DoubtBefore >= Enough ? NoCircle : NeverAgain);
                Assert(content.DoubtBefore == 0 || !content.Catalog.AllBundles.Any(IsDamaged), NotDamaged + ", and that was " + content);
            }

            // Each step can be the last one of this session.
            private IEnumerable<bool> Update(InstalledContent session)
            {
                do
                {
                    Published named = _named;
                    if (Ask(session))
                    {
                        yield return true;
                        bool goesOn = true;
                        for (int round = 1; goesOn && round <= 2; round++) // no more, or a file that is in the way would hold it for ever
                        {
                            // Each time: when the server has named something else in between, the clean-up can have taken it away.
                            if (!Keep(session, named)) yield break;
                            yield return true;
                            IReadOnlyList<CatalogBundle> missing = session.MissingBundles(named.Name, named.Catalog);
                            foreach (CatalogBundle bundle in missing)
                            {
                                // As BundleProvisioner does it: a file with the right name is not loaded again.
                                if (!_disk.Stored.ContainsKey(bundle.Hash) && !Load(bundle.Hash, BytesOf(bundle.Name))) yield break;
                                yield return true;
                                if (!Chance(8)) continue;
                                if (Chance(2)) PublishOrGoBack();
                                Ask(session); // once more, and the first download goes on
                            }
                            bool isKept = _isKept;
                            goesOn = !Ready(session, named) && (missing.Count > 0 || !isKept);
                        }
                    }
                    yield return true;
                    if (Chance(3)) PublishOrGoBack();
                }
                while (Chance(4));
            }

            /// <summary>Whether what the server names has to be loaded.</summary>
            private bool Ask(InstalledContent session)
            {
                bool isForAnotherApp = _named.Version > 0 && _named.Version != _version;
                // One that is older than the app stands for the one inside of it.
                Published named = _named.Version == _version && _named.Number < _inTheApp.Number ? _inTheApp : _named;
                bool isIgnored = named.IsBad && IsAnotherLeft(named);
                if (!isForAnotherApp && !isIgnored && (named != _due || named.CanBeBad)) HearNews();

                ContentVerdict verdict = default;
                IsWritten(() => verdict = session.Judge(_named.Name));
                Tell("  The server names", _named + ": " + verdict);
                if (isForAnotherApp)
                {
                    Assert(verdict == ContentVerdict.ForAnotherApp, "What is made for another app is refused");
                    See("for another app");
                    return false;
                }
                if (isIgnored || verdict == ContentVerdict.KnownAsBad)
                {
                    Assert(verdict == ContentVerdict.KnownAsBad, NeverAgain);
                    Assert(named.CanBeBad, Newest + ", and nothing was wrong with " + named);
                    Assert(!_isCertain || IsAnotherLeft(named), NeverEmpty);
                    See("never loaded again");
                    return false;
                }

                bool isHere = verdict != ContentVerdict.Load;
                if (isHere) Assert(IsComplete(named), AlwaysComplete);
                else
                    Assert(!_isCertain || named != _due || !named.IsWanted || named.IsBad || named.MayBeBad || !IsComplete(named),
                        "What is due and here is not loaded once more");
                if (named.IsBad) See("nothing else is left any more, so loaded again");
                if (!isHere && (named.IsBad || named.MayBeBad)) // it gets its starts again as soon as it is ready
                {
                    named.IsBad = false;
                    named.MayBeBad = true;
                    named.Doubt = named.DoubtBefore = 0;
                }

                foreach (Published other in _published) other.IsWanted &= !IsTakenBack(other, named);
                // It was here and has lost a file, and something else is due since. Which of the two stands behind the other in the
                // note is more than this account knows.
                if (!isHere && named.IsWanted && named != _due) _isCertain = false;
                if (_hasBegun && !_inUse.IsWanted) See("taken back while it runs");
                // The empty file speaks against the good content, and when the owner goes back to the app there is none any more.
                if (_hasBegun && named == _inTheApp && _inUse.HasWorked) _inUse.Doubt = Math.Min(_inUse.Doubt, _inUse.DoubtBefore);
                _heard = named.Name;
                _isKept &= _loading == named.Name;
                _loading = isHere ? string.Empty : named.Name;
                if (_loading == _failed) _failed = string.Empty; // it gets another chance
                if (isHere)
                {
                    if (named.Number < _due.Number) See(named == _inTheApp ? "gone back to the app" : "gone back");
                    named.IsWanted = true;
                    _due = named;
                    if (named == _inTheApp) _lastGood = named;
                    if (!_hasBegun) Assert(session.Chosen == named.Name, GoesBack);
                }
                if (!_hasBegun) CheckChoice(session);
                return !isHere;
            }

            // The owner has gone back from this one, when he names the other one now.
            private bool IsTakenBack(Published content, Published named)
            {
                if (content == named || content == _inTheApp) return false;
                if (named == _inTheApp || named == _lastGood) return true;
                if (content == _lastGood) return false; // the way out until the named one works
                return content.Version > 0 && named.Version > 0 && content.Number > named.Number;
            }

            private bool Load(string file, byte[] bytes)
            {
                bool isCut = Chance(25);
                if (isCut) _disk.Stored[UnfinishedFile.NameOf(file)] = bytes.Take(_random.Next(bytes.Length)).ToArray();
                bool isLoaded = !isCut && _disk.TryWriteUnfinished(file, bytes) && _disk.TryFinish(file);
                Tell(isLoaded ? "  Loaded is" : isCut ? "  The line breaks at" : "  There is no room for", file);
                return isLoaded;
            }

            // It comes into the memory first, so nothing is left of it when the line breaks.
            private bool Keep(InstalledContent session, Published named)
            {
                bool isCut = Chance(25), isWanted = _loading == named.Name;
                int refused = _disk.Refused;
                bool isKept = !isCut && session.Keep(named.Name, named.File);
                Tell(isKept ? "  Loaded is the catalog" : isCut ? "  The line breaks at the catalog" : "  Not kept is the catalog", named);
                if (isCut || (!isKept && named.CanBeBad)) return false;
                AssertEqual(isWanted && _disk.Refused == refused, isKept, "Only what is wanted is kept, and when there is room " + named);
                Assert(!isKept || IsCatalogHere(named), AlwaysComplete);
                _isKept |= isKept;
                return isKept;
            }

            private void HearNews()
            {
                _hasNews = true;
                _isSettled = _wasSettled = false;
            }

            private bool Ready(InstalledContent session, Published loaded)
            {
                // The server can name something else by now, also this one again, or it has failed.
                bool isWanted = _loading == loaded.Name && _isKept && !loaded.IsBad;
                bool isComplete = IsComplete(loaded), isReady = false;
                IsWritten(() => isReady = session.Ready(loaded.Name));
                Tell(isReady ? "  Ready is" : "  Not ready is", loaded);
                Assert(isReady == (isWanted && isComplete) || (!isReady && loaded.CanBeBad), "It says whether all is here, " + loaded);
                if (isWanted && !isComplete)
                    See(loaded.BundleFiles.Any(_inTheWay.Contains) ? "not ready, because a damaged file is in the way" : "a file has gone while the others were loaded");
                if (!isReady) return false;

                if (loaded.Number < _due.Number) See("gone back by loading it");
                _loading = string.Empty;
                loaded.IsWanted = true;
                loaded.MayBeBad = false;
                if (_isCertain) loaded.HasWorked &= loaded == _lastGood; // what was forgotten in the meantime is on trial again
                _due = loaded;
                if (_hasBegun) return true;
                Assert(session.Chosen == loaded.Name, Newest);
                CheckChoice(session);
                return true;
            }

            /// <summary>Whether the next start will know about it, for certain.</summary>
            private bool IsWritten(Action call)
            {
                bool wasCertain = _isCertain;
                int refused = _disk.Refused;
                _isCertain = false; // when the app ends in the middle, nobody knows
                call();
                bool isWritten = _disk.Refused == refused;
                _isCertain = wasCertain && isWritten;
                return isWritten;
            }

            private void Begin(InstalledContent session)
            {
                Published chosen = Named(session.Chosen);
                // The app can end in here. When the note is refused, it is another one that begins, and that one has worked.
                bool isRefused = _disk.Has != FakeDisk.Trouble.None;
                List<Published> counted = _published.FindAll(content => content == chosen || (isRefused && content.HasWorked));
                foreach (Published content in counted) content.MostDoubt += MostOfAStart(content);
                _wasSettled = _isSettled;
                _isSettled &= chosen == _inTheApp;
                int refused = _disk.Refused;
                _inUse = Named(session.Begin());
                _hasBegun = true;
                _waitsForTheWord = _inUse != _inTheApp;
                Tell("  It begins with", _inUse);
                foreach (Published content in counted)
                {
                    // Only a note that has not got its name can still say that this one was taken.
                    bool wasTried = content == chosen || _inUse == _inTheApp;
                    if (content != _inUse && !(wasTried && _disk.Has != FakeDisk.Trouble.NoRoom)) content.MostDoubt = content.MostDoubtBefore;
                }

                CheckTaken(_inUse);
                Assert(_inUse != _inTheApp || _disk.MadeEmpty == 0, Quiet);
                if (_inUse != _inTheApp && _inUse.Catalog.AllBundles.Any(bundle => bundle.SizeBytes > 0 && bundle.SizeBytes != bundle.Name.Length))
                    See("taken although its catalog says a wrong size");
                if (_disk.Refused == 0) Assert(_inUse == chosen, Newest);
                else if (_inUse != chosen) See("not counted, so not taken");
                Assert(_hasContentInside || _inUse != _inTheApp || chosen == _inTheApp, NeverEmpty);
                bool isRefusedNow = _disk.Refused > refused && !_hasContentInside;
                if (isRefusedNow && _inUse == chosen && chosen != _inTheApp) See("nothing else is left, so taken without a count");
                if (_disk.Refused == 0 && _inUse == _due) // now it has the place of an older one on trial, and that one is forgotten
                    foreach (Published other in _published) other.IsWanted &= other == _inUse || other == _lastGood || other == _inTheApp;

                int count = LeastOfAStart(_inUse);
                // A good one that nobody doubts has only the empty file, and without room there is none.
                bool isNotCounted = isRefusedNow || (count == AStartOfGood && _disk.Has == FakeDisk.Trouble.NoRoom);
                if (!isNotCounted) _inUse.Doubt += count;
                if (_inUse.DoubtBefore >= Enough) See("nothing else is left, so taken again");

                // So many starts are behind it when all of them have ended in the same way.
                bool hangs = _inUse.Kind == Kind.Hangs;
                int before = count == 0 ? 0 : _inUse.DoubtBefore / (hangs ? count / 2 : count);
                if (count == AStart && _inUse.DoubtBefore == 0)
                    See(_heard == _inUse.Name ? "new content taken by the start that finds it" : "new content taken by a later start");
                if (count == AStart && before == 1 && _inUse.Kind != Kind.Works && !hangs) See("broken content taken twice");
                if (count == AStart && before == 3 && hangs) See("hanging content taken four times");
                if (count == AStartOfGood && before == 3 && _inUse.Kind == Kind.EndsTheApp) See("a good content that ends the app taken four times");
                if (count == AStartOfGood && before == 7 && hangs) See("a good content that hangs taken eight times");
            }

            private void OpenFirstScreen(InstalledContent session)
            {
                if (Chance(12)) throw new AppEnded(); // it crashes, or the battery is empty
                if (Chance(8)) GoHome(session);

                CatalogBundle[] damaged = _inUse.Catalog.AllBundles.Where(IsDamaged).ToArray();
                bool endsTheApp = damaged.Length > 0 ? Chance(3) : _inUse.Kind == Kind.EndsTheApp;
                if (endsTheApp && damaged.Length > 0 && _inUse.HasWorked) See("a damaged file of a good content ends the app");
                if (endsTheApp) throw new AppEnded();
                while (damaged.Length == 0 && _inUse.Kind == Kind.Hangs) GoHome(session); // until the system ends the app

                foreach (CatalogBundle bundle in damaged)
                    if (!Chance(5) && !_disk.Stuck.Contains(bundle.Hash)) _disk.Stored.Remove(bundle.Hash); // it cannot always be deleted
                bool saysNo = _inUse.Kind == Kind.SaysNo || (_inUse != _inTheApp && Chance(40));
                if (damaged.Length > 0 || saysNo) Fail(session, damaged.Length > 0);
                Work(session);
            }

            private void Fail(InstalledContent session, bool isDamaged)
            {
                Tell(isDamaged ? "  A file is damaged of" : "  It does not work:", _inUse);
                See(!isDamaged ? "the app says no" : _inUse.HasWorked ? "a good content damaged" : "a damaged file");
                int least = _inUse.DoubtBefore + LeastOfAStart(_inUse), most = _inUse.MostDoubtBefore + MostOfAStart(_inUse);
                bool isAnotherLeft = IsAnotherLeft(_inUse);
                _inUse.MayBeBad |= IsAnotherPerhapsLeft(_inUse) && (!isDamaged || most >= Enough);
                _inUse.MostDoubt = Enough;
                HearNews();
                if (IsWritten(() => Assert(session.Fails(isDamaged), "something has changed")))
                {
                    _inUse.Doubt = least;
                    _inUse.MostDoubt = most;
                    _inUse.IsBad = isAnotherLeft && (!isDamaged || least >= Enough);
                }
                _failed = _inUse.Name;
                if (!_hasContentInside) _givenUp = _inUse;
                _inUse = _inTheApp;
                _waitsForTheWord = false;
                Assert(session.IsContentOfTheApp, "The session goes on with the content of the app");
            }

            private void Work(InstalledContent session)
            {
                Tell("  It works:", _inUse);
                _inUse.Doubt = 0;
                _inUse.HasWorked = true;
                _waitsForTheWord = false;
                IsWritten(session.Works);
                Assert(_inUse == _inTheApp || !_disk.Stored.ContainsKey(NoteFile.MarkerName), Quiet);
                if (_disk.Refused > 0)
                {
                    _isCertain &= _hasContentInside; // without it, one on trial may have begun with a note that was refused
                    GiveUp();
                    return;
                }

                _inUse.MostDoubt = 0;
                _isSettled |= _wasSettled;
                if (_inUse != _inTheApp && _inUse.IsWanted) _lastGood = _inUse;
                GiveUp();
                if (_heard.Length == 0 || _heard != _inUse.Name || !_inUse.IsWanted) return;

                // The server names it, and it works: now the note holds nothing else, whatever has happened before.
                foreach (Published other in _published)
                    other.IsWanted = other.HasWorked = other == _inUse || other == _inTheApp;
                _due = _lastGood = _inUse;
                _isCertain = _isSettled = true;
                GiveUp();
            }

            private void CleanUp(InstalledContent session)
            {
                var before = new HashSet<string>(_disk.Stored.Keys);
                var inUse = new HashSet<string>(FilesOf(_inUse).Concat(FilesOf(_givenUp))) { NoteFile.FileName };
                if (_givenUp != _inTheApp) See("given up, and used all the same");
                Action<string> checkOtherwise = _disk.Deleting;
                _disk.Deleting = file => Assert(!inUse.Contains(file), Files + ": " + file);
                int refused = _disk.Refused;
                session.Sweep();
                _disk.Deleting = checkOtherwise;
                Tell("  It is cleaned up.", "");
                if (_disk.Refused == refused) Assert(!_disk.Stored.ContainsKey(NoteFile.MarkerName), Files + ": the empty file");
                if (_disk.Refused > 0) return; // the note on the disk is not the one of this session, and the files of both stay

                ContentNote note = _tablet.Note;
                Published[] noted = new[] { note.Good.Catalog, note.Trial.Catalog, note.Next.Catalog }
                    .Where(name => !string.IsNullOrEmpty(name)).Select(Named).Append(_inUse).Append(_givenUp).ToArray();
                bool areBundlesKnown = noted.All(content => content == _inTheApp || IsCatalogHere(content));
                if (_loading == _failed && note.IsBad(_loading)) _loading = string.Empty; // taken back and named again before it has failed
                var needed = new HashSet<string>(noted.SelectMany(FilesOf)) { NoteFile.FileName, _loading };
                if (_loading.Length > 0 && IsCatalogHere(Named(_loading))) needed.UnionWith(FilesOf(Named(_loading)));
                before.Remove(NoteFile.MarkerName);
                before.Remove(UnfinishedFile.NameOf(NoteFile.FileName)); // it has a test of its own
                foreach (string file in before)
                {
                    string name = file.EndsWith(".part", StringComparison.Ordinal) ? file.Substring(0, file.Length - 5) : file;
                    bool isLeftover = name != file && name != _loading && before.Contains(name);
                    bool isBundle = name != NoteFile.FileName && !name.StartsWith("catalog", StringComparison.Ordinal);
                    bool stays = _disk.Stuck.Contains(file) || isBundle && !areBundlesKnown || needed.Contains(name) && !isLeftover;
                    AssertEqual(stays, _disk.Stored.ContainsKey(file), Files + ": " + file);
                }
                See("cleaned up");
            }

            // Whatever has happened, a tablet that is well again gets the next content.
            private void EndWell()
            {
                _disk.Has = FakeDisk.Trouble.None;
                _disk.Stuck.Clear();
                bool isForThisApp = _named.Version == _version || _named.Version == 0;
                if (isForThisApp) Assert(_tablet.Start(_named).Chosen != null, NeverEmpty);
                _named = Publish(Kind.Works, _version);
                Tell("Everything is well again, and the owner publishes", _named);
                InstalledContent session = _tablet.Start(_named);
                AssertEqual(_named.Name, session.Chosen, Newest);
                session.Works();
                session.Sweep();
                AssertFiles(_tablet, FilesOf(_named).Append(NoteFile.FileName), Files);
                _disk.Writes = 0;
                _tablet.StartThatWorks(_named);
                AssertEqual(0, _disk.Writes, Quiet);
                AssertFiles(_tablet, FilesOf(_named).Append(NoteFile.FileName), Files);
            }

            // ---- what the files are really like

            private Published Named(string name) =>
                string.IsNullOrEmpty(name) ? _inTheApp : _published.Find(content => content.Name == name);

            private bool IsInTheApp(CatalogBundle bundle) => _inTheApp.BundleFiles.Contains(bundle.Hash);

            // Of this content among the downloads.
            private IEnumerable<string> FilesOf(Published content) =>
                content == _inTheApp
                    ? Enumerable.Empty<string>()
                    : content.Catalog.AllBundles.Where(bundle => !IsInTheApp(bundle)).Select(bundle => bundle.Hash).Append(content.Name);

            private bool IsCatalogHere(Published content) =>
                _disk.Stored.TryGetValue(content.Name, out byte[] file) && file.SequenceEqual(content.File);

            private bool IsComplete(Published content) =>
                content == _inTheApp || (IsCatalogHere(content) && content.Catalog.AllBundles.All(bundle =>
                    IsInTheApp(bundle) ||
                    (_disk.Stored.TryGetValue(bundle.Hash, out byte[] bytes) &&
                     ((bundle.SizeBytes == 0 || bytes.Length == bundle.SizeBytes) && !_inTheWay.Contains(bundle.Hash) || !IsDamaged(bundle.Hash)))));

            // Of the content in use: this one does not come out of the app and has other bytes than its name says.
            private bool IsDamaged(CatalogBundle bundle) =>
                !IsInTheApp(bundle) && _disk.Stored.ContainsKey(bundle.Hash) && IsDamaged(bundle.Hash);

            private bool IsDamaged(string bundleFile) =>
                _disk.Stored.TryGetValue(bundleFile, out byte[] bytes) && Hasher.Compute(bytes) != bundleFile;
        }

        // ---- real files --------------------------------------------------------------------------

        /// <summary>A server that has its files in memory.</summary>
        private sealed class Server : IDownloadTransport
        {
            public readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            public readonly List<string> Asked = new List<string>();

            public Task<byte[]> DownloadBytesAsync(string url, CancellationToken cancellationToken = default)
            {
                string file = url.Substring(url.LastIndexOf('/') + 1);
                Asked.Add(file);
                return Task.FromResult(Files[file]);
            }

            public async Task DownloadToFileAsync(string url, string destinationPath, CancellationToken cancellationToken = default) =>
                File.WriteAllBytes(destinationPath, await DownloadBytesAsync(url, cancellationToken));
        }

        /// <summary>Remembers on which threads it was asked.</summary>
        private sealed class WatchedHasher : IContentHasher
        {
            public readonly HashSet<int> Threads = new HashSet<int>();
            public readonly HashSet<int> ThreadsOfFiles = new HashSet<int>(); // those are bundles
            private readonly IContentHasher _inner = new Sha256ContentHasher();

            public string Compute(byte[] data) => Watched().Compute(data);
            public string ComputeFile(string path)
            {
                lock (Threads) ThreadsOfFiles.Add(Thread.CurrentThread.ManagedThreadId);
                return Watched().ComputeFile(path);
            }

            public bool Verify(byte[] data, string expectedHash) => Watched().Verify(data, expectedHash);

            private IContentHasher Watched()
            {
                lock (Threads) Threads.Add(Thread.CurrentThread.ManagedThreadId);
                return _inner;
            }
        }

        /// <summary>An app with real catalogs and real files. It does in a start what an app has to do.</summary>
        private sealed class RealApp
        {
            public readonly BundlePlaces Places;
            public readonly Server Server = new Server();
            public readonly string InTheApp;
            public int SizeIsWrongBy; // in the catalogs that are published now
            public readonly WatchedHasher Hasher = new WatchedHasher();

            public RealApp(string temp)
            {
                InTheApp = Publish(1, "forest");
                Catalog catalog = Decode(Server.Files[InTheApp]);
                foreach (CatalogBundle bundle in catalog.AllBundles) bundle.Local = true;
                string downloads = Path.Combine(temp, "installed_" + Guid.NewGuid().ToString("N")); // it is not there yet
                Places = new BundlePlaces(catalog, "inside of the app", downloads);
            }

            public string Folder => Places.DownloadsFolder;

            /// <summary>Returns the name of the catalog. The bundle "packed" is downloaded as an archive.</summary>
            public string Publish(int build, params string[] bundleNames)
            {
                var bundles = new List<CatalogBundle>();
                foreach (string name in bundleNames)
                {
                    byte[] raw = RawOf(name);
                    bool isPacked = name == "packed";
                    byte[] stored = isPacked ? CompressionCodecs.Default.Compress(raw) : raw;
                    Server.Files[Hasher.Compute(stored)] = stored;
                    bundles.Add(new CatalogBundle
                    {
                        Name = name, Hash = Hasher.Compute(stored), UncompressedHash = Hasher.Compute(raw),
                        SizeBytes = stored.Length + SizeIsWrongBy,
                        Compression = isPacked ? BundleCompression.Lzma : BundleCompression.None,
                    });
                }
                byte[] file = CompressionCodecs.Default.Compress(CatalogBinary.Write(new Catalog(bundles, Array.Empty<CatalogAsset>())));
                string catalog = CatalogNameVersion.Compose("camp", "1.0", build, "prod", Hasher.Compute(file));
                Server.Files[catalog] = file;
                return catalog;
            }

            public Task<InstalledContent> OpenAsync(CancellationToken stop = default) =>
                InstalledContent.OpenAsync(Places, "1.0", InTheApp, Decode, Hasher, stop);

            public InstalledContent Open() => OpenAsync().Result;

            private static Catalog Decode(byte[] bytes) => CatalogCodec.Decode(bytes, _ => throw new FormatException("no JSON here"));

            public void Load(InstalledContent session, string catalog)
            {
                byte[] file = Wait(Server.DownloadBytesAsync(catalog));
                Assert(session.Keep(catalog, file), "it lies among the downloads");
                var provisioner = new BundleProvisioner(Server, Places, "https://cdn/", hasher: Hasher);
                foreach (CatalogBundle bundle in session.MissingBundles(catalog, Decode(file))) Wait(provisioner.EnsureBundleAsync(bundle));
                Assert(session.Ready(catalog), "all of it is here");
            }

            public InstalledContent Start(string named)
            {
                InstalledContent session = Open();
                if (session.Judge(named) == ContentVerdict.Load) Load(session, named);
                session.Begin();
                return session;
            }

            public string PathOf(string file) => Path.Combine(Folder, file);
            public string FileOf(string bundle) => Hasher.Compute(RawOf(bundle));
            private static byte[] RawOf(string bundle) => Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(bundle + " ", 50)));
            public string NotePath => PathOf(NoteFile.FileName);
            public string MarkerPath => PathOf(NoteFile.MarkerName);
            public string UnfinishedNotePath => UnfinishedFile.NameOf(NotePath);
        }

        private static void RealFiles_NewContent(string temp)
        {
            var told = HearFileTrouble();
            var app = new RealApp(temp);
            InstalledContent session = app.Start(app.InTheApp);
            session.Works();
            session.Sweep();
            Assert(!Directory.Exists(app.Folder), "nothing to load, nothing to write, not even a folder");

            string second = app.Publish(2, "forest", "lake", "packed"), third = app.Publish(3, "forest", "packed", "sea");
            session = app.Start(second);
            AssertEqual(second, session.Chosen, "taken in the same start");
            AssertEqual(3, app.Server.Asked.Count, "its catalog, the lake and the packed one, but not the forest");
            Assert(File.ReadAllText(app.NotePath).Contains("doubt=4 " + second), "this start is counted");
            session.Works();
            session.Sweep();
            AssertFolder(app, "the first download", NoteFile.FileName, second, app.FileOf("lake"), app.FileOf("packed"));

            app.Server.Asked.Clear();
            session = app.Start(third);
            AssertEqual(third, session.Chosen, "the next one");
            AssertEqual(2, app.Server.Asked.Count, "its catalog and the sea, the packed one is here");
            File.WriteAllText(app.PathOf("notes of somebody else.txt"), "stays");
            session.Works();
            session.Sweep();
            AssertFolder(app, "the lake has gone with its content", NoteFile.FileName, third, app.FileOf("packed"), app.FileOf("sea"), "notes of somebody else.txt");

            // What a disk can do to it.
            string sea = app.PathOf(app.FileOf("sea"));
            byte[] whole = File.ReadAllBytes(sea);
            foreach (string damage in new[] { "gone", "cut off", "longer" })
            {
                if (damage == "gone") File.Delete(sea);
                else File.WriteAllBytes(sea, damage == "longer" ? whole.Concat(whole).ToArray() : whole.Take(3).ToArray());
                Assert(app.Open().IsContentOfTheApp, "the sea is " + damage);
                AssertEqual(third, app.Start(third).Chosen, "it is loaded again, " + damage);
                AssertEqual(whole.Length, (int)new FileInfo(sea).Length, "and whole again, " + damage);
                app.Start(third).Works();
            }

            // Another byte, and the size is right. Nobody sees that until the app ends with it.
            byte[] changed = (byte[])whole.Clone();
            changed[changed.Length / 2] ^= 1;
            File.WriteAllBytes(sea, changed);
            AssertEqual(third, app.Start(third).Chosen, "it looks whole");
            Assert(File.Exists(app.MarkerPath), "the app has ended before its first screen");
            app.Server.Asked.Clear();
            session = app.Start(third);
            AssertEqual(third, session.Chosen, "the sea has come again");
            AssertEqual(third + " " + app.FileOf("sea"), string.Join(" ", app.Server.Asked), "and nothing else, the packed one is all right");
            Assert(File.ReadAllBytes(sea).SequenceEqual(whole) && !File.Exists(app.MarkerPath), "now it has the right bytes");
            session.Works();

            byte[] catalog = File.ReadAllBytes(app.PathOf(third));
            catalog[catalog.Length / 2] ^= 1;
            File.WriteAllBytes(app.PathOf(third), catalog);
            Assert(app.Open().IsContentOfTheApp, "another byte in the catalog");
            AssertEqual(third, app.Start(third).Chosen, "it is loaded again");

            app.SizeIsWrongBy = 1;
            string fourth = app.Publish(4, "forest", "sea");
            app.Server.Asked.Clear();
            AssertEqual(fourth, app.Start(fourth).Chosen, "its catalog says a wrong size for the sea");
            AssertEqual(1, app.Server.Asked.Count, "but the sea is here, so only the catalog was loaded");
            AssertEqual("", string.Join("\n", told), "the disk has refused nothing");
        }

        private static void AssertFolder(RealApp app, string what, params string[] expected) =>
            AssertNames(expected, Directory.GetFiles(app.Folder).Select(Path.GetFileName), what);

        private static void RealFiles_NoteAfterAnEnd(string temp)
        {
            var app = new RealApp(temp);
            string first = app.Publish(2, "lake"), second = app.Publish(3, "sea"), third = app.Publish(4, "river");
            app.Start(first).Fails(fileWasDamaged: false);
            byte[] older = File.ReadAllBytes(app.NotePath);
            app.Start(second).Fails(fileWasDamaged: false);
            byte[] newer = File.ReadAllBytes(app.NotePath);
            byte[] cut = newer.Take(newer.Length / 2).ToArray();

            AssertKnows(older, null, true, false, "it had not begun to write");
            AssertKnows(older, cut, true, false, "in the middle of the writing");
            AssertKnows(older, newer, true, false, "before the old one was deleted");
            AssertKnows(null, newer, true, true, "after that, and before the new one had its name");
            AssertKnows(newer, null, true, true, "at the end");
            AssertKnows(newer, new byte[0], true, true, "at the beginning of the next writing");
            AssertKnows(null, cut, false, false, "in the middle of the very first one");
            AssertKnows(cut, null, false, false, "a damaged one");
            AssertKnows(cut, newer, true, true, "a damaged one, and the new one does not have its name yet");
            AssertKnows(null, null, false, false, "none");

            void AssertKnows(byte[] note, byte[] unfinished, bool knowsFirst, bool knowsSecond, string what)
            {
                Lay(app.NotePath, note);
                Lay(app.UnfinishedNotePath, unfinished);
                // Two starts on trial write the note several times, and must not lose what it had known.
                for (int start = 0; start < 2; start++)
                {
                    InstalledContent session = app.Open();
                    AssertEqual(knowsFirst, session.Judge(first) == ContentVerdict.KnownAsBad, what + ", start " + start);
                    AssertEqual(knowsSecond, session.Judge(second) == ContentVerdict.KnownAsBad, what + ", start " + start);
                    AssertEqual(third, app.Start(third).Chosen, what + ", start " + start);
                    Assert(!File.Exists(app.UnfinishedNotePath), what + ": the note has its name now");
                }
            }

            void Lay(string path, byte[] bytes)
            {
                File.Delete(path);
                if (bytes != null) File.WriteAllBytes(path, bytes);
            }
        }

        private static void RealFiles_NotWritable(string temp)
        {
            var app = new RealApp(temp);
            string first = app.Publish(2, "lake"), second = app.Publish(3, "sea");
            InstalledContent session = app.Start(first);
            session.Works();
            session.Sweep();
            session.Judge(second);
            app.Load(session, second); // for the next start

            using (new ReadOnlyFolder(app.Folder))
            {
                session = app.Open();
                AssertEqual(second, session.Chosen, "it is here");
                AssertEqual(first, session.Begin(), "but nobody would count");
                session.Works();
                session.Sweep();
                Assert(File.Exists(app.PathOf(second)) && File.Exists(app.PathOf(app.FileOf("sea"))), "nothing is lost");
                session = app.Open();
                session.Judge(app.InTheApp);
                Assert(session.Begin() == app.InTheApp, "the server is followed all the same");
                session.Works();
                session.Sweep();
                Assert(File.Exists(app.PathOf(first)), "a file that cannot be deleted is no error");
            }

            AssertEqual(second, app.Start(second).Chosen, "as soon as it can be written");
        }

        private static void RealFiles_StuckFile(string temp)
        {
            var app = new RealApp(temp);
            string content = app.Publish(2, "lake", "packed");
            foreach (string bundle in new[] { "lake", "packed" }) // nobody knows how large the packed one is when it lies here
            {
                app.Start(content).Works();
                app.Start(content); // the app ends
                string file = app.PathOf(app.FileOf(bundle));
                byte[] bytes = File.ReadAllBytes(file);
                bytes[0] ^= 1;
                File.WriteAllBytes(file, bytes);
                var told = HearFileTrouble();
                using (new ReadOnlyFolder(app.Folder))
                    for (int start = 1; start <= 9; start++)
                        AssertEqual(app.InTheApp, app.Open().Begin(), bundle + " is damaged and stays, start " + start);
                AssertEqual(1, told.Count(text => text.StartsWith("'" + file + "' cannot be deleted: ", StringComparison.Ordinal)), "told once");
                Assert(File.Exists(file), bundle + " could not be deleted");
                AssertEqual(content, app.Start(content).Chosen, "now it can, and " + bundle + " has come again");
            }
        }

        private static void RealFiles_WhatIsRefused(string temp)
        {
            string folder = Path.Combine(temp, Guid.NewGuid().ToString("N"));
            var disk = new DownloadsFolder(folder);
            var hasher = new Sha256ContentHasher();
            var told = HearFileTrouble();
            disk.Delete("no folder yet");
            Assert(!disk.TryRead("no folder yet", out _) && !disk.TryHash("no folder yet", hasher, out _) && disk.Files().Count == 0, "nothing is there");
            AssertEqual(0, told.Count, "and that is no trouble");

            Assert(disk.TryWriteUnfinished("unfinished", new byte[1]), "it can still be written");
            foreach (string file in new[] { "leftover", "read", "hashed" }) File.WriteAllText(Path.Combine(folder, file), "x");
            using (new ReadOnlyFolder(folder))
            using (Lock("read"))
            using (Lock("hashed"))
                for (int time = 1; time <= 2; time++)
                {
                    disk.Delete("leftover");
                    disk.MakeEmpty("marker");
                    Assert(!disk.TryWriteUnfinished("note", new byte[1]) && !disk.TryFinish("unfinished"), "the folder must not be written");
                    Assert(!disk.TryRead("read", out _) && !disk.TryHash("hashed", hasher, out _), "somebody else has these files");
                }

            AssertNames(
                new[] { "'leftover' cannot be deleted", "'marker' cannot be written", "'note' cannot be written", "'unfinished' cannot be written", "'read' cannot be read", "'hashed' cannot be read" },
                told.Select(text => text.Replace(folder + Path.DirectorySeparatorChar, "")).Select(text => text.Substring(0, text.IndexOf(": ", StringComparison.Ordinal))),
                "each file once");

            FileStream Lock(string file) => new FileStream(Path.Combine(folder, file), FileMode.Open, FileAccess.Read, FileShare.None);
        }
    }
}
