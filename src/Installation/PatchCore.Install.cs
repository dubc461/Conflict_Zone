using System;
using System.IO;

namespace ConflictZoneLaunchCN
{
    public static partial class PatchCore
    {
        // Stage the bundled Intel JPEG Library when a game directory is selected.
        public static bool EnsureIjl15Dll(ValidationResult vr, bool en, Action<string> log)
        {
            if (vr == null || string.IsNullOrEmpty(vr.NormalizedDir) || string.IsNullOrEmpty(vr.FoundExePath)) return false;
            byte[] bytes = ReadPayloadEntry("files/ijl15.dll");
            if (bytes == null) throw new InvalidDataException("Missing embedded ijl15.dll / 内嵌载荷缺少 ijl15.dll");
            string expected = ComputeSha256(bytes);
            string gameDir = vr.NormalizedDir;
            string rel = "ijl15.dll";
            string dst = Path.Combine(gameDir, rel);
            if (File.Exists(dst) && FileNames.Equals(Digest(dst), expected)) return false;
            var catalog = new Catalog("none");
            using (var tx = new Changes(gameDir))
            {
                var inv = new Inventory(gameDir, catalog);
                if (File.Exists(inv.Restored)) inv.Items.Clear();
                CheckPath(gameDir, rel);
                CheckPath(inv.Backup, rel);
                string bak = Path.Combine(inv.Backup, rel);
                if (!inv.Items.ContainsKey(rel))
                {
                    bool current = File.Exists(dst);
                    bool oldBackup = File.Exists(bak);
                    if (oldBackup && (!current || !FileNames.Equals(Digest(dst), Digest(bak))))
                    {
                        string previous = Path.Combine("_previous", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N"));
                        CheckPath(inv.Backup, Path.Combine(previous, rel));
                        string archived = Path.Combine(gameDir, BackupFolderName, previous, rel);
                        tx.Change(archived, () => File.Copy(bak, archived));
                        if (!current) tx.Change(bak, () => File.Delete(bak));
                        oldBackup = false;
                    }
                    if (!oldBackup && current)
                        tx.Change(bak, () => File.Copy(dst, bak, true));
                    inv.Items[rel] = File.Exists(bak) ? Digest(bak) : "-";
                }
                inv.Save(tx);
                tx.Change(dst, () => File.WriteAllBytes(dst, bytes));
                tx.Commit();
            }
            if (log != null)
                log((en ? "Copied ijl15.dll to game folder: " : "已自动复制 ijl15.dll 到游戏目录：") + dst);
            return true;
        }

        public static InstallResult Install(
            string gameDir, string archOption, bool force, bool createShortcut, bool en,
            Action<int, string> progress, Action<string> log)
        {
            return Install(ValidateGameDir(gameDir), archOption, force, createShortcut, en, progress, log, false);
        }

        internal static InstallResult Install(
            ValidationResult vr, string archOption, bool force, bool createShortcut, bool en,
            Action<int, string> progress, Action<string> log, bool resetConfig, string dgSource = null, string updateSource = null)
        {
            string gameDir = vr.NormalizedDir;
            if (updateSource != null && vr.State != ValidationState.Ok && !force)
                throw new InvalidOperationException(vr.GetMessage(en));
            if (log != null) log("DATA_LAYOUT=" + vr.DataRevision + " | " + vr.GetDataHint(en));
            if (!vr.CanInstall(force))
                throw new InvalidOperationException((en ? "Directory validation failed: " : "目标目录验证未通过：") + vr.GetMessage(en));
            if (force && log != null)
                log(en ? "Force install enabled: ignoring installation checks." : "已启用强制安装：忽略安装检查。");
            else if (vr.State != ValidationState.Ok && log != null)
                log((en ? "Installation validation failed: " : "目标目录验证未通过：") + vr.GetMessage(en));

            string arch = (archOption ?? "auto").ToLowerInvariant();
            if (arch == "auto") arch = string.IsNullOrWhiteSpace(dgSource) ? "none" : DetectOsArch();
            if (arch != "x86" && arch != "arm64" && arch != "none") throw new ArgumentException("Invalid --arch: " + archOption);
            if (log != null) log("dgVoodoo2: " + arch);
            var catalog = new Catalog(arch, dgSource);
            int done = 0, backedUp = 0;
            string launcher = Path.Combine(gameDir, LauncherExeName);
            bool copySelf = WillCopySelfToDir(gameDir);
            if (copySelf) catalog.Files.Add(LauncherExeName, File.ReadAllBytes(GetSelfExecutablePath()));
            string previous = null;

            using (var tx = new Changes(gameDir))
            {
                var inv = new Inventory(gameDir, catalog);
                bool restored = File.Exists(inv.Restored);
                // After a completed restore only this installation's writes are ours.
                // In particular --arch none must not reclaim old graphics libraries.
                if (restored) inv.Items.Clear();
                string exeDst = vr.FoundExePath ?? Path.Combine(gameDir, TargetExeName);
                bool exeExists = File.Exists(exeDst);
                string exeBak = ExeBackup(gameDir, exeDst);
                byte[] exeBytes = null;
                byte[] originalExe = null;
                bool forcePreserveExe = false, forcePatchExe = false;
                if (exeExists)
                {
                    exeBytes = File.ReadAllBytes(exeDst);
                    bool alreadyFull = StaticAllPatcher.IsFullyPatched(exeBytes);
                    bool anyPatched = StaticAllPatcher.IsAnyPatched(exeBytes);
                    CheckPath(gameDir, Path.GetFileName(exeDst));
                    CheckPath(inv.Backup, Path.GetFileName(exeBak));
                    if (force)
                    {
                        byte[] bakBytes = null;
                        if (File.Exists(exeBak))
                        {
                            try { bakBytes = ReadOriginalExe(exeBak); }
                            catch (Exception ex)
                            {
                                if (log != null) log((en ? "Force install: ignoring invalid EXE backup: " : "强制安装：忽略无效的主程序备份：") + ex.Message);
                            }
                        }
                        bool currentOriginal = !anyPatched && StaticAllPatcher.IsOriginalGameExe(exeBytes);
                        if (!alreadyFull)
                        {
                            if (bakBytes != null) originalExe = bakBytes;
                            else if (currentOriginal) originalExe = exeBytes;
                        }
                        forcePatchExe = !alreadyFull && originalExe != null;
                        forcePreserveExe = bakBytes != null || originalExe != null;
                        if (!alreadyFull && !forcePatchExe && log != null)
                            log(en ? "Force install: executable patch skipped (unsupported layout)." : "强制安装：已忽略主程序兼容性检查，跳过主程序修补。");
                    }
                    else if (File.Exists(exeBak))
                    {
                        byte[] bakBytes = ReadOriginalExe(exeBak);
                        if (!alreadyFull) originalExe = bakBytes;
                    }
                    else
                    {
                        if (anyPatched)
                            throw new InvalidOperationException(en
                                ? "The executable was patched without an original backup; restore CONFLICT ZONE.exe first."
                                : "主程序已被补丁修改但缺少原始主程序备份；请先自行恢复 CONFLICT ZONE.exe 再操作。");
                        if (!StaticAllPatcher.IsOriginalGameExe(exeBytes))
                            throw new InvalidDataException(en
                                ? "The game executable does not match the supported original layout."
                                : "主程序特征不匹配，无法应用静态补丁。");
                        originalExe = exeBytes;
                    }
                }
                // Keep managed settings on repair. Missing files still get their defaults.
                if (!resetConfig)
                    foreach (string name in ConfigFiles)
                        if (inv.Items.ContainsKey(name) && File.Exists(Path.Combine(gameDir, name)))
                        {
                            catalog.Files.Remove(name);
                            if (log != null) log((en ? "Preserved " : "保留现有配置 ") + name);
                        }
                // Validate every destination before touching even the first file.
                foreach (string rel in catalog.Files.Keys)
                {
                    CheckPath(gameDir, rel);
                    CheckPath(inv.Backup, rel);
                }
                if (updateSource != null)
                {
                    Action<int, string> report = progress;
                    ApplyUpdate(tx, ValidateGameDir(gameDir), updateSource, en,
                        (p, m) => { if (report != null) report(p * 85 / 100, m); }, log);
                    if (report != null) progress = (p, m) => report(85 + p * 15 / 100, m);
                }
                foreach (string rel in catalog.Files.Keys)
                {
                    string dst = Path.Combine(gameDir, rel);
                    string bak = Path.Combine(inv.Backup, rel);
                    if (inv.Items.ContainsKey(rel)) continue; // repair keeps its original snapshot
                    bool current = File.Exists(dst);
                    bool oldBackup = File.Exists(bak);
                    if (oldBackup && (!current || !FileNames.Equals(Digest(dst), Digest(bak))))
                    {
                        // The user changed or removed the file after restoring. Retain
                        // the older backup separately and adopt the current baseline.
                        if (previous == null)
                            previous = Path.Combine("_previous", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N"));
                        CheckPath(inv.Backup, Path.Combine(previous, rel));
                        string archived = Path.Combine(inv.Backup, previous, rel);
                        tx.Change(archived, () => File.Copy(bak, archived));
                        if (!current) tx.Change(bak, () => File.Delete(bak));
                        oldBackup = false;
                    }
                    if (!oldBackup && current)
                    {
                        tx.Change(bak, () => File.Copy(dst, bak, true));
                        backedUp++;
                    }
                    inv.Items[rel] = File.Exists(bak) ? Digest(bak) : "-";
                }
                inv.Save(tx);
                foreach (var item in catalog.Files)
                {
                    string dst = Path.Combine(gameDir, item.Key);
                    // Generate hkcz.dll once, after the final EXE (possibly restored from backup) is known.
                    if (!FileNames.Equals(item.Key, HkczDllName) && (!File.Exists(dst) || Digest(dst) != ComputeSha256(item.Value)))
                        tx.Change(dst, () => File.WriteAllBytes(dst, item.Value));
                    done++;
                    if (progress != null && (done % 8 == 0 || done == catalog.Files.Count))
                        progress(done * 98 / catalog.Files.Count, (en ? "Writing " : "正在写入 ") + item.Key);
                }
                if (exeExists)
                {
                    if (force)
                    {
                        if (forcePreserveExe)
                        {
                            try
                            {
                                if (!File.Exists(exeBak)) backedUp++;
                                PreserveExe(tx, exeDst, exeBak, exeBytes);
                            }
                            catch (Exception ex)
                            {
                                forcePatchExe = false;
                                if (log != null) log((en ? "Force install: EXE backup skipped: " : "强制安装：跳过主程序备份：") + ex.Message);
                            }
                        }
                        if (forcePatchExe && originalExe != null)
                        {
                            try
                            {
                                byte[] patchedExe = StaticAllPatcher.PatchExe(originalExe);
                                tx.Change(exeDst, () => File.WriteAllBytes(exeDst, patchedExe));
                            }
                            catch (Exception ex)
                            {
                                if (log != null) log((en ? "Force install: executable patch skipped: " : "强制安装：跳过主程序修补：") + ex.Message);
                            }
                        }
                    }
                    else
                    {
                        if (!File.Exists(exeBak)) backedUp++;
                        PreserveExe(tx, exeDst, exeBak, exeBytes);
                        if (!StaticAllPatcher.IsFullyPatched(exeBytes))
                        {
                            byte[] patchedExe = StaticAllPatcher.PatchExe(originalExe);
                            tx.Change(exeDst, () => File.WriteAllBytes(exeDst, patchedExe));
                        }
                    }
                }
                string dllDst = Path.Combine(gameDir, HkczDllName);
                var dllLayout = ReadGameLayout(gameDir);
                if (dllLayout == null) throw new InvalidDataException(DllRepairMessage);
                byte[] patchedDll = StaticPatcher.PatchDllBytes(catalog.Files[HkczDllName], dllLayout);
                if (!File.Exists(dllDst) || Digest(dllDst) != ComputeSha256(patchedDll))
                    tx.Change(dllDst, () => File.WriteAllBytes(dllDst, patchedDll));
                if (updateSource != null && !force)
                {
                    if (progress != null) progress(99, en ? "Verifying installation" : "正在核对升级和汉化结果");
                    var result = VerifyAll(ValidateGameDir(gameDir), en, log ?? delegate(string line) { });
                    if (!result.Ok)
                        throw new InvalidDataException("Final verification failed / 最终校验失败: " +
                            result.Exe + " | " + result.Data + " | " + result.Audio);
                }
                tx.Commit();
            }
            int count = catalog.Files.Count - (copySelf ? 1 : 0);
            if (progress != null) progress(100, en ? "Installation complete." : "安装完成。");
            if (log != null)
            {
                if (copySelf) log((en ? "Copied launcher to " : "启动器已复制到 ") + launcher);
                if (previous != null)
                    log((en ? "Earlier originals retained in " : "较早的原文件保留在 ") + Path.Combine(gameDir, BackupFolderName, previous));
                log(string.Format(en ? "Installed {0} files, backed up {1} originals." : "安装了 {0} 个文件，新备份 {1} 个原文件。", count, backedUp));
                log((en ? "Backup folder: " : "备份目录：") + Path.Combine(gameDir, BackupFolderName));
            }
            bool shortcutCreated = false;
            if (createShortcut)
            {
                try { shortcutCreated = CreateDesktopShortcut(gameDir, en, log); }
                catch (Exception ex)
                {
                    if (log != null)
                        log((en ? "Warning: failed to create desktop shortcut: " : "警告：创建桌面快捷方式失败：") + ex.Message);
                }
            }
            return new InstallResult
            {
                FilesWritten = count, FilesBackedUp = backedUp, LauncherCopied = copySelf,
                LauncherTargetPath = launcher, ShortcutCreated = shortcutCreated
            };
        }

        // Installs only the dgVoodoo2 wrapper files as an independent stage before localization.
        public static void InstallDgVoodoo2(
            ValidationResult vr, string archOption, string dgSource, bool en,
            Action<int, string> progress, Action<string> log)
        {
            if (vr == null || string.IsNullOrEmpty(vr.NormalizedDir) || !Directory.Exists(vr.NormalizedDir))
                throw new InvalidOperationException(en ? "Select a valid game folder first." : "请先选择有效的游戏根目录。");
            if (string.IsNullOrEmpty(vr.FoundExePath))
                throw new InvalidOperationException(en ? "CONFLICT ZONE.exe was not found in the game folder." : "游戏目录中未找到 CONFLICT ZONE.exe。");
            string arch = (archOption ?? "auto").ToLowerInvariant();
            if (arch == "auto") arch = DetectOsArch();
            if (arch != "x86" && arch != "arm64")
                throw new ArgumentException(en ? "Select x86, ARM64 or Auto for dgVoodoo2." : "请选择 dgVoodoo2 架构（x86、ARM64 或自动）。");
            if (string.IsNullOrWhiteSpace(dgSource))
                throw new ArgumentException(en ? "Select the dgVoodoo2 v2.87.8 ZIP or folder." : "请选择 dgVoodoo2 v2.87.8 的 ZIP 或目录。");

            var catalog = new Catalog(arch, dgSource);
            foreach (string name in DgVoodooManagedFiles)
                if (!catalog.Files.ContainsKey(name))
                    throw new InvalidDataException("Incomplete dgVoodoo2 payload / 图形兼容层文件不完整: " + name);

            string gameDir = vr.NormalizedDir;
            int backedUp = 0, done = 0;
            string previous = null;
            bool preserveConfig = false;
            if (progress != null) progress(0, en ? "Preparing dgVoodoo2 " + arch : "正在准备 dgVoodoo2 " + arch);
            using (var tx = new Changes(gameDir))
            {
                var inv = new Inventory(gameDir, catalog);
                if (File.Exists(inv.Restored)) inv.Items.Clear();
                preserveConfig = inv.Items.ContainsKey("dgVoodoo.conf") && File.Exists(Path.Combine(gameDir, "dgVoodoo.conf"));
                if (preserveConfig && log != null) log(en ? "Preserved existing dgVoodoo.conf" : "保留现有 dgVoodoo.conf");
                foreach (string rel in DgVoodooManagedFiles)
                {
                    CheckPath(gameDir, rel);
                    CheckPath(inv.Backup, rel);
                }
                foreach (string rel in DgVoodooManagedFiles)
                {
                    if (inv.Items.ContainsKey(rel)) continue;
                    string dst = Path.Combine(gameDir, rel);
                    string bak = Path.Combine(inv.Backup, rel);
                    bool current = File.Exists(dst);
                    bool oldBackup = File.Exists(bak);
                    if (oldBackup && (!current || !FileNames.Equals(Digest(dst), Digest(bak))))
                    {
                        if (previous == null)
                            previous = Path.Combine("_previous", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N"));
                        CheckPath(inv.Backup, Path.Combine(previous, rel));
                        string archived = Path.Combine(gameDir, BackupFolderName, previous, rel);
                        tx.Change(archived, () => File.Copy(bak, archived));
                        if (!current) tx.Change(bak, () => File.Delete(bak));
                        oldBackup = false;
                    }
                    if (!oldBackup && current)
                    {
                        tx.Change(bak, () => File.Copy(dst, bak, true));
                        backedUp++;
                    }
                    inv.Items[rel] = File.Exists(bak) ? Digest(bak) : "-";
                }
                inv.Save(tx);
                foreach (string rel in DgVoodooManagedFiles)
                {
                    if (rel == "dgVoodoo.conf" && preserveConfig) { done++; continue; }
                    byte[] bytes = catalog.Files[rel];
                    string dst = Path.Combine(gameDir, rel);
                    if (!File.Exists(dst) || Digest(dst) != ComputeSha256(bytes))
                        tx.Change(dst, () => File.WriteAllBytes(dst, bytes));
                    done++;
                    if (progress != null) progress(done * 99 / DgVoodooManagedFiles.Length, (en ? "Writing " : "正在写入 ") + rel);
                }
                tx.Commit();
            }
            if (progress != null) progress(100, en ? "dgVoodoo2 installed." : "dgVoodoo2 安装完成。");
            if (log != null)
            {
                log((en ? "dgVoodoo2 architecture: " : "dgVoodoo2 架构：") + arch);
                if (previous != null)
                    log((en ? "Earlier originals retained in " : "较早的原文件保留在 ") + Path.Combine(gameDir, BackupFolderName, previous));
                log(string.Format(en ? "Installed dgVoodoo2 ({0} files, backed up {1} originals)." : "已安装 dgVoodoo2（{0} 个文件，新备份 {1} 个原文件）。", done, backedUp));
                log((en ? "Backup folder: " : "备份目录：") + Path.Combine(gameDir, BackupFolderName));
            }
        }

        public static UninstallResult Uninstall(string gameDir, bool en, Action<int, string> progress, Action<string> log)
        {
            gameDir = NormalizeDir(gameDir);
            int restored = 0, removed = 0, done = 0;
            bool keptSelf = false;
            var catalog = new Catalog("none");
            using (var tx = new Changes(gameDir))
            {
                var inv = new Inventory(gameDir, catalog);
                if (inv.Items.Count == 0)
                    throw new InvalidOperationException((en ? "Backup manifest not found: " : "未找到备份清单：") + inv.Manifest);
                if (File.Exists(inv.Restored))
                {
                    if (log != null) log(en ? "Already restored." : "已还原，无需重复操作。");
                    if (progress != null) progress(100, en ? "Already restored." : "已还原。");
                    tx.Commit();
                    return new UninstallResult();
                }
                string self = GetSelfExecutablePath();
                string originalLauncher;
                if (PathsEqual(self, Path.Combine(gameDir, LauncherExeName)) &&
                    inv.Items.TryGetValue(LauncherExeName, out originalLauncher) && originalLauncher != "-" &&
                    !FileNames.Equals(originalLauncher, Digest(self)))
                    throw new InvalidOperationException(en
                        ? "The original launcher must also be restored. Close this copy and run Restore from outside the game folder."
                        : "需要同时还原旧启动器。请关闭此副本，改用游戏目录外的启动器执行还原。");
                string exeDstU = FindLaunchableGameExe(gameDir) ?? Path.Combine(gameDir, TargetExeName);
                string exeBakU = ExeBackup(gameDir, exeDstU);
                if (File.Exists(exeBakU)) ReadOriginalExe(exeBakU);
                if (!File.Exists(exeBakU) && (File.Exists(exeBakU + ".sha256") || ValidateGameDir(gameDir).StaticPatched))
                    throw new InvalidOperationException(en
                        ? "The executable was statically patched without an original backup; restore CONFLICT ZONE.exe first."
                        : "主程序已被静态补丁修改，但缺少原始主程序备份；请先自行恢复 CONFLICT ZONE.exe 再操作。");
                foreach (var item in inv.Items)
                {
                    string dst = Path.Combine(gameDir, item.Key);
                    string bak = Path.Combine(inv.Backup, item.Key);
                    if (PathsEqual(dst, self))
                    {
                        keptSelf = true;
                        if (log != null) log(en ? "Kept running launcher. Original backup retained." : "保留正在运行的启动器及原有备份。");
                    }
                    else if (item.Value != "-")
                    {
                        tx.Change(dst, () => File.Copy(bak, dst, true));
                        restored++;
                    }
                    else if (File.Exists(dst))
                    {
                        tx.Change(dst, () => File.Delete(dst));
                        removed++;
                    }
                    done++;
                    if (progress != null && (done % 8 == 0 || done == inv.Items.Count))
                        progress(done * 98 / inv.Items.Count, (en ? "Restoring " : "正在还原 ") + item.Key);
                }
                if (File.Exists(exeBakU)) tx.Change(exeDstU, () => File.Copy(exeBakU, exeDstU, true));
                tx.Change(inv.Restored, () => File.WriteAllText(inv.Restored, "Restored\r\n"));
                tx.Commit();
            }
            if (progress != null) progress(100, en ? "Restore complete." : "还原完成。");
            if (log != null)
            {
                log(string.Format(en ? "Restored {0} originals, removed {1} added files." : "已恢复 {0} 个原文件，删除 {1} 个新增文件。", restored, removed));
                log((en ? "Backup preserved at " : "保留备份目录 ") + Path.Combine(gameDir, BackupFolderName));
            }
            return new UninstallResult { FilesRestored = restored, FilesRemoved = removed, KeptRunningLauncher = keptSelf };
        }
    }
}
