// 市場と会社の画面の名前（1 か所）。市場は Core の 6 市場の型（CORE・RING・PORT・BELT・VALE・FARN の順・NewGameWorld.KappaPct・docs/core/balance-sheet.md）を言う語にする。
// 「第1市場」「他社1」の番号では頭に入らなかった（ur87 の最終確認）。会社は全国地図と同じ名（0 が自社）
public static class WorldNames
{
    public static readonly string[] Markets = { L.T("都心"), L.T("近郊"), L.T("地方都市"), L.T("地方"), L.T("山あい"), L.T("辺境") };
    // Core は自社と他社 6 社（WorldState.Companies）。地図に出る 4 社の後ろに、同じ鳥の名の 2 社を足す
    public static readonly string[] Companies = { L.T("自社"), L.T("メリディアン"), L.T("ケストレル"), L.T("ノースウィンド"), L.T("ハルシオン"), L.T("ペトレル"), L.T("ヘロン") };
    // 会社の印（RivalMark）と地図の色の鍵。並びは Companies と同じ
    public static readonly string[] CompanyKeys = { "self", "meridian", "kestrel", "northwind", "halcyon", "petrel", "heron" };

    public static string Market(int index) => index >= 0 && index < Markets.Length ? Markets[index] : string.Empty;

    public static string Company(int index) => index >= 0 && index < Companies.Length ? Companies[index] : L.F("他社{0}", index);
}
