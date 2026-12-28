using System;

namespace ConflictZoneLaunchCN
{
    // The full and small official 1.5 executables share this x86 layout.
    internal sealed class GameExeLayout
    {
        internal static readonly GameExeLayout Official15 = new GameExeLayout();
        private GameExeLayout() { }

        public readonly uint EntryPointRva = 0x002AAC8A;

        // Static text/import patch (RVAs are relative to ImageBase 0x400000).
        public readonly uint DrawTextRva = 0x00281BA0;
        public uint DrawTextResumeVA { get { return 0x00400000u + DrawTextRva + 5u; } }
        public readonly uint[] DrawTextCallSiteRvas = new uint[] { 0x00280E1E, 0x002810C6 };
        public readonly uint DebugFnRva = 0x0005C5B0;
        public readonly uint LoadStringCallRva = 0x00232D8A;
        public readonly uint LoadStringThunkRva = 0x002AB08C;
        public readonly uint LoadStringIatVA = 0x0113E660;
        public readonly uint GameSetRenderState = 0x00682670;
        public readonly uint GameSetBlend = 0x006826D0;
        public readonly uint GameSetTss = 0x00684830;
        public readonly uint ImmediateTextRet = 0x006810CB;

        // Mouse fix (file offsets in .text, whose RawPtr equals RVA in both builds).
        public readonly int MouseCtorFlagsOff = 0x2E5AF;
        public readonly int MouseEntryOff = 0x2E6B0;
        public readonly int MouseCaveOff = 0x2AB4C8;
        public readonly int MouseStringsOff = 0x2ABBC8;
        public readonly int MouseMarkerOff = 0x2ABC08;
        public readonly int MouseMinLength = 0x2ABCC8;
        public readonly int MouseDrawTextOff = 0x281BA0;
        public readonly int MouseSecondCallSiteOff = 0x2810C6;
        public readonly uint MouseEntryEndVA = 0x0042E6B5;
        public readonly uint MouseCaveVA = 0x006AB4C8;
        public readonly uint MouseStringsVA = 0x006ABBC8;
        public readonly uint IatGetModuleHandleA = 0x0113DE88;
        public readonly uint IatGetProcAddress = 0x0113DEFC;
        public readonly uint IatGetForegroundWindow = 0x0113E698;
        public readonly uint IatGetClientRect = 0x0113E614;
        public readonly uint IatClientToScreen = 0x0113E618;
        public readonly uint IatSetCursor = 0x0113E68C;
        public readonly uint EnginePtrAddr = 0x01135214;
        public readonly uint WheelAddr = 0x00715388;

        // Static runtime patch (.czrt).
        public readonly uint IatStrStr = 0x0113E4E8;
        public readonly uint IatSscanf = 0x0113E474;
        public readonly uint StartupLoadRegCall = 0x00432234;
        public readonly uint StartupLoadRegOrig = 0x00401104;
        public readonly uint SelectDefaultDev = 0x00689790;
        public readonly uint MatchDisplayMode = 0x00688C20;
        public readonly uint SetProjectionFunc = 0x0068A850;
        public readonly uint SetProjectionResume = 0x0068A856;
        public readonly uint TerrainPickFmul = 0x0049F960;
        public readonly uint TerrainPickConstAddr = 0x006CB754;
        public readonly uint FrustumCullSite = 0x0049FF85;
        public readonly uint FrustumCullResume = 0x0049FFA6;
        public readonly uint IsLetterboxFunc = 0x004036A2;
        public readonly uint Scale640x480Func = 0x0067FC90;
        public readonly uint CursorScaleCall1 = 0x0042D7AC;
        public readonly uint CursorScaleCall2 = 0x0042D82A;
        public readonly uint AviScaleWhCall = 0x004144DD;
        public readonly uint IsMissionCompletedFunc = 0x0048E420;
        public readonly uint IsMissionCompletedResume = 0x0048E425;
        public readonly uint GAllMissions = 0x007172B8;
        public readonly uint IntroSkipSite = 0x0043C3B6;
        public readonly byte[] IntroCmpBytes = new byte[] { 0x3B, 0xC3 };
        public readonly uint IntroOrigJne = 0x0043C4FF;
        public readonly uint IntroOrigNext = 0x0043C3BE;
        public readonly uint IntroSkipTarget = 0x0043C774;
        public readonly uint FinishTransitionSite = 0x0043977B;
        public readonly byte FinishTransitionOpcode = 0xE9;
        public readonly uint FinishTransitionThunk = 0x00407CA2;
        public readonly uint FinishTransitionFunc = 0x0043DCA0;
        public readonly uint CloseMainMenuFunc = 0x0046C090;
        public readonly uint BeginMissionLoadFunc = 0x004694C0;
        public readonly uint MenuMgrAddr = 0x00715EE8;
        public readonly uint CustomMissionAddr = 0x007167C8;
        public readonly uint NumMissionAddr = 0x007167B4;
        public readonly uint CampIcpAddr = 0x006EB5C0;
        public readonly uint DifficultyAddr = 0x006EB760;
        public readonly uint CampagneAddr = 0x007167B8;
        public readonly uint ProfDiffIcpAddr = 0x00716572;
        public readonly uint ProfDiffGhostAddr = 0x00716573;
        public readonly uint LoadStageAddr = 0x007167A4;
        public readonly uint VolStartupFmul1000 = 0x0045198E;
        public readonly uint VolVideoFdiv1000 = 0x004140B6;
        public readonly uint VolApplyFdiv1000 = 0x0047C38F;
        public readonly uint VolStartupConstAddr = 0x006CAAF0;
        public readonly uint VolVideoConstAddr = 0x006CA194;
        public readonly uint VolApplyConstAddr = 0x006CAAF0;
        public readonly uint AspectClampStartup = 0x00688FF1;
        public readonly uint AspectClampOptions = 0x00478B4B;
        public readonly byte AspectClampOptionsOp2 = 0x8A;
        public readonly uint AspectClampOptionsTarget = 0x00478CF8;

        internal static GameExeLayout Detect(byte[] buf)
        {
            if (buf == null || buf.Length < 0x400) return null;
            try
            {
                if (buf[0] != (byte)'M' || buf[1] != (byte)'Z') return null;
                int pe = BitConverter.ToInt32(buf, 0x3C);
                if (pe < 0x40 || pe + 24 + 224 > buf.Length) return null;
                if (BitConverter.ToUInt32(buf, pe) != 0x4550) return null;
                if (BitConverter.ToUInt16(buf, pe + 4) != 0x14c) return null;
                int nsec = BitConverter.ToUInt16(buf, pe + 6);
                int optSize = BitConverter.ToUInt16(buf, pe + 20);
                if (optSize != 224 || nsec < 4 || nsec > 16) return null;
                int opt = pe + 24;
                if (BitConverter.ToUInt16(buf, opt) != 0x10b ||
                    BitConverter.ToUInt32(buf, opt + 28) != 0x400000) return null;
                int table = opt + optSize;
                if (table + 4 * 40 > buf.Length) return null;
                if (MatchesOfficial15(buf, table)) return Official15;
            }
            catch { }
            return null;
        }

        static bool MatchesOfficial15(byte[] buf, int table)
        {
            return Section(buf, table, 0, ".text", 0x2C8838, 0x1000, 0x2C9000, 0x1000) &&
                   Section(buf, table, 1, ".rdata", 0x1FBB9, 0x2CA000, 0x20000, 0x2CA000) &&
                   Section(buf, table, 2, ".data", 0xA524C0, 0x2EA000, 0x2B000, 0x2EA000) &&
                   Section(buf, table, 3, ".idata", 0x3DA8, 0xD3D000, 0x4000, 0x315000);
        }

        static bool Section(byte[] buf, int table, int index, string name, uint vSize, uint va, uint rawSize, uint rawPtr)
        {
            int o = table + index * 40;
            if (o + 40 > buf.Length) return false;
            string got = System.Text.Encoding.ASCII.GetString(buf, o, 8).Split('\0')[0];
            return got == name &&
                   BitConverter.ToUInt32(buf, o + 8) == vSize &&
                   BitConverter.ToUInt32(buf, o + 12) == va &&
                   BitConverter.ToUInt32(buf, o + 16) == rawSize &&
                   BitConverter.ToUInt32(buf, o + 20) == rawPtr;
        }
    }
}
