using System;
using System.Collections.Generic;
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

        public static TextFile Read(string path)
        {
            byte[] b;
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (f.Length > MaxBytes) throw new IOException("This note is too large to edit safely.");
                using (var m = new MemoryStream()) { f.CopyTo(m); b = m.ToArray(); }
            }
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
                    if (ownOrder.Count > KeepPaths) { own.Remove(ownOrder[0]); ownOrder.RemoveAt(0); }
                }
                list.Remove(revision);
                list.Add(revision);
                if (list.Count > KeepRevisions) list.RemoveAt(0);
            }
        }

        public static bool WroteRecently(string path, string? revision)
        {
            if (string.IsNullOrEmpty(revision)) return false;
            var key = Path.GetFullPath(path).ToUpperInvariant();
            lock (ownLock) return own.TryGetValue(key, out var list) && list.Contains(revision);
        }

        static void Report(string path, string? expected, string? found, string kind)
        {
            try
            {
                var h = Diagnostic;
                if (h != null) h(path + " expected " + Short(expected) + " found " + Short(found) + " " + kind);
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
                    var doc = TextFile.Read(path);
                    if (!string.IsNullOrEmpty(expectedRevision) && expectedRevision != doc.Revision)
                    {
                        if (!WroteRecently(path, doc.Revision))
                        {
                            Report(path, expectedRevision, doc.Revision, "foreign");
                            throw new NoteConflictException("The note changed in another editor.");
                        }
                        Report(path, expectedRevision, doc.Revision, "own-stale");
                        for (int i = 0; i < 5 && doc.Revision != expectedRevision; i++)
                        {
                            Thread.Sleep(150);
                            doc = TextFile.Read(path);
                            if (doc.Revision != expectedRevision && !WroteRecently(path, doc.Revision))
                            {
                                Report(path, expectedRevision, doc.Revision, "foreign");
                                throw new NoteConflictException("The note changed in another editor.");
                            }
                        }
                    }
                    if (!string.IsNullOrEmpty(expectedRevision) && doc.Revision == expectedRevision) Remember(path, doc.Revision);
                    var text = edit(doc.Text);
                    if (text == null || text == doc.Text) return doc.Revision;
                    var bytes = doc.Encode(text);
                    var temp = path + ".kinetik-" + Guid.NewGuid().ToString("N") + ".tmp";
                    var recoveryDir = Path.Combine(Path.GetDirectoryName(path)!, RecoveryFolder);
                    Directory.CreateDirectory(recoveryDir);
                    var recovery = Path.Combine(recoveryDir, Path.GetFileName(path) + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".bak");
                    try
                    {
                        using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { fs.Write(bytes, 0, bytes.Length); fs.Flush(true); }
                        var before = FileHash(path);
                        if (before != doc.Revision)
                        {
                            if (!WroteRecently(path, before))
                            {
                                Report(path, doc.Revision, before, "foreign");
                                throw new NoteConflictException("The note changed while saving. Nothing was replaced.");
                            }
                            Report(path, doc.Revision, before, "own-stale");
                        }
                        Remember(path, TextFile.Hash(bytes));
                        File.Replace(temp, path, recovery);
                        if (!RecoveryIsOurs(path, recovery, doc.Revision))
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
                        Remember(path, TextFile.Hash(bytes));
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

        /// <summary>True unless the replaced copy is readable and holds a version this app never wrote.</summary>
        static bool RecoveryIsOurs(string path, string recovery, string revision)
        {
            string? h = null;
            for (int i = 0; i < 4; i++)
            {
                if (i > 0) Thread.Sleep(150);
                try { h = FileHash(recovery); }
                catch (IOException) { Report(path, revision, null, "own-stale"); return true; }
                catch (UnauthorizedAccessException) { Report(path, revision, null, "own-stale"); return true; }
                if (h == revision) return true;
            }
            if (WroteRecently(path, h)) { Report(path, revision, h, "own-stale"); return true; }
            Report(path, revision, h, "foreign");
            return false;
        }

        static string FileHash(string path)
        {
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                return Convert.ToHexString(SHA256.HashData(f));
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
