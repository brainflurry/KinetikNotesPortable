using System;
using System.Globalization;
using System.Text;

namespace KinetikNotes.Core
{
    /// <summary>The file name pattern for new notes.</summary>
    public static class NameTemplate
    {
        public const string Default = "$Y-$M-$D_$H$N$S_%COMPUTERNAME%";

        const string BadNameChars = "\\/:*?\"<>|";

        /// <summary>
        /// The file name (without ".md") for a new note. $Y $M $D $H $N $S are the date and time, $T is the title,
        /// $$ is a dollar sign, %COMPUTERNAME% and %USERNAME% are the machine and user, and any other %NAME% is an
        /// environment variable (removed when it is not set). Text that is substituted in is never expanded again.
        /// </summary>
        public static string Expand(string? template, DateTime now, string? title, string? machineName, string? userName)
        {
            var t = (title ?? "").Trim();
            if (string.IsNullOrWhiteSpace(template)) template = "$T";
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            int i = 0;
            while (i < template.Length)
            {
                char c = template[i];
                if (c == '$' && i + 1 < template.Length)
                {
                    char n = template[i + 1];
                    string? rep = null;
                    switch (n)
                    {
                        case 'Y': rep = now.Year.ToString("0000", inv); break;
                        case 'M': rep = now.Month.ToString("00", inv); break;
                        case 'D': rep = now.Day.ToString("00", inv); break;
                        case 'H': rep = now.Hour.ToString("00", inv); break;
                        case 'N': rep = now.Minute.ToString("00", inv); break;
                        case 'S': rep = now.Second.ToString("00", inv); break;
                        case 'T': rep = t; break;
                        case '$': rep = "$"; break;
                    }
                    if (rep != null) { sb.Append(rep); i += 2; continue; }
                    sb.Append(c); i++;
                    continue;
                }
                if (c == '%')
                {
                    int j = template.IndexOf('%', i + 1);
                    if (j > i + 1)
                    {
                        var name = template.Substring(i + 1, j - i - 1);
                        if (name.IndexOfAny(BadNameChars.ToCharArray()) < 0)
                        {
                            if (name.Equals("COMPUTERNAME", StringComparison.OrdinalIgnoreCase)) sb.Append(machineName ?? "");
                            else if (name.Equals("USERNAME", StringComparison.OrdinalIgnoreCase)) sb.Append(userName ?? "");
                            else
                            {
                                var v = Environment.GetEnvironmentVariable(name);
                                if (!string.IsNullOrEmpty(v)) sb.Append(v);
                            }
                            i = j + 1;
                            continue;
                        }
                    }
                }
                sb.Append(c); i++;
            }
            var text = sb.ToString();
            if (string.IsNullOrWhiteSpace(text)) text = t;
            if (string.IsNullOrWhiteSpace(text)) text = "New note";
            return FileNames.Clean(text);
        }
    }
}
