using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ConflictZoneLaunchCN
{
    public sealed class LaunchConfig
    {
        public int Width;                     // 0 = follow game default / in-game setting
        public int Height;                    // 0 = follow game default / in-game setting
        public int Bpp = 32;                  // default 32
        public bool EnableHorPlus = true;     // 3D projection + terrain pick + frustum cull
        public bool EnablePolish = true;      // cursor X-aspect + 4:3 cutscene pillarbox + menu CN centering
        public int Difficulty = 1;            // 0 = 简单/Easy, 1 = 一般/Normal, 2 = 困难/Hard
        public bool CampaignMode = true;      // g_bCampagne=1 (plays intermission news & enables Continue); forced 0 for tutorial
        public bool UnlockAllMissions = false;// in-memory unlock of all 34 missions in 重玩关卡 (zero SO.DAT write)
        public bool UseEnglish = false;       // false = 中文 (cn), true = English (en via _backup_EN_v1.5 IAT redirect)
        public string MissionToken;           // session-only: null/empty = normal main menu, else mission ID or script

        public LaunchConfig Clone()
        {
            return new LaunchConfig
            {
                Width = Width,
                Height = Height,
                Bpp = Bpp,
                EnableHorPlus = EnableHorPlus,
                EnablePolish = EnablePolish,
                Difficulty = Difficulty,
                CampaignMode = CampaignMode,
                UnlockAllMissions = UnlockAllMissions,
                UseEnglish = UseEnglish,
                MissionToken = MissionToken
            };
        }
    }

    public static partial class LauncherConfigStore
    {
        public const int MinWidth = 640;
        public const int MaxWidth = 3840;
        public const int MinHeight = 480;
        public const int MaxHeight = 2160;

        const int SM_CXSCREEN = 0;
        const int SM_CYSCREEN = 1;

        [DllImport("user32.dll")]
        static extern int GetSystemMetrics(int nIndex);

        [DllImport("user32.dll")]
        static extern short GetAsyncKeyState(int vKey);

        public static bool IsShiftHeld() { return (GetAsyncKeyState(0x10) & 0x8000) != 0; }

        public static string GetConfigPath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrEmpty(appData))
                appData = Environment.GetEnvironmentVariable("APPDATA");
            if (string.IsNullOrEmpty(appData))
                appData = AppDomain.CurrentDomain.BaseDirectory;
            return Path.Combine(Path.Combine(appData, "ConflictZone_CN"), "launcher.ini");
        }

        public static bool IsValidCustomResolution(int w, int h)
        {
            return w >= MinWidth && w <= MaxWidth && h >= MinHeight && h <= MaxHeight;
        }

        public static bool IsValidResolution(int w, int h)
        {
            return (w == 0 && h == 0) || IsValidCustomResolution(w, h);
        }

        public static bool IsWidescreen(int w, int h)
        {
            return w > 0 && h > 0 && ((double)w / h) > 1.35;
        }

        public static bool IsAbove1440p(int w, int h)
        {
            return w > 2560 || h > 1440;
        }

        public static int ClampDifficulty(int d)
        {
            if (d < 0) return 0;
            if (d > 2) return 2;
            return d;
        }

        public static string GetEnglishBackupLangDllPath(string baseDir)
        {
            string root = string.IsNullOrEmpty(baseDir)
                ? AppDomain.CurrentDomain.BaseDirectory
                : baseDir;
            return Path.Combine(root, PatchCore.BackupFolderName, "DATA", "Lang", "lang_eng.dll");
        }

        public static bool HasEnglishBackup(string baseDir)
        {
            try
            {
                var file = new FileInfo(GetEnglishBackupLangDllPath(baseDir));
                return file.Exists && file.Length > 0;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (ArgumentException) { return false; }
            catch (NotSupportedException) { return false; }
        }

        public static string FormatDifficultyLabel(int d)
        {
            return FormatDifficultyLabel(d, false);
        }

        public static string FormatDifficultyLabel(int d, bool en)
        {
            switch (ClampDifficulty(d))
            {
                case 0: return en ? "Easy" : "简单";
                case 2: return en ? "Hard" : "困难";
                default: return en ? "Normal" : "一般";
            }
        }

        public static LaunchConfig CreateDefault()
        {
            int monW = 0, monH = 0;
            try
            {
                monW = GetSystemMetrics(SM_CXSCREEN);
                monH = GetSystemMetrics(SM_CYSCREEN);
            }
            catch { }
            return CreateDefaultForMonitor(monW, monH);
        }

        public static LaunchConfig CreateDefaultForMonitor(int monW, int monH)
        {
            int w = 1920, h = 1080;
            if (monW > 0 && monH > 0)
            {
                double ar = (double)monW / monH;
                if (ar <= 1.40)
                {
                    if (monW >= 1280 && monH >= 960) { w = 1280; h = 960; }
                    else { w = 1024; h = 768; }
                }
                else if (ar >= 1.52 && ar <= 1.68)
                {
                    if (monW >= 1920 && monH >= 1200) { w = 1920; h = 1200; }
                    else if (monW >= 1600 && monH >= 900) { w = 1600; h = 900; }
                    else { w = 1280; h = 720; }
                }
                else
                {
                    if (monW >= 1920 && monH >= 1080) { w = 1920; h = 1080; }
                    else if (monW >= 1600 && monH >= 900) { w = 1600; h = 900; }
                    else { w = 1280; h = 720; }
                }
                if (w > monW || h > monH)
                {
                    if (monW >= 1024 && monH >= 768) { w = 1024; h = 768; }
                    else if (monW >= 800 && monH >= 600) { w = 800; h = 600; }
                    else if (monW >= MinWidth && monH >= MinHeight) { w = MinWidth; h = MinHeight; }
                    else { w = 0; h = 0; }
                }
            }

            return new LaunchConfig
            {
                Width = w,
                Height = h,
                Bpp = 32,
                EnableHorPlus = true,
                EnablePolish = true,
                Difficulty = 1,
                CampaignMode = true,
                UnlockAllMissions = false,
                UseEnglish = false
            };
        }

        public static LaunchConfig Load()
        {
            return Load(GetConfigPath());
        }

        public static LaunchConfig Load(string path)
        {
            LaunchConfig cfg = CreateDefault();
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return cfg;

            try
            {
                bool hasW = false, hasH = false, inLauncher = true;
                int parsedW = cfg.Width, parsedH = cfg.Height;

                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line[0] == ';' || line[0] == '#')
                        continue;
                    if (line[0] == '[')
                    {
                        int end = line.IndexOf(']');
                        inLauncher = end > 0 && line.Substring(1, end - 1).Trim().Equals("Launcher", StringComparison.OrdinalIgnoreCase);
                        continue;
                    }
                    if (!inLauncher) continue;

                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;

                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();

                    // Legacy keys such as SkipDialog / ConfigVersion are intentionally ignored so normal launch always shows the launcher UI.
                    if (key.Equals("Width", StringComparison.OrdinalIgnoreCase))
                    {
                        int n;
                        if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                        {
                            parsedW = n;
                            hasW = true;
                        }
                    }
                    else if (key.Equals("Height", StringComparison.OrdinalIgnoreCase))
                    {
                        int n;
                        if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                        {
                            parsedH = n;
                            hasH = true;
                        }
                    }
                    else if (key.Equals("Bpp", StringComparison.OrdinalIgnoreCase))
                    {
                        int n;
                        if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && (n == 16 || n == 32))
                            cfg.Bpp = n;
                    }
                    else if (key.Equals("EnableHorPlus", StringComparison.OrdinalIgnoreCase))
                    {
                        bool b;
                        if (TryParseBool(val, out b)) cfg.EnableHorPlus = b;
                    }
                    else if (key.Equals("EnablePolish", StringComparison.OrdinalIgnoreCase))
                    {
                        bool b;
                        if (TryParseBool(val, out b)) cfg.EnablePolish = b;
                    }
                    else if (key.Equals("Difficulty", StringComparison.OrdinalIgnoreCase))
                    {
                        int d;
                        if (TryParseDifficulty(val, out d)) cfg.Difficulty = d;
                    }
                    else if (key.Equals("CampaignMode", StringComparison.OrdinalIgnoreCase))
                    {
                        bool b;
                        if (TryParseBool(val, out b)) cfg.CampaignMode = b;
                    }
                    else if (key.Equals("UnlockAllMissions", StringComparison.OrdinalIgnoreCase))
                    {
                        bool b;
                        if (TryParseBool(val, out b)) cfg.UnlockAllMissions = b;
                    }
                    else if (key.Equals("Language", StringComparison.OrdinalIgnoreCase))
                    {
                        bool en;
                        if (TryParseLanguage(val, out en)) cfg.UseEnglish = en;
                    }
                }

                if (hasW && hasH)
                {
                    if (parsedW == 0 && parsedH == 0)
                    {
                        cfg.Width = 0;
                        cfg.Height = 0;
                    }
                    else if (IsValidCustomResolution(parsedW, parsedH))
                    {
                        cfg.Width = parsedW;
                        cfg.Height = parsedH;
                    }
                }
            }
            catch { }

            return cfg;
        }

        public static void Save(LaunchConfig cfg)
        {
            Save(GetConfigPath(), cfg);
        }

        public static void Save(string path, LaunchConfig cfg)
        {
            if (string.IsNullOrEmpty(path) || cfg == null) return;

            int w = cfg.Width;
            int h = cfg.Height;
            if (!IsValidResolution(w, h))
            {
                w = 0;
                h = 0;
            }
            int bpp = (cfg.Bpp == 16 || cfg.Bpp == 32) ? cfg.Bpp : 32;
            int diff = ClampDifficulty(cfg.Difficulty);

            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var sb = new StringBuilder();
            sb.AppendLine("[Launcher]");
            sb.Append("Language=").AppendLine(cfg.UseEnglish ? "en" : "cn");
            sb.Append("Width=").AppendLine(w.ToString(CultureInfo.InvariantCulture));
            sb.Append("Height=").AppendLine(h.ToString(CultureInfo.InvariantCulture));
            sb.Append("Bpp=").AppendLine(bpp.ToString(CultureInfo.InvariantCulture));
            sb.Append("EnableHorPlus=").AppendLine(cfg.EnableHorPlus ? "1" : "0");
            sb.Append("EnablePolish=").AppendLine(cfg.EnablePolish ? "1" : "0");
            sb.Append("Difficulty=").AppendLine(diff.ToString(CultureInfo.InvariantCulture));
            sb.Append("CampaignMode=").AppendLine(cfg.CampaignMode ? "1" : "0");
            sb.Append("UnlockAllMissions=").AppendLine(cfg.UnlockAllMissions ? "1" : "0");

            // Publish only a complete file. A failed write must not truncate the last good INI.
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        public static string FormatAspectLabel(int w, int h)
        {
            return FormatAspectLabel(w, h, false);
        }

        public static string FormatAspectLabel(int w, int h, bool en)
        {
            if (w <= 0 || h <= 0) return en ? "Game Default" : "游戏默认";
            double ar = (double)w / h;
            if (Math.Abs(ar - (16.0 / 9.0)) < 0.02) return "16:9";
            if (Math.Abs(ar - 1.6) < 0.02) return "16:10";
            if (Math.Abs(ar - (4.0 / 3.0)) < 0.02) return "4:3";
            if (Math.Abs(ar - 1.25) < 0.02) return "5:4";
            if (Math.Abs(ar - 1.5) < 0.02) return "3:2";
            if (Math.Abs(ar - (21.0 / 9.0)) < 0.06) return "21:9";
            if (Math.Abs(ar - (32.0 / 9.0)) < 0.06) return "32:9";
            int g = Gcd(w, h);
            int aw = w / g, ah = h / g;
            if (aw <= 32 && ah <= 20) return aw.ToString(CultureInfo.InvariantCulture) + ":" + ah.ToString(CultureInfo.InvariantCulture);
            return ar.ToString("0.00", CultureInfo.InvariantCulture) + ":1";
        }

        static int Gcd(int a, int b)
        {
            while (b != 0)
            {
                int t = a % b;
                a = b;
                b = t;
            }
            return a > 0 ? a : 1;
        }

        static bool TryParseBool(string val, out bool result)
        {
            result = false;
            if (string.IsNullOrWhiteSpace(val)) return false;
            string t = val.Trim();
            if (t == "1" || t.Equals("true", StringComparison.OrdinalIgnoreCase) || t.Equals("yes", StringComparison.OrdinalIgnoreCase))
            {
                result = true;
                return true;
            }
            if (t == "0" || t.Equals("false", StringComparison.OrdinalIgnoreCase) || t.Equals("no", StringComparison.OrdinalIgnoreCase))
            {
                result = false;
                return true;
            }
            return false;
        }
    }
}
