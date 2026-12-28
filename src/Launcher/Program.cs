using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace ConflictZoneLaunchCN
{
    public static class LauncherUi
    {
        public static LauncherDialogResult ResolveLaunch(string baseDir, CliOptions cli, Func<string, LaunchConfig, string> startGame = null)
        {
            LaunchConfig saved = LauncherConfigStore.Load();
            LaunchConfig effective = LauncherConfigStore.ApplyCli(saved, cli);
            if (cli != null && cli.SkipDialog)
                return new LauncherDialogResult { Config = effective, GameDir = string.IsNullOrEmpty(cli.PatchDir)
                    ? baseDir : PatchCore.NormalizeDir(cli.PatchDir) };

            return ShowDialogWpf(effective, cli, baseDir, startGame);
        }

        // Kept out-of-line so skipping the dialog (or running patch CLI) never JIT-loads WPF assemblies.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static LauncherDialogResult ShowDialogWpf(LaunchConfig initialConfig, CliOptions cli, string baseDir, Func<string, LaunchConfig, string> startGame)
        {
            return LauncherWindow.ShowDialogAndSave(initialConfig, cli, baseDir, startGame);
        }
    }

    static partial class Program
    {
        static bool headless;

        static void Fail(string msg, bool en = false)
        {
            if (headless) { Console.Error.WriteLine("ERROR: " + msg); return; }
            MessageBoxW(
                IntPtr.Zero,
                msg,
                en ? "Conflict Zone v1.5 Launcher" : "战争启示录 v1.5 启动器",
                0x10);
        }

        static int RunPatchCli(CliOptions cli, bool en)
        {
            string mode = cli.PatchMode;
            string dir = cli.PatchDir;

            if (mode == "help")
            {
                Console.WriteLine("Conflict Zone v1.5 Chinese Launcher & Patch Installer (32-bit x86)");
                Console.WriteLine("Usage:");
                Console.WriteLine("  ConflictZone_LaunchCN.exe                                                     (3-tab Chinese GUI)");
                Console.WriteLine("  ConflictZone_LaunchCN.exe --verify --dir \"<GameDir>\" [--patch-dir \"<UserPatchDir>\"]");
                Console.WriteLine("  ConflictZone_LaunchCN.exe --upgrade --dir \"<GameDir>\" --patch-dir \"<UserPatchDir>\"");
                Console.WriteLine("    Deploys English v1.5 DATA, EdLand and PCM audio from the user-supplied Patch folder.");
                Console.WriteLine("    Keeps the current EXE and original MP3s.");
                Console.WriteLine("  ConflictZone_LaunchCN.exe --undo-upgrade --dir \"<GameDir>\" (restore localization first)");
                Console.WriteLine("  ConflictZone_LaunchCN.exe --install --dir \"<GameDir>\" [--patch-dir \"<UserPatchDir>\"] [--force] [--dgvoodoo <ZIP-or-folder>] [--arch auto|arm64|x86|none] [--shortcut] [--reset-config]");
                Console.WriteLine("    --patch-dir points to the user-supplied Patch folder and upgrades and localizes in one transaction. Requires the official 1.5 unpacked EXE.");
                Console.WriteLine("    Auto skips dgVoodoo2 without a source. Use v2.87.8. Repair keeps dgVoodoo.conf and hkcz.ini unless --reset-config is set.");
                Console.WriteLine("  ConflictZone_LaunchCN.exe --uninstall --dir \"<GameDir>\"");
                Console.WriteLine("  ConflictZone_LaunchCN.exe --clean-exe --dir \"<GameDir>\"");
                Console.WriteLine("    Applies SafeDisc Patch to the official SafeDisc 1.5 EXE in-process with the built-in byte converter.");
                Console.WriteLine("    Keeps the packed original as CONFLICT ZONE.exe.safedisc.bak. The resulting official 1.5");
                Console.WriteLine("    unpacked EXE can then be localized with --install.");
                Console.WriteLine("  ConflictZone_LaunchCN.exe [--lang cn|en] [--res WxH|game] [--bpp 16|32]");
                Console.WriteLine("                            [--mission <id|script>] [--difficulty 0|1|2]");
                Console.WriteLine("                            [--campaign|--no-campaign] [--unlock-all] [--horplus|--no-horplus]");
                Console.WriteLine("                            [--polish|--no-polish] [--tab mission|display|patch] [--auto|--select] [--dir <GameDir>]");
                Console.WriteLine("  The GUI launches the Chinese game with Hor+ enabled. For the original English game, use --en --auto.");
                Console.WriteLine("  --trace-tabs  Save UI timing events to %LOCALAPPDATA%\\ConflictZone_CN on window close.");
                return 0;
            }
            if (string.IsNullOrWhiteSpace(dir))
            {
                Console.WriteLine("ERROR: --dir <GameDir> is required.");
                return 1;
            }
            try
            {
                var vr = PatchCore.ValidateGameDir(dir);
                if (mode == "verify") return PatchCore.VerifyAll(vr, en, Console.WriteLine, cli.UpdateSource).ExitCode;
                if (mode == "clean-exe")
                {
                    if (!Directory.Exists(vr.NormalizedDir))
                    {
                        Console.WriteLine("ERROR: " + vr.GetMessage(en));
                        return 2;
                    }
                    if (vr.OfficialExe == OfficialExeKind.Unpacked15)
                    {
                        Console.WriteLine(en ? "SafeDisc Patch is already applied to the official 1.5 EXE." : "官方 1.5 主程序已应用 SafeDisc 补丁，无需重复处理。");
                        Console.WriteLine("EXE_SHA256=" + PatchCore.Digest(vr.FoundExePath));
                        return 0;
                    }
                    if (vr.OfficialExe != OfficialExeKind.Packed15)
                    {
                        Console.WriteLine("ERROR: " + (en
                            ? "The game folder does not contain the official SafeDisc 1.5 CONFLICT ZONE.exe for SafeDisc Patch."
                            : "游戏目录中的 CONFLICT ZONE.exe 不是可应用 SafeDisc 补丁的官方 SafeDisc 1.5 主程序（SHA-256 63CBC489...785A）。"));
                        return 2;
                    }
                    if (!PatchCore.CanWriteDirectory(vr.NormalizedDir))
                    {
                        Console.WriteLine("ERROR: Cannot write to target directory: " + dir);
                        return 3;
                    }
                    int lastClean = -1;
                    Action<int, string> cleanProgress = (p, m) => { if (p / 10 != lastClean) { lastClean = p / 10; Console.WriteLine("[{0,3}%] {1}", p, m); } };
                    PatchCore.CleanOfficialExe(vr, en, cleanProgress, Console.WriteLine);
                    var after = PatchCore.ValidateGameDir(vr.NormalizedDir);
                    Console.WriteLine("STATE=" + after.State + " | EXE=OFFICIAL_15_UNPACKED | " + after.GetMessage(en));
                    return 0;
                }
                // Restoration needs a backup, even if the game executable was removed.
                if (!Directory.Exists(vr.NormalizedDir) ||
                    (mode == "install" && !vr.CanInstall(cli.PatchForce && cli.UpdateSource == null)) ||
                    (mode == "uninstall" && !vr.HasBackup && vr.State != ValidationState.Ok))
                {
                    Console.WriteLine("ERROR: " + vr.GetMessage(en));
                    return 2;
                }
                if (!PatchCore.CanWriteDirectory(vr.NormalizedDir))
                {
                    Console.WriteLine("ERROR: Cannot write to target directory: " + dir);
                    return 3;
                }
                int last = -1;
                Action<int, string> progress = (p, m) => { if (p / 10 != last) { last = p / 10; Console.WriteLine("[{0,3}%] {1}", p, m); } };
                if (mode == "install")
                    PatchCore.Install(vr, cli.PatchArch, cli.PatchForce, cli.PatchShortcut, en, progress, Console.WriteLine, cli.ResetConfig, cli.DgSource, cli.UpdateSource);
                else if (mode == "upgrade")
                    PatchCore.Upgrade(vr, cli.UpdateSource, en, progress, Console.WriteLine);
                else if (mode == "undo-upgrade")
                    PatchCore.UndoUpdate(vr.NormalizedDir, en, progress);
                else
                    PatchCore.Uninstall(vr.NormalizedDir, en, progress, Console.WriteLine);
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("ERROR: " + ex.Message);
                return 4;
            }
        }

        static string BuildCzConfigArgs(LaunchConfig cfg, MissionEntry mission)
        {
            bool hasRes = cfg.Width > 0 && cfg.Height > 0;
            int width = hasRes ? cfg.Width : 0;
            int height = hasRes ? cfg.Height : 0;
            int bpp = hasRes ? ((cfg.Bpp == 16 || cfg.Bpp == 32) ? cfg.Bpp : 32) : 0;
            int hor = cfg.EnableHorPlus ? 1 : 0;
            int polish = cfg.EnablePolish ? 1 : 0;
            int unlock = cfg.UnlockAllMissions ? 1 : 0;
            int mActive = mission != null ? 1 : 0;
            int mId = mission != null ? mission.EngineMissionId : 0;
            int campIcp = mission != null ? mission.EngineCampIcp : 0;
            int diff = LauncherConfigStore.ClampDifficulty(cfg.Difficulty);
            int campaign = (mission != null && !mission.ForceStandalone && mission.EngineMissionId != 60 && cfg.CampaignMode) ? 1 : 0;
            return string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4},{5},{6},{7},{8},{9},{10}",
                width, height, bpp, hor, polish, unlock, mActive, mId, campIcp, diff, campaign);
        }

        [STAThread]
        static int Main(string[] args)
        {
            string baseDir = PatchCore.NormalizeDir(AppDomain.CurrentDomain.BaseDirectory);
            if (IntPtr.Size != 4) { Fail("本启动器必须以 32 位 x86 模式运行。\nThis launcher must run as a 32-bit x86 process."); return 1; }

            CliOptions cli = LauncherConfigStore.ParseCli(args);
            headless = cli.IsHeadlessPatchCli || cli.SkipDialog;
            if (headless || !string.IsNullOrEmpty(cli.ParseError)) AttachConsole(-1);
            if (!string.IsNullOrEmpty(cli.ParseError))
            {
                Console.Error.WriteLine("ERROR: " + cli.ParseError);
                return 1;
            }
            if (headless && cli.PatchDir != null && PatchCore.NormalizeDir(cli.PatchDir) == null)
            {
                Console.Error.WriteLine("ERROR: invalid --dir.");
                return 1;
            }
            if (cli.IsHeadlessPatchCli)
            {
                return RunPatchCli(cli, cli.UseEnglish ?? LauncherConfigStore.Load().UseEnglish);
            }

            // The dialog launches before closing so a failed attempt can be retried in place.
            LauncherDialogResult request = LauncherUi.ResolveLaunch(baseDir, cli, LaunchFromWindow);
            if (!cli.SkipDialog) return 0;

            string error;
            int code = LaunchGame(request.GameDir, request.Config, out error);
            if (code != 0) Fail(error, request.Config.UseEnglish);
            return code;
        }

        static string LaunchFromWindow(string dir, LaunchConfig cfg)
        {
            string error;
            LaunchGame(dir, cfg, out error);
            return error;
        }

        static int LaunchGame(string launchDir, LaunchConfig cfg, out string error)
        {
            error = null;
            var validation = PatchCore.ValidateGameDir(launchDir, false);
            if (validation.State != ValidationState.Ok)
            {
                error = validation.GetMessage(cfg.UseEnglish);
                return 2;
            }
            string gameExe = validation.FoundExePath;

            MissionEntry targetMission = null;
            if (!string.IsNullOrWhiteSpace(cfg.MissionToken))
            {
                targetMission = MissionCatalog.Find(cfg.MissionToken);
                if (targetMission == null)
                {
                    error = cfg.UseEnglish
                            ? ("Mission not found: " + cfg.MissionToken + "\nCheck --mission (e.g. icp01, ghost05, tutorial, or mission1.csc).")
                            : ("未找到指定战役任务：" + cfg.MissionToken + "\n请检查 --mission 参数（例如 icp01、ghost05、tutorial 或 mission1.csc）。");
                    return 6;
                }
                if (!MissionCatalog.HasMissionAssets(launchDir, targetMission, cfg.CampaignMode))
                {
                    string missionFile = Path.Combine(launchDir, "DATA", "Missions", targetMission.ScriptName);
                    string terrainPath = Path.Combine(launchDir, "DATA", "Land", "project" + targetMission.EngineMissionId + ".dat");
                    string news = targetMission.RequiresIntermission(cfg.CampaignMode)
                        ? Path.Combine(launchDir, "DATA", "Missions", targetMission.IntermissionScript) : null;
                    error = (cfg.UseEnglish ? "Required mission assets are missing:\n" : "无法载入「" + targetMission.Title + "」，请检查以下任务资源：\n") +
                        missionFile + "\n" + terrainPath + (news == null ? "" : "\n" + news) +
                        (news != null && !cfg.UseEnglish ? "\n若仅缺少新闻，可关闭战役连续模式再试。" : "");
                    return 6;
                }
            }

            // Text rendering is handled by the statically patched executable importing
            // hkcz.dll at load time; no runtime text injection is performed here.
            if (cfg.UseEnglish)
            {
                if (validation.IsInstalled || validation.StaticPatched)
                {
                    error = "英文模式需要先还原汉化补丁（直接启动原版游戏）。\n" +
                        "English mode requires the unpatched game; restore the patch first.";
                    return 3;
                }
            }
            else
            {
                if (!validation.IsInstalled || !validation.FullyPatched)
                {
                    error = validation.AudioNeedsRepair ? validation.GetMessage(false) : "请先安装或修复汉化补丁。";
                    return 3;
                }
                try { PatchCore.VerifyLaunchFiles(launchDir, validation.Layout); }
                catch (Exception ex) { error = ex.Message; return 3; }
            }

            // All game modifications are applied statically at install time. Launching only
            // creates the game process and passes the selected options as /CZCFG=... arguments.
            var si = new STARTUPINFOW();
            si.cb = (uint)Marshal.SizeOf(si);
            string cmdLine = "\"" + gameExe + "\"";
            if (!cfg.UseEnglish)
                cmdLine += " /CZCFG=" + BuildCzConfigArgs(cfg, targetMission);
            PROCESS_INFORMATION pi;
            if (!CreateProcessW(gameExe, cmdLine, IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, launchDir, ref si, out pi))
            {
                error = (cfg.UseEnglish ? "Failed to launch game, Win32 error: " : "启动游戏失败，错误码：") + Marshal.GetLastWin32Error();
                return 4;
            }
            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
            return 0;
        }
    }
}
