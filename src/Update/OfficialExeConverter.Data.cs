namespace ConflictZoneLaunchCN
{
    internal static partial class OfficialExeConverter
    {
        const int OfficialPackedSize = 4311969;
        const uint ImageBase = 0x00400000u;
        const uint TeaDelta = 0x9E3779B9u;
        const uint TeaK0 = 0xB94CF3F9u;
        const uint TeaK1 = 0x2DD197E2u;
        const uint TeaK2 = 0x20468ACEu;
        const uint TeaK3 = 0x99B23146u;
        const uint KeySeed = TeaK0;
        const string HeaderSignature = "Safedisc2Cleaner (c) bOOls eYe, waste_me & r!sc boolseye.cjb.net";

        static readonly uint[] ImportKeys =
        {
            0x8E7C840Fu, 0x91987A1Cu, 0xACC83E0Du, 0x32EC9D84u, 0xAEAAF8EBu
        };

        struct Op
        {
            public readonly byte Code;
            public readonly uint Imm;

            public Op(int code, uint imm)
            {
                Code = (byte)code;
                Imm = imm;
            }
        }

        // Two 32-bit entry transforms used by the SafeDisc section stream cipher.
        static readonly Op[] Transform1 =
        {
            new Op(0, 0x6A0B2814u), new Op(4, 0x00000007u), new Op(1, 0x75AC0E54u),
            new Op(0, 0x3BFB1EA2u), new Op(3, 0x00000017u), new Op(0, 0x53BD46A4u),
            new Op(4, 0x0000001Cu), new Op(1, 0x56E76CDAu), new Op(1, 0x41C15D84u),
            new Op(0, 0x5938318Du), new Op(3, 0x00000015u), new Op(3, 0x00000000u),
            new Op(3, 0x0000000Cu), new Op(0, 0x68E56104u), new Op(3, 0x00000017u),
            new Op(3, 0x00000011u), new Op(0, 0x05FB66FCu), new Op(3, 0x00000005u),
            new Op(3, 0x00000007u), new Op(3, 0x00000003u), new Op(1, 0x49AD7E63u),
            new Op(2, 0x087D1627u), new Op(1, 0x5BBE386Bu), new Op(3, 0x00000018u)
        };

        static readonly Op[] Transform2 =
        {
            new Op(6, 0x00000000u), new Op(7, 0x00000000u), new Op(5, 0x00000000u),
            new Op(1, 0x08827007u), new Op(7, 0x00000000u), new Op(3, 0x00000006u),
            new Op(2, 0x78F651C0u), new Op(5, 0x00000000u), new Op(4, 0x00000007u),
            new Op(5, 0x00000000u), new Op(3, 0x00000016u), new Op(5, 0x00000000u),
            new Op(2, 0x140538ABu), new Op(2, 0x765453BDu), new Op(3, 0x0000000Bu),
            new Op(3, 0x00000007u), new Op(1, 0x68015578u), new Op(3, 0x00000004u),
            new Op(3, 0x0000000Du), new Op(2, 0x517C6E35u), new Op(6, 0x00000000u),
            new Op(5, 0x00000000u), new Op(4, 0x0000001Cu), new Op(7, 0x00000000u),
            new Op(4, 0x00000003u), new Op(6, 0x00000000u), new Op(7, 0x00000000u),
            new Op(7, 0x00000000u), new Op(0, 0x0A656DFDu), new Op(5, 0x00000000u),
            new Op(1, 0x74D349ADu), new Op(0, 0x42DB0E92u), new Op(1, 0x386B6783u),
            new Op(7, 0x00000000u)
        };

        // Two deterministic obfuscated arithmetic functions used to choose API call fixups.
        static readonly Op[] Selector1 =
        {
            new Op(1, 0x4D7175DAu), new Op(1, 0x409B4DC0u), new Op(0, 0x30E83F81u),
            new Op(4, 0x0000001Au), new Op(1, 0x6A3E08D4u), new Op(2, 0x326261ADu),
            new Op(5, 0x00000000u), new Op(2, 0x245F5CFDu), new Op(6, 0x00000000u),
            new Op(5, 0x00000000u), new Op(0, 0x73307A11u), new Op(0, 0x741E1966u),
            new Op(6, 0x00000000u), new Op(1, 0x255D34CBu), new Op(0, 0x56711DC7u),
            new Op(7, 0x00000000u), new Op(0, 0x070A0844u), new Op(6, 0x00000000u),
            new Op(1, 0x34475033u), new Op(2, 0x5A595008u), new Op(2, 0x4D906BE0u),
            new Op(5, 0x00000000u), new Op(7, 0x00000000u), new Op(2, 0x0C9451B3u),
            new Op(3, 0x00000003u), new Op(0, 0x34032AC5u), new Op(6, 0x00000000u),
            new Op(5, 0x00000000u), new Op(3, 0x00000011u), new Op(6, 0x00000000u),
            new Op(1, 0x73D03643u), new Op(4, 0x00000007u), new Op(3, 0x00000011u),
            new Op(0, 0x36344CFCu), new Op(5, 0x00000000u), new Op(6, 0x00000000u),
            new Op(6, 0x00000000u), new Op(0, 0x363E06CEu), new Op(0, 0x781C2DEEu),
            new Op(7, 0x00000000u), new Op(4, 0x0000000Au), new Op(4, 0x00000004u),
            new Op(5, 0x00000000u), new Op(3, 0x00000015u), new Op(7, 0x00000000u),
            new Op(1, 0x4CFE7B58u), new Op(3, 0x00000003u), new Op(3, 0x0000000Bu),
            new Op(4, 0x00000006u), new Op(2, 0x20214D3Cu), new Op(0, 0x53A04E71u),
            new Op(6, 0x00000000u), new Op(7, 0x00000000u)
        };

        static readonly Op[] Selector2 =
        {
            new Op(0, 0x4D7175DAu), new Op(1, 0x409B4DC0u), new Op(2, 0x683E68A0u),
            new Op(2, 0x319C799Au), new Op(2, 0x56A60D75u), new Op(1, 0x326261ADu),
            new Op(2, 0x2367086Du), new Op(0, 0x08C41776u), new Op(0, 0x7BF234D4u),
            new Op(4, 0x00000013u), new Op(1, 0x741E1966u), new Op(4, 0x00000000u),
            new Op(0, 0x56711DC7u), new Op(4, 0x00000005u), new Op(3, 0x00000004u),
            new Op(2, 0x4A5735D0u), new Op(2, 0x2F5D2989u), new Op(2, 0x34475033u),
            new Op(3, 0x00000008u), new Op(4, 0x00000000u), new Op(1, 0x7A6B693Eu),
            new Op(4, 0x0000000Fu), new Op(4, 0x00000013u), new Op(1, 0x21F67863u),
            new Op(2, 0x34032AC5u), new Op(0, 0x49255C8Eu), new Op(3, 0x00000006u),
            new Op(4, 0x00000011u), new Op(1, 0x39562CD0u), new Op(1, 0x73D03643u),
            new Op(3, 0x00000007u), new Op(2, 0x60300273u), new Op(4, 0x0000001Cu),
            new Op(3, 0x00000016u), new Op(3, 0x0000000Eu), new Op(1, 0x781C2DEEu),
            new Op(3, 0x00000008u), new Op(4, 0x00000004u), new Op(1, 0x09F00232u),
            new Op(1, 0x19930C28u)
        };

        // Static SafeDisc API jump-table metadata for this official v1.5 build.
        // Pairs are (end RVA of call site, target FirstThunk RVA).
        static readonly uint[] StxtPatchTable =
        {
                        0x00038849u, 0x00D3E4FCu, 0x002253F4u, 0x00D3E510u,
            0x0027EE69u, 0x00D3E65Cu, 0x000F7699u, 0x00D3E430u,
            0x00046BD9u, 0x00D3E4FCu, 0x0012561Cu, 0x00D3E4FCu,
            0x0028B583u, 0x00D3E510u, 0x00174782u, 0x00D3E42Cu,
            0x00246278u, 0x00D3DEACu, 0x001ECDBAu, 0x00D3E42Cu,
            0x0028A90Bu, 0x00D3E490u, 0x0012274Au, 0x00D3E698u,
            0x00164B3Fu, 0x00D3E430u, 0x00168C27u, 0x00D3E42Cu,
            0x00117BE7u, 0x00D3E42Cu, 0x00204C41u, 0x00D3E530u,
            0x000920BCu, 0x00D3E490u, 0x00201D23u, 0x00D3E42Cu,
            0x0016B1A3u, 0x00D3E42Cu, 0x00146055u, 0x00D3E42Cu,
            0x000284E5u, 0x00D3DE94u, 0x0021A570u, 0x00D3E42Cu,
            0x0022B45Du, 0x00D3E42Cu, 0x0019FB3Bu, 0x00D3E500u,
            0x001729F1u, 0x00D3E438u, 0x000997AEu, 0x00D3E490u,
            0x000F6313u, 0x00D3E530u, 0x001B766Au, 0x00D3E4ECu,
            0x00096B99u, 0x00D3E69Cu, 0x00172534u, 0x00D3E42Cu,
            0x0008867Bu, 0x00D3DCC8u, 0x0015842Fu, 0x00D3E510u,
            0x0008C778u, 0x00D3E4E0u, 0x000A2530u, 0x00D3E490u,
            0x001B28D0u, 0x00D3E500u, 0x0008D7BAu, 0x00D3E664u,
            0x000FDD5Bu, 0x00D3E430u, 0x00250BFEu, 0x00D3E534u,
            0x000283ACu, 0x00D3DE94u, 0x00106329u, 0x00D3E4ECu,
            0x00161518u, 0x00D3E438u, 0x000267A5u, 0x00D3E4E4u,
            0x00209AF0u, 0x00D3E4FCu, 0x0021C5E3u, 0x00D3E42Cu,
            0x0029485Du, 0x00D3DE94u, 0x000DEA3Du, 0x00D3E42Cu,
            0x00164B62u, 0x00D3E490u, 0x0019A29Cu, 0x00D3E500u,
            0x00223DF4u, 0x00D3E42Cu, 0x0015D3CBu, 0x00D3DE84u,
            0x00205E63u, 0x00D3E42Cu, 0x001B85E3u, 0x00D3E500u,
            0x000B0878u, 0x00D3E430u, 0x0009A44Bu, 0x00D3E424u,
            0x002134FDu, 0x00D3E4FCu, 0x001B27F6u, 0x00D3E500u,
            0x0003A3F9u, 0x00D3E4FCu, 0x002AAD21u, 0x00D3E408u,
            0x00032B69u, 0x00D3E524u, 0x0014DF62u, 0x00D3E42Cu,
            0x000E9BD4u, 0x00D3E42Cu, 0x0014CF10u, 0x00D3E42Cu,
            0x00161A9Fu, 0x00D3E42Cu, 0x000956D4u, 0x00D3E430u,
            0x000E6FE4u, 0x00D3E420u, 0x00293A1Bu, 0x00D3E3F4u,
            0x00126C95u, 0x00D3E42Cu, 0x00213918u, 0x00D3E4FCu,
            0x0028B00Cu, 0x00D3E420u, 0x00174EB0u, 0x00D3E530u,
            0x000DCC6Cu, 0x00D3E510u, 0x00095B53u, 0x00D3E490u,
            0x00135ADEu, 0x00D3E490u, 0x0029A49Au, 0x00D3E4B0u,
            0x0017CAB5u, 0x00D3E42Cu, 0x00181186u, 0x00D3E510u,
            0x0021C9B1u, 0x00D3E510u, 0x0020EAC9u, 0x00D3E42Cu,
            0x0003BA6Bu, 0x00D3E4FCu, 0x000DCCA4u, 0x00D3E430u,
            0x00030DE6u, 0x00D3DCD4u, 0x001F9195u, 0x00D3E510u,
            0x0016813Fu, 0x00D3E430u, 0x0028BCFBu, 0x00D3E42Cu,
            0x00161874u, 0x00D3E430u, 0x0014F6F5u, 0x00D3E42Cu,
            0x0016196Eu, 0x00D3E430u, 0x00229600u, 0x00D3E42Cu,
            0x0026E63Cu, 0x00D3E42Cu, 0x00210833u, 0x00D3E430u,
            0x000A7A1Du, 0x00D3E424u, 0x00246D58u, 0x00D3E4E4u,
            0x00172942u, 0x00D3E42Cu, 0x0019C8DDu, 0x00D3E500u,
            0x00159B50u, 0x00D3E42Cu, 0x0028B906u, 0x00D3E430u,
            0x00167B63u, 0x00D3E430u, 0x00179660u, 0x00D3E510u,
            0x0012DAAFu, 0x00D3E430u, 0x00027EDAu, 0x00D3E4FCu,
            0x001B3984u, 0x00D3E4E0u, 0x000DCD10u, 0x00D3E510u,
            0x0015F44Eu, 0x00D3E490u, 0x0012CFE3u, 0x00D3E510u,
            0x0010623Bu, 0x00D3DEA8u, 0x000F8D36u, 0x00D3E698u,
            0x0023E699u, 0x00D3DEE4u, 0x00093305u, 0x00D3E42Cu,
            0x00168418u, 0x00D3E42Cu, 0x00229BF7u, 0x00D3E430u,
            0x0004F171u, 0x00D3E4FCu, 0x000B4394u, 0x00D3E430u,
            0x000994ACu, 0x00D3E42Cu, 0x001AA6FDu, 0x00D3E42Cu,
            0x002222B2u, 0x00D3E42Cu, 0x000E026Fu, 0x00D3E42Cu,
            0x0028C38Fu, 0x00D3E490u, 0x0016481Cu, 0x00D3E490u,
            0x001E23CDu, 0x00D3E4FCu, 0x000CE70Fu, 0x00D3E4E4u,
            0x00227DFBu, 0x00D3E42Cu, 0x001E0975u, 0x00D3E41Cu,
            0x0028C37Au, 0x00D3E490u, 0x00174A51u, 0x00D3E530u,
            0x000E9B91u, 0x00D3E42Cu, 0x0011AC43u, 0x00D3E530u,
            0x000DCC54u, 0x00D3E490u
        };
    }
}
