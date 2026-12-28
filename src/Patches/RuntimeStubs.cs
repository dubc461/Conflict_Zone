using System;
using System.IO;

namespace ConflictZoneLaunchCN
{
    internal static class RuntimeStubs
    {
        static void Emit(MemoryStream ms, params byte[] b) { ms.Write(b, 0, b.Length); }
        static void EmitU32(MemoryStream ms, uint v) { var b = BitConverter.GetBytes(v); ms.Write(b, 0, 4); }
        static void PatchRel8(byte[] buf, int dispPos, int targetPos)
        {
            int d = targetPos - (dispPos + 1);
            if (d < -128 || d > 127) throw new InvalidOperationException("rel8 out of range: " + d);
            buf[dispPos] = (byte)(sbyte)d;
        }
        static int EmitJccRel32(MemoryStream ms, byte op2)
        {
            Emit(ms, 0x0F, op2, 0, 0, 0, 0);
            return (int)ms.Position - 4;
        }
        static int EmitJmpRel32(MemoryStream ms)
        {
            Emit(ms, 0xE9, 0, 0, 0, 0);
            return (int)ms.Position - 4;
        }
        static void PatchRel32(byte[] buf, int dispPos, int targetPos)
        {
            int d = targetPos - (dispPos + 4);
            byte[] b = BitConverter.GetBytes(d);
            Array.Copy(b, 0, buf, dispPos, 4);
        }

        // Dynamic Hor+ 3D projection prologue hook for 0x0067E430 (D3DUtil_SetProjectionMatrix).
        // When fAspect ([esp+8]) == 0.75f (0x3F400000) and live renderW/renderH are valid (2..16384),
        // replaces fAspect with (float)renderH / (float)renderW while leaving radar (1.0f) and letterbox (0.5625f) intact.
        internal static byte[] BuildProjHorPlusStub(uint enginePtrAddr, uint resumeAddr)
        {
            var ms = new MemoryStream();
            // [esp+0]=retaddr, [esp+4]=fFOV, [esp+8]=fAspect; must preserve ecx (this) and FPU stack depth
            Emit(ms, 0x81, 0x7C, 0x24, 0x08, 0x00, 0x00, 0x40, 0x3F); // cmp dword [esp+8], 0x3F400000 (0.75f)
            int jneOrig = EmitJccRel32(ms, 0x85);

            Emit(ms, 0x50, 0x52);                         // push eax; push edx (fAspect is now [esp+0x10])
            Emit(ms, 0xA1); EmitU32(ms, enginePtrAddr);   // mov eax, [enginePtrAddr]
            Emit(ms, 0x85, 0xC0);
            int jzPop1 = EmitJccRel32(ms, 0x84);
            Emit(ms, 0x8B, 0x50, 0x04, 0x85, 0xD2);       // mov edx, [eax+4]; test edx, edx
            int jzPop2 = EmitJccRel32(ms, 0x84);

            Emit(ms, 0x8B, 0x42, 0x08);                   // eax = display->renderW
            Emit(ms, 0x83, 0xF8, 0x01);                   // cmp eax, 1
            int jlePop1 = EmitJccRel32(ms, 0x8E);
            Emit(ms, 0x3D); EmitU32(ms, 16384);           // cmp eax, 16384
            int jgPop1 = EmitJccRel32(ms, 0x8F);

            Emit(ms, 0x8B, 0x42, 0x0C);                   // eax = display->renderH
            Emit(ms, 0x83, 0xF8, 0x01);                   // cmp eax, 1
            int jlePop2 = EmitJccRel32(ms, 0x8E);
            Emit(ms, 0x3D); EmitU32(ms, 16384);           // cmp eax, 16384
            int jgPop2 = EmitJccRel32(ms, 0x8F);

            Emit(ms, 0xDB, 0x42, 0x0C);                   // fild dword [edx+0x0C] (renderH)
            Emit(ms, 0xDA, 0x72, 0x08);                   // fidiv dword [edx+0x08] (renderW)
            Emit(ms, 0xD9, 0x5C, 0x24, 0x10);             // fstp dword [esp+0x10] (fAspect)

            int popOrig = (int)ms.Position;
            Emit(ms, 0x5A, 0x58);                         // pop edx; pop eax

            int orig = (int)ms.Position;
            // Displaced 6-byte prologue of 0x0067E430: push ebp; mov ebp, esp; and esp, -8
            Emit(ms, 0x55, 0x8B, 0xEC, 0x83, 0xE4, 0xF8);
            Emit(ms, 0x68); EmitU32(ms, resumeAddr);      // push resumeAddr
            Emit(ms, 0xC3);                               // ret

            byte[] code = ms.ToArray();
            PatchRel32(code, jneOrig, orig);
            PatchRel32(code, jzPop1, popOrig);
            PatchRel32(code, jzPop2, popOrig);
            PatchRel32(code, jlePop1, popOrig);
            PatchRel32(code, jgPop1, popOrig);
            PatchRel32(code, jlePop2, popOrig);
            PatchRel32(code, jgPop2, popOrig);
            return code;
        }

        // Dynamic Hor+ terrain mouse raypick hook replacing `fmul dword [0x006B86B4]` (1.890625f) at 0x0049C570.
        // Multiplies ST0 in-place by 1.41796875f * (renderW / renderH) (bit-exact 1.890625f at 4:3).
        internal static byte[] BuildTerrainPickHorPlusStub(uint enginePtrAddr)
        {
            var ms = new MemoryStream();
            Emit(ms, 0x50, 0x52, 0x9C);                   // push eax; push edx; pushfd
            Emit(ms, 0xA1); EmitU32(ms, enginePtrAddr);   // mov eax, [enginePtrAddr]
            Emit(ms, 0x85, 0xC0);
            int jzFb1 = EmitJccRel32(ms, 0x84);
            Emit(ms, 0x8B, 0x50, 0x04, 0x85, 0xD2);       // mov edx, [eax+4]; test edx, edx
            int jzFb2 = EmitJccRel32(ms, 0x84);

            Emit(ms, 0x8B, 0x42, 0x08);                   // renderW
            Emit(ms, 0x83, 0xF8, 0x01);
            int jleFb1 = EmitJccRel32(ms, 0x8E);
            Emit(ms, 0x3D); EmitU32(ms, 16384);
            int jgFb1 = EmitJccRel32(ms, 0x8F);

            Emit(ms, 0x8B, 0x42, 0x0C);                   // renderH
            Emit(ms, 0x83, 0xF8, 0x01);
            int jleFb2 = EmitJccRel32(ms, 0x8E);
            Emit(ms, 0x3D); EmitU32(ms, 16384);
            int jgFb2 = EmitJccRel32(ms, 0x8F);

            Emit(ms, 0x68, 0x00, 0x80, 0xB5, 0x3F);       // push 0x3FB58000 (1.41796875f = 1.890625f * 0.75f)
            Emit(ms, 0xD8, 0x0C, 0x24);                   // fmul dword [esp]
            Emit(ms, 0x83, 0xC4, 0x04);                   // add esp, 4
            Emit(ms, 0xDA, 0x4A, 0x08);                   // fimul dword [edx+0x08] (renderW)
            Emit(ms, 0xDA, 0x72, 0x0C);                   // fidiv dword [edx+0x0C] (renderH)
            int jmpDone = EmitJmpRel32(ms);

            int fallback = (int)ms.Position;
            Emit(ms, 0x68, 0x00, 0x00, 0xF2, 0x3F);       // push 0x3FF20000 (1.890625f)
            Emit(ms, 0xD8, 0x0C, 0x24);                   // fmul dword [esp]
            Emit(ms, 0x83, 0xC4, 0x04);                   // add esp, 4

            int done = (int)ms.Position;
            Emit(ms, 0x9D, 0x5A, 0x58, 0xC3);             // popfd; pop edx; pop eax; ret

            byte[] code = ms.ToArray();
            PatchRel32(code, jzFb1, fallback);
            PatchRel32(code, jzFb2, fallback);
            PatchRel32(code, jleFb1, fallback);
            PatchRel32(code, jgFb1, fallback);
            PatchRel32(code, jleFb2, fallback);
            PatchRel32(code, jgFb2, fallback);
            PatchRel32(code, jmpDone, done);
            return code;
        }

        // Dynamic Hor+ object/unit frustum cull hook replacing 0x0049CB95..0x0049CBB5 (33 bytes).
        // Calls IsLetterbox() (0x0040380F); sets caller [esp+0x10]=-2.0f if letterbox, and computes
        // horizontal vx/vz bounds ±max(baseBound, 0.7875f * renderW / renderH) into caller [esp+0x1C] (+) / [esp+0x18] (-).
        internal static byte[] BuildFrustumCullHorPlusStub(uint pIsLetterbox, uint enginePtrAddr)
        {
            var ms = new MemoryStream();
            // After call + push ebp; mov ebp, esp:
            //   [ebp+0x18] = caller [esp+0x10] (z-bias: -2.0f if letterbox)
            //   [ebp+0x20] = caller [esp+0x18] (minX)
            //   [ebp+0x24] = caller [esp+0x1C] (maxX)
            Emit(ms, 0x55, 0x8B, 0xEC);                   // push ebp; mov ebp, esp
            Emit(ms, 0x50, 0x51, 0x52, 0x9C);             // push eax; push ecx; push edx; pushfd

            Emit(ms, 0xB8); EmitU32(ms, pIsLetterbox);
            Emit(ms, 0xFF, 0xD0);                         // call IsLetterbox() -> al
            Emit(ms, 0x84, 0xC0);                         // test al, al
            int jzNormal = EmitJccRel32(ms, 0x84);

            // Letterbox mode: [caller_esp+0x10] = -2.0f, baseBound = 1.25f
            Emit(ms, 0xC7, 0x45, 0x18, 0x00, 0x00, 0x00, 0xC0);
            Emit(ms, 0xB9, 0x00, 0x00, 0xA0, 0x3F);       // mov ecx, 0x3FA00000 (1.25f)
            int jmpCalc = EmitJmpRel32(ms);

            int normal = (int)ms.Position;
            Emit(ms, 0xB9, 0x66, 0x66, 0x86, 0x3F);       // mov ecx, 0x3F866666 (1.05f)

            int calc = (int)ms.Position;
            Emit(ms, 0xA1); EmitU32(ms, enginePtrAddr);
            Emit(ms, 0x85, 0xC0);
            int jzStore1 = EmitJccRel32(ms, 0x84);
            Emit(ms, 0x8B, 0x50, 0x04, 0x85, 0xD2);       // mov edx, [eax+4]; test edx, edx
            int jzStore2 = EmitJccRel32(ms, 0x84);

            Emit(ms, 0x8B, 0x42, 0x08);                   // renderW
            Emit(ms, 0x83, 0xF8, 0x01);
            int jleStore1 = EmitJccRel32(ms, 0x8E);
            Emit(ms, 0x3D); EmitU32(ms, 16384);
            int jgStore1 = EmitJccRel32(ms, 0x8F);

            Emit(ms, 0x8B, 0x42, 0x0C);                   // renderH
            Emit(ms, 0x83, 0xF8, 0x01);
            int jleStore2 = EmitJccRel32(ms, 0x8E);
            Emit(ms, 0x3D); EmitU32(ms, 16384);
            int jgStore2 = EmitJccRel32(ms, 0x8F);

            // cand = 0.7875f * renderW / renderH (IEEE positive float bits monotonic in signed int32)
            Emit(ms, 0x68, 0x9A, 0x99, 0x49, 0x3F);       // push 0x3F49999A (0.7875f)
            Emit(ms, 0xD9, 0x04, 0x24);                   // fld dword [esp]
            Emit(ms, 0xDA, 0x4A, 0x08);                   // fimul dword [edx+0x08]
            Emit(ms, 0xDA, 0x72, 0x0C);                   // fidiv dword [edx+0x0C]
            Emit(ms, 0xD9, 0x1C, 0x24);                   // fstp dword [esp]
            Emit(ms, 0x58);                               // pop eax (cand bits)
            Emit(ms, 0x3B, 0xC1);                         // cmp eax, ecx
            int jleStore3 = EmitJccRel32(ms, 0x8E);
            Emit(ms, 0x8B, 0xC8);                         // mov ecx, eax

            int store = (int)ms.Position;
            Emit(ms, 0x89, 0x4D, 0x24);                   // [caller_esp+0x1C] = +bound
            Emit(ms, 0x81, 0xF1, 0x00, 0x00, 0x00, 0x80); // xor ecx, 0x80000000 (-bound)
            Emit(ms, 0x89, 0x4D, 0x20);                   // [caller_esp+0x18] = -bound

            Emit(ms, 0x9D, 0x5A, 0x59, 0x58);             // popfd; pop edx; pop ecx; pop eax
            Emit(ms, 0x8B, 0xE5, 0x5D, 0xC3);             // mov esp, ebp; pop ebp; ret

            byte[] code = ms.ToArray();
            PatchRel32(code, jzNormal, normal);
            PatchRel32(code, jmpCalc, calc);
            PatchRel32(code, jzStore1, store);
            PatchRel32(code, jzStore2, store);
            PatchRel32(code, jleStore1, store);
            PatchRel32(code, jgStore1, store);
            PatchRel32(code, jleStore2, store);
            PatchRel32(code, jgStore2, store);
            PatchRel32(code, jleStore3, store);
            return code;
        }

        // __fastcall void CursorAspectScale(ecx=int* pX, edx=int* pY)
        // Replaces both square cursor calls (25x25 at 0x0042D2EC, 30x30 at 0x0042D36A) to 0x006738A0:
        // calls original 0x006738A0 then sets *pX = *pY (= orig * renderH / 480) so cursor stays square at any AR.
        internal static byte[] BuildCursorAspectStub(uint pOrigScale640)
        {
            var ms = new MemoryStream();
            Emit(ms, 0x56, 0x57);                         // push esi; push edi
            Emit(ms, 0x8B, 0xF1);                         // mov esi, ecx (pX)
            Emit(ms, 0x8B, 0xFA);                         // mov edi, edx (pY)
            Emit(ms, 0xB8); EmitU32(ms, pOrigScale640);
            Emit(ms, 0xFF, 0xD0);                         // call 0x006738A0
            Emit(ms, 0x8B, 0x07);                         // mov eax, [edi] (*pY)
            Emit(ms, 0x89, 0x06);                         // mov [esi], eax (*pX = *pY)
            Emit(ms, 0x5F, 0x5E, 0xC3);                   // pop edi; pop esi; ret
            return ms.ToArray();
        }

        // __fastcall void CutscenePillarbox(ecx=int* pW, edx=int* pH)
        // Replaces `call 0x006738A0` at 0x004140B4 inside AVDisplayAVI (only reached when bScale640x480 != 0,
        // so PIP reporter video is never touched). For fullscreen virtual rects ({<=2,<=2,>=638,>=478}) on displays
        // strictly wider than 4:3, centers the video to 4:3 (viewW = renderH*4/3) and clears left/right black bars on lpDDSBack.
        internal static byte[] BuildCutscenePillarboxStub(uint pOrigScale640, uint enginePtrAddr)
        {
            var ms = new MemoryStream();
            // Frame layout (sub esp, 0x90):
            //   [ebp-0x04] = pW, [ebp-0x08] = pH, [ebp-0x0C] = renderW, [ebp-0x10] = renderH
            //   [ebp-0x14] = viewW, [ebp-0x18] = padX
            //   [ebp-0x28..-0x19] = RECT barRect (L=-0x28, T=-0x24, R=-0x20, B=-0x1C)
            //   [ebp-0x8C..-0x29] = DDBLTFX (100 bytes; dwSize=0x64 at -0x8C, dwFillColor=0 at -0x3C)
            Emit(ms, 0x55, 0x8B, 0xEC);                   // push ebp; mov ebp, esp
            Emit(ms, 0x81, 0xEC); EmitU32(ms, 0x90);      // sub esp, 0x90
            Emit(ms, 0x53, 0x56, 0x57);                   // push ebx; push esi; push edi
            Emit(ms, 0x89, 0x4D, 0xFC);                   // [ebp-0x04] = pW (ecx)
            Emit(ms, 0x89, 0x55, 0xF8);                   // [ebp-0x08] = pH (edx)
            Emit(ms, 0x8B, 0xDF);                     // mov ebx, edi (official 1.5 keeps the rect pointer in EDI)

            // 1. Call original Scale640x480(pW, pH)
            Emit(ms, 0xB8); EmitU32(ms, pOrigScale640);
            Emit(ms, 0xFF, 0xD0);

            // 2. Check fullscreen virtual rect via ebx (&m_origRect = [esi+0x34])
            Emit(ms, 0x85, 0xDB);                         // test ebx, ebx
            int jzDone1 = EmitJccRel32(ms, 0x84);
            Emit(ms, 0x83, 0x3B, 0x02);                   // cmp dword [ebx], 2
            int jgDone1 = EmitJccRel32(ms, 0x8F);
            Emit(ms, 0x83, 0x7B, 0x04, 0x02);             // cmp dword [ebx+4], 2
            int jgDone2 = EmitJccRel32(ms, 0x8F);
            Emit(ms, 0x81, 0x7B, 0x08); EmitU32(ms, 638); // cmp dword [ebx+8], 638
            int jlDone1 = EmitJccRel32(ms, 0x8C);
            Emit(ms, 0x81, 0x7B, 0x0C); EmitU32(ms, 478); // cmp dword [ebx+0x0C], 478
            int jlDone2 = EmitJccRel32(ms, 0x8C);

            // 3. Read & validate renderW/renderH
            Emit(ms, 0xA1); EmitU32(ms, enginePtrAddr);
            Emit(ms, 0x85, 0xC0);
            int jzDone2 = EmitJccRel32(ms, 0x84);
            Emit(ms, 0x8B, 0x50, 0x04, 0x85, 0xD2);       // mov edx, [eax+4]; test edx, edx
            int jzDone3 = EmitJccRel32(ms, 0x84);
            Emit(ms, 0x8B, 0x4A, 0x08);                   // ecx = renderW
            Emit(ms, 0x8B, 0x7A, 0x0C);                   // edi = renderH
            Emit(ms, 0x83, 0xF9, 0x01);
            int jleDone1 = EmitJccRel32(ms, 0x8E);
            Emit(ms, 0x81, 0xF9); EmitU32(ms, 16384);
            int jgDone3 = EmitJccRel32(ms, 0x8F);
            Emit(ms, 0x83, 0xFF, 0x01);
            int jleDone2 = EmitJccRel32(ms, 0x8E);
            Emit(ms, 0x81, 0xFF); EmitU32(ms, 16384);
            int jgDone4 = EmitJccRel32(ms, 0x8F);
            Emit(ms, 0x89, 0x4D, 0xF4);                   // [ebp-0x0C] = renderW
            Emit(ms, 0x89, 0x7D, 0xF0);                   // [ebp-0x10] = renderH

            // 4. Only pillarbox when strictly wider than 4:3 (renderW * 3 > renderH * 4)
            Emit(ms, 0x8D, 0x04, 0x49);                   // eax = renderW * 3
            Emit(ms, 0x8B, 0xD7, 0xC1, 0xE2, 0x02);       // edx = renderH * 4
            Emit(ms, 0x3B, 0xC2);                         // cmp renderW*3, renderH*4
            int jleDone3 = EmitJccRel32(ms, 0x8E);

            // 5. viewW = (renderH * 4) / 3; padX = (renderW - viewW) >> 1
            Emit(ms, 0x8B, 0xC2, 0x33, 0xD2);             // mov eax, renderH*4; xor edx, edx
            Emit(ms, 0xB9); EmitU32(ms, 3);               // mov ecx, 3
            Emit(ms, 0xF7, 0xF1);                         // div ecx -> eax = viewW
            Emit(ms, 0x85, 0xC0);
            int jleDone4 = EmitJccRel32(ms, 0x8E);
            Emit(ms, 0x3B, 0x45, 0xF4);                   // cmp viewW, renderW
            int jgeDone1 = EmitJccRel32(ms, 0x8D);
            Emit(ms, 0x89, 0x45, 0xEC);                   // [ebp-0x14] = viewW
            Emit(ms, 0x8B, 0x4D, 0xF4, 0x2B, 0xC8);       // ecx = renderW - viewW
            Emit(ms, 0xD1, 0xF9);                         // sar ecx, 1 (padX)
            Emit(ms, 0x89, 0x4D, 0xE8);                   // [ebp-0x18] = padX

            // 6. Overwrite caller's 4 locals: w=viewW, xLeft=padX, h=renderH, yBottom=renderH
            Emit(ms, 0x8B, 0x55, 0xFC);                   // edx = pW
            Emit(ms, 0x89, 0x02);                         // [pW] = viewW
            Emit(ms, 0x89, 0x4A, 0xFC);               // [pW-4] = padX (official 1.5 xLeft slot)
            Emit(ms, 0x8B, 0x55, 0xF8);                   // edx = pH
            Emit(ms, 0x8B, 0x45, 0xF0);                   // eax = renderH
            Emit(ms, 0x89, 0x02);                         // [pH] = renderH
            Emit(ms, 0x89, 0x42, 0xFC);                   // [pH-4] = renderH (yBottom)

            // 7. Clear left & right black sidebars on lpDDSBack if [esi+0x94] != 0 && padX > 0
            Emit(ms, 0x85, 0xF6);                         // test esi, esi
            int jzDone4 = EmitJccRel32(ms, 0x84);
            Emit(ms, 0x83, 0xBE, 0x94, 0x00, 0x00, 0x00, 0x00); // cmp dword [esi+0x94], 0
            int jeDone5 = EmitJccRel32(ms, 0x84);
            Emit(ms, 0x83, 0x7D, 0xE8, 0x00);             // cmp padX, 0
            int jleDone5 = EmitJccRel32(ms, 0x8E);
            Emit(ms, 0xA1); EmitU32(ms, enginePtrAddr);
            Emit(ms, 0x85, 0xC0);
            int jzDone6 = EmitJccRel32(ms, 0x84);
            Emit(ms, 0x8B, 0x58, 0x34, 0x85, 0xDB);       // ebx = [g_pEngine+0x34] (lpDDSBack); test ebx, ebx
            int jzDone7 = EmitJccRel32(ms, 0x84);

            // Zero 100-byte DDBLTFX at [ebp-0x8C] and set dwSize = 0x64
            Emit(ms, 0xFC, 0x33, 0xC0);                   // cld; xor eax, eax
            Emit(ms, 0x8D, 0xBD); EmitU32(ms, 0xFFFFFF74); // lea edi, [ebp-0x8C]
            Emit(ms, 0xB9); EmitU32(ms, 25);              // mov ecx, 25 (100 bytes)
            Emit(ms, 0xF3, 0xAB);                         // rep stosd
            Emit(ms, 0xC7, 0x85); EmitU32(ms, 0xFFFFFF74); EmitU32(ms, 0x64); // bltfx.dwSize = 100

            // Left bar: {0, 0, padX, renderH}
            Emit(ms, 0xC7, 0x45, 0xD8, 0x00, 0x00, 0x00, 0x00); // left = 0
            Emit(ms, 0xC7, 0x45, 0xDC, 0x00, 0x00, 0x00, 0x00); // top = 0
            Emit(ms, 0x8B, 0x45, 0xE8, 0x89, 0x45, 0xE0);       // right = padX
            Emit(ms, 0x8B, 0x45, 0xF0, 0x89, 0x45, 0xE4);       // bottom = renderH
            Emit(ms, 0x8D, 0x85); EmitU32(ms, 0xFFFFFF74); Emit(ms, 0x50); // push &bltfx
            Emit(ms, 0x68); EmitU32(ms, 0x01000400);            // push DDBLT_WAIT | DDBLT_COLORFILL
            Emit(ms, 0x6A, 0x00, 0x6A, 0x00);                   // push NULL, NULL
            Emit(ms, 0x8D, 0x45, 0xD8, 0x50);                   // push &barRect
            Emit(ms, 0x53);                                     // push lpDDSBack
            Emit(ms, 0x8B, 0x03, 0xFF, 0x50, 0x14);             // call [lpDDSBack->vtable+0x14] (Blt)

            // Right bar: {padX + viewW, 0, renderW, renderH}
            Emit(ms, 0x8B, 0x45, 0xE8, 0x03, 0x45, 0xEC);       // eax = padX + viewW
            Emit(ms, 0x3B, 0x45, 0xF4);                         // cmp eax, renderW
            int jgeDone2 = EmitJccRel32(ms, 0x8D);
            Emit(ms, 0x89, 0x45, 0xD8);                         // left = padX + viewW
            Emit(ms, 0xC7, 0x45, 0xDC, 0x00, 0x00, 0x00, 0x00); // top = 0
            Emit(ms, 0x8B, 0x45, 0xF4, 0x89, 0x45, 0xE0);       // right = renderW
            Emit(ms, 0x8B, 0x45, 0xF0, 0x89, 0x45, 0xE4);       // bottom = renderH
            Emit(ms, 0x8D, 0x85); EmitU32(ms, 0xFFFFFF74); Emit(ms, 0x50); // push &bltfx
            Emit(ms, 0x68); EmitU32(ms, 0x01000400);            // push DDBLT_WAIT | DDBLT_COLORFILL
            Emit(ms, 0x6A, 0x00, 0x6A, 0x00);                   // push NULL, NULL
            Emit(ms, 0x8D, 0x45, 0xD8, 0x50);                   // push &barRect
            Emit(ms, 0x53);                                     // push lpDDSBack
            Emit(ms, 0x8B, 0x03, 0xFF, 0x50, 0x14);             // call Blt

            int done = (int)ms.Position;
            Emit(ms, 0x5F, 0x5E, 0x5B);                   // pop edi; pop esi; pop ebx
            Emit(ms, 0x8B, 0xE5, 0x5D, 0xC3);             // mov esp, ebp; pop ebp; ret

            byte[] code = ms.ToArray();
            PatchRel32(code, jzDone1, done);
            PatchRel32(code, jgDone1, done);
            PatchRel32(code, jgDone2, done);
            PatchRel32(code, jlDone1, done);
            PatchRel32(code, jlDone2, done);
            PatchRel32(code, jzDone2, done);
            PatchRel32(code, jzDone3, done);
            PatchRel32(code, jleDone1, done);
            PatchRel32(code, jgDone3, done);
            PatchRel32(code, jleDone2, done);
            PatchRel32(code, jgDone4, done);
            PatchRel32(code, jleDone3, done);
            PatchRel32(code, jleDone4, done);
            PatchRel32(code, jgeDone1, done);
            PatchRel32(code, jzDone4, done);
            PatchRel32(code, jeDone5, done);
            PatchRel32(code, jleDone5, done);
            PatchRel32(code, jzDone6, done);
            PatchRel32(code, jzDone7, done);
            PatchRel32(code, jgeDone2, done);
            return code;
        }

        // Replaces `call 0x00407CE8` (FinishTransition -> 0x0043D1C0) at 0x00439323.
        // Always runs FinishTransition first so g_MenuMgr->pMainMenu & Interface.dds are constructed.
        // On the first boot transition (bDirectPending==1), clears the flag one-shot, closes the main menu,
        // writes all verified mission globals (syncing in-memory profile campaign difficulty only when bCampagne!=0),
        // sets g_LoadStage=1 and invokes the menu helper. The main loop loads the map later.
        internal static byte[] BuildDirectMissionLaunchStub(
            uint stubDataVa,
            uint fnFinishTransition,
            uint fnCloseMainMenu,
            uint fnBeginMissionLoad,
            uint addrMenuMgr,
            uint addrCustomMission,
            uint addrNumMission,
            uint addrCampIcp,
            uint addrDifficulty,
            uint addrCampagne,
            uint addrProfDiffIcp,
            uint addrProfDiffGhost,
            uint addrLoadStage)
        {
            var ms = new MemoryStream();

            // 1. FinishTransition()
            Emit(ms, 0xB8); EmitU32(ms, fnFinishTransition);
            Emit(ms, 0xFF, 0xD0);

            // 2. if (byte [stubDataVa + 0] == 0) return;
            Emit(ms, 0x80, 0x3D); EmitU32(ms, stubDataVa); Emit(ms, 0x00);
            int jeDone = EmitJccRel32(ms, 0x84);

            // 3. byte [stubDataVa + 0] = 0 (one-shot so post-mission returns to MENUMAIN normally)
            Emit(ms, 0xC6, 0x05); EmitU32(ms, stubDataVa); Emit(ms, 0x00);

            // 4. CloseMainMenu(this = addrMenuMgr)
            Emit(ms, 0xB9); EmitU32(ms, addrMenuMgr);
            Emit(ms, 0xB8); EmitU32(ms, fnCloseMainMenu);
            Emit(ms, 0xFF, 0xD0);

            // 5. Write mission globals (eax = campIcp, edx = difficulty, cl = bCampagne)
            Emit(ms, 0xC6, 0x05); EmitU32(ms, addrCustomMission); Emit(ms, 0x00);
            Emit(ms, 0xA1); EmitU32(ms, stubDataVa + 4);
            Emit(ms, 0xA3); EmitU32(ms, addrNumMission);
            Emit(ms, 0xA1); EmitU32(ms, stubDataVa + 8);
            Emit(ms, 0xA3); EmitU32(ms, addrCampIcp);
            Emit(ms, 0x8B, 0x15); EmitU32(ms, stubDataVa + 12);
            Emit(ms, 0x89, 0x15); EmitU32(ms, addrDifficulty);
            Emit(ms, 0x8A, 0x0D); EmitU32(ms, stubDataVa + 1);
            Emit(ms, 0x88, 0x0D); EmitU32(ms, addrCampagne);

            // 6. If g_bCampagne != 0, sync in-memory profile campaign difficulty byte (ICP +0x3A / GHOST +0x3B)
            Emit(ms, 0x84, 0xC9); // test cl, cl
            int jeSetStage = EmitJccRel32(ms, 0x84);
            Emit(ms, 0x85, 0xC0); // test eax, eax (campIcp)
            int jeSyncGhost = EmitJccRel32(ms, 0x84);
            Emit(ms, 0x88, 0x15); EmitU32(ms, addrProfDiffIcp);   // mov [addrProfDiffIcp], dl
            int jmpSetStage = EmitJmpRel32(ms);

            int syncGhost = (int)ms.Position;
            Emit(ms, 0x88, 0x15); EmitU32(ms, addrProfDiffGhost); // mov [addrProfDiffGhost], dl

            // 7. Match the original menu transition. The helper itself overwrites ecx immediately.
            int setStage = (int)ms.Position;
            Emit(ms, 0xC7, 0x05); EmitU32(ms, addrLoadStage); EmitU32(ms, 1u);
            Emit(ms, 0xB9); EmitU32(ms, addrMenuMgr);
            Emit(ms, 0xB8); EmitU32(ms, fnBeginMissionLoad);
            Emit(ms, 0xFF, 0xD0);

            int done = (int)ms.Position;
            Emit(ms, 0xC3); // ret

            byte[] code = ms.ToArray();
            PatchRel32(code, jeDone, done);
            PatchRel32(code, jeSetStage, setStage);
            PatchRel32(code, jeSyncGhost, syncGhost);
            PatchRel32(code, jmpSetStage, setStage);
            return code;
        }

    }
}
