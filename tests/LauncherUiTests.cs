using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using ConflictZoneLaunchCN;

// Run on an STA dispatcher against the compiled XAML. No game process or user INI is used.
static class LauncherUiTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
    static readonly string Game = Path.Combine(Root, "Test Game");
    static readonly string Ini = Path.Combine(Root, "test.ini");
    static LauncherWindow window;
    static int starts;
    static string parameters, launchDir;

    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    static T Control<T>(string name) where T : FrameworkElement
    {
        return (T)((FrameworkElement)window.Content).FindName(name);
    }

    static object Invoke(string name, params object[] args)
    {
        return typeof(LauncherWindow).GetMethod(name, Private).Invoke(window, args);
    }

    static void Idle()
    {
        var frame = new DispatcherFrame();
        window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
        if (window.IsLoaded) window.UpdateLayout();
    }

    static void Wait(Func<bool> ready, string action, int seconds = 10)
    {
        var timer = Stopwatch.StartNew();
        while (!ready())
        {
            Check(timer.Elapsed.TotalSeconds < seconds, "Timeout: " + action + "\n" + Control<TextBox>("LogBox").Text);
            Thread.Sleep(10);
            Idle();
        }
    }

    static void Choose(string name)
    {
        Control<RadioButton>(name).IsChecked = true;
        Idle();
    }

    static bool Enabled(string name) { return Control<Button>(name).IsEnabled; }

    static void Click(Button button)
    {
        Check(button.IsEnabled, "Disabled: " + button.Name);
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Idle();
    }

    static void Open(string initialMission = null)
    {
        var cfg = LauncherConfigStore.CreateDefaultForMonitor(1920, 1080);
        cfg.UseEnglish = true;
        cfg.EnableHorPlus = false;
        cfg.MissionToken = initialMission;
        window = new LauncherWindow(cfg, null, Root) {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -24000, Top = -24000,
            ShowActivated = false, ShowInTaskbar = false
        };
        typeof(LauncherWindow).GetField("saveConfig", Private).SetValue(window,
            new Action<LaunchConfig>(c => LauncherConfigStore.Save(Ini, c)));
        window.Show();
        Idle();
        Check(window.CurrentTabIndex == 2 && !Enabled("LaunchBtn"), "Empty directory");
    }

    static void Installed(bool complete, string dir = null)
    {
        dir = dir ?? Game;
        var validation = new ConflictZoneLaunchCN.ValidationResult {
            State = ValidationState.Ok, NormalizedDir = dir, IsInstalled = true, StaticPatched = true,
            FoundExePath = Path.Combine(dir, "CONFLICT ZONE.exe"), HasBackup = true,
            HasLocalizationBackup = true, DataRevision = GameDataRevision.Update15
        };
        validation.GetType().GetField("FullyPatched", Private).SetValue(validation, complete);
        Invoke("ApplyFolder", validation);
        Idle();
    }

    static Button FindLoad(DependencyObject parent)
    {
        var button = parent as Button;
        if (button != null && button.Content as string == "载入") return button;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); ++i)
        {
            var child = FindLoad(VisualTreeHelper.GetChild(parent, i));
            if (child != null) return child;
        }
        return null;
    }

    static void Launch(Button button, string token, string expected)
    {
        starts = 0;
        Func<string, LaunchConfig, string> capture = (dir, cfg) => {
            ++starts;
            launchDir = dir;
            var program = typeof(LauncherWindow).Assembly.GetType("ConflictZoneLaunchCN.Program");
            var build = program.GetMethod("BuildCzConfigArgs", BindingFlags.Static | BindingFlags.NonPublic);
            parameters = (string)build.Invoke(null, new object[] { cfg, MissionCatalog.Find(cfg.MissionToken) });
            return null;
        };
        typeof(LauncherWindow).GetField("startGame", Private).SetValue(window, capture);
        Click(button);
        Wait(() => !window.IsLoaded, "launch");
        var result = window.ResultConfig;
        Check(starts == 1 && launchDir == Game && result.MissionToken == token && !result.UseEnglish && result.EnableHorPlus, "Launch " + token);
        Check(parameters == expected, token + " expected " + expected + " got " + parameters);
    }

    static void Routing()
    {
        Open();
        var missing = Path.Combine(Root, "missing");
        Control<TextBox>("DirBox").Text = Root;
        Control<TextBox>("DirBox").Text = missing;
        Wait(() => window.ActiveGameDir == missing, "directory change");
        Check(!Enabled("InstallBtn") && !Enabled("LaunchBtn"), "Stale directory result");
        string package = Path.Combine(Root, "graphics.ZIP");
        File.WriteAllText(package, "test");
        Check((bool)Invoke("ApplyDrop", package) && Control<TextBox>("DgPath").Text == package, "ZIP drop");
        Check(!(bool)Invoke("ApplyDrop", Path.Combine(Root, "UiTest.exe")) && window.ActiveGameDir == missing, "Unexpected drop");
        Installed(true, missing);
        Choose("TabDisplayBtn");
        Choose("Res1280x960");
        var program = typeof(LauncherWindow).Assembly.GetType("ConflictZoneLaunchCN.Program");
        var callback = Delegate.CreateDelegate(typeof(Func<string, LaunchConfig, string>),
            program.GetMethod("LaunchFromWindow", BindingFlags.Static | BindingFlags.NonPublic));
        typeof(LauncherWindow).GetField("startGame", Private).SetValue(window, callback);
        Click(Control<Button>("LaunchBtn"));
        Wait(() => window.IsEnabled && window.CurrentTabIndex == 2, "failed preflight");
        Check(window.IsLoaded && window.ResultConfig == null && !File.Exists(Ini), "Failure closed or saved");
        Installed(true);
        Choose("TabDisplayBtn");
        Launch(Control<Button>("LaunchBtn"), null, "1280,960,32,1,1,0,0,0,0,1,0");
        Console.WriteLine("PASS directory switch, drag/drop, failed preflight and retry");

        Open("ghost03");
        Installed(false);
        Check(!Enabled("LaunchBtn") && Enabled("InstallBtn"), "Incomplete patch should allow repair only");
        Installed(true);
        Choose("TabMissionBtn");
        var list = Control<ListBox>("MissionList");
        Check(list.SelectedIndex == 2 && Control<RadioButton>("FactionGhostRadio").IsChecked == true, "CLI selection");
        list.SelectedIndex = 13;
        Choose("DiffEasyRadio");
        Control<CheckBox>("UnlockAllToggle").IsChecked = true;
        Control<CheckBox>("PolishToggle").IsChecked = false;
        Launch(Control<Button>("LaunchBtn"), null, "1920,1080,32,1,0,1,0,0,0,0,0");

        foreach (string size in new[] { "1024x768", "1280x720", "1280x960", "1440x1080", "1600x900",
                                       "1600x1200", "1920x1080", "1920x1200", "2560x1440" })
        {
            Open();
            Installed(true);
            Choose("TabDisplayBtn");
            Choose("Res" + size);
            Launch(Control<Button>("LaunchBtn"), null, size.Replace('x', ',') + ",32,1,1,0,0,0,0,1,0");
        }
        Open();
        Installed(true);
        Choose("TabDisplayBtn");
        Control<TextBox>("CustomWBox").Text = "1";
        Choose("TabMissionBtn");
        Check(!Enabled("LaunchBtn") && !FindLoad(Control<ListBox>("MissionList")).IsEnabled, "Invalid size");
        Choose("TabDisplayBtn");
        Control<TextBox>("CustomWBox").Text = "3840";
        Control<TextBox>("CustomHBox").Text = "2160";
        Launch(Control<Button>("LaunchBtn"), null, "3840,2160,32,1,1,0,0,0,0,1,0");
        Console.WriteLine("PASS menu, presets, custom resolution, difficulty, unlock, polish and repair guard");

        int count = 0;
        foreach (var faction in new[] { MissionFaction.Icp, MissionFaction.Ghost, MissionFaction.Other })
        {
            int index = 0;
            foreach (var mission in MissionCatalog.GetByFaction(faction))
            {
                Open();
                Installed(true);
                Choose("TabMissionBtn");
                Choose("DiffHardRadio");
                Choose("Faction" + faction + "Radio");
                list = Control<ListBox>("MissionList");
                list.ScrollIntoView(list.Items[index]);
                Idle();
                var button = FindLoad(list.ItemContainerGenerator.ContainerFromIndex(index));
                Check(button != null && button.IsVisible, "Missing row " + mission.Id);
                Check(Control<CheckBox>("CampaignModeToggle").IsEnabled == (faction != MissionFaction.Other), "Tutorial");
                Choose("ResGame");
                Launch(button, mission.Id, "0,0,0,1,1,0,1," + mission.EngineMissionId + "," + mission.EngineCampIcp +
                    ",2," + (mission.ForceStandalone ? "0" : "1"));
                ++index;
                ++count;
            }
        }
        var saved = LauncherConfigStore.Load(Ini);
        Check(count == 35 && saved.Difficulty == 2 && saved.Width == 0 && string.IsNullOrEmpty(saved.MissionToken), "Saved settings");
        Console.WriteLine("PASS 35 mission rows, follow game, tutorial and INI round trip");
    }

    static void Action(string method, params object[] args)
    {
        var task = (Task)Invoke(method, args);
        Check(!Enabled("LaunchBtn") && !Enabled("InstallBtn"), "Busy state: " + method);
        Wait(() => task.IsCompleted, method, 600);
        task.GetAwaiter().GetResult();
        Check((string)typeof(LauncherWindow).GetField("progressKind", Private).GetValue(window) == "done",
            method + "\n" + Control<TextBox>("LogBox").Text);
        Console.WriteLine("PASS " + Control<TextBlock>("ProgressTitle").Text);
    }

    static void Install(string update, string dg)
    {
        Open();
        Invoke("ApplyDrop", Game);
        Wait(() => Enabled("InstallBtn"), "game detection");
        Check(File.Exists(Path.Combine(Game, "ijl15.dll")), "Automatic ijl15");
        Invoke("ApplyDrop", Path.Combine(update, "US.bf"));
        Invoke("ApplyDrop", dg);
        Wait(() => Enabled("UpdateOnlyBtn") && Enabled("DgInstallBtn"), "source selection");
        Check(window.ActiveGameDir == Game && Control<TextBox>("DirBox").Text == Game, "Drop changed game directory");
        Action("RunUpdateAction", "upgrade", true);
        Check(Enabled("UndoUpdateBtn"), "No upgrade backup");
        Choose("ArchX86");
        Action("RunInstallDgVoodoo", true);
        Check(Enabled("DgVoodooBtn") && !Enabled("DgInstallBtn") && Control<TextBox>("DgPath").Text == "", "Wrapper state");
        Action("RunPatch", false, true);
        Check(window.IsGameInstalled && Enabled("LaunchBtn") && !Enabled("UndoUpdateBtn"), "Installed state");
        Check(Control<Button>("GoToCampaignBtn").Visibility == Visibility.Visible, "Campaign link");
        PatchCore.VerifyLaunchFiles(Game);
        foreach (var mission in MissionCatalog.All)
            Check(MissionCatalog.HasMissionAssets(Game, mission, true), "Missing resources " + mission.Id);
        Console.WriteLine("PASS all mission assets and launch files");
        var config = Path.Combine(Game, "dgVoodoo.conf");
        File.AppendAllText(config, "\r\n; keep on repair\r\n");
        Action("RunPatch", false, true);
        Check(File.ReadAllText(config).Contains("keep on repair"), "Wrapper config lost");
        PatchCore.VerifyLaunchFiles(Game);
        Action("RunPatch", true, true);
        Check(!Enabled("RestoreEnglishBtn") && !Enabled("LaunchBtn") && !Enabled("DgVoodooBtn") && Enabled("UndoUpdateBtn"), "Restore");
        Action("RunUpdateAction", "undo-upgrade", true);
        Check(!Enabled("UndoUpdateBtn"), "Undo");
        window.Close();
    }

    [STAThread]
    static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        try
        {
            Routing();
            if (args.Length == 2) Install(args[0], args[1]);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { app.Shutdown(); }
    }
}
