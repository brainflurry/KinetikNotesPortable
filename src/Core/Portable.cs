using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace KinetikNotes.Core
{
    /// <summary>
    /// Where Kinetik Notes Portable keeps things. Everything hangs off the app folder (the folder that holds
    /// the exe): settings, layouts and the log live in its Data subfolder, and a relative notes folder is
    /// resolved from it. Nothing here touches AppData, Documents or the registry.
    /// </summary>
    public static class Portable
    {
        public const string DataFolderName = "Data";
        public const string DefaultNotesFolder = "Notes";

        /// <summary>The folder that holds the exe. Falls back to the base directory when the process path is unknown.</summary>
        public static string AppFolder(string? processPath, string baseDirectory)
        {
            string? dir = null;
            if (!string.IsNullOrWhiteSpace(processPath))
            {
                try { dir = Path.GetDirectoryName(Path.GetFullPath(processPath)); }
                catch (ArgumentException) { }
                catch (NotSupportedException) { }
                catch (PathTooLongException) { }
            }
            if (string.IsNullOrEmpty(dir)) dir = baseDirectory;
            return TrimEnd(dir);
        }

        public static string DataFolder(string appFolder) => Path.Combine(appFolder, DataFolderName);

        /// <summary>The configured folder with environment variables filled in. Unknown variables are left as %NAME%.</summary>
        public static string Expand(string? configured) => Environment.ExpandEnvironmentVariables((configured ?? "").Trim());

        static readonly Regex Variable = new Regex("%[^%\\\\/:*?\"<>|]+%", RegexOptions.Compiled);

        /// <summary>True when the configured folder names an environment variable this machine doesn't define.</summary>
        public static bool HasUnknownVariable(string? configured) => Variable.IsMatch(Expand(configured));

        /// <summary>
        /// The notes folder on this machine: environment variables are filled in, a fully qualified path
        /// (C:\..., \\server\share\...) is used as it is, and anything else is taken from the app folder.
        /// </summary>
        public static string ResolveNotesFolder(string appFolder, string? configured)
        {
            var expanded = Expand(configured);
            if (expanded.Length == 0) expanded = DefaultNotesFolder;
            return Path.IsPathFullyQualified(expanded) ? Path.GetFullPath(expanded) : Path.GetFullPath(Path.Combine(appFolder, expanded));
        }

        /// <summary>
        /// The configured folder as written, tidied only enough that the same setting always gives the same key:
        /// trimmed, one kind of separator, no leading ".\", no trailing separator, upper case. It is never
        /// resolved, so moving the app folder to another drive or path doesn't change it.
        /// </summary>
        public static string LayoutKey(string? configured)
        {
            var s = (configured ?? "").Trim().Replace('/', '\\');
            while (s.StartsWith(".\\", StringComparison.Ordinal)) s = s.Substring(2);
            s = s.TrimEnd('\\');
            if (s.Length == 0 || s == ".") s = DefaultNotesFolder;
            return s.ToUpperInvariant();
        }

        /// <summary>One layout file for each configured folder on each computer: layout-&lt;folder hash&gt;-&lt;COMPUTER&gt;.json.</summary>
        public static string LayoutFileName(string? configured, string? machineName)
        {
            var hash = TextFile.Hash(Encoding.UTF8.GetBytes(LayoutKey(configured))).Substring(0, 12);
            return "layout-" + hash + "-" + SafeName(machineName) + ".json";
        }

        /// <summary>Makes the notes folder if it can. False, with the reason, when it can't be reached.</summary>
        public static bool TryReach(string appFolder, string? configured, out string resolved, out string problem)
        {
            resolved = "";
            problem = "";
            if (HasUnknownVariable(configured))
            {
                resolved = Expand(configured);
                problem = "It uses an environment variable that isn't set on this computer.";
                return false;
            }
            try
            {
                resolved = ResolveNotesFolder(appFolder, configured);
                Directory.CreateDirectory(resolved);
                if (Directory.Exists(resolved)) return true;
                problem = "The folder couldn't be created.";
            }
            catch (IOException ex) { problem = ex.Message; }
            catch (UnauthorizedAccessException ex) { problem = ex.Message; }
            catch (ArgumentException ex) { problem = ex.Message; }
            catch (NotSupportedException ex) { problem = ex.Message; }
            catch (System.Security.SecurityException ex) { problem = ex.Message; }
            if (resolved.Length == 0) resolved = Expand(configured);
            return false;
        }

        static string SafeName(string? name)
        {
            var sb = new StringBuilder();
            foreach (var c in (name ?? "").Trim().ToUpperInvariant())
                sb.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
            return sb.Length == 0 ? "PC" : sb.ToString();
        }

        static string TrimEnd(string dir)
        {
            var root = Path.GetPathRoot(dir);
            if (!string.IsNullOrEmpty(root) && dir.Length <= root.Length) return dir;
            return dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
    }
}
