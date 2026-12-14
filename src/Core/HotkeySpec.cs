using System;
using System.Collections.Generic;

namespace KinetikNotes.Core
{
    /// <summary>A global hotkey such as "Ctrl+Alt+N", as stored in the settings.</summary>
    public sealed class HotkeySpec : IEquatable<HotkeySpec>
    {
        public const uint ModAlt = 0x0001, ModControl = 0x0002, ModShift = 0x0004, ModWin = 0x0008;   // RegisterHotKey values

        public bool Ctrl { get; }
        public bool Alt { get; }
        public bool Shift { get; }
        public bool Win { get; }
        /// <summary>Windows virtual-key code.</summary>
        public uint VirtualKey { get; }
        /// <summary>Canonical name, e.g. "N", "Space", "F7".</summary>
        public string KeyName { get; }

        /// <summary>The modifiers as RegisterHotKey expects them (OR of the Mod* constants).</summary>
        public uint Modifiers => (Ctrl ? ModControl : 0u) | (Alt ? ModAlt : 0u) | (Shift ? ModShift : 0u) | (Win ? ModWin : 0u);

        HotkeySpec(uint vk, string name, bool ctrl, bool alt, bool shift, bool win)
        {
            VirtualKey = vk; KeyName = name; Ctrl = ctrl; Alt = alt; Shift = shift; Win = win;
        }

        /// <summary>Canonical text: modifiers in the order Ctrl, Alt, Shift, Win, then the key, joined by "+".</summary>
        public override string ToString()
        {
            var s = "";
            if (Ctrl) s += "Ctrl+";
            if (Alt) s += "Alt+";
            if (Shift) s += "Shift+";
            if (Win) s += "Win+";
            return s + KeyName;
        }

        public bool Equals(HotkeySpec? other) => other != null && other.VirtualKey == VirtualKey && other.Modifiers == Modifiers;
        public override bool Equals(object? obj) => Equals(obj as HotkeySpec);
        public override int GetHashCode() => (int)(VirtualKey * 31 + Modifiers);

        static readonly Dictionary<uint, string> NameOf = new Dictionary<uint, string>();
        static readonly Dictionary<string, uint> CodeOf = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);

        static void Add(string name, uint vk) { NameOf[vk] = name; CodeOf[name] = vk; }

        static HotkeySpec()
        {
            for (uint c = 0x41; c <= 0x5A; c++) Add(((char)c).ToString(), c);
            for (uint c = 0x30; c <= 0x39; c++) Add(((char)c).ToString(), c);
            for (uint i = 1; i <= 24; i++) Add("F" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), 0x70 + i - 1);
            for (uint i = 0; i <= 9; i++) Add("Num" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), 0x60 + i);
            Add("Space", 0x20); Add("Tab", 0x09); Add("Enter", 0x0D); Add("Backspace", 0x08);
            Add("Insert", 0x2D); Add("Delete", 0x2E); Add("Home", 0x24); Add("End", 0x23);
            Add("PageUp", 0x21); Add("PageDown", 0x22);
            Add("Left", 0x25); Add("Up", 0x26); Add("Right", 0x27); Add("Down", 0x28);
            Add("Pause", 0x13); Add("PrintScreen", 0x2C);
            // Aliases accepted when parsing (they never come back out).
            CodeOf["Return"] = 0x0D; CodeOf["PgUp"] = 0x21; CodeOf["PgDn"] = 0x22;
            CodeOf["Del"] = 0x2E; CodeOf["Ins"] = 0x2D; CodeOf["Spacebar"] = 0x20;
        }

        static bool IsFunctionKey(uint vk) => vk >= 0x70 && vk <= 0x87;

        /// <summary>Builds a hotkey from a virtual-key code and modifiers; false if the key is unsupported or the combination is not allowed.</summary>
        public static bool TryCreate(uint virtualKey, bool ctrl, bool alt, bool shift, bool win, out HotkeySpec? spec)
        {
            spec = null;
            if (!NameOf.TryGetValue(virtualKey, out var name)) return false;
            if (!(ctrl || alt || win) && !IsFunctionKey(virtualKey)) return false;
            spec = new HotkeySpec(virtualKey, name, ctrl, alt, shift, win);
            return true;
        }

        /// <summary>Reads text such as "Ctrl+Alt+N" (any case, spaces allowed around the plus signs).</summary>
        public static bool TryParse(string? text, out HotkeySpec? spec)
        {
            spec = null;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var parts = text.Split('+');
            bool ctrl = false, alt = false, shift = false, win = false;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                var p = parts[i].Trim();
                if (p.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || p.Equals("Control", StringComparison.OrdinalIgnoreCase) || p.Equals("Ctl", StringComparison.OrdinalIgnoreCase)) ctrl = true;
                else if (p.Equals("Alt", StringComparison.OrdinalIgnoreCase)) alt = true;
                else if (p.Equals("Shift", StringComparison.OrdinalIgnoreCase)) shift = true;
                else if (p.Equals("Win", StringComparison.OrdinalIgnoreCase) || p.Equals("Windows", StringComparison.OrdinalIgnoreCase)) win = true;
                else return false;
            }
            var key = parts[parts.Length - 1].Trim();
            if (key.Length == 0 || !CodeOf.TryGetValue(key, out var vk)) return false;
            return TryCreate(vk, ctrl, alt, shift, win, out spec);
        }
    }
}
