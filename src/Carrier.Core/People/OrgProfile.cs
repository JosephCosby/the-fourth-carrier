namespace Carrier.Core.People
{
    /// <summary>人の役職（係長級は使わない）。出典 = scratch/dec097/people-seed/orgstats-research.md §7・§9。</summary>
    public enum OrgPost { Staff, SectionChief, Director, ExecutiveOfficer, InternalDirector }

    /// <summary>
    /// 役職ごとの年齢と女性比率の表。年齢は 下限〜上限 に切った正規分布（中心 = 平均・標準偏差 = (上限−下限)/4）。
    /// Provisional の行は出典に無い欄を発注書の規則で埋めた行で、Basis に欄ごとの根拠を書く。
    /// </summary>
    public readonly struct OrgProfileRow
    {
        public readonly OrgPost Post;
        public readonly int AgeLow, AgeHigh;
        /// <summary>中心（平均年齢）の 10 倍。</summary>
        public readonly int AgeCenter10;
        public readonly int FemalePermille;
        public readonly bool Provisional;
        public readonly string Basis;
        public OrgProfileRow(OrgPost post, int ageLow, int ageHigh, int ageCenter10, int femalePermille, bool provisional, string basis)
        { Post = post; AgeLow = ageLow; AgeHigh = ageHigh; AgeCenter10 = ageCenter10; FemalePermille = femalePermille; Provisional = provisional; Basis = basis; }

        /// <summary>標準偏差の 10 倍。</summary>
        public int AgeSd10 => (AgeHigh - AgeLow) * 10 / 4;
    }

    public static class OrgProfile
    {
        /// <summary>年齢の基準時点（年度 7 の開始）の暦年。実行時の日付は使わない。</summary>
        public const int ReferenceCalendarYear = 2026;

        public static readonly OrgProfileRow[] Rows =
        {
            new OrgProfileRow(OrgPost.Staff, 22, 64, 418, 299, true,
                "下限 22=学校教育法の修業年限による大卒の入社年齢(制度)・上限 64=高年齢者雇用安定法の 65 歳までの雇用確保(制度)・中心 41.8=orgstats §7/§1-1・女性 29.9=orgstats §9-1(情報通信業の雇用者全体・全規模=1000 人以上に絞れていない)"),
            new OrgProfileRow(OrgPost.SectionChief, 30, 64, 495, 113, true,
                "下限 30・中心 49.5=orgstats §7・女性 11.3=§3-1 の 1000 人以上の幅 10.5〜12.1 の中央・上限 64=高年齢者雇用安定法(制度)"),
            new OrgProfileRow(OrgPost.Director, 35, 64, 531, 56, true,
                "下限 35・中心 53.1=orgstats §7・女性 5.6=§3-1 の 1000 人以上の幅 4.8〜6.3 の中央・上限 64=高年齢者雇用安定法(制度。部長級に 65 歳以上も残る事実は §7 にあるが 64 で切る)"),
            new OrgProfileRow(OrgPost.ExecutiveOfficer, 38, 64, 567, 63, true,
                "下限 38=課長 30 と取締役 40 の間(暫定)・中心 56.7=部長 53.1 と取締役 60.2 の中間(暫定)・上限 64=高年齢者雇用安定法(制度)・女性 6.3=orgstats §9-2(内閣府 令和 4 年・情報通信業・プライム)。年齢は専用の出典が無い"),
            new OrgProfileRow(OrgPost.InternalDirector, 40, 69, 602, 37, false,
                "下限 40・上限 69・中心 60.2=orgstats §7(§4-1)・女性 3.7=§3-3(上場社内役員)"),
        };

        public static OrgProfileRow Of(OrgPost post)
        {
            for (int i = 0; i < Rows.Length; i++) if (Rows[i].Post == post) return Rows[i];
            throw new System.ArgumentOutOfRangeException(nameof(post));
        }
    }
}
