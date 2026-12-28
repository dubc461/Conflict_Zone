using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ConflictZoneLaunchCN
{
    // Static runtime patch section (.czrt) for CONFLICT ZONE.exe.
    // All game modifications needed by the launcher are written into the executable at
    // install time. At launch the launcher only calls CreateProcessW with a /CZCFG=...
    // argument; the patched executable parses that command line once and the static
    // dispatchers in this section enable or bypass each optional hook accordingly.
    internal static partial class StaticRuntimePatcher
    {
        const int CFG_OFF = 0x00;
        const int MISSION_OFF = 0x40;
        const int STR_CMD_OFF = 0x50;
        const int STR_K32_OFF = 0x60;
        const int STR_FLAG_OFF = 0x70;
        const int STR_FMT_OFF = 0x80;
        const int MARKER_OFF = 0xF0;
        const int CODE_OFF = 0x100;

        const int CFG_READY = 0;
        const int CFG_WIDTH = 4;
        const int CFG_HEIGHT = 8;
        const int CFG_BPP = 12;
        const int CFG_HORPLUS = 16;
        const int CFG_POLISH = 20;
        const int CFG_UNLOCK = 24;
        const int CFG_MISSION_ACTIVE = 28;
        const int CFG_MISSION_ID = 32;
        const int CFG_CAMP_ICP = 36;
        const int CFG_DIFFICULTY = 40;
        const int CFG_CAMPAIGN = 44;

        const uint GameBase = 0x00400000;

        static readonly byte[] Marker = Encoding.ASCII.GetBytes("CZRUNTIME_V1\0");
        static readonly byte[] StrCmd = Encoding.ASCII.GetBytes("GetCommandLineA\0");
        static readonly byte[] StrK32 = Encoding.ASCII.GetBytes("kernel32.dll\0");
        static readonly byte[] StrFlag = Encoding.ASCII.GetBytes("/CZCFG=\0");
        static readonly byte[] StrFmt = Encoding.ASCII.GetBytes("%d,%d,%d,%d,%d,%d,%d,%d,%d,%d,%d\0");

        sealed class Asm
        {
            public readonly List<byte> C = new List<byte>();
            public readonly Dictionary<string, int> Labels = new Dictionary<string, int>();
            readonly List<KeyValuePair<int, string>> relFix = new List<KeyValuePair<int, string>>();
            public readonly uint BaseVA;

            public Asm(uint baseVA) { BaseVA = baseVA; }
            public void B(params byte[] b) { C.AddRange(b); }
            public void U(uint v) { C.AddRange(BitConverter.GetBytes(v)); }
            public void I(int v) { C.AddRange(BitConverter.GetBytes(v)); }
            public void Mark(string n) { Labels[n] = C.Count; }
            public void Jmp(string n) { B(0xE9); relFix.Add(new KeyValuePair<int, string>(C.Count, n)); I(0); }
            public void Jcc(byte op2, string n) { B(0x0F, op2); relFix.Add(new KeyValuePair<int, string>(C.Count, n)); I(0); }
            public void CallLabel(string n) { B(0xE8); relFix.Add(new KeyValuePair<int, string>(C.Count, n)); I(0); }

            int RelToVA(uint va, int nextOffset) { return unchecked((int)(va - (uint)(BaseVA + nextOffset))); }
            public void JmpVA(uint va) { int next = C.Count + 5; B(0xE9); I(RelToVA(va, next)); }
            public void JccVA(byte op2, uint va) { int next = C.Count + 6; B(0x0F, op2); I(RelToVA(va, next)); }
            public void CallVA(uint va) { int next = C.Count + 5; B(0xE8); I(RelToVA(va, next)); }
            public void CallIat(uint iat) { B(0xFF, 0x15); U(iat); }
            public void PushImm(uint v) { B(0x68); U(v); }
            public void PushReg(byte reg) { B((byte)(0x50 + reg)); }
            public void PushMem(uint addr) { B(0xFF, 0x35); U(addr); }
            public void MovEaxAbs(uint addr) { B(0xA1); U(addr); }
            public void MovEaxImm(uint v) { B(0xB8); U(v); }
            public void MovDwordAbsImm(uint addr, uint v) { B(0xC7, 0x05); U(addr); U(v); }
            public void MovByteAbsImm(uint addr, byte v) { B(0xC6, 0x05); U(addr); B(v); }
            public void CmpDwordAbsImm8(uint addr, byte v) { B(0x83, 0x3D); U(addr); B(v); }
            public void CmpByteAbsImm(uint addr, byte v) { B(0x80, 0x3D); U(addr); B(v); }
            public void CmpEaxImm8(byte v) { B(0x83, 0xF8); B(v); }
            public void AddEspImm8(byte v) { B(0x83, 0xC4); B(v); }

            public void Resolve()
            {
                foreach (var f in relFix)
                {
                    int target = Labels[f.Value];
                    byte[] bs = BitConverter.GetBytes(target - (f.Key + 4));
                    for (int i = 0; i < 4; i++) C[f.Key + i] = bs[i];
                }
            }
        }

        sealed class Built
        {
            public byte[] Data;
            public Dictionary<string, uint> Labels;
        }

        static uint AlignUp(uint x, uint a) { return (x + a - 1) / a * a; }
        static uint CfgAbs(uint sectVA, int field) { return sectVA + (uint)(CFG_OFF + field); }
        static uint MissionAbs(uint sectVA) { return sectVA + (uint)MISSION_OFF; }
        static int FileOff(uint va) { return unchecked((int)(va - GameBase)); }

        sealed class PeInfo
        {
            public int PeOff, OptOff, NSec, SectAlign, FileAlign;
            public uint ImageBase;
            public Section[] Secs;
        }

        sealed class Section
        {
            public string Name;
            public uint VSize, VA, RawSize, RawPtr;
            public int HdrOff;
        }

        static PeInfo ParsePe(byte[] b)
        {
            if (b.Length < 0x40 || b[0] != (byte)'M' || b[1] != (byte)'Z')
                throw new InvalidDataException("Not an MZ executable / 不是有效的 Windows 可执行文件");
            int pe = BitConverter.ToInt32(b, 0x3C);
            if (pe < 0 || pe + 24 > b.Length || b[pe] != (byte)'P' || b[pe + 1] != (byte)'E')
                throw new InvalidDataException("No PE signature / 缺少 PE 标志");
            int nsec = BitConverter.ToUInt16(b, pe + 6);
            int optSize = BitConverter.ToUInt16(b, pe + 20);
            int opt = pe + 24;
            if (nsec < 1 || nsec > 16 || opt + optSize + nsec * 40 > b.Length)
                throw new InvalidDataException("Section table out of range / 节表越界");
            var p = new PeInfo
            {
                PeOff = pe, OptOff = opt, NSec = nsec,
                ImageBase = BitConverter.ToUInt32(b, opt + 28),
                SectAlign = (int)BitConverter.ToUInt32(b, opt + 32),
                FileAlign = (int)BitConverter.ToUInt32(b, opt + 36),
                Secs = new Section[nsec]
            };
            for (int i = 0; i < nsec; i++)
            {
                int o = opt + optSize + i * 40;
                p.Secs[i] = new Section
                {
                    HdrOff = o,
                    Name = Encoding.ASCII.GetString(b, o, 8).Split('\0')[0],
                    VSize = BitConverter.ToUInt32(b, o + 8),
                    VA = BitConverter.ToUInt32(b, o + 12),
                    RawSize = BitConverter.ToUInt32(b, o + 16),
                    RawPtr = BitConverter.ToUInt32(b, o + 20)
                };
            }
            return p;
        }

        static Section FindSection(byte[] exe, string name)
        {
            var pe = ParsePe(exe);
            foreach (var s in pe.Secs) if (s.Name == name) return s;
            return null;
        }

        internal static bool HasSection(byte[] exe, string name)
        {
            try { return FindSection(exe, name) != null; }
            catch { return false; }
        }

        static uint NextSectionVA(PeInfo pe)
        {
            uint end = 0;
            foreach (var s in pe.Secs)
            {
                uint e = s.VA + Math.Max(s.VSize, 1u);
                if (e > end) end = e;
            }
            return AlignUp(end, (uint)pe.SectAlign);
        }

        static Built BuildContent(uint sectVA, GameExeLayout L)
        {
            uint cfg = sectVA + (uint)CFG_OFF;
            uint mission = sectVA + (uint)MISSION_OFF;
            uint strCmd = sectVA + (uint)STR_CMD_OFF;
            uint strK32 = sectVA + (uint)STR_K32_OFF;
            uint strFlag = sectVA + (uint)STR_FLAG_OFF;
            uint strFmt = sectVA + (uint)STR_FMT_OFF;
            uint codeVA = sectVA + (uint)CODE_OFF;
            var a = new Asm(codeVA);

            // ensure_config: parse /CZCFG=W,H,BPP,HOR,PLISH,UNLOCK,MACT,MID,CICP,DIFF,CAMP once.
            // Preserves every register and EFLAGS.
            a.Mark("ensure_config");
            a.B(0x9C);                               // pushfd (preserve flags on both paths)
            a.CmpDwordAbsImm8(cfg + CFG_READY, 0);
            a.Jcc(0x85, "ec_ret");
            a.B(0x60);                               // pushad
            a.PushImm(strK32);
            a.CallIat(L.IatGetModuleHandleA);
            a.B(0x85, 0xC0); a.Jcc(0x84, "ec_finish");
            a.PushImm(strCmd);
            a.PushReg(0);
            a.CallIat(L.IatGetProcAddress);
            a.B(0x85, 0xC0); a.Jcc(0x84, "ec_finish");
            a.B(0xFF, 0xD0);                         // call GetCommandLineA()
            a.B(0x85, 0xC0); a.Jcc(0x84, "ec_finish");
            a.PushImm(strFlag);
            a.PushReg(0);
            a.CallIat(L.IatStrStr);
            a.AddEspImm8(8);
            a.B(0x85, 0xC0); a.Jcc(0x84, "ec_finish");
            a.B(0x83, 0xC0, 0x07);                   // add eax, 7
            a.PushImm(cfg + CFG_CAMPAIGN);
            a.PushImm(cfg + CFG_DIFFICULTY);
            a.PushImm(cfg + CFG_CAMP_ICP);
            a.PushImm(cfg + CFG_MISSION_ID);
            a.PushImm(cfg + CFG_MISSION_ACTIVE);
            a.PushImm(cfg + CFG_UNLOCK);
            a.PushImm(cfg + CFG_POLISH);
            a.PushImm(cfg + CFG_HORPLUS);
            a.PushImm(cfg + CFG_BPP);
            a.PushImm(cfg + CFG_HEIGHT);
            a.PushImm(cfg + CFG_WIDTH);
            a.PushImm(strFmt);
            a.PushReg(0);
            a.CallIat(L.IatSscanf);
            a.AddEspImm8(0x34);                      // 13 dwords
            a.CmpDwordAbsImm8(cfg + CFG_MISSION_ACTIVE, 0);
            a.Jcc(0x84, "ec_ready");
            a.MovByteAbsImm(mission + 0, 1);
            a.MovEaxAbs(cfg + CFG_CAMPAIGN);
            a.B(0x85, 0xC0);                         // test eax,eax
            a.B(0x0F, 0x95, 0xC0);                   // setne al
            a.B(0xA2); a.U(mission + 1);             // mov [mission+1], al
            a.MovEaxAbs(cfg + CFG_MISSION_ID); a.B(0xA3); a.U(mission + 4);
            a.MovEaxAbs(cfg + CFG_CAMP_ICP); a.B(0xA3); a.U(mission + 8);
            a.MovEaxAbs(cfg + CFG_DIFFICULTY); a.B(0xA3); a.U(mission + 12);
            a.Mark("ec_ready");
            a.Mark("ec_finish");
            a.MovDwordAbsImm(cfg + CFG_READY, 1);
            a.B(0x61);                               // popad
            a.Mark("ec_ret");
            a.B(0x9D, 0xC3);                         // popfd; ret

            // res_stub: replaces call 0x4010FF at 0x431D84
            a.Mark("res_stub");
            a.CallLabel("ensure_config");
            a.CmpDwordAbsImm8(cfg + CFG_WIDTH, 0); a.Jcc(0x8E, "res_orig");
            a.CmpDwordAbsImm8(cfg + CFG_HEIGHT, 0); a.Jcc(0x8E, "res_orig");
            a.B(0x55, 0x8B, 0xEC, 0x83, 0xEC, 0x04); // push ebp; mov ebp,esp; sub esp,4
            a.B(0x53, 0x56, 0x57);                   // push ebx; esi; edi
            a.B(0x8B, 0xF1);                         // mov esi,ecx
            a.CallVA(L.StartupLoadRegOrig);
            a.B(0xC7, 0x45, 0xFC, 0, 0, 0, 0);       // mov dword [ebp-4],0
            a.B(0x8D, 0x4D, 0xFC);                   // lea ecx,[ebp-4]
            a.B(0x33, 0xD2);                         // xor edx,edx
            a.CallVA(L.SelectDefaultDev);
            a.B(0x85, 0xC0); a.Jcc(0x8C, "res_done");
            a.B(0x8B, 0x5D, 0xFC, 0x85, 0xDB);       // mov ebx,[ebp-4]; test ebx,ebx
            a.Jcc(0x84, "res_done");
            a.MovEaxAbs(cfg + CFG_BPP);
            a.CmpEaxImm8(0x10); a.Jcc(0x84, "res_bpp_ok");
            a.CmpEaxImm8(0x20); a.Jcc(0x84, "res_bpp_ok");
            a.MovEaxImm(32);
            a.Mark("res_bpp_ok");
            a.PushReg(0);
            a.PushMem(cfg + CFG_HEIGHT);
            a.PushMem(cfg + CFG_WIDTH);
            a.B(0x8D, 0x93, 0x9C, 0x04, 0x00, 0x00); // lea edx,[ebx+0x49C]
            a.B(0x8D, 0x8B, 0xAC, 0x04, 0x00, 0x00); // lea ecx,[ebx+0x4AC]
            a.CallVA(L.MatchDisplayMode);
            a.B(0x85, 0xC0); a.Jcc(0x8D, "res_success");
            a.MovEaxAbs(cfg + CFG_BPP);
            a.CmpEaxImm8(0x10); a.Jcc(0x84, "res_done");
            a.B(0x6A, 0x10);
            a.PushMem(cfg + CFG_HEIGHT);
            a.PushMem(cfg + CFG_WIDTH);
            a.B(0x8D, 0x93, 0x9C, 0x04, 0x00, 0x00);
            a.B(0x8D, 0x8B, 0xAC, 0x04, 0x00, 0x00);
            a.CallVA(L.MatchDisplayMode);
            a.B(0x85, 0xC0); a.Jcc(0x8C, "res_done");
            a.Mark("res_success");
            a.B(0x85, 0xF6); a.Jcc(0x84, "res_done");
            a.B(0xC6, 0x86, 0xDC, 0x00, 0x00, 0x00, 0x00);
            a.Mark("res_done");
            a.B(0x5F, 0x5E, 0x5B, 0x8B, 0xE5, 0x5D, 0xC3);
            a.Mark("res_orig");
            a.JmpVA(L.StartupLoadRegOrig);

            // Hor+ dispatchers and stubs
            a.Mark("proj_dispatch");
            a.CallLabel("ensure_config");
            a.CmpDwordAbsImm8(cfg + CFG_HORPLUS, 0); a.Jcc(0x84, "proj_orig");
            a.Jmp("proj_stub");
            a.Mark("proj_orig");
            a.B(0x55, 0x8B, 0xEC, 0x83, 0xE4, 0xF8);
            a.JmpVA(L.SetProjectionResume);
            a.Mark("proj_stub");
            a.B(RuntimeStubs.BuildProjHorPlusStub(L.EnginePtrAddr, L.SetProjectionResume));

            a.Mark("pick_dispatch");
            a.CallLabel("ensure_config");
            a.CmpDwordAbsImm8(cfg + CFG_HORPLUS, 0); a.Jcc(0x84, "pick_orig");
            a.Jmp("pick_stub");
            a.Mark("pick_orig");
            a.B(0xD8, 0x0D); a.U(L.TerrainPickConstAddr); // fmul dword [layout terrain constant]
            a.B(0xC3);
            a.Mark("pick_stub");
            a.B(RuntimeStubs.BuildTerrainPickHorPlusStub(L.EnginePtrAddr));

            a.Mark("cull_dispatch");
            a.CallLabel("ensure_config");
            a.CmpDwordAbsImm8(cfg + CFG_HORPLUS, 0); a.Jcc(0x84, "cull_orig");
            a.B(0xC7, 0x04, 0x24); a.U(L.FrustumCullResume); // mov dword [esp], resume
            a.Jmp("cull_stub");
            a.Mark("cull_orig");
            a.CallVA(L.IsLetterboxFunc);
            a.B(0xC3);
            a.Mark("cull_stub");
            a.B(RuntimeStubs.BuildFrustumCullHorPlusStub(L.IsLetterboxFunc, L.EnginePtrAddr));

            // Polish dispatchers and stubs
            a.Mark("cursor_dispatch");
            a.CallLabel("ensure_config");
            a.CmpDwordAbsImm8(cfg + CFG_POLISH, 0); a.Jcc(0x84, "cursor_orig");
            a.Jmp("cursor_stub");
            a.Mark("cursor_orig");
            a.JmpVA(L.Scale640x480Func);
            a.Mark("cursor_stub");
            a.B(RuntimeStubs.BuildCursorAspectStub(L.Scale640x480Func));

            a.Mark("video_dispatch");
            a.CallLabel("ensure_config");
            a.CmpDwordAbsImm8(cfg + CFG_POLISH, 0); a.Jcc(0x84, "video_orig");
            a.Jmp("video_stub");
            a.Mark("video_orig");
            a.JmpVA(L.Scale640x480Func);
            a.Mark("video_stub");
            a.B(RuntimeStubs.BuildCutscenePillarboxStub(L.Scale640x480Func, L.EnginePtrAddr));

            // Unlock-all dispatcher
            a.Mark("unlock_dispatch");
            a.CallLabel("ensure_config");
            a.CmpDwordAbsImm8(cfg + CFG_UNLOCK, 0); a.Jcc(0x84, "unlock_orig");
            a.MovEaxImm(1);
            a.B(0xC2, 0x08, 0x00);                   // ret 8
            a.Mark("unlock_orig");
            a.MovEaxAbs(L.GAllMissions);
            a.JmpVA(L.IsMissionCompletedResume);

            // Intro skip dispatcher
            a.Mark("intro_dispatch");
            a.CallLabel("ensure_config");
            a.CmpByteAbsImm(mission, 0);
            a.Jcc(0x85, "intro_skip");
            a.B(L.IntroCmpBytes);                     // original cmp register pair
            a.JccVA(0x85, L.IntroOrigJne);
            a.JmpVA(L.IntroOrigNext);
            a.Mark("intro_skip");
            a.JmpVA(L.IntroSkipTarget);

            // Direct mission dispatcher and stub
            a.Mark("mission_dispatch");
            a.CallLabel("ensure_config");
            a.Jmp("mission_stub");
            a.Mark("mission_stub");
            a.B(RuntimeStubs.BuildDirectMissionLaunchStub(
                mission,
                L.FinishTransitionFunc,
                L.CloseMainMenuFunc,
                L.BeginMissionLoadFunc,
                L.MenuMgrAddr,
                L.CustomMissionAddr,
                L.NumMissionAddr,
                L.CampIcpAddr,
                L.DifficultyAddr,
                L.CampagneAddr,
                L.ProfDiffIcpAddr,
                L.ProfDiffGhostAddr,
                L.LoadStageAddr));

            EmitDirectSound(a);
            a.Resolve();
            byte[] data = new byte[CODE_OFF + a.C.Count];
            Array.Copy(StrCmd, 0, data, STR_CMD_OFF, StrCmd.Length);
            Array.Copy(StrK32, 0, data, STR_K32_OFF, StrK32.Length);
            Array.Copy(StrFlag, 0, data, STR_FLAG_OFF, StrFlag.Length);
            Array.Copy(StrFmt, 0, data, STR_FMT_OFF, StrFmt.Length);
            Array.Copy(Marker, 0, data, MARKER_OFF, Marker.Length);
            Array.Copy(a.C.ToArray(), 0, data, CODE_OFF, a.C.Count);
            var labels = new Dictionary<string, uint>();
            foreach (var kv in a.Labels) labels[kv.Key] = (uint)(codeVA + (uint)kv.Value);
            return new Built { Data = data, Labels = labels };
        }

        static void Check(byte[] b, uint site, params byte[] expected)
        {
            int off = FileOff(site);
            if (off < 0 || off + expected.Length > b.Length)
                throw new InvalidDataException("Patch site is out of range / 补丁位置越界: 0x" + site.ToString("X8"));
            for (int i = 0; i < expected.Length; i++)
                if (b[off + i] != expected[i])
                    throw new InvalidDataException("Unexpected executable bytes at 0x" + site.ToString("X8") + " / 主程序特征不匹配");
        }

        static void WriteBytes(byte[] b, uint site, params byte[] data)
        {
            Array.Copy(data, 0, b, FileOff(site), data.Length);
        }

        static void FillNops(byte[] b, uint site, int len)
        {
            int off = FileOff(site);
            for (int i = 0; i < len; i++) b[off + i] = 0x90;
        }

        static void WriteRel(byte[] b, uint site, uint target, byte opcode, int totalLen)
        {
            int off = FileOff(site);
            b[off] = opcode;
            int rel = unchecked((int)(target - (site + 5)));
            Array.Copy(BitConverter.GetBytes(rel), 0, b, off + 1, 4);
            for (int i = 5; i < totalLen; i++) b[off + i] = 0x90;
        }

        static void CheckRel(byte[] exe, uint site, byte opcode, uint target)
        {
            byte[] e = new byte[5];
            e[0] = opcode;
            Array.Copy(BitConverter.GetBytes(unchecked((int)(target - (site + 5)))), 0, e, 1, 4);
            Check(exe, site, e);
        }

        static void CheckOpAbs(byte[] exe, uint site, byte op1, byte op2, uint addr)
        {
            byte[] e = new byte[6];
            e[0] = op1; e[1] = op2;
            Array.Copy(BitConverter.GetBytes(addr), 0, e, 2, 4);
            Check(exe, site, e);
        }

        static void VerifySites(byte[] exe, GameExeLayout L)
        {
            CheckSoundSites(exe);
            CheckRel(exe, L.StartupLoadRegCall, 0xE8, L.StartupLoadRegOrig);
            Check(exe, L.SetProjectionFunc, 0x55, 0x8B, 0xEC, 0x83, 0xE4, 0xF8);
            CheckOpAbs(exe, L.TerrainPickFmul, 0xD8, 0x0D, L.TerrainPickConstAddr);
            CheckRel(exe, L.FrustumCullSite, 0xE8, L.IsLetterboxFunc);
            Check(exe, L.FrustumCullSite + 5,
                0x84, 0xC0, 0x74, 0x18,
                0xC7, 0x44, 0x24, 0x10, 0x00, 0x00, 0x00, 0xC0,
                0xC7, 0x44, 0x24, 0x1C, 0x00, 0x00, 0xA0, 0x3F,
                0xC7, 0x44, 0x24, 0x18, 0x00, 0x00, 0xA0, 0xBF);
            CheckRel(exe, L.CursorScaleCall1, 0xE8, L.Scale640x480Func);
            CheckRel(exe, L.CursorScaleCall2, 0xE8, L.Scale640x480Func);
            CheckRel(exe, L.AviScaleWhCall, 0xE8, L.Scale640x480Func);

            byte[] unlock = new byte[17];
            unlock[0] = 0xA1;
            Array.Copy(BitConverter.GetBytes(L.GAllMissions), 0, unlock, 1, 4);
            byte[] unlockTail = { 0x85, 0xC0, 0x74, 0x08, 0xB8, 0x01, 0x00, 0x00, 0x00, 0xC2, 0x08, 0x00 };
            Array.Copy(unlockTail, 0, unlock, 5, unlockTail.Length);
            Check(exe, L.IsMissionCompletedFunc, unlock);

            byte[] intro = new byte[8];
            intro[0] = L.IntroCmpBytes[0];
            intro[1] = L.IntroCmpBytes[1];
            intro[2] = 0x0F; intro[3] = 0x85;
            Array.Copy(BitConverter.GetBytes(unchecked((int)(L.IntroOrigJne - (L.IntroSkipSite + 8)))), 0, intro, 4, 4);
            Check(exe, L.IntroSkipSite, intro);

            CheckRel(exe, L.FinishTransitionSite, L.FinishTransitionOpcode, L.FinishTransitionThunk);
            CheckRel(exe, L.FinishTransitionThunk, 0xE9, L.FinishTransitionFunc);
            Check(exe, L.AspectClampStartup - 3, 0xF6, 0xC4, 0x41, 0x75, 0x14);

            byte[] opts = new byte[6];
            opts[0] = 0x0F; opts[1] = L.AspectClampOptionsOp2;
            Array.Copy(BitConverter.GetBytes(unchecked((int)(L.AspectClampOptionsTarget - (L.AspectClampOptions + 6)))), 0, opts, 2, 4);
            Check(exe, L.AspectClampOptions, opts);

            CheckOriginalVolume(exe, L);
        }

        static void CheckOriginalVolume(byte[] exe, GameExeLayout L)
        {
            CheckOpAbs(exe, L.VolStartupFmul1000, 0xD8, 0x0D, L.VolStartupConstAddr);
            CheckOpAbs(exe, L.VolVideoFdiv1000, 0xD8, 0x35, L.VolVideoConstAddr);
            CheckOpAbs(exe, L.VolApplyFdiv1000, 0xD8, 0x35, L.VolApplyConstAddr);
        }

        static byte[] AppendSection(byte[] exe, PeInfo pe, string name, byte[] content, uint sectVA)
        {
            int optSize = BitConverter.ToUInt16(exe, pe.PeOff + 20);
            int headerOff = pe.OptOff + optSize + pe.NSec * 40;
            uint firstRaw = pe.Secs[0].RawPtr;
            uint firstVA = pe.Secs[0].VA;
            if (headerOff + 40 > firstRaw)
                throw new InvalidDataException("No slack for an extra section header / 节表后无足够空隙");
            for (int i = 0; i < 16; i++)
            {
                uint rva = BitConverter.ToUInt32(exe, pe.OptOff + 96 + i * 8);
                uint size = BitConverter.ToUInt32(exe, pe.OptOff + 96 + i * 8 + 4);
                if (rva != 0 && rva < firstVA && rva + size > (uint)headerOff)
                    throw new InvalidDataException("A data directory overlaps the header slack / 数据目录与节表空隙重叠");
            }
            uint rawPtr = AlignUp((uint)exe.Length, (uint)pe.FileAlign);
            uint rawSize = AlignUp((uint)content.Length, (uint)pe.FileAlign);
            byte[] outBuf = new byte[rawPtr + rawSize];
            Array.Copy(exe, 0, outBuf, 0, exe.Length);
            Array.Copy(content, 0, outBuf, rawPtr, content.Length);
            for (int i = 0; i < 8; i++) outBuf[headerOff + i] = 0;
            byte[] nb = Encoding.ASCII.GetBytes(name);
            if (nb.Length > 8) throw new InvalidDataException("Section name too long");
            Array.Copy(nb, 0, outBuf, headerOff, nb.Length);
            Array.Copy(BitConverter.GetBytes((uint)content.Length), 0, outBuf, headerOff + 8, 4);
            Array.Copy(BitConverter.GetBytes(sectVA), 0, outBuf, headerOff + 12, 4);
            Array.Copy(BitConverter.GetBytes(rawSize), 0, outBuf, headerOff + 16, 4);
            Array.Copy(BitConverter.GetBytes(rawPtr), 0, outBuf, headerOff + 20, 4);
            Array.Copy(BitConverter.GetBytes(0xE0000060u), 0, outBuf, headerOff + 36, 4);
            Array.Copy(BitConverter.GetBytes((ushort)(pe.NSec + 1)), 0, outBuf, pe.PeOff + 6, 2);
            uint imageEnd = AlignUp(sectVA + (uint)content.Length, (uint)pe.SectAlign);
            Array.Copy(BitConverter.GetBytes(imageEnd), 0, outBuf, pe.OptOff + 56, 4);
            return outBuf;
        }

        public static byte[] Patch(byte[] exe)
        {
            var layout = GameExeLayout.Detect(exe);
            if (layout == null)
                throw new InvalidDataException("Unsupported game executable layout / 不支持的游戏主程序布局");
            return Patch(exe, layout);
        }

        internal static byte[] Patch(byte[] exe, GameExeLayout L)
        {
            if (L == null) throw new InvalidDataException("Unsupported game executable layout / 不支持的游戏主程序布局");
            if (HasSection(exe, ".czrt"))
                throw new InvalidDataException(".czrt section already exists / 主程序已包含运行时静态补丁节");
            VerifySites(exe, L);
            var pe = ParsePe(exe);
            if (pe.ImageBase != GameBase)
                throw new InvalidDataException("Unexpected image base / 主程序基址异常");
            uint sectRva = NextSectionVA(pe);
            uint sectVa = pe.ImageBase + sectRva;
            Built built = BuildContent(sectVa, L);
            byte[] outBuf = AppendSection(exe, pe, ".czrt", built.Data, sectRva);
            WriteSoundSites(outBuf, built);

            WriteRel(outBuf, L.StartupLoadRegCall, built.Labels["res_stub"], 0xE8, 5);
            WriteRel(outBuf, L.SetProjectionFunc, built.Labels["proj_dispatch"], 0xE9, 6);
            WriteRel(outBuf, L.TerrainPickFmul, built.Labels["pick_dispatch"], 0xE8, 6);
            WriteRel(outBuf, L.FrustumCullSite, built.Labels["cull_dispatch"], 0xE8, 5);
            WriteRel(outBuf, L.CursorScaleCall1, built.Labels["cursor_dispatch"], 0xE8, 5);
            WriteRel(outBuf, L.CursorScaleCall2, built.Labels["cursor_dispatch"], 0xE8, 5);
            WriteRel(outBuf, L.AviScaleWhCall, built.Labels["video_dispatch"], 0xE8, 5);
            WriteRel(outBuf, L.IsMissionCompletedFunc, built.Labels["unlock_dispatch"], 0xE9, 5);
            WriteRel(outBuf, L.IntroSkipSite, built.Labels["intro_dispatch"], 0xE9, 8);
            WriteRel(outBuf, L.FinishTransitionSite, built.Labels["mission_dispatch"], L.FinishTransitionOpcode, 5);

            WriteBytes(outBuf, L.AspectClampStartup, 0xEB, 0x14);
            FillNops(outBuf, L.AspectClampOptions, 6);
            return outBuf;
        }

        public static bool IsPatched(byte[] exe)
        {
            if (exe == null) return false;
            var layout = GameExeLayout.Detect(exe);
            return layout != null && IsPatched(exe, layout);
        }

        internal static bool IsPatched(byte[] exe, GameExeLayout L)
        {
            bool needsAudioRepair;
            return IsPatched(exe, L, out needsAudioRepair);
        }

        internal static bool IsPatched(byte[] exe, GameExeLayout L, out bool needsAudioRepair)
        {
            needsAudioRepair = false;
            try
            {
                if (exe == null || L == null) return false;
                var pe = ParsePe(exe);
                Section s = null;
                foreach (var x in pe.Secs) if (x.Name == ".czrt") { s = x; break; }
                if (s == null || s.VSize < (uint)(CODE_OFF + 32) || s.RawPtr + s.RawSize > (uint)exe.Length)
                    return false;
                for (int i = 0; i < Marker.Length; i++)
                    if (exe[s.RawPtr + MARKER_OFF + i] != Marker[i]) return false;
                if (!TargetsSection(exe, L.StartupLoadRegCall, 0xE8, s, 0)) return false;
                if (!TargetsSection(exe, L.SetProjectionFunc, 0xE9, s, 1)) return false;
                if (!TargetsSection(exe, L.TerrainPickFmul, 0xE8, s, 1)) return false;
                if (!TargetsSection(exe, L.FrustumCullSite, 0xE8, s, 0)) return false;
                if (!TargetsSection(exe, L.CursorScaleCall1, 0xE8, s, 0)) return false;
                if (!TargetsSection(exe, L.CursorScaleCall2, 0xE8, s, 0)) return false;
                if (!TargetsSection(exe, L.AviScaleWhCall, 0xE8, s, 0)) return false;
                if (!TargetsSection(exe, L.IsMissionCompletedFunc, 0xE9, s, 0)) return false;
                if (!TargetsSection(exe, L.IntroSkipSite, 0xE9, s, 3)) return false;
                if (!TargetsSection(exe, L.FinishTransitionSite, L.FinishTransitionOpcode, s, 0)) return false;
                if (!NopsAt(exe, L.AspectClampOptions, 6)) return false;
                int a = FileOff(L.AspectClampStartup);
                if (a < 0 || a + 1 >= exe.Length || exe[a] != 0xEB || exe[a + 1] != 0x14) return false;

                CheckOriginalVolume(exe, L);
                return CheckInstalledSound(exe, s, L, out needsAudioRepair);
            }
            catch { return false; }
        }

        static bool TargetsSection(byte[] exe, uint site, byte opcode, Section s, int trailingNops)
        {
            int off = FileOff(site);
            if (off < 0 || off + 5 > exe.Length || exe[off] != opcode) return false;
            uint target = unchecked((uint)((int)site + 5 + BitConverter.ToInt32(exe, off + 1)));
            uint lo = GameBase + s.VA;
            if (target < lo || target >= lo + s.VSize) return false;
            for (int i = 0; i < trailingNops; i++)
                if (exe[off + 5 + i] != 0x90) return false;
            return true;
        }

        static bool NopsAt(byte[] exe, uint site, int count)
        {
            int off = FileOff(site);
            if (off < 0 || off + count > exe.Length) return false;
            for (int i = 0; i < count; i++) if (exe[off + i] != 0x90) return false;
            return true;
        }
    }
}
