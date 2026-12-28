using System;
using System.IO;

namespace ConflictZoneLaunchCN
{
    public enum OfficialExeKind
    {
        None,
        Packed15,
        Unpacked15
    }

    public static partial class PatchCore
    {
        internal const string OfficialUnpackedExe = "3C7ED3B4D697910F5612D6216E8BBFB4F507B62032AB026B685FE86C3D78941C";
        internal const string OfficialUnpackedSmallExe = "E1CF1A4C8F9F9F399E8F66895EB52125A9CF524F22AE2EED6C86EC2BB2E610B2";
        const int OfficialExeSize = 4311969;
        const int OfficialExeSmallSize = 3428397;

        internal static bool IsOfficialUnpackedHash(string hash)
        {
            return hash == OfficialUnpackedExe || hash == OfficialUnpackedSmallExe;
        }

        internal static bool IsOfficialExeCandidateLength(long length)
        {
            return length == OfficialExeSize || length == OfficialExeSmallSize;
        }

        static string ChooseCleanBackupName(string root, string exePath)
        {
            string fileName = Path.GetFileName(exePath);
            for (int i = 1; i <= 100; i++)
            {
                string name = i == 1 ? fileName + ".safedisc.bak" : fileName + ".safedisc." + i + ".bak";
                string path = Path.Combine(root, name);
                if (!File.Exists(path)) return name;
                try
                {
                    if (Digest(path) == OfficialExe) return name;
                }
                catch { }
            }
            throw new IOException("No free backup filename for the official executable / 无法为官方主程序创建备份文件名");
        }

        /// <summary>
        /// Replaces an official SafeDisc 2.40.011 1.5 executable with the deterministic
        /// in-process byte-converter output. No external cleaner or child process is used.
        /// The packed original is preserved beside it.
        /// </summary>
        internal static string CleanOfficialExe(ValidationResult vr, bool en, Action<int, string> progress, Action<string> log)
        {
            if (vr == null || string.IsNullOrEmpty(vr.NormalizedDir) || string.IsNullOrEmpty(vr.FoundExePath))
                throw new InvalidOperationException("Select the game folder containing the official CONFLICT ZONE.exe / 请选择包含官方 CONFLICT ZONE.exe 的游戏目录");
            if (vr.OfficialExe == OfficialExeKind.Unpacked15)
            {
                if (progress != null) progress(100, en ? "SafeDisc Patch is already applied to the official 1.5 EXE" : "官方 1.5 主程序已应用 SafeDisc 补丁");
                return null;
            }
            if (vr.OfficialExe != OfficialExeKind.Packed15)
                throw new InvalidOperationException(en
                    ? "The selected executable is not the official SafeDisc 1.5 CONFLICT ZONE.exe."
                    : "所选主程序不是官方 SafeDisc 1.5 CONFLICT ZONE.exe。");

            string root = vr.NormalizedDir;
            string exePath = vr.FoundExePath;
            CheckPath(root, Path.GetFileName(exePath));
            byte[] input = File.ReadAllBytes(exePath);
            if (input.Length != OfficialExeSize || ComputeSha256(input) != OfficialExe)
                throw new InvalidDataException(en
                    ? "Official 1.5 executable hash changed before applying SafeDisc Patch."
                    : "应用 SafeDisc 补丁前官方 1.5 主程序哈希不匹配。");

            if (progress != null) progress(5, en ? "Preparing in-process SafeDisc byte converter" : "正在准备进程内 SafeDisc 字节转换器");
            if (progress != null) progress(20, en ? "Applying SafeDisc Patch to official 1.5 SafeDisc executable in-process" : "正在进程内为官方 1.5 SafeDisc 主程序应用 SafeDisc 补丁");
            byte[] bytes = OfficialExeConverter.Convert(input);
            if (progress != null) progress(85, en ? "Verifying SafeDisc-patched executable" : "正在校验应用 SafeDisc 补丁后的主程序");
            if (bytes.Length != OfficialExeSize || ComputeSha256(bytes) != OfficialUnpackedExe)
                throw new InvalidDataException(en
                    ? "SafeDisc-patched executable verification failed."
                    : "SafeDisc 补丁结果校验失败。");

            string backupName = ChooseCleanBackupName(root, exePath);
            string backupPath = Path.Combine(root, backupName);
            CheckPath(root, backupName);
            bool createBackup = !File.Exists(backupPath);
            using (var tx = new Changes(root))
            {
                if (createBackup)
                    tx.Change(backupPath, delegate { File.Copy(exePath, backupPath); });
                tx.Change(exePath, delegate { File.WriteAllBytes(exePath, bytes); });
                tx.Commit();
            }
            if (Digest(exePath) != OfficialUnpackedExe)
                throw new InvalidDataException(en
                    ? "Executable write verification failed."
                    : "SafeDisc 补丁主程序写入校验失败。");
            if (log != null)
            {
                log((en ? "SafeDisc Patch applied to official 1.5 EXE: " : "官方 1.5 主程序已应用 SafeDisc 补丁：") + exePath);
                log((en ? "Packed original backup: " : "原 SafeDisc 主程序备份：") + backupPath);
                log("EXE_SHA256=" + OfficialUnpackedExe);
            }
            if (progress != null) progress(100, en ? "SafeDisc Patch applied to official 1.5 EXE" : "官方 1.5 主程序 SafeDisc 补丁完成");
            return backupPath;
        }
    }
}
