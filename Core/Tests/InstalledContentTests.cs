using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PFound.Compression;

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
            Program.Run("InstalledContent: a start that ends in the background counts half", Background_CountsHalf);
            Program.Run("InstalledContent: the background says nothing about what is not on trial", Background_NothingToCount);
            Program.Run("InstalledContent: the app ends while it notes the background, or the disk is full", Background_NotWritten);
            Program.Run("InstalledContent: every answer to a name of the server", Judge_EveryAnswer);
            Program.Run("InstalledContent: a name is compared with the version of the app, however that is written", Judge_Versions);
            Program.Run("InstalledContent: only what the clean-up knows as a catalog is ever loaded", Judge_OddNames);
            Program.Run("InstalledContent: the server goes back, to each place in the line and to what is not known", Judge_GoesBack);
            Program.Run("InstalledContent: what the server takes back while it runs does not become good", Judge_WhileItRuns);
            Program.Run("InstalledContent: the chosen content can have lost a file when the server names it", Judge_LostAFile);
            Program.Run("InstalledContent: what is ready is taken at once, after the beginning at the next start", Ready_NowOrNext);
            Program.Run("InstalledContent: what is ready too late, or was not asked for, is not taken", Ready_NotAskedFor);
            Program.Run("InstalledContent: what is not complete is not ready, and says so", Ready_NotComplete);
            Program.Run("InstalledContent: what works is good and is not counted any more", Works_IsGood);
            Program.Run("InstalledContent: what does not work is bad, and the content of the app goes on", Fails_IsBad);
            Program.Run("InstalledContent: a damaged file allows one more start, for a good content too", Fails_DamagedFile);
            Program.Run("InstalledContent: the clean-up keeps what is needed and what is not ours", Sweep_KeepsWhatIsNeeded);
            Program.Run("InstalledContent: the clean-up keeps an unfinished note that is the only one", Sweep_OnlyUnfinishedNote);
            Program.Run("InstalledContent: the clean-up deletes no bundle when it cannot know who needs it", Sweep_CatalogNotReadable);
            Program.Run("InstalledContent: the clean-up keeps what the note on a full disk still names, and makes room", Sweep_FullDisk);
            Program.Run("InstalledContent: bundles are only loaded for a catalog that is wanted and lies in its place", MissingBundles_CatalogFirst);
            Program.Run("InstalledContent: a bundle with a wrong size is loaded again", MissingBundles_WrongSize);
            Program.Run("InstalledContent: a wrong size in a catalog takes no file away from another content", MissingBundles_WrongSizeInCatalog);
            Program.Run("InstalledContent: calls in a wrong order are told", WrongOrder);
            Program.Run("InstalledContent: an app without content inside", NothingInside);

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
            public Trouble Has;
            public int MomentsLeft = NeverEnds;                       // until the app ends
            public Func<int, int> CutAt = length => length / 2;       // so many bytes are there in the middle of a write
            public Action<string> Deleting = _ => { };
            public int Writes;
            public int Refused;                                       // so many of them have not worked

            public void Moment()
            {
                if (MomentsLeft != NeverEnds && MomentsLeft-- <= 0) throw new AppEnded();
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
                bool isThere = Stored.TryGetValue(file, out byte[] stored);
                hash = isThere ? hasher.Compute(stored) : string.Empty;
                return isThere;
            }

            public IReadOnlyList<string> Files() => new List<string>(Stored.Keys);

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

            public void Delete(string file)
            {
                Moment();
                if (Stored.ContainsKey(file)) Deleting(file);
                Stored.Remove(file);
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

            public Content(string name, IEnumerable<CatalogBundle> bundles)
            {
                Name = name;
                Catalog = new Catalog(bundles, Array.Empty<CatalogAsset>());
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
            public InstalledContent Open()
            {
                var files = new DownloadedFiles(Disk, IsInTheApp, bytes => _contents[Encoding.UTF8.GetString(bytes)].Catalog, Hasher);
                return new InstalledContent(Disk, AppVersion, InTheApp.Name, files);
            }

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
                Disk.Stored[content.Name] = content.File;
                foreach (CatalogBundle bundle in session.MissingBundles(content.Name, content.Catalog))
                    Disk.Stored[bundle.Hash] = BytesOf(bundle.Name);
                return session.Ready(content.Name, content.Hash);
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
                disk.MomentsLeft = moment;
                note.CallBad("two");
                try { file.TryWrite(note); }
                catch (AppEnded) { }
                disk.MomentsLeft = FakeDisk.NeverEnds;
                Assert(new NoteFile(disk).Read("1.0", "app").IsBad("one"), "the only whole one is not written over, moment " + moment);
            }

            void WriteUntil(Tablet tablet, int moment, string bad)
            {
                tablet.Disk.MomentsLeft = moment;
                try { tablet.Write(note => note.CallBad(bad)); }
                catch (AppEnded) { }
                tablet.Disk.MomentsLeft = FakeDisk.NeverEnds;
            }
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

        // So much speaks against a content after a start that has not said that it works. Twice that is enough.
        private const int AStart = 4;

        private static void Open_NewDevice()
        {
            var tablet = new Tablet();
            InstalledContent session = tablet.Open();
            AssertEqual(tablet.InTheApp.Name, session.Chosen, "there is only this one");
            Assert(session.IsContentOfTheApp && !session.IsOnTrial, "and it does not have to show that it works");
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
            AssertEqual("0 0", tablet.Note.DoubtOf(content.Name) + " " + tablet.Disk.Writes, "what has worked is not counted");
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
                tablet.Disk.Has = FakeDisk.Trouble.NoRoom;
                if (start == 1) tablet.Load(session, next); // only the memory knows that it is on trial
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
            tablet.Disk.Has = FakeDisk.Trouble.NoRoom;
            tablet.Load(running, next);
            running.Works();
            tablet.Disk.Has = FakeDisk.Trouble.None;
            running.Sweep();
            AssertEqual(next.Name, tablet.StartWithoutInternet().Chosen, "its files are here too");
        }

        private static void Background_CountsHalf()
        {
            // How each start ends: the app crashes, or the child goes home and the system ends the app there, or the child has been
            // away and the app crashes after that.
            foreach (var (ends, taken) in new[]
            {
                ("crash crash", 2), ("home home home home", 4), ("home home crash", 3), ("home crash home", 3), ("crash home home", 3),
                ("home crash crash", 3), ("back back", 2), ("back home home", 3),
            })
            {
                var tablet = new Tablet();
                Content good = tablet.Make(4), next = tablet.Make(5);
                tablet.StartThatWorks(good);
                int starts = 0;
                foreach (string end in (ends + " crash crash crash").Split(' '))
                {
                    InstalledContent session = tablet.Start(next);
                    if (session.Chosen != next.Name) break;
                    starts++;
                    if (end != "crash") session.GoesToBackground();
                    if (end == "back") session.ComesToFront();
                }
                AssertEqual(taken, starts, ends);
                AssertEqual(good.Name, tablet.Open().Chosen, ends + ": the last one that has worked");
                AssertEqual(ContentVerdict.KnownAsBad, tablet.Open().Judge(next.Name), ends);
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
            AssertEqual(0, tablet.Disk.Writes, "with the content of the app nothing is ever written");

            Content good = tablet.Make(4), next = tablet.Make(5);
            tablet.StartThatWorks(good);
            tablet.Disk.Writes = 0;
            session = tablet.StartWithoutInternet();
            ComeAndGo(session);
            session.Works();
            ComeAndGo(session);
            AssertEqual(0, tablet.Disk.Writes, "what has worked is not counted");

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
            AssertEqual(AStart + " 0", tablet.Note.DoubtOf(next.Name) + " " + tablet.Disk.Writes, "that one cannot fail");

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
                    tablet.Disk.MomentsLeft = moment;
                    try
                    {
                        if (comesBack) session.ComesToFront();
                        else session.GoesToBackground();
                    }
                    catch (AppEnded) { }
                    tablet.Disk.MomentsLeft = FakeDisk.NeverEnds;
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
                tablet.Disk.Stored.Clear();
                foreach (var file in before) tablet.Disk.Stored.Add(file.Key, file.Value);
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
                bool isTaken = name.StartsWith("catalog", StringComparison.Ordinal) && !name.EndsWith(".part") && !name.EndsWith(".tmp");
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
                tablet.Disk.Stored[next.Name] = next.File;
                AssertEqual("lake", Missing(session, next), what + ": the damaged one is deleted");

                // The owner goes back while it is loaded.
                AssertEqual(ContentVerdict.Load, session.Judge(good.Name), what + ": the good one has no lake now");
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
            session.Begin();

            session.Judge(second.Name);
            tablet.Load(session, second);
            AssertEqual(first.Name, session.Chosen, "a session that runs keeps its content");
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
            Assert(!session.Ready(first.Name, first.Hash), "nobody waits for it any more");
            AssertEqual(first.Name, session.Begin(), "and nothing takes it away again");
        }

        private static void Ready_NotAskedFor()
        {
            var tablet = new Tablet();
            Content first = tablet.Make(4), second = tablet.Make(5);
            InstalledContent session = tablet.Open();
            tablet.Bring(first);
            Assert(!session.Ready(first.Name, first.Hash), "it is here, but the server has not named it");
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
            Assert(!session.Ready(first.Name, first.Hash) && tablet.Open().IsContentOfTheApp, "and it is not taken again");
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
            tablet.Disk.Stored[newer.Name] = newer.File;
            AssertEqual("lake6", Missing(session, newer), "this has to be loaded, and is not");
            Assert(!session.Ready(newer.Name, newer.Hash), "it is not complete");
            session.Works();
            session.Sweep();
            Assert(tablet.Disk.Stored.ContainsKey(newer.Name), "the loading can go on");
            AssertEqual(waits.Name, tablet.Open().Chosen, "the one that waits is not pushed out by it");

            // The hash of another function. Every start would take the catalog for a damaged one, and nobody would know why.
            tablet.Bring(newer);
            string wrong = ContentHash.Compute(newer.File);
            Assert(!session.Ready(newer.Name, wrong), "this is not the hash of the file");
            AssertEqual("", Missing(session, newer), "and to load something more would not help");
            AssertThrows<ArgumentException>(() => session.Ready(newer.Name, ""), "without a hash no start could see a damage");
            Assert(session.Ready(newer.Name, newer.Hash), "now it is right");
            AssertEqual(newer.Name, tablet.Open().Chosen, "and the next start takes it");

            // Two contents need the sea. It is damaged but has its size, so it counts as here when the loading begins. Then the
            // first screen of the one in use does not open.
            tablet = new Tablet();
            Content next = tablet.Make(5, "sea", "lake5");
            tablet.StartThatWorks(tablet.Make(4, "sea", "lake4"));
            tablet.Disk.Stored[HashOf("sea")] = BytesOf("s?a");
            session = tablet.Open();
            session.Judge(next.Name);
            tablet.Disk.Stored[next.Name] = next.File;
            AssertEqual("lake5", Missing(session, next), "the sea is here");
            session.Begin();
            tablet.Disk.Stored.Remove(HashOf("sea")); // BundleProvisioner.DeleteDamagedAsync
            session.Fails(fileWasDamaged: true);
            tablet.Disk.Stored[HashOf("lake5")] = BytesOf("lake5");
            Assert(!session.Ready(next.Name, next.Hash), "the sea is gone");
            AssertEqual("sea", Missing(session, next), "so it is loaded in this session and not in some later one");
            tablet.Disk.Stored[HashOf("sea")] = BytesOf("sea");
            Assert(session.Ready(next.Name, next.Hash), "now it is complete");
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
                    for (int i = 0; i < 6; i++)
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
                    AssertEqual(2, starts, what);
                    AssertEqual(ContentVerdict.KnownAsBad, tablet.Open().Judge(content.Name), what);

                    // Damaged only once.
                    tablet = new Tablet();
                    if (hasWorked) tablet.StartThatWorks(content = tablet.Make(4));
                    tablet.Start(content = tablet.Make(4)).Fails(fileWasDamaged: true);
                    if (isDeleted) tablet.Disk.Stored.Remove(HashOf("lake4"));
                    AssertEqual(AStart, tablet.Note.DoubtOf(content.Name), what + ": this start counts");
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
            AssertEqual(AStart, late.Note.DoubtOf(good.Name), "only this start");

            // The disk is full, and so the good one is taken instead of one on trial. That one has a doubt, the good one has none.
            late.StartThatWorks(good);
            late.Start(next);
            running = late.Open();
            late.Disk.Has = FakeDisk.Trouble.NoRoom;
            AssertEqual(good.Name, running.Begin(), "nobody would count");
            late.Disk.Has = FakeDisk.Trouble.None;
            running.Fails(fileWasDamaged: true);
            AssertEqual(AStart + " " + AStart, late.Note.DoubtOf(good.Name) + " " + late.Note.DoubtOf(next.Name), "each has its own");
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
            tablet.Disk.Stored[loaded.Name] = loaded.File;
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
                AssertFiles(tablet, isDamaged ? new[] { NoteFile.FileName } : new string[0], "after an update, damaged: " + isDamaged);
            }
        }

        private static void AssertFiles(Tablet tablet, IEnumerable<string> expected, string what) =>
            AssertEqual(
                string.Join("\n", expected.OrderBy(name => name, StringComparer.Ordinal)),
                string.Join("\n", tablet.Disk.Stored.Keys.OrderBy(name => name, StringComparer.Ordinal)), what);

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
            AssertEqual("lake4 sea", Missing(session, content), "one is gone, and one is damaged");
            Assert(!tablet.Disk.Stored.ContainsKey(HashOf("lake4")), "whoever loads it would trust the file by its name");
            Assert(tablet.Disk.Stored.ContainsKey(HashOf("river")), "the others are not touched");
            tablet.Load(session, content);
            AssertEqual(content.Name, session.Begin(), "all is here again");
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
            tablet.Disk.Stored[second.Name] = second.File;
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
                    tablet.Disk.Stored[next.Name] = next.File;
                    AssertEqual("river", Missing(session, next), what + ": the sea is here");

                    // The line breaks.
                    if (!isRunning) AssertEqual(good.Name, session.Begin(), what);
                    AssertEqual(good.Name, tablet.Open().Chosen, what + ": it still has all its files");

                    AssertEqual(next.Name, tablet.Start(next).Chosen, what + ": the new one is complete when the rest is here");
                    AssertEqual(next.Name, tablet.Open().Chosen, what + ": also for the next start");
                    tablet.Disk.Stored[HashOf("sea")] = BytesOf("s?a");
                    AssertEqual(good.Name, tablet.Open().Chosen, what + ": other bytes are found when the size does not fit");

                    // And then the sea is gone for all who need it.
                    session = tablet.Open();
                    AssertEqual(ContentVerdict.Load, session.Judge(next.Name), what + ": its sea is damaged");
                    AssertEqual("sea", Missing(session, next), what);
                    Assert(session.IsContentOfTheApp, what + ": the good one is not complete any more either");
                    tablet.Load(session, next);
                    AssertEqual(next.Name, session.Begin(), what + ": it is here again");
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

            Func<CatalogBundle, bool> isInTheApp = _ => false;
            Func<byte[], Catalog> decode = CatalogBinary.Read;
            var hasher = new Sha256ContentHasher();
            AssertThrows<ArgumentNullException>(() => InstalledContent.Open(null, "1.0", "c", isInTheApp, decode, hasher), "no folder");
            AssertThrows<ArgumentNullException>(() => InstalledContent.Open("f", null, "c", isInTheApp, decode, hasher), "no version");
            AssertThrows<ArgumentNullException>(() => InstalledContent.Open("f", "1.0", "c", null, decode, hasher), "nobody knows the app");
            AssertThrows<ArgumentNullException>(() => InstalledContent.Open("f", "1.0", "c", isInTheApp, null, hasher), "nobody opens a catalog");
            AssertThrows<ArgumentNullException>(() => InstalledContent.Open("f", "1.0", "c", isInTheApp, decode, null), "nobody compares");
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
            AssertEqual(first.Name, tablet.Open().Chosen, "the next start has the last one that has worked");

            // The very first content does not get to its first screen, twice. The rule is the same, although there is no other one.
            tablet = new Tablet();
            tablet.InTheApp = tablet.Make("", new CatalogBundle[0]);
            first = tablet.Make(4);
            for (int start = 1; start <= 2; start++) AssertEqual(first.Name, tablet.Start(first).Chosen, "start " + start);
            for (int start = 3; start <= 4; start++)
            {
                session = tablet.Open();
                AssertEqual(ContentVerdict.KnownAsBad, session.Judge(first.Name), "start " + start);
                Assert(session.Begin() == null, "nothing to take, start " + start);
                session.Works();
                session.Sweep();
            }
            second = tablet.Make(5);
            AssertEqual(second.Name, tablet.Start(second).Chosen, "until the owner publishes the next one");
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
                    tablet.Disk.Stored.Clear();
                    foreach (var file in all) tablet.Disk.Stored.Add(file.Key, file.Value);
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
                tablet.Disk.Stored[large.Name] = large.File;
                LoadOne();
                session.Works();
                session.Sweep();
                LoadOne();
                session.Ready(large.Name, large.Hash);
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
            AssertQuiet(content, "an update of the app, and nothing new for it");

            void AssertQuiet(Content named, string what)
            {
                foreach (bool hasInternet in new[] { true, false })
                {
                    tablet.Disk.Writes = 0;
                    InstalledContent session = tablet.Open();
                    if (hasInternet) session.Judge(named.Name);
                    session.Begin();
                    session.Works();
                    session.Sweep();
                    AssertEqual(0, tablet.Disk.Writes, what + ", internet: " + hasInternet);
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
                            tablet.Disk.MomentsLeft = moments;
                            try
                            {
                                if (tablet.Start(broken).Chosen == broken.Name) starts++;
                            }
                            catch (AppEnded) { }
                        }
                        tablet.Disk.MomentsLeft = FakeDisk.NeverEnds;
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
            NeverAgain = "Broken content is taken twice at most, once when the app can say it, four times when it hangs, and is never loaded again",
            Newest = "The newest content is taken by the start that finds it in time, otherwise by the next one",
            GoesBack = "The devices go back with the server",
            Files = "No file in use is deleted, and after the word nothing is left that nobody needs",
            Quiet = "A start without news writes nothing",
            NoCircle = "The third start at the latest takes something else than the content that does not work, the fifth when the child goes home each time";

        private static void Promises_InEveryLife()
        {
            const int Lives = 3000;
            var broken = new ConcurrentBag<int>();
            var seen = new ConcurrentDictionary<string, int>();
            Parallel.For(0, Lives, seed =>
            {
                var life = new Life(seed, isTold: false);
                try { life.Run(); }
                catch (Exception) { broken.Add(seed); }
                foreach (var what in life.Seen) seen.AddOrUpdate(what.Key, what.Value, (_, sum) => sum + what.Value);
            });

            if (!broken.IsEmpty)
            {
                var life = new Life(broken.Min(), isTold: true); // the same life once more, and it tells what happens
                try { life.Run(); }
                catch (Exception e)
                {
                    throw new Exception(broken.Count + " of " + Lives + " lives. " + e + "\nSeed " + broken.Min() + ":\n" + life.History);
                }
            }

            // A life in which nothing happens breaks no promise either.
            foreach (string what in Life.HasToBeSeen) AssertSeen(what, Lives / 30);
            foreach (string what in Life.HasToBeSeenNowAndThen) AssertSeen(what, Lives / 300);

            void AssertSeen(string what, int least) =>
                Assert(seen.TryGetValue(what, out int times) && times >= least, "this happens too seldom to be tested: " + what);
        }

        /// <summary>
        /// One tablet with its owner and its server. The owner publishes fine and broken contents and goes back, the line breaks,
        /// the disk runs full and damages files, a child closes the app or goes home and the system ends it there, an update comes
        /// from the store: chance decides all of it.
        /// Beside the rules an account is kept of what has really happened with each content. After every step the promises are
        /// checked against this account and not against the note.
        /// </summary>
        private sealed class Life
        {
            private enum Kind { Works, SaysNo, EndsTheApp, Hangs }

            private sealed class Published : Content
            {
                public readonly Kind Kind;
                public readonly int Version; // of the app that it was made for, 0 when its name does not say it
                public readonly int Number;  // higher than that of everything before it

                public bool IsWanted;  // the server has named it, it was here, and the server has not gone back since
                public bool HasWorked; // so its starts are not counted
                public int Doubt;      // so much speaks against it for certain, after the starts that have not said that it works
                public int MostDoubt;  // and so much at most, because an end or a full disk can leave it uncertain
                public bool IsBad;     // for certain

                public Published(string name, IEnumerable<CatalogBundle> bundles, Kind kind, int version, int number) : base(name, bundles)
                {
                    Kind = kind;
                    Version = version;
                    Number = number;
                }

                public bool CanBeBad => IsBad || MostDoubt >= Enough;

                public void Forget()
                {
                    IsWanted = HasWorked = IsBad = false;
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
            };

            public static readonly string[] HasToBeSeenNowAndThen = { "a file has gone while the others were loaded" };

            private static readonly string[] Shared = { "forest", "lake", "river" };

            private const int Enough = 2 * AStart;

            public readonly Dictionary<string, int> Seen = new Dictionary<string, int>();
            private readonly StringBuilder _history = new StringBuilder();
            private readonly bool _isTold;
            private readonly Random _random;
            private readonly Tablet _tablet = new Tablet();
            private readonly FakeDisk _disk;

            // The owner and his server.
            private readonly List<Published> _published = new List<Published>(); // the contents of his apps too
            private int _version = 1;
            private Published _inTheApp;
            private Published _named;
            private Published _namedBefore;

            // The account of what the tablet has to know.
            private Published _due;      // what the server has said last, as far as it could be followed
            private Published _lastGood; // the content of the app when there is no other one
            private bool _isCertain;     // the note was written each time, so the two above stand in it
            private bool _isSettled;     // what is due has worked, so the same word again is no news

            // This start. The names are empty when there is none.
            private string _heard;   // what the server has said last
            private string _loading;
            private Published _inUse;
            private int _doubtBefore, _mostDoubtBefore; // about the one in use
            private int _count, _mostCount;             // so much more after this start, when it ends without the word
            private bool _hasBegun;
            private bool _hasNews;

            public Life(int seed, bool isTold)
            {
                _random = new Random(seed);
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
                    if (Chance(3)) PublishOrGoBack();
                    if (Chance(20)) UpdateApp();
                    if (Chance(3)) DamageFile();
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
                    _named = all[_random.Next(all.Count)];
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
                if (!Chance(3)) _version++; // otherwise only the content inside is another one
                BuildApp();
            }

            private void BuildApp()
            {
                _inTheApp = Publish(Kind.Works, _version);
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

                if (damage == 0 || bytes.Length == 0) _disk.Stored.Remove(file);
                else if (damage == 1) _disk.Stored[file] = bytes.Take(bytes.Length / 2).ToArray();
                else _disk.Stored[file] = bytes.Select((value, at) => at == bytes.Length - 1 ? (byte)(value + 1) : value).ToArray();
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
                _disk.Writes = _disk.Refused = 0;
                _hasBegun = false;
                _count = _mostCount = 0;
                _hasNews = !_isSettled;
                _heard = _loading = string.Empty;
                foreach (Published content in _published) content.IsBad |= content.Doubt >= Enough;
                _disk.Deleting = CheckDeletedToLoad;
                try
                {
                    Session(_tablet.Open());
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
                Assert(_disk.Writes == 0, Quiet);
                See("a start without news");
            }

            // Somebody may use it just now, or need it at the next start. Not when it is damaged, then it is of no use to anybody.
            private void CheckDeletedToLoad(string file)
            {
                Assert(IsDamaged(file), Files + ", but " + file + " was, and it was all right");
                See("a damaged file deleted before the download");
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
                bool isCounted = _mostCount > 0; // it has begun, and nobody has said yet how it is
                if (isCounted) _inUse.Doubt = _doubtBefore + _count / 2;
                int refused = _disk.Refused;
                session.GoesToBackground();
                if (isCounted && _disk.Refused == refused) _inUse.MostDoubt = _mostDoubtBefore + _mostCount / 2;
                if (Chance(3))
                {
                    See("ended by the system in the background");
                    throw new AppEnded();
                }

                Tell("  The child comes back.", "");
                See("back from the background");
                if (isCounted) _inUse.MostDoubt = _mostDoubtBefore + _mostCount;
                refused = _disk.Refused;
                session.ComesToFront();
                if (isCounted && _disk.Refused == refused) _inUse.Doubt = _doubtBefore + _count;
            }

            // What the start before has left, and what was damaged since.
            private void CheckFirstChoice(InstalledContent session)
            {
                CheckChoice(session);
                if (!_isCertain) return;

                Published chosen = Named(session.Chosen);
                if (_due.IsWanted && !_due.CanBeBad && IsComplete(_due))
                    Assert(chosen == _due, (_due == _inTheApp || _due == _lastGood ? GoesBack : Newest) + ", and that is " + _due);
                if (!_due.IsBad || _lastGood.CanBeBad) return;
                Assert(chosen == (IsComplete(_lastGood) ? _lastGood : _inTheApp), "Then the last content that has worked is taken, " + _lastGood);
                if (chosen != _inTheApp) See("the last good one taken again");
            }

            private void CheckChoice(InstalledContent session)
            {
                Published chosen = Named(session.Chosen);
                CheckTaken(chosen);
                Assert(!_isCertain || chosen.IsWanted, GoesBack + ", and " + chosen + " was taken back");
            }

            private void CheckTaken(Published content)
            {
                Assert(IsComplete(content), AlwaysComplete);
                Assert(!content.IsBad, content.Doubt >= Enough ? NoCircle : NeverAgain);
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
                        while (goesOn)
                        {
                            // Each time: when the server has named something else in between, the clean-up can have taken it away.
                            if (!Load(named.Name, named.File)) yield break;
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
                            goesOn = !Ready(session, named) && missing.Count > 0;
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
                if (!isForAnotherApp && !named.IsBad && named != _due) HearNews();

                ContentVerdict verdict = default;
                IsWritten(() => verdict = session.Judge(_named.Name));
                Tell("  The server names", _named + ": " + verdict);
                if (isForAnotherApp)
                {
                    Assert(verdict == ContentVerdict.ForAnotherApp, "What is made for another app is refused");
                    See("for another app");
                    return false;
                }
                if (named.IsBad || verdict == ContentVerdict.KnownAsBad)
                {
                    Assert(verdict == ContentVerdict.KnownAsBad, NeverAgain);
                    Assert(named.CanBeBad, Newest + ", and nothing was wrong with " + named);
                    See("never loaded again");
                    return false;
                }

                bool isHere = verdict != ContentVerdict.Load;
                if (isHere) Assert(IsComplete(named), AlwaysComplete);
                else Assert(!_isCertain || named != _due || !named.IsWanted || !IsComplete(named), "What is due and here is not loaded once more");

                foreach (Published other in _published) other.IsWanted &= !IsTakenBack(other, named);
                // It was here and has lost a file, and something else is due since. Which of the two stands behind the other in the
                // note is more than this account knows.
                if (!isHere && named.IsWanted && named != _due) _isCertain = false;
                if (_hasBegun && !_inUse.IsWanted) See("taken back while it runs");
                _heard = named.Name;
                _loading = isHere ? string.Empty : named.Name;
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

            private void HearNews()
            {
                _hasNews = true;
                _isSettled = false;
            }

            private bool Ready(InstalledContent session, Published loaded)
            {
                bool isWanted = _loading == loaded.Name && !loaded.IsBad; // the server can name something else by now, or it has failed
                bool isComplete = IsComplete(loaded), isReady = false;
                IsWritten(() => isReady = session.Ready(loaded.Name, loaded.Hash));
                Tell(isReady ? "  Ready is" : "  Not ready is", loaded);
                Assert(isReady == (isWanted && isComplete) || (!isReady && loaded.CanBeBad), "It says whether all is here, " + loaded);
                if (isWanted && !isComplete) See("a file has gone while the others were loaded");
                if (!isReady) return false;

                if (loaded.Number < _due.Number) See("gone back by loading it");
                _loading = string.Empty;
                loaded.IsWanted = true;
                loaded.HasWorked &= loaded == _lastGood; // what was forgotten in the meantime is on trial again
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
                int mostDoubt = chosen.MostDoubt;
                if (chosen != _inTheApp && !(chosen.HasWorked && _isCertain)) chosen.MostDoubt += AStart; // the app can end in here
                _inUse = Named(session.Begin());
                _hasBegun = true;
                Tell("  It begins with", _inUse);
                // Only a note that has not got its name can still say that this content was taken.
                if (_inUse != chosen && _disk.Has == FakeDisk.Trouble.NoRoom) chosen.MostDoubt = mostDoubt;

                CheckTaken(_inUse);
                if (_inUse != _inTheApp && _inUse.Catalog.AllBundles.Any(bundle => bundle.SizeBytes > 0 && bundle.SizeBytes != bundle.Name.Length))
                    See("taken although its catalog says a wrong size");
                if (_disk.Refused == 0) Assert(_inUse == chosen, Newest);
                else if (_inUse != chosen) See("not counted, so not taken");
                if (_disk.Refused == 0 && _inUse == _due) // now it has the place of an older one on trial, and that one is forgotten
                    foreach (Published other in _published) other.IsWanted &= other == _inUse || other == _lastGood || other == _inTheApp;

                _doubtBefore = _inUse.Doubt;
                _mostDoubtBefore = _inUse == chosen ? mostDoubt : _inUse.MostDoubt;
                _mostCount = _inUse.MostDoubt - _mostDoubtBefore;
                _count = !_inUse.HasWorked && (_isCertain || _inUse.Kind != Kind.Works) ? AStart : 0;
                _inUse.Doubt += _count;
                if (_count == 0) return;
                if (_doubtBefore == 0) See(_heard == _inUse.Name ? "new content taken by the start that finds it" : "new content taken by a later start");
                if (_doubtBefore == AStart && _inUse.Kind != Kind.Works) See("broken content taken twice");
                if (_doubtBefore == 3 * AStart / 2 && _inUse.Kind == Kind.Hangs) See("hanging content taken four times");
            }

            private void OpenFirstScreen(InstalledContent session)
            {
                if (Chance(12)) throw new AppEnded(); // it crashes, or the battery is empty
                if (Chance(8)) GoHome(session);

                // A good content that a damaged file turns into one that ends the app is left out: its start has no news and writes
                // nothing, so nobody can know at the next start that it has not come to its end.
                CatalogBundle[] damaged = _inUse.Catalog.AllBundles.Where(IsDamaged).ToArray();
                bool endsTheApp = damaged.Length > 0 ? !_inUse.HasWorked && Chance(3) : _inUse.Kind == Kind.EndsTheApp;
                if (endsTheApp) throw new AppEnded();
                while (damaged.Length == 0 && _inUse.Kind == Kind.Hangs) GoHome(session); // until the system ends the app

                foreach (CatalogBundle bundle in damaged)
                    if (!Chance(5)) _disk.Stored.Remove(bundle.Hash); // it cannot always be deleted
                bool saysNo = _inUse.Kind == Kind.SaysNo || (_inUse != _inTheApp && Chance(40));
                if (damaged.Length > 0 || saysNo) Fail(session, damaged.Length > 0);
                Work(session);
            }

            private void Fail(InstalledContent session, bool isDamaged)
            {
                Tell(isDamaged ? "  A file is damaged of" : "  It does not work:", _inUse);
                See(!isDamaged ? "the app says no" : _inUse.HasWorked ? "a good content damaged" : "a damaged file");
                _inUse.MostDoubt = Enough;
                HearNews();
                if (IsWritten(() => Assert(session.Fails(isDamaged), "something has changed")))
                {
                    _inUse.HasWorked = false;
                    _inUse.Doubt = _doubtBefore + AStart; // also when it had worked and was not counted before
                    _inUse.MostDoubt = _mostDoubtBefore + AStart;
                    _inUse.IsBad = !isDamaged || _inUse.Doubt >= Enough;
                }
                _inUse = _inTheApp;
                _mostCount = 0;
                Assert(session.IsContentOfTheApp, "The session goes on with the content of the app");
            }

            private void Work(InstalledContent session)
            {
                Tell("  It works:", _inUse);
                _inUse.Doubt = _mostCount = 0;
                IsWritten(session.Works);
                if (_disk.Refused > 0) return;

                _inUse.HasWorked = true;
                _inUse.MostDoubt = 0;
                if (_inUse != _inTheApp && _inUse.IsWanted) _lastGood = _inUse;
                if (_heard != _inUse.Name || !_inUse.IsWanted) return;

                // The server names it, and it works: now the note holds nothing else, whatever has happened before.
                foreach (Published other in _published)
                    other.IsWanted = other.HasWorked = other == _inUse || other == _inTheApp;
                _due = _lastGood = _inUse;
                _isCertain = _isSettled = true;
            }

            private void CleanUp(InstalledContent session)
            {
                var before = new HashSet<string>(_disk.Stored.Keys);
                var inUse = new HashSet<string>(FilesOf(_inUse)) { NoteFile.FileName };
                _disk.Deleting = file => Assert(!inUse.Contains(file), Files + ": " + file);
                session.Sweep();
                _disk.Deleting = CheckDeletedToLoad;
                Tell("  It is cleaned up.", "");
                if (_disk.Refused > 0) return; // the note on the disk is not the one of this session, and the files of both stay

                ContentNote note = _tablet.Note;
                Published[] noted = new[] { note.Good.Catalog, note.Trial.Catalog, note.Next.Catalog }
                    .Where(name => !string.IsNullOrEmpty(name)).Select(Named).Append(_inUse).ToArray();
                bool areBundlesKnown = noted.All(content => content == _inTheApp || IsCatalogHere(content));
                if (note.IsBad(_loading)) _loading = string.Empty; // it was in use, taken back and named again, and then it has failed
                var needed = new HashSet<string>(noted.SelectMany(FilesOf)) { NoteFile.FileName, _loading };
                if (_loading.Length > 0 && IsCatalogHere(Named(_loading))) needed.UnionWith(FilesOf(Named(_loading)));
                before.Remove(UnfinishedFile.NameOf(NoteFile.FileName)); // it has a test of its own
                foreach (string file in before)
                {
                    string name = file.EndsWith(".part", StringComparison.Ordinal) ? file.Substring(0, file.Length - 5) : file;
                    bool isLeftover = name != file && name != _loading && before.Contains(name);
                    bool isBundle = name != NoteFile.FileName && !name.StartsWith("catalog", StringComparison.Ordinal);
                    bool stays = isBundle && !areBundlesKnown || needed.Contains(name) && !isLeftover;
                    AssertEqual(stays, _disk.Stored.ContainsKey(file), Files + ": " + file);
                }
                See("cleaned up");
            }

            // Whatever has happened, a tablet that is well again gets the next content.
            private void EndWell()
            {
                _disk.Has = FakeDisk.Trouble.None;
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
            }

            // ---- what the files are really like

            private Published Named(string name) => _published.Find(content => content.Name == name);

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
                     (bundle.SizeBytes == 0 || bytes.Length == bundle.SizeBytes || !IsDamaged(bundle.Hash)))));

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

        /// <summary>An app with real catalogs and real files. It does in a start what an app has to do.</summary>
        private sealed class RealApp
        {
            public readonly string Folder;
            public readonly Server Server = new Server();
            public readonly string InTheApp;
            public int SizeIsWrongBy; // in the catalogs that are published now
            private readonly HashSet<string> _bundlesInTheApp = new HashSet<string>();
            private readonly IContentHasher _hasher = new Sha256ContentHasher();

            public RealApp(string temp)
            {
                Folder = Path.Combine(temp, "installed_" + Guid.NewGuid().ToString("N")); // it is not there yet
                InTheApp = Publish(1, "forest");
                foreach (string file in Server.Files.Keys) _bundlesInTheApp.Add(file);
            }

            /// <summary>Returns the name of the catalog. The bundle "packed" is downloaded as an archive.</summary>
            public string Publish(int build, params string[] bundleNames)
            {
                var bundles = new List<CatalogBundle>();
                foreach (string name in bundleNames)
                {
                    byte[] raw = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(name + " ", 50)));
                    bool isPacked = name == "packed";
                    byte[] stored = isPacked ? CompressionCodecs.Default.Compress(raw) : raw;
                    Server.Files[_hasher.Compute(stored)] = stored;
                    bundles.Add(new CatalogBundle
                    {
                        Name = name, Hash = _hasher.Compute(stored), UncompressedHash = _hasher.Compute(raw),
                        SizeBytes = stored.Length + SizeIsWrongBy,
                        Compression = isPacked ? BundleCompression.Lzma : BundleCompression.None,
                    });
                }
                byte[] file = CompressionCodecs.Default.Compress(CatalogBinary.Write(new Catalog(bundles, Array.Empty<CatalogAsset>())));
                string catalog = CatalogNameVersion.Compose("camp", "1.0", build, "prod", _hasher.Compute(file));
                Server.Files[catalog] = file;
                return catalog;
            }

            public InstalledContent Open() =>
                InstalledContent.Open(Folder, "1.0", InTheApp, bundle => _bundlesInTheApp.Contains(bundle.Hash), Decode, _hasher);

            private static Catalog Decode(byte[] bytes) => CatalogCodec.Decode(bytes, _ => throw new FormatException("no JSON here"));

            public void Load(InstalledContent session, string catalog)
            {
                byte[] file = Server.DownloadBytesAsync(catalog).Result;
                Directory.CreateDirectory(Folder);
                File.WriteAllBytes(UnfinishedFile.NameOf(PathOf(catalog)), file);
                UnfinishedFile.Finish(PathOf(catalog));
                var provisioner = new BundleProvisioner(Server, Folder, "https://cdn/", hasher: _hasher);
                foreach (CatalogBundle bundle in session.MissingBundles(catalog, Decode(file))) provisioner.EnsureBundleAsync(bundle).Wait();
                Assert(session.Ready(catalog, _hasher.Compute(file)), "all of it is here");
            }

            public InstalledContent Start(string named)
            {
                InstalledContent session = Open();
                if (session.Judge(named) == ContentVerdict.Load) Load(session, named);
                session.Begin();
                return session;
            }

            public string PathOf(string file) => Path.Combine(Folder, file);
            public string FileOf(string bundle) => _hasher.Compute(Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(bundle + " ", 50))));
            public string NotePath => PathOf(NoteFile.FileName);
            public string UnfinishedNotePath => UnfinishedFile.NameOf(NotePath);
        }

        private static void RealFiles_NewContent(string temp)
        {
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
        }

        private static void AssertFolder(RealApp app, string what, params string[] expected) =>
            AssertEqual(
                string.Join("\n", expected.OrderBy(name => name, StringComparer.Ordinal)),
                string.Join("\n", Directory.GetFiles(app.Folder).Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal)), what);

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

            File.SetAttributes(app.Folder, FileAttributes.ReadOnly); // takes the right to make and to delete files in it
            try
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
            finally { File.SetAttributes(app.Folder, FileAttributes.Normal); }

            AssertEqual(second, app.Start(second).Chosen, "as soon as it can be written");
        }

        // ---- what the tests are made with --------------------------------------------------------

        private static void Assert(bool condition, string what)
        {
            if (!condition) throw new Exception("assertion failed: " + what);
        }

        private static void AssertEqual<T>(T expected, T actual, string what)
        {
            if (!Equals(expected, actual)) throw new Exception("expected <" + expected + "> but got <" + actual + "> for " + what);
        }

        private static void AssertThrows<TException>(Action action, string what) where TException : Exception
        {
            try { action(); }
            catch (TException) { return; }
            throw new Exception("expected " + typeof(TException).Name + " but nothing was thrown for " + what);
        }
    }
}
