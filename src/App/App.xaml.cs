using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using KinetikNotes.Core;
using Microsoft.Win32;

namespace KinetikNotes
{
    public partial class App : Application
    {
        // Kinetik Notes Portable: a modified version of Kinetik Notes 3.0.0 (WastedDesigner/KinetikNotes).
        // All of its own state lives in the Data folder beside the exe; it never reads or writes AppData,
        // Documents or the registry.
        public const string Name = "Kinetik Notes Portable";
        public const string Version = "3.0.0-portable";
        static string? dataOverride;
        /// <summary>The folder that holds the exe. Every relative path is taken from here.</summary>
        public static string AppFolder { get; } = Portable.AppFolder(Environment.ProcessPath, AppContext.BaseDirectory);
        public static string DataFolder => dataOverride ?? Portable.DataFolder(AppFolder);
        public static bool SelfTesting { get; private set; }
        public static string SettingsPath => Path.Combine(DataFolder, "settings.json");

        Mutex? single;
        EventWaitHandle? wake;
        public static NoteManager Manager { get; private set; } = null!;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            if (e.Args.Length >= 2 && e.Args[0] == "--self-test")
            {
                // Developer check: runs a copy against a scratch folder, opens every window, saves screenshots, then quits.
                SelfTesting = true;
                dataOverride = Path.Combine(e.Args[1], "data");
                SelfTest.Prepare(e.Args[1]);
            }
            single = new Mutex(true, SelfTesting ? "KinetikNotesPortable.v3.SelfTest" : "KinetikNotesPortable.v3.Single", out bool first);
            if (!first)
            {
                // Already running: ask that copy to open its library, then leave.
                try { EventWaitHandle.OpenExisting("KinetikNotesPortable.v3.Wake").Set(); } catch (WaitHandleCannotBeOpenedException) { }
                Shutdown();
                return;
            }
            DispatcherUnhandledException += (s, ex) =>
            {
                Log(ex.Exception);
                if (SelfTesting) { SelfTest.Fail(ex.Exception); ex.Handled = true; return; }
                MessageBox.Show("Something went wrong:\n\n" + ex.Exception.Message + "\n\nYour notes are safe. Details were written to " + Path.Combine(DataFolder, "error.log"), Name, MessageBoxButton.OK, MessageBoxImage.Warning);
                ex.Handled = true;
            };

            bool firstRun = !File.Exists(SettingsPath);
            var settings = Json.LoadOrNew<AppSettings>(SettingsPath);
            settings.Sanitize();
            Themes.Apply(settings.Theme);

            // The notes folder is kept exactly as it was typed (relative, absolute or with %VARIABLES%) and worked
            // out afresh on every start. If it can't be reached we stop and ask; the setting only changes if the
            // user picks another folder.
            string resolved, problem;
            while (!Portable.TryReach(AppFolder, settings.Folder, out resolved, out problem))
            {
                if (SelfTesting) { Log(new IOException("Notes folder unreachable: " + settings.Folder + " (" + problem + ")")); Shutdown(1); return; }
                var choice = AskAboutFolder(settings.Folder, resolved, problem);
                if (choice == FolderChoice.Quit) { Shutdown(); return; }
                if (choice == FolderChoice.Choose)
                {
                    var picked = AskForFolder(null);
                    if (picked != null) settings.Folder = picked;
                }
            }
            if (firstRun && !SelfTesting) WelcomeNote(resolved);

            try { Json.Save(SettingsPath, settings); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show(Name + " keeps its settings in the Data folder beside the program, and that folder can't be written to:\n\n" + DataFolder + "\n\n" + ex.Message + "\n\nMove the program's folder somewhere you can write to, then start it again.", Name, MessageBoxButton.OK, MessageBoxImage.Warning);
                Shutdown();
                return;
            }

            Manager = new NoteManager(settings);
            Manager.Start();

            if (SelfTesting) { SelfTest.Run(Manager); return; }
            var signal = new EventWaitHandle(false, EventResetMode.AutoReset, "KinetikNotesPortable.v3.Wake");
            wake = signal;
            var waiter = new Thread(() =>
            {
                while (true)
                {
                    try { signal.WaitOne(); } catch (ObjectDisposedException) { return; }
                    Dispatcher.BeginInvoke(new Action(() => Manager.ShowLibrary()));
                }
            }) { IsBackground = true, Name = "Wake" };
            waiter.Start();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { Manager?.Dispose(); } catch (Exception ex) { Log(ex); }
            wake?.Dispose();
            single?.Dispose();
            base.OnExit(e);
        }

        /// <summary>The notes folder on this computer for a configured value.</summary>
        public static string ResolveNotes(string configured) => Portable.ResolveNotesFolder(AppFolder, configured);

        /// <summary>Lets the user pick a folder. Null when they cancel; nothing is created or assumed.</summary>
        public static string? AskForFolder(string? startIn)
        {
            var d = new OpenFolderDialog { Title = "Choose the folder for your notes (Markdown files)", Multiselect = false };
            if (!string.IsNullOrEmpty(startIn) && Directory.Exists(startIn)) d.InitialDirectory = startIn;
            return d.ShowDialog() == true ? d.FolderName : null;
        }

        enum FolderChoice { Retry, Choose, Quit }

        /// <summary>Shown when the notes folder can't be reached: try again, pick another folder, or quit.</summary>
        static FolderChoice AskAboutFolder(string configured, string resolved, string problem)
        {
            var choice = FolderChoice.Quit;
            var w = new Window
            {
                Title = Name,
                SizeToContent = SizeToContent.WidthAndHeight,
                MaxWidth = 620,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ShowInTaskbar = true,
                Topmost = true,
            };
            var panel = new StackPanel { Margin = new Thickness(20) };
            panel.Children.Add(new TextBlock { Text = "The notes folder can't be reached", FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
            panel.Children.Add(new TextBlock { Text = "Setting:  " + configured, FontFamily = new FontFamily("Consolas"), TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(new TextBlock { Text = "Points to:  " + resolved, FontFamily = new FontFamily("Consolas"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
            panel.Children.Add(new TextBlock { Text = problem, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) });
            panel.Children.Add(new TextBlock { Text = "Nothing has been changed. Your setting is kept unless you choose another folder.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 16) });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            Button Make(string text, FolderChoice c, bool isDefault = false, bool isCancel = false)
            {
                var b = new Button { Content = text, MinWidth = 96, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(8, 0, 0, 0), IsDefault = isDefault, IsCancel = isCancel };
                b.Click += (s, e) => { choice = c; w.Close(); };
                return b;
            }
            buttons.Children.Add(Make("Retry", FolderChoice.Retry, isDefault: true));
            buttons.Children.Add(Make("Choose another folder…", FolderChoice.Choose));
            buttons.Children.Add(Make("Quit", FolderChoice.Quit, isCancel: true));
            panel.Children.Add(buttons);
            w.Content = panel;
            w.ShowDialog();
            return choice;
        }

        /// <summary>First run only: an empty notes folder gets a welcome note.</summary>
        static void WelcomeNote(string folder)
        {
            try
            {
                if (Directory.GetFileSystemEntries(folder).Length == 0) SafeFile.CreateNew(folder, "Welcome", Welcome);
            }
            catch (IOException ex) { Log(ex); }
            catch (UnauthorizedAccessException ex) { Log(ex); }
        }

        const string Welcome = "---\ncolor: yellow\n---\n# Welcome to Kinetik Notes\n\nEach note is a Markdown file in this folder.\n\n- [ ] Double-click this note to edit it\n- [ ] Drag the title bar; notes snap to edges and each other\n- [ ] Press Ctrl+Alt+Space for a quick note\n- [ ] Press Ctrl+Alt+L for the notes library\n- [ ] Right-click the title for colours, reminders and attaching\n";

        public static void Log(Exception ex)
        {
            try
            {
                Directory.CreateDirectory(DataFolder);
                File.AppendAllText(Path.Combine(DataFolder, "error.log"), DateTime.Now.ToString("s") + " " + Version + "\n" + ex + "\n\n");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
