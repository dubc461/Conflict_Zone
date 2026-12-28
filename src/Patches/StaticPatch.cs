using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ConflictZoneLaunchCN
{
    // Offline PE patcher for scheme B (static patch). Adds a ".hkcz" section to
    // CONFLICT ZONE.exe that imports hkcz.dll!hkcz_draw_text, retargets the two
    // text-draw call sites to a thin position-independent stub, disables the
    // debug-overlay function with a single RET byte, and adds the
    // hkcz_draw_text export (a small wrapper around hkcz.dll's existing
    // internal detour) to hkcz.dll.
    internal static class StaticPatcher
    {
        const uint DllDetourRva = 0x635F;
        const uint DllInitFlagRva = 0x132B4;
        const uint SectionChars = 0xE0000060;

        sealed class Section
        {
            public string Name;
            public uint VSize, VA, RawSize, RawPtr;
            public int HdrOff;
        }

        sealed class Pe
        {
            public byte[] Buf;
            public int PeOff, Opt, NSec, HeaderEnd;
            public uint ImageBase, SectAlign, FileAlign;
            public Section[] Secs;

            public uint DirRva(int i) { return BitConverter.ToUInt32(Buf, Opt + 96 + i * 8); }
            public uint DirSize(int i) { return BitConverter.ToUInt32(Buf, Opt + 96 + i * 8 + 4); }

            public int RvaToOff(uint rva)
            {
                foreach (var s in Secs)
                {
                    uint span = Math.Max(s.VSize, s.RawSize);
                    if (rva >= s.VA && rva < s.VA + span) return (int)(s.RawPtr + (rva - s.VA));
                }
                return -1;
            }

            public string CStringAtRva(uint rva)
            {
                int o = RvaToOff(rva);
                if (o < 0) throw new InvalidDataException("RVA 0x" + rva.ToString("X") + " is not mapped");
                int e = o;
                while (e < Buf.Length && Buf[e] != 0) e++;
                return Encoding.ASCII.GetString(Buf, o, e - o);
            }

            public Section FindSection(string name)
            {
                foreach (var s in Secs) if (s.Name == name) return s;
                return null;
            }
        }

        static Pe Parse(byte[] buf)
        {
            if (buf.Length < 0x40 || buf[0] != (byte)'M' || buf[1] != (byte)'Z')
                throw new InvalidDataException("Not an MZ executable / 不是有效的 Windows 可执行文件");
            int pe = BitConverter.ToInt32(buf, 0x3C);
            if (pe < 0 || pe + 24 > buf.Length || buf[pe] != (byte)'P' || buf[pe + 1] != (byte)'E')
                throw new InvalidDataException("No PE signature / 缺少 PE 标志");
            int nsec = BitConverter.ToUInt16(buf, pe + 6);
            int optSize = BitConverter.ToUInt16(buf, pe + 20);
            int opt = pe + 24;
            if (opt + optSize + nsec * 40 > buf.Length)
                throw new InvalidDataException("Section table out of range / 节表越界");
            var p = new Pe {
                Buf = buf, PeOff = pe, Opt = opt, NSec = nsec,
                ImageBase = BitConverter.ToUInt32(buf, opt + 28),
                SectAlign = BitConverter.ToUInt32(buf, opt + 32),
                FileAlign = BitConverter.ToUInt32(buf, opt + 36),
                HeaderEnd = opt + optSize + nsec * 40,
                Secs = new Section[nsec]
            };
            for (int i = 0; i < nsec; i++)
            {
                int o = opt + optSize + i * 40;
                p.Secs[i] = new Section {
                    HdrOff = o,
                    Name = Encoding.ASCII.GetString(buf, o, 8).Split('\0')[0],
                    VSize = BitConverter.ToUInt32(buf, o + 8),
                    VA = BitConverter.ToUInt32(buf, o + 12),
                    RawSize = BitConverter.ToUInt32(buf, o + 16),
                    RawPtr = BitConverter.ToUInt32(buf, o + 20)
                };
            }
            return p;
        }

        static uint AlignUp(uint x, uint a) { return (x + a - 1) / a * a; }
        static int AlignUpInt(int x, int a) { return (x + a - 1) / a * a; }
        static void W32(byte[] b, int off, uint v) { Array.Copy(BitConverter.GetBytes(v), 0, b, off, 4); }
        static void WI32(byte[] b, int off, int v) { Array.Copy(BitConverter.GetBytes(v), 0, b, off, 4); }
        static uint U32(byte[] b, int off) { return BitConverter.ToUInt32(b, off); }
        static void WriteAscii(byte[] b, int off, string s)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(s);
            Array.Copy(bytes, 0, b, off, bytes.Length);
        }

        static void AddSectionHeader(byte[] outBuf, Pe pe, string name, uint vsize, uint va, uint rawSize, uint rawPtr)
        {
            int off = pe.HeaderEnd;
            if (pe.Secs.Length == 0 || off + 40 > pe.Secs[0].RawPtr)
                throw new InvalidDataException("No slack for an extra section header / 节表后无足够空隙");
            for (int i = 0; i < 16; i++)
            {
                uint rva = pe.DirRva(i);
                if (rva != 0 && rva < pe.Secs[0].VA && rva + pe.DirSize(i) > (uint)off)
                    throw new InvalidDataException("A data directory overlaps the header slack / 数据目录与节表空隙重叠");
            }
            WriteAscii(outBuf, off, name);
            W32(outBuf, off + 8, vsize);
            W32(outBuf, off + 12, va);
            W32(outBuf, off + 16, rawSize);
            W32(outBuf, off + 20, rawPtr);
            W32(outBuf, off + 36, SectionChars);
            Array.Copy(BitConverter.GetBytes((ushort)(pe.NSec + 1)), 0, outBuf, pe.PeOff + 6, 2);
            W32(outBuf, pe.Opt + 56, AlignUp(va + vsize, pe.SectAlign));
        }

        static uint LastSectionEnd(Pe pe)
        {
            uint end = 0;
            foreach (var s in pe.Secs) end = Math.Max(end, s.VA + s.VSize);
            return end;
        }

        public static byte[] PatchExeBytes(byte[] orig)
        {
            var layout = GameExeLayout.Detect(orig);
            if (layout == null)
                throw new InvalidDataException("Unsupported game executable layout / 不支持的游戏主程序布局");
            var pe = Parse(orig);
            if (BitConverter.ToUInt16(orig, pe.PeOff + 4) != 0x14C)
                throw new InvalidDataException("Unexpected machine type / 主程序架构异常");
            if (pe.ImageBase != 0x400000)
                throw new InvalidDataException("Unexpected image base / 主程序基址异常");
            var existing = pe.FindSection(".hkcz");
            bool repair = existing != null;
            if (repair && pe.DirRva(1) != existing.VA)
                throw new InvalidDataException("Existing .hkcz section is not the import directory / 已有 .hkcz 节不是导入目录");

            int dbgOff = pe.RvaToOff(layout.DebugFnRva);
            if (dbgOff < 0) throw new InvalidDataException("Debug function is not mapped / 调试函数未映射");
            if (!repair && orig[dbgOff] != 0x64)
                throw new InvalidDataException("Debug function signature mismatch / 调试函数特征不一致");
            foreach (uint site in layout.DrawTextCallSiteRvas)
            {
                int o = pe.RvaToOff(site);
                if (o < 0 || orig[o] != 0xE8)
                    throw new InvalidDataException("Text-draw call site signature mismatch / 文本绘制调用点特征不一致");
                uint target = unchecked(site + 5 + (uint)BitConverter.ToInt32(orig, o + 1));
                bool inHkcz = repair && target >= existing.VA && target < existing.VA + Math.Max(existing.VSize, 1);
                if (!inHkcz && target != layout.DrawTextRva)
                    throw new InvalidDataException("Text-draw call site signature mismatch / 文本绘制调用点特征不一致");
            }
            int lsCall = pe.RvaToOff(layout.LoadStringCallRva);
            int lsThunk = pe.RvaToOff(layout.LoadStringThunkRva);
            if (lsCall < 0 || orig[lsCall] != 0xFF || orig[lsCall + 1] != 0x15)
                throw new InvalidDataException("LoadStringA call site signature mismatch / LoadStringA 调用点特征不一致");
            if (lsThunk < 0 || orig[lsThunk] != 0xFF || orig[lsThunk + 1] != 0x25)
                throw new InvalidDataException("LoadStringA thunk signature mismatch / LoadStringA 跳板特征不一致");
            if (!repair && U32(orig, lsCall + 2) != layout.LoadStringIatVA)
                throw new InvalidDataException("LoadStringA IAT reference mismatch / LoadStringA IAT 引用不一致");
            if (!repair && U32(orig, lsThunk + 2) != layout.LoadStringIatVA)
                throw new InvalidDataException("LoadStringA IAT reference mismatch / LoadStringA IAT 引用不一致");

            // Carry over the original import descriptors except our own hkcz.dll entry.
            uint impRva = pe.DirRva(1), impSize = pe.DirSize(1);
            int impOff = pe.RvaToOff(impRva);
            if (impOff < 0) throw new InvalidDataException("Import directory is not mapped / 导入目录未映射");
            var descriptors = new List<byte[]>();
            for (int i = 0; i < 512; i++)
            {
                var d = new byte[20];
                Array.Copy(orig, impOff + i * 20, d, 0, 20);
                bool zero = true;
                foreach (byte b in d) if (b != 0) { zero = false; break; }
                if (zero) break;
                uint nameRva = U32(d, 12);
                if (string.Equals(pe.CStringAtRva(nameRva), "hkcz.dll", StringComparison.OrdinalIgnoreCase)) continue;
                descriptors.Add(d);
            }

            uint sectVA = repair ? existing.VA : AlignUp(LastSectionEnd(pe), pe.SectAlign);
            uint rawPtr = repair ? existing.RawPtr : AlignUp((uint)orig.Length, pe.FileAlign);
            uint rawSize = repair ? existing.RawSize : pe.FileAlign;
            int impDirSize = (descriptors.Count + 2) * 20;
            int iltOff = impDirSize;
            int iatOff = iltOff + 12;
            int dllNameOff = iatOff + 12;
            int name1Off = AlignUpInt(dllNameOff + 9, 4);
            int name2Off = name1Off + 2 + 15;
            int stubOff = AlignUpInt(name2Off + 2 + 17, 16);
            int used = stubOff + 13;
            if (used > rawSize) throw new InvalidDataException("New .hkcz section content exceeds one file-alignment block / .hkcz 节空间不足");

            byte[] content = new byte[rawSize];
            for (int i = 0; i < descriptors.Count; i++) Array.Copy(descriptors[i], 0, content, i * 20, 20);
            int nd = descriptors.Count * 20;
            W32(content, nd + 0, sectVA + (uint)iltOff);
            W32(content, nd + 12, sectVA + (uint)dllNameOff);
            W32(content, nd + 16, sectVA + (uint)iatOff);
            W32(content, iltOff + 0, sectVA + (uint)name1Off);
            W32(content, iltOff + 4, sectVA + (uint)name2Off);
            W32(content, iatOff + 0, sectVA + (uint)name1Off);
            W32(content, iatOff + 4, sectVA + (uint)name2Off);
            WriteAscii(content, dllNameOff, "hkcz.dll\0");
            content[name1Off] = 0; content[name1Off + 1] = 0;
            WriteAscii(content, name1Off + 2, "hkcz_draw_text\0");
            content[name2Off] = 0; content[name2Off + 1] = 0;
            WriteAscii(content, name2Off + 2, "hkcz_loadstringa\0");

            uint stubRVA = sectVA + (uint)stubOff;
            int iatDelta = unchecked((int)((sectVA + (uint)iatOff) - (stubRVA + 5)));
            int p = stubOff;
            content[p++] = 0xE8; p += 4;
            content[p++] = 0x58;
            content[p++] = 0x05; WI32(content, p, iatDelta); p += 4;
            content[p++] = 0xFF; content[p++] = 0x20;

            byte[] outBuf;
            if (repair)
            {
                outBuf = (byte[])orig.Clone();
                Array.Copy(content, 0, outBuf, (int)rawPtr, content.Length);
                W32(outBuf, existing.HdrOff + 8, (uint)used);
                W32(outBuf, pe.Opt + 56, AlignUp(existing.VA + (uint)used, pe.SectAlign));
            }
            else
            {
                outBuf = new byte[rawPtr + rawSize];
                Array.Copy(orig, outBuf, orig.Length);
                Array.Copy(content, 0, outBuf, (int)rawPtr, content.Length);
                AddSectionHeader(outBuf, pe, ".hkcz", (uint)used, sectVA, rawSize, rawPtr);
            }
            W32(outBuf, pe.Opt + 96 + 8, sectVA);
            W32(outBuf, pe.Opt + 96 + 12, (uint)impDirSize);
            foreach (uint site in layout.DrawTextCallSiteRvas)
            {
                int o = pe.RvaToOff(site);
                WI32(outBuf, o + 1, unchecked((int)(stubRVA - (site + 5))));
            }
            outBuf[dbgOff] = 0xC3;
            // Redirect the two LoadStringA references to hkcz.dll!hkcz_loadstringa.
            uint lsSlotVA = pe.ImageBase + sectVA + (uint)iatOff + 4;
            W32(outBuf, lsCall + 2, lsSlotVA);
            W32(outBuf, lsThunk + 2, lsSlotVA);
            return outBuf;
        }

        static void EmitSetRS(List<byte> b, uint setRenderState, uint state, uint val)
        {
            EmitB(b, 0xB9); EmitU(b, state);
            if (val == 0) EmitB(b, 0x33, 0xD2); else { EmitB(b, 0xBA); EmitU(b, val); }
            EmitB(b, 0xB8); EmitU(b, setRenderState);
            EmitB(b, 0xFF, 0xD0);
        }

        static byte[] BuildWrapper(uint codeRVA, uint wrapperFlagRva, GameExeLayout layout)
        {
            // ECX = text object, [esp+4] = font object.
            // On first entry only (own flag byte), raises hkcz's init flag; the detour
            // clears it after a successful init and the Release wrapper raises it again
            // when the device dies. Applies the subtitle render-state fix when returning
            // to the draw-last call site, then tail-jumps to the existing hkcz detour
            // (which resumes the original function).
            var b = new List<byte>();
            int callPos1 = b.Count;
            EmitB(b, 0xE8, 0x00, 0x00, 0x00, 0x00);                 // call next
            EmitB(b, 0x58);                                        // pop eax
            EmitB(b, 0x05); EmitU(b, (uint)(wrapperFlagRva - (codeRVA + (uint)callPos1 + 5)));
            EmitB(b, 0x80, 0x38, 0x00);                            // cmp byte [eax],0
            EmitB(b, 0x75, 0x11);                                  // jne skip (over set-flag block)
            EmitB(b, 0xC6, 0x00, 0x01);                            // mov byte [eax],1 (wrapper flag)
            int callPos2 = b.Count;
            EmitB(b, 0xE8, 0x00, 0x00, 0x00, 0x00);                 // call next
            EmitB(b, 0x58);                                        // pop eax
            EmitB(b, 0x05); EmitU(b, (uint)(DllInitFlagRva - (codeRVA + (uint)callPos2 + 5)));
            EmitB(b, 0xC6, 0x00, 0x01);                            // mov byte [eax],1 (hkcz init flag)
            EmitB(b, 0x81, 0x3C, 0x24); EmitU(b, layout.ImmediateTextRet); // cmp [esp], immediate-text ret
            EmitB(b, 0x74, 0x05);                                  // je fix (over the jmp below)
            EmitB(b, 0xE9); EmitU(b, 0xCCCCCCCC); int jmpPos = b.Count - 4; // jmp skip (rel32 patched below)
            EmitB(b, 0x9C, 0x60);                                  // pushfd; pushad
            EmitSetRS(b, layout.GameSetRenderState, 7, 0);
            EmitSetRS(b, layout.GameSetRenderState, 0x17, 8);
            EmitB(b, 0xB9); EmitU(b, 5);
            EmitB(b, 0xBA); EmitU(b, 6);
            EmitB(b, 0xB8); EmitU(b, layout.GameSetBlend);
            EmitB(b, 0xFF, 0xD0);
            EmitSetRS(b, layout.GameSetRenderState, 0x0F, 1);
            EmitSetRS(b, layout.GameSetRenderState, 0x1B, 1);
            int[,] tss = new int[,] { { 4, 2 }, { 5, 2 }, { 6, 0 }, { 0x10, 1 }, { 0x11, 1 } };
            for (int i = 0; i < 5; i++)
            {
                EmitB(b, 0x6A, (byte)tss[i, 1]);
                EmitB(b, 0xBA); EmitU(b, (uint)tss[i, 0]);
                EmitB(b, 0x33, 0xC9);
                EmitB(b, 0xB8); EmitU(b, layout.GameSetTss);
                EmitB(b, 0xFF, 0xD0);
            }
            EmitB(b, 0x61, 0x9D);                                  // popad; popfd
            int skipPos = b.Count;
            EI32(b, jmpPos, skipPos - (jmpPos + 4));
            // Tail-jump to the detour: it is a trampoline fragment that rebuilds
            // the original text-function frame and resumes at entry+5, so it must
            // be entered with the untouched caller stack (never via call).
            EmitB(b, 0xE9); EmitU(b, (uint)(DllDetourRva - (codeRVA + (uint)b.Count + 4)));
            return b.ToArray();
        }

        const uint VtableInstallRva = 0x61EF;
        const uint VtableRestoreRva = 0x622E;
        const uint AddRefRva = 0x652D;
        const uint ReleaseRva = 0x655C;
        const uint OrigAddRefPtrRva = 0x16B20;
        const uint OrigReleasePtrRva = 0x16B24;

        static uint FindImportSlotVA(Pe pe, byte[] buf, string dllName, string funcName)
        {
            int impOff = pe.RvaToOff(pe.DirRva(1));
            if (impOff < 0) throw new InvalidDataException("Import directory is not mapped / 导入目录未映射");
            for (int i = 0; i < 128; i++)
            {
                int d = impOff + i * 20;
                uint oft = U32(buf, d + 0), nameRva = U32(buf, d + 12), ft = U32(buf, d + 16);
                if (oft == 0 && nameRva == 0 && ft == 0) break;
                if (!string.Equals(pe.CStringAtRva(nameRva), dllName, StringComparison.OrdinalIgnoreCase)) continue;
                int thunkOff = pe.RvaToOff(oft != 0 ? oft : ft);
                if (thunkOff < 0) break;
                for (int j = 0; j < 4096; j++)
                {
                    uint v = U32(buf, thunkOff + j * 4);
                    if (v == 0) break;
                    if ((v & 0x80000000) != 0) continue;
                    if (pe.CStringAtRva(v + 2) == funcName)
                        return pe.ImageBase + ft + (uint)(j * 4);
                }
                break;
            }
            throw new InvalidDataException("Import not found: " + dllName + "!" + funcName + " / 未找到导入 " + dllName + "!" + funcName);
        }

        static void EmitB(List<byte> b, params byte[] bs) { b.AddRange(bs); }
        static void EmitU(List<byte> b, uint v) { b.AddRange(BitConverter.GetBytes(v)); }
        static void EI32(List<byte> b, int off, int v) { byte[] t = BitConverter.GetBytes(v); for (int i = 0; i < 4; i++) b[off + i] = t[i]; }

        // __stdcall void SafeWriteVTable(void* vtable, uint fn1, uint fn2)
        // Resolves kernel32!VirtualProtect via the hkcz IAT, unprotects the
        // device vtable page, writes both slots, then restores protection.
        static byte[] BuildSafeWriteStub(uint gmhIatVA, uint gpaIatVA, uint kernelStrVA, uint vpNameVA)
        {
            var b = new List<byte>();
            EmitB(b, 0x55, 0x8B, 0xEC, 0x83, 0xEC, 0x08);          // push ebp; mov ebp,esp; sub esp,8
            EmitB(b, 0x68); EmitU(b, kernelStrVA);                // push "kernel32.dll"
            EmitB(b, 0xFF, 0x15); EmitU(b, gmhIatVA);              // call [GetModuleHandleA]
            EmitB(b, 0x68); EmitU(b, vpNameVA);                    // push "VirtualProtect"
            EmitB(b, 0x50);                                        // push eax
            EmitB(b, 0xFF, 0x15); EmitU(b, gpaIatVA);              // call [GetProcAddress]
            EmitB(b, 0x89, 0x45, 0xF8);                            // mov [ebp-8],eax (VirtualProtect)
            EmitB(b, 0x8D, 0x45, 0xFC);                            // lea eax,[ebp-4]
            EmitB(b, 0x50);                                        // push eax
            EmitB(b, 0x6A, 0x40, 0x6A, 0x10);                      // push PAGE_EXECUTE_READWRITE; push 0x10
            EmitB(b, 0xFF, 0x75, 0x08);                            // push [ebp+8] (vtable)
            EmitB(b, 0xFF, 0x55, 0xF8);                            // call [ebp-8]
            EmitB(b, 0x85, 0xC0);                                  // test eax,eax
            EmitB(b, 0x74, 0x00); int jePos = b.Count - 1;         // je done
            EmitB(b, 0x8B, 0x45, 0x08);                            // mov eax,[ebp+8]
            EmitB(b, 0x8B, 0x4D, 0x0C);                            // mov ecx,[ebp+0xC]
            EmitB(b, 0x89, 0x48, 0x04);                            // mov [eax+4],ecx
            EmitB(b, 0x8B, 0x4D, 0x10);                            // mov ecx,[ebp+0x10]
            EmitB(b, 0x89, 0x48, 0x08);                            // mov [eax+8],ecx
            EmitB(b, 0x8D, 0x4D, 0xFC);                            // lea ecx,[ebp-4]
            EmitB(b, 0x51);                                        // push ecx
            EmitB(b, 0xFF, 0x75, 0xFC);                            // push [ebp-4] (old protection)
            EmitB(b, 0x6A, 0x10);                                  // push 0x10
            EmitB(b, 0xFF, 0x75, 0x08);                            // push [ebp+8]
            EmitB(b, 0xFF, 0x55, 0xF8);                            // call [ebp-8]
            int donePos = b.Count;
            b[jePos] = (byte)(donePos - (jePos + 1));
            EmitB(b, 0x8B, 0xE5, 0x5D, 0xC2, 0x0C, 0x00);          // mov esp,ebp; pop ebp; ret 12
            return b.ToArray();
        }

        // __stdcall int hkcz_loadstringa(HINSTANCE hInst, UINT uID, LPSTR buf, int cch)
        // Emulates the original launcher's LoadStringA IAT stub: loads the UTF-16
        // resource with LoadStringW and converts it to GBK (CP936). Falls back to the
        // real LoadStringA when the buffer is too small or the resource is absent.
        static byte[] BuildLoadStringStub(uint gmhIatVA, uint gpaIatVA,
            uint kernStrVA, uint user32StrVA, uint lsWStrVA, uint lsAStrVA, uint wctmbStrVA,
            uint cacheLswVA, uint cacheWctVA, uint cacheOrigVA)
        {
            var b = new List<byte>();
            EmitB(b, 0x55, 0x8B, 0xEC);                            // push ebp; mov ebp,esp
            EmitB(b, 0x53, 0x56, 0x57);                            // push ebx,esi,edi
            EmitB(b, 0x81, 0xEC); EmitU(b, 0x820);                 // sub esp,0x820 (wbuf 0x800 + locals)
            EmitB(b, 0xA1); EmitU(b, cacheLswVA);                  // mov eax,[cacheLoadStringW]
            EmitB(b, 0x85, 0xC0);                                  // test eax,eax
            EmitB(b, 0x0F, 0x85); int jnzResolved = b.Count; EmitU(b, 0); // jnz resolved
            EmitB(b, 0x68); EmitU(b, user32StrVA);
            EmitB(b, 0xFF, 0x15); EmitU(b, gmhIatVA);              // call [GetModuleHandleA]
            EmitB(b, 0x89, 0xC3);                                  // mov ebx,eax (hUser32)
            EmitB(b, 0x68); EmitU(b, lsWStrVA);
            EmitB(b, 0x53);                                        // push ebx
            EmitB(b, 0xFF, 0x15); EmitU(b, gpaIatVA);              // call [GetProcAddress]
            EmitB(b, 0xA3); EmitU(b, cacheLswVA);                  // mov [cacheLoadStringW],eax
            EmitB(b, 0x68); EmitU(b, lsAStrVA);
            EmitB(b, 0x53);
            EmitB(b, 0xFF, 0x15); EmitU(b, gpaIatVA);
            EmitB(b, 0xA3); EmitU(b, cacheOrigVA);                 // mov [cacheOrigLoadStringA],eax
            EmitB(b, 0x68); EmitU(b, kernStrVA);
            EmitB(b, 0xFF, 0x15); EmitU(b, gmhIatVA);              // call [GetModuleHandleA]
            EmitB(b, 0x68); EmitU(b, wctmbStrVA);
            EmitB(b, 0x50);                                        // push eax
            EmitB(b, 0xFF, 0x15); EmitU(b, gpaIatVA);
            EmitB(b, 0xA3); EmitU(b, cacheWctVA);                  // mov [cacheWideCharToMultiByte],eax
            int resolved = b.Count;
            EI32(b, jnzResolved, resolved - (jnzResolved + 4));
            EmitB(b, 0x8B, 0x45, 0x14);                            // mov eax,[ebp+0x14] (cch)
            EmitB(b, 0x85, 0xC0);                                  // test eax,eax
            EmitB(b, 0x0F, 0x8E); int jleFallback = b.Count; EmitU(b, 0); // jle fallback
            EmitB(b, 0x68); EmitU(b, 1024);                        // push 1024
            EmitB(b, 0x8D, 0x85); EmitU(b, 0xFFFFF800);            // lea eax,[ebp-0x800]
            EmitB(b, 0x50);
            EmitB(b, 0xFF, 0x75, 0x0C);                            // push [ebp+0xC] (uID)
            EmitB(b, 0xFF, 0x75, 0x08);                            // push [ebp+8] (hInst)
            EmitB(b, 0xFF, 0x15); EmitU(b, cacheLswVA);            // call LoadStringW
            EmitB(b, 0x85, 0xC0);
            EmitB(b, 0x0F, 0x84); int jzFallback = b.Count; EmitU(b, 0); // jz fallback
            EmitB(b, 0x89, 0xC6);                                  // mov esi,eax (n)
            EmitB(b, 0x6A, 0x00, 0x6A, 0x00);                      // push 0; push 0 (used/default char)
            EmitB(b, 0x8B, 0x4D, 0x14);                            // mov ecx,[ebp+0x14]
            EmitB(b, 0x49);                                        // dec ecx
            EmitB(b, 0x51);                                        // push ecx
            EmitB(b, 0xFF, 0x75, 0x10);                            // push [ebp+0x10] (lpBuffer)
            EmitB(b, 0x56);                                        // push esi
            EmitB(b, 0x8D, 0x85); EmitU(b, 0xFFFFF800);            // lea eax,[ebp-0x800]
            EmitB(b, 0x50);                                        // push eax
            EmitB(b, 0x6A, 0x00);                                  // push 0 (dwFlags)
            EmitB(b, 0x68); EmitU(b, 936);                         // push 936 (GBK)
            EmitB(b, 0xFF, 0x15); EmitU(b, cacheWctVA);            // call WideCharToMultiByte
            EmitB(b, 0x8B, 0x55, 0x10);                            // mov edx,[ebp+0x10]
            EmitB(b, 0xC6, 0x04, 0x02, 0x00);                      // mov byte [edx+eax],0
            EmitB(b, 0xE9); int jmpDone = b.Count; EmitU(b, 0);
            int fallback = b.Count;
            EmitB(b, 0xFF, 0x75, 0x14);                            // push cch
            EmitB(b, 0xFF, 0x75, 0x10);                            // push buf
            EmitB(b, 0xFF, 0x75, 0x0C);                            // push uID
            EmitB(b, 0xFF, 0x75, 0x08);                            // push hInst
            EmitB(b, 0xFF, 0x15); EmitU(b, cacheOrigVA);           // call orig LoadStringA
            int done = b.Count;
            EI32(b, jleFallback, fallback - (jleFallback + 4));
            EI32(b, jzFallback, fallback - (jzFallback + 4));
            EI32(b, jmpDone, done - (jmpDone + 4));
            EmitB(b, 0x81, 0xC4); EmitU(b, 0x820);                 // add esp,0x820
            EmitB(b, 0x5F, 0x5E, 0x5B);                            // pop edi; pop esi; pop ebx
            EmitB(b, 0x5D, 0xC2, 0x10, 0x00);                      // pop ebp; ret 0x10
            return b.ToArray();
        }

        static void ApplyVtablePatches(byte[] target, Pe pe, uint stubVA)
        {
            uint baseVA = pe.ImageBase;
            int o1 = pe.RvaToOff(VtableInstallRva);
            if (o1 < 0 || target[o1 + 20] == 0)
                throw new InvalidDataException("Vtable install site is not mapped / vtable 安装点未映射");
            bool already1 = target[o1] == 0x68 && target[o1 + 5] == 0x68;
            if (!already1 && !(target[o1] == 0x8B && target[o1 + 1] == 0x45 && target[o1 + 2] == 0xFC))
                throw new InvalidDataException("Vtable install site signature mismatch / vtable 安装点特征不一致");
            {
                int p = o1;
                target[p++] = 0x68; W32(target, p, baseVA + ReleaseRva); p += 4;
                target[p++] = 0x68; W32(target, p, baseVA + AddRefRva); p += 4;
                target[p++] = 0xFF; target[p++] = 0x75; target[p++] = 0xFC;
                target[p++] = 0xB8; W32(target, p, stubVA); p += 4;
                target[p++] = 0xFF; target[p++] = 0xD0;
                if (p - o1 != 20) throw new InvalidDataException("Vtable install patch length mismatch / 安装补丁长度异常");
            }
            int o2 = pe.RvaToOff(VtableRestoreRva);
            if (o2 < 0)
                throw new InvalidDataException("Vtable restore site is not mapped / vtable 还原点未映射");
            bool already2 = target[o2] == 0xFF && target[o2 + 1] == 0x35;
            if (!already2 && !(target[o2] == 0x8B && target[o2 + 1] == 0x55 && target[o2 + 2] == 0xFC))
                throw new InvalidDataException("Vtable restore site signature mismatch / vtable 还原点特征不一致");
            {
                int p = o2;
                target[p++] = 0xFF; target[p++] = 0x35; W32(target, p, baseVA + OrigReleasePtrRva); p += 4;
                target[p++] = 0xFF; target[p++] = 0x35; W32(target, p, baseVA + OrigAddRefPtrRva); p += 4;
                target[p++] = 0xFF; target[p++] = 0x75; target[p++] = 0xFC;
                target[p++] = 0xB8; W32(target, p, stubVA); p += 4;
                target[p++] = 0xFF; target[p++] = 0xD0; target[p++] = 0x90;
                if (p - o2 != 23) throw new InvalidDataException("Vtable restore patch length mismatch / 还原补丁长度异常");
            }
        }

        // The bundled renderer itself also refers to the EXE, independently of
        // the generated export wrapper. Check both instruction sequences before
        // interpreting their operands. The DLL replays DrawText's first 5 bytes.
        static bool GetRendererOperands(Pe pe, out int engine, out int resume)
        {
            int load = pe.RvaToOff(0x627A);
            int tail = pe.RvaToOff(0x6429);
            engine = load + 2;
            resume = tail + 6;
            byte[] b = pe.Buf;
            return load >= 0 && load <= b.Length - 15 &&
                b[load] == 0x8B && b[load + 1] == 0x15 &&
                b[load + 12] == 0x8B && b[load + 13] == 0x48 && b[load + 14] == 0x30 &&
                tail >= 0 && tail <= b.Length - 11 &&
                b[tail] == 0x83 && b[tail + 1] == 0xEC && b[tail + 2] == 0x0C &&
                b[tail + 3] == 0x53 && b[tail + 4] == 0x55 && b[tail + 5] == 0x68 &&
                b[tail + 10] == 0xC3;
        }

        static bool RendererMatches(byte[] buf, int engine, int resume, GameExeLayout layout)
        {
            return layout != null && U32(buf, engine) == layout.EnginePtrAddr &&
                U32(buf, resume) == layout.DrawTextResumeVA;
        }

        public static byte[] PatchDllBytes(byte[] orig, GameExeLayout layout)
        {
            if (layout == null) throw new ArgumentNullException("layout");
            var pe = Parse(orig);
            int engine, resume;
            // The bundled DLL contains its own original operands. These are
            // input signatures only. The renderer always targets official 1.5.
            const uint bundledEngine = 0x011220C4;
            const uint bundledResume = 0x006757B5;
            if (!GetRendererOperands(pe, out engine, out resume) ||
                ((U32(orig, engine) != bundledEngine || U32(orig, resume) != bundledResume) &&
                 !RendererMatches(orig, engine, resume, layout)))
                throw new InvalidDataException("Unexpected hkcz.dll renderer / 汉化绘制组件与内置版本不一致");
            var existing = pe.FindSection(".hkcz");
            bool repair = existing != null;
            if (repair && pe.DirRva(0) != existing.VA)
                throw new InvalidDataException("Existing .hkcz section is not the export directory / 已有 .hkcz 节不是导出目录");
            uint expRva = pe.DirRva(0);
            int eo = pe.RvaToOff(expRva);
            if (eo < 0) throw new InvalidDataException("Export directory is not mapped / 导出目录未映射");
            uint dllNameRVA = U32(orig, eo + 12);
            uint ordBase = U32(orig, eo + 16);
            uint nNames = U32(orig, eo + 24);
            int funcsOff = pe.RvaToOff(U32(orig, eo + 28));
            int namesOff = pe.RvaToOff(U32(orig, eo + 32));
            int ordsOff = pe.RvaToOff(U32(orig, eo + 36));
            if (funcsOff < 0 || namesOff < 0 || ordsOff < 0)
                throw new InvalidDataException("Export tables are not mapped / 导出表未映射");
            uint funcFree = 0, funcInit = 0, nameFree = 0, nameInit = 0;
            for (int i = 0; i < nNames; i++)
            {
                uint nmRva = U32(orig, namesOff + i * 4);
                string nm = pe.CStringAtRva(nmRva);
                int ord = BitConverter.ToUInt16(orig, ordsOff + i * 2);
                uint fr = U32(orig, funcsOff + ord * 4);
                if (nm == "gplugin_free") { funcFree = fr; nameFree = nmRva; }
                else if (nm == "gplugin_init") { funcInit = fr; nameInit = nmRva; }
            }
            if (funcFree == 0 || funcInit == 0 || nameFree == 0 || nameInit == 0)
                throw new InvalidDataException("Unexpected hkcz.dll exports / hkcz.dll 导出名异常");

            uint sectVA = repair ? existing.VA : AlignUp(LastSectionEnd(pe), pe.SectAlign);
            uint rawPtr = repair ? existing.RawPtr : AlignUp((uint)orig.Length, pe.FileAlign);
            uint rawSize = repair ? existing.RawSize : pe.FileAlign;
            uint baseVA = pe.ImageBase;

            uint gmhVA = FindImportSlotVA(pe, orig, "kernel32.dll", "GetModuleHandleA");
            uint gpaVA = FindImportSlotVA(pe, orig, "kernel32.dll", "GetProcAddress");

            const int funcsOffNew = 40;   // 4 dwords
            const int namesOffNew = 56;   // 4 dwords
            const int ordsOffNew = 72;    // 4 words
            int name1Off = 80;            // "hkcz_draw_text\0" (15)
            int name2Off = AlignUpInt(name1Off + 15, 4);
            int wrapperOff = AlignUpInt(name2Off + 17, 16);
            int wrapperLen = BuildWrapper(0, 0, layout).Length;
            int stubOff = AlignUpInt(wrapperOff + wrapperLen, 16);
            int stubLen = BuildSafeWriteStub(gmhVA, gpaVA, 0x11111111, 0x22222222).Length;
            int kernOff = AlignUpInt(stubOff + stubLen, 4);
            int vpOff = AlignUpInt(kernOff + 13, 4);
            int flagOff = AlignUpInt(vpOff + 15, 4);
            int lsOff = AlignUpInt(flagOff + 4, 16);
            int lsLen = BuildLoadStringStub(gmhVA, gpaVA, 0x11111111, 0x22222222, 0x33333333, 0x44444444,
                0x55555555, 0x66666666, 0x77777777, 0x88888888).Length;
            int sUser32Off = lsOff + lsLen;
            int sLoadStringWOff = sUser32Off + 11;
            int sLoadStringAOff = sLoadStringWOff + 12;
            int sWctmbOff = sLoadStringAOff + 12;
            int cacheOff = AlignUpInt(sWctmbOff + 20, 4);
            int used = cacheOff + 12;
            if (used > rawSize)
                throw new InvalidDataException("New .hkcz section content exceeds one file-alignment block / .hkcz 节空间不足");

            byte[] content = new byte[rawSize];
            W32(content, 12, dllNameRVA);
            W32(content, 16, ordBase);
            W32(content, 20, 4);
            W32(content, 24, 4);
            W32(content, 28, sectVA + (uint)funcsOffNew);
            W32(content, 32, sectVA + (uint)namesOffNew);
            W32(content, 36, sectVA + (uint)ordsOffNew);
            W32(content, funcsOffNew + 0, funcFree);
            W32(content, funcsOffNew + 4, funcInit);
            W32(content, funcsOffNew + 8, sectVA + (uint)wrapperOff);
            W32(content, funcsOffNew + 12, sectVA + (uint)lsOff);
            W32(content, namesOffNew + 0, nameFree);
            W32(content, namesOffNew + 4, nameInit);
            W32(content, namesOffNew + 8, sectVA + (uint)name1Off);
            W32(content, namesOffNew + 12, sectVA + (uint)name2Off);
            for (int i = 0; i < 4; i++)
                Array.Copy(BitConverter.GetBytes((ushort)i), 0, content, ordsOffNew + i * 2, 2);
            WriteAscii(content, name1Off, "hkcz_draw_text\0");
            WriteAscii(content, name2Off, "hkcz_loadstringa\0");

            byte[] wrapper = BuildWrapper(sectVA + (uint)wrapperOff, sectVA + (uint)flagOff, layout);
            Array.Copy(wrapper, 0, content, wrapperOff, wrapper.Length);
            byte[] safeStub = BuildSafeWriteStub(gmhVA, gpaVA,
                baseVA + sectVA + (uint)kernOff, baseVA + sectVA + (uint)vpOff);
            Array.Copy(safeStub, 0, content, stubOff, safeStub.Length);
            WriteAscii(content, kernOff, "kernel32.dll\0");
            WriteAscii(content, vpOff, "VirtualProtect\0");
            byte[] lsStub = BuildLoadStringStub(gmhVA, gpaVA,
                baseVA + sectVA + (uint)kernOff,
                baseVA + sectVA + (uint)sUser32Off,
                baseVA + sectVA + (uint)sLoadStringWOff,
                baseVA + sectVA + (uint)sLoadStringAOff,
                baseVA + sectVA + (uint)sWctmbOff,
                baseVA + sectVA + (uint)cacheOff,
                baseVA + sectVA + (uint)cacheOff + 4,
                baseVA + sectVA + (uint)cacheOff + 8);
            Array.Copy(lsStub, 0, content, lsOff, lsStub.Length);
            WriteAscii(content, sUser32Off, "user32.dll\0");
            WriteAscii(content, sLoadStringWOff, "LoadStringW\0");
            WriteAscii(content, sLoadStringAOff, "LoadStringA\0");
            WriteAscii(content, sWctmbOff, "WideCharToMultiByte\0");

            byte[] outBuf;
            if (repair)
            {
                outBuf = (byte[])orig.Clone();
                Array.Copy(content, 0, outBuf, (int)rawPtr, content.Length);
                W32(outBuf, existing.HdrOff + 8, (uint)used);
                W32(outBuf, pe.Opt + 56, AlignUp(existing.VA + (uint)used, pe.SectAlign));
            }
            else
            {
                outBuf = new byte[rawPtr + rawSize];
                Array.Copy(orig, outBuf, orig.Length);
                Array.Copy(content, 0, outBuf, (int)rawPtr, content.Length);
                AddSectionHeader(outBuf, pe, ".hkcz", (uint)used, sectVA, rawSize, rawPtr);
            }
            W32(outBuf, pe.Opt + 96 + 0, sectVA);
            W32(outBuf, pe.Opt + 96 + 4, 40);
            ApplyVtablePatches(outBuf, pe, baseVA + sectVA + (uint)stubOff);
            W32(outBuf, engine, layout.EnginePtrAddr);
            W32(outBuf, resume, layout.DrawTextResumeVA);
            return outBuf;
        }

        public static bool IsPatchedExeBytes(byte[] buf)
        {
            try
            {
                var layout = GameExeLayout.Detect(buf);
                if (layout == null) return false;
                var pe = Parse(buf);
                var hk = pe.FindSection(".hkcz");
                if (hk == null || pe.DirRva(1) != hk.VA) return false;
                int impOff = pe.RvaToOff(hk.VA);
                if (impOff < 0) return false;
                bool found = false;
                for (int i = 0; i < 64; i++)
                {
                    int d = impOff + i * 20;
                    if (d + 20 > buf.Length) break;
                    uint nameRva = U32(buf, d + 12);
                    if (nameRva == 0) break;
                    if (string.Equals(pe.CStringAtRva(nameRva), "hkcz.dll", StringComparison.OrdinalIgnoreCase)) found = true;
                }
                if (!found) return false;
                foreach (uint site in layout.DrawTextCallSiteRvas)
                {
                    int o = pe.RvaToOff(site);
                    if (o < 0 || buf[o] != 0xE8) return false;
                    uint target = unchecked(site + 5 + (uint)BitConverter.ToInt32(buf, o + 1));
                    if (target < hk.VA || target >= hk.VA + Math.Max(hk.VSize, 1)) return false;
                }
                int dbg = pe.RvaToOff(layout.DebugFnRva);
                return dbg >= 0 && buf[dbg] == 0xC3;
            }
            catch { return false; }
        }

        public static bool IsPatchedDllBytes(byte[] buf, GameExeLayout layout)
        {
            try
            {
                var pe = Parse(buf);
                var hk = pe.FindSection(".hkcz");
                int engine, resume;
                if (hk == null || pe.DirRva(0) != hk.VA || !GetRendererOperands(pe, out engine, out resume) ||
                    !RendererMatches(buf, engine, resume, layout)) return false;
                int eo = pe.RvaToOff(hk.VA);
                if (eo < 0) return false;
                uint nNames = U32(buf, eo + 24);
                int namesOff = pe.RvaToOff(U32(buf, eo + 32));
                if (namesOff < 0) return false;
                for (int i = 0; i < nNames; i++)
                {
                    if (pe.CStringAtRva(U32(buf, namesOff + i * 4)) == "hkcz_draw_text") return true;
                }
                return false;
            }
            catch { return false; }
        }

        public static bool IsPatchedDllFile(string path, GameExeLayout layout)
        {
            try { return IsPatchedDllBytes(File.ReadAllBytes(path), layout); }
            catch { return false; }
        }
    }
}
