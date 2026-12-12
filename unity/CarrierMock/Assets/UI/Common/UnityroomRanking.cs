using System;
using Carrier.Core.Model;
using UnityEngine;
#if UNITYROOM
using unityroom.Api;
#endif

// unityroom のスコアランキング（20261201-b4028d37）。対局が終わったとき（GameRun の終わり）と、年度末の期を閉じたときに送る。
// ボード 1: 上場までの年数（上場の期 ÷ 4 を小数第 1 位で切り捨て・小さいほど上位・上場した対局だけ）。
// ボード 2: 全国シェア（%・大きいほど上位・終わり方を問わない）。年度末にも送るので、途中でブラウザを閉じた対局も載り、板の値はそれまでで一番高かったシェアになる（判断 20261205-dfae4021 の 3）。
// 送るのは unityroom 版だけ。クライアントは公式の naichilab/unityroom-client-library（MIT）。HMAC 認証用キーはビルドのときだけ Resources に入る（MockBuilder.WriteUnityroomHmac）
public static class UnityroomRanking
{
    public const int YearsBoard = 1;
    public const int ShareBoard = 2;
    private const string HmacResource = "UnityroomHmac";
    private const int QuartersPerYear = 4;

    // 上場までの年数（小数第 1 位で切り捨て）。期 21 は 5.25 年なので 5.2
    public static float YearsToListing(int listedPeriod) => (float)Math.Floor(listedPeriod * 10.0 / QuartersPerYear) / 10f;

    // 全国シェア（%）。自社の加入者 ÷ 稼働中の全社の加入者（最終業績録と同じ値）。全社が 0 なら null
    public static double? SharePercent(WorldState world)
    {
        if (world == null) return null;
        long all = 0;
        for (var c = 0; c < Dim.Companies; c++)
            if (world.CompaniesArr[c].Active) all += Carrier.Core.Economy.BusinessEconomy.SubscriberTotal(world, c);
        if (all <= 0) return null;
        return 100.0 * Carrier.Core.Economy.BusinessEconomy.SubscriberTotal(world, MapRegions.Player) / all;
    }

    // シェアの送る値（最終業績録の「0.0%」と同じ値。ToString("0.0") は四捨五入）
    public static float ShareScore(double percent) => (float)Math.Round(percent, 1, MidpointRounding.AwayFromZero);

    public static void Report(GameRun.EndKind kind, int endPeriod, WorldState world)
    {
#if UNITYROOM
        try
        {
            var client = Client();
            if (client == null) return;
            if (kind == GameRun.EndKind.Listed)
                client.SendScore(YearsBoard, YearsToListing(endPeriod), ScoreboardWriteMode.HighScoreAsc);
            SendShare(client, world);
        }
        catch (Exception e)
        {
            // ランキングが送れなくても終わりの画面は出す
            Debug.LogWarning("UnityroomRanking: " + e.Message);
        }
#endif
    }

    // 年度末の期を閉じたときのシェア。終わりと同じ期なら Report も送るが、板は一番よい値だけを残すので結果は変わらない
    public static void ReportYearEnd(WorldState world)
    {
#if UNITYROOM
        try
        {
            var client = Client();
            if (client != null) SendShare(client, world);
        }
        catch (Exception e)
        {
            Debug.LogWarning("UnityroomRanking: " + e.Message);
        }
#endif
    }

#if UNITYROOM
    private static void SendShare(UnityroomApiClient client, WorldState world)
    {
        var share = SharePercent(world);
        if (share.HasValue) client.SendScore(ShareBoard, ShareScore(share.Value), ScoreboardWriteMode.HighScoreDesc);
    }
#endif

#if UNITYROOM
    private static UnityroomApiClient _client;

    // クライアントは実行中に作る（シーンに置くとキーが git に載る）。Awake の前にキーを入れるため、止めた物に付けてキーを入れてから動かす
    private static UnityroomApiClient Client()
    {
        if (_client != null) return _client;
        var key = Resources.Load<TextAsset>(HmacResource);
        if (key == null || string.IsNullOrWhiteSpace(key.text))
        {
            Debug.LogWarning("UnityroomRanking: HMAC 認証用キーが無いので送らない");
            return null;
        }
        var host = new GameObject("UnityroomApiClient");
        host.SetActive(false);
        _client = host.AddComponent<UnityroomApiClient>();
        JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(new HmacHolder { HmacKey = key.text.Trim() }), _client);
        host.SetActive(true);
        return _client;
    }

    [Serializable]
    private sealed class HmacHolder
    {
        public string HmacKey;
    }
#endif
}
