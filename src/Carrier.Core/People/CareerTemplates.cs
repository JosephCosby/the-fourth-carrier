using System.Collections.Generic;
using System.Text;
using Carrier.Core.Model;

namespace Carrier.Core.People
{
    /// <summary>
    /// 経歴 = 型 ＋ 穴の値（文は持たない）。入社前の経歴の穴だけを持ち、入社年度・年齢は PersonSpec が持つ。
    /// 新卒（Company1 = −1）は入社時の年齢が EntryAge 以下の人。中途は EntryAge 歳で Company1 に入り、2 社目は前職が 8 年以上のとき。
    /// </summary>
    public struct CareerSpec
    {
        public int Template;      // CareerTemplates.TemplateNames の添字
        public int School;        // Schools の添字
        public int EntryAge;      // 最初の就職の年齢（22〜25）
        public int Company1;      // Companies の添字・新卒は −1
        public int Company2;      // 2 社目・無ければ −1
        public int Years1;        // 2 社あるとき 1 社目の在籍年数
        public int Dept1, Dept2;  // DeptLabels の添字
        public int Role1, Role2;  // Ladder(post) の添字（その会社を辞めるときの役職）
    }

    /// <summary>
    /// 経歴の型と、型の穴に入る架空の会社名・学校名の有限の表（部品）。実在の名と合成しない: 完成した名だけを並べる。
    /// 会社 40・学校 20 の案は実装者が出したもので、PM の承認待ち。実在名の一覧との照合は scratch/dec097/people-seed/p1/orgcheck.py
    /// （上場会社一覧・大学等一覧との完全一致・部分一致で照合する。保証できるのは「その一覧に無い」ことだけ）。
    /// 型の出典: careers-research.md §5（型 1 有報の年表・型 2 新聞の人事欄・型 4 社員紹介・型 5 公式役員ページ。型 3 社外取締役は内部の席に無いので使わない）。
    /// 役職の梯子と部署名は careers-research.md §3 の観察（n が小さい）から取った暫定。
    /// </summary>
    public static class CareerTemplates
    {
        public static readonly string[] TemplateNames = { "有報の年表", "新聞の人事欄", "社員紹介", "役員紹介ページ" };

        public static readonly string[] Companies =
        {
            "青嶺通信", "東雲ネットワーク", "白波テレコム", "緑ヶ丘データ", "瑞穂電送", "朝凪システムズ", "小夜啼通信", "蒼天回線", "千草インフォ", "灯台ネット",
            "北辰電送", "八雲商事", "白樺食品", "雪見運輸", "若葉製作所", "紅葉機械", "月影化学", "風待ち建設", "潮見電機", "霧島精密",
            "笹舟物産", "夕凪工業", "朱鷺ソフト", "銀杏繊維", "雲雀エネルギー", "浅葱マテリアル", "鈴蘭薬品", "水鳥ロジスティクス", "三日月金属", "柊鉄道",
            "萌黄印刷", "茜空航空", "藤波不動産", "椿保険", "桔梗リース", "時雨製紙", "蛍火自動車", "若竹農産", "星月流通", "鶴見造船",
        };

        public static readonly string[] Schools =
        {
            "北嶺大学", "蒼海大学", "白浜大学", "若草大学", "紅梅大学", "緑風大学", "朝霧大学", "瑞雲大学", "千里ヶ丘大学", "雪嶺工科大学",
            "月見野大学", "風花大学", "潮騒大学", "星河大学", "霧ヶ峰大学", "銀嶺大学", "柊ヶ丘大学", "鶴来大学", "紫苑大学", "碧南国際大学",
        };

        // 部署名は careers-research §3 の観察（技術=設備・研究開発・設備企画／営業=法人営業・営業戦略／管理=財務・経理・総務人事・経営企画／支店）に「部」を足した。
        private static readonly string[] SalesDepts = { "営業戦略部", "法人営業部" };
        private static readonly string[] NetworkDepts = { "設備部", "研究開発部", "設備企画部" };
        private static readonly string[] CareDepts = { "支店" };
        private static readonly string[] HrDepts = { "総務人事部" };
        private static readonly string[] FinanceDepts = { "財務部", "経理部" };
        private static readonly string[] LegalDepts = { "経営企画部" };
        private static readonly string[] OtherDepts = { "支店", "経営企画部" };

        public static string[] DeptLabels(DepartmentKind? home)
        {
            if (!home.HasValue) return OtherDepts;
            switch (home.Value)
            {
                case DepartmentKind.Sales: return SalesDepts;
                case DepartmentKind.Network: return NetworkDepts;
                case DepartmentKind.CustomerCare: return CareDepts;
                case DepartmentKind.HumanResources: return HrDepts;
                case DepartmentKind.Finance: return FinanceDepts;
                default: return LegalDepts;
            }
        }

        // 辞めるときの役職の梯子。階級の範囲で選ぶ。担当部長・部長・本部長・支店長は careers-research §2-3・§3 の語。
        private static readonly string[] StaffLadder = { "担当" };
        private static readonly string[] ChiefLadder = { "担当", "課長" };
        private static readonly string[] DirectorLadder = { "課長", "担当部長", "部長" };
        private static readonly string[] ExecLadder = { "担当部長", "部長", "本部長" };

        public static string[] Ladder(OrgPost post)
        {
            switch (post)
            {
                case OrgPost.Staff: return StaffLadder;
                case OrgPost.SectionChief: return ChiefLadder;
                case OrgPost.Director: return DirectorLadder;
                default: return ExecLadder;
            }
        }

        /// <summary>席の階級で選べる型の添字。管理職・役員は有報／新聞／役員ページ、課員・課長は社員紹介／役員ページ（careers-research §5 型 4 の注）。</summary>
        public static int[] AllowedTemplates(OrgPost post)
            => post == OrgPost.Staff || post == OrgPost.SectionChief ? new[] { 2, 3 } : new[] { 0, 1, 3 };

        public static int HireAge(int age, int joinYear) => age - (7 - joinYear);

        /// <summary>入社年度・年齢・経歴の条件違反（空なら良い）。入社年度 1〜7・在籍 0〜6 年・入社時の年齢が 22 歳以上・前職の年数が通る。</summary>
        public static string Check(in CareerSpec c, int age, int joinYear, OrgPost post, DepartmentKind? home)
        {
            if (joinYear < 1 || joinYear > 7) return "入社年度が範囲外";
            int hire = HireAge(age, joinYear);
            if (hire < 22) return "入社時の年齢が 22 歳未満";
            if (c.Template < 0 || c.Template >= TemplateNames.Length) return "型が範囲外";
            if (System.Array.IndexOf(AllowedTemplates(post), c.Template) < 0) return "階級に使えない型";
            if (c.School < 0 || c.School >= Schools.Length) return "学校が範囲外";
            if (c.EntryAge < 22 || c.EntryAge > 25) return "最初の就職の年齢が範囲外";
            string[] ladder = Ladder(post), depts = DeptLabels(home);
            if (hire <= c.EntryAge)
                return c.Company1 == -1 && c.Company2 == -1 ? string.Empty : "新卒に前職がある";
            int prior = hire - c.EntryAge;
            if (c.Company1 < 0 || c.Company1 >= Companies.Length) return "1 社目が範囲外";
            if (c.Dept1 < 0 || c.Dept1 >= depts.Length || c.Role2 < 0 || c.Role2 >= ladder.Length) return "部署・役職が範囲外";
            if (prior < 8) return c.Company2 == -1 ? string.Empty : "前職が短いのに 2 社ある";
            if (c.Company2 < 0 || c.Company2 >= Companies.Length || c.Company2 == c.Company1) return "2 社目が不正";
            if (c.Years1 < 3 || c.Years1 > prior - 3) return "1 社目の年数が不正";
            if (c.Dept2 < 0 || c.Dept2 >= depts.Length || c.Role1 < 0 || c.Role1 > c.Role2) return "2 社目の部署・役職が不正";
            return string.Empty;
        }

        /// <summary>経歴の文（日本語）。画面はこの文を受け取る。型ごとに書式が違い、全型で空にならない。</summary>
        public static string Describe(in PersonSpec p)
        {
            Seat seat = SeatTable.Of(p.Key);
            CareerSpec c = p.Career;
            int birth = OrgProfile.ReferenceCalendarYear - p.Age;
            int hireCal = OrgProfile.ReferenceCalendarYear - (7 - p.JoinYear);
            string name = p.Surname + " " + p.GivenName;
            string cur = Current(seat);
            string[] depts = DeptLabels(seat.Home), ladder = Ladder(seat.Post);
            string school = Schools[c.School];
            bool newGrad = c.Company1 < 0;
            int entry = birth + c.EntryAge;
            bool two = c.Company2 >= 0;
            int leave1 = two ? entry + c.Years1 : hireCal;

            var rows = new List<string>();
            if (!newGrad)
            {
                rows.Add(entry.ToString() + "年 " + Companies[c.Company1] + "入社");
                rows.Add(leave1.ToString() + "年 同社 " + depts[c.Dept1] + " " + ladder[two ? c.Role1 : c.Role2]);
                if (two)
                {
                    rows.Add(leave1.ToString() + "年 " + Companies[c.Company2] + "入社");
                    rows.Add(hireCal.ToString() + "年 同社 " + depts[c.Dept2] + " " + ladder[c.Role2]);
                }
            }
            rows.Add(hireCal.ToString() + "年 当社入社");
            var sb = new StringBuilder();
            switch (c.Template)
            {
                case 0:
                    sb.Append(name).Append("　").Append(birth).Append("年生\n略歴");
                    foreach (string r in rows) sb.Append('\n').Append(r);
                    sb.Append('\n').Append(hireCal).Append("年 当社 ").Append(cur).Append("（現在に至る）");
                    break;
                case 1:
                    sb.Append("【略歴】").Append(name).Append("氏 ").Append(birth).Append("年生。");
                    if (newGrad) sb.Append(school).Append("卒、").Append(hireCal).Append("年当社入社。");
                    else
                    {
                        sb.Append(school).Append("卒、").Append(entry).Append("年").Append(Companies[c.Company1]).Append("入社。");
                        sb.Append(leave1).Append("年同社").Append(depts[c.Dept1]).Append(ladder[two ? c.Role1 : c.Role2]).Append("。");
                        if (two) sb.Append(leave1).Append("年").Append(Companies[c.Company2]).Append("入社。同社").Append(depts[c.Dept2]).Append(ladder[c.Role2]).Append("。");
                        sb.Append(hireCal).Append("年当社入社。");
                    }
                    sb.Append("現在").Append(cur).Append("。");
                    break;
                case 2:
                    sb.Append(name).Append(" / ").Append(cur).Append('\n');
                    sb.Append(p.JoinYear).Append("年度入社・").Append(school).Append("卒");
                    if (!newGrad)
                    {
                        sb.Append("\n前職: ").Append(Companies[c.Company1]).Append("（").Append(depts[c.Dept1]).Append("）");
                        if (two) sb.Append("→").Append(Companies[c.Company2]).Append("（").Append(depts[c.Dept2]).Append("）");
                        sb.Append('・').Append(HireAge(p.Age, p.JoinYear) - c.EntryAge).Append("年");
                    }
                    sb.Append("\n入社〜現在: ").Append(cur).Append("で勤務しています。");
                    break;
                default:
                    sb.Append(cur).Append("　").Append(name).Append("（").Append(birth).Append("年生）");
                    foreach (string r in rows) sb.Append('\n').Append(r);
                    sb.Append('\n').Append(hireCal).Append("年 当社 ").Append(cur).Append("（現在に至る）");
                    break;
            }
            return sb.ToString();
        }

        private static string Current(in Seat s)
        {
            var parts = new List<string>();
            string dept = SeatTable.DeptName(s.Dept);
            if (dept.Length > 0) parts.Add(dept);
            if (!string.IsNullOrEmpty(s.Section)) parts.Add(s.Section);
            if (!string.IsNullOrEmpty(s.Role)) parts.Add(s.Role);
            return parts.Count == 0 ? "当社" : string.Join(" ", parts);
        }
    }
}
