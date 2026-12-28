using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;

namespace ConflictZoneLaunchCN
{
    public sealed class LauncherDialogResult
    {
        public LaunchConfig Config;
        public string GameDir;
    }

    public partial class LauncherWindow : Window
    {
        struct PresetEntry
        {
            public RadioButton Radio;
            public int Width;
            public int Height;
        }

        static readonly Brush Blue = Hex("#2563EB"), BlueDark = Hex("#1D4ED8"), BlueSoft = Hex("#DBEAFE");
        static readonly Brush BlueBg = Hex("#EFF6FF");
        static readonly Brush Green = Hex("#16A34A"), GreenSoft = Hex("#DCFCE7");
        static readonly Brush Red = Hex("#DC2626"), RedSoft = Hex("#FEE2E2");
        static readonly Brush SlateBg = Hex("#F8FAFC"), SlateBorder = Hex("#E2E8F0");
        static readonly Brush AmberBg = Hex("#FFFBEB"), AmberBorder = Hex("#FDE68A"), AmberText = Hex("#B45309");
        static readonly Brush RedBg = Hex("#FEF2F2"), RedBorder = Hex("#FECACA"), RedText = Hex("#B91C1C");
        static readonly FontFamily IconFont = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

        readonly List<PresetEntry> presets = new List<PresetEntry>();

        // State
        readonly string baseDirPath;
        readonly int preservedBpp;
        readonly string osArch = PatchCore.DescribeOsArch();
        readonly bool isAdmin = PatchCore.IsAdmin();
        readonly int payloadCount;
        readonly string autoPatchAction;
        readonly RotateTransform spin;
        readonly FrameworkElement[] tabPanels;
        DispatcherOperation pendingTab;

        string activeGameDir;
        bool initializing;
        bool patchBusy, launchBusy;
        Func<string, LaunchConfig, string> startGame;
        Action<LaunchConfig> saveConfig = LauncherConfigStore.Save;
        int currentTabIndex = -1;
        int folderVersion, tabVersion;
        bool settingInitialFolder, folderPending;
        string progressKind = "idle";
        InstallResult lastInstall;
        UninstallResult lastRestore;
        bool shortcutRequested;
        bool restoring;
        MissionFaction currentFaction = MissionFaction.Icp;
        MissionEntry initialMission;
        bool preferredCampaignMode;
        ValidationResult lastValidation = new ValidationResult { State = ValidationState.Empty };

        public LaunchConfig ResultConfig { get; private set; }
        public string ActiveGameDir { get { return activeGameDir; } }
        public int CurrentTabIndex { get { return currentTabIndex; } }
        public bool IsGameInstalled { get { return lastValidation.State == ValidationState.Ok && lastValidation.IsInstalled && lastValidation.FullyPatched && !lastValidation.DllNeedsRepair; } }

        public LauncherWindow() : this(LauncherConfigStore.CreateDefault(), null, null) { }

        public LauncherWindow(LaunchConfig initialConfig) : this(initialConfig, null, null) { }

        public LauncherWindow(LaunchConfig initialConfig, CliOptions cli, string baseDirOverride)
        {
            LaunchConfig cfg = initialConfig != null ? initialConfig.Clone() : LauncherConfigStore.CreateDefault();
            preservedBpp = (cfg.Bpp == 16 || cfg.Bpp == 32) ? cfg.Bpp : 32;
            baseDirPath = PatchCore.NormalizeDir(string.IsNullOrEmpty(baseDirOverride) ? AppDomain.CurrentDomain.BaseDirectory : baseDirOverride)
                          ?? AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            activeGameDir = baseDirPath;

            if (cli != null && cli.IsGuiPatchAction) autoPatchAction = cli.PatchMode.Substring(4);

            // Start directory I/O while WPF constructs the visual tree. Do not wait on
            // the dispatcher if the game happens to be on a slow drive.
            string initialDir = cli == null ? null : cli.PatchDir;
            bool explicitDir = !string.IsNullOrWhiteSpace(initialDir);
            if (!explicitDir) initialDir = baseDirPath;
            var initialCheck = Task.Run(() => {
                if (!explicitDir && PatchCore.FindLaunchableGameExe(initialDir) == null)
                    return PatchCore.ValidateGameDir(null);
                return PatchCore.ValidateGameDir(initialDir);
            });

            Title = "战争启示录 启动器";
            Rect workArea = SystemParameters.WorkArea;
            Width = Math.Min(780, workArea.Width);
            Height = Math.Min(820, workArea.Height);
            ResizeMode = ResizeMode.CanMinimize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            FontSize = 13;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            AllowDrop = true;
            Background = Hex("#F3F5F9");
            TaskbarItemInfo = new TaskbarItemInfo();

            Content = Application.LoadComponent(new Uri("/ConflictZone_LaunchCN;component/LauncherWindow.xaml", UriKind.Relative));
            var root = (FrameworkElement)Content;
            if (Width < 780)
            {
                double scale = Width / 780.0;
                root.LayoutTransform = new ScaleTransform(scale, scale);
            }
            BindControls(root);
            // The native title bar still identifies the launcher on short desktops.
            root.SizeChanged += delegate {
                HeaderBanner.Visibility = root.ActualHeight < 480 ? Visibility.Collapsed : Visibility.Visible;
            };
            tabPanels = new FrameworkElement[] { MissionTabPanel, DisplayTabPanel, PatchTabPanel };
            RegisterPreset(Res1024x768, 1024, 768);
            RegisterPreset(Res1280x720, 1280, 720);
            RegisterPreset(Res1280x960, 1280, 960);
            RegisterPreset(Res1440x1080, 1440, 1080);
            RegisterPreset(Res1600x900, 1600, 900);
            RegisterPreset(Res1600x1200, 1600, 1200);
            RegisterPreset(Res1920x1080, 1920, 1080);
            RegisterPreset(Res1920x1200, 1920, 1200);
            RegisterPreset(Res2560x1440, 2560, 1440);

            spin = new RotateTransform(0);
            ProgressIcon.RenderTransform = spin;

            payloadCount = PatchCore.CountPayloadFiles();

            LoadIcons();
            InitPatchOptions(cli);
            ResetConfigToggle.IsChecked = cli != null && cli.ResetConfig;
            bool ready = initialCheck.Status == TaskStatus.RanToCompletion;
            if (ready) lastValidation = initialCheck.Result;
            DirBox.Text = explicitDir ? initialDir.Trim().Trim('"') : lastValidation.NormalizedDir ?? "";
            activeGameDir = lastValidation.NormalizedDir ?? baseDirPath;
            WireEvents();
            if (cli != null && cli.TraceTabs) EnableTabTimings();
            ApplyConfigToUi(cfg);
            SetIdleProgress();

            bool autoTab = autoPatchAction == null && (cli == null || !cli.InitialTab.HasValue);
            SelectTab(autoTab ? (IsGameInstalled ? 0 : 2) : autoPatchAction != null ? 2 : cli.InitialTab.Value);
            QueueTabPreparation();
            if (!ready || lastValidation.FoundExePath != null) ShowFolderPending();
            Loaded += async delegate {
                if (folderVersion != 0) return;
                var result = await initialCheck;
                if (folderVersion != 0 || !IsLoaded) return;
                if (!ready && !explicitDir && result.NormalizedDir != null)
                {
                    settingInitialFolder = true;
                    try { DirBox.Text = result.NormalizedDir; }
                    finally { settingInitialFolder = false; }
                }
                if (folderPending)
                {
                    result = await PrepareFolderWithIjl15(result);
                    if (folderVersion != 0 || !IsLoaded) return;
                    ApplyFolder(result);
                    if (autoTab && tabVersion == 1 && IsGameInstalled) SelectTab(0);
                }
                // An elevated action must target only the directory it was requested for.
                if (autoPatchAction != null) await ResumePatch();
            };

            Log("已就绪。系统架构：" + osArch + (isAdmin ? "（管理员权限）" : "（标准用户）") + "；补丁文件 " + payloadCount + " 个（dgVoodoo2 需自备）。");

            SourceInitialized += (s, e) => ApplyTitleBarTheme();
            Closed += delegate {
                ++folderVersion;
                if (pendingTab != null) pendingTab.Abort();
            };
            Closing += OnClosing;
        }

        public static LauncherDialogResult ShowDialogAndSave(LaunchConfig initialConfig, CliOptions cli, string baseDir,
            Func<string, LaunchConfig, string> startGame = null)
        {
            var win = new LauncherWindow(initialConfig, cli, baseDir) { startGame = startGame };
            if (Application.Current == null)
            {
                var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                app.DispatcherUnhandledException += (s, e) =>
                {
                    MessageBox.Show(e.Exception.ToString(), "启动器错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    e.Handled = true;
                };
                app.Run(win);
            }
            else
            {
                win.ShowDialog();
            }
            if (win.ResultConfig == null) return null;
            return new LauncherDialogResult
            {
                Config = win.ResultConfig,
                GameDir = win.ActiveGameDir
            };
        }

        // WPF exposes the controls of hidden pages to UI Automation, even when their
        // layout is cached. Keep the active page's native peers and keyboard navigation.
        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new LauncherAutomationPeer(this);
        }

        sealed class LauncherAutomationPeer : WindowAutomationPeer
        {
            internal LauncherAutomationPeer(LauncherWindow window) : base(window) { }

            protected override List<AutomationPeer> GetChildrenCore()
            {
                var children = base.GetChildrenCore();
                var window = (LauncherWindow)Owner;
                if (children != null && window.currentTabIndex >= 0)
                    children.RemoveAll(window.IsInactiveTabControl);
                return children;
            }
        }

        bool IsInactiveTabControl(AutomationPeer child)
        {
            var peer = child as UIElementAutomationPeer;
            if (peer == null || peer.Owner.IsVisible) return false;
            var control = peer.Owner;
            for (int i = 0; i < tabPanels.Length; ++i)
                if (i != currentTabIndex && (control == tabPanels[i] || tabPanels[i].IsAncestorOf(control)))
                    return true;
            return currentTabIndex == 2 && (control == ContextualFooter || ContextualFooter.IsAncestorOf(control));
        }

        // Collapsed pages are uninitialized. Hidden pages retain their measured layout.
        void PrepareTab(int index)
        {
            if (tabPanels[index].Visibility != Visibility.Collapsed) return;
            if (index == 0) PopulateMissionList(currentFaction);
            tabPanels[index].Visibility = Visibility.Hidden;
        }

        void QueueTabPreparation()
        {
            if (pendingTab != null) return;
            // Yield to input and rendering between pages, including the initial frame.
            int index = Array.FindIndex(tabPanels, panel => panel.Visibility == Visibility.Collapsed);
            if (index < 0) return;
            pendingTab = Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
                pendingTab = null;
                PrepareTab(index);
                QueueTabPreparation();
            }));
        }

        public void SelectTab(int index)
        {
            if (index < 0 || index > 2) index = 0;
            ++tabVersion;
            if (currentTabIndex == index) return;
            if (currentTabIndex >= 0) tabPanels[currentTabIndex].Visibility = Visibility.Hidden;
            currentTabIndex = index;

            bool prevInit = initializing;
            initializing = true;
            try
            {
                if (index == 0) TabMissionBtn.IsChecked = true;
                else if (index == 1) TabDisplayBtn.IsChecked = true;
                else TabPatchBtn.IsChecked = true;
            }
            finally
            {
                initializing = prevInit;
            }

            PrepareTab(index);
            if (index == 1) UpdateDgVoodooButtonState();
            tabPanels[index].Visibility = Visibility.Visible;

            bool isPatch = (index == 2);
            ContextualFooter.Visibility = isPatch ? Visibility.Collapsed : Visibility.Visible;

            LaunchBtn.IsDefault = !isPatch;
            CancelBtn.IsCancel = !isPatch;
            InstallBtn.IsDefault = isPatch;
            var peer = UIElementAutomationPeer.FromElement(this);
            if (peer != null) peer.InvalidatePeer();
        }

        void ReportSaveFailure(Exception ex)
        {
            string message = "无法保存设置，本次仍可继续使用。\n" + ex.Message;
            Log(message);
            MessageBox.Show(this, message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        public void ApplyConfigToUi(LaunchConfig cfg)
        {
            if (cfg == null) cfg = LauncherConfigStore.CreateDefault();
            initializing = true;
            try
            {
                ApplyDisplayConfigFields(cfg);
                int d = LauncherConfigStore.ClampDifficulty(cfg.Difficulty);
                if (d == 0) DiffEasyRadio.IsChecked = true;
                else if (d == 2) DiffHardRadio.IsChecked = true;
                else DiffNormalRadio.IsChecked = true;
                preferredCampaignMode = cfg.CampaignMode;
                UnlockAllToggle.IsChecked = cfg.UnlockAllMissions;
                initialMission = MissionCatalog.Find(cfg.MissionToken);
                currentFaction = initialMission == null ? MissionFaction.Icp : initialMission.Faction;
                SelectFactionRadio(currentFaction);
                if (MissionTabPanel.Visibility != Visibility.Collapsed) PopulateMissionList(currentFaction);
            }
            finally
            {
                initializing = false;
            }
            RefreshPatchState();
            RefreshUiState();
        }

        void InitPatchOptions(CliOptions cli)
        {
            UpdatePath.Text = (cli == null ? null : cli.UpdateSource) ?? "";
            UpdateBrowse.Click += delegate {
                string picked = FolderPicker.Pick(new WindowInteropHelper(this).Handle, "Patch 1.5 · files.bf + US.bf",
                    "选择目录", PatchCore.NormalizeDir(UpdatePath.Text));
                if (picked != null) UpdatePath.Text = picked;
            };
            string initialArch = (cli != null && !string.IsNullOrEmpty(cli.PatchArch)) ? cli.PatchArch.ToLowerInvariant() : "auto";
            // Auto with no source preserves the CLI's explicit --arch none on GUI startup.
            DgPath.Text = cli == null || initialArch == "none" ? "" : cli.DgSource ?? "";
            var sources = new ContextMenu {
                PlacementTarget = DgBrowse,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
            };
            var zip = new MenuItem { Header = "ZIP 文件…" };
            var folder = new MenuItem { Header = "解压目录…" };
            zip.Click += delegate {
                var picker = new Microsoft.Win32.OpenFileDialog { Filter = "dgVoodoo2 v2.87.8 (*.zip)|*.zip" };
                if (picker.ShowDialog(this) == true) DgPath.Text = picker.FileName;
            };
            folder.Click += delegate {
                string selected = FolderPicker.Pick(new WindowInteropHelper(this).Handle,
                    "dgVoodoo2 v2.87.8", "选择目录", PatchCore.NormalizeDir(DgPath.Text));
                if (!string.IsNullOrEmpty(selected)) DgPath.Text = selected;
            };
            sources.Items.Add(zip);
            sources.Items.Add(folder);
            DgBrowse.ContextMenu = sources;
            DgBrowse.Click += delegate { sources.IsOpen = true; };
            switch (initialArch)
            {
                case "arm64": ArchArm.IsChecked = true; break;
                case "x86": ArchX86.IsChecked = true; break;
                default: ArchAuto.IsChecked = true; break;
            }
            ForceToggle.IsChecked = cli != null && cli.PatchForce;
            ShortcutToggle.IsChecked = cli != null && cli.PatchShortcut;
        }

        void ApplyDisplayConfigFields(LaunchConfig cfg)
        {
            PolishToggle.IsChecked = cfg.EnablePolish;

            bool matched = false;
            if (cfg.Width == 0 && cfg.Height == 0)
            {
                ResGame.IsChecked = true;
                CustomWBox.Text = "1920";
                CustomHBox.Text = "1080";
                matched = true;
            }
            else
            {
                for (int i = 0; i < presets.Count; i++)
                {
                    if (presets[i].Width == cfg.Width && presets[i].Height == cfg.Height)
                    {
                        presets[i].Radio.IsChecked = true;
                        CustomWBox.Text = cfg.Width.ToString(CultureInfo.InvariantCulture);
                        CustomHBox.Text = cfg.Height.ToString(CultureInfo.InvariantCulture);
                        matched = true;
                        break;
                    }
                }
            }

            if (!matched)
            {
                ResCustom.IsChecked = true;
                CustomWBox.Text = (cfg.Width > 0 ? cfg.Width : 1920).ToString(CultureInfo.InvariantCulture);
                CustomHBox.Text = (cfg.Height > 0 ? cfg.Height : 1080).ToString(CultureInfo.InvariantCulture);
            }
        }

        void SelectFactionRadio(MissionFaction faction)
        {
            if (faction == MissionFaction.Ghost) FactionGhostRadio.IsChecked = true;
            else if (faction == MissionFaction.Other) FactionOtherRadio.IsChecked = true;
            else FactionIcpRadio.IsChecked = true;
        }

        void PopulateMissionList(MissionFaction faction)
        {
            bool tutorial = faction == MissionFaction.Other;
            CampaignModeToggle.IsEnabled = !tutorial;
            CampaignModeToggle.IsChecked = !tutorial && preferredCampaignMode;

            var missions = MissionCatalog.GetByFaction(faction);
            MissionList.ItemsSource = missions;
            FactionCountText.Text = string.Format(CultureInfo.InvariantCulture, "共 {0} 关", missions.Count);
            // A CLI selection only locates the row. The footer always opens the main menu.
            MissionEntry target = initialMission ?? (missions.Count == 0 ? null : missions[0]);
            MissionList.SelectedItem = initialMission;
            if (target != null) MissionList.ScrollIntoView(target);
            initialMission = null;
        }

        string ActiveDgVoodooCplPath
        {
            get { return System.IO.Path.Combine(activeGameDir ?? baseDirPath, "dgVoodooCpl.exe"); }
        }

        void UpdateDgVoodooButtonState()
        {
            bool exists = !folderPending && !string.IsNullOrEmpty(activeGameDir) && File.Exists(ActiveDgVoodooCplPath);
            DgVoodooBtn.IsEnabled = exists;
            DgVoodooBtn.ToolTip = exists
                ? "打开游戏目录中的 dgVoodooCpl.exe 图形兼容层控制面板"
                : "当前游戏目录未找到 dgVoodooCpl.exe";
        }

        void RegisterPreset(RadioButton rb, int w, int h)
        {
            presets.Add(new PresetEntry { Radio = rb, Width = w, Height = h });
        }

        void WireEvents()
        {
            TabMissionBtn.Checked += (s, e) => { if (!initializing) SelectTab(0); };
            TabDisplayBtn.Checked += (s, e) => { if (!initializing) SelectTab(1); };
            TabPatchBtn.Checked += (s, e) => { if (!initializing) SelectTab(2); };

            GoToPatchLinkBtn.Click += (s, e) => SelectTab(2);
            GoToCampaignBtn.Click += (s, e) => SelectTab(0);

            CampaignModeToggle.Click += delegate { preferredCampaignMode = CampaignModeToggle.IsChecked == true; };

            FactionIcpRadio.Checked += (s, e) => OnFactionChanged(MissionFaction.Icp);
            FactionGhostRadio.Checked += (s, e) => OnFactionChanged(MissionFaction.Ghost);
            FactionOtherRadio.Checked += (s, e) => OnFactionChanged(MissionFaction.Other);

            MissionList.AddHandler(Button.ClickEvent, new RoutedEventHandler(OnLoadMission));

            for (int i = 0; i < presets.Count; i++)
                presets[i].Radio.Checked += OnSelectionChanged;

            ResGame.Checked += OnSelectionChanged;
            ResCustom.Checked += OnCustomChecked;

            CustomRowBorder.MouseLeftButtonDown += (s, e) =>
            {
                if (ResCustom.IsChecked != true) ResCustom.IsChecked = true;
            };

            CustomWBox.GotKeyboardFocus += OnCustomBoxFocused;
            CustomHBox.GotKeyboardFocus += OnCustomBoxFocused;
            CustomWBox.TextChanged += OnCustomTextChanged;
            CustomHBox.TextChanged += OnCustomTextChanged;
            CustomWBox.PreviewTextInput += OnNumericPreviewInput;
            CustomHBox.PreviewTextInput += OnNumericPreviewInput;
            DataObject.AddPastingHandler(CustomWBox, OnNumericPasting);
            DataObject.AddPastingHandler(CustomHBox, OnNumericPasting);

            DgVoodooBtn.Click += OnOpenDgVoodooClick;

            CancelBtn.Click += (s, e) => { ResultConfig = null; Close(); };
            LaunchBtn.Click += delegate { Launch(null); };

            // Patch tab events
            DirBox.TextChanged += OnFolderChanged;
            UpdatePath.TextChanged += (s, e) => {
                UpdatePath.ToolTip = UpdatePath.Text;
                UpdateSourceButtons();
            };
            DgPath.TextChanged += (s, e) => UpdateSourceButtons();
            CleanExeBtn.Click += async (s, e) => await RunCleanOfficialExe(false);
            DgInstallBtn.Click += async (s, e) => await RunInstallDgVoodoo(false);
            UpdateOnlyBtn.Click += async (s, e) => await RunUpdateAction("upgrade");
            UndoUpdateBtn.Click += async (s, e) => await RunUpdateAction("undo-upgrade");
            LogToggleBtn.Click += (s, e) => SetLogVisible(LogPanel.Visibility != Visibility.Visible);
            ForceToggle.Checked += (s, e) => RefreshPatchState();
            ForceToggle.Unchecked += (s, e) => RefreshPatchState();
            BrowseBtn.Click += (s, e) => BrowsePatchDir();
            SuggestBtn.Click += (s, e) => { if (lastValidation.SuggestedRoot != null) DirBox.Text = lastValidation.SuggestedRoot; };
            InstallBtn.Click += async (s, e) => await RunPatch(false);
            RestoreEnglishBtn.Click += async (s, e) => await RunPatch(true);

            PreviewDragEnter += OnDragEnterOver;
            PreviewDragOver += OnDragEnterOver;
            PreviewDragLeave += OnDragLeave;
            PreviewDrop += OnDrop;
        }

        // A slow result from a previous path must never enable actions for a new one.
        async void OnFolderChanged(object sender, TextChangedEventArgs e)
        {
            if (settingInitialFolder) return;
            int version = ++folderVersion;
            string path = DirBox.Text;
            ResetConfigToggle.IsChecked = false;
            activeGameDir = null;
            lastValidation = new ValidationResult { State = ValidationState.Empty };
            SetIdleProgress();
            RefreshUiState();
            ShowFolderPending();
            if (DirBox.IsKeyboardFocused) await Task.Delay(120);
            if (version != folderVersion) return;
            var result = await Task.Run(() => PatchCore.ValidateGameDir(path));
            if (version != folderVersion) return;
            result = await PrepareFolderWithIjl15(result);
            if (version == folderVersion) ApplyFolder(result);
        }

        async Task<ValidationResult> PrepareFolderWithIjl15(ValidationResult result)
        {
            if (result == null || result.NormalizedDir == null || result.FoundExePath == null) return result;
            try
            {
                bool changed = await Task.Run(() => PatchCore.EnsureIjl15Dll(result, false, Log));
                if (changed) return await Task.Run(() => PatchCore.ValidateGameDir(result.NormalizedDir));
            }
            catch (Exception ex)
            {
                Log("警告：无法自动复制 ijl15.dll：" + ex.Message);
            }
            return result;
        }

        void ShowFolderPending()
        {
            folderPending = true;
            ++sourceVersion;
            ForceToggle.IsEnabled = false;
            ShowVerification(null);
            UpdateOnlyBtn.IsEnabled = UndoUpdateBtn.IsEnabled = false;
            CleanExeBtn.IsEnabled = false;
            DgInstallBtn.IsEnabled = false;
            DgVoodooBtn.IsEnabled = false;
            InstallBtn.IsEnabled = RestoreEnglishBtn.IsEnabled = LaunchBtn.IsEnabled = false;
            SuggestBtn.Visibility = Visibility.Collapsed;
            SetPatchStatus("info", "正在检查游戏文件…", "");
        }

        void ApplyFolder(ValidationResult result)
        {
            folderPending = false;
            lastValidation = result;
            activeGameDir = result.NormalizedDir ?? (string.IsNullOrWhiteSpace(DirBox.Text) ? baseDirPath : null);
            RefreshPatchState();
            RefreshUiState();
        }

        void OnClosing(object sender, CancelEventArgs e)
        {
            if (launchBusy) { e.Cancel = true; return; }
            if (patchBusy)
            {
                e.Cancel = true;
                MessageBox.Show(
                    this,
                    "正在写入文件，请等待当前操作完成后再关闭窗口。",
                    "请稍候",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        }

        // ============================================================ Tab 1 & 2 handlers

        void OnFactionChanged(MissionFaction faction)
        {
            if (initializing) return;
            currentFaction = faction;
            PopulateMissionList(faction);
        }

        void OnLoadMission(object sender, RoutedEventArgs e)
        {
            var button = e.OriginalSource as Button;
            var mission = button == null ? null : button.DataContext as MissionEntry;
            if (mission == null || !button.IsEnabled) return;
            e.Handled = true;
            Launch(mission);
        }

        void OnOpenDgVoodooClick(object sender, RoutedEventArgs e)
        {
            string cpl = ActiveDgVoodooCplPath;
            if (!File.Exists(cpl))
            {
                UpdateDgVoodooButtonState();
                return;
            }
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = cpl,
                    WorkingDirectory = System.IO.Path.GetDirectoryName(cpl),
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    "无法打开 dgVoodooCpl.exe：\n" + ex.Message,
                    "打开失败",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        void OnSelectionChanged(object sender, RoutedEventArgs e)
        {
            if (initializing) return;
            RefreshUiState();
        }

        void OnCustomChecked(object sender, RoutedEventArgs e)
        {
            if (initializing) return;
            RefreshUiState();
        }

        void OnCustomBoxFocused(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (initializing) return;
            if (ResCustom.IsChecked != true)
                ResCustom.IsChecked = true;
        }

        void OnCustomTextChanged(object sender, TextChangedEventArgs e)
        {
            if (initializing) return;
            if (ResCustom.IsChecked != true)
                ResCustom.IsChecked = true;
            else
                RefreshUiState();
        }

        void OnNumericPreviewInput(object sender, TextCompositionEventArgs e)
        {
            for (int i = 0; i < e.Text.Length; i++)
            {
                if (e.Text[i] < '0' || e.Text[i] > '9')
                {
                    e.Handled = true;
                    return;
                }
            }
        }

        void OnNumericPasting(object sender, DataObjectPastingEventArgs e)
        {
            if (!e.DataObject.GetDataPresent(DataFormats.Text))
            {
                e.CancelCommand();
                return;
            }
            string raw = e.DataObject.GetData(DataFormats.Text) as string;
            if (string.IsNullOrEmpty(raw))
            {
                e.CancelCommand();
                return;
            }
            for (int i = 0; i < raw.Length; i++)
            {
                if (raw[i] < '0' || raw[i] > '9')
                {
                    e.CancelCommand();
                    return;
                }
            }
        }

        bool TryGetSelectedResolution(out int width, out int height, out bool isCustomInvalid)
        {
            width = 0;
            height = 0;
            isCustomInvalid = false;

            if (ResGame.IsChecked == true)
                return true;

            if (ResCustom.IsChecked == true)
            {
                int w, h;
                bool okW = int.TryParse((CustomWBox.Text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out w);
                bool okH = int.TryParse((CustomHBox.Text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out h);
                if (!okW || !okH || !LauncherConfigStore.IsValidCustomResolution(w, h))
                {
                    isCustomInvalid = true;
                    return false;
                }
                width = w;
                height = h;
                return true;
            }

            for (int i = 0; i < presets.Count; i++)
            {
                if (presets[i].Radio.IsChecked == true)
                {
                    width = presets[i].Width;
                    height = presets[i].Height;
                    return true;
                }
            }

            return true;
        }

        void RefreshUiState()
        {
            bool installed = IsGameInstalled;

            TabPatchDot.Visibility = installed ? Visibility.Collapsed : Visibility.Visible;
            NotInstalledNoticeBox.Visibility = installed ? Visibility.Collapsed : Visibility.Visible;

            bool customSelected = ResCustom.IsChecked == true;
            CustomRowBorder.Background = customSelected ? BlueBg : SlateBg;
            CustomRowBorder.BorderBrush = customSelected ? Blue : SlateBorder;
            CustomWBox.Opacity = customSelected ? 1.0 : 0.78;
            CustomHBox.Opacity = customSelected ? 1.0 : 0.78;

            int w, h;
            bool customInvalid;
            bool valid = TryGetSelectedResolution(out w, out h, out customInvalid);

            LaunchBtn.IsEnabled = installed && valid && !patchBusy && !folderPending;
            LaunchBtn.ToolTip = !installed ? "请先在「补丁安装」页完成安装"
                : customInvalid ? "请修正自定义分辨率" : "进入游戏主菜单";

            // Validation error or >1440p HUD warning
            if (customInvalid)
            {
                ResNoticeBox.Background = RedBg;
                ResNoticeBox.BorderBrush = RedBorder;
                ResNoticeIcon.Foreground = RedText;
                ResNoticeIcon.Text = "\uEA39";
                ResNoticeText.Foreground = RedText;
                ResNoticeText.Text = "自定义分辨率须在 640×480 至 3840×2160 之间";
                ResNoticeBox.Visibility = Visibility.Visible;
            }
            else if (valid && LauncherConfigStore.IsAbove1440p(w, h))
            {
                ResNoticeBox.Background = AmberBg;
                ResNoticeBox.BorderBrush = AmberBorder;
                ResNoticeIcon.Foreground = AmberText;
                ResNoticeIcon.Text = "\uE7BA";
                ResNoticeText.Foreground = AmberText;
                ResNoticeText.Text = "高于 1440p 时固定像素 HUD 与 16px 文字会偏小，建议 1920×1080 或 2560×1440";
                ResNoticeBox.Visibility = Visibility.Visible;
            }
            else
            {
                ResNoticeBox.Visibility = Visibility.Collapsed;
            }

        }

        async void Launch(MissionEntry mission)
        {
            if (patchBusy || launchBusy || folderPending) return;
            if (!IsGameInstalled)
            {
                SelectTab(2);
                return;
            }

            int w, h;
            bool customInvalid;
            if (!TryGetSelectedResolution(out w, out h, out customInvalid))
            {
                SelectTab(1);
                RefreshUiState();
                return;
            }

            if (startGame == null && mission != null && !MissionCatalog.HasMissionAssets(activeGameDir, mission, preferredCampaignMode))
            {
                string hint = mission.RequiresIntermission(preferredCampaignMode)
                    ? "请检查任务、新闻和地形文件。若仅缺少新闻，可关闭战役连续模式再试。"
                    : "请检查任务和地形文件是否完整。";
                MessageBox.Show(this, "无法载入「" + mission.Title + "」。" + hint, "任务文件不完整",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            int selectedDifficulty = DiffEasyRadio.IsChecked == true ? 0 : (DiffHardRadio.IsChecked == true ? 2 : 1);
            var cfg = new LaunchConfig
            {
                Width = w,
                Height = h,
                Bpp = preservedBpp,
                EnableHorPlus = true,
                EnablePolish = PolishToggle.IsChecked == true,
                Difficulty = selectedDifficulty,
                CampaignMode = preferredCampaignMode,
                UnlockAllMissions = UnlockAllToggle.IsChecked == true,
                UseEnglish = false,
                MissionToken = mission == null ? null : mission.Id
            };

            if (startGame != null)
            {
                string dir = activeGameDir;
                string error;
                launchBusy = true;
                IsEnabled = false;
                Mouse.OverrideCursor = Cursors.AppStarting;
                try
                {
                    error = await Task.Run(() => startGame(dir, cfg));
                }
                catch (Exception ex) { error = ex.Message; }
                finally
                {
                    Mouse.OverrideCursor = null;
                    IsEnabled = true;
                    launchBusy = false;
                }

                if (error != null)
                {
                    Log("启动失败：" + error);
                    ApplyFolder(PatchCore.ValidateGameDir(dir));
                    if (!IsGameInstalled)
                    {
                        SelectTab(2);
                        SetProgressVisual("failed", "启动失败", error, 0, false, false);
                    }
                    else MessageBox.Show(this, error, "启动失败", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }

            try
            {
                saveConfig(cfg);
            }
            catch (Exception ex) { ReportSaveFailure(ex); }

            ResultConfig = cfg;
            Close();
        }

        // ============================================================ Helpers

        void LoadIcons()
        {
            try
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
                {
                    if (s == null) return;
                    var dec = new IconBitmapDecoder(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                    Icon = dec.Frames[0];
                    BitmapFrame best = dec.Frames[0];
                    for (int i = 1; i < dec.Frames.Count; i++)
                    {
                        if (dec.Frames[i].PixelWidth > best.PixelWidth)
                            best = dec.Frames[i];
                    }
                    AppIcon.Source = best;
                }
            }
            catch { }
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        void ApplyTitleBarTheme()
        {
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                int dark = 1, caption = 0x0020120B /* #0B1220 as 0x00BBGGRR */, text = 0x00FFFFFF;
                DwmSetWindowAttribute(hwnd, 20, ref dark, 4);     // DWMWA_USE_IMMERSIVE_DARK_MODE
                DwmSetWindowAttribute(hwnd, 35, ref caption, 4);  // DWMWA_CAPTION_COLOR
                DwmSetWindowAttribute(hwnd, 34, ref caption, 4);  // DWMWA_BORDER_COLOR
                DwmSetWindowAttribute(hwnd, 36, ref text, 4);     // DWMWA_TEXT_COLOR
            }
            catch { }
        }

        static SolidColorBrush Hex(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }
    }
}
