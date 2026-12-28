using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;

namespace ConflictZoneLaunchCN
{
    public partial class LauncherWindow
    {
        // ============================================================ Tab 3: Patch Installer

        string CurrentPatchDir { get { return PatchCore.NormalizeDir(DirBox.Text); } }
        string lastDgVoodooArch;

        void ShowVerification(PatchVerification result)
        {
            VerifySummary.Visibility = result == null ? Visibility.Collapsed : Visibility.Visible;
            if (result == null) return;
            string exe;
            switch (result.Exe)
            {
                case "OFFICIAL_15_INCOMPATIBLE": exe = "官方 1.5 主程序（SafeDisc · 未应用补丁）"; break;
                case "OFFICIAL_15_UNPACKED": exe = "官方 1.5 主程序（已应用 SafeDisc 补丁 · 可汉化）"; break;
                case "RETAIL_INCOMPATIBLE": exe = "光盘主程序不兼容"; break;
                case "LOCALIZED": exe = "主程序已汉化"; break;
                case "NEEDS_REPAIR": exe = "主程序补丁需要修复"; break;
                case "MISSING": exe = "缺少主程序"; break;
                default: exe = "请检查主程序与备份"; break;
            }
            VerifySummary.Text = exe + "   ·   数据 " + result.Data + "   ·   " + result.Audio +
                (result.BackupOk && result.LocalizationOk ? "" : "   ·   请检查备份或汉化文件");
            VerifySummary.Foreground = result.Ok ? Green : AmberText;
        }

        Task ResumePatch()
        {
            if (autoPatchAction == "clean-exe") return RunCleanOfficialExe(true);
            if (autoPatchAction == "dgvoodoo") return RunInstallDgVoodoo(true);
            return autoPatchAction == "install" || autoPatchAction == "uninstall"
                ? RunPatch(autoPatchAction == "uninstall", true) : RunUpdateAction(autoPatchAction, true);
        }

        string SelectedArchKey()
        {
            if (ArchArm.IsChecked == true) return "arm64";
            if (ArchX86.IsChecked == true) return "x86";
            return "auto";
        }

        static bool HasUpdateFiles(string source)
        {
            return source != null && File.Exists(Path.Combine(source, "files.bf")) && File.Exists(Path.Combine(source, "US.bf"));
        }

        static bool HasDgSource(string source)
        {
            return Directory.Exists(source) || (File.Exists(source) && source.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
        }

        int sourceVersion;

        async void UpdateSourceButtons()
        {
            int version = ++sourceVersion;
            UpdateOnlyBtn.IsEnabled = DgInstallBtn.IsEnabled = false;
            DgPicker.IsEnabled = !patchBusy;
            if (patchBusy || folderPending) return;

            var v = lastValidation;
            string update = PatchCore.NormalizeDir(UpdatePath.Text);
            string dg = PatchCore.NormalizeDir(DgPath.Text);
            bool hasFolder = v.NormalizedDir != null && v.State != ValidationState.DirNotFound && v.State != ValidationState.Empty;
            UpdateOnlyBtn.ToolTip = hasFolder ? "请选择包含 files.bf 和 US.bf 的 1.5 升级目录" : "请先选择游戏目录";
            DgInstallBtn.ToolTip = v.FoundExePath == null ? "请先选择包含游戏主程序的目录" : "请选择 dgVoodoo2 的 ZIP 或解压目录";
            if (!hasFolder || (update == null && dg == null)) return;

            if (UpdatePath.IsKeyboardFocused || DgPath.IsKeyboardFocused) await Task.Delay(150);
            if (version != sourceVersion) return;
            // Only check the paths here. The installer verifies the contents before writing.
            bool hasData = false, validUpdate = false, validDg = false;
            await Task.Run(() => {
                if (update != null)
                {
                    hasData = File.Exists(Path.Combine(v.NormalizedDir, @"DATA\MOVIES\INTRO.MPG"))
                        && File.Exists(Path.Combine(v.NormalizedDir, @"DATA\MISSIONS\MISSION1.CSC"));
                    validUpdate = HasUpdateFiles(update);
                }
                validDg = HasDgSource(dg);
            });
            if (version != sourceVersion || v != lastValidation) return;
            UpdateOnlyBtn.IsEnabled = hasData && validUpdate;
            if (update != null && !hasData) UpdateOnlyBtn.ToolTip = "请先选择完整安装的游戏目录";
            else if (validUpdate) UpdateOnlyBtn.ToolTip = null;
            DgInstallBtn.IsEnabled = v.FoundExePath != null && validDg;
            if (DgInstallBtn.IsEnabled) DgInstallBtn.ToolTip = null;
        }

        void RefreshPatchState()
        {
            UpdateDgVoodooButtonState();
            bool force = ForceToggle.IsChecked == true;
            var v = lastValidation;
            bool hasBackup = v.HasBackup && !v.IsRestored;
            bool repair = (hasBackup && v.HasLocalizationBackup) || v.StaticPatched || v.IsInstalled;
            ResetConfigToggle.Visibility = hasBackup && v.HasLocalizationBackup ? Visibility.Visible : Visibility.Collapsed;
            DirBox.ToolTip = string.IsNullOrWhiteSpace(DirBox.Text) ? null : DirBox.Text;
            CleanExeBtn.Content = "应用 SafeDisc 补丁";
            CleanExeBtn.ToolTip = "在进程内为官方 SafeDisc 主程序应用 SafeDisc 补丁，并将原文件备份为 CONFLICT ZONE.exe.safedisc.bak";

            bool willCopySelf = v.NormalizedDir != null && PatchCore.WillCopySelfToDir(v.NormalizedDir);
            string selfCopySuffix = willCopySelf
                ? " 安装后将自动把启动器复制到游戏根目录。"
                : "";

            SuggestBtn.Visibility = Visibility.Collapsed;
            bool dirExists = v.NormalizedDir != null && Directory.Exists(v.NormalizedDir);
            bool forceReady = force && dirExists && v.CanInstall(true);
            if (forceReady)
            {
                SetPatchStatus("warn",
                    "已启用强制安装",
                    "仅适用于官方 1.5，可能跳过部分补丁和备份检查。");
            }
            else
            {
                switch (v.State)
                {
                    case ValidationState.Empty:
                        SetPatchStatus("info",
                            "尚未选择游戏目录",
                            v.GetMessage(false));
                        break;
                    case ValidationState.DirNotFound:
                        SetPatchStatus("error",
                            "目录不存在",
                            v.GetMessage(false));
                        break;
                    case ValidationState.Ok:
                        if (v.AudioNeedsRepair)
                        {
                            SetPatchStatus("warn", "需要更新 1.5 声音补丁", v.GetMessage(false));
                            break;
                        }
                        if (v.DllNeedsRepair)
                        {
                            SetPatchStatus("warn", "汉化组件与主程序不匹配",
                                "请点击「重新安装 / 修复」更新 hkcz.dll。默认保留原始备份和现有配置。");
                            break;
                        }
                        if (v.OfficialExe == OfficialExeKind.Unpacked15)
                        {
                            SetPatchStatus("ok",
                                "官方 1.5 主程序 · 可安装汉化补丁",
                                v.GetMessage(false));
                            break;
                        }
                        if (v.DataRevision == GameDataRevision.Base10 || v.DataRevision == GameDataRevision.Mixed)
                        {
                            SetPatchStatus("warn", "请检查游戏升级", v.GetDataHint(false));
                            break;
                        }
                        if (repair)
                        {
                            SetPatchStatus(IsGameInstalled ? "ok" : "warn",
                                IsGameInstalled ? "已安装中文补丁" : "汉化组件不完整，请修复补丁",
                                "修复会保留原始备份，默认保留现有补丁配置。" + selfCopySuffix);
                        }
                        else if (v.IsRestored)
                        {
                            SetPatchStatus("ok",
                                "验证通过 · 已还原英文原版",
                                "已找到受支持的 CONFLICT ZONE.exe（保留有原版备份），可直接安装补丁。" + selfCopySuffix);
                        }
                        else
                        {
                            SetPatchStatus("ok",
                                "主程序可用",
                                v.GetMessage(false) + selfCopySuffix);
                        }
                        break;
                    default:
                        if (v.OfficialExe == OfficialExeKind.Packed15)
                        {
                            SetPatchStatus("warn",
                                "官方 1.5 SafeDisc 主程序",
                                "检测到官方 1.5 SafeDisc 主程序，可应用 SafeDisc 补丁。");
                            break;
                        }
                        string errTitle = v.State == ValidationState.ExeMissing
                            ? "未找到 CONFLICT ZONE.exe"
                            : "主程序特征不匹配";
                        SetPatchStatus("error",
                            errTitle,
                            v.GetMessage(false) + " 可单独升级数据与音频。安装汉化需先应用 SafeDisc 补丁，得到官方 1.5 脱壳版主程序。");
                        if (v.SuggestedRoot != null)
                        {
                            SuggestBtn.Content = "改用上级目录：" + v.SuggestedRoot;
                            SuggestBtn.Visibility = Visibility.Visible;
                        }
                        break;
                }
            }

            if (!forceReady && v.FoundExePath != null && (v.State != ValidationState.Ok ||
                (v.DataRevision != GameDataRevision.Base10 && v.DataRevision != GameDataRevision.Mixed)))
                StatusText.Text += " " + v.GetDataHint(false);

            // Primary install button label
            if (force && v.CanInstall(true))
                SetInstallButton("\uE7BA", "强制安装");
            else if (repair)
                SetInstallButton("\uE90F", "重新安装 / 修复");
            else
                SetInstallButton("\uE896", "安装汉化补丁");

            if (!patchBusy && !folderPending)
            {
                ForceToggle.IsEnabled = true;
                bool hasUpdateBackup = dirExists &&
                    File.Exists(Path.Combine(v.NormalizedDir, PatchCore.UpdateBackup, "update.txt")) &&
                    !File.Exists(Path.Combine(v.NormalizedDir, PatchCore.UpdateBackup, "restored.flag"));
                UpdateSourceButtons();
                UndoUpdateBtn.IsEnabled = hasUpdateBackup && !repair;
                UndoUpdateBtn.ToolTip = !hasUpdateBackup
                    ? "未找到可撤销的 1.5 升级备份"
                    : repair
                        ? "请先还原汉化，再撤销升级"
                        : "恢复 1.5 升级前的数据与音频";
                CleanExeBtn.IsEnabled = v.OfficialExe == OfficialExeKind.Packed15 && dirExists;
                InstallBtn.IsEnabled = v.CanInstall(force);
                RestoreEnglishBtn.IsEnabled = hasBackup;
            }
        }

        void SetInstallButton(string glyph, string text)
        {
            InstallIcon.Text = glyph;
            InstallText.Text = text;
        }

        void SetPatchStatus(string kind, string title, string text)
        {
            string bg, border, fg, glyph;
            switch (kind)
            {
                case "ok": bg = "#F0FDF4"; border = "#BBF7D0"; fg = "#166534"; glyph = "\uE930"; break;
                case "warn": bg = "#FFFBEB"; border = "#FDE68A"; fg = "#92400E"; glyph = "\uE7BA"; break;
                case "error": bg = "#FEF2F2"; border = "#FECACA"; fg = "#991B1B"; glyph = "\uEA39"; break;
                default: bg = "#F8FAFC"; border = "#E2E8F0"; fg = "#475569"; glyph = "\uE946"; break;
            }
            StatusBox.Background = Hex(bg);
            StatusBox.BorderBrush = Hex(border);
            var fgb = Hex(fg);
            StatusIcon.Foreground = fgb;
            StatusTitle.Foreground = fgb;
            StatusText.Foreground = fgb;
            SuggestBtn.Foreground = fgb;
            StatusIcon.Text = glyph;
            StatusTitle.Text = title;
            StatusText.Text = text;
        }

        void SetProgressVisual(string kind, string title, string detail, double pct, bool showPct, bool showGoToCampaign)
        {
            progressKind = kind;
            bool running = kind == "running", done = kind == "done", failed = kind == "failed";
            ProgressPanel.Visibility = kind == "idle" ? Visibility.Collapsed : Visibility.Visible;
            ProgressBadge.Background = done ? GreenSoft : failed ? RedSoft : BlueSoft;
            ProgressIcon.Foreground = done ? Green : failed ? Red : BlueDark;
            ProgressIcon.FontFamily = kind == "idle" ? FontFamily : IconFont;
            ProgressIcon.FontWeight = kind == "idle" ? FontWeights.Bold : FontWeights.Normal;
            ProgressIcon.Text = running ? "\uE895" : done ? "\uE73E" : failed ? "\uE711" : "3";
            Bar.Foreground = done ? Green : failed ? Red : Blue;
            TaskbarItemInfo.ProgressState = running ? TaskbarItemProgressState.Normal :
                failed ? TaskbarItemProgressState.Error : TaskbarItemProgressState.None;
            spin.BeginAnimation(RotateTransform.AngleProperty, running
                ? new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.1)) { RepeatBehavior = RepeatBehavior.Forever }
                : null);

            ProgressTitle.Text = title;
            ProgressDetail.Text = detail ?? "";
            ProgressDetail.ToolTip = detail;
            ProgressDetail.Visibility = string.IsNullOrEmpty(detail) ? Visibility.Collapsed : Visibility.Visible;
            GoToCampaignBtn.Visibility = showGoToCampaign ? Visibility.Visible : Visibility.Collapsed;
            AnimateBar(pct);
            ProgressPct.Text = showPct ? ((int)pct) + "%" : "";
            TaskbarItemInfo.ProgressValue = pct / 100.0;
        }

        void AnimateBar(double pct)
        {
            Bar.BeginAnimation(RangeBase.ValueProperty,
                new DoubleAnimation(pct, TimeSpan.FromMilliseconds(220)) { EasingFunction = new QuadraticEase() });
        }

        void SetIdleProgress()
        {
            lastInstall = null;
            lastRestore = null;
            lastDgVoodooArch = null;
            SetProgressVisual("idle", "操作进度", "", 0, false, false);
        }

        void ShowFinishedProgress()
        {
            if (lastInstall != null)
            {
                string detail = string.Format(CultureInfo.InvariantCulture,
                    "已安装 {0} 个文件，新备份 {1} 个原文件。",
                    lastInstall.FilesWritten, lastInstall.FilesBackedUp);
                if (lastInstall.LauncherCopied)
                    detail += "已复制启动器。";
                if (shortcutRequested && !lastInstall.ShortcutCreated)
                    detail += "桌面快捷方式创建失败，请查看日志。";
                SetProgressVisual("done", "安装完成", detail, 100, true, IsGameInstalled);
            }
            else if (lastRestore != null)
            {
                string detail = string.Format(CultureInfo.InvariantCulture,
                    "已恢复 {0} 个原始文件，删除 {1} 个补丁文件。保留备份目录。",
                    lastRestore.FilesRestored, lastRestore.FilesRemoved);
                if (lastRestore.KeptRunningLauncher)
                    detail += "保留正在运行的启动器。";
                SetProgressVisual("done", "已还原原版", detail, 100, true, false);
            }
            else if (lastDgVoodooArch != null)
            {
                string detail = "dgVoodoo2 已安装（" + lastDgVoodooArch + "）。";
                SetProgressVisual("done", "dgVoodoo2 安装完成", detail, 100, true, false);
            }
        }

        void ReportProgress(int pct, string msg)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!patchBusy || progressKind != "running") return;
                AnimateBar(pct);
                ProgressPct.Text = pct + "%";
                ProgressDetail.Text = msg ?? "";
                ProgressDetail.Visibility = string.IsNullOrEmpty(msg) ? Visibility.Collapsed : Visibility.Visible;
                TaskbarItemInfo.ProgressValue = pct / 100.0;
            }));
        }

        void Log(string line)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action<string>(Log), line);
                return;
            }
            LogBox.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + line + Environment.NewLine);
            LogBox.ScrollToEnd();
        }

        void SetLogVisible(bool visible)
        {
            LogPanel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            LogToggleBtn.Content = visible ? "收起日志" : "详细日志";
        }

        void SetPatchBusy(bool state)
        {
            patchBusy = state;
            UpdatePanel.IsEnabled = !state;
            CleanExeBtn.IsEnabled = !state && lastValidation.OfficialExe == OfficialExeKind.Packed15;
            DirBox.IsEnabled = !state;
            BrowseBtn.IsEnabled = !state;
            SuggestBtn.IsEnabled = !state;
            ForceToggle.IsEnabled = !state;
            ShortcutToggle.IsEnabled = !state;
            if (state) RestoreEnglishBtn.IsEnabled = false;
            ResetConfigToggle.IsEnabled = !state;
            ArchSegment.IsEnabled = !state;
            if (state) UpdateSourceButtons();
            TabMissionBtn.IsEnabled = !state;
            TabDisplayBtn.IsEnabled = !state;
            TabPatchBtn.IsEnabled = !state;
            CancelBtn.IsEnabled = !state;
            InstallBtn.IsEnabled = !state && lastValidation.CanInstall(ForceToggle.IsChecked == true);
            LaunchBtn.IsEnabled = !state && IsGameInstalled;
            Mouse.OverrideCursor = state ? Cursors.AppStarting : null;
            if (!state) RefreshPatchState();
        }

        void BrowsePatchDir()
        {
            string initial = CurrentPatchDir;
            if (initial == null || !Directory.Exists(initial))
                initial = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string title = "选择 Conflict Zone 游戏根目录（包含 CONFLICT ZONE.exe）";
            string okLabel = "选择此文件夹";
            string picked = FolderPicker.Pick(new WindowInteropHelper(this).Handle, title, okLabel, initial);
            if (picked != null) DirBox.Text = picked;
        }

        bool Confirm(string text, string caption, MessageBoxImage img)
        {
            return MessageBox.Show(this, text, caption, MessageBoxButton.YesNo, img, MessageBoxResult.No) == MessageBoxResult.Yes;
        }

        bool EnsureWriteAccess(string dir, string guiAction)
        {
            if (PatchCore.CanWriteDirectory(dir)) return true;
            if (isAdmin)
            {
                MessageBox.Show(
                    this,
                    "无法写入目标目录（即使已是管理员）：\n" + dir +
                    "\n\n请检查目录是否只读或被其他程序占用。",
                    "无法写入",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                return false;
            }
            if (!Confirm(
                "目标目录受系统保护，需要管理员权限才能写入：\n" + dir +
                "\n\n是否以管理员身份重新启动并继续？",
                "需要管理员权限",
                MessageBoxImage.Question))
                return false;

            var sb = new StringBuilder();
            sb.Append(guiAction).Append(" --dir \"").Append(dir);
            if (dir.EndsWith("\\", StringComparison.Ordinal)) sb.Append('\\');
            sb.Append("\"");
            if (guiAction == "--gui-upgrade")
            {
                string update = PatchCore.NormalizeDir(UpdatePath.Text);
                sb.Append(" --patch-dir \"").Append(update);
                if (update.EndsWith("\\", StringComparison.Ordinal)) sb.Append('\\');
                sb.Append('"');
            }
            if (guiAction == "--gui-install" && ForceToggle.IsChecked == true) sb.Append(" --force");
            if (guiAction == "--gui-install" && ResetConfigToggle.IsChecked == true) sb.Append(" --reset-config");
            sb.Append(" --arch ").Append(SelectedArchKey());
            if ((guiAction == "--gui-install" || guiAction == "--gui-dgvoodoo") &&
                !string.IsNullOrWhiteSpace(DgPath.Text))
            {
                string source = PatchCore.NormalizeDir(DgPath.Text);
                sb.Append(" --dgvoodoo \"").Append(source);
                if (source.EndsWith("\\", StringComparison.Ordinal)) sb.Append('\\');
                sb.Append('"');
            }
            if (guiAction == "--gui-install" && ShortcutToggle.IsChecked == true) sb.Append(" --shortcut");
            sb.Append(" --lang cn");

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = Assembly.GetExecutingAssembly().Location,
                    Arguments = sb.ToString(),
                    Verb = "runas",
                    UseShellExecute = true
                });
                ResultConfig = null;
                Close();
            }
            catch (Win32Exception)
            {
                Log("用户取消了管理员权限请求。");
            }
            catch (Exception ex)
            {
                Log("提权失败：" + ex.Message);
            }
            return false;
        }

        string GetUpdateSource()
        {
            string source = PatchCore.NormalizeDir(UpdatePath.Text);
            if (HasUpdateFiles(source)) return source;
            MessageBox.Show(this, "请选择包含 files.bf 和 US.bf 的英文 1.5 升级目录。");
            return null;
        }

        string UpdateTitle(string action)
        {
            if (action == "verify") return "完整校验";
            if (action == "undo-upgrade") return "撤销 1.5 升级";
            return "英文版 1.5 升级";
        }

        void ShowUpdateResult(string action, PatchVerification result)
        {
            bool undo = action == "undo-upgrade";
            bool ok = undo || (action == "verify" ? result.Ok : result.DataOk && result.AudioOk && result.BackupOk);
            string message = !ok ? "有未通过的项目，请查看详细日志。" :
                undo ? "已恢复升级前的文件。" :
                !result.ExeOk ? "数据升级完成，主程序仍需单独处理。" :
                "已完成";
            SetProgressVisual(ok ? "done" : "failed", UpdateTitle(action), message, 100, true, false);
        }

        async Task RunCleanOfficialExe(bool auto = false)
        {
            if (patchBusy) return;
            string dir = CurrentPatchDir;
            var v = PatchCore.ValidateGameDir(DirBox.Text);
            if (v.NormalizedDir == null || !Directory.Exists(v.NormalizedDir)) return;
            if (v.OfficialExe == OfficialExeKind.Unpacked15)
            {
                lastValidation = v;
                RefreshPatchState();
                Log("官方 1.5 主程序已应用 SafeDisc 补丁，无需重复处理。");
                return;
            }
            if (v.OfficialExe != OfficialExeKind.Packed15)
            {
                lastValidation = v;
                RefreshPatchState();
                Log("未检测到可应用 SafeDisc 补丁的官方 SafeDisc 1.5 CONFLICT ZONE.exe。");
                return;
            }
            if (!auto && !Confirm(
                "要使用内置纯字节转换器在进程内为官方 SafeDisc 1.5 CONFLICT ZONE.exe 应用 SafeDisc 补丁吗？\n\n" + dir +
                "\n\n原 SafeDisc 主程序会保留为 CONFLICT ZONE.exe.safedisc.bak。应用 SafeDisc 补丁后的官方 1.5 脱壳版可直接安装汉化补丁。",
                "应用 SafeDisc 补丁", MessageBoxImage.Question)) return;
            if (!EnsureWriteAccess(dir, "--gui-clean-exe")) return;
            lastValidation = v;
            SetIdleProgress();
            ShowVerification(null);
            SetPatchBusy(true);
            string title = "正在应用 SafeDisc 补丁";
            SetProgressVisual("running", title, "正在进程内应用 SafeDisc 补丁…", 0, true, false);
            try
            {
                string backup = await Task.Run(() => PatchCore.CleanOfficialExe(v, false, ReportProgress, Log));
                lastValidation = await Task.Run(() => PatchCore.ValidateGameDir(dir));
                RefreshPatchState();
                SetProgressVisual("done", "SafeDisc 补丁已应用",
                    "SafeDisc 补丁已应用 · 可安装汉化补丁 · 备份：" + Path.GetFileName(backup),
                    100, true, false);
                SetLogVisible(false);
            }
            catch (Exception ex)
            {
                Log("错误：" + ex.Message);
                SetProgressVisual("failed", "应用 SafeDisc 补丁失败", ex.Message, Bar.Value, false, false);
                SetLogVisible(true);
                lastValidation = PatchCore.ValidateGameDir(dir);
                RefreshPatchState();
            }
            finally
            {
                SetPatchBusy(false);
                RefreshUiState();
            }
        }

        async Task RunInstallDgVoodoo(bool auto = false)
        {
            if (patchBusy) return;
            string dir = CurrentPatchDir;
            lastValidation = PatchCore.ValidateGameDir(DirBox.Text);
            RefreshPatchState();
            var v = lastValidation;
            if (v.NormalizedDir == null || !Directory.Exists(v.NormalizedDir)) return;
            if (v.FoundExePath == null)
            {
                MessageBox.Show(this,
                    "游戏目录中未找到 CONFLICT ZONE.exe。",
                    "安装 dgVoodoo2", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string archKey = SelectedArchKey();
            string source = PatchCore.NormalizeDir(DgPath.Text);
            if (!HasDgSource(source))
            {
                MessageBox.Show(this,
                    "请先选择有效的 dgVoodoo2 v2.87.8 ZIP 或目录。",
                    "安装 dgVoodoo2", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string arch = archKey == "auto" ? PatchCore.DetectOsArch() : archKey;
            if (!auto && !Confirm(
                "要安装 dgVoodoo2 v2.87.8（" + arch + "）到：\n" + dir +
                "\n\n现有的 DDraw.dll、D3DImm.dll 和 dgVoodooCpl.exe 会先备份再替换。",
                "安装 dgVoodoo2", MessageBoxImage.Question)) return;
            if (!EnsureWriteAccess(dir, "--gui-dgvoodoo")) return;
            lastValidation = v;
            SetIdleProgress();
            ShowVerification(null);
            SetPatchBusy(true);
            SetProgressVisual("running", "正在安装 dgVoodoo2…",
                "正在准备 dgVoodoo2 " + arch + "…", 0, true, false);
            try
            {
                await Task.Run(() => PatchCore.InstallDgVoodoo2(v, archKey, source, false, ReportProgress, Log));
                // The next localization/repair step should reuse the installed wrapper.
                DgPath.Clear();
                ArchAuto.IsChecked = true;
                lastDgVoodooArch = arch;
                lastValidation = await Task.Run(() => PatchCore.ValidateGameDir(dir));
                RefreshPatchState();
                ShowFinishedProgress();
                SetLogVisible(false);
            }
            catch (Exception ex)
            {
                Log("错误：" + ex.Message);
                SetProgressVisual("failed", "dgVoodoo2 安装失败", ex.Message, Bar.Value, false, false);
                SetLogVisible(true);
                lastDgVoodooArch = null;
                lastValidation = PatchCore.ValidateGameDir(dir);
                RefreshPatchState();
            }
            finally
            {
                SetPatchBusy(false);
                RefreshUiState();
            }
        }

        async Task RunUpdateAction(string action, bool auto = false)
        {
            if (patchBusy) return;
            string dir = CurrentPatchDir;
            if (!Directory.Exists(dir)) return;
            bool verify = action == "verify", undo = action == "undo-upgrade";
            string source = verify || undo ? null : GetUpdateSource();
            if (!verify)
            {
                if (!undo && source == null) return;
                string prompt = undo
                    ? "恢复 1.5 升级前的数据和音频吗？"
                    : "升级英文版数据、EdLand 和音频吗？将保留游戏主程序及原始 MP3。";
                if (!auto && !Confirm(prompt + "\n\n" + dir, "Conflict Zone 1.5", MessageBoxImage.Question)) return;
                if (!EnsureWriteAccess(dir, "--gui-" + action)) return;
            }
            SetIdleProgress();
            ShowVerification(null);
            SetPatchBusy(true);
            string title = UpdateTitle(action);
            SetProgressVisual("running", title, "", 0, !verify, false);
            try
            {
                var result = await Task.Run(() => {
                    if (undo) PatchCore.UndoUpdate(dir, false, ReportProgress);
                    else if (!verify) PatchCore.Upgrade(PatchCore.ValidateGameDir(dir), source, false, ReportProgress, Log);
                    return PatchCore.VerifyAll(PatchCore.ValidateGameDir(dir), false, Log);
                });
                ShowVerification(result);
                ShowUpdateResult(action, result);
                SetLogVisible(progressKind == "failed");
            }
            catch (Exception ex)
            {
                Log(ex.Message);
                SetProgressVisual("failed", title, ex.Message, Bar.Value, false, false);
                SetLogVisible(true);
            }
            finally
            {
                lastValidation = PatchCore.ValidateGameDir(dir);
                SetPatchBusy(false);
                RefreshUiState();
            }
        }

        async Task RunPatch(bool restore, bool auto = false)
        {
            if (patchBusy) return;
            // Confirm the selected path again before a destructive operation.
            lastValidation = PatchCore.ValidateGameDir(DirBox.Text);
            RefreshPatchState();
            bool force = ForceToggle.IsChecked == true;
            var v = lastValidation;
            string dir = v.NormalizedDir;
            if (restore ? (!v.HasBackup || v.IsRestored) : !v.CanInstall(force)) return;

            if (!auto && restore && !Confirm(
                "恢复安装前的文件并移除补丁新增文件：\n" + dir +
                "\n\n确定继续吗？",
                "确认还原", MessageBoxImage.Question)) return;
            if (!auto && !restore && v.State != ValidationState.Ok && !Confirm(
                v.GetMessage(false) + "\n\n仍要强制安装到以下目录吗？\n" + dir,
                "确认强制安装", MessageBoxImage.Warning)) return;
            string source = PatchCore.NormalizeDir(DgPath.Text);
            if (!restore &&
                ((source == null && (SelectedArchKey() != "auto" || !string.IsNullOrWhiteSpace(DgPath.Text))) ||
                (source != null && !HasDgSource(source))))
            {
                MessageBox.Show(this, "请选择有效的 dgVoodoo2 ZIP 或目录。");
                return;
            }
            if (!EnsureWriteAccess(dir, restore ? "--gui-uninstall" : "--gui-install")) return;
            lastDgVoodooArch = null;
            ShowVerification(null);

            string arch = SelectedArchKey();
            bool reset = ResetConfigToggle.IsChecked == true;
            shortcutRequested = ShortcutToggle.IsChecked == true;
            restoring = restore;
            SetPatchBusy(true);
            SetProgressVisual("running",
                restore ? "正在还原原始文件…" :
                    "正在安装中文补丁…",
                restore ? "正在恢复备份文件…" : "正在校验并写入文件…",
                0, true, false);
            try
            {
                if (restore)
                {
                    lastRestore = await Task.Run(() => PatchCore.Uninstall(dir, false, ReportProgress, Log));
                    lastInstall = null;
                }
                else
                {
                    lastInstall = await Task.Run(() => PatchCore.Install(v, arch, force, shortcutRequested, false, ReportProgress, Log, reset, source));
                    lastRestore = null;
                    if (source != null)
                    {
                        DgPath.Clear();
                        ArchAuto.IsChecked = true;
                    }
                    if (shortcutRequested && !lastInstall.ShortcutCreated) SetLogVisible(true);
                }
                ResetConfigToggle.IsChecked = false;
                lastValidation = await Task.Run(() => PatchCore.ValidateGameDir(dir));
                RefreshPatchState();
                ShowFinishedProgress();
            }
            catch (Exception ex)
            {
                Log("错误：" + ex.Message);
                SetProgressVisual("failed", PatchFailureTitle, ex.Message, Bar.Value, false, false);
                SetLogVisible(true);
                lastValidation = PatchCore.ValidateGameDir(dir);
                RefreshPatchState();
            }
            finally
            {
                SetPatchBusy(false);
                RefreshUiState();
            }
        }

        string PatchFailureTitle
        {
            get { return restoring ? "还原失败" : "安装失败"; }
        }

        // ============================================================ Drag & Drop

        bool ApplyDrop(string path)
        {
            if (patchBusy || launchBusy || string.IsNullOrWhiteSpace(path)) return false;
            bool isFolder = Directory.Exists(path);
            if (!isFolder && !File.Exists(path)) return false;
            string folder = isFolder ? path : Path.GetDirectoryName(path);
            string name = Path.GetFileName(path);
            var names = StringComparer.OrdinalIgnoreCase;
            if (!isFolder && path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                DgPath.Text = path;
            else if (!isFolder && names.Equals(name, "dgVoodooCpl.exe"))
                DgPath.Text = folder;
            else if (!isFolder && (names.Equals(name, "files.bf") || names.Equals(name, "US.bf")))
                UpdatePath.Text = folder;
            else if (!isFolder && !names.Equals(name, PatchCore.TargetExeName) && !names.Equals(name, PatchCore.DirectExeName))
                return false;
            else if (PatchCore.FindLaunchableGameExe(folder) != null)
                DirBox.Text = folder;
            else if (HasUpdateFiles(folder))
                UpdatePath.Text = folder;
            else if (File.Exists(Path.Combine(folder, "dgVoodooCpl.exe")) || DgPicker.IsMouseOver)
                DgPath.Text = folder;
            else if (UpdatePanel.IsMouseOver)
                UpdatePath.Text = folder;
            else
                DirBox.Text = folder;

            SelectTab(2);
            return true;
        }

        void OnDragEnterOver(object sender, DragEventArgs e)
        {
            bool ok = !patchBusy && e.Data.GetDataPresent(DataFormats.FileDrop);
            e.Effects = ok ? DragDropEffects.Link : DragDropEffects.None;
            if (ok && DropOverlay.Visibility != Visibility.Visible)
            {
                DropOverlay.Visibility = Visibility.Visible;
                DropOverlay.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)));
            }
            e.Handled = true;
        }

        void OnDragLeave(object sender, DragEventArgs e)
        {
            var p = e.GetPosition(this);
            if (p.X <= 0 || p.Y <= 0 || p.X >= ActualWidth || p.Y >= ActualHeight)
                DropOverlay.Visibility = Visibility.Collapsed;
        }

        void OnDrop(object sender, DragEventArgs e)
        {
            DropOverlay.Visibility = Visibility.Collapsed;
            e.Handled = true;
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths != null && paths.Length > 0 && ApplyDrop(paths[0])) Activate();
        }
    }
}
