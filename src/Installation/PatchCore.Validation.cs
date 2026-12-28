using System;
using System.IO;
using System.Text;

namespace ConflictZoneLaunchCN
{
    public static partial class PatchCore
    {
        // Compatibility is defined by the executable layout, not the disc label.
        const uint SigDrawTextVal = 0x530CEC83;

        public static ValidationResult ValidateGameDir(string rawDir)
        {
            return ValidateGameDir(rawDir, true);
        }

        internal static ValidationResult ValidateGameDir(string rawDir, bool inspectDataVersion)
        {
            var r = new ValidationResult();
            if (string.IsNullOrWhiteSpace(rawDir))
            {
                r.State = ValidationState.Empty;
                r.Message = "请选择或拖入包含 CONFLICT ZONE.exe 的游戏根目录。";
                r.MessageEn = "Select or drop the game root directory containing CONFLICT ZONE.exe.";
                return r;
            }

            string dir = NormalizeDir(rawDir);
            if (dir == null)
            {
                r.State = ValidationState.DirNotFound;
                r.Message = "路径格式无效，请重新选择游戏根目录。";
                r.MessageEn = "Invalid path format. Please choose the game root directory again.";
                return r;
            }
            r.NormalizedDir = dir;

            if (!Directory.Exists(dir))
            {
                r.State = ValidationState.DirNotFound;
                r.Message = "目标目录不存在，请检查路径是否正确。";
                r.MessageEn = "Target directory does not exist. Please check the path.";
                return r;
            }

            string manifest = Path.Combine(dir, BackupFolderName, ManifestFileName);
            r.HasBackup = File.Exists(manifest) && File.Exists(Path.Combine(dir, BackupFolderName, Originals));
            r.IsRestored = File.Exists(Path.Combine(dir, BackupFolderName, RestoredMarker));
            if (r.HasBackup && !r.IsRestored)
            {
                try
                {
                    foreach (string line in File.ReadLines(manifest))
                    {
                        if (FileNames.Equals(line.Trim(), HkczDllName)) { r.HasLocalizationBackup = true; break; }
                    }
                }
                catch { }
            }
            if (inspectDataVersion) r.DataRevision = IdentifyGameData(dir);

            string exePath = FindLaunchableGameExe(dir);
            if (exePath == null)
            {
                r.State = ValidationState.ExeMissing;
                r.Message = "此目录中没有 CONFLICT ZONE.exe，可能不是游戏根目录（请勿选择 DATA 等子文件夹）。";
                r.MessageEn = "CONFLICT ZONE.exe was not found in this directory (do not select subfolders like DATA).";
                try
                {
                    var parent = Directory.GetParent(dir);
                    if (parent != null && FindLaunchableGameExe(parent.FullName) != null)
                        r.SuggestedRoot = parent.FullName;
                }
                catch { }
                return r;
            }

            r.FoundExePath = exePath;
            r.IsInstalled = !r.IsRestored && File.Exists(Path.Combine(dir, HkczDllName));
            try
            {
                using (var fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (fs.Length < 0x332000)
                    {
                        r.State = ValidationState.ExeMismatch;
                        r.Message = "CONFLICT ZONE.exe 体积异常（" + fs.Length + " 字节），可能已损坏或不是原版主程序。";
                        r.MessageEn = "CONFLICT ZONE.exe has an unexpected size (" + fs.Length + " bytes); it may be corrupted or modified.";
                        return r;
                    }
                    byte[] buf;
                    using (var reader = new BinaryReader(fs, Encoding.UTF8, true))
                        buf = reader.ReadBytes(0x1000);
                    if (buf[0] != 'M' || buf[1] != 'Z')
                    {
                        r.State = ValidationState.ExeMismatch;
                        r.Message = "CONFLICT ZONE.exe 不是有效的 Windows 可执行文件。";
                        r.MessageEn = "CONFLICT ZONE.exe is not a valid Windows executable.";
                        return r;
                    }
                    int pe = BitConverter.ToInt32(buf, 0x3C);
                    if (pe < 0x40 || pe > buf.Length - (24 + 224 + 8 * 40) ||
                        BitConverter.ToUInt32(buf, pe) != 0x4550 || BitConverter.ToUInt16(buf, pe + 4) != 0x14c ||
                        BitConverter.ToUInt16(buf, pe + 6) < 6 || BitConverter.ToUInt16(buf, pe + 6) > 8 || BitConverter.ToUInt16(buf, pe + 20) != 224 ||
                        BitConverter.ToUInt16(buf, pe + 24) != 0x10b ||
                        BitConverter.ToUInt32(buf, pe + 24 + 28) != 0x400000)
                    {
                        r.State = ValidationState.ExeMismatch;
                        r.Message = "CONFLICT ZONE.exe 的程序布局与本补丁不兼容。请单独核对主程序版本。";
                        r.MessageEn = "The executable layout is incompatible with this patch. Check the version of CONFLICT ZONE.exe separately.";
                        return r;
                    }
                    bool officialUnpacked = false;
                    if (IsOfficialExeCandidateLength(fs.Length))
                    {
                        fs.Seek(0, SeekOrigin.Begin);
                        byte[] whole = new byte[checked((int)fs.Length)];
                        int total = 0;
                        while (total < whole.Length)
                        {
                            int read = fs.Read(whole, total, whole.Length - total);
                            if (read <= 0) break;
                            total += read;
                        }
                        string wholeHash = total == whole.Length ? ComputeSha256(whole) : "";
                        if (wholeHash == OfficialExe)
                        {
                            r.OfficialExe = OfficialExeKind.Packed15;
                            r.State = ValidationState.ExeMismatch;
                            r.Message = "检测到官方 1.5 SafeDisc 主程序，可应用 SafeDisc 补丁生成可运行的主程序；原文件会保留备份。";
                            r.MessageEn = "Official 1.5 SafeDisc executable detected. Apply SafeDisc Patch to produce a runnable executable and keep a backup of the original.";
                            return r;
                        }
                        if (IsOfficialUnpackedHash(wholeHash)) officialUnpacked = true;
                    }
                    GameExeLayout layout = GameExeLayout.Detect(buf);
                    if (layout == null)
                    {
                        r.State = ValidationState.ExeMismatch;
                        r.Message = "仅支持官方 1.5 主程序。请分别检查主程序和游戏数据的版本。";
                        r.MessageEn = "Only the official 1.5 executable layout is supported.";
                        return r;
                    }
                    uint epRva = BitConverter.ToUInt32(buf, pe + 24 + 16);
                    fs.Seek(layout.MouseDrawTextOff, SeekOrigin.Begin);
                    var sBuf = new byte[4];
                    fs.Read(sBuf, 0, 4);
                    uint drawSig = BitConverter.ToUInt32(sBuf, 0);
                    // hkcz.dll resumes at DrawText + 5 after replaying the entire prologue.
                    int drawFifth = fs.ReadByte();
                    fs.Seek(layout.MouseSecondCallSiteOff, SeekOrigin.Begin);
                    int callOp = fs.ReadByte();

                    if (epRva != layout.EntryPointRva || drawSig != SigDrawTextVal ||
                        drawFifth != 0x55 || callOp != 0xE8)
                    {
                        r.State = ValidationState.ExeMismatch;
                        r.Message = string.Format(
                            "此版本与补丁不兼容（EP=0x{0:X6}, Sig=0x{1:X8}, Op=0x{2:X2}）。",
                            epRva, drawSig, callOp);
                        r.MessageEn = string.Format(
                            "Unsupported executable signature (EP=0x{0:X6}, Sig=0x{1:X8}, Op=0x{2:X2}).",
                            epRva, drawSig, callOp);
                        return r;
                    }
                    int sectionCount = BitConverter.ToUInt16(buf, pe + 6);
                    if (sectionCount == 6 && officialUnpacked)
                    {
                        r.OfficialExe = OfficialExeKind.Unpacked15;
                    }
                    else if (sectionCount == 8)
                    {
                        // Force repair is only available for the recognized 1.5 layout.
                        r.Layout = layout;
                        fs.Seek(0, SeekOrigin.Begin);
                        byte[] all;
                        using (var binary = new BinaryReader(fs, Encoding.UTF8, true))
                            all = binary.ReadBytes(checked((int)fs.Length));
                        r.FullyPatched = StaticAllPatcher.IsFullyPatched(all, out r.AudioNeedsRepair);
                        if (!r.FullyPatched && !r.AudioNeedsRepair)
                        {
                            r.State = ValidationState.ExeMismatch;
                            r.Message = "主程序静态补丁布局无效，请还原主程序后重新安装汉化补丁。";
                            r.MessageEn = "The static patch layout is invalid. Restore the executable before reinstalling.";
                            return r;
                        }
                        r.StaticPatched = true;
                        if (inspectDataVersion && r.IsInstalled)
                            r.DllNeedsRepair = !StaticPatcher.IsPatchedDllFile(Path.Combine(dir, HkczDllName), layout);
                    }
                    else
                    {
                        r.State = ValidationState.ExeMismatch;
                        r.Message = "请使用官方 1.5 主程序或本项目生成的完整汉化版本。";
                        r.MessageEn = "Use an official 1.5 executable or its fully localized installation.";
                        return r;
                    }
                    r.Layout = layout;
                }
            }
            catch (Exception ex)
            {
                r.State = ValidationState.ExeMismatch;
                r.Message = "无法读取 CONFLICT ZONE.exe：" + ex.Message;
                r.MessageEn = "Unable to read CONFLICT ZONE.exe: " + ex.Message;
                return r;
            }

            r.State = ValidationState.Ok;
            if (r.AudioNeedsRepair)
            {
                r.Message = "检测到旧版声音补丁，请点击「重新安装 / 修复」更新官方 1.5 的 DirectSound 初始化和音量处理。";
                r.MessageEn = "Outdated audio patch. Repair the localization to update DirectSound initialization and volume handling for 1.5.";
            }
            else if (r.OfficialExe == OfficialExeKind.Unpacked15)
            {
                r.Message = "官方 1.5 主程序（已应用 SafeDisc 补丁），可直接安装汉化补丁。";
                r.MessageEn = "Official 1.5 executable (SafeDisc Patch applied); ready for localization.";
            }
            else
            {
                r.Message = "主程序布局与补丁特征匹配。";
                r.MessageEn = "The game executable matches the required layout and signatures.";
            }
            return r;
        }

        // Four small files changed by files.bf and never replaced by localization.
        // The executable can be replaced independently. These hints must not
        // reject an unrecognized regional release or a user-modified map.
        static readonly string[,] DataSamples = {
            { @"DATA\Interface\Interface.txt", "02478DF4ED7A892DCC391EDB12C434AC18AE3C815E228158191107D77C1AC3D8", "4400EDA37570CF4DFA34C5C898CB28C00884968F4970481210F027AFEEA15CF0" },
            { @"DATA\Land\project0.dat\PatchFq.dat", "9B4B18EF96B3B2685F4A0333623DF3AE6B5CA734C8011A4A3C6CFD5FF8F4FC3A", "189E4238ADC9E0A48776CA8D17A9123EF1323BA50F90519F338A90AABDBCCB40" },
            { @"DATA\Land\project18.dat\PatchFq.dat", "8D19E7AB3867A76716D266BB15A83E2D2B09544E9ED8F14F616FF8E47DDF9BF0", "E0390FF87F2D5C2F3D7027C0EECBDD5A8727E3802BF6DBAFB027F0B637426AB3" },
            { @"DATA\Land\project60.dat\PatchFq.dat", "F95D89BCE6E5BBA98C90AE96B8EC7DA1977E4B7F1C50E60C1B985261232733D9", "875C2F16CE4DEBE13E1ED1EBB556F15ED00165501D6E5E34DEF0959D7F9782ED" }
        };

        static GameDataRevision IdentifyGameData(string dir)
        {
            int old = 0, updated = 0, count = DataSamples.GetLength(0);
            for (int i = 0; i < count; ++i)
            {
                try
                {
                    var sample = new FileInfo(Path.Combine(dir, DataSamples[i, 0]));
                    if (!sample.Exists || sample.Length > 65536) continue;
                    string value = Digest(sample.FullName);
                    if (value == DataSamples[i, 1]) ++old;
                    else if (value == DataSamples[i, 2]) ++updated;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (ArgumentException) { }
                catch (NotSupportedException) { }
            }
            if (old == count) return GameDataRevision.Base10;
            if (updated == count) return GameDataRevision.Update15;
            if (old > 0 && updated > 0) return GameDataRevision.Mixed;
            return GameDataRevision.Unknown;
        }
    }
}
