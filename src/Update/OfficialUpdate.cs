using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;

namespace ConflictZoneLaunchCN
{
    public static partial class PatchCore
    {
        internal const string UpdateBackup = "_backup_CZ15";
        const string UpdateList = "update.txt";
        const string Tutorial = @"DATA\Missions\Textes\mission61T.csc";
        const string MusicFix = @"DATA\Music\Escarmouche2.wav";
        const string Editor = "EdLand.exe";
        const string OfficialExe = "63CBC4890A80AA95207561CFB8F469A65D521E9B3A3C6EDE522610B3CEA3785A";
        const string DiscExe = "8359F001560F68231640D8AC4741E6D5AAAED135DE9E3C595BD5B26F0418902F";
        const string FilesHash = "2DFEF67A1FA97B3EC184B14E514749EFB2F09858ADA65FBA434B48DC53A59A30";
        const string UsHash = "86666E9D37DE029A46738C9D548F9A2BC55E8126AC3F322D3A8CE6C98023E1CD";

        sealed class UpdateEntry
        {
            internal string Name, Archive, Hash, Mp3, Mp3Hash;
            internal int Size, Mp3Size;
        }

        // Only paths from the two embedded inventories may be installed or restored.
        // The BF files themselves are supplied by the player and never bundled.
        sealed class UpdateCatalog
        {
            internal readonly Dictionary<string, UpdateEntry> Package = new Dictionary<string, UpdateEntry>(FileNames);
            internal readonly Dictionary<string, UpdateEntry> Targets = new Dictionary<string, UpdateEntry>(FileNames);
            internal readonly List<UpdateEntry> Audio = new List<UpdateEntry>();

            static IEnumerable<string[]> Lines(string name, char separator)
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                using (var r = new StreamReader(s))
                {
                    string line;
                    while ((line = r.ReadLine()) != null) yield return line.Split(separator);
                }
            }

            internal UpdateCatalog()
            {
                foreach (var row in Lines("Patch15.csv", ',').Skip(1))
                {
                    string name = row[1].Replace('/', '\\');
                    if (!name.StartsWith(@"DATA\", StringComparison.OrdinalIgnoreCase) && !FileNames.Equals(name, Editor)) continue;
                    var item = new UpdateEntry { Name = name, Archive = row[0], Hash = row[4],
                        Size = int.Parse(row[2], CultureInfo.InvariantCulture) };
                    Package.Add(name, item);
                    if (!FileNames.Equals(name, MusicFix)) Targets.Add(name, item);
                }
                foreach (var row in Lines("Audio15.txt", '|'))
                {
                    var item = new UpdateEntry { Name = Path.ChangeExtension(row[0], ".wav"),
                        Mp3 = row[0], Mp3Size = int.Parse(row[1], CultureInfo.InvariantCulture), Mp3Hash = row[2],
                        Size = int.Parse(row[3], CultureInfo.InvariantCulture), Hash = row[4] };
                    Targets.Add(item.Name, item);
                    Audio.Add(item);
                }
                if (Package.Count != 788 || Audio.Count != 331 || Targets.Count != 1118 ||
                    !Package.ContainsKey(MusicFix) || !Targets.ContainsKey(MusicFix))
                    throw new InvalidDataException("Incomplete v1.5 inventory / 1.5 内置清单不完整");
            }

            internal Dictionary<string, byte[]> Read(string directory)
            {
                var result = new Dictionary<string, byte[]>(FileNames);
                foreach (var archive in new[] { "files.bf", "US.bf" })
                {
                    string path = Path.Combine(directory, archive);
                    using (var stream = File.OpenRead(path))
                    {
                        if (stream.Length != (archive == "files.bf" ? 11992001 : 230316) ||
                            DigestStream(stream) != (archive == "files.bf" ? FilesHash : UsHash))
                            throw new InvalidDataException("Wrong or damaged English 1.5 archive / 英文 1.5 包不匹配或损坏: " + path);
                        stream.Position = 0;
                        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                        {
                            foreach (var e in zip.Entries)
                            {
                                UpdateEntry item;
                                if (!Package.TryGetValue(e.FullName.Replace('/', '\\'), out item)) continue;
                                if (item.Archive != archive || item.Size != e.Length) throw new InvalidDataException(item.Name);
                                byte[] bytes = ReadPayloadEntry(e);
                                if (ComputeSha256(bytes) != item.Hash) throw new InvalidDataException(item.Name);
                                result.Add(item.Name, bytes);
                            }
                        }
                    }
                }
                if (result.Count != Package.Count) throw new InvalidDataException("Incomplete .bf / 升级包不完整");
                return result;
            }
        }

        static readonly Lazy<UpdateCatalog> UpdateFiles = new Lazy<UpdateCatalog>(() => new UpdateCatalog());

        static bool Matches(string path, int size, string hash)
        {
            var info = new FileInfo(path);
            return info.Exists && info.Length == size && Digest(path) == hash;
        }

        // Immutable content-addressed backups survive repairs and a new installation
        // after undo. A missing original is represented by "-", not a zero-byte file.
        sealed class UpdateHistory
        {
            internal readonly Dictionary<string, string> Before = new Dictionary<string, string>(FileNames);
            internal readonly Dictionary<string, string> After = new Dictionary<string, string>(FileNames);
            internal readonly string Folder, Index, Restored;
            internal readonly bool Active;

            internal UpdateHistory(string root)
            {
                Folder = Path.Combine(root, UpdateBackup);
                Index = Path.Combine(Folder, UpdateList);
                Restored = Path.Combine(Folder, RestoredMarker);
                CheckPath(root, Path.Combine(UpdateBackup, UpdateList));
                CheckPath(root, Path.Combine(UpdateBackup, UpdateList + ".sha256"));
                CheckPath(root, Path.Combine(UpdateBackup, RestoredMarker));
                if (!File.Exists(Index))
                {
                    if (Directory.Exists(Folder) && Directory.EnumerateFileSystemEntries(Folder).Any())
                        throw new InvalidDataException("Missing upgrade history / 缺少升级记录: " + Index);
                    return;
                }
                Active = !File.Exists(Restored);
                if (Digest(Index) != File.ReadAllText(Index + ".sha256").Trim())
                    throw new InvalidDataException("Damaged upgrade history / 升级清单校验失败: " + Index);
                foreach (string line in File.ReadLines(Index))
                {
                    var p = line.Split('|');
                    if (p.Length != 3 || !UpdateFiles.Value.Targets.ContainsKey(p[0]) ||
                        (p[1] != "-" && !IsHash(p[1])) || !IsHash(p[2])) throw new InvalidDataException(Index);
                    Before.Add(p[0], p[1]);
                    After.Add(p[0], p[2]);
                }
                if (Before.Count != UpdateFiles.Value.Targets.Count) throw new InvalidDataException(Index);
            }

            static bool IsHash(string value)
            {
                return value.Length == 64 && value.All(c => (c >= 'A' && c <= 'F') || (c >= '0' && c <= '9'));
            }

            internal string Original(string hash)
            {
                CheckPath(Folder, hash);
                return Path.Combine(Folder, hash);
            }

            internal void CheckBackups()
            {
                foreach (string h in Before.Values.Distinct())
                    if (h != "-" && Digest(Original(h)) != h)
                        throw new InvalidDataException("Damaged upgrade backup / 升级备份损坏: " + h);
            }

            internal void Snapshot(Changes tx, string name, string path, string current)
            {
                if (Active) return;
                Before[name] = current;
                // Keep an unchanged original too. A later repair may replace it.
                if (current == "-") return;
                string bak = Original(current);
                if (!File.Exists(bak)) tx.Change(bak, () => File.Copy(path, bak));
                if (Digest(bak) != current) throw new InvalidDataException(bak);
            }

            internal void Save(Changes tx)
            {
                var rows = Before.Keys.OrderBy(n => n, FileNames).Select(n => n + "|" + Before[n] + "|" + After[n]);
                tx.Change(Index, () => File.WriteAllLines(Index, rows, Encoding.UTF8));
                tx.Change(Index + ".sha256", () => File.WriteAllText(Index + ".sha256", Digest(Index)));
                if (File.Exists(Restored)) tx.Change(Restored, () => File.Delete(Restored));
            }
        }

        static string ExeBackup(string root, string exe)
        {
            string name = Path.GetFileName(exe ?? TargetExeName) + ".orig";
            string rel = Path.Combine(BackupFolderName, name);
            CheckPath(root, rel);
            CheckPath(root, rel + ".sha256");
            return Path.Combine(root, rel);
        }

        static byte[] ReadOriginalExe(string backup)
        {
            if (new FileInfo(backup).Length > 16 * 1024 * 1024) throw new InvalidDataException(backup);
            var bytes = File.ReadAllBytes(backup);
            if (!StaticAllPatcher.IsOriginalGameExe(bytes) ||
                (File.Exists(backup + ".sha256") && File.ReadAllText(backup + ".sha256").Trim() != ComputeSha256(bytes)))
                throw new InvalidDataException("Invalid supported EXE backup / 主程序备份校验失败: " + backup);
            return bytes;
        }

        static void PreserveExe(Changes tx, string exe, string backup, byte[] bytes)
        {
            if (!File.Exists(backup))
            {
                if (File.Exists(backup + ".sha256") || !StaticAllPatcher.IsOriginalGameExe(bytes))
                    throw new InvalidDataException("Missing supported original / 找不到受支持的原始主程序: " + backup);
                tx.Change(backup, () => File.Copy(exe, backup));
            }
            byte[] original = ReadOriginalExe(backup);
            if (StaticAllPatcher.IsOriginalGameExe(bytes) && ComputeSha256(bytes) != ComputeSha256(original))
                throw new InvalidDataException("Different supported EXE already backed up / 已有不同的受支持主程序备份: " + backup);
            if (!File.Exists(backup + ".sha256"))
                tx.Change(backup + ".sha256", () => File.WriteAllText(backup + ".sha256", ComputeSha256(original)));
        }

        static bool HasLocalization(ValidationResult v)
        {
            return v.HasBackup && !v.IsRestored && v.HasLocalizationBackup;
        }

        static string DataPath(ValidationResult v, string name)
        {
            string rel = HasLocalization(v) && FileNames.Equals(name, Tutorial) ? Path.Combine(BackupFolderName, name) : name;
            CheckPath(v.NormalizedDir, rel);
            return Path.Combine(v.NormalizedDir, rel);
        }

        internal static void Upgrade(ValidationResult v, string source, bool en, Action<int, string> progress, Action<string> log)
        {
            using (var tx = new Changes(v.NormalizedDir))
            {
                ApplyUpdate(tx, ValidateGameDir(v.NormalizedDir), source, en, progress, log);
                tx.Commit();
            }
            if (progress != null) progress(100, en ? "Update complete" : "升级完成");
        }

        static void ApplyUpdate(Changes tx, ValidationResult v, string source, bool en, Action<int, string> progress, Action<string> log)
        {
            string root = v.NormalizedDir;
            if (string.IsNullOrEmpty(source)) throw new DirectoryNotFoundException("Select Patch folder / 请选择 Patch 目录");
            foreach (string rel in new[] { @"DATA\MOVIES\INTRO.MPG", @"DATA\MISSIONS\MISSION1.CSC" })
            {
                CheckPath(root, rel);
                var f = new FileInfo(Path.Combine(root, rel));
                if (!f.Exists || f.Length == 0) throw new InvalidDataException("Full installation required / 请先完整安装游戏: " + rel);
            }
            if (progress != null) progress(0, en ? "Checking English v1.5 archives" : "正在校验英文版 1.5 升级包");
            var catalog = UpdateFiles.Value;
            var package = catalog.Read(source);
            var history = new UpdateHistory(root);
            history.CheckBackups();
            bool localized = HasLocalization(v);
            if (localized && (!Matches(DataPath(v, Tutorial), catalog.Package[Tutorial].Size, catalog.Package[Tutorial].Hash) ||
                !File.Exists(Path.Combine(root, Tutorial))))
                throw new InvalidDataException("Restore localization before updating / 教学字幕备份不匹配，请先还原汉化");
            if (!localized && (v.IsInstalled || v.StaticPatched))
                throw new InvalidDataException("Missing localization history / 汉化清单缺失，请先恢复原版文件");
            foreach (var target in catalog.Targets.Values) CheckPath(root, target.Name);
            foreach (var a in catalog.Audio)
            {
                CheckPath(root, a.Mp3);
                if (!Matches(Path.Combine(root, a.Mp3), a.Mp3Size, a.Mp3Hash))
                    throw new InvalidDataException("Restore the original English MP3 / 请从完整英文原版恢复 MP3: " + a.Mp3);
            }

            // Never overwrite the selected executable, its existing backup or source MP3s.
            string backup = ExeBackup(root, v.FoundExePath);
            if (v.FoundExePath != null) CheckPath(root, Path.GetFileName(v.FoundExePath));
            if (v.State == ValidationState.Ok && v.StaticPatched)
                PreserveExe(tx, v.FoundExePath, backup, File.ReadAllBytes(v.FoundExePath));
            else if (File.Exists(backup) || File.Exists(backup + ".sha256")) ReadOriginalExe(backup);
            if (log != null) log(v.State == ValidationState.Ok && v.StaticPatched
                ? "EXE_BACKUP=" + backup : "EXE=" + (v.OfficialExe == OfficialExeKind.Packed15 ? "OFFICIAL_15_SAFEDISC" : v.OfficialExe == OfficialExeKind.Unpacked15 ? "OFFICIAL_15_UNPACKED" : v.State.ToString()) + " | " + v.GetMessage(en));

            int done = 0, written = 0, converted = 0;
            foreach (var item in catalog.Targets.Values.OrderBy(x => x.Mp3 == null ? 0 : 1))
            {
                string path = DataPath(v, item.Name);
                string current = File.Exists(path) ? Digest(path) : "-";
                history.Snapshot(tx, item.Name, path, current);
                string expected = item.Hash;
                if (history.Active && item.Mp3 != null) expected = history.After[item.Name];
                if (current != expected || (item.Mp3 != null && !PatchAudio.IsPcm(path, item.Size)))
                {
                    byte[] bytes;
                    if (item.Mp3 == null) bytes = package[item.Name];
                    else
                    {
                        try
                        {
                            byte[] frames = FileNames.Equals(item.Name, MusicFix)
                                ? PatchAudio.UnwrapMp3(package[MusicFix]) : File.ReadAllBytes(Path.Combine(root, item.Mp3));
                            using (var pcm = new MemoryStream(item.Size))
                            {
                                PatchAudio.Convert(frames, pcm);
                                if (pcm.Length != item.Size) throw new InvalidDataException("Unexpected PCM length / 音频长度不符");
                                bytes = pcm.GetBuffer();
                            }
                            // FP rounding can vary between x86 runtimes. Seal this
                            // installation's actual PCM digest for subsequent checks.
                            expected = ComputeSha256(bytes);
                            converted++;
                        }
                        catch (Exception ex) { throw new InvalidDataException(item.Mp3 + " | " + ex.GetBaseException().Message, ex); }
                    }
                    tx.Change(path, () => File.WriteAllBytes(path, bytes));
                    if (!Matches(path, item.Size, expected) || (item.Mp3 != null && !PatchAudio.IsPcm(path, item.Size)))
                        throw new InvalidDataException("Update validation failed / 升级写入校验失败: " + item.Name);
                    written++;
                }
                history.After[item.Name] = expected;
                done++;
                if (progress != null && (done % 30 == 0 || item.Mp3 != null))
                    progress(item.Mp3 == null ? done * 20 / 787 : 20 + (done - 787) * 78 / catalog.Audio.Count,
                        (item.Mp3 == null ? (en ? "Data " : "数据 ") : (en ? "Audio " : "音频 ")) + item.Name);
            }
            if (!history.Active || written != 0) history.Save(tx);
            if (log != null) log(string.Format(en
                ? "v1.5 data stage. {0} files written, {1} WAV converted. 331 MP3s retained. EXE unchanged."
                : "1.5 数据阶段写入 {0} 个文件，转换 {1} 个 WAV。已保留 331 个 MP3 和现有主程序。", written, converted));
        }

        internal static void UndoUpdate(string root, bool en, Action<int, string> progress)
        {
            using (var tx = new Changes(root))
            {
                var v = ValidateGameDir(root);
                var history = new UpdateHistory(root);
                if (!history.Active) throw new InvalidOperationException("No active upgrade / 没有可撤销的升级");
                if (HasLocalization(v) || v.IsInstalled || v.StaticPatched)
                    throw new InvalidOperationException("Restore localization first / 请先还原汉化");
                history.CheckBackups();
                int done = 0;
                foreach (var entry in history.Before)
                {
                    string path = DataPath(v, entry.Key);
                    string current = File.Exists(path) ? Digest(path) : "-";
                    if (current != entry.Value)
                    {
                        if (current != "-" && current != history.After[entry.Key])
                            throw new IOException("File changed after upgrade / 升级后文件被修改，已停止还原: " + entry.Key);
                        if (entry.Value == "-") tx.Change(path, () => File.Delete(path));
                        else tx.Change(path, () => File.Copy(history.Original(entry.Value), path, true));
                    }
                    if (++done % 25 == 0 && progress != null) progress(done * 99 / history.Before.Count, entry.Key);
                }
                tx.Change(history.Restored, () => File.WriteAllText(history.Restored, "Restored\r\n"));
                tx.Commit();
            }
            if (progress != null) progress(100, en ? "Upgrade undone" : "已撤销升级");
        }
    }
}
