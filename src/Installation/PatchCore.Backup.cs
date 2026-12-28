using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ConflictZoneLaunchCN
{
    public static partial class PatchCore
    {
        const string RestoredMarker = "restored.flag";
        const string Originals = "originals.sha256";
        static readonly StringComparer FileNames = StringComparer.OrdinalIgnoreCase;
        static readonly string[] ConfigFiles = { "dgVoodoo.conf", "hkcz.ini" };
        static readonly string[] DgVoodooManagedFiles = { "DDraw.dll", "D3DImm.dll", "dgVoodooCpl.exe", "dgVoodoo.conf" };

        static void CheckPath(string root, string relative)
        {
            string current = root;
            foreach (string component in relative.Split('\\'))
            {
                current = Path.Combine(current, component);
                if ((File.Exists(current) || Directory.Exists(current)) &&
                    (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Linked patch path / 补丁路径是链接: " + current);
            }
            if (Directory.Exists(current)) throw new IOException("Expected a file / 文件名与目录冲突: " + current);
        }

        // Capture the pre-operation state separately from the permanent first-install backup.
        // A failed repair must roll back to the working patch, not to the original English files.
        sealed class Changes : IDisposable
        {
            readonly string temp;
            readonly List<Action> undo = new List<Action>();
            readonly FileStream gate;
            bool committed;

            internal Changes(string root)
            {
                gate = new FileStream(Path.Combine(root, ".cz-install.lock"), FileMode.CreateNew, FileAccess.ReadWrite,
                    FileShare.None, 1, FileOptions.DeleteOnClose);
                temp = Path.Combine(root, ".cz-rollback-" + Guid.NewGuid().ToString("N"));
            }

            static void MakeWritable(string path)
            {
                if (!File.Exists(path)) return;
                var attrs = File.GetAttributes(path);
                if ((attrs & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
            }

            internal void Change(string dst, Action write)
            {
                string copy = null;
                if (File.Exists(dst))
                {
                    Directory.CreateDirectory(temp);
                    copy = Path.Combine(temp, undo.Count.ToString());
                    File.Copy(dst, copy);
                    MakeWritable(dst);
                }
                else Directory.CreateDirectory(Path.GetDirectoryName(dst));
                undo.Add(delegate
                {
                    if (copy != null && File.Exists(dst) && File.GetAttributes(copy) == File.GetAttributes(dst) &&
                        File.GetLastWriteTimeUtc(copy) == File.GetLastWriteTimeUtc(dst) && Digest(copy) == Digest(dst)) return;
                    MakeWritable(dst);
                    if (copy == null) File.Delete(dst);
                    else File.Copy(copy, dst, true);
                });
                write();
            }

            internal void Commit() { committed = true; }

            public void Dispose()
            {
                try
                {
                    if (!committed)
                    {
                        var errors = new List<Exception>();
                        for (int i = undo.Count - 1; i >= 0; i--)
                            try { undo[i](); } catch (Exception ex) { errors.Add(ex); }
                        if (errors.Count != 0)
                            throw new AggregateException("Incomplete rollback / 回滚不完整，保留恢复副本: " + temp, errors);
                    }
                    if (Directory.Exists(temp))
                    {
                        foreach (var f in Directory.GetFiles(temp)) { MakeWritable(f); File.Delete(f); }
                        Directory.Delete(temp);
                    }
                }
                finally { gate.Dispose(); }
            }
        }

        sealed class Inventory
        {
            internal readonly Dictionary<string, string> Items = new Dictionary<string, string>(FileNames);
            internal readonly string Backup, Manifest, Sums, Restored;

            internal Inventory(string root, Catalog catalog)
            {
                Backup = Path.Combine(root, BackupFolderName);
                Manifest = Path.Combine(Backup, ManifestFileName);
                Sums = Path.Combine(Backup, Originals);
                Restored = Path.Combine(Backup, RestoredMarker);
                foreach (string meta in new[] { ManifestFileName, Originals, RestoredMarker })
                    CheckPath(root, BackupFolderName + "\\" + meta);
                bool manifestMissing = !File.Exists(Manifest);
                if (manifestMissing && !File.Exists(Sums))
                {
                    if (File.Exists(Restored)) throw new InvalidDataException("Missing " + Manifest);
                    return;
                }
                if (manifestMissing || !File.Exists(Sums))
                    throw new InvalidDataException("Incomplete backup / 备份文件清单或摘要缺失");
                var recorded = new Dictionary<string, string>(FileNames);
                foreach (string line in File.ReadAllLines(Sums, Encoding.UTF8))
                {
                    string[] pair = line.Split('|');
                    if (pair.Length != 2) throw new InvalidDataException("Invalid " + Sums);
                    recorded.Add(pair[0], pair[1]);
                }
                foreach (string raw in File.ReadLines(Manifest, Encoding.UTF8))
                {
                    string rel = raw.Trim().Replace('/', '\\');
                    if (rel.Length == 0) continue;
                    if (!catalog.Hashes.ContainsKey(rel) && !FileNames.Equals(rel, LauncherExeName))
                        throw new InvalidDataException("Unknown patch file / 不认识的清单项目: " + rel);
                    CheckPath(root, rel);
                    CheckPath(Backup, rel);
                    string bak = Path.Combine(Backup, rel);
                    string hash = File.Exists(bak) ? Digest(bak) : "-";
                    string expected;
                    if (!recorded.TryGetValue(rel, out expected) || !FileNames.Equals(hash, expected))
                        throw new InvalidDataException("Original backup missing or changed / 原始备份丢失或已被修改: " + rel);
                    Items.Add(rel, hash);
                }
                if (Items.Count == 0 || Items.Count != recorded.Count)
                    throw new InvalidDataException("Incomplete " + Manifest);
            }

            internal void Save(Changes tx)
            {
                string[] names = Items.Keys.OrderBy(s => s, FileNames).ToArray();
                tx.Change(Manifest, () => File.WriteAllLines(Manifest, names, new UTF8Encoding(true)));
                tx.Change(Sums, () => File.WriteAllLines(Sums, names.Select(s => s + "|" + Items[s]), new UTF8Encoding(true)));
                if (File.Exists(Restored)) tx.Change(Restored, () => File.Delete(Restored));
            }
        }
    }
}
