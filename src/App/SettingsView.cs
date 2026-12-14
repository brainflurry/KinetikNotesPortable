using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using KinetikNotes.Core;

namespace KinetikNotes
{
    /// <summary>The Settings page of the library window. Changes apply straight away.</summary>
    static class SettingsView
    {
        public static void Build(StackPanel panel, NoteManager mgr, Window owner)
        {
            panel.Children.Clear();
            // Work on a copy, then hand it to the manager so it can tell what changed.
            var s = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(mgr.Settings))!;
            void Apply(bool folderChanged = false)
            {
                mgr.ApplySettings(JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(s))!, folderChanged);
            }

            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            head.Children.Add(new TextBlock { Text = "SETTINGS", Style = Ui.S("Condensed"), FontFamily = (FontFamily)Application.Current.FindResource("DisplayFont"), FontSize = 40, VerticalAlignment = VerticalAlignment.Bottom });
            panel.Children.Add(head);
            panel.Children.Add(new Border { Height = 4, Background = Ui.R("Ink"), Margin = new Thickness(0, 0, 0, 8) });

            // Notes folder
            Section(panel, "01", "Notes folder", "Each note is a Markdown file here. Type a folder relative to the program (Notes, ..\\MyNotes), a full path (C:\\folder\\notes, \\\\server\\share\\notes), or use variables (%OneDriveConsumer%\\Notes). It is saved exactly as typed.");
            var folderBox = Ui.Text(s.Folder);
            folderBox.FontFamily = (FontFamily)Application.Current.FindResource("CodeFont");
            folderBox.VerticalAlignment = VerticalAlignment.Center;
            folderBox.Margin = new Thickness(0, 0, 12, 0);
            System.Windows.Automation.AutomationProperties.SetName(folderBox, "Notes folder");
            var preview = new TextBlock { Style = Ui.S("Mono"), Foreground = Ui.R("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
            void ShowPreview(string configured, string? problem = null)
            {
                string resolved;
                try { resolved = Portable.HasUnknownVariable(configured) ? Portable.Expand(configured) : App.ResolveNotes(configured); }
                catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is IOException) { resolved = configured; problem ??= ex.Message; }
                preview.Text = problem == null ? "Points to: " + resolved : "Can't use " + resolved + ". " + problem + " Still using: " + mgr.Root;
                preview.Foreground = Ui.R(problem == null ? "Muted" : "AccentText");
            }
            void CommitFolder(string typed)
            {
                typed = typed.Trim();
                if (typed.Length == 0) typed = Portable.DefaultNotesFolder;
                if (typed == s.Folder) { folderBox.Text = s.Folder; ShowPreview(s.Folder); return; }
                // Only switch once the new folder can be reached; otherwise keep the old one and say why.
                if (!Portable.TryReach(App.AppFolder, typed, out _, out var problem)) { ShowPreview(typed, problem); return; }
                s.Folder = typed; folderBox.Text = typed;
                Apply(true);
                ShowPreview(typed);
            }
            folderBox.LostKeyboardFocus += (o, e) => CommitFolder(folderBox.Text);
            folderBox.KeyDown += (o, e) => { if (e.Key == System.Windows.Input.Key.Enter) { CommitFolder(folderBox.Text); e.Handled = true; } };
            var folderRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var change = Ui.Button("Browse…", () =>
            {
                var f = App.AskForFolder(mgr.Root);
                if (f == null) return;
                folderBox.Text = f;
                CommitFolder(f);
            });
            DockPanel.SetDock(change, Dock.Right);
            folderRow.Children.Add(change);
            folderRow.Children.Add(folderBox);
            panel.Children.Add(folderRow);
            panel.Children.Add(preview);
            ShowPreview(s.Folder);
            panel.Children.Add(Row(Ui.Check("Include subfolders (they appear as folders in the library)", s.Subfolders, v => { s.Subfolders = v; Apply(true); })));

            // Look
            Section(panel, "02", "Look", "The Signal and Runner themes from Kinetik Stats. A solid block of the theme colour always means “due now”.");
            panel.Children.Add(Ui.Mono("Theme"));
            var themes = Ui.Choices(Themes.All.Select(t => (t.Name, t.Name)), Themes.Get(s.Theme).Name, v => { s.Theme = v; Apply(); Build(panel, mgr, owner); });
            themes.Margin = new Thickness(0, 4, 0, 10);
            panel.Children.Add(themes);
            panel.Children.Add(Ui.Mono("Colour for new notes"));
            var colours = Ui.Choices(NoteDocument.Colours.Select(c => (c, Palette.Label(c))), s.DefaultColour, v => { s.DefaultColour = v; Apply(); });
            colours.Margin = new Thickness(0, 4, 0, 10);
            panel.Children.Add(colours);
            panel.Children.Add(SliderRow("Opacity", 30, 100, s.Opacity, "%", v => { s.Opacity = (int)v; Apply(); }));
            panel.Children.Add(SliderRow("Text size", 11, 20, s.FontSize, " px", v => { s.FontSize = v; Apply(); }));
            panel.Children.Add(Row(Ui.Check("Shadows under notes", s.Shadows, v => { s.Shadows = v; Apply(); })));

            // Desktop
            Section(panel, "03", "On the desktop", "Hold Shift while dragging to move a note without snapping.");
            panel.Children.Add(Row(Ui.Check("Snap to screen edges and other notes", s.Snap, v => { s.Snap = v; Apply(); })));
            panel.Children.Add(SliderRow("Snap distance", 4, 40, s.SnapDistance, " px", v => { s.SnapDistance = (int)v; Apply(); }));
            panel.Children.Add(SliderRow("Gap between snapped notes", 0, 24, s.SnapGap, " px", v => { s.SnapGap = (int)v; Apply(); }));
            panel.Children.Add(Row(Ui.Button("Show every note on the desktop", mgr.ShowEveryNote)));

            // Keys
            Section(panel, "04", "Keys", "Hotkeys work from any app. Click a box and press the keys you want; untick to turn one off.");
            panel.Children.Add(KeyRow(mgr, "Make a new note", s.NewNoteHotkey, v => { s.NewNoteHotkey = v; Apply(); }, s.NewNoteKeys, AppSettings.DefaultNewNoteKeys, v => { s.NewNoteKeys = v; Apply(); }));
            panel.Children.Add(KeyRow(mgr, "Show or hide the notes", s.ShowHideHotkey, v => { s.ShowHideHotkey = v; Apply(); }, s.ShowHideKeys, AppSettings.DefaultShowHideKeys, v => { s.ShowHideKeys = v; Apply(); }));
            panel.Children.Add(KeyRow(mgr, "Open a quick note", s.QuickNoteHotkey, v => { s.QuickNoteHotkey = v; Apply(); }, s.QuickNoteKeys, AppSettings.DefaultQuickNoteKeys, v => { s.QuickNoteKeys = v; Apply(); }));
            panel.Children.Add(KeyRow(mgr, "Open this library", s.LibraryHotkey, v => { s.LibraryHotkey = v; Apply(); }, s.LibraryKeys, AppSettings.DefaultLibraryKeys, v => { s.LibraryKeys = v; Apply(); }));

            // Template
            Section(panel, "05", "New notes", "What a new note starts with. Notes in a “Templates” folder are never shown.");
            var code = (FontFamily)Application.Current.FindResource("CodeFont");
            var nameLabel = Ui.Mono("File name for new notes");
            nameLabel.Margin = new Thickness(0, 0, 0, 4);
            panel.Children.Add(nameLabel);
            var nameBox = Ui.Text(s.NoteName);
            nameBox.FontFamily = code;
            System.Windows.Automation.AutomationProperties.SetName(nameBox, "File name for new notes");
            var nameExample = new TextBlock { Style = Ui.S("Mono"), Foreground = Ui.R("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
            void ShowExample() => nameExample.Text = "Example: " + NameTemplate.Expand(nameBox.Text, DateTime.Now, "New note", Environment.MachineName, Environment.UserName) + ".md";
            void CommitName()
            {
                var text = nameBox.Text.Trim();
                if (text.Length == 0) text = NameTemplate.Default;
                nameBox.Text = text;
                if (text != s.NoteName) { s.NoteName = text; Apply(); }
            }
            nameBox.TextChanged += (o, e) => ShowExample();
            nameBox.LostKeyboardFocus += (o, e) => CommitName();
            nameBox.KeyDown += (o, e) => { if (e.Key == Key.Enter) { CommitName(); e.Handled = true; } };
            panel.Children.Add(nameBox);
            ShowExample();
            panel.Children.Add(nameExample);
            panel.Children.Add(new TextBlock { Text = "$Y year · $M month · $D day · $H hour · $N minute · $S second · $T the note's title · %COMPUTERNAME% · %USERNAME% · any %VARIABLE%", Style = Ui.S("Mono"), Foreground = Ui.R("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
            var startLabel = Ui.Mono("What a new note starts with");
            startLabel.Margin = new Thickness(0, 14, 0, 4);
            panel.Children.Add(startLabel);
            var template = Ui.Text(s.Template, multiline: true);
            template.Height = 110;
            template.FontFamily = (FontFamily)Application.Current.FindResource("CodeFont");
            template.FontSize = 13;
            template.LostKeyboardFocus += (o, e) => { if (template.Text != s.Template) { s.Template = template.Text; Apply(); } };
            panel.Children.Add(template);

            // About
            Section(panel, "06", "About", "");
            panel.Children.Add(new TextBlock { Text = App.Name + " " + App.Version + " · a modified version of Kinetik Notes 3.0.0 · GPL-3.0-or-later · © 2026 Akila Sella Hennedige", TextWrapping = TextWrapping.Wrap, Foreground = Ui.R("Ink2"), Margin = new Thickness(0, 0, 0, 8) });
            var links = new WrapPanel();
            var gh = Ui.Button("GitHub page", () => NoteManager.Shell("https://github.com/WastedDesigner/KinetikNotes")); gh.Margin = new Thickness(0, 0, 8, 8);
            var data = Ui.Button("Data folder", () => NoteManager.Shell(App.DataFolder)); data.Margin = new Thickness(0, 0, 8, 8);
            links.Children.Add(gh); links.Children.Add(data);
            panel.Children.Add(links);
        }

        static UIElement KeyRow(NoteManager mgr, string label, bool on, Action<bool> setOn, string keys, string defaultKeys, Action<string> setKeys)
        {
            var stored = keys;
            var box = Ui.Text(keys);
            box.Width = 180;
            box.FontFamily = (FontFamily)Application.Current.FindResource("CodeFont");
            box.IsReadOnly = true;
            box.IsReadOnlyCaretVisible = false;
            box.TextAlignment = TextAlignment.Center;
            box.VerticalAlignment = VerticalAlignment.Center;
            InputMethod.SetIsInputMethodEnabled(box, false);
            System.Windows.Automation.AutomationProperties.SetName(box, label + " keys");
            box.ToolTip = "Click, then press the keys you want. Backspace or Delete puts the default back. Esc cancels.";
            box.GotKeyboardFocus += (o, e) => mgr.SuspendHotkeys();
            box.LostKeyboardFocus += (o, e) => { mgr.ResumeHotkeys(); box.Text = stored; };
            box.PreviewKeyDown += (o, e) =>
            {
                e.Handled = true;
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                var mods = Keyboard.Modifiers;
                bool ctrl = (mods & ModifierKeys.Control) != 0, alt = (mods & ModifierKeys.Alt) != 0, shift = (mods & ModifierKeys.Shift) != 0, win = (mods & ModifierKeys.Windows) != 0;
                bool none = !ctrl && !alt && !shift && !win;
                if (key == Key.Tab && none) { e.Handled = false; return; }
                if (key == Key.LeftCtrl || key == Key.RightCtrl || key == Key.LeftAlt || key == Key.RightAlt || key == Key.LeftShift || key == Key.RightShift || key == Key.LWin || key == Key.RWin || key == Key.ImeProcessed || key == Key.DeadCharProcessed) return;
                if (none && key == Key.Escape) { box.Text = stored; return; }
                string chosen;
                if (none && (key == Key.Back || key == Key.Delete)) chosen = defaultKeys;
                else
                {
                    uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);
                    if (!HotkeySpec.TryCreate(vk, ctrl, alt, shift, win, out var spec) || spec == null) return;
                    chosen = spec.ToString();
                }
                stored = chosen;
                box.Text = chosen;
                setKeys(chosen);
                mgr.SuspendHotkeys();
            };
            var dock = new DockPanel();
            DockPanel.SetDock(box, Dock.Right);
            dock.Children.Add(box);
            dock.Children.Add(Ui.Check(label, on, setOn));
            return Row(dock);
        }

        static void Section(StackPanel panel, string number, string title, string sub)
        {
            var g = new Grid { Margin = new Thickness(0, 28, 0, 10) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(new TextBlock { Text = number, Style = Ui.S("Mono"), Foreground = Ui.R("AccentText"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 0, 0) });
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = title.ToUpperInvariant(), Style = Ui.S("Condensed"), FontSize = 20 });
            if (sub.Length > 0) sp.Children.Add(new TextBlock { Text = sub, Foreground = Ui.R("Muted"), FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            Grid.SetColumn(sp, 1);
            g.Children.Add(sp);
            panel.Children.Add(g);
            panel.Children.Add(new Border { Height = 1, Background = Ui.R("Line"), Margin = new Thickness(0, 0, 0, 8) });
        }

        static UIElement Row(UIElement child) => new Border { BorderBrush = Ui.R("Line"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 10, 0, 10), Child = child };

        static UIElement SliderRow(string label, double min, double max, double value, string unit, Action<double> set)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            g.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            var slider = new Slider { Minimum = min, Maximum = max, Value = value, TickFrequency = 1, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.R("AccentText") };
            System.Windows.Automation.AutomationProperties.SetName(slider, label);
            var shown = new TextBlock { Text = value + unit, Style = Ui.S("Mono"), Foreground = Ui.R("Ink"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            slider.ValueChanged += (o, e) => shown.Text = slider.Value + unit;
            // Apply when the drag ends, not on every pixel.
            slider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((o, e) => set(slider.Value)));
            slider.PreviewMouseLeftButtonUp += (o, e) => set(slider.Value);
            slider.KeyUp += (o, e) => set(slider.Value);
            Grid.SetColumn(slider, 1); Grid.SetColumn(shown, 2);
            g.Children.Add(slider); g.Children.Add(shown);
            return Row(g);
        }
    }
}
