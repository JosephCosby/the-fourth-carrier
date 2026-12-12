using System.Collections.Generic;
using Carrier.Core.Model;

// 人物評（ringi-spec §12.4 の起案者欄「人物評最大 3 枚」・個人詳細）。性格の生値は出さず、Core の計算に効く性格の端だけを短い言葉にする。
// 境界（70 以上・30 以下）は仕様が未定（ringi-spec 1351 行）なので、§2.4 の歪みの抽選の境界（楽観・忠誠 70 以上）に揃えた。並びは下の表の順で、先頭から 3 つまで。
public static class PersonTraits
{
    private const int High = 70;
    private const int Low = 30;

    // 言葉と、効く Core の式（コードから読めない根拠）
    public static List<string> Labels(OfficerState o)
    {
        var labels = new List<string>();
        if (o.Optimism >= High) labels.Add(L.T("見込みが楽観的"));         // §2.4 楽観の偏り・歪みの抽選 50%
        if (o.Loyalty >= High) labels.Add(L.T("方針に合わせがち"));            // §2.4 b の 忠誠×方針圧
        if (o.Diligence <= Low) labels.Add(L.T("書類の誤りが多い"));        // §6.4 p_書面誤り の 0.08(100−几帳面さ)
        else if (o.Diligence >= High) labels.Add(L.T("書類が正確"));
        // §6.2 訂正の提出期 H＝2×正直さ＋慎重−野心（HiddenError.CorrectionOffset: 150 以上は発見期内・50 未満は 2 期後）
        var h = 2 * o.Honesty + o.Caution - o.Ambition;
        if (h >= 150) labels.Add(L.T("誤りをすぐ申し出る"));
        else if (h < 50) labels.Add(L.T("申し出が遅れがち"));
        if (o.Caution >= High) labels.Add(L.T("専決は慎重"));               // §5.1 承認の線＝4c−2a−l
        if (labels.Count > 3) labels.RemoveRange(3, labels.Count - 3);
        return labels;
    }

    // 人物の鍵（PersonRoster.KeyOfOfficer）から今の役員を引く。役員でなければ空
    public static List<string> LabelsOfKey(string key)
    {
        var world = GameRun.World;
        if (world == null || key == null) return new List<string>();
        foreach (var officer in world.Governance.Officers)
            if (PersonRoster.KeyOfOfficer(officer.Id) == key) return Labels(officer);
        return new List<string>();
    }
}
