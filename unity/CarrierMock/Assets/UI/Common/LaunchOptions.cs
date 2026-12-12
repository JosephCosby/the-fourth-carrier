using System;
using System.Collections.Generic;
using UnityEngine;

// PlayerPrefs は撮影ごとに残り、並べて撮った画面が混ざるため、-shot のときだけ起動の中の辞書に替える。
public static class LaunchOptions
{
    private static readonly Dictionary<string, int> ShotInts = new Dictionary<string, int>();
    private static string[] _items;
    private static bool? _shot;

    // -shotClicks などと取り違えないよう、完全一致で見る
    public static bool Shot => _shot ??= Application.platform != RuntimePlatform.WebGLPlayer
        && Array.IndexOf(Environment.GetCommandLineArgs(), "-shot") >= 0;

    public static string CommandLineValue(string name)
    {
        var args = Environment.GetCommandLineArgs();
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    public static bool Has(string item)
    {
        foreach (var part in Items())
        {
            if (part == item) return true;
        }

        return false;
    }

    // key=値 の形の起動の値（WebGL は URL の ?key=値、Editor は -opts の key=値）。無ければ null
    public static string Value(string key)
    {
        var prefix = key + "=";
        foreach (var part in Items())
        {
            if (part.StartsWith(prefix, StringComparison.Ordinal)) return part.Substring(prefix.Length);
        }

        return null;
    }

    public static int GetInt(string key, int fallback)
    {
        if (Shot) return ShotInts.TryGetValue(key, out var value) ? value : fallback;
        return PlayerPrefs.GetInt(key, fallback);
    }

    public static void SetInt(string key, int value)
    {
        if (Shot)
        {
            ShotInts[key] = value;
            return;
        }

        PlayerPrefs.SetInt(key, value);
        PlayerPrefs.Save();
    }

    private static string[] Items()
    {
        if (_items != null) return _items;

        if (Application.platform == RuntimePlatform.WebGLPlayer)
        {
            var url = Application.absoluteURL;
            var queryStart = url.IndexOf('?');
            if (queryStart < 0) return _items = Array.Empty<string>();

            var fragmentStart = url.IndexOf('#', queryStart + 1);
            var query = url.Substring(queryStart + 1, (fragmentStart < 0 ? url.Length : fragmentStart) - queryStart - 1);
            return _items = query.Split('&');
        }

        var options = CommandLineValue("-opts");
        return _items = options == null ? Array.Empty<string>() : options.Split('&');
    }
}

// debugscene=hire|promote|apply|leave|award|visit-bank|visit-bank2|visit-offer|visit-offer-finance|visit-consult|visit-whistle|incident|inquiry|correction|auction-won|auction-lost|press（撮影の口）: タイトルの上に本社の部屋の場面（RestSceneScript）か記者会見を 1 つ、条件抜きの仮の値で流し、終わったらタイトルへ。UNITYROOM のビルドでは無効
public static class DebugScene
{
#if UNITYROOM
    private const bool UnityRoomDefined = true;
#else
    private const bool UnityRoomDefined = false;
#endif

    public static string Value
    {
        get
        {
            var value = LaunchOptions.Value("debugscene");
            return Allowed(UnityRoomDefined, value) ? value : null;
        }
    }

    // debugscenehq=<同じ値>: タイトルの上でなく、本社を初めて開いたときに部屋の上で流す（社長室の 3D の部屋が要る来客の場面を撮る・予告動画 20261209-803d0a27）
    public static string AtHq
    {
        get
        {
            var value = LaunchOptions.Value("debugscenehq");
            return Allowed(UnityRoomDefined, value) ? value : null;
        }
    }

    public static bool Allowed(bool unityRoomDefined, string value) =>
        !unityRoomDefined && (value == "hire" || value == "promote" || value == "apply" || value == "leave" || value == "award"
            || value == "visit-bank" || value == "visit-bank2" || value == "visit-offer" || value == "visit-offer-finance" || value == "visit-consult" || value == "visit-whistle"
            || value == "incident" || value == "inquiry" || value == "correction" || value == "auction-won" || value == "auction-lost" || value == "press");
}

// debugipo（撮影の口）: タイトルの上に上場の式典を出す。UNITYROOM のビルドでは無効
public static class DebugIpo
{
#if UNITYROOM
    private const bool UnityRoomDefined = true;
#else
    private const bool UnityRoomDefined = false;
#endif

    public static bool Requested => !UnityRoomDefined && (LaunchOptions.Has("debugipo") || Postponed);
    // debugipo=postpone は準備の途中の終わり（上場を見送る場面）
    public static bool Postponed => !UnityRoomDefined && LaunchOptions.Value("debugipo") == "postpone";
}

// debugdismiss（撮影と検査の口）。UNITYROOM のビルドでは無効（TitleView と同じ分岐・MockBuilder が UNITYROOM を付ける）。
// 有効なら、閉じた最初の期の取締役会に解職の議案を出す。Core の FiscalPlanFixtures を呼ぶだけで、Dismissed は直接立てない（採決は通常の ResolveDismissal）。
public static class DebugDismissal
{
#if UNITYROOM
    private const bool UnityRoomDefined = true;
#else
    private const bool UnityRoomDefined = false;
#endif

    public static bool Requested => Allowed(UnityRoomDefined, LaunchOptions.Has("debugdismiss"));

    // 定義の有無と起動語から判定する。検査は両方の値を直接渡して、判定の表を実行で確かめる
    public static bool Allowed(bool unityRoomDefined, bool word) => word && !unityRoomDefined;
}

// debugchair=final|ok|near|miss|miss1|gate（撮影の口）。議長の場面（ChairSceneScript）を、期 1 の取締役会で条件抜きに流す: final＝最終通知・ok／near／miss＝年度計画の判定（達成・ぎりぎり・未達）・miss1＝1 年目の未達・detect＝裏の手の発覚・
// gate＝16 期の分かれ道（debugterm=won と併用）、midterm＝中計の 3 案を告げる試作。UNITYROOM のビルドでは無効
public static class DebugChair
{
#if UNITYROOM
    private const bool UnityRoomDefined = true;
#else
    private const bool UnityRoomDefined = false;
#endif

    public static string Value
    {
        get
        {
            var value = SceneEntry.ChairWord ?? LaunchOptions.Value("debugchair");
            return Allowed(UnityRoomDefined, value) ? value : null;
        }
    }

    public static bool Allowed(bool unityRoomDefined, string value) =>
        !unityRoomDefined && (value == "final" || value == "ok" || value == "near" || value == "miss" || value == "miss1" || value == "gate" || value == "detect" || value == "midterm");
}

// debugelection（撮影の口）。期 1 を閉じた号に選挙の欄を出す（本編の選挙は期 16 を閉じるときだけで撮りにくい）。得票率は閉じる前の世論から Core の式（ElectionEngine.VoteShares）で出し、政権は替えない。UNITYROOM のビルドでは無効
public static class DebugElection
{
#if UNITYROOM
    private const bool UnityRoomDefined = true;
#else
    private const bool UnityRoomDefined = false;
#endif

    public static bool Requested => !UnityRoomDefined && LaunchOptions.Has("debugelection");
}

// debugdelegate=100（撮影と検査の口）。新しいゲームの専決の割合を全役職 100% で始め、期首の起案から専決と回覧が起きる世界を撮る。UNITYROOM のビルドでは無効
public static class DebugDelegation
{
#if UNITYROOM
    private const bool UnityRoomDefined = true;
#else
    private const bool UnityRoomDefined = false;
#endif

    public static bool Requested => !UnityRoomDefined && LaunchOptions.Value("debugdelegate") == "100";
}

// debugwin（撮影と検査の口）。DebugDismissal と同じ作りで、UNITYROOM のビルドでは無効。有効なら、最初の閉期を FR-113 の達成として扱い、通常版の勝ちの最終業績録へ進む（GameRun.CloseQuarter）
public static class DebugWin
{
#if UNITYROOM
    private const bool UnityRoomDefined = true;
#else
    private const bool UnityRoomDefined = false;
#endif

#if UNITY_EDITOR
    // 検査（GameRunCheck の n2）が起動語なしで立てる
    public static bool ForcedByCheck;
    private static bool Forced => ForcedByCheck;
#else
    private const bool Forced = false;
#endif

    public static bool Requested => Allowed(UnityRoomDefined, LaunchOptions.Has("debugwin")) || Forced;

    public static bool Allowed(bool unityRoomDefined, bool word) => word && !unityRoomDefined;
}

// debugterm（撮影と検査の口・短縮モードの終わり 2 種）。DebugDismissal と同じ作りで、UNITYROOM のビルドでは無効。値は won か unfinished だけ有効。
// 有効なら、新しいゲームは短縮の長さが 1 期で、判定済みの年度 3 と未達の年度（won は 0・unfinished は 1）を持つ（GameRun.StartNew）。
public static class DebugTerm
{
#if UNITYROOM
    private const bool UnityRoomDefined = true;
#else
    private const bool UnityRoomDefined = false;
#endif

    // 有効なときの値（won か unfinished）。無効なら null
    public static string Outcome
    {
        get
        {
            var value = LaunchOptions.Value("debugterm");
            return Allowed(UnityRoomDefined, value) ? value : null;
        }
    }

    public static bool Requested => Outcome != null;

    // 定義の有無と起動の値から判定する。検査は両方の値を直接渡して、判定の表を実行で確かめる
    public static bool Allowed(bool unityRoomDefined, string value) => !unityRoomDefined && (value == "won" || value == "unfinished");
}

// debugcashshort（撮影と検査の口）。期 1 の現金を直し、期 1 を何も決めずに閉じると期 2 の机に資金繰りの防衛（Kind 15）が出る世界にする（取締役会待ちの札と議決の 3 ボタンを撮る・タスク 20261109-505bda25）。UNITYROOM のビルドでは無効
// Kind 15 は閉じた後の使える現金が運転費用 SafeCashQuarters 期分より少ないときに出て（ProposalGenerator）、その不足を融資枠と国債で賄えるときだけ作れる（StarterTemplates）。
// 閉じる前の現金を 0 から始め、命令なしの試し閉じ（RunQuarter は入力を変えない）で不足を融資枠と国債の計の半分（運転費用 4 期分を上限）に合わせる。GameRunCheck の資金繰りの世界も同じ手段
public static class DebugCashShort
{
#if UNITYROOM
    private const bool UnityRoomDefined = true;
#else
    private const bool UnityRoomDefined = false;
#endif
    private const int Rounds = 3;

    public static bool Requested => !UnityRoomDefined && LaunchOptions.Has("debugcashshort");

    // 作れたら true。note は試しの値（作れない理由も入る）
    public static bool Prepare(Carrier.Core.Model.WorldState world, out string note)
    {
        note = "";
        var kind15Before = world.Governance.Proposals.FindAll(p => p.Kind == Carrier.Core.Model.ProposalKind.LiquidityDefense).Count;
        var cash = 0L;
        for (var round = 0; round < Rounds; round++)
        {
            world.Cash[0] = new Carrier.Core.Model.Money(cash);
            var next = Carrier.Core.Governance.GovernanceFlow.RunQuarter(world, Array.Empty<Carrier.Core.Commands.ICommand>()).Next;
            var landed = next.Cash[0].Raw;
            var safe = Carrier.Core.Politics.AuctionBidding.CashOpexPerTick(next, 0).Raw * Carrier.Core.Governance.GovernanceConstants.SafeCashQuarters;
            long reserved = 0;
            foreach (var r in next.Governance.Reservations) reserved += r.Cash.Raw;
            var shortfall = safe - Math.Max(0L, landed - reserved);
            var bonds = Carrier.Core.Economy.BusinessEconomy.GovBondBookValue(next, 0).Raw;
            var funding = next.Undrawn[0].Raw + bonds;
            var finance = next.Governance.Departments.Find(d => d.Kind == Carrier.Core.Model.DepartmentKind.Finance);
            note = L.F("期首の Kind 15 {0} 件・直し {1} 回目・閉じる前の現金 {2}・閉じた後の現金 {3}・運転資金 {4} 期分 {5}・不足 {6}・融資枠 {7}・国債 {8}・財務部の稟議の点数 {9}（人数 {10}・士気 {11}）", kind15Before, (round + 1), cash, landed, Carrier.Core.Governance.GovernanceConstants.SafeCashQuarters, safe, shortfall, next.Undrawn[0].Raw, bonds, finance.ProposalWorkPoints, finance.EmployeeCount, finance.Morale);
            if (safe > 0 && shortfall > 0 && shortfall <= funding) return true;
            var goal = Math.Min(safe, funding / 2);
            if (goal <= 0)
            {
                note += "・融資枠と国債の計が 0 で資金繰りの防衛の額を作れない";
                return false;
            }
            cash += (safe - goal) - landed;
        }

        note += "・現金を " + Rounds + " 回直しても不足が融資枠と国債の計の内に入らない";
        return false;
    }
}

// debugpromote（撮影と検査の口）。新しいゲームの最初の起案で部長の増員（R-041）が出る世界にする: 役職者の勤続を 8 期・人事総務部の起案の作業点を 1 件分・前の 2 期に審査の借越を置く（Core の OfficerPromotionTests と同じ前提）。UNITYROOM のビルドでは無効
public static class DebugPromotion
{
#if UNITYROOM
    private const bool UnityRoomDefined = true;
#else
    private const bool UnityRoomDefined = false;
#endif

    public static bool Requested => !UnityRoomDefined && LaunchOptions.Has("debugpromote");

    public static void Prepare(Carrier.Core.Model.WorldState world)
    {
        var g = world.Governance;
        var t = world.Tick.Value;
        for (var i = 0; i < g.Officers.Count; i++)
        {
            var o = g.Officers[i];
            o.TenureQuarters = 8;
            g.Officers[i] = o;
        }
        var hr = g.Departments.FindIndex(d => d.Kind == Carrier.Core.Model.DepartmentKind.HumanResources);
        if (hr >= 0)
        {
            var dept = g.Departments[hr];
            dept.ProposalWorkPoints = 3600;
            g.Departments[hr] = dept;
        }
        for (var q = Math.Max(0, t - 2); q < t; q++)
            g.ReviewCapacities.Add(new Carrier.Core.Model.OfficerReviewCapacity { OfficerId = 5, Quarter = new Carrier.Core.Model.TickIndex(q), UsedPoints = 30, MandatoryDebt = 11 });
        g.Normalize();
    }
}

// debugqualitykeep（撮影の口）。新しいゲームの年度計画の通信品質を、基準 0.83・目標 0.80 の保つ目標にして始める（基準が上限以上の年は 2 年目からしか出ず撮りにくい・40fcba5e）。UNITYROOM のビルドでは無効
public static class DebugQualityKeep
{
#if UNITYROOM
    private const bool UnityRoomDefined = true;
#else
    private const bool UnityRoomDefined = false;
#endif

    public static bool Requested => !UnityRoomDefined && LaunchOptions.Has("debugqualitykeep");
}

// debugslowload（撮影の口）。待ち画面（LoadingCurtain）の段の間を 600ms 空け、エディタの速い読み込みでも待ち画面を撮れるようにする。UNITYROOM のビルドでは無効
public static class DebugSlowLoad
{
#if UNITYROOM
    private const bool UnityRoomDefined = true;
#else
    private const bool UnityRoomDefined = false;
#endif
    public const long StageMs = 600;

    public static bool Requested => !UnityRoomDefined && LaunchOptions.Has("debugslowload");
}

// debugpressure（撮影の口）。新しいゲームの年度計画に解職の段 1 を立て、期 1 から秘書の「数字の相談」（裏の手の入口）が出る世界にする（docs/governance/misconduct.md §1・Misconduct.Pressure）。UNITYROOM のビルドでは無効
public static class DebugPressure
{
#if UNITYROOM
    private const bool UnityRoomDefined = true;
#else
    private const bool UnityRoomDefined = false;
#endif

    public static bool Requested => !UnityRoomDefined && LaunchOptions.Has("debugpressure");

    public static void Prepare(Carrier.Core.Model.WorldState world)
    {
        Carrier.Core.Governance.AnnualReview.EnsureInitialized(world);
        world.FiscalPlan.DismissalStage = Math.Max(world.FiscalPlan.DismissalStage, 1);
    }
}
