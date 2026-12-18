using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace KinetikNotes.Core
{
    /// <summary>A note file as read from disk: its text, encoding and a revision (SHA-256 of the bytes).</summary>
    public sealed class TextFile
    {
        public string Text { get; private set; } = "";
        public string Revision { get; private set; } = "";
        public Encoding Encoding { get; private set; } = new UTF8Encoding(false);

        public const int MaxBytes = 4 * 1024 * 1024;

        /// <summary>Every read of a note's bytes goes through here, so tests can simulate a drive that serves wrong content.</summary>
        internal static Func<string, byte[]> ReadAllBytesHook = ReadFileBytes;

        static byte[] ReadFileBytes(string path)
        {
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (f.Length > MaxBytes) throw new IOException("This note is too large to edit safely.");
                using (var m = new MemoryStream()) { f.CopyTo(m); return m.ToArray(); }
            }
        }

        public static readonly string EmptyHash = Hash(new byte[0]);

        public static TextFile Read(string path) => FromBytes(ReadAllBytesHook(path));

        internal static TextFile FromBytes(byte[] b)
        {
            int skip = 0;
            Encoding enc = new UTF8Encoding(false, true);
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) { enc = new UTF8Encoding(true, true); skip = 3; }
            else if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) { enc = new UnicodeEncoding(false, true, true); skip = 2; }
            else if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) { enc = new UnicodeEncoding(true, true, true); skip = 2; }
            string text;
            try { text = enc.GetString(b, skip, b.Length - skip); }
            catch (DecoderFallbackException) { enc = Encoding.Latin1; skip = 0; text = enc.GetString(b); }
            if (text.IndexOf('\0') >= 0) throw new IOException("The note has an unsupported encoding.");
            return new TextFile { Text = text, Revision = Hash(b), Encoding = enc };
        }

        public byte[] Encode(string text) => Encoding.GetPreamble().Concat(Encoding.GetBytes(text)).ToArray();

        public static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    }

    /// <summary>
    /// Writes notes without losing anyone's edit. Kinetik apps share a per-file mutex (same name as 2.x, so
    /// Kinetik Notes 2.x and Kinetik Focus cooperate); other editors are caught by the revision check, and the
    /// replaced version is kept in a ".kinetik-recovery" folder beside the note.
    /// </summary>
    public static class SafeFile
    {
        public const string RecoveryFolder = ".kinetik-recovery";

        /// <summary>Raised with a short line whenever a revision check finds a mismatch (tolerated or not).</summary>
        public static event Action<string>? Diagnostic;

        // Revisions this process has written or created, per full path: lets the app recognise its own writes
        // when a virtual drive serves stale reads or delivers change events late.
        const int KeepRevisions = 12, KeepPaths = 500;
        static readonly object ownLock = new object();
        static readonly Dictionary<string, List<string>> own = new Dictionary<string, List<string>>();
        static readonly List<string> ownOrder = new List<string>();
        // The last bytes this process wrote per path (most recent write only), so a stale or wrong read can be overruled.
        const int MaxOwnBytes = 1024 * 1024;
        static readonly Dictionary<string, KeyValuePair<string, byte[]>> ownBytes = new Dictionary<string, KeyValuePair<string, byte[]>>();

        public static void Remember(string path, string revision)
        {
            if (string.IsNullOrEmpty(revision)) return;
            var key = Path.GetFullPath(path).ToUpperInvariant();
            lock (ownLock)
            {
                if (!own.TryGetValue(key, out var list))
                {
                    list = new List<string>();
                    own[key] = list;
                    ownOrder.Add(key);
                    if (ownOrder.Count > KeepPaths) { own.Remove(ownOrder[0]); ownBytes.Remove(ownOrder[0]); ownOrder.RemoveAt(0); }
                }
                list.Remove(revision);
                list.Add(revision);
                if (list.Count > KeepRevisions) list.RemoveAt(0);
            }
        }

        /// <summary>Remember a revision and keep the bytes behind it as this process's latest write to the path.</summary>
        static void RememberBytes(string path, byte[] bytes)
        {
            var revision = TextFile.Hash(bytes);
            Remember(path, revision);
            var key = Path.GetFullPath(path).ToUpperInvariant();
            lock (ownLock)
            {
                if (bytes.Length > MaxOwnBytes) ownBytes.Remove(key);
                else ownBytes[key] = new KeyValuePair<string, byte[]>(revision, bytes);
            }
        }

        static bool HasOwn(string path)
        {
            var key = Path.GetFullPath(path).ToUpperInvariant();
            lock (ownLock) return own.ContainsKey(key);
        }

        internal static bool TryGetOwnFile(string path, string? revision, out TextFile file)
        {
            file = null!;
            if (string.IsNullOrEmpty(revision)) return false;
            var key = Path.GetFullPath(path).ToUpperInvariant();
            byte[] bytes;
            lock (ownLock)
            {
                if (!ownBytes.TryGetValue(key, out var kv) || kv.Key != revision) return false;
                bytes = kv.Value;
            }
            try { file = TextFile.FromBytes(bytes); return true; }
            catch (IOException) { return false; }
        }

        /// <summary>The text of this process's last write to the path, if it is <paramref name="revision"/>.</summary>
        public static bool TryGetOwn(string path, string? revision, out string text)
        {
            if (TryGetOwnFile(path, revision, out var f)) { text = f.Text; return true; }
            text = "";
            return false;
        }

        /// <summary>The revision and text of this process's most recent write to the path.</summary>
        public static bool TryGetLastOwn(string path, out string revision, out string text)
        {
            revision = ""; text = "";
            var key = Path.GetFullPath(path).ToUpperInvariant();
            KeyValuePair<string, byte[]> kv;
            lock (ownLock) { if (!ownBytes.TryGetValue(key, out kv)) return false; }
            try { text = TextFile.FromBytes(kv.Value).Text; revision = kv.Key; return true; }
            catch (IOException) { return false; }
        }

        public static bool WroteRecently(string path, string? revision)
        {
            if (string.IsNullOrEmpty(revision)) return false;
            var key = Path.GetFullPath(path).ToUpperInvariant();
            lock (ownLock) return own.TryGetValue(key, out var list) && list.Contains(revision);
        }

        static void Report(string path, string? expected, string? found, string kind, int reads = 0)
        {
            try
            {
                var h = Diagnostic;
                if (h != null) h(path + " expected " + Short(expected) + " found " + Short(found) + " " + kind + (reads > 0 ? " reads=" + reads : ""));
            }
            catch (Exception) { }
        }

        static string Short(string? r) => string.IsNullOrEmpty(r) ? "-" : (r.Length > 8 ? r.Substring(0, 8) : r);

        public static string Update(string path, string expectedRevision, Func<string, string> edit)
        {
            path = Path.GetFullPath(path);
            using (var mutex = new Mutex(false, MutexName(path)))
            {
                bool held = false;
                try
                {
                    try { held = mutex.WaitOne(5000); } catch (AbandonedMutexException) { held = true; }
                    if (!held) throw new IOException("Another Kinetik app is editing this note. Try again.");
                    TextFile doc;
                    var settle = !string.IsNullOrEmpty(expectedRevision);
                    if (settle)
                    {
                        doc = ReadSettled(path, expectedRevision, out var foreign);
                        if (foreign) throw new NoteConflictException("The note changed in another editor.");
                    }
                    else doc = TextFile.Read(path);
                    // The app's own last write is the truth when the disk has not caught up with it.
                    var baseText = doc.Text;
                    var fromOwn = false;
                    if (settle && doc.Revision != expectedRevision && TryGetOwnFile(path, expectedRevision, out var ownDoc))
                    {
                        baseText = ownDoc.Text;
                        doc = ownDoc;   // same bytes the app wrote, so its encoding is right too
                        fromOwn = true;
                    }
                    if (settle && !fromOwn && doc.Revision == expectedRevision) Remember(path, doc.Revision);
                    var text = edit(baseText);
                    if (text == null || text == baseText) return fromOwn ? expectedRevision : doc.Revision;
                    var bytes = doc.Encode(text);
                    var temp = path + ".kinetik-" + Guid.NewGuid().ToString("N") + ".tmp";
                    var recoveryDir = Path.Combine(Path.GetDirectoryName(path)!, RecoveryFolder);
                    Directory.CreateDirectory(recoveryDir);
                    var recovery = Path.Combine(recoveryDir, Path.GetFileName(path) + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".bak");
                    try
                    {
                        using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { fs.Write(bytes, 0, bytes.Length); fs.Flush(true); }
                        var before = FileHash(path);
                        var current = doc.Revision;
                        Func<string, bool> fine = h => (!fromOwn && h == current) || h == expectedRevision || WroteRecently(path, h) || (h == TextFile.EmptyHash && HasOwn(path));
                        if (!fine(before))
                        {
                            var stable = true;
                            for (int i = 0; i < 3 && stable; i++)
                            {
                                Thread.Sleep(250);
                                string h;
                                try { h = FileHash(path); }
                                catch (IOException) { stable = false; break; }
                                catch (UnauthorizedAccessException) { stable = false; break; }
                                if (h != before || fine(h)) stable = false;
                            }
                            if (stable)
                            {
                                Report(path, current, before, "foreign");
                                throw new NoteConflictException("The note changed while saving. Nothing was replaced.");
                            }
                            Report(path, current, before, "unsettled");
                        }
                        else if (before != current) Report(path, current, before, "own-stale");
                        RememberBytes(path, bytes);
                        File.Replace(temp, path, recovery);
                        if (!RecoveryIsOurs(path, recovery, current, expectedRevision))
                            throw new NoteConflictException("A simultaneous edit was detected. Both versions were kept; the other one is at:\n" + recovery);
                        PruneRecovery(recoveryDir, Path.GetFileName(path));
                        return TextFile.Hash(bytes);
                    }
                    finally { if (File.Exists(temp)) File.Delete(temp); }
                }
                finally { if (held) mutex.ReleaseMutex(); }
            }
        }

        /// <summary>Creates a new file, never overwriting one: "name.md", then "name 2.md" and so on.</summary>
        public static string CreateNew(string folder, string stem, string text)
        {
            Directory.CreateDirectory(folder);
            stem = FileNames.Clean(stem);
            for (int n = 1; n < 1000; n++)
            {
                var path = Path.Combine(folder, (n == 1 ? stem : stem + " " + n) + ".md");
                try
                {
                    using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        var bytes = new UTF8Encoding(false).GetBytes(text);
                        fs.Write(bytes, 0, bytes.Length);
                        RememberBytes(path, bytes);
                    }
                    return path;
                }
                catch (IOException) when (File.Exists(path)) { }
            }
            throw new IOException("Couldn't find a free file name for the note.");
        }

        /// <summary>Moves a note into the recovery folder rather than deleting it outright.</summary>
        public static string MoveToRecovery(string path)
        {
            var dir = Path.Combine(Path.GetDirectoryName(path)!, RecoveryFolder);
            Directory.CreateDirectory(dir);
            var target = Path.Combine(dir, Path.GetFileName(path) + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".deleted");
            File.Move(path, target);
            return target;
        }

        static void PruneRecovery(string dir, string name)
        {
            try
            {
                var old = new DirectoryInfo(dir).GetFiles(name + ".*.bak").OrderByDescending(f => f.LastWriteTimeUtc).Skip(20);
                foreach (var f in old) f.Delete();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static string MutexName(string path) => "Kinetik.Edit." + TextFile.Hash(Encoding.UTF8.GetBytes(path.ToUpperInvariant())).Replace("-", "");

        /// <summary>True unless the replaced copy is readable and holds, every time, a version this app never wrote.</summary>
        static bool RecoveryIsOurs(string path, string recovery, string revision, string? expected)
        {
            string? first = null;
            var same = true;
            for (int i = 0; i < 4; i++)
            {
                if (i > 0) Thread.Sleep(150);
                string h;
                try { h = FileHash(recovery); }
                catch (IOException) { Report(path, revision, null, "own-stale"); return true; }
                catch (UnauthorizedAccessException) { Report(path, revision, null, "own-stale"); return true; }
                if (h == revision) return true;
                if (h == expected || h == TextFile.EmptyHash || WroteRecently(path, h)) { Report(path, revision, h, "own-stale"); return true; }
                if (first == null) first = h; else if (first != h) same = false;
            }
            if (!same) { Report(path, revision, first, "unsettled"); return true; }
            Report(path, revision, first, "foreign");
            return false;
        }

        /// <summary>
        /// Reads the note until it agrees with what the caller expects. A single read is never believed when it
        /// disagrees with what this app wrote: only content that is stably different counts as another program's edit.
        /// </summary>
        static TextFile ReadSettled(string path, string expectedRevision, out bool foreign)
        {
            foreign = false;
            var doc = TextFile.Read(path);
            if (doc.Revision == expectedRevision) return doc;
            var hasOwn = HasOwn(path);
            var reads = 1;
            TextFile? last = null;
            string? foreignRevision = null;
            var streak = 0;
            var clock = Stopwatch.StartNew();
            while (true)
            {
                if (doc != null)
                {
                    last = doc;
                    if (doc.Revision == expectedRevision) { Report(path, expectedRevision, doc.Revision, "own-stale", reads); return doc; }
                    if (WroteRecently(path, doc.Revision) || (hasOwn && doc.Revision == TextFile.EmptyHash)) { foreignRevision = null; streak = 0; }
                    else
                    {
                        if (doc.Revision == foreignRevision) streak++; else { foreignRevision = doc.Revision; streak = 1; }
                        if (streak >= 4)
                        {
                            foreign = true;
                            Report(path, expectedRevision, doc.Revision, "foreign", reads);
                            return doc;
                        }
                    }
                }
                else { foreignRevision = null; streak = 0; }
                if (clock.ElapsedMilliseconds >= 2000) break;
                Thread.Sleep(250);
                try { doc = TextFile.Read(path); }
                catch (IOException) { doc = null; }
                catch (UnauthorizedAccessException) { doc = null; }
                reads++;
            }
            // not settled by the deadline: last is never null here (the first read succeeded)
            var final = last!;
            if (WroteRecently(path, final.Revision)) { Report(path, expectedRevision, final.Revision, "own-stale", reads); return final; }
            if (TryGetOwnFile(path, expectedRevision, out _)) { Report(path, expectedRevision, final.Revision, "unsettled", reads); return final; }
            foreign = true;
            Report(path, expectedRevision, final.Revision, "foreign", reads);
            return final;
        }

        static string FileHash(string path)
        {
            return TextFile.Hash(TextFile.ReadAllBytesHook(path));
        }
    }

    public sealed class NoteConflictException : IOException
    {
        public NoteConflictException(string message) : base(message) { }
    }

    public static class FileNames
    {
        public static string Clean(string s)
        {
            s = (s ?? "").Trim();
            foreach (var c in Path.GetInvalidFileNameChars().Concat(new[] { '<', '>', ':', '"', '/', '\\', '|', '?', '*' })) s = s.Replace(c.ToString(), "");
            s = s.Trim().TrimEnd('.');
            if (s.Length > 80) s = s.Substring(0, 80).Trim();
            return s.Length == 0 ? "Note" : s;
        }
    }
}
