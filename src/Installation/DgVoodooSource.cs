using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;

namespace ConflictZoneLaunchCN
{
    // Source paths are never used as destinations. Only the five pinned components are eligible.
    internal sealed class DgVoodooSource
    {
        sealed class Component
        {
            internal string Name, Group, Md5, Sha256;
            internal int Size;
        }

        readonly List<Component> entries = new List<Component>();
        static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

        internal DgVoodooSource(ZipArchiveEntry manifest, Dictionary<string, Dictionary<string,string>> hashes)
        {
            if (manifest == null) throw new InvalidDataException("Missing dgvoodoo2.txt");
            var expected = new HashSet<string>(Names) {
                "files/dgVoodooCpl.exe", "compat_x86/DDraw.dll", "compat_x86/D3DImm.dll",
                "compat_arm64_chpe_x86/DDraw.dll", "compat_arm64_chpe_x86/D3DImm.dll"
            };
            using (var reader = new StreamReader(manifest.Open()))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    string[] f = line.Split('|');
                    int size;
                    if (f.Length != 5 || f[0] != Path.GetFileName(f[0]) || !expected.Remove(f[1] + f[0])
                        || !int.TryParse(f[2], out size) || size < 1 || size > 4194304
                        || f[3].Length != 32 || f[4].Length != 64)
                        throw new InvalidDataException("Invalid dgvoodoo2.txt");
                    entries.Add(new Component { Name = f[0], Group = f[1], Size = size, Md5 = f[3], Sha256 = f[4] });
                    if (!hashes.ContainsKey(f[0])) hashes.Add(f[0], new Dictionary<string,string>(Names));
                    hashes[f[0]].Add(f[4], f[1]);
                }
            }
            if (expected.Count != 0) throw new InvalidDataException("Incomplete dgvoodoo2.txt");
        }

        internal void Load(string source, string arch, Dictionary<string,byte[]> files)
        {
            if (string.IsNullOrWhiteSpace(source))
                throw new ArgumentException("请选择 dgVoodoo2 v2.87.8 的 ZIP 或目录。 / Specify --dgvoodoo <zip or folder>.");
            string group = arch == "arm64" ? "compat_arm64_chpe_x86/" : "compat_x86/";
            var needed = entries.Where(c => c.Group == "files/" || c.Group == group).ToList();
            int count = 0;
            Action<string,long,Func<Stream>> inspect = (name, size, open) => {
                var c = needed.FirstOrDefault(x => Names.Equals(x.Name, name) && size == x.Size);
                if (c == null) return;
                if (++count > 100) throw new InvalidDataException("Too many dgVoodoo2 candidates.");
                using (var reader = new BinaryReader(open()))
                using (var sha = SHA256.Create())
                using (var md5 = MD5.Create())
                {
                    var data = reader.ReadBytes(c.Size + 1);
                    if (data.Length != c.Size || !Names.Equals(BitConverter.ToString(sha.ComputeHash(data)).Replace("-", ""), c.Sha256)
                        || !Names.Equals(BitConverter.ToString(md5.ComputeHash(data)).Replace("-", ""), c.Md5)) return;
                    files.Add(c.Name, data);
                    needed.Remove(c);
                }
            };
            if (Directory.Exists(source))
            {
                var pending = new Stack<DirectoryInfo>();
                pending.Push(new DirectoryInfo(source));
                int visited = 0;
                while (pending.Count != 0 && needed.Count != 0)
                {
                    foreach (var item in pending.Pop().EnumerateFileSystemInfos())
                    {
                        if (++visited > 20000) throw new InvalidDataException("请选择更小的目录。 / Select a smaller folder.");
                        if ((item.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        var file = item as FileInfo;
                        if (file == null) pending.Push((DirectoryInfo)item);
                        else inspect(file.Name, file.Length, file.OpenRead);
                        if (needed.Count == 0) break;
                    }
                }
            }
            else
            {
                using (var stream = File.OpenRead(source))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    foreach (var item in zip.Entries)
                    {
                        inspect(Path.GetFileName(item.FullName.Replace('/', '\\')), item.Length, item.Open);
                        if (needed.Count == 0) break;
                    }
                }
            }
            if (needed.Count != 0)
                throw new InvalidDataException("dgVoodoo2 v2.87.8 (" + arch + ") 缺失或版本不符 / Missing or mismatched: "
                    + string.Join(", ", needed.Select(x => x.Name)));
        }
    }
}
