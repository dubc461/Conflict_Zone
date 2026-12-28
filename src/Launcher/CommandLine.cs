using System;
using System.Globalization;

namespace ConflictZoneLaunchCN
{
    public sealed class CliOptions
    {
        public string ParseError;
        public bool HasRes;
        public int Width;
        public int Height;
        public bool ForceShow;
        public bool ForceSkip;
        public bool? EnableHorPlus;
        public bool? EnablePolish;
        public int? Bpp;
        public int? Difficulty;
        public bool? CampaignMode;
        public bool? UnlockAllMissions;
        public bool? UseEnglish;
        public string MissionToken;

        // Integrated patch installer CLI options
        public string PatchMode;              // null | "help" | "verify" | "install" | "uninstall" | "upgrade" | "undo-upgrade" | "clean-exe" | "gui-*"
        public string PatchDir;               // --dir "<GameDir>"
        public string DgSource;
        public string UpdateSource;           // English files.bf + US.bf folder
        public string PatchArch = "auto";     // --arch auto|arm64|x86|none
        public bool PatchForce;               // --force
        public bool PatchShortcut;            // --shortcut
        public bool ResetConfig;              // --reset-config
        public bool TraceTabs;
        public int? InitialTab;               // --tab mission|display|patch (0|1|2)

        public bool IsHeadlessPatchCli
        {
            get
            {
                return PatchMode == "help" || PatchMode == "verify" || PatchMode == "install" || PatchMode == "uninstall"
                    || PatchMode == "upgrade" || PatchMode == "undo-upgrade" || PatchMode == "clean-exe";
            }
        }

        public bool IsGuiPatchAction
        {
            get { return PatchMode == "gui-install" || PatchMode == "gui-uninstall" ||
                    PatchMode == "gui-upgrade" || PatchMode == "gui-undo-upgrade" || PatchMode == "gui-clean-exe" ||
                    PatchMode == "gui-dgvoodoo"; }
        }

        public bool SkipDialog { get { return ForceSkip && !ForceShow && !IsGuiPatchAction; } }
    }

    public static partial class LauncherConfigStore
    {
        public static bool TryParseResolutionToken(string token, out int width, out int height)
        {
            width = 0;
            height = 0;
            if (string.IsNullOrWhiteSpace(token)) return false;

            string t = token.Trim();
            if (t.Equals("game", StringComparison.OrdinalIgnoreCase) ||
                t.Equals("default", StringComparison.OrdinalIgnoreCase) ||
                t.Equals("0x0", StringComparison.OrdinalIgnoreCase) ||
                t.Equals("0×0", StringComparison.OrdinalIgnoreCase))
            {
                width = 0;
                height = 0;
                return true;
            }

            int sep = t.IndexOf('x');
            if (sep < 0) sep = t.IndexOf('X');
            if (sep < 0) sep = t.IndexOf('×');
            if (sep <= 0 || sep >= t.Length - 1) return false;

            int w, h;
            if (!int.TryParse(t.Substring(0, sep).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out w)) return false;
            if (!int.TryParse(t.Substring(sep + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out h)) return false;
            if (!IsValidResolution(w, h)) return false;

            width = w;
            height = h;
            return true;
        }

        public static bool TryParseDifficulty(string token, out int difficulty)
        {
            difficulty = 1;
            if (string.IsNullOrWhiteSpace(token)) return false;
            string t = token.Trim();
            int n;
            if (int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && n >= 0 && n <= 2)
            {
                difficulty = n;
                return true;
            }
            if (t.Equals("easy", StringComparison.OrdinalIgnoreCase) || t == "简单") { difficulty = 0; return true; }
            if (t.Equals("normal", StringComparison.OrdinalIgnoreCase) || t.Equals("medium", StringComparison.OrdinalIgnoreCase) || t == "一般") { difficulty = 1; return true; }
            if (t.Equals("hard", StringComparison.OrdinalIgnoreCase) || t == "困难") { difficulty = 2; return true; }
            return false;
        }

        public static bool TryParseLanguage(string token, out bool useEnglish)
        {
            useEnglish = false;
            if (string.IsNullOrWhiteSpace(token)) return false;
            string t = token.Trim();
            if (t.Equals("en", StringComparison.OrdinalIgnoreCase) ||
                t.Equals("eng", StringComparison.OrdinalIgnoreCase) ||
                t.Equals("english", StringComparison.OrdinalIgnoreCase))
            {
                useEnglish = true;
                return true;
            }
            if (t.Equals("cn", StringComparison.OrdinalIgnoreCase) ||
                t.Equals("zh", StringComparison.OrdinalIgnoreCase) ||
                t.Equals("zh-cn", StringComparison.OrdinalIgnoreCase) ||
                t.Equals("zh_cn", StringComparison.OrdinalIgnoreCase) ||
                t.Equals("chs", StringComparison.OrdinalIgnoreCase) ||
                t.Equals("chinese", StringComparison.OrdinalIgnoreCase) ||
                t == "中文")
            {
                useEnglish = false;
                return true;
            }
            return false;
        }

        public static bool TryParseTab(string token, out int tabIndex)
        {
            tabIndex = 0;
            if (string.IsNullOrWhiteSpace(token)) return false;
            string t = token.Trim();
            if (t == "0" || t.Equals("mission", StringComparison.OrdinalIgnoreCase) || t.Equals("missions", StringComparison.OrdinalIgnoreCase) || t.Equals("campaign", StringComparison.OrdinalIgnoreCase))
            {
                tabIndex = 0;
                return true;
            }
            if (t == "1" || t.Equals("display", StringComparison.OrdinalIgnoreCase) || t.Equals("graphics", StringComparison.OrdinalIgnoreCase))
            {
                tabIndex = 1;
                return true;
            }
            if (t == "2" || t.Equals("patch", StringComparison.OrdinalIgnoreCase) || t.Equals("install", StringComparison.OrdinalIgnoreCase) || t.Equals("setup", StringComparison.OrdinalIgnoreCase))
            {
                tabIndex = 2;
                return true;
            }
            return false;
        }

        public static CliOptions ParseCli(string[] args)
        {
            var cli = new CliOptions();
            if (args == null) return cli;

            // Help must never trigger a GUI, a launch, or a write regardless of argument order.
            foreach (string arg in args)
            {
                if (string.Equals(arg, "--help", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(arg, "-h", StringComparison.OrdinalIgnoreCase) || arg == "/?")
                {
                    cli.PatchMode = "help";
                    return cli;
                }
            }

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (string.IsNullOrWhiteSpace(arg)) continue;
                int eq = arg.IndexOf('=');
                string key = (eq < 0 ? arg : arg.Substring(0, eq)).ToLowerInvariant();

                // Parse both --key value and --key=value here so they share all checks.
                string value = null;
                switch (key)
                {
                    case "--lang": case "--res": case "--bpp": case "--difficulty":
                    case "--mission": case "--dgvoodoo": case "--dir": case "--arch": case "--tab": case "--patch-dir":
                        if (eq >= 0) value = arg.Substring(eq + 1);
                        else if (i + 1 < args.Length) value = args[++i];
                        if (string.IsNullOrWhiteSpace(value) || value.StartsWith("--", StringComparison.Ordinal))
                        {
                            cli.ParseError = "Missing value for " + key + ".";
                            return cli;
                        }
                        value = value.Trim();
                        break;
                    default:
                        if (eq >= 0)
                        {
                            cli.ParseError = "Unexpected option or value: " + arg;
                            return cli;
                        }
                        break;
                }

                bool valid = true;
                int number;
                bool english;
                switch (key)
                {
                    case "--select": cli.ForceShow = true; break;
                    case "--trace-tabs": cli.TraceTabs = true; break;
                    case "--auto": cli.ForceSkip = true; break;
                    case "--no-horplus": cli.EnableHorPlus = false; break;
                    case "--horplus": cli.EnableHorPlus = true; break;
                    case "--no-polish": cli.EnablePolish = false; break;
                    case "--polish": cli.EnablePolish = true; break;
                    case "--campaign": cli.CampaignMode = true; break;
                    case "--no-campaign": case "--standalone": cli.CampaignMode = false; break;
                    case "--unlock-all": cli.UnlockAllMissions = true; break;
                    case "--no-unlock-all": cli.UnlockAllMissions = false; break;
                    case "--cn": cli.UseEnglish = false; break;
                    case "--en": cli.UseEnglish = true; break;
                    case "--force": cli.PatchForce = true; break;
                    case "--shortcut": cli.PatchShortcut = true; break;
                    case "--reset-config": cli.ResetConfig = true; break;

                    case "--lang":
                        valid = TryParseLanguage(value, out english);
                        if (valid) cli.UseEnglish = english;
                        break;
                    case "--res":
                        valid = TryParseResolutionToken(value, out cli.Width, out cli.Height);
                        cli.HasRes = valid;
                        break;
                    case "--bpp":
                        valid = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out number)
                            && (number == 16 || number == 32);
                        if (valid) cli.Bpp = number;
                        break;
                    case "--difficulty":
                        valid = TryParseDifficulty(value, out number);
                        if (valid) cli.Difficulty = number;
                        break;
                    case "--mission":
                        valid = MissionCatalog.Find(value) != null;
                        if (valid) cli.MissionToken = value;
                        break;
                    case "--install": case "--uninstall": case "--verify":
                    case "--upgrade": case "--undo-upgrade": case "--clean-exe": case "--gui-clean-exe":
                    case "--gui-upgrade": case "--gui-undo-upgrade":
                    case "--gui-install": case "--gui-uninstall": case "--gui-dgvoodoo":
                        string mode = key.Substring(2);
                        if (cli.PatchMode != null && cli.PatchMode != mode)
                            cli.ParseError = "Conflicting patch actions: --" + cli.PatchMode + " and " + key + ".";
                        else cli.PatchMode = mode;
                        break;
                    case "--dir":
                        if (cli.PatchDir != null && !string.Equals(cli.PatchDir, value, StringComparison.OrdinalIgnoreCase))
                            cli.ParseError = "Conflicting --dir paths.";
                        else cli.PatchDir = value;
                        break;
                    case "--patch-dir":
                        string folder = PatchCore.NormalizeDir(value);
                        valid = folder != null && (cli.UpdateSource == null || PatchCore.PathsEqual(cli.UpdateSource, folder));
                        if (valid) cli.UpdateSource = folder;
                        break;
                    case "--dgvoodoo":
                        cli.DgSource = PatchCore.NormalizeDir(value);
                        valid = !string.IsNullOrEmpty(cli.DgSource);
                        break;
                    case "--arch":
                        string arch = value.ToLowerInvariant();
                        valid = arch == "auto" || arch == "arm64" || arch == "x86" || arch == "none";
                        if (valid) cli.PatchArch = arch;
                        break;
                    case "--tab":
                        valid = TryParseTab(value, out number);
                        if (valid) cli.InitialTab = number;
                        break;
                    default:
                        cli.ParseError = "Unknown argument: " + arg + ". See --help.";
                        break;
                }

                if (!valid) cli.ParseError = "Invalid value for " + key + ": " + value + ". See --help.";
                if (cli.ParseError != null) return cli;
            }

            if (cli.IsGuiPatchAction && string.IsNullOrWhiteSpace(cli.PatchDir))
                cli.ParseError = "--dir <GameDir> is required for --" + cli.PatchMode + ".";
            if (cli.ResetConfig && cli.PatchMode != "install" && cli.PatchMode != "gui-install")
                cli.ParseError = "--reset-config requires --install.";
            if (cli.UpdateSource != null && (cli.PatchMode == "uninstall" || cli.PatchMode == "undo-upgrade" ||
                cli.PatchMode == "clean-exe" || cli.PatchMode == "gui-uninstall" || cli.PatchMode == "gui-undo-upgrade" ||
                cli.PatchMode == "gui-clean-exe" || cli.PatchMode == "gui-dgvoodoo" || cli.SkipDialog))
                cli.ParseError = "--patch-dir is for --upgrade, --install or the installation page.";
            if (cli.PatchMode == "upgrade" && string.IsNullOrWhiteSpace(cli.UpdateSource))
                cli.ParseError = "--patch-dir <user Patch folder> is required for --upgrade.";
            return cli;
        }

        public static LaunchConfig ApplyCli(LaunchConfig baseConfig, CliOptions cli)
        {
            LaunchConfig cfg = baseConfig != null ? baseConfig.Clone() : CreateDefault();
            if (cli == null) return cfg;

            if (cli.HasRes)
            {
                cfg.Width = cli.Width;
                cfg.Height = cli.Height;
            }
            if (cli.EnableHorPlus.HasValue) cfg.EnableHorPlus = cli.EnableHorPlus.Value;
            if (cli.EnablePolish.HasValue) cfg.EnablePolish = cli.EnablePolish.Value;
            if (cli.Bpp.HasValue) cfg.Bpp = cli.Bpp.Value;
            if (cli.Difficulty.HasValue) cfg.Difficulty = ClampDifficulty(cli.Difficulty.Value);
            if (cli.CampaignMode.HasValue) cfg.CampaignMode = cli.CampaignMode.Value;
            if (cli.UnlockAllMissions.HasValue) cfg.UnlockAllMissions = cli.UnlockAllMissions.Value;
            if (cli.UseEnglish.HasValue) cfg.UseEnglish = cli.UseEnglish.Value;
            if (!string.IsNullOrWhiteSpace(cli.MissionToken)) cfg.MissionToken = cli.MissionToken;
            return cfg;
        }

        public static bool ShouldShowDialog(LaunchConfig cfg, CliOptions cli, bool shiftHeld)
        {
            return cli == null || !cli.SkipDialog;
        }
    }
}
