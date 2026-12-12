// 生成: scratch/dec097/people-seed/p1/gen_parts.py（手で直さない）。
// 元 SVG は scratch/dec097/immersion/people-sketch/gpt-run/astra-NN-N.svg の 60 件を辞書順に 0〜59。番号は固定（追加は末尾のみ）。
// Sex/Decade/Hair は gpt_assign.py の FACES（人の注記）、FaceWidth10 は compose_people.width_of（顔グループの横幅の 10 倍の整数）、
// HasGlasses は元 SVG の glasses グループが非空か、Usable は compose_people.load_sources が読める元（組の欠けか入れ子の 12 件は偽・render-spike/report.md）。
namespace Carrier.Core.People
{
    public readonly struct PartSource
    {
        public readonly int Index; public readonly string File; public readonly string Sha256;
        public readonly bool Female; public readonly int Decade; public readonly int FaceWidth10;
        public readonly bool HasGlasses; public readonly string Hair; public readonly bool Usable;
        public PartSource(int index, string file, string sha256, bool female, int decade, int faceWidth10, bool hasGlasses, string hair, bool usable)
        { Index = index; File = file; Sha256 = sha256; Female = female; Decade = decade; FaceWidth10 = faceWidth10; HasGlasses = hasGlasses; Hair = hair; Usable = usable; }
    }

    public static class PartSources
    {
        public static readonly PartSource[] All =
        {
            new PartSource(0, "astra-01-1.svg", "ffdf87862ce7cd4cc190b8187670a640f1330ade26f8e5f9bc7627793b4a5a1b", false, 60, 2180, true, "short", true),
            new PartSource(1, "astra-01-2.svg", "2b0b0a9a7eea0e60968fe76a9a55f1d6a9ec2f6475a3a90cf6d872907f56f2d5", false, 60, 2380, false, "short", true),
            new PartSource(2, "astra-01-3.svg", "27d8a85e52aca7f523f231d786eba27421bad9b0a6ce6796abcedfc07dafab45", false, 60, 2050, false, "medium", true),
            new PartSource(3, "astra-01-4.svg", "ab0358e95885ee295f9b066eb00ccfce5a90a10d18cad280531ea20bf7fdccd8", false, 60, 2310, true, "short", true),
            new PartSource(4, "astra-01-5.svg", "ef1af8e04dfcf69e29bee6ac7a08bb20a3e3540fd1e0697b61a4084d88dd2c7c", false, 60, 2200, false, "short", true),
            new PartSource(5, "astra-02-1.svg", "b24db86e73f934a2b8a6c783ad68a115a3027c55f5234efc98167df4c8e78fc1", false, 50, 2320, true, "short", true),
            new PartSource(6, "astra-02-2.svg", "6dbd2348983916af94b7b742cd812bf73654e5caaac92d3c67bd1acc7c0830e6", false, 50, 2100, false, "short", true),
            new PartSource(7, "astra-02-3.svg", "7ea69c5a34b0d2b750ed34fb7dbbc0936f7ba09a01f21aa7934fbe35b95d15f9", false, 50, 2210, false, "medium", true),
            new PartSource(8, "astra-02-4.svg", "3ad6fdc88b8cca8bf84b7a7b7c887c069488a48221480ad69c65f5927f951fc5", false, 50, 2630, true, "short", true),
            new PartSource(9, "astra-02-5.svg", "ffa381cd649f67d8136e9c4c94d2d002942d6383a5badb3ad2d879ae6aa80404", false, 50, 2070, false, "medium", true),
            new PartSource(10, "astra-03-1.svg", "f86689311116ed0a710f6956fba9e8da7fd341cb81fc61b7ca8a9198697bc9fc", true, 60, 2130, false, "short", true),
            new PartSource(11, "astra-03-2.svg", "5ca826b43210e15852a5c71b44c04a5912a21ef6082f8a6889d699ad2411024b", true, 60, 1960, true, "bob", true),
            new PartSource(12, "astra-03-3.svg", "36e51e8cf625b133f7ec85b01457c566ababdb7be44a6e0c2ec06324dadbd43d", true, 60, 2000, false, "short", true),
            new PartSource(13, "astra-03-4.svg", "d199da8c099ff124978d669b63135b570763749ba6837e3d349ac0452497a946", true, 60, 2020, false, "short", false),
            new PartSource(14, "astra-03-5.svg", "36180b3f2e6faf19dbc8a4370afd7251f1e3dec944dceb9048e80d02c93f132a", true, 60, 2100, false, "long", false),
            new PartSource(15, "astra-04-1.svg", "957f43ad8d5ca60da211b1843d3aa13d3ccddfed21fbd6d6d41e4f0e1379f96b", false, 40, 2230, false, "medium", true),
            new PartSource(16, "astra-04-2.svg", "7bf46ba61bde296922a2b26254bc07c6d684e0a324ce947e4d819ed2e18234b1", false, 40, 2320, true, "short", true),
            new PartSource(17, "astra-04-3.svg", "976b972e9ba6896f94cd0dc9a6cf2d10ffc48c045b4c76cf047eb2db218a5b95", false, 40, 2110, false, "short", true),
            new PartSource(18, "astra-04-4.svg", "e956457fafe60524ad781070ffb8f99a1c1ed98e88147fd40a6bead7c4768b8f", false, 40, 2270, false, "bald", true),
            new PartSource(19, "astra-04-5.svg", "99598df281c0d2ef6b1f4e00ed1573bbde5143aca06efb14eb8ebf9fe1cd3f5d", false, 40, 2150, false, "medium", true),
            new PartSource(20, "astra-05-1.svg", "036f12e27fe88aa7848a3740c1cca3f14afad3b45b9eb6a1db0597377da319e1", true, 50, 1940, false, "short", false),
            new PartSource(21, "astra-05-2.svg", "eee8ee1575de39164b07d95a54b4ae3edd9831557727b7a6c2edaf38cb48437f", true, 50, 2160, true, "ponytail", true),
            new PartSource(22, "astra-05-3.svg", "0cdbc79240b6272012311f34d2e9962e39350ba0bf0b2f73f6d9152050c0c10a", true, 50, 1990, false, "short", false),
            new PartSource(23, "astra-05-4.svg", "ce3d54539e79728bc16e1d6d41d0acb84a623829a43f9ed4f6ff0d14d7a8b265", true, 50, 1920, false, "bob", true),
            new PartSource(24, "astra-05-5.svg", "49a1625d176eb3601d2bc6103788762ee6ec12753b12d9b674240ae4a1dd3dae", true, 50, 1920, false, "long", true),
            new PartSource(25, "astra-06-1.svg", "3d3d7d8ea5d1fd5406ba3e3d64de308b765e02b64bb04e49a6efb6c5e85d635e", false, 30, 2300, false, "short", true),
            new PartSource(26, "astra-06-2.svg", "2be53de3f5a5eb8d6fcb1f6777fc8c52e97d40a4bef4ecfb6248eb9e1d8acf3e", false, 30, 2140, true, "short", true),
            new PartSource(27, "astra-06-3.svg", "be517437f0a6f9fa92588735ac14a15c872264d265e9e6bd159695ab22e325bb", false, 30, 2120, false, "medium", true),
            new PartSource(28, "astra-06-4.svg", "63e5d1aa1b5460165236d781c669715b19ec4cc10115af3e2dfc0420d8d67b89", false, 30, 2400, true, "short", true),
            new PartSource(29, "astra-06-5.svg", "c2f40999fc8d0d1ca516be7fcd3002fe18de68605aad6ab65552a64bc495bbc7", false, 30, 1990, false, "medium", true),
            new PartSource(30, "astra-07-1.svg", "cc0950ef2da87e54eb7651292c8f919aa844327cb3d715c94968581af1cf1f6c", true, 40, 1990, false, "bob", true),
            new PartSource(31, "astra-07-2.svg", "a980a30fd9d1e6e4c8d2e26352a15715a9f276cf20979216f7dd19a4ca8d2f1d", true, 40, 2120, false, "updo", true),
            new PartSource(32, "astra-07-3.svg", "850695efec0f0bec7436ca99a4d2018b2dc83a67fdec72262463261838539335", true, 40, 2100, true, "long", true),
            new PartSource(33, "astra-07-4.svg", "af122436f46665f9d0f56ef56991405082a28a0cdf8f65947957861a38d975bb", true, 40, 1940, false, "short", true),
            new PartSource(34, "astra-07-5.svg", "4504cb0b9514e8229afccaebf09c8700942b9ea6a65dd958fb97b60ad79788f9", true, 40, 1940, false, "medium", true),
            new PartSource(35, "astra-08-1.svg", "b3fd35dbea0029ac3f75cd1b5e9e6dfbfed909b70abb96bf4ae3279a20835810", false, 20, 2210, false, "medium", true),
            new PartSource(36, "astra-08-2.svg", "e6aada82afa7ebe607bf5ddd877682c83e1e5131f81f007204a079e79c840b8a", false, 20, 2170, false, "medium", true),
            new PartSource(37, "astra-08-3.svg", "001871892258482a3f56559aedc927e6cce30c2a96873ab097475f44baa3c216", false, 20, 2050, true, "medium", true),
            new PartSource(38, "astra-08-4.svg", "fcaddaa0aad76ab38e3a20eefcf348b0345d0f738a2511c9ced156368ed1cf2b", false, 20, 1980, false, "medium", true),
            new PartSource(39, "astra-08-5.svg", "34e3a3808d805bd0593614c3a5df29c43b5da62f5c5605bdf3f72265424a0347", false, 20, 2170, false, "short", true),
            new PartSource(40, "astra-09-1.svg", "e1164e7698bbfe2b737bcd5a7d809e75a519fec77fc7b5bf5ed0d777115ad7d9", true, 30, 1930, false, "bob", true),
            new PartSource(41, "astra-09-2.svg", "61c9e16c76122146c752c5880335351ff637ddd58faea3b90a7c6f7d3470348a", true, 30, 2110, false, "ponytail", false),
            new PartSource(42, "astra-09-3.svg", "70774530499d97149699133d7018b9ecb7fe6835251d291d5b3931a282b42947", true, 30, 1940, false, "long", false),
            new PartSource(43, "astra-09-4.svg", "386975a480a6ccfd369e56cc411517c157fbb6710c7eda07eb0946a166181a10", true, 30, 2040, true, "ponytail", true),
            new PartSource(44, "astra-09-5.svg", "21ee20714083ea47ba213af41ccb71e2628e82c6d6a474cedf9601ee4f703280", true, 30, 2010, false, "short", true),
            new PartSource(45, "astra-10-1.svg", "24b12a0a8a80afe1fb28c30d6ceab766f4079d7247213a9007d4d0557c109a76", false, 20, 2230, false, "short", true),
            new PartSource(46, "astra-10-2.svg", "fef109df6260923790955b973863b8f5f9fc2187092453aa0a094f974e584e6e", false, 20, 2190, false, "medium", false),
            new PartSource(47, "astra-10-3.svg", "b0412b149b16809e6b968cf791333cbd20df9222710d1aedd199d01d5af433fb", false, 20, 2130, true, "short", true),
            new PartSource(48, "astra-10-4.svg", "2fbcbccc232ea33f5ddf6dbe35af1a941100b8b25ed3e3d14dafa36171c88f55", false, 20, 2280, false, "short", true),
            new PartSource(49, "astra-10-5.svg", "433094eed9d42831226881e9ee25f63190be4d7cd15111a2d413920f21a64cac", false, 20, 2070, false, "medium", true),
            new PartSource(50, "astra-11-1.svg", "24b844fa5c2aa0ef78d390a7e56c489e005896f8150d459a93af4da6c27b4e58", true, 20, 2120, false, "medium", false),
            new PartSource(51, "astra-11-2.svg", "06db1d7ab06a914b7fb5522ce9c6780d63a044ce0e2fa9db8317b46a28874376", true, 20, 1960, false, "bob", false),
            new PartSource(52, "astra-11-3.svg", "738d18616568741c321d87822fc7b9c148adcadb7e273d7e05029c1dae92c8d9", true, 20, 2070, false, "ponytail", true),
            new PartSource(53, "astra-11-4.svg", "319c44c1e5b979fd7c18a9316bdf30531791f41bd4856a4313a072a85e8db88b", true, 20, 1930, false, "long", true),
            new PartSource(54, "astra-11-5.svg", "5eda234f943891d30cfeb7a9a1d35b6cda5007714f2322868e22d066080816c4", true, 20, 2070, false, "updo", true),
            new PartSource(55, "astra-12-1.svg", "d0a08c825c5c82084e28afb9f3f69a1fc075f6043c4c134a12f3f3b6be2d6566", true, 20, 2050, false, "bob", true),
            new PartSource(56, "astra-12-2.svg", "44cfb0ecdfdccb55b78f5861be25d5a81ee9588ee5122927306548661a101b77", true, 20, 2100, false, "ponytail", false),
            new PartSource(57, "astra-12-3.svg", "594d6faa6778b1045246901da616dbc3d30d69004a2fcc568748199c675a7246", true, 20, 2040, true, "ponytail", false),
            new PartSource(58, "astra-12-4.svg", "e71282f4eec39d9824e6545961fc042af7f7bb9930d49e873b364dbc6e8a334e", true, 20, 1960, false, "bob", true),
            new PartSource(59, "astra-12-5.svg", "431ceb09e6d38563e70346d66cc0da6f5006866dbb303bf7f48dd67fe37bcd64", true, 20, 1790, false, "long", false),
        };
    }
}
