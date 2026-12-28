using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ConflictZoneLaunchCN
{
    /// <summary>
    /// In-process converter for the official SafeDisc 2.40.011 English v1.5 executable.
    /// It is a pure byte transformation: no child process, DLL injection, API hook, or temp PE execution.
    /// </summary>
    internal static partial class OfficialExeConverter
    {
        sealed class SectionInfo
        {
            public string Name;
            public uint VirtualSize;
            public uint VirtualAddress;
            public uint RawSize;
            public uint RawOffset;
        }

        sealed class ImageInfo
        {
            public int PeOffset;
            public int OptionalOffset;
            public int SectionTableOffset;
            public int SectionCount;
            public SectionInfo[] Sections;
        }

        sealed class ProtectedImport
        {
            public int DescriptorIndex;
            public uint FirstThunk;
            public int Count;
        }

        internal static byte[] Convert(byte[] input)
        {
            if (input == null) throw new ArgumentNullException("input");
            if (input.Length != OfficialPackedSize)
                throw new InvalidDataException("Unsupported official executable size.");

            byte[] data = new byte[input.Length];
            Buffer.BlockCopy(input, 0, data, 0, input.Length);

            ImageInfo image = ParsePe(data);
            SectionInfo text = FindSection(image, ".text");
            SectionInfo dataSection = FindSection(image, ".data");
            SectionInfo idata = FindSection(image, ".idata");
            SectionInfo reloc = FindSection(image, ".reloc");
            SectionInfo stxt774 = FindSection(image, "stxt774");

            List<int> relocations = ReadRelocations(data, reloc);
            DecryptSection(data, text, relocations);
            DecryptSection(data, dataSection, relocations);
            byte[] stxtPlain = DecryptStxt774(data, stxt774);

            List<ProtectedImport> protectedImports = DecryptImports(data, image, idata);
            FixIndirectCalls(data, image, stxtPlain, protectedImports);
            ApplyStxt774Fixes(data, text);

            int textVirtualEnd = (int)text.RawOffset + (int)text.VirtualSize;
            int textRawEnd = (int)text.RawOffset + (int)text.RawSize;
            for (int i = textVirtualEnd; i < textRawEnd; i++) data[i] = 0;

            FinalizeHeaders(data, image, idata);

            int removedStart = (int)stxt774.RawOffset;
            for (int i = removedStart; i < data.Length; i++) data[i] = 0;
            return data;
        }

        static ImageInfo ParsePe(byte[] data)
        {
            int pe = (int)ReadU32(data, 0x3C);
            int count = ReadU16(data, pe + 6);
            int optionalSize = ReadU16(data, pe + 20);
            int optional = pe + 24;
            int sectionTable = optional + optionalSize;
            SectionInfo[] sections = new SectionInfo[count];
            for (int i = 0; i < count; i++)
            {
                int o = sectionTable + i * 40;
                SectionInfo sec = new SectionInfo();
                sec.Name = Encoding.ASCII.GetString(data, o, 8).TrimEnd('\0');
                sec.VirtualSize = ReadU32(data, o + 8);
                sec.VirtualAddress = ReadU32(data, o + 12);
                sec.RawSize = ReadU32(data, o + 16);
                sec.RawOffset = ReadU32(data, o + 20);
                sections[i] = sec;
            }
            ImageInfo image = new ImageInfo();
            image.PeOffset = pe;
            image.OptionalOffset = optional;
            image.SectionTableOffset = sectionTable;
            image.SectionCount = count;
            image.Sections = sections;
            return image;
        }

        static SectionInfo FindSection(ImageInfo image, string name)
        {
            for (int i = 0; i < image.Sections.Length; i++)
            {
                if (image.Sections[i].Name == name) return image.Sections[i];
            }
            throw new InvalidDataException("Missing PE section: " + name);
        }

        static int RawOffsetForRva(ImageInfo image, uint rva)
        {
            for (int i = 0; i < image.Sections.Length; i++)
            {
                SectionInfo sec = image.Sections[i];
                if (rva < sec.VirtualAddress) continue;
                uint delta = rva - sec.VirtualAddress;
                uint span = Math.Max(sec.VirtualSize, sec.RawSize);
                if (delta < span)
                    return (int)sec.RawOffset + (int)delta;
            }
            throw new InvalidDataException("RVA outside PE sections.");
        }

        static List<int> ReadRelocations(byte[] data, SectionInfo reloc)
        {
            List<int> result = new List<int>();
            int start = (int)reloc.RawOffset;
            int end = start + (int)reloc.RawSize;
            int o = start;
            while (o + 8 <= end)
            {
                int page = (int)ReadU32(data, o);
                int size = (int)ReadU32(data, o + 4);
                if (size < 8 || o + size > end) break;
                for (int p = o + 8; p < o + size; p += 2)
                {
                    int entry = ReadU16(data, p);
                    if ((entry >> 12) == 3) result.Add(page + (entry & 0xFFF));
                }
                o += size;
            }
            result.Sort();
            return result;
        }

        static void DecryptSection(byte[] data, SectionInfo sec, List<int> relocations)
        {
            int rawStart = (int)sec.RawOffset;
            int rawSize = (int)sec.RawSize;
            int secRva = (int)sec.VirtualAddress;
            int ri = 0;
            for (int pageOff = 0; pageOff < rawSize; pageOff += 0x1000)
            {
                int pageLen = Math.Min(0x1000, rawSize - pageOff);
                int pageRva = secRva + pageOff;
                int pageEnd = pageRva + pageLen;
                while (ri < relocations.Count && relocations[ri] + 4 <= pageRva) ri++;
                int rj = ri;
                List<int[]> intervals = new List<int[]>();
                while (rj < relocations.Count && relocations[rj] < pageEnd)
                {
                    int a = Math.Max(pageRva, relocations[rj]);
                    int b = Math.Min(pageEnd, relocations[rj] + 4);
                    if (b > a) intervals.Add(new int[] { a, b });
                    rj++;
                }
                List<int[]> merged = new List<int[]>();
                for (int i = 0; i < intervals.Count; i++)
                {
                    int a = intervals[i][0];
                    int b = intervals[i][1];
                    if (merged.Count != 0 && a <= merged[merged.Count - 1][1])
                    {
                        if (b > merged[merged.Count - 1][1]) merged[merged.Count - 1][1] = b;
                    }
                    else
                    {
                        merged.Add(new int[] { a, b });
                    }
                }
                int pos = pageRva;
                for (int i = 0; i < merged.Count; i++)
                {
                    int a = merged[i][0];
                    int b = merged[i][1];
                    if (a > pos) DecryptChunk(data, rawStart + pageOff + (pos - pageRva), a - pos);
                    if (b > pos) pos = b;
                }
                if (pos < pageEnd) DecryptChunk(data, rawStart + pageOff + (pos - pageRva), pageEnd - pos);
                while (ri < relocations.Count && relocations[ri] + 4 <= pageEnd) ri++;
            }
        }

        static byte[] DecryptStxt774(byte[] data, SectionInfo sec)
        {
            int length = (int)sec.VirtualSize;
            byte[] plain = new byte[length];
            Buffer.BlockCopy(data, (int)sec.RawOffset, plain, 0, length);
            DecryptChunk(plain, 0, length);
            return plain;
        }

        static void DecryptChunk(byte[] data, int offset, int length)
        {
            int words = length >> 2;
            for (int pass = 0; pass < 2; pass++)
            {
                Op[] ops = pass == 0 ? Transform1 : Transform2;
                for (int i = 0; i < words; i++)
                {
                    int p = offset + i * 4;
                    uint mix = ((uint)i << 24) | ((uint)i << 16) | ((uint)i << 8) | (uint)i;
                    uint value = ReadU32(data, p) ^ mix;
                    value = EvalOps(ops, value);
                    WriteU32(data, p, value);
                }
            }

            int pos = offset;
            int remaining = length;
            if (remaining > 7)
            {
                while (remaining > 15 || remaining == 8)
                {
                    TeaDecryptBlock(data, pos);
                    pos += 8;
                    remaining -= 8;
                }
                if (remaining != 0)
                {
                    TeaDecryptBlock(data, pos - 8 + remaining);
                    TeaDecryptBlock(data, pos);
                }
            }
        }

        static void TeaDecryptBlock(byte[] data, int offset)
        {
            uint v0 = ReadU32(data, offset);
            uint v1 = ReadU32(data, offset + 4);
            uint sum = unchecked(TeaDelta * 32u);
            for (int i = 0; i < 32; i++)
            {
                uint a = unchecked(((((v0 << 4) + TeaK2) ^ (v0 + sum)) ^ ((v0 >> 5) + TeaK3)));
                v1 = unchecked(v1 - a);
                uint c = unchecked(((((v1 << 4) + TeaK0) ^ (v1 + sum)) ^ ((v1 >> 5) + TeaK1)));
                v0 = unchecked(v0 - c);
                sum = unchecked(sum - TeaDelta);
            }
            WriteU32(data, offset, v0);
            WriteU32(data, offset + 4, v1);
        }

        static List<ProtectedImport> DecryptImports(byte[] data, ImageInfo image, SectionInfo idata)
        {
            List<ProtectedImport> result = new List<ProtectedImport>();
            int descriptorBase = (int)idata.RawOffset;
            int keyIndex = 0;
            for (int di = 0; ; di++)
            {
                int descOffset = descriptorBase + di * 20;
                uint oft = ReadU32(data, descOffset);
                uint nameRva = ReadU32(data, descOffset + 12);
                if (oft == 0 && nameRva == 0) break;
                uint ft = ReadU32(data, descOffset + 16);
                int oftOffset = RawOffsetForRva(image, oft);
                if (ReadU32(data, oftOffset) != 0) continue;
                if (keyIndex >= ImportKeys.Length) throw new InvalidDataException("Unexpected API table count.");
                uint key = ImportKeys[keyIndex++];
                WriteU32(data, oftOffset, key);

                int count = 0;
                while (ReadU32(data, oftOffset + count * 4) != 0) count++;

                uint state = 0xA0D91537u;
                for (int b = 0; b < (count >> 1); b++)
                {
                    int p = oftOffset + b * 8;
                    WriteU32(data, p, ReadU32(data, p) ^ state);
                    state = unchecked(state * 0x29CBFA71u + 0x0DFA374Au);
                    WriteU32(data, p + 4, ReadU32(data, p + 4) ^ state);
                    state = unchecked(state * 0x29CBFA71u + 0x91EE2728u);
                    TeaDecryptBlock(data, p);
                }

                for (int i = 0; i < count; i++)
                {
                    uint pointer = ReadU32(data, oftOffset + i * 4);
                    int pointerOffset = RawOffsetForRva(image, pointer);
                    int length = data[pointerOffset];
                    WriteU16(data, pointerOffset, 0);
                    DecryptName(data, pointerOffset + 2, length);
                }

                int[] perm = GeneratePermutation(count);
                uint[] oldValues = new uint[count];
                for (int i = 0; i < count; i++) oldValues[i] = ReadU32(data, oftOffset + i * 4);
                for (int i = 0; i < count; i++)
                {
                    int j = 0;
                    while (perm[j] != i) j++;
                    WriteU32(data, oftOffset + i * 4, oldValues[j]);
                }

                int ftOffset = RawOffsetForRva(image, ft);
                for (int i = 0; i <= count; i++)
                    WriteU32(data, ftOffset + i * 4, ReadU32(data, oftOffset + i * 4));

                ProtectedImport item = new ProtectedImport();
                item.DescriptorIndex = di;
                item.FirstThunk = ft;
                item.Count = count;
                result.Add(item);
            }
            return result;
        }

        static void DecryptName(byte[] data, int offset, int length)
        {
            if ((length >> 3) == 0)
            {
                byte state = 0x56;
                for (int i = 0; i < length; i++)
                {
                    data[offset + i] ^= state;
                    state = unchecked((byte)(state * 0x32 + 0x34));
                }
                return;
            }
            if ((length & 7) != 0)
                TeaDecryptBlock(data, offset + length - 8);
            uint state2 = 0x1437A1E9u;
            int blocks = length >> 3;
            for (int b = 0; b < blocks; b++)
            {
                int p = offset + b * 8;
                WriteU32(data, p, ReadU32(data, p) ^ state2);
                state2 = unchecked(state2 * 0xE32A79DCu + 0x274B0EFAu);
                WriteU32(data, p + 4, ReadU32(data, p + 4) ^ state2);
                state2 = unchecked(state2 * 0xE32A79DCu + 0x292881EDu);
                TeaDecryptBlock(data, p);
            }
        }

        static int[] GeneratePermutation(int count)
        {
            int bits = 0;
            int x = count;
            do
            {
                bits++;
                x >>= 1;
            } while (x != 0);

            int[] perm = new int[count];
            for (int i = 0; i < count; i++) perm[i] = i;
            uint rng = KeySeed;
            for (int i = 0; i < count; i++)
            {
                rng = unchecked(rng * 0x35E85A6Du + 0x361962E9u);
                uint product = unchecked((rng >> bits) * (uint)count);
                int r = (int)(product >> (32 - bits));
                int temp = perm[i];
                perm[i] = perm[r];
                perm[r] = temp;
            }
            return perm;
        }

        static void FixIndirectCalls(byte[] data, ImageInfo image, byte[] stxtPlain,
            List<ProtectedImport> protectedImports)
        {
            int tailStart = 8 + 127 * 29;
            int recordCount = ReadU16(stxtPlain, tailStart);
            int maskStart = tailStart + 2 + recordCount * 6;

            List<int> descriptorCounts = new List<int>();
            SectionInfo idata = FindSection(image, ".idata");
            int descriptorBase = (int)idata.RawOffset;
            for (int di = 0; ; di++)
            {
                int descOffset = descriptorBase + di * 20;
                uint oft = ReadU32(data, descOffset);
                uint nameRva = ReadU32(data, descOffset + 12);
                if (oft == 0 && nameRva == 0) break;
                int oftOffset = RawOffsetForRva(image, oft);
                int count = 0;
                while (ReadU32(data, oftOffset + count * 4) != 0) count++;
                descriptorCounts.Add(count);
            }

            int[] maskOffsets = new int[descriptorCounts.Count];
            int maskCursor = maskStart;
            for (int i = 0; i < descriptorCounts.Count; i++)
            {
                maskOffsets[i] = maskCursor;
                maskCursor += (descriptorCounts[i] + 7) / 8;
            }

            int ranges = protectedImports.Count;
            uint[] rangeStart = new uint[ranges];
            int[] rangeCount = new int[ranges];
            int[] rangeMask = new int[ranges];
            for (int j = 0; j < ranges; j++)
            {
                ProtectedImport item = protectedImports[j];
                rangeStart[j] = item.FirstThunk;
                rangeCount[j] = item.Count;
                rangeMask[j] = maskOffsets[item.DescriptorIndex];
            }

            int sectionLimit = image.SectionCount - 2;
            for (int si = 0; si < sectionLimit; si++)
            {
                SectionInfo sec = image.Sections[si];
                if (sec.RawOffset == 0) continue;
                int rawStart = (int)sec.RawOffset;
                int size = (int)sec.RawSize;
                if (rawStart + size > data.Length) continue;

                int ebx = rawStart + 2;
                int end = rawStart + size - 4;
                int scan = rawStart;
                int ecx = rawStart + 2;
                while (true)
                {
                    scan++;
                    if (scan >= end) break;
                    int delta = scan - ebx;
                    ebx = scan;
                    ecx += delta;
                    int pos = ecx - 2;
                    if (pos < 0 || pos + 6 > data.Length) continue;
                    if (ReadU16(data, pos) != 0x15FF) continue;

                    uint x = unchecked((uint)(ebx - (rawStart + 2)));
                    uint y = EvalOps(Selector1, x) ^ x;
                    uint v = EvalOps(Selector2, y) ^ y;
                    if ((v & 3u) >= 2u) continue;

                    uint rva = unchecked(ReadU32(data, pos + 2) - ImageBase);
                    int foundRange = -1;
                    for (int j = 0; j < ranges; j++)
                    {
                        uint start = rangeStart[j];
                        uint sizeBytes = unchecked((uint)rangeCount[j] * 4u);
                        if (rva >= start && rva < unchecked(start + sizeBytes))
                        {
                            foundRange = j;
                            break;
                        }
                    }
                    if (foundRange < 0) continue;

                    uint count = unchecked((uint)rangeCount[foundRange]);
                    uint placeholderIndex = unchecked((rva - rangeStart[foundRange]) >> 2);
                    if (!HasMaskBit(stxtPlain, rangeMask[foundRange], placeholderIndex)) continue;

                    uint rotation = unchecked(x + KeySeed) % count;
                    uint index = unchecked(placeholderIndex + count - rotation) % count;
                    int guard = 0;
                    while (!HasMaskBit(stxtPlain, rangeMask[foundRange], index))
                    {
                        index = unchecked(index + count - rotation) % count;
                        guard++;
                        if (guard > rangeCount[foundRange] + 2) break;
                    }
                    uint newVa = unchecked(ImageBase + rangeStart[foundRange] + index * 4u);
                    WriteU32(data, pos + 2, newVa);
                }
            }
        }

        static bool HasMaskBit(byte[] stxtPlain, int maskOffset, uint index)
        {
            int offset = maskOffset + (int)(index >> 3);
            return (stxtPlain[offset] & (1 << (int)(index & 7u))) != 0;
        }

        static void ApplyStxt774Fixes(byte[] data, SectionInfo text)
        {
            int pairCount = StxtPatchTable.Length / 2;
            int textRawStart = (int)text.RawOffset;
            int textRawSize = (int)text.RawSize;
            for (int k = 0; k < pairCount; k++)
            {
                uint endRva = StxtPatchTable[k * 2];
                uint targetRva = StxtPatchTable[k * 2 + 1];
                int endOffset = textRawStart + ((int)endRva - (int)text.VirtualAddress);
                if (endOffset - 6 < 0 || endOffset > data.Length) throw new InvalidDataException("SafeDisc jump table out of range.");
                if (data[endOffset - 6] == 0xE9)
                {
                    WriteU16(data, endOffset - 6, 0x15FF);
                    WriteU32(data, endOffset - 4, unchecked(ImageBase + targetRva));
                }
                else if (data[endOffset - 5] == 0xE9)
                {
                    uint targetVa = unchecked(ImageBase + targetRva);
                    int foundThunk = -1;
                    for (int idx = textRawStart + textRawSize - 4; idx >= textRawStart + 2; idx--)
                    {
                        if (ReadU32(data, idx) == targetVa && ReadU16(data, idx - 2) == 0x25FF)
                        {
                            foundThunk = idx - 2;
                            break;
                        }
                    }
                    if (foundThunk < 0) throw new InvalidDataException("Missing API thunk for stxt774 reference.");
                    int thunkRva = (int)text.VirtualAddress + (foundThunk - textRawStart);
                    uint displacement = unchecked((uint)(thunkRva - (int)endRva));
                    data[endOffset - 5] = 0xE8;
                    WriteU32(data, endOffset - 4, displacement);
                }
                else
                {
                    throw new InvalidDataException("Unexpected stxt774 call site.");
                }
            }
        }

        static void FinalizeHeaders(byte[] data, ImageInfo image, SectionInfo idata)
        {
            WriteU16(data, image.PeOffset + 6, 6);
            WriteU32(data, image.PeOffset + 8, 0x73655965u);
            WriteU32(data, image.OptionalOffset + 16, 0x002AAC8Au);

            uint sizeOfImage = 0;
            for (int i = 0; i < 6; i++)
            {
                uint end = unchecked(image.Sections[i].VirtualAddress + image.Sections[i].VirtualSize);
                if (end > sizeOfImage) sizeOfImage = end;
            }
            WriteU32(data, image.OptionalOffset + 56, sizeOfImage);

            int directories = image.OptionalOffset + 96;
            WriteU32(data, directories + 8, idata.VirtualAddress);
            WriteU32(data, directories + 12 * 8, 0u);
            WriteU32(data, directories + 12 * 8 + 4, 0u);

            int removedStart = image.SectionTableOffset + 6 * 40;
            for (int i = 0; i < 0x20; i++) data[removedStart + i] = 0;
            byte[] signature = Encoding.ASCII.GetBytes(HeaderSignature);
            Buffer.BlockCopy(signature, 0, data, removedStart + 0x20, signature.Length);
        }

        static uint EvalOps(Op[] ops, uint x)
        {
            for (int i = 0; i < ops.Length; i++)
            {
                Op op = ops[i];
                switch (op.Code)
                {
                    case 0: x = unchecked(x - op.Imm); break;
                    case 1: x = unchecked(x + op.Imm); break;
                    case 2: x ^= op.Imm; break;
                    case 3:
                        {
                            int n = (int)(op.Imm & 31u);
                            x = n == 0 ? x : (x << n) | (x >> (32 - n));
                            break;
                        }
                    case 4:
                        {
                            int n = (int)(op.Imm & 31u);
                            x = n == 0 ? x : (x >> n) | (x << (32 - n));
                            break;
                        }
                    case 5: x = unchecked(x + 1u); break;
                    case 6: x = unchecked(x - 1u); break;
                    case 7: x = unchecked(0u - x); break;
                }
            }
            return x;
        }

        static ushort ReadU16(byte[] data, int offset)
        {
            return (ushort)(data[offset] | (data[offset + 1] << 8));
        }

        static uint ReadU32(byte[] data, int offset)
        {
            return (uint)(data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24));
        }

        static void WriteU16(byte[] data, int offset, int value)
        {
            data[offset] = (byte)(value & 0xFF);
            data[offset + 1] = (byte)((value >> 8) & 0xFF);
        }

        static void WriteU32(byte[] data, int offset, uint value)
        {
            data[offset] = (byte)(value & 0xFF);
            data[offset + 1] = (byte)((value >> 8) & 0xFF);
            data[offset + 2] = (byte)((value >> 16) & 0xFF);
            data[offset + 3] = (byte)((value >> 24) & 0xFF);
        }
    }
}
