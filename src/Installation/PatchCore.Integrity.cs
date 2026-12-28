using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ConflictZoneLaunchCN
{
    public static partial class PatchCore
    {
        static GameExeLayout ReadGameLayout(string gameDir)
        {
            string exe = FindLaunchableGameExe(gameDir);
            if (exe == null) return null;
            using (var reader = new BinaryReader(File.OpenRead(exe)))
                return GameExeLayout.Detect(reader.ReadBytes(0x1000));
        }

        const string DllRepairMessage = "hkcz.dll 缺失或与主程序版本不匹配，请在「补丁安装」页重新安装 / 修复。 / Repair hkcz.dll for this game version.";

        // The launch path never opens payload.zip or walks the backup tree.
        public static void VerifyLaunchFiles(string gameDir)
        {
            VerifyLaunchFiles(gameDir, ReadGameLayout(gameDir));
        }

        internal static void VerifyLaunchFiles(string gameDir, GameExeLayout layout)
        {
            if (File.Exists(Path.Combine(gameDir, ".cz-install.lock")))
                throw new IOException("补丁正在安装或还原。 / Patch operation in progress.");
            CheckPath(gameDir, HkczDllName);
            if (!StaticPatcher.IsPatchedDllFile(Path.Combine(gameDir, HkczDllName), layout))
                throw new InvalidDataException(DllRepairMessage);
            foreach (var item in LaunchFiles.Required)
            {
                CheckPath(gameDir, item.Key);
                string file = Path.Combine(gameDir, item.Key);
                if (!File.Exists(file) || !FileNames.Equals(Digest(file), item.Value))
                    throw new InvalidDataException("启动文件缺失或已更改 / Missing or changed launch file: " + item.Key);
            }

            // Only validate graphics DLLs managed by this installation. Other wrappers
            // can already be present when the user explicitly skips dgVoodoo2.
            string backup = Path.Combine(gameDir, BackupFolderName);
            string manifest = Path.Combine(backup, ManifestFileName);
            if (File.Exists(manifest) != File.Exists(Path.Combine(backup, Originals)))
                throw new InvalidDataException("Incomplete backup / 备份文件清单或摘要缺失");
            if (!File.Exists(manifest)) return;
            var names = new HashSet<string>(FileNames);
            foreach (string line in File.ReadLines(manifest))
                names.Add(line.Trim());
            if (!names.Contains("DDraw.dll") && !names.Contains("D3DImm.dll")) return;
            string arch = null;
            foreach (string name in new[] { "DDraw.dll", "D3DImm.dll" })
            {
                CheckPath(gameDir, name);
                string file = Path.Combine(gameDir, name);
                string group;
                if (!names.Contains(name) || !File.Exists(file) ||
                    !LaunchFiles.Graphics.TryGetValue(name + "|" + Digest(file), out group) ||
                    (arch != null && arch != group))
                    throw new InvalidDataException("请修复图形库。 / Repair dgVoodoo2: " + name);
                arch = group;
            }
        }

        public static void VerifyInstallation(string gameDir)
        {
            VerifyInstallation(gameDir, true);
        }

        static void VerifyInstallation(string gameDir, bool checkExe)
        {
            gameDir = NormalizeDir(gameDir);
            var catalog = new Catalog("none");
            var inv = new Inventory(gameDir, catalog);
            if (File.Exists(inv.Restored) || inv.Items.Count == 0) return;
            bool hasLocalization = inv.Items.ContainsKey(HkczDllName);
            if (hasLocalization)
                foreach (string name in catalog.Files.Keys)
                    if (!inv.Items.ContainsKey(name)) throw new InvalidDataException("Incomplete manifest: " + name);
            if (inv.Items.ContainsKey("DDraw.dll") != inv.Items.ContainsKey("D3DImm.dll"))
                throw new InvalidDataException("Incomplete dgVoodoo2 pair / 图形库清单缺少配套 DLL");
            if (inv.Items.ContainsKey("DDraw.dll") && (!inv.Items.ContainsKey("dgVoodoo.conf") || !inv.Items.ContainsKey("dgVoodooCpl.exe")))
                throw new InvalidDataException("Incomplete dgVoodoo2 installation / 图形兼容层清单不完整");
            string graphics = null;
            foreach (string name in inv.Items.Keys)
            {
                string file = Path.Combine(gameDir, name);
                if (!File.Exists(file)) throw new FileNotFoundException("Missing installed file / 缺少安装文件: " + name);
                // User configuration may change after install. A copied launcher can also be updated independently.
                if (FileNames.Equals(name, LauncherExeName) || ConfigFiles.Contains(name, FileNames)) continue;
                if (FileNames.Equals(name, HkczDllName))
                {
                    var layout = ReadGameLayout(gameDir);
                    if (layout == null || Digest(file) != ComputeSha256(StaticPatcher.PatchDllBytes(catalog.Files[name], layout)))
                        throw new InvalidDataException(DllRepairMessage);
                    continue;
                }
                string group;
                if (!catalog.Hashes[name].TryGetValue(Digest(file), out group))
                    throw new InvalidDataException("Installed file changed / 已安装文件校验失败: " + name);
                if (group == "files/") continue;
                if (graphics != null && graphics != group)
                    throw new InvalidDataException("Mixed dgVoodoo2 architectures / DDraw.dll 与 D3DImm.dll 架构不一致");
                graphics = group;
            }
            string exePath = FindLaunchableGameExe(gameDir);
            if (checkExe && hasLocalization && exePath != null && !StaticAllPatcher.IsFullyPatched(File.ReadAllBytes(exePath)))
                throw new InvalidDataException("Static runtime patch is not complete in CONFLICT ZONE.exe / 主程序静态补丁不完整，请重新安装或修复。");
        }
    }
}
