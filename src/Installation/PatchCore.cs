using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace ConflictZoneLaunchCN
{
    public static partial class PatchCore
    {
        public const string BackupFolderName = "_backup_EN_v1.5";
        public const string ManifestFileName = "installed_files.txt";
        public const string TargetExeName = "CONFLICT ZONE.exe";
        public const string DirectExeName = "ConflictZone_Direct.exe";
        public const string LauncherExeName = "ConflictZone_LaunchCN.exe";
        public const string HkczDllName = "hkcz.dll";

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool IsWow64Process2(IntPtr hProcess, out ushort processMachine, out ushort nativeMachine);
        [DllImport("kernel32.dll")]
        static extern IntPtr GetCurrentProcess();

        /// <summary>Native OS machine name ("ARM64" / "x64" / "x86"), via IsWow64Process2 (zero registry).</summary>
        public static string DescribeOsArch()
        {
            try
            {
                ushort pm, nm;
                if (IsWow64Process2(GetCurrentProcess(), out pm, out nm))
                {
                    if (nm == 0xAA64) return "ARM64";
                    if (nm == 0x8664) return "x64";
                    if (nm == 0x014C) return "x86";
                }
            }
            catch (EntryPointNotFoundException) { }
            catch { }
            string env = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432")
                      ?? Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE")
                      ?? "";
            if (env.IndexOf("ARM", StringComparison.OrdinalIgnoreCase) >= 0) return "ARM64";
            if (env.IndexOf("64", StringComparison.OrdinalIgnoreCase) >= 0) return "x64";
            return "x86";
        }

        /// <summary>dgVoodoo2 package to use for the 32-bit game: "arm64" (chpe_x86) or "x86".</summary>
        public static string DetectOsArch()
        {
            return DescribeOsArch() == "ARM64" ? "arm64" : "x86";
        }

        public static bool IsAdmin()
        {
            try
            {
                using (var id = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        public static bool CanWriteDirectory(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
            string probe = Path.Combine(dir, ".cz_write_probe_" + Guid.NewGuid().ToString("N"));
            try
            {
                using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
                return true;
            }
            catch { return false; }
        }

        public static string NormalizeDir(string rawDir)
        {
            if (string.IsNullOrWhiteSpace(rawDir)) return null;
            try
            {
                string full = Path.GetFullPath(rawDir.Trim().Trim('"'));
                if (full.Length > 3) full = full.TrimEnd('\\');
                return full;
            }
            catch { return null; }
        }

        public static string GetSelfExecutablePath()
        {
            try
            {
                string loc = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(loc))
                    return Path.GetFullPath(loc);
            }
            catch { }
            return null;
        }

        public static bool PathsEqual(string pathA, string pathB)
        {
            if (string.IsNullOrEmpty(pathA) || string.IsNullOrEmpty(pathB)) return false;
            try
            {
                string fullA = Path.GetFullPath(pathA).TrimEnd('\\');
                string fullB = Path.GetFullPath(pathB).TrimEnd('\\');
                return string.Equals(fullA, fullB, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return string.Equals(pathA.TrimEnd('\\'), pathB.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            }
        }

        public static bool WillCopySelfToDir(string gameDir)
        {
            string normDir = NormalizeDir(gameDir);
            if (string.IsNullOrEmpty(normDir)) return false;
            string selfPath = GetSelfExecutablePath();
            if (string.IsNullOrEmpty(selfPath) || !File.Exists(selfPath)) return false;
            string dstLauncher = Path.Combine(normDir, LauncherExeName);
            return !PathsEqual(selfPath, dstLauncher);
        }

        public static string FindTargetExeCaseInsensitive(string dir) { return FindGameExe(dir, false); }
        public static string FindLaunchableGameExe(string dir) { return FindGameExe(dir, true); }

        static string FindGameExe(string dir, bool allowDirect)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(dir)) return null;
                string game = Path.Combine(dir, TargetExeName);
                if (File.Exists(game)) return game;
                string direct = Path.Combine(dir, DirectExeName);
                return allowDirect && File.Exists(direct) ? direct : null;
            }
            catch { }
            return null;
        }

        // Presence only. Callers must still check ValidationState before launching.
        public static bool IsPatchInstalledInDir(string dir)
        {
            return ValidateGameDir(dir).IsInstalled;
        }

        public static bool CreateDesktopShortcut(string gameDir, bool en, Action<string> log)
        {
            string launcher = Path.Combine(gameDir, LauncherExeName);
            if (!File.Exists(launcher)) return false;
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string lnkName = en ? "Conflict Zone v1.5 (Launcher).lnk" : "战争启示录 v1.5 (中文).lnk";
            string lnkPath = Path.Combine(desktop, lnkName);
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            dynamic shell = Activator.CreateInstance(t);
            dynamic sc = shell.CreateShortcut(lnkPath);
            sc.TargetPath = launcher;
            sc.WorkingDirectory = gameDir;
            sc.Description = en ? "Conflict Zone v1.5 Launcher" : "战争启示录 v1.5 启动器";
            sc.Save();
            if (log != null)
                log((en ? "Created desktop shortcut: " : "已创建桌面快捷方式：") + lnkPath);
            return true;
        }
    }
}
