using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace ConflictZoneLaunchCN
{
    public static partial class PatchCore
    {
        const string DgVoodooManifestEntry = "dgvoodoo2.txt";

        static Stream OpenPayloadStream()
        {
            var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip");
            if (s == null) throw new InvalidOperationException("内嵌补丁载荷 payload.zip 缺失。 / Embedded payload.zip resource is missing.");
            return s;
        }

        public static byte[] ReadPayloadEntry(string name)
        {
            using (var payload = OpenPayloadStream())
            using (var zip = new ZipArchive(payload, ZipArchiveMode.Read))
                return ReadPayloadEntry(zip.GetEntry(name));
        }

        static byte[] ReadPayloadEntry(ZipArchiveEntry entry)
        {
            if (entry == null) return null;
            using (var es = entry.Open())
            using (var ms = new MemoryStream())
            {
                es.CopyTo(ms);
                return ms.ToArray();
            }
        }

        public static int CountPayloadFiles() { return LaunchFiles.Count; }

        static string ComputeSha256(byte[] data)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
        }

        internal static string Digest(string path)
        {
            using (var file = File.OpenRead(path))
                return DigestStream(file);
        }

        static string DigestStream(Stream file)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
        }

        // Only the built-in manifests define eligible files.
        sealed class Catalog
        {
            internal readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>(FileNames);
            // Map each allowed digest to its package, independent of ZIP entry order.
            internal readonly Dictionary<string, Dictionary<string, string>> Hashes =
                new Dictionary<string, Dictionary<string, string>>(FileNames);

            internal Catalog(string arch, string source = null)
            {
                using (var stream = OpenPayloadStream())
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    var expected = new Dictionary<string, string>(FileNames);
                    var index = zip.GetEntry("hashes.txt");
                    if (index == null) throw new InvalidDataException("Missing hashes.txt / 缺少补丁校验清单");
                    using (var sr = new StreamReader(index.Open(), Encoding.UTF8))
                    {
                        string line;
                        while ((line = sr.ReadLine()) != null)
                        {
                            var parts = line.Split('|');
                            if (parts.Length != 2 || parts[1].Length != 64) throw new InvalidDataException("Invalid hashes.txt");
                            expected.Add(parts[0].Replace('\\', '/'), parts[1]);
                        }
                    }

                    var dvIndex = zip.GetEntry(DgVoodooManifestEntry);
                    var dg = new DgVoodooSource(dvIndex, Hashes);

                    foreach (var entry in zip.Entries)
                    {
                        if (entry == index || entry == dvIndex || string.IsNullOrEmpty(entry.Name)) continue;
                        string name = entry.FullName.Replace('\\', '/');
                        string hash;
                        if (!expected.TryGetValue(name, out hash)) throw new InvalidDataException("Missing SHA-256: " + name);
                        expected.Remove(name);
                        int slash = name.IndexOf('/');
                        string group = slash < 0 ? "" : name.Substring(0, slash + 1);
                        string rel = slash < 0 ? "" : name.Substring(slash + 1).Replace('/', '\\');
                        if (group != "files/" ||
                            rel.Split('\\').Any(p => p == "." || p == ".." || p.Length == 0 || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
                            throw new InvalidDataException("Invalid payload path: " + name);
                        byte[] bytes = ReadPayloadEntry(entry);
                        if (!FileNames.Equals(ComputeSha256(bytes), hash)) throw new InvalidDataException("SHA-256 mismatch: " + name);
                        if (!Hashes.ContainsKey(rel)) Hashes.Add(rel, new Dictionary<string, string>(FileNames));
                        Hashes[rel].Add(hash, group);
                        if (arch != "none" || !FileNames.Equals(rel, "dgVoodoo.conf")) Files.Add(rel, bytes);
                    }
                    if (expected.Count != 0 || !Hashes.ContainsKey("dgVoodoo.conf") || !Files.ContainsKey(HkczDllName) || !Files.ContainsKey(@"DATA\Lang\lang_eng.dll"))
                        throw new InvalidDataException("Incomplete payload / 补丁载荷不完整");

                    if (arch != "none") dg.Load(source, arch, Files);
                }
            }
        }
    }
}
