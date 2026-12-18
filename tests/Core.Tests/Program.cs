using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using KinetikNotes.Core;

static class Program
{
    static int failed, passed;

    static void Check(bool ok, string name)
    {
        if (ok) passed++; else { failed++; Console.WriteLine("FAIL  " + name); }
    }

    static void Throws<T>(Action a, string name) where T : Exception
    {
        try { a(); Check(false, name); } catch (T) { Check(true, name); }
    }

    static int Main()
    {
        var root = Path.Combine(Path.GetTempPath(), "kinetik-notes-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Parsing();
            Edits();
            Files(root);
            OwnWrites(root);
            FlakyReads(root);
            Store(root);
            ReminderMaths();
            Attaching();
            SnapMaths();
            Settings(root);
            PortablePaths(root);
            NameTemplates();
            Hotkeys(root);
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
        Console.WriteLine($"{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    static void Parsing()
    {
        var text = "---\ntitle: Week 50\ncolor: Orange\npinned: true\ndue: 2026-12-11\nremind: 2026-12-11T14:30\nrepeat: weekly\nattach: title:*DVC262*|figma.exe\ntags:\n  - jmc\n  - marking\n---\n# Heading here\n\n- [x] Done task #done\n  - [ ] Nested task\n* bullet\n> quote\n![shot](assets/a.png)\n```\n- [ ] not a task #nottag\n```\nPlain **bold** [link](http://x) [[Wiki|Alias]]\n\n";
        var d = NoteDocument.Parse(text, "file");
        Check(d.Title == "Week 50", "front matter title wins");
        Check(d.Color == "orange", "colour is lower-cased");
        Check(d.Pinned, "pinned flag");
        Check(d.Due == new DateTime(2026, 12, 11), "due date");
        Check(d.Remind == new DateTime(2026, 12, 11, 14, 30, 0), "remind date and time");
        Check(d.Repeat == "weekly", "repeat");
        Check(d.Attach == "title:*DVC262*|figma.exe", "attach");
        Check(d.Tags.SetEquals(new[] { "jmc", "marking", "done" }), "YAML list tags plus inline tags, not tags in code");
        Check(d.Tasks == 2 && d.DoneTasks == 1, "tasks counted outside code fences");
        var nested = d.Lines.First(l => l.Kind == LineKind.Task && !l.Done);
        Check(nested.Indent == 1 && nested.Source == 15, "nested task indent and source line");
        Check(d.Lines.Any(l => l.Kind == LineKind.Image && l.Target == "assets/a.png"), "image line");
        Check(d.Lines.Any(l => l.Kind == LineKind.Code && l.Text.Contains("not a task")), "code line kept");
        Check(d.Plain.Contains("Plain bold link Alias"), "markdown stripped for search");
        Check(d.Lines.Last().Kind != LineKind.Blank, "trailing blanks trimmed");

        var bare = NoteDocument.Parse("Just text\n# Later heading", "my-file");
        Check(bare.Title == "Later heading", "first heading is the title");
        Check(NoteDocument.Parse("text only", "my-file").Title == "my-file", "file name is the fallback title");
        Check(NoteDocument.Parse("---\ntags: [a, \"b\", #c]\n---\nx", "f").Tags.SetEquals(new[] { "a", "b", "c" }), "inline tag list");
        Check(NoteDocument.Parse("---\ncolor: chartreuse\n---\n", "f").Color == null, "unknown colour ignored");
        Check(NoteDocument.Parse("a\r\n- [ ] b\r\n", "f").Lines[1].Text == "b", "CRLF handled");
    }

    static void Edits()
    {
        var t = "# A\n- [ ] one\n  - [x] two\n";
        var t2 = NoteDocument.ToggleTask(t, 1);
        Check(t2 == "# A\n- [x] one\n  - [x] two\n", "tick task");
        Check(NoteDocument.ToggleTask(t2, 2) == "# A\n- [x] one\n  - [ ] two\n", "untick nested task");
        Throws<NoteConflictException>(() => NoteDocument.ToggleTask(t, 0), "refuses to tick a non-task line");
        Check(NoteDocument.ToggleTask("- [ ] a\r\n", 0) == "- [x] a\r\n", "keeps CRLF");

        Check(NoteDocument.SetMeta("body", "color", "blue") == "---\ncolor: blue\n---\nbody", "adds front matter");
        var fm = "---\ncolor: blue\ntags:\n  - a\n---\nbody";
        Check(NoteDocument.SetMeta(fm, "color", "green") == "---\ncolor: green\ntags:\n  - a\n---\nbody", "replaces a key");
        Check(NoteDocument.SetMeta(fm, "tags", "[x]") == "---\ncolor: blue\ntags: [x]\n---\nbody", "replaces a YAML list key");
        Check(NoteDocument.SetMeta(fm, "ontop", "true") == "---\ncolor: blue\ntags:\n  - a\nontop: true\n---\nbody", "adds a key");
        Check(NoteDocument.SetMeta("---\ncolor: blue\n---\nbody", "color", null) == "body", "removing the last key removes the front matter");
        Check(NoteDocument.SetMeta("body", "color", null) == "body", "removing a missing key is a no-op");

        Check(NoteDocument.WithBody("---\na: 1\n---\nold", "new") == "---\na: 1\n---\nnew", "body replaced, front matter kept");
        Check(NoteDocument.WithBody("old", "new") == "new", "body replaced without front matter");

        var c = NoteDocument.FromCapture("Ask IT about room\n- [ ] email", "orange", new[] { "jmc" }, out var title);
        Check(title == "Ask IT about room", "capture title from first line");
        Check(c == "---\ncolor: orange\ntags: [jmc]\n---\n# Ask IT about room\n- [ ] email\n", "capture text");
        NoteDocument.FromCapture("# Already a heading", null, null, out var t3);
        Check(t3 == "Already a heading", "capture keeps an existing heading");
        Check(FileNames.Clean("a/b:c?*") == "abc" && FileNames.Clean("  ") == "Note", "file names cleaned");
    }

    static void Files(string root)
    {
        var path = SafeFile.CreateNew(root, "Task note", "- [ ] A\n- [ ] B\n");
        var second = SafeFile.CreateNew(root, "Task note", "x");
        Check(Path.GetFileName(second) == "Task note 2.md", "CreateNew never overwrites");
        var rev = TextFile.Read(path).Revision;
        File.WriteAllText(path, "- [ ] inserted\n- [ ] A\n- [ ] B\n");
        Throws<NoteConflictException>(() => SafeFile.Update(path, rev, s => NoteDocument.ToggleTask(s, 1)), "stale revision is refused");
        Check(!File.ReadAllText(path).Contains("[x]"), "nothing ticked after a refused edit");
        rev = TextFile.Read(path).Revision;
        var newRev = SafeFile.Update(path, rev, s => NoteDocument.ToggleTask(s, 2));
        Check(File.ReadAllText(path).EndsWith("- [x] B\n"), "current revision ticks the right task");
        Check(newRev == TextFile.Read(path).Revision, "Update returns the new revision");
        Check(Directory.GetFiles(Path.Combine(root, SafeFile.RecoveryFolder), "*.bak").Length == 1, "previous version kept for recovery");

        var bom = Path.Combine(root, "bom.md");
        File.WriteAllBytes(bom, new byte[] { 0xEF, 0xBB, 0xBF }.Concat(System.Text.Encoding.UTF8.GetBytes("- [ ] é")).ToArray());
        SafeFile.Update(bom, null!, s => NoteDocument.ToggleTask(s, 0));
        var bytes = File.ReadAllBytes(bom);
        Check(bytes[0] == 0xEF && System.Text.Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3) == "- [x] é", "keeps the UTF-8 BOM and text");

        var moved = SafeFile.MoveToRecovery(second);
        Check(!File.Exists(second) && File.Exists(moved), "delete moves to recovery");
    }

    static void OwnWrites(string root)
    {
        var lines = new System.Collections.Generic.List<string>();
        Action<string> h = l => { lock (lines) lines.Add(l); };
        SafeFile.Diagnostic += h;
        try
        {
            var path = SafeFile.CreateNew(root, "Own note", "base");
            var r0 = TextFile.Read(path).Revision;
            Check(SafeFile.WroteRecently(path, r0), "CreateNew is remembered");
            Check(!SafeFile.WroteRecently(path, TextFile.Hash(new byte[] { 1, 2, 3 })), "other hash is not remembered");
            Check(!SafeFile.WroteRecently(path, null) && !SafeFile.WroteRecently(path, ""), "null and empty are never remembered");
            if (OperatingSystem.IsWindows()) Check(SafeFile.WroteRecently(path.ToUpperInvariant(), r0), "record is case-insensitive on the path");

            var r1 = SafeFile.Update(path, r0, t => t + "a");
            var v1 = File.ReadAllBytes(path);
            var r2 = SafeFile.Update(path, r1, t => t + "b");
            Check(File.ReadAllText(path).EndsWith("ab"), "chained updates apply in order");
            Check(SafeFile.WroteRecently(path, r1) && SafeFile.WroteRecently(path, r2), "chained revisions are remembered");

            // a stale read: the disk still holds the previous version this app wrote
            File.WriteAllBytes(path, v1);
            string r3 = "";
            try { r3 = SafeFile.Update(path, r2, t => t + "c"); Check(true, "stale own read does not throw"); }
            catch (NoteConflictException) { Check(false, "stale own read does not throw"); }
            Check(File.ReadAllText(path).EndsWith("c"), "edit applied after a stale read");
            Check(r3 == TextFile.Read(path).Revision, "stale-read update returns the file's revision");
            lock (lines) Check(lines.Any(l => l.Contains("own-stale")), "own-stale diagnostic raised");

            // a real foreign change still conflicts
            File.WriteAllText(path, "written by another program");
            Throws<NoteConflictException>(() => SafeFile.Update(path, r3, t => t + "d"), "foreign change still conflicts");
            Check(File.ReadAllText(path) == "written by another program", "foreign text left untouched");
            lock (lines) Check(lines.Any(l => l.Contains("foreign")), "foreign diagnostic raised");
        }
        finally { SafeFile.Diagnostic -= h; }
    }

    // A cloud drive can serve wrong bytes for a moment after a write: simulate it by swapping the reader.
    static readonly object flakyLock = new object();
    static string? flakyPath;
    static byte[]? flakyBytes;
    static int flakyCount;
    static DateTime flakyUntil = DateTime.MinValue;

    static void Flaky(string path, byte[]? bytes, int reads, int milliseconds = 0)
    {
        lock (flakyLock)
        {
            flakyPath = Path.GetFullPath(path); flakyBytes = bytes; flakyCount = reads;
            flakyUntil = milliseconds > 0 ? DateTime.UtcNow.AddMilliseconds(milliseconds) : DateTime.MinValue;
        }
    }

    static void FlakyReads(string root)
    {
        var real = TextFile.ReadAllBytesHook;
        var lines = new System.Collections.Generic.List<string>();
        Action<string> h = l => { lock (lines) lines.Add(l); };
        SafeFile.Diagnostic += h;
        TextFile.ReadAllBytesHook = p =>
        {
            lock (flakyLock)
            {
                if (flakyBytes != null && string.Equals(Path.GetFullPath(p), flakyPath, StringComparison.Ordinal))
                {
                    if (DateTime.UtcNow < flakyUntil) return flakyBytes;
                    if (flakyCount > 0) { flakyCount--; return flakyBytes; }
                }
            }
            return real(p);
        };
        try
        {
            var path = SafeFile.CreateNew(root, "Flaky note", "base\n");
            var r0 = TextFile.Hash(File.ReadAllBytes(path));

            // empty read right after create
            Flaky(path, new byte[0], 3);
            string r1 = "";
            try { r1 = SafeFile.Update(path, r0, t => t + "x"); Check(true, "empty reads after create do not throw"); }
            catch (NoteConflictException) { Check(false, "empty reads after create do not throw"); }
            Flaky(path, null, 0);
            Check(File.ReadAllText(path) == "base\nx", "edit applied after empty reads");
            Check(r1 == TextFile.Hash(File.ReadAllBytes(path)), "revision after empty reads is the file's hash");
            var v1 = File.ReadAllBytes(path);

            // one foreign-looking (truncated) read, then normal
            Flaky(path, v1.Take(v1.Length / 2).ToArray(), 1);
            string r2 = "";
            try { r2 = SafeFile.Update(path, r1, t => t + "y"); Check(true, "one truncated read does not throw"); }
            catch (NoteConflictException) { Check(false, "one truncated read does not throw"); }
            Flaky(path, null, 0);
            Check(File.ReadAllText(path) == "base\nxy", "nothing lost after a truncated read");

            // own memory beats a stale disk
            var atR2 = File.ReadAllText(path);
            Flaky(path, v1, 0, 3000);
            try { SafeFile.Update(path, r2, t => t + "z"); Check(true, "stale disk does not throw"); }
            catch (NoteConflictException) { Check(false, "stale disk does not throw"); }
            Flaky(path, null, 0);
            Check(File.ReadAllText(path) == atR2 + "z", "own last write is the base when the disk is stale");
            var r3 = TextFile.Hash(File.ReadAllBytes(path));

            // a real, stable foreign edit still conflicts
            File.WriteAllText(path, "written by another program");
            var clock = Stopwatch.StartNew();
            Throws<NoteConflictException>(() => SafeFile.Update(path, r3, t => t + "!"), "stable foreign edit conflicts");
            clock.Stop();
            Check(File.ReadAllText(path) == "written by another program", "stable foreign text left untouched");
            Check(clock.ElapsedMilliseconds >= 700 && clock.ElapsedMilliseconds < 4000, "foreign edit is confirmed after a short settle (" + clock.ElapsedMilliseconds + " ms)");

            lock (lines) Check(lines.Count > 0 && lines.Any(l => l.Contains("reads=")), "diagnostics report the number of reads");
        }
        finally
        {
            TextFile.ReadAllBytesHook = real;
            SafeFile.Diagnostic -= h;
            lock (flakyLock) { flakyPath = null; flakyBytes = null; flakyCount = 0; flakyUntil = DateTime.MinValue; }
        }
    }

    static void Store(string root)
    {
        var dir = Path.Combine(root, "store");
        Directory.CreateDirectory(Path.Combine(dir, "Teaching"));
        Directory.CreateDirectory(Path.Combine(dir, "Templates"));
        Directory.CreateDirectory(Path.Combine(dir, ".obsidian"));
        File.WriteAllText(Path.Combine(dir, "a.md"), "# A");
        File.WriteAllText(Path.Combine(dir, "Teaching", "b.md"), "# B");
        File.WriteAllText(Path.Combine(dir, "Templates", "t.md"), "# T");
        File.WriteAllText(Path.Combine(dir, ".obsidian", "x.md"), "# X");
        File.WriteAllText(Path.Combine(dir, "readme.txt"), "no");
        using (var s = new NoteStore(dir, true))
        {
            var keys = s.LoadAll().Select(n => n.Key).OrderBy(k => k).ToArray();
            Check(keys.SequenceEqual(new[] { "a.md", "Teaching/b.md" }), "scans notes, skips templates and dot folders");
            Check(s.LoadAll().First(n => n.Key == "Teaching/b.md").Folder == "Teaching", "folder of a note");
            Check(s.IsNotePath(Path.Combine(dir, "Teaching", "c.md")) && !s.IsNotePath(Path.Combine(dir, "Templates", "c.md")), "watcher filter");
            Check(s.PathOf("Teaching/b.md") == Path.GetFullPath(Path.Combine(dir, "Teaching", "b.md")), "key round trip");
            Check(s.FolderNames().SequenceEqual(new[] { "Teaching" }), "folder list");
        }
        using (var s = new NoteStore(dir, false))
            Check(s.LoadAll().Select(n => n.Key).SequenceEqual(new[] { "a.md" }), "top folder only when subfolders are off");
    }

    static void ReminderMaths()
    {
        var now = new DateTime(2026, 12, 5, 10, 0, 0);
        Check(Reminders.Next(new DateTime(2026, 12, 4, 9, 0, 0), "daily", now) == new DateTime(2026, 12, 6, 9, 0, 0), "daily skips past now");
        Check(Reminders.Next(new DateTime(2026, 12, 5, 9, 0, 0), "weekly", now) == new DateTime(2026, 12, 12, 9, 0, 0), "weekly");
        Check(Reminders.Next(new DateTime(2026, 12, 4, 9, 0, 0), "weekdays", now) == new DateTime(2026, 12, 7, 9, 0, 0), "weekdays skip the weekend");
        Check(Reminders.Next(new DateTime(2026, 1, 31, 9, 0, 0), "monthly", new DateTime(2026, 2, 1)) == new DateTime(2026, 2, 28, 9, 0, 0), "monthly clamps to February");
        Check(Reminders.Next(new DateTime(2026, 1, 31, 9, 0, 0), "monthly", new DateTime(2026, 3, 1)) == new DateTime(2026, 3, 31, 9, 0, 0), "monthly returns to the 31st");
        Check(Reminders.Next(now, "", now) == null, "one-off has no next");
        Check(Reminders.NormaliseRepeat("Weekday") == "weekdays" && Reminders.NormaliseRepeat("fortnightly") == "", "repeat names");
        Check(Reminders.IsDue(now.AddMinutes(-1), now) && !Reminders.IsDue(now.AddMinutes(1), now), "due check");
        Check(Reminders.ParseQuick("Send invoice @14:30 please", now, out var c1) == now.Date.AddHours(14.5) && c1 == "Send invoice please", "quick @time today");
        Check(Reminders.ParseQuick("Call @9:00", now, out _) == now.Date.AddDays(1).AddHours(9), "quick @time already passed means tomorrow");
        Check(Reminders.ParseQuick("Call @tomorrow 9:15", now, out var c2) == now.Date.AddDays(1).AddHours(9.25) && c2 == "Call", "quick @tomorrow time");
        Check(Reminders.ParseQuick("@2026-12-11 x", now, out var c3) == new DateTime(2026, 12, 11, 9, 0, 0) && c3 == "x", "quick date defaults to 9:00");
        Check(Reminders.ParseQuick("email me@host.com", now, out var c4) == null && c4 == "email me@host.com", "email addresses ignored");
        Check(Reminders.ParseQuick("at @25:00", now, out _) == null, "bad time ignored");
    }

    static void Attaching()
    {
        Check(AttachRule.Matches("figma", "Figma", "anything"), "app name, any case");
        Check(AttachRule.Matches("app:Figma.exe", "figma", ""), "app: prefix and .exe");
        Check(AttachRule.Matches("title:*DVC262*", "chrome", "DVC262 wireframes - Google Chrome"), "title wildcard");
        Check(!AttachRule.Matches("title:*DVC262*", "chrome", "Inbox"), "title mismatch");
        Check(AttachRule.Matches("notepad|title:*Kinetik*", "code", "Kinetik — Visual Studio Code"), "several rules");
        Check(!AttachRule.Matches("", "x", "y"), "empty rule matches nothing");
        Check(AttachRule.Wildcard("abc", "a?c") && !AttachRule.Wildcard("a.c", "a\\c"), "wildcards escape regex characters");
    }

    static void SnapMaths()
    {
        var work = new Box(0, 0, 1920, 1040);
        var other = new Box(100, 100, 300, 200);
        var s = Snapping.Snap(new Box(408, 110, 300, 200), new[] { other }, work, 12, 0);
        Check(s.X == 400 && s.Y == 100, "snaps beside a note and lines up tops");
        var g = Snapping.Snap(new Box(412, 300, 300, 200), new[] { other }, work, 12, 8);
        Check(g.X == 408, "snap keeps the gap");
        var e = Snapping.Snap(new Box(6, 1035 - 200, 300, 200), new Box[0], work, 12);
        Check(e.X == 0 && e.Bottom == 1040, "snaps to screen edges");
        var far = Snapping.Snap(new Box(700, 700, 300, 200), new[] { other }, work, 12);
        Check(far.X == 700 && far.Y == 700, "no snap when far away");
        Check(Snapping.Touching(other, new Box(400, 150, 300, 200)) && !Snapping.Touching(other, new Box(420, 150, 300, 200)), "touching");
        var spot = Snapping.FreeSpot(new[] { new Box(24, 24, 300, 200) }, work, 300, 200);
        Check(!spot.Overlaps(new Box(24, 24, 300, 200), 8), "free spot avoids existing notes");
    }

    static void Settings(string root)
    {
        var path = Path.Combine(root, "cfg", "layout.json");
        var layout = new Layout();
        var p = layout.For("a.md", true);
        p.X = 10;
        p.Edge = "left";
        var q = layout.For("b.md", false);
        Json.Save(path, layout);
        var back = Json.LoadOrNew<Layout>(path);
        Check(back.Notes["a.md"].X == 10 && back.Notes["a.md"].Edge == "left" && back.Notes["b.md"].Edge == "" && double.IsNaN(back.Notes["b.md"].X) && back.Notes["b.md"].Number == 2 && back.NextNumber == 3, "layout round trip with NaN");
        Check(back.Notes.ContainsKey("A.MD"), "layout keys ignore case");
        back.Rename("a.md", "c.md");
        Check(back.Notes.ContainsKey("c.md") && !back.Notes.ContainsKey("a.md"), "rename keeps the place");
        File.WriteAllText(path, "{ broken");
        Check(Json.LoadOrNew<Layout>(path).Notes.Count == 0 && Directory.GetFiles(Path.GetDirectoryName(path)!, "*.unreadable-*").Length == 1, "unreadable file is kept aside");
        var sd = NoteDocument.Parse("---\ncolor: \"#12AB34\"\nbg: teal\nfont: Georgia\n---\n# T\n", "T");
        Check(sd.Color == "#12ab34" && sd.Bg == "teal" && sd.Font == "Georgia", "colour, background and font parse");
        Check(NoteDocument.Parse("---\ncolor: nope\nbg: nope\n---\nx", "T").Color == null, "bad colours ignored");
        var st = new AppSettings { Theme = "Neon", SnapDistance = 500, DefaultColour = "nope" };
        st.Sanitize();
        Check(st.Theme == "Runner dark" && st.SnapDistance == 60 && st.DefaultColour == "white", "settings sanitised");
    }

    // Kinetik Notes Portable: everything hangs off the app folder, and the notes folder is kept as typed.
    static void PortablePaths(string root)
    {
        char sep = Path.DirectorySeparatorChar;
        var app = Path.Combine(root, "drive1", "Apps", "KN");
        var moved = Path.Combine(root, "drive2", "Somewhere", "Else", "KN");

        // The app folder comes from the exe's own path, with the base directory as the fallback.
        Check(Portable.AppFolder(Path.Combine(app, "KinetikNotesPortable.exe"), "unused") == app, "app folder is the exe's folder");
        Check(Portable.AppFolder(null, app + sep) == app, "app folder falls back to the base directory");
        Check(Portable.AppFolder("", app) == app, "empty process path falls back");
        Check(Portable.DataFolder(app) == Path.Combine(app, "Data"), "data folder is Data inside the app folder");

        // Relative folders are taken from the app folder.
        Check(Portable.ResolveNotesFolder(app, "Notes") == Path.Combine(app, "Notes"), "relative folder resolves from the app folder");
        Check(Portable.ResolveNotesFolder(app, "") == Path.Combine(app, "Notes"), "blank folder means Notes");
        Check(Portable.ResolveNotesFolder(app, "  Notes  ") == Path.Combine(app, "Notes"), "folder is trimmed");
        Check(Portable.ResolveNotesFolder(app, ".." + sep + "MyNotes") == Path.Combine(root, "drive1", "Apps", "MyNotes"), "parent-relative folder resolves");
        Check(Portable.ResolveNotesFolder(moved, "Notes") == Path.Combine(moved, "Notes"), "relative folder follows the app folder when it moves");

        // Absolute folders are used as they are, wherever the app folder is.
        var abs = Path.Combine(root, "elsewhere", "notes");
        Check(Portable.ResolveNotesFolder(app, abs) == abs && Portable.ResolveNotesFolder(moved, abs) == abs, "absolute folder passes through");
        if (OperatingSystem.IsWindows())
        {
            Check(Portable.ResolveNotesFolder(@"D:\Apps\KN", @".\Notes") == @"D:\Apps\KN\Notes", "dot-relative folder (Windows)");
            Check(Portable.ResolveNotesFolder(@"D:\Apps\KN", @"..\..\Documents\Notes") == @"D:\Documents\Notes", "two levels up (Windows)");
            Check(Portable.ResolveNotesFolder(@"D:\Apps\KN", @"C:\folder\another-folder\notes") == @"C:\folder\another-folder\notes", "drive path passes through (Windows)");
            Check(Portable.ResolveNotesFolder(@"D:\Apps\KN", @"\\server\share\notes") == @"\\server\share\notes", "UNC path passes through (Windows)");
            Check(Portable.ResolveNotesFolder(@"D:\Apps\KN", "Notes") == @"D:\Apps\KN\Notes" && Portable.ResolveNotesFolder(@"E:\Other\KN", "Notes") == @"E:\Other\KN\Notes", "relative folder on two drives (Windows)");
            Check(Portable.AppFolder(@"D:\KinetikNotesPortable.exe", "unused") == @"D:\", "app folder at a drive root keeps its slash (Windows)");
        }

        // Environment variables are filled in; unknown ones are caught, not treated as a folder name.
        Environment.SetEnvironmentVariable("KN_TEST_HOME", abs);
        Environment.SetEnvironmentVariable("KN_TEST_MISSING_VARIABLE", null);
        Check(Portable.ResolveNotesFolder(app, "%KN_TEST_HOME%" + sep + "Sub") == Path.Combine(abs, "Sub"), "environment variable resolves");
        Check(!Portable.HasUnknownVariable("%KN_TEST_HOME%" + sep + "Sub"), "known variable is not flagged");
        Check(Portable.HasUnknownVariable("%KN_TEST_MISSING_VARIABLE%" + sep + "Notes"), "unknown variable is flagged");
        Check(!Portable.HasUnknownVariable("Notes 100%"), "a lone percent sign is not a variable");
        Check(!Portable.TryReach(app, "%KN_TEST_MISSING_VARIABLE%" + sep + "Notes", out _, out var why) && why.Length > 0 && !Directory.Exists(app), "unknown variable is unreachable and creates nothing");

        // A missing folder that can be reached is made.
        Check(Portable.TryReach(app, "Notes", out var made, out _) && made == Path.Combine(app, "Notes") && Directory.Exists(made), "missing notes folder is created");
        Check(Portable.TryReach(app, abs, out var madeAbs, out _) && madeAbs == abs && Directory.Exists(abs), "missing absolute folder is created");

        // The layout file name comes from the folder as typed plus the computer, never from where it points.
        var name = Portable.LayoutFileName("Notes", "PC-ONE");
        Check(name.StartsWith("layout-") && name.EndsWith("-PC-ONE.json") && name.Length == "layout-".Length + 12 + "-PC-ONE.json".Length, "layout file name shape (" + name + ")");
        Check(Portable.LayoutFileName(".\\Notes\\", "pc-one") == name && Portable.LayoutFileName("notes/", "PC-ONE") == name && Portable.LayoutFileName(" NOTES ", "PC-ONE") == name, "layout name ignores case, separators and a leading dot");
        Check(Portable.LayoutFileName("", "PC-ONE") == name, "blank folder shares the Notes layout");
        Check(Portable.LayoutFileName("Notes", "PC-TWO") != name, "each computer has its own layout");
        Check(Portable.LayoutFileName("..\\MyNotes", "PC-ONE") != name, "each configured folder has its own layout");
        Check(Portable.LayoutFileName("..\\MyNotes", "PC-ONE") == Portable.LayoutFileName("../MyNotes/", "PC-ONE"), "parent-relative layout name is stable");
        Check(Portable.LayoutFileName("Notes", "bad name:*?") == Portable.LayoutFileName("Notes", "BAD_NAME___") && Portable.LayoutFileName("Notes", "").EndsWith("-PC.json"), "computer name is made safe for a file name");
        // Moving the whole app folder: the notes folder moves with it, the layout file name does not change.
        Check(Portable.ResolveNotesFolder(app, "Notes") != Portable.ResolveNotesFolder(moved, "Notes")
            && Path.Combine(Portable.DataFolder(app), Portable.LayoutFileName("Notes", "PC-ONE")).Substring(app.Length) == Path.Combine(Portable.DataFolder(moved), Portable.LayoutFileName("Notes", "PC-ONE")).Substring(moved.Length),
            "layout file keeps its name and place inside the app folder when the app folder moves");

        // The layout itself survives the move: saved under one app folder, copied, loaded under the other.
        var layout = new Layout { Folder = "Notes" };
        var place = layout.For("Welcome.md", true);
        place.X = 321; place.Y = 234; place.W = 280; place.H = 190; place.Rolled = true; place.Edge = "right"; place.Group = "g1";
        layout.For("Hidden.md", false);
        var before = Path.Combine(Portable.DataFolder(app), Portable.LayoutFileName("Notes", "PC-ONE"));
        Json.Save(before, layout);
        var after = Path.Combine(Portable.DataFolder(moved), Portable.LayoutFileName("Notes", "PC-ONE"));
        Directory.CreateDirectory(Path.GetDirectoryName(after)!);
        File.Copy(before, after);
        var kept = Json.LoadOrNew<Layout>(after);
        var k = kept.Notes["Welcome.md"];
        Check(k.X == 321 && k.Y == 234 && k.W == 280 && k.H == 190 && k.Rolled && k.Edge == "right" && k.Group == "g1" && k.Visible && k.Number == 1
            && !kept.Notes["Hidden.md"].Visible && kept.NextNumber == 3 && kept.Folder == "Notes", "layout survives moving the app folder");

        // Settings: JSON beside nothing else, the folder kept exactly as typed through save and reload.
        var cfg = Path.Combine(Portable.DataFolder(app), "settings.json");
        Check(new AppSettings().Folder == "Notes" && Json.LoadOrNew<AppSettings>(cfg).Folder == "Notes", "default folder is Notes");
        var typed = ".." + "\\" + ".." + "\\" + "Documents" + "\\" + "Notes";
        var template = "# New note\n\n- [ ] \\ \"quoted\" \ttab\r\n%VAR% ünï";
        var st = new AppSettings { Folder = typed, Template = template, Theme = "Signal light", Opacity = 80 };
        for (int i = 0; i < 3; i++)
        {
            st.Sanitize();
            Json.Save(cfg, st);
            st = Json.LoadOrNew<AppSettings>(cfg);
            _ = Portable.ResolveNotesFolder(app, st.Folder);   // resolving must never change what is stored
        }
        Check(st.Folder == typed, "relative folder is kept as typed across save and reload (" + st.Folder + ")");
        Check(st.Template == template, "multi-line template round trips");
        Check(st.Theme == "Signal light" && st.Opacity == 80, "other settings round trip");
        var text = File.ReadAllText(cfg);
        Check(!text.Contains("drive1") && !text.Contains("StartWithWindows") && !text.Contains("Migrated2x"), "settings file holds no resolved path and no removed settings");
        Check(!File.Exists(cfg + ".tmp"), "settings are written through a temp file that is gone afterwards");
        foreach (var f in new[] { "%OneDriveConsumer%\\Documents\\Notes", "C:\\folder1\\folder2\\Notes", "\\\\server\\share\\notes", ".\\Notes", "Notes" })
        {
            Json.Save(cfg, new AppSettings { Folder = f });
            var again = Json.LoadOrNew<AppSettings>(cfg);
            again.Sanitize();
            Check(again.Folder == f, "folder kept as typed: " + f);
        }
        // A settings file from the stock app (extra keys) still loads; the removed keys are simply dropped.
        File.WriteAllText(cfg, "{ \"Folder\": \"Notes\", \"StartWithWindows\": true, \"Migrated2x\": true, \"Theme\": \"Runner cyan\" }");
        var old = Json.LoadOrNew<AppSettings>(cfg);
        Check(old.Folder == "Notes" && old.Theme == "Runner cyan", "stock settings file loads");
        var blank = new AppSettings { Folder = "   " };
        blank.Sanitize();
        Check(blank.Folder == "Notes", "blank folder becomes Notes");
    }

    static void NameTemplates()
    {
        var now = new DateTime(2026, 12, 14, 14, 9, 25);
        Check(NameTemplate.Expand(NameTemplate.Default, now, "Anything", "IT-18688-DIR", "paul") == "2026-12-14_140925_IT-18688-DIR", "default name pattern");
        Check(NameTemplate.Expand("$Y-$M-$D_$H$N$S", new DateTime(2026, 1, 2, 3, 4, 5), null, "pc", "u") == "2026-01-02_030405", "date and time are zero padded");
        Check(NameTemplate.Expand("$T", now, "  My title ", "pc", "u") == "My title", "$T gives the trimmed title");
        Check(NameTemplate.Expand(null, now, "Title", "pc", "u") == "Title" && NameTemplate.Expand("   ", now, "Title", "pc", "u") == "Title", "blank template gives the title");
        Check(NameTemplate.Expand("", now, "", "pc", "u") == "New note" && NameTemplate.Expand(null, now, null, "pc", "u") == "New note", "blank template and title gives New note");
        Check(NameTemplate.Expand("%USERNAME%-x", now, "t", "pc", "paul") == "paul-x", "%USERNAME%");
        Check(NameTemplate.Expand("%computername%", now, "t", "PC-1", "u") == "PC-1", "variable names ignore case");
        Environment.SetEnvironmentVariable("KN_TEST_NO_SUCH_VAR", null);
        Check(NameTemplate.Expand("a%KN_TEST_NO_SUCH_VAR%b", now, "t", "pc", "u") == "ab", "unknown variable is removed");
        Environment.SetEnvironmentVariable("KN_TEST_NAME_VAR", "custom");
        Check(NameTemplate.Expand("a-%KN_TEST_NAME_VAR%-b", now, "t", "pc", "u") == "a-custom-b", "defined variable is used");
        Environment.SetEnvironmentVariable("KN_TEST_NAME_VAR", null);
        Check(NameTemplate.Expand("a$$b", now, "t", "pc", "u") == "a$b", "$$ is a dollar sign");
        Check(NameTemplate.Expand("$T-$M", now, "cost $Y %USERNAME%", "pc", "paul") == "cost $Y %USERNAME%-12", "substituted text is not expanded again");
        Check(NameTemplate.Expand("$T", now, "a/b:c?", "pc", "u") == "abc", "invalid file name characters are stripped");
        Check(NameTemplate.Expand("100% $T $", now, "x", "pc", "u") == "100% x $", "a lone % and a trailing $ survive");
        Check(NameTemplate.Expand("$Q$T", now, "x", "pc", "u") == "$Qx", "$ before another letter is kept");
        Check(NameTemplate.Expand("$T", now, new string('a', 120), "pc", "u").Length == 80, "long names are capped at 80");
    }

    static void Hotkeys(string root)
    {
        HotkeySpec? h;
        Check(HotkeySpec.TryParse("Ctrl+Alt+N", out h) && h != null && h.Modifiers == (HotkeySpec.ModControl | HotkeySpec.ModAlt) && h.Modifiers == 3 && h.VirtualKey == 0x4E && h.ToString() == "Ctrl+Alt+N", "parse Ctrl+Alt+N");
        Check(HotkeySpec.TryParse(" alt + ctrl+n ", out h) && h != null && h.ToString() == "Ctrl+Alt+N", "parse is tolerant and canonicalises");
        Check(HotkeySpec.TryParse("Ctrl+Alt+Space", out h) && h != null && h.VirtualKey == 0x20 && h.KeyName == "Space", "Space key");
        Check(HotkeySpec.TryParse("F7", out h) && h != null && h.Modifiers == 0 && h.VirtualKey == 0x76, "function key alone");
        Check(HotkeySpec.TryParse("Shift+F7", out h) && h != null && h.Modifiers == HotkeySpec.ModShift && h.Shift && !h.Ctrl, "Shift with a function key");
        foreach (var bad in new string?[] { "Shift+A", "A", "", "   ", null, "Ctrl+", "Ctrl+Alt", "Ctrl+Nope", "N+Ctrl", "Ctrl+Esc", "Ctrl+A+B" })
            Check(!HotkeySpec.TryParse(bad, out h) && h == null, "rejects " + (bad ?? "null"));
        Check(HotkeySpec.TryParse("Win+Shift+S", out h) && h != null && h.ToString() == "Shift+Win+S" && h.Modifiers == 12, "modifier order and value");
        Check(HotkeySpec.TryParse("Control+Ctl+Windows+A", out h) && h != null && h.ToString() == "Ctrl+Win+A", "modifier aliases and duplicates");
        Check(HotkeySpec.TryParse("ctrl+pgup", out h) && h != null && h.ToString() == "Ctrl+PageUp" && h.VirtualKey == 0x21, "PgUp alias");
        Check(HotkeySpec.TryParse("ctrl+pgdn", out h) && h != null && h.ToString() == "Ctrl+PageDown", "PgDn alias");
        Check(HotkeySpec.TryParse("Ctrl+Del", out h) && h != null && h.ToString() == "Ctrl+Delete", "Del alias");
        Check(HotkeySpec.TryParse("Ctrl+Ins", out h) && h != null && h.ToString() == "Ctrl+Insert", "Ins alias");
        Check(HotkeySpec.TryParse("Alt+Return", out h) && h != null && h.ToString() == "Alt+Enter" && h.VirtualKey == 0x0D, "Return alias");
        Check(HotkeySpec.TryParse("Alt+Spacebar", out h) && h != null && h.ToString() == "Alt+Space", "Spacebar alias");
        Check(HotkeySpec.TryCreate(0x4C, true, true, false, false, out h) && h != null && h.ToString() == "Ctrl+Alt+L", "TryCreate");
        Check(!HotkeySpec.TryCreate(0x10, true, true, false, false, out h) && h == null, "Shift itself is not a key");
        Check(!HotkeySpec.TryCreate(0x1B, true, true, false, false, out h) && h == null, "Esc is not supported");
        Check(!HotkeySpec.TryCreate(0x4C, false, false, true, false, out h) && h == null, "TryCreate needs Ctrl, Alt or Win");
        foreach (var text in new[] { "Ctrl+Alt+N", "F24", "Ctrl+Num5", "Alt+Left", "Ctrl+Shift+Win+Alt+Z", "Ctrl+0", "Shift+F1", "Win+PrintScreen", "Ctrl+Backspace" })
        {
            HotkeySpec? a, b;
            bool ok = HotkeySpec.TryParse(text, out a) && a != null && HotkeySpec.TryParse(a.ToString(), out b) && b != null && a.Equals(b) && b.ToString() == a.ToString();
            Check(ok, "round trip " + text);
        }

        var s = new AppSettings();
        Check(s.ShowHideKeys == "Ctrl+Alt+N" && s.QuickNoteKeys == "Ctrl+Alt+Space" && s.LibraryKeys == "Ctrl+Alt+L" && s.NoteName == NameTemplate.Default, "settings defaults for keys and note name");
        s.ShowHideKeys = "garbage"; s.NoteName = "  ";
        s.Sanitize();
        Check(s.ShowHideKeys == AppSettings.DefaultShowHideKeys && s.NoteName == NameTemplate.Default, "bad keys and blank note name reset");
        s.ShowHideKeys = " alt+ctrl+f8 ";
        s.Sanitize();
        Check(s.ShowHideKeys == "Ctrl+Alt+F8", "keys are stored in canonical form");

        var path = Path.Combine(root, "keys", "settings.json");
        Json.Save(path, new AppSettings { NoteName = "$T $Y", ShowHideKeys = "Ctrl+Shift+F9", QuickNoteKeys = "Win+Q", LibraryKeys = "Alt+F2" });
        var back = Json.LoadOrNew<AppSettings>(path);
        back.Sanitize();
        Check(back.NoteName == "$T $Y" && back.ShowHideKeys == "Ctrl+Shift+F9" && back.QuickNoteKeys == "Win+Q" && back.LibraryKeys == "Alt+F2", "note name and keys round trip");

        var n = new AppSettings();
        Check(n.NewNoteHotkey && n.NewNoteKeys == "Ctrl+Alt+M" && AppSettings.DefaultNewNoteKeys == "Ctrl+Alt+M", "new note hotkey defaults");
        n.NewNoteKeys = "garbage";
        n.Sanitize();
        Check(n.NewNoteKeys == AppSettings.DefaultNewNoteKeys, "bad new note keys reset");
        n.NewNoteKeys = "alt+n";
        n.Sanitize();
        Check(n.NewNoteKeys == "Alt+N", "new note keys are canonicalised");
        var npath = Path.Combine(root, "newkeys", "settings.json");
        Json.Save(npath, new AppSettings { NewNoteHotkey = false, NewNoteKeys = "Alt+N" });
        var nback = Json.LoadOrNew<AppSettings>(npath);
        nback.Sanitize();
        Check(!nback.NewNoteHotkey && nback.NewNoteKeys == "Alt+N", "new note hotkey round trip");
        Check(AppSettings.ThemeNames.Contains("Runner cool"), "Runner cool is a theme name");
        var cool = new AppSettings { Theme = "Runner cool" };
        cool.Sanitize();
        Check(cool.Theme == "Runner cool", "Runner cool survives Sanitize");
        cool.Theme = "runner COOL";
        cool.Sanitize();
        Check(cool.Theme != "Runner dark", "Runner cool is matched ignoring case");
    }
}
