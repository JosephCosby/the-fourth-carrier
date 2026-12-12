public static class HrCandidates
{
    public static readonly CandidateData[] Candidates =
    {
        new("onishi", L.T("人物評：決断が早い"), L.T("管理職 M3"), L.T("工事課長"), L.T("工事課内の決裁"),
            new[] { 78, 74, 58 }, 2, 1, L.T("工事完了 2件"), L.T("引継ぎ遅延 1件"), L.T("工事課長のポストが空く。"), L.T("工事案件の引継ぎ体制を確認。")),
        new("yuzuki", L.T("人物評：対話を重ねる"), L.T("管理職 M3"), L.T("運用課長"), L.T("運用課内の決裁"),
            new[] { 68, 77, 86 }, 3, 0, L.T("部門横断案件 2件"), L.T("期限内完了"), L.T("運用課長のポストが空く。"), L.T("日常運用の代行体制を確認。")),
        new("manabe", L.T("人物評：検証を欠かさない"), L.T("専門職 S3"), L.T("主任専門員"), L.T("専決権なし"),
            new[] { 61, 91, 63 }, 2, 0, L.T("障害改善 1件"), L.T("予算内完了"), L.T("専門職から管理職へ転換。"), L.T("障害改善の実務を引き継ぐ。"))
    };

    public sealed class CandidateData
    {
        public string Name => PersonRoster.NameOf(Portrait);
        public readonly string Portrait;
        public readonly string Trait;
        public readonly string Course;
        public readonly string Post;
        public readonly string Authority;
        public readonly int[] Skills;
        public readonly int Good;
        public readonly int Warn;
        public readonly string RecordOne;
        public readonly string RecordTwo;
        public readonly string Impact;
        public readonly string Caution;

        public CandidateData(string portrait, string trait, string course, string post, string authority,
            int[] skills, int good, int warn, string recordOne, string recordTwo, string impact, string caution)
        {
            Portrait = portrait;
            Trait = trait;
            Course = course;
            Post = post;
            Authority = authority;
            Skills = skills;
            Good = good;
            Warn = warn;
            RecordOne = recordOne;
            RecordTwo = recordTwo;
            Impact = impact;
            Caution = caution;
        }
    }
}
