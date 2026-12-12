namespace Carrier.Core.People
{
    /// <summary>役員席の能力 5 値の固定表。結んだ席は能力 5 値だけが固定表の値になり、氏名・経歴・絵は生成する。</summary>
    public readonly struct FixedLinkEntry
    {
        public readonly int PersonKey;
        public readonly int Analysis, Execution, Coordination, Management, Listening;
        public FixedLinkEntry(int personKey, int analysis, int execution, int coordination, int management, int listening)
        { PersonKey = personKey; Analysis = analysis; Execution = execution; Coordination = coordination; Management = management; Listening = listening; }
    }

    public static class FixedLinks
    {
        // 能力 5 値（分析・実行・調整・管理・傾聴）は PolicyRunCheck の釣り合いを変えないため、旧 PersonRoster の固定人物の値のまま。
        // 役員 6（企画法務の部長）・7（企画法務の執行役員）は能力も生成。
        public static readonly FixedLinkEntry[] All =
        {
            new FixedLinkEntry(1, 72, 68, 80, 62, 70),
            new FixedLinkEntry(2, 85, 60, 58, 72, 55),
            new FixedLinkEntry(3, 66, 72, 74, 70, 84),
            new FixedLinkEntry(4, 64, 70, 76, 68, 82),
            new FixedLinkEntry(5, 88, 52, 60, 74, 58),
        };

        public static bool TryGet(int personKey, out FixedLinkEntry link)
        {
            for (int i = 0; i < All.Length; i++) if (All[i].PersonKey == personKey) { link = All[i]; return true; }
            link = default; return false;
        }
    }
}
