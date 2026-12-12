using Carrier.Core.Model;

namespace Carrier.Core.People
{
    /// <summary>
    /// 席の表（部品の表）。生成: scratch/dec097/people-seed/p1/gen_seats.py が people.json・MemberRoster.g.cs・PersonRoster.cs と照合して書く。
    /// 並びは不変（追加は末尾のみ）。personKey は 役員席 = 役員 Id（1〜7）、名簿の席 = 101 から並び順に採番。
    /// 役員 = GovernanceBootstrap の部署 1〜6 の部長と 7 の企画法務の執行役員。
    /// 名簿の席 = people.json の members 56 ＋ named のうち固定でなく使い手のある 13。固定 4 人（朝倉・榎本・水野・議長の久世）と circ-a/b/c は席にしない。役員席 1〜7 は Core の役職そのもの（画面では 1〜6 が takase・nishimura・hara・tanabe・kobayashi・seo）。
    /// 末尾に足した 2 席（170 outside-director-1・171 executive-sales）は、Core の役員席に無い役どころ（取締役会の独立社外取締役・営業部の執行役員）を画面の人に結ぶ席。OrgProfile に社外取締役の行は無いので取締役（社内）の行を当てた。
    /// ono・sakaki は部署が出典に無い（Dept が空）。kuroda の部長代理・seo の室長は部長、sakaki の本部長は執行役員に当てた暫定の対応。
    /// </summary>
    public readonly struct Seat
    {
        public readonly string Key; public readonly int PersonKey; public readonly string Dept; public readonly string Section;
        public readonly string Role; public readonly OrgPost Post; public readonly DepartmentKind? Home;
        public Seat(string key, int personKey, string dept, string section, string role, OrgPost post, DepartmentKind? home)
        { Key = key; PersonKey = personKey; Dept = dept; Section = section; Role = role; Post = post; Home = home; }
    }

    public static class SeatTable
    {
        public const int OfficerSeatCount = 7;
        public const int FirstRosterKey = 101;

        // 市場の席（中途の課長採用の候補・ringi-spec §12.1）。年度 y の j 番目の候補 = market-(3y+j+1)。末尾に 30 席（personKey 172〜201・10 年度分）。
        // 課長の席で Home は持たない（配属先の部署は起案時に決まり、能力・専門性は PeopleGen.Officer が配属先の種類で作る）。生成スクリプトの表には無い
        public const int FirstMarketKey = 172, MarketCandidatesPerYear = 3, MarketYears = 10;

        /// <summary>年度 y（0 始まり）の j 番目（0〜2）の候補の personKey</summary>
        public static int MarketKeyOf(int year, int slot) => FirstMarketKey + MarketCandidatesPerYear * year + slot;

        // 来客の場面（社長室に立つ社外の人・misconduct.md §2）の席。市場の席の後ろに足す（番号は 202 から）。課長の席で Home は持たない。
        public const int FirstOutsideKey = 202;
        public static readonly string[] OutsideKeys = { "visit-bank", "visit-client" };

        private static Seat[] WithMarketSeats(Seat[] core)
        {
            int n = MarketCandidatesPerYear * MarketYears;
            var all = new Seat[core.Length + n + OutsideKeys.Length];
            core.CopyTo(all, 0);
            for (int i = 0; i < n; i++) all[core.Length + i] = new Seat("market-" + (i + 1), FirstMarketKey + i, "", null, "課長", OrgPost.SectionChief, null);
            for (int i = 0; i < OutsideKeys.Length; i++) all[core.Length + n + i] = new Seat(OutsideKeys[i], FirstOutsideKey + i, "", null, "担当", OrgPost.SectionChief, null);
            return all;
        }

        public static readonly Seat[] All = WithMarketSeats(new Seat[]
        {
            new Seat("officer-1", 1, "sales", null, "部長", OrgPost.Director, DepartmentKind.Sales),
            new Seat("officer-2", 2, "network", null, "部長", OrgPost.Director, DepartmentKind.Network),
            new Seat("officer-3", 3, "support", null, "部長", OrgPost.Director, DepartmentKind.CustomerCare),
            new Seat("officer-4", 4, "general", null, "部長", OrgPost.Director, DepartmentKind.HumanResources),
            new Seat("officer-5", 5, "finance", null, "部長", OrgPost.Director, DepartmentKind.Finance),
            new Seat("officer-6", 6, "legal", null, "部長", OrgPost.Director, DepartmentKind.StrategyLegal),
            new Seat("officer-7", 7, "legal", null, "執行役員", OrgPost.ExecutiveOfficer, DepartmentKind.StrategyLegal),
            new Seat("m-planning-staff-1", 101, "planning", null, "社員", OrgPost.Staff, DepartmentKind.Sales),
            new Seat("m-planning-staff-2", 102, "planning", null, "主任", OrgPost.Staff, DepartmentKind.Sales),
            new Seat("m-planning-staff-3", 103, "planning", null, "社員", OrgPost.Staff, DepartmentKind.Sales),
            new Seat("m-planning-staff-4", 104, "planning", null, "社員", OrgPost.Staff, DepartmentKind.Sales),
            new Seat("m-planning-staff-5", 105, "planning", null, "社員", OrgPost.Staff, DepartmentKind.Sales),
            new Seat("m-sales-goods-1", 106, "sales", "商品課", "主任", OrgPost.Staff, DepartmentKind.Sales),
            new Seat("m-sales-goods-2", 107, "sales", "商品課", "社員", OrgPost.Staff, DepartmentKind.Sales),
            new Seat("m-sales-goods-3", 108, "sales", "商品課", "社員", OrgPost.Staff, DepartmentKind.Sales),
            new Seat("m-sales-goods-4", 109, "sales", "商品課", "社員", OrgPost.Staff, DepartmentKind.Sales),
            new Seat("m-sales-goods-5", 110, "sales", "商品課", "社員", OrgPost.Staff, DepartmentKind.Sales),
            new Seat("m-sales-promo-1", 111, "sales", "販売促進課", "販売支援担当", OrgPost.Staff, DepartmentKind.Sales),
            new Seat("m-sales-promo-2", 112, "sales", "販売促進課", "主任", OrgPost.Staff, DepartmentKind.Sales),
            new Seat("m-sales-promo-3", 113, "sales", "販売促進課", "社員", OrgPost.Staff, DepartmentKind.Sales),
            new Seat("m-sales-promo-4", 114, "sales", "販売促進課", "社員", OrgPost.Staff, DepartmentKind.Sales),
            new Seat("m-sales-promo-5", 115, "sales", "販売促進課", "社員", OrgPost.Staff, DepartmentKind.Sales),
            new Seat("m-network-area-1", 116, "network", "地域課", "主任", OrgPost.Staff, DepartmentKind.Network),
            new Seat("m-network-area-2", 117, "network", "地域課", "社員", OrgPost.Staff, DepartmentKind.Network),
            new Seat("m-network-area-3", 118, "network", "地域課", "社員", OrgPost.Staff, DepartmentKind.Network),
            new Seat("m-network-area-4", 119, "network", "地域課", "社員", OrgPost.Staff, DepartmentKind.Network),
            new Seat("m-network-area-5", 120, "network", "地域課", "社員", OrgPost.Staff, DepartmentKind.Network),
            new Seat("m-network-plant-1", 121, "network", "設備課", "保守担当", OrgPost.Staff, DepartmentKind.Network),
            new Seat("m-network-plant-2", 122, "network", "設備課", "主任", OrgPost.Staff, DepartmentKind.Network),
            new Seat("m-network-plant-3", 123, "network", "設備課", "社員", OrgPost.Staff, DepartmentKind.Network),
            new Seat("m-network-plant-4", 124, "network", "設備課", "社員", OrgPost.Staff, DepartmentKind.Network),
            new Seat("m-network-plant-5", 125, "network", "設備課", "社員", OrgPost.Staff, DepartmentKind.Network),
            new Seat("m-network-works-1", 126, "network", "工事課", "主任", OrgPost.Staff, DepartmentKind.Network),
            new Seat("m-network-works-2", 127, "network", "工事課", "社員", OrgPost.Staff, DepartmentKind.Network),
            new Seat("m-network-works-3", 128, "network", "工事課", "社員", OrgPost.Staff, DepartmentKind.Network),
            new Seat("m-network-works-4", 129, "network", "工事課", "社員", OrgPost.Staff, DepartmentKind.Network),
            new Seat("m-network-works-5", 130, "network", "工事課", "社員", OrgPost.Staff, DepartmentKind.Network),
            new Seat("m-network-ops-1", 131, "network", "運用課", "監視担当", OrgPost.Staff, DepartmentKind.Network),
            new Seat("m-network-ops-2", 132, "network", "運用課", "主任", OrgPost.Staff, DepartmentKind.Network),
            new Seat("m-network-ops-3", 133, "network", "運用課", "社員", OrgPost.Staff, DepartmentKind.Network),
            new Seat("m-network-ops-4", 134, "network", "運用課", "社員", OrgPost.Staff, DepartmentKind.Network),
            new Seat("m-network-ops-5", 135, "network", "運用課", "社員", OrgPost.Staff, DepartmentKind.Network),
            new Seat("m-support-area-1", 136, "support", "地域課", "案内担当", OrgPost.Staff, DepartmentKind.CustomerCare),
            new Seat("m-support-area-2", 137, "support", "地域課", "主任", OrgPost.Staff, DepartmentKind.CustomerCare),
            new Seat("m-support-area-3", 138, "support", "地域課", "社員", OrgPost.Staff, DepartmentKind.CustomerCare),
            new Seat("m-support-area-4", 139, "support", "地域課", "社員", OrgPost.Staff, DepartmentKind.CustomerCare),
            new Seat("m-support-area-5", 140, "support", "地域課", "社員", OrgPost.Staff, DepartmentKind.CustomerCare),
            new Seat("m-finance-staff-1", 141, "finance", null, "社員", OrgPost.Staff, DepartmentKind.Finance),
            new Seat("m-finance-staff-2", 142, "finance", null, "主任", OrgPost.Staff, DepartmentKind.Finance),
            new Seat("m-finance-staff-3", 143, "finance", null, "社員", OrgPost.Staff, DepartmentKind.Finance),
            new Seat("m-finance-staff-4", 144, "finance", null, "社員", OrgPost.Staff, DepartmentKind.Finance),
            new Seat("m-finance-staff-5", 145, "finance", null, "社員", OrgPost.Staff, DepartmentKind.Finance),
            new Seat("m-general-staff-1", 146, "general", null, "主任", OrgPost.Staff, DepartmentKind.HumanResources),
            new Seat("m-general-staff-2", 147, "general", null, "社員", OrgPost.Staff, DepartmentKind.HumanResources),
            new Seat("m-general-staff-3", 148, "general", null, "社員", OrgPost.Staff, DepartmentKind.HumanResources),
            new Seat("m-general-staff-4", 149, "general", null, "社員", OrgPost.Staff, DepartmentKind.HumanResources),
            new Seat("m-general-staff-5", 150, "general", null, "社員", OrgPost.Staff, DepartmentKind.HumanResources),
            new Seat("m-legal-staff-1", 151, "legal", null, "主任", OrgPost.Staff, DepartmentKind.StrategyLegal),
            new Seat("m-legal-staff-2", 152, "legal", null, "社員", OrgPost.Staff, DepartmentKind.StrategyLegal),
            new Seat("m-legal-staff-3", 153, "legal", null, "社員", OrgPost.Staff, DepartmentKind.StrategyLegal),
            new Seat("m-legal-staff-4", 154, "legal", null, "社員", OrgPost.Staff, DepartmentKind.StrategyLegal),
            new Seat("m-legal-staff-5", 155, "legal", null, "社員", OrgPost.Staff, DepartmentKind.StrategyLegal),
            new Seat("m-secretary-staff-1", 156, "secretary", null, "社員", OrgPost.Staff, null),
            new Seat("kuroda", 157, "network", null, "部長代理", OrgPost.Director, DepartmentKind.Network),
            new Seat("mori", 158, "sales", "商品課", "課長", OrgPost.SectionChief, DepartmentKind.Sales),
            new Seat("aoki", 159, "network", "地域課", "課長", OrgPost.SectionChief, DepartmentKind.Network),
            new Seat("sato", 160, "sales", "販売促進課", "課長", OrgPost.SectionChief, DepartmentKind.Sales),
            new Seat("ishii", 161, "support", "地域課", "課長", OrgPost.SectionChief, DepartmentKind.CustomerCare),
            new Seat("endo", 162, "network", "設備課", "課長", OrgPost.SectionChief, DepartmentKind.Network),
            new Seat("seo", 163, "legal", null, "室長", OrgPost.Director, DepartmentKind.StrategyLegal),
            new Seat("miura", 164, "secretary", null, "", OrgPost.Staff, null),
            new Seat("onishi", 165, "network", "工事課", "課長", OrgPost.SectionChief, DepartmentKind.Network),
            new Seat("yuzuki", 166, "network", "運用課", "課長", OrgPost.SectionChief, DepartmentKind.Network),
            new Seat("manabe", 167, "network", "運用課", "主任専門員", OrgPost.Staff, DepartmentKind.Network),
            new Seat("ono", 168, "", "設備課", "課長", OrgPost.SectionChief, null),
            new Seat("sakaki", 169, "", null, "事業本部長", OrgPost.ExecutiveOfficer, null),
            new Seat("outside-director-1", 170, "", null, "独立社外取締役", OrgPost.InternalDirector, null),
            new Seat("executive-sales", 171, "sales", null, "執行役員", OrgPost.ExecutiveOfficer, DepartmentKind.Sales),
        });

        // 声の 7 人は課員の別名（MemberRoster.g.cs VoiceKeys）。規程の人（RulesView.People）の鍵 ono・kuroda・sakaki・mori は席の鍵そのもの。
        public static readonly string[,] VoiceAliases =
        {
            { "01", "m-secretary-staff-1" },
            { "02", "m-planning-staff-1" },
            { "03", "m-finance-staff-1" },
            { "04", "m-network-plant-1" },
            { "05", "m-network-ops-1" },
            { "06", "m-sales-promo-1" },
            { "07", "m-support-area-1" },
        };

        public static readonly string[,] DeptNames =
        {
            { "planning", "営業企画部" },
            { "sales", "営業部" },
            { "network", "ネットワーク部" },
            { "support", "顧客対応部" },
            { "finance", "財務部" },
            { "general", "人事総務部" },
            { "legal", "経営企画法務室" },
            { "secretary", "秘書室" },
        };

        public static bool TryByKey(string key, out Seat seat)
        {
            for (int i = 0; i < All.Length; i++) if (All[i].Key == key) { seat = All[i]; return true; }
            seat = default; return false;
        }

        public static bool TryByPersonKey(int personKey, out int index)
        {
            for (int i = 0; i < All.Length; i++) if (All[i].PersonKey == personKey) { index = i; return true; }
            index = -1; return false;
        }

        /// <summary>文字列の鍵 → personKey。席の鍵でなければ ArgumentException。</summary>
        public static int PersonKeyOf(string key)
        {
            if (key != null && TryByKey(key, out Seat s)) return s.PersonKey;
            throw new System.ArgumentException("席の表に無い鍵: " + key);
        }

        /// <summary>personKey → 席。席の表に無ければ ArgumentException（黙って生成しない）。</summary>
        public static Seat Of(int personKey)
        {
            if (TryByPersonKey(personKey, out int i)) return All[i];
            throw new System.ArgumentException("席の表に無い personKey: " + personKey);
        }

        /// <summary>personKey → 課の所属（人事情報の部署・課）。部署が出典に無い席は Dept が空。</summary>
        public static (string Dept, string Section) SectionOf(int personKey) { Seat s = Of(personKey); return (s.Dept, s.Section); }

        /// <summary>声の鍵（"01"〜"07"）→ 席。</summary>
        public static Seat SeatOfVoice(string voiceId)
        {
            for (int i = 0; i < VoiceAliases.GetLength(0); i++)
                if (VoiceAliases[i, 0] == voiceId) { TryByKey(VoiceAliases[i, 1], out Seat s); return s; }
            throw new System.ArgumentException("声の鍵が無い: " + voiceId);
        }

        public static string DeptName(string dept)
        {
            for (int i = 0; i < DeptNames.GetLength(0); i++) if (DeptNames[i, 0] == dept) return DeptNames[i, 1];
            return string.Empty;
        }
    }
}
