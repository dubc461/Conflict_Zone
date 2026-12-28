using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ConflictZoneLaunchCN
{
    // Static patch for the game's AVMouseDI mouse class (official 1.5).
    //
    // The original AVMouseDI::Update (VA 0x0042E6B0) consumes DirectInput relative axes.
    // Under modern DirectInput / virtualized pointer drivers a failed GetDeviceState leaves
    // stale data in DIMOUSESTATE, and relative axes can carry an extra absolute cursor offset
    // for every coalesced mouse event, making the software cursor jump unpredictably.
    //
    // This patch redirects AVMouseDI::Update to a replacement routine in unused .text padding:
    //   - DirectInput is used only for buttons/wheel (GetDeviceState/Acquire with failure reset).
    //   - Cursor position is taken from GetCursorPos() and mapped into the 4:3/16:9 fitted
    //     viewport, clamped to the engine's renderW/renderH, and ClipCursor confines the OS
    //     pointer to the visible game image.
    //   - The cooperative level is changed from DISCL_EXCLUSIVE|FOREGROUND (5) to
    //     DISCL_NONEXCLUSIVE|FOREGROUND (6) so the OS pointer can move freely inside the clip.
    //   - The OS arrow is hidden; the game keeps drawing its own software cursor.
    // The patched executable keeps the original 1.5 layout, sections and all addresses
    // used by the launcher's other runtime hooks.
    internal static class MouseFixPatcher
    {
        static readonly byte[] Marker = Encoding.ASCII.GetBytes("CZ_MOUSEFIX_V1\0");
        static readonly byte[] CtorOriginal = new byte[] { 0x6A, 0x05, 0x53, 0x50, 0xFF, 0x51 };
        static readonly byte[] EntryOriginal = new byte[] { 0x83, 0xEC, 0x10, 0x53, 0x56 };
        static readonly byte[] DrawSigOriginal = new byte[] { 0x83, 0xEC, 0x0C, 0x53 };
        static readonly Lazy<byte[]> Code = new Lazy<byte[]>(() => BuildCode(GameExeLayout.Official15));

        sealed class Asm
        {
            public readonly List<byte> C = new List<byte>();
            readonly Dictionary<string, int> labels = new Dictionary<string, int>();
            readonly List<KeyValuePair<int, string>> jmpFix = new List<KeyValuePair<int, string>>();
            readonly List<KeyValuePair<int, string>> jccFix = new List<KeyValuePair<int, string>>();

            public void B(params byte[] b) { C.AddRange(b); }
            public void U(uint v) { C.AddRange(BitConverter.GetBytes(v)); }
            public void I(int v) { C.AddRange(BitConverter.GetBytes(v)); }
            public void Mark(string n) { labels[n] = C.Count; }
            public void Jmp(string n) { B(0xE9); jmpFix.Add(new KeyValuePair<int, string>(C.Count, n)); I(0); }
            public void Jcc(byte op2, string n) { B(0x0F, op2); jccFix.Add(new KeyValuePair<int, string>(C.Count, n)); I(0); }

            public void Resolve()
            {
                foreach (var f in jmpFix)
                {
                    byte[] bs = BitConverter.GetBytes(labels[f.Value] - (f.Key + 4));
                    for (int i = 0; i < 4; i++) C[f.Key + i] = bs[i];
                }
                foreach (var f in jccFix)
                {
                    byte[] bs = BitConverter.GetBytes(labels[f.Value] - (f.Key + 4));
                    for (int i = 0; i < 4; i++) C[f.Key + i] = bs[i];
                }
            }
        }

        static byte S(int v) { return unchecked((byte)(sbyte)v); }
        static void PushReg(Asm a, byte reg) { a.B((byte)(0x50 + reg)); } // 0=eax 1=ecx 2=edx 3=ebx
        static void MovDwordEbp(Asm a, int disp, uint v) { a.B(0xC7, 0x45, S(disp)); a.U(v); }
        static void MovEaxEbp(Asm a, int disp) { a.B(0x8B, 0x45, S(disp)); }
        static void MovEcxEbp(Asm a, int disp) { a.B(0x8B, 0x4D, S(disp)); }
        static void MovEdxEbp(Asm a, int disp) { a.B(0x8B, 0x55, S(disp)); }
        static void StoreEbpEax(Asm a, int disp) { a.B(0x89, 0x45, S(disp)); }
        static void StoreEbpEcx(Asm a, int disp) { a.B(0x89, 0x4D, S(disp)); }
        static void StoreEbpEdx(Asm a, int disp) { a.B(0x89, 0x55, S(disp)); }
        static void LeaEaxEbp(Asm a, int disp) { a.B(0x8D, 0x45, S(disp)); }
        static void LeaEcxEbp(Asm a, int disp) { a.B(0x8D, 0x4D, S(disp)); }
        static void PushEbpMem(Asm a, int disp) { a.B(0xFF, 0x75, S(disp)); }
        static void CallAbs(Asm a, uint iat) { a.B(0xFF, 0x15); a.U(iat); }
        static void CallEbpMem(Asm a, int disp) { a.B(0xFF, 0x55, S(disp)); }
        static void PushImm(Asm a, uint v) { a.B(0x68); a.U(v); }

        static byte[] BuildCode(GameExeLayout layout)
        {
            var a = new Asm();
            const int renderW = -0x04, renderH = -0x08, newX = -0x0C, newY = -0x10, viewW = -0x14, viewH = -0x18;
            const int x0 = -0x1C, y0 = -0x20, pGetCursorPos = -0x24, pClipCursor = -0x28, oldX = -0x2C, oldY = -0x30;
            const int winW = -0x34, winH = -0x38, pShowCursor = -0x74;
            const int crL = -0x48, crT = -0x44, crR = -0x40, crB = -0x3C;
            const int tlX = -0x50, tlY = -0x4C, brX = -0x58, brY = -0x54, ptX = -0x60, ptY = -0x5C;
            const int clipL = -0x70, clipT = -0x6C, clipR = -0x68, clipB = -0x64;
            uint STR_GETCURSORPOS = layout.MouseStringsVA, STR_CLIPCURSOR = layout.MouseStringsVA + 0x10;
            uint STR_USER32 = layout.MouseStringsVA + 0x20, STR_SHOWCURSOR = layout.MouseStringsVA + 0x30;
            uint IAT_GETMODULEHANDLEA = layout.IatGetModuleHandleA, IAT_GETPROCADDRESS = layout.IatGetProcAddress;
            uint IAT_GETFOREGROUNDWINDOW = layout.IatGetForegroundWindow, IAT_GETCLIENTRECT = layout.IatGetClientRect;
            uint IAT_CLIENTTOSCREEN = layout.IatClientToScreen;
            uint IAT_SETCURSOR = layout.IatSetCursor;
            uint ADDR_ENGINE_PTR = layout.EnginePtrAddr, ADDR_WHEEL = layout.WheelAddr;

            a.B(0x55); a.B(0x8B, 0xEC);                 // push ebp; mov ebp,esp
            a.B(0x81, 0xEC); a.U(0x78);                 // sub esp,0x78
            a.B(0x53, 0x56, 0x57);                      // push ebx; push esi; push edi
            a.B(0x8B, 0xF1);                            // mov esi,ecx
            a.B(0x8B, 0x46, 0x1C);                      // mov eax,[esi+0x1C]
            a.B(0x85, 0xC0); a.Jcc(0x84, "done");       // test eax,eax; jz done

            // Clear DIMOUSESTATE so a failed GetDeviceState cannot leave stale data.
            a.B(0x33, 0xC0);
            a.B(0x89, 0x46, 0x20); a.B(0x89, 0x46, 0x24); a.B(0x89, 0x46, 0x28); a.B(0x89, 0x46, 0x2C);

            // GetDeviceState(device, 16, &state)
            a.B(0x8B, 0x56, 0x1C); a.B(0x8B, 0x0A); a.B(0x8D, 0x46, 0x20);
            PushReg(a, 0); a.B(0x6A, 0x10); PushReg(a, 2); a.B(0xFF, 0x51, 0x24);
            a.B(0x85, 0xC0); a.Jcc(0x84, "state_done");
            // One Acquire attempt, then retry GetDeviceState once.
            a.B(0x8B, 0x56, 0x1C); a.B(0x8B, 0x0A); PushReg(a, 2); a.B(0xFF, 0x51, 0x1C);
            a.B(0x85, 0xC0); a.Jcc(0x88, "state_done");
            a.B(0x8B, 0x56, 0x1C); a.B(0x8B, 0x0A); a.B(0x8D, 0x46, 0x20);
            PushReg(a, 0); a.B(0x6A, 0x10); PushReg(a, 2); a.B(0xFF, 0x51, 0x24);
            a.Mark("state_done");

            // Defaults: keep current cursor position, no render dimensions yet.
            a.B(0x0F, 0xBF, 0x46, 0x0C); StoreEbpEax(a, oldX); StoreEbpEax(a, newX);
            a.B(0x0F, 0xBF, 0x46, 0x0E); StoreEbpEax(a, oldY); StoreEbpEax(a, newY);
            MovDwordEbp(a, renderW, 0);
            MovDwordEbp(a, renderH, 0);
            MovDwordEbp(a, pGetCursorPos, 0);
            MovDwordEbp(a, pClipCursor, 0);
            MovDwordEbp(a, pShowCursor, 0);

            // Resolve user32!GetCursorPos / ClipCursor / ShowCursor.
            PushImm(a, STR_USER32); CallAbs(a, IAT_GETMODULEHANDLEA);
            a.B(0x85, 0xC0); a.Jcc(0x84, "after_resolve");
            a.B(0x8B, 0xD8);                            // mov ebx,eax (hUser32)
            PushImm(a, STR_GETCURSORPOS); PushReg(a, 3); CallAbs(a, IAT_GETPROCADDRESS); StoreEbpEax(a, pGetCursorPos);
            PushImm(a, STR_CLIPCURSOR); PushReg(a, 3); CallAbs(a, IAT_GETPROCADDRESS); StoreEbpEax(a, pClipCursor);
            PushImm(a, STR_SHOWCURSOR); PushReg(a, 3); CallAbs(a, IAT_GETPROCADDRESS); StoreEbpEax(a, pShowCursor);
            a.Mark("after_resolve");

            // Only track the cursor while this window is foreground.
            CallAbs(a, IAT_GETFOREGROUNDWINDOW);
            a.B(0x3B, 0x45, 0x08); a.Jcc(0x85, "not_fg"); // cmp eax,[ebp+8]; jne not_fg

            // Read renderW/renderH from [[g_pEngine]+4]+8/+0x0C.
            a.B(0xA1); a.U(ADDR_ENGINE_PTR);
            a.B(0x85, 0xC0); a.Jcc(0x84, "done");
            a.B(0x8B, 0x40, 0x04); a.B(0x85, 0xC0); a.Jcc(0x84, "done");
            a.B(0x8B, 0x48, 0x08); a.B(0x8B, 0x50, 0x0C);
            a.B(0x83, 0xF9, 0x01); a.Jcc(0x8E, "done");
            a.B(0x81, 0xF9); a.U(16384); a.Jcc(0x8F, "done");
            a.B(0x83, 0xFA, 0x01); a.Jcc(0x8E, "done");
            a.B(0x81, 0xFA); a.U(16384); a.Jcc(0x8F, "done");
            StoreEbpEcx(a, renderW); StoreEbpEdx(a, renderH);

            // Window client rect -> screen coords.
            LeaEaxEbp(a, crL); PushReg(a, 0); PushEbpMem(a, 0x08); CallAbs(a, IAT_GETCLIENTRECT);
            a.B(0x85, 0xC0); a.Jcc(0x84, "done");
            MovEaxEbp(a, crL); StoreEbpEax(a, tlX); MovEaxEbp(a, crT); StoreEbpEax(a, tlY);
            MovEaxEbp(a, crR); StoreEbpEax(a, brX); MovEaxEbp(a, crB); StoreEbpEax(a, brY);
            LeaEaxEbp(a, tlX); PushReg(a, 0); PushEbpMem(a, 0x08); CallAbs(a, IAT_CLIENTTOSCREEN);
            LeaEaxEbp(a, brX); PushReg(a, 0); PushEbpMem(a, 0x08); CallAbs(a, IAT_CLIENTTOSCREEN);
            MovEaxEbp(a, brX); a.B(0x2B, 0x45, S(tlX)); StoreEbpEax(a, winW);
            MovEaxEbp(a, brY); a.B(0x2B, 0x45, S(tlY)); StoreEbpEax(a, winH);
            a.B(0x83, 0x7D, S(winW), 0x01); a.Jcc(0x8E, "done");
            a.B(0x83, 0x7D, S(winH), 0x01); a.Jcc(0x8E, "done");

            // Default view = whole client; aspect-fit it like dgVoodoo stretched_ar.
            MovEaxEbp(a, winW); StoreEbpEax(a, viewW);
            MovEaxEbp(a, winH); StoreEbpEax(a, viewH);
            MovEaxEbp(a, tlX); StoreEbpEax(a, x0);
            MovEaxEbp(a, tlY); StoreEbpEax(a, y0);
            MovEaxEbp(a, winW); a.B(0x0F, 0xAF, 0x45, S(renderH)); // imul eax,renderH
            MovEcxEbp(a, winH); a.B(0x0F, 0xAF, 0x4D, S(renderW)); // imul ecx,renderW
            a.B(0x3B, 0xC1); a.Jcc(0x84, "view_ready"); a.Jcc(0x8C, "letterbox");
            // Pillarbox: viewW = winH * renderW / renderH
            a.B(0x8B, 0xC1); a.B(0x99); a.B(0xF7, 0x7D, S(renderH));
            StoreEbpEax(a, viewW);
            MovEdxEbp(a, winW); a.B(0x2B, 0xD0); a.B(0xD1, 0xFA); a.B(0x03, 0x55, S(tlX)); StoreEbpEdx(a, x0);
            a.Jmp("view_ready");
            a.Mark("letterbox");
            // Letterbox: viewH = winW * renderH / renderW
            MovEaxEbp(a, winW); a.B(0x0F, 0xAF, 0x45, S(renderH)); a.B(0x99); a.B(0xF7, 0x7D, S(renderW));
            StoreEbpEax(a, viewH);
            MovEdxEbp(a, winH); a.B(0x2B, 0xD0); a.B(0xD1, 0xFA); a.B(0x03, 0x55, S(tlY)); StoreEbpEdx(a, y0);
            a.Mark("view_ready");
            a.B(0x83, 0x7D, S(viewW), 0x01); a.Jcc(0x8E, "done");
            a.B(0x83, 0x7D, S(viewH), 0x01); a.Jcc(0x8E, "done");

            // ClipCursor(&clip) to the fitted viewport.
            a.B(0x8B, 0x45, S(pClipCursor)); a.B(0x85, 0xC0); a.Jcc(0x84, "no_clip");
            MovEaxEbp(a, x0); StoreEbpEax(a, clipL);
            MovEaxEbp(a, y0); StoreEbpEax(a, clipT);
            MovEaxEbp(a, x0); a.B(0x03, 0x45, S(viewW)); StoreEbpEax(a, clipR);
            MovEaxEbp(a, y0); a.B(0x03, 0x45, S(viewH)); StoreEbpEax(a, clipB);
            LeaEaxEbp(a, clipL); PushReg(a, 0); CallEbpMem(a, pClipCursor);
            a.Mark("no_clip");

            // Hide the OS arrow; the game renders its own cursor.
            a.B(0x6A, 0x00); CallAbs(a, IAT_SETCURSOR);
            a.B(0x8B, 0x45, S(pShowCursor)); a.B(0x85, 0xC0); a.Jcc(0x84, "no_showcursor");
            a.B(0x6A, 0x00); a.B(0xFF, 0xD0); // call eax (ShowCursor(FALSE))
            a.Mark("no_showcursor");

            // GetCursorPos(&pt) and map into renderW x renderH.
            a.B(0x8B, 0x45, S(pGetCursorPos)); a.B(0x85, 0xC0); a.Jcc(0x84, "done");
            LeaEcxEbp(a, ptX); PushReg(a, 1); a.B(0xFF, 0xD0);
            a.B(0x85, 0xC0); a.Jcc(0x84, "done");

            // px = clamp(pt.x - x0, 0, viewW-1) ; newX = px * renderW / viewW
            MovEaxEbp(a, ptX); a.B(0x2B, 0x45, S(x0));
            a.Jcc(0x8D, "px_nonneg"); a.B(0x33, 0xC0);
            a.Mark("px_nonneg");
            MovEcxEbp(a, viewW); a.B(0x49); a.B(0x3B, 0xC1); a.Jcc(0x8E, "px_ok"); a.B(0x8B, 0xC1);
            a.Mark("px_ok");
            a.B(0x0F, 0xAF, 0x45, S(renderW)); a.B(0x99); a.B(0xF7, 0x7D, S(viewW));
            MovEcxEbp(a, renderW); a.B(0x49); a.B(0x3B, 0xC1); a.Jcc(0x8E, "nx_ok"); a.B(0x8B, 0xC1);
            a.Mark("nx_ok");
            StoreEbpEax(a, newX);

            // py = clamp(pt.y - y0, 0, viewH-1) ; newY = py * renderH / viewH
            MovEaxEbp(a, ptY); a.B(0x2B, 0x45, S(y0));
            a.Jcc(0x8D, "py_nonneg"); a.B(0x33, 0xC0);
            a.Mark("py_nonneg");
            MovEcxEbp(a, viewH); a.B(0x49); a.B(0x3B, 0xC1); a.Jcc(0x8E, "py_ok"); a.B(0x8B, 0xC1);
            a.Mark("py_ok");
            a.B(0x0F, 0xAF, 0x45, S(renderH)); a.B(0x99); a.B(0xF7, 0x7D, S(viewH));
            MovEcxEbp(a, renderH); a.B(0x49); a.B(0x3B, 0xC1); a.Jcc(0x8E, "ny_ok"); a.B(0x8B, 0xC1);
            a.Mark("ny_ok");
            StoreEbpEax(a, newY);
            a.Jmp("commit");

            a.Mark("not_fg");
            // Release the clip when focus leaves the game.
            a.B(0x8B, 0x45, S(pClipCursor)); a.B(0x85, 0xC0); a.Jcc(0x84, "done");
            a.B(0x6A, 0x00); a.B(0xFF, 0xD0);
            a.Jmp("done");

            a.Mark("commit");
            MovEaxEbp(a, newX); a.B(0x8B, 0xD0); a.B(0x2B, 0x55, S(oldX));
            a.B(0x66, 0x89, 0x56, 0x04); a.B(0x66, 0x89, 0x46, 0x0C);
            MovEaxEbp(a, newY); a.B(0x8B, 0xD0); a.B(0x2B, 0x55, S(oldY));
            a.B(0x66, 0x89, 0x56, 0x06); a.B(0x66, 0x89, 0x46, 0x0E);
            // Edge flags: +0x14 top, +0x15 left, +0x16 bottom, +0x17 right
            a.B(0xC6, 0x46, 0x14, 0x00); a.B(0xC6, 0x46, 0x15, 0x00);
            a.B(0xC6, 0x46, 0x16, 0x00); a.B(0xC6, 0x46, 0x17, 0x00);
            MovEcxEbp(a, newX); MovEaxEbp(a, newY);
            a.B(0x85, 0xC9); a.Jcc(0x85, "not_left"); a.B(0xC6, 0x46, 0x15, 0x01); a.Mark("not_left");
            a.B(0x85, 0xC0); a.Jcc(0x85, "not_top"); a.B(0xC6, 0x46, 0x14, 0x01); a.Mark("not_top");
            MovEdxEbp(a, renderW); a.B(0x4A); a.B(0x3B, 0xCA); a.Jcc(0x8C, "not_right");
            a.B(0xC6, 0x46, 0x17, 0x01); a.Mark("not_right");
            MovEdxEbp(a, renderH); a.B(0x4A); a.B(0x3B, 0xC2); a.Jcc(0x8C, "not_bottom");
            a.B(0xC6, 0x46, 0x16, 0x01); a.Mark("not_bottom");
            // Buttons from DIMOUSESTATE.rgbButtons[0..2].
            a.B(0x33, 0xC0);
            a.B(0xF6, 0x46, 0x2C, 0x80); a.Jcc(0x84, "b0"); a.B(0x83, 0xC8, 0x01); a.Mark("b0");
            a.B(0xF6, 0x46, 0x2D, 0x80); a.Jcc(0x84, "b1"); a.B(0x83, 0xC8, 0x02); a.Mark("b1");
            a.B(0xF6, 0x46, 0x2E, 0x80); a.Jcc(0x84, "b2"); a.B(0x83, 0xC8, 0x10); a.Mark("b2");
            a.B(0x89, 0x46, 0x10); // [esi+0x10] = buttons
            // Wheel delta -> global 0x007021A8
            a.B(0x0F, 0xBF, 0x46, 0x28);
            a.B(0xA3); a.U(ADDR_WHEEL);

            a.Mark("done");
            a.B(0x5F, 0x5E, 0x5B);       // pop edi; pop esi; pop ebx
            a.B(0x8B, 0xE5);             // mov esp,ebp
            a.B(0x5D);                   // pop ebp
            a.B(0xC2, 0x04, 0x00);       // ret 4
            a.Resolve();
            return a.C.ToArray();
        }

        public static bool IsPatched(byte[] buf)
        {
            if (buf == null) return false;
            var layout = GameExeLayout.Detect(buf);
            return layout != null && IsPatched(buf, layout);
        }

        internal static bool IsPatched(byte[] buf, GameExeLayout layout)
        {
            if (buf == null || layout == null || buf.Length < layout.MouseMinLength) return false;
            if (buf[layout.MouseCtorFlagsOff] != 0x06 || buf[layout.MouseEntryOff] != 0xE9) return false;
            int target = unchecked((int)layout.MouseEntryEndVA + BitConverter.ToInt32(buf, layout.MouseEntryOff + 1));
            if (target != layout.MouseCaveVA) return false;
            byte[] code = Code.Value;
            if (layout.MouseCaveOff + code.Length > buf.Length) return false;
            for (int i = 0; i < code.Length; i++)
                if (buf[layout.MouseCaveOff + i] != code[i]) return false;
            for (int i = 0; i < Marker.Length; i++)
                if (buf[layout.MouseMarkerOff + i] != Marker[i]) return false;
            return true;
        }

        public static bool IsPatchedFile(string path)
        {
            try { return IsPatched(File.ReadAllBytes(path)); }
            catch { return false; }
        }

        public static bool CanPatchOriginal(byte[] buf)
        {
            if (buf == null) return false;
            var layout = GameExeLayout.Detect(buf);
            return layout != null && CanPatchOriginal(buf, layout);
        }

        internal static bool CanPatchOriginal(byte[] buf, GameExeLayout layout)
        {
            if (buf == null || layout == null || buf.Length < layout.MouseMinLength) return false;
            byte[] code = Code.Value;
            if (layout.MouseCaveOff < 0 || layout.MouseCaveOff + code.Length > buf.Length) return false;
            if (layout.MouseStringsOff < 0 || layout.MouseStringsOff + 0x40 > buf.Length) return false;
            if (layout.MouseEntryOff < 1 || layout.MouseEntryOff + EntryOriginal.Length > buf.Length) return false;
            if (layout.MouseDrawTextOff < 0 || layout.MouseDrawTextOff + DrawSigOriginal.Length > buf.Length) return false;
            if (layout.MouseSecondCallSiteOff < 0 || layout.MouseSecondCallSiteOff >= buf.Length) return false;
            for (int i = 0; i < CtorOriginal.Length; i++)
                if (buf[layout.MouseCtorFlagsOff - 1 + i] != CtorOriginal[i]) return false;
            for (int i = 0; i < EntryOriginal.Length; i++)
                if (buf[layout.MouseEntryOff + i] != EntryOriginal[i]) return false;
            for (int i = 0; i < DrawSigOriginal.Length; i++)
                if (buf[layout.MouseDrawTextOff + i] != DrawSigOriginal[i]) return false;
            if (buf[layout.MouseSecondCallSiteOff] != 0xE8) return false;
            for (int i = 0; i < code.Length; i++)
                if (buf[layout.MouseCaveOff + i] != 0xCC) return false;
            for (int i = 0; i < 0x40; i++)
                if (buf[layout.MouseStringsOff + i] != 0xCC) return false;
            return true;
        }

        public static byte[] Patch(byte[] orig)
        {
            var layout = GameExeLayout.Detect(orig);
            if (layout == null)
                throw new InvalidDataException("Unsupported game executable layout; cannot apply the mouse fix / 不支持的游戏主程序布局，无法应用鼠标修正补丁。");
            return Patch(orig, layout);
        }

        internal static byte[] Patch(byte[] orig, GameExeLayout layout)
        {
            if (IsPatched(orig, layout)) return (byte[])orig.Clone();
            if (!CanPatchOriginal(orig, layout))
                throw new InvalidDataException("Unexpected game executable layout; cannot apply the mouse fix / 主程序特征不匹配，无法应用鼠标修正补丁。");
            byte[] b = (byte[])orig.Clone();
            b[layout.MouseCtorFlagsOff] = 0x06;
            int rel = unchecked((int)(layout.MouseCaveVA - layout.MouseEntryEndVA));
            b[layout.MouseEntryOff] = 0xE9;
            Array.Copy(BitConverter.GetBytes(rel), 0, b, layout.MouseEntryOff + 1, 4);
            byte[] code = Code.Value;
            Array.Copy(code, 0, b, layout.MouseCaveOff, code.Length);
            byte[] s1 = Encoding.ASCII.GetBytes("GetCursorPos\0");
            byte[] s2 = Encoding.ASCII.GetBytes("ClipCursor\0");
            byte[] s3 = Encoding.ASCII.GetBytes("USER32.dll\0");
            byte[] s4 = Encoding.ASCII.GetBytes("ShowCursor\0");
            Array.Copy(s1, 0, b, layout.MouseStringsOff, s1.Length);
            Array.Copy(s2, 0, b, layout.MouseStringsOff + 0x10, s2.Length);
            Array.Copy(s3, 0, b, layout.MouseStringsOff + 0x20, s3.Length);
            Array.Copy(s4, 0, b, layout.MouseStringsOff + 0x30, s4.Length);
            Array.Copy(Marker, 0, b, layout.MouseMarkerOff, Marker.Length);
            return b;
        }
    }
}
