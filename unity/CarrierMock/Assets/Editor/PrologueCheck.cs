using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

// 序章（PrologueView）を、本編の机の部品を通して検査する（タスク 20261110-efa93272・発注書 order-impl-v2.md）。
// 稟議の一覧の札 → 開く → 判断 → 押印の順に、机の private の入口を反射で呼ぶ（画面のイベントは通さない）。
// 回し方: Unity -batchmode -projectPath <unity/CarrierMock> -executeMethod PrologueCheck.Run -quit -logFile <log>
// 出力: scratch/dec097/prologue/prologue-check.txt（OK/NG の行と最後の合計）
public static class PrologueCheck
{
    private const string DefaultDir = "scratch/dec097/prologue";
    private const string CheckName = "prologue-check.txt";
    private const BindingFlags Inst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Stat = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private const string ReturnReason = "費用内訳を足す";

    // 本社 3 案 × 支社 2 案の 6 組。社内の拠点は本社と、序章で選んだ支社 1 つ（54 点の 213）
    private static readonly (string Hq, string Branch, string[] Names)[] Combos =
    {
        ("グラハモ", "クレイガ", new[] { "本社ビル・グラハモ市", "支社・クレイガ市" }),
        ("グラハモ", "カルロサ", new[] { "本社ビル・グラハモ市", "支社・カルロサ市" }),
        ("クレイガ", "グラハモ", new[] { "本社ビル・クレイガ市", "支社・グラハモ市" }),
        ("クレイガ", "カルロサ", new[] { "本社ビル・クレイガ市", "支社・カルロサ市" }),
        ("カルロサ", "グラハモ", new[] { "本社ビル・カルロサ市", "支社・グラハモ市" }),
        ("カルロサ", "クレイガ", new[] { "本社ビル・カルロサ市", "支社・クレイガ市" }),
    };

    private static readonly List<string> Lines = new List<string>();
    private static int _total;
    private static int _ok;

    private sealed class Probe
    {
        public int Done;
        public PrologueView View;
        // 経営会議の口が受けた入力と、閉じた回数
        public MeetingController.MeetingInput Shown;
        public int Left;
        // 本物の経営会議の紙（NewPageProbe のときだけ）
        public MeetingController Meeting;
        public GameObject Holder;
    }

    public static void Run()
    {
        Lines.Clear();
        PressableLog.Clear();
        PressableDetail.Clear();
        PressableKnown.Clear();
        TextFindings.Clear();
        TextStateCount = 0;
        TextFalseAlarmHits = 0;
        _total = 0;
        _ok = 0;
        try
        {
            Test("場面は 1 年度の札から始まり、机の口に台本が入る", FirstScene);
            Test("机の部品: 場面 1 の机は本編の机で、札 3 枚・判断 2 つ（承認・却下）・押印の 2 段・秘書の箱が出る", DeskParts);
            Test("机から外した物: 上の帯・回覧・経営会議を開く・現金の語が序章の机に出ない", DeskWithout);
            Test("申請額は「申請額：」で出し、現金の欄は出さない（押す前の試算にも）", NoCashWords);
            Test("順当な道: 場面 1〜6（場面 5・6 の会議を含む）を通すと終わりは 1 回・選んだ本社と支社が入り、口が空に戻る", TypicalPath);
            Test("場面の進み: 判断が済むまで「次へ」の札が無く、済むと出る（場面 1〜4）", NextOnlyWhenDone);
            Test("飛ばす（場面 1 の札の画面で）: 既定の値で終わりが 1 回・口が空", () => SkipAt(0, false));
            Test("飛ばす（場面 2 の机で・本社を既定から変えた後）: 既定の値で終わりが 1 回・口が空", () => SkipAt(1, true));
            Test("飛ばす（場面 3 の机で・支社を既定から変えた後）: 既定の値で終わりが 1 回・口が空", () => SkipAt(2, true));
            Test("飛ばす（場面 4 の机で・差し戻しを通した後）: 既定の値で終わりが 1 回・口が空", () => SkipAt(3, true));
            Test("飛ばす（確認の窓）: 「序章を飛ばしますか」と 2 文・続けるでは終わらない・窓の飛ばすで終わりが 1 回", SkipWindow);
            Test("場面 1: 2 案目の承認は断られ、断りの文はトースト（エラー音）に出て判断の選びが外れ、秘書が見送りを言う", HqSecondApproveRefused);
            Test("場面 1: 3 案とも却下はできず（最後の 1 件の却下を断る）、承認で進む", HqRejectAllRefused);
            Test("場面 2: 1 件承認の後に 2 件目は承認できず、もう一方を却下して次へ進める", BranchSecondApproveRefused);
            Test("場面 2: 承認だけでは次へが出ず、次へを押しても場面は進まない", BranchApproveOnlyNoNext);
            Test("場面 2: 2 案とも却下は最後の 1 件を断り、同じ紙に戻り、承認で進む", BranchRejectBothRefused);
            Test("場面 2: 先に却下した後の一言は「もう一案を承認します。」、先に承認した後は「もう一案を却下します。」", BranchRejectFirstLine);
            Test("場面 3: 差し戻しの「押すとこうなる」の箱は、本編の上限（あと N 回・未決箱に残る）を出さない", ReturnOutcomeNoLimit);
            Test("場面 3: 初めの案の承認・却下は断られ、同じ紙に戻る（紙は未記入のまま）", HrApproveRejectRefused);
            Test("場面 3: 理由を選ばないと差し戻せず、選んで差し戻すと直った案（版 2・差し戻し 1・合議の行つき・2 頁）が未決に残り、2 頁目を読むまで承認は断られ、読んだ後の承認で進む", HrReturnThenApprove);
            Test("場面 3: 差し戻しは関連書類なしで通り、案内は「費用の欄を読んで差し戻します。」（本編の稟議に関連書類は無い）", HrReturnFromPaper);
            Test("場面 3: 直った案をもう一度差し戻すことは断られる", HrReturnTwiceRefused);
            Test("場面 4: 却下・差し戻しは断られて同じ紙に残り、承認で終わる", ListingRefusals);
            Test("場面 4: 承認の後に「承認すると本編が始まります。」が出ない（場面の始め・机・承認の後のどこにも）", ListingNoStartLine);
            Test("場面 4: 承認の前は回覧が届かず、承認の後に回覧が 1 枚届き、確認印を押すまで「次へ」が出ない（秘書は回覧を開くよう言う）。押した後は次へ進める", ListingCirculation);
            Test("場面 4: 上場の準備の承認の後だけ議長の行（ユーザーの台詞 6 つ・各吹き出し 3 行以内・1 行 12 字以内）を台本が返す。却下・ほかの場面では返さない", ListingChairLines);
            Test("断りの文は 1 行（16 字以内）で、秘書の一言も 16 字以内", TextsFit);
            Test("関連書類: 序章の机にも「関連書類を開く」の入口が無い（本編と同じ）", NoDocuments);
            Test("案内の×: 案内の箱を閉じても判子は押せ、「取締役の案内を開く」で開き直せる", SecretaryClose);
            Test("案内の要素: 序章の札・机・判断の後・飛ばしの後のどこにも出ない（名前かクラスに tutorial を含む要素が 0）", PrologueHasNoGuide);
            Test("Core: 1 回目の対局（World が無い）で、序章の前後で World・PendingWorld・Phase が変わらず例外が出ない", () => CoreUntouched(false));
            Test("Core: 2 回目の対局（前の World が残る）で、序章の前後で World・PendingWorld・Phase が変わらない", () => CoreUntouched(true));
            Test("Core: 序章の操作で ConfirmedPolicies・PendingMapTopic・RulesSession（PendingEffective を含む）・判断の記録（ProposalOutcomes）が変わらない", CoreExtraUntouched);
            Test("本編の机: 序章の後に机を組むと、稟議は Core（ProposalBridge.Build）の物だけで、現金の欄は Core の値", MainDeskAfterPrologue);
            Test("ResetAll で台本の口が空に戻る", ResetClearsScript);
            Test("口が空のとき: 机は本編のまま（上の帯・回覧・経営会議を開くが出る・未決箱は Core の稟議だけ）", MainDeskUnchanged);
            Test("支社の 2 案は本社によって決まる（本社を除いた先頭 2 つ）", BranchOptionsByHq);
            Test("社内の拠点: 本社 3 案 × 支社 2 案の 6 組で、本社の名前が序章の選びどおり", OfficeCombos);
            Test("社内の拠点: 序章を飛ばした既定（グラハモ・クレイガ）は今の表と 1 字も違わない", OfficeDefault);
            Test("選んだ都市が社内の拠点に出る（ResetAll と StartNew を挟み、拠点の札を回しても）", OfficeAfterChain);
            Test("開始の確認: 序章を遊んだときは「序章で選んだこと」の 1 行を出す", FoundingLinePlayed);
            Test("開始の確認: 飛ばしたときは「序章で選んだこと」を出さない", FoundingLineSkipped);
            Test("開始の確認: 取締役会は「社内の取締役」と、独立社外取締役 2 人の行を出す", FoundingHeadings);
            Test("字幕の最後の行は序章へつながる（1 文目は「最初の 6 年を振り返る。」・2 文目は空）", CaptionLast);
            Test("序章の始まりで、前の選びは既定に戻る", StartResets);
            Test("案内の話し手: 場面 1〜5 とも取締役の朝倉（固定）の名前と顔を組み、秘書の箱は出ない。固定の 4 人以外の名前はどの場面にも出ない", SpeakerByScene);
            Test("申請額: 台本の値（億ドル）がそのまま画面に出る（換算で半分にならない）", CostsAsWritten);
            Test("練習の札: 場面 5 の前に「序章・会議と報告の練習」と、練習の数値は本編に引き継がない旨を出す", PracticeCard);
            Test("場面 5 の机: 上の帯は本社と全国地図だけ（期・現金・情報は出ない）", MeetingDeskHeader);
            Test("序章の帯のボタンが押せる（場面 5 の机・全国地図）", BandButtonOnDesk);
            Test("序章の帯のボタンが押せる（場面 5 の地図・本社）", BandButtonOnMap);
            Test("序章を飛ばすが押せる（場面 5 の机・帯の押しを外した後も）", SkipButtonOnDesk);
            Test("序章の押せるボタンが押せる（場面 1 の札）", () => PressableAt("場面 1 の札", p => null));
            Test("序章の押せるボタンが押せる（場面 1 の机）", () => PressableAt("場面 1 の机", p => { EnterDesk(p); return null; }));
            Test("序章の押せるボタンが押せる（場面 1 の判断の紙）", () => PressableAt("場面 1 の判断の紙", p => { EnterDesk(p); Open(p, 0); return null; }));
            Test("序章の押せるボタンが押せる（場面 1 の判断記録）", () => PressableAt("場面 1 の判断記録", LedgerDesk));
            Test("序章の押せるボタンが押せる（場面 2 の机）", () => PressableAt("場面 2 の机", p => DeskAt(p, 1)));
            Test("序章の押せるボタンが押せる（場面 3 の机）", () => PressableAt("場面 3 の机", p => DeskAt(p, 2)));
            Test("序章の押せるボタンが押せる（場面 4 の机）", () => PressableAt("場面 4 の机", p => DeskAt(p, 3)));
            Test("序章の押せるボタンが押せる（場面 5 の札）", () => PressableAt("場面 5 の札", p => PlayScenes(p, 1)));
            Test("序章の押せるボタンが押せる（場面 5 の机）", () => PressableAt("場面 5 の机", p => PlayScenes(p, 1) ?? MeetingDeskAt(p)));
            Test("序章の押せるボタンが押せる（場面 5 の地図）", () => PressableAt("場面 5 の地図", p => PlayScenes(p, 1) ?? MapDesk(p)));
            Test("序章の押せるボタンが押せる（場面 5 の会議を開く窓）", () => PressableAt("場面 5 の会議を開く窓", p => PlayScenes(p, 1) ?? StartWindowDesk(p)));
            Test("序章の押せるボタンが押せる（場面 6 の経営会議）", () => PressableAt("場面 6 の経営会議", p => PlayScenes(p, 1) ?? MeetingShownDesk(p), "meeting"));
            Test("序章の押せるボタンが押せる（場面 6 の経営会議・議題 2 で説明が出た後）", () => PressableAt("場面 6 の経営会議・議題 2 で説明が出た後", p => PlayScenes(p, 1) ?? MeetingShownDesk(p) ?? ReasonOnPlan(p), "meeting"));
            Test("序章の押せるボタンが押せる（場面 7 の新聞）", () => PressableAt("場面 7 の新聞", p => PlayScenes(p, 1) ?? PlayMeeting(p) ?? InScene(p, PrologueScript.NewspaperScene, "場面 7 の新聞")));
            Test("序章の押せるボタンが押せる（場面 8 の取締役会）", () => PressableAt("場面 8 の取締役会", p => PlayScenes(p, 1) ?? PlayMeeting(p) ?? OpenBoardFromNewspaper(p)));
            Test("序章の押せるボタンが押せる（場面 8 の報告）", () => PressableAt("場面 8 の報告", p => PlayScenes(p, 1) ?? PlayMeeting(p) ?? OpenBoardFromNewspaper(p) ?? ReportOpen(p)));
            Test("序章の押せるボタンが押せる（序章を飛ばすの確認の窓）", () => PressableAt("序章を飛ばすの確認の窓", SkipWindowOnCard));
            Test("序章の押せるボタンが押せる（開始の確認）", () => PressableAt("本編の開始", FoundingPlayed, "bare"));
            Test("場面 5: 州を議題に加えないで会議を開くと、本文は変えずにトーストで「州を議題に加えてください」とエラー音を出し、窓は開いたまま", TopicMissing);
            Test("場面 5: 州を議題に加えて会議を開くと、窓が閉じ、経営会議の紙が地図の議題つきで出て、場面 6 に入る", TopicThenMeeting);
            Test("場面 5: 会議を開く窓の「机に戻る」で窓が閉じ、机と選んだ州は残り、会議は開かない", StartWindowCancel);
            Test("場面 5: 全国地図から本社へ戻ると、地図は外れ、机と帯が戻り、選んだ州は残る", MapRoundTrip);
            Test("序章の地図に全国集計が無い", PrologueMapNoNational);
            Test("場面 6: 確定の重み・範囲・案は練習の選びとして凍結され、本編の方針の札・地図の議題・会議の静的な記録は変わらず、終わりは 1 回", MeetingFreeze);
            Test("経営会議の紙（本物）: 重みを動かさずに次へは「方針の重みを一度選びます」を出し、議題は動かない", MeetingGatePolicy);
            Test("経営会議の紙（本物）: 重みを動かした後の次へは通り、手当てを押さずに次へは「手当ての案を一度選びます」", MeetingGatePlan);
            Test("経営会議の紙（本物）: 決め直しを通さない確定は「決め直しを一度試します」で凍結されず、一度通すと凍結される", MeetingGateRevision);
            Test("経営会議の紙（本物）: 議題 1 で重みを選ばずに次へは説明が出て主ボタンが隠れ、重みを選ぶと説明が消えて主ボタンが戻り、その中心を主ボタンが取り、次へで議題 2 へ進む", MeetingReasonPolicy);
            Test("経営会議の紙（本物）: 議題 2 で案を選ばずに次へは説明が出て主ボタンが隠れ、案を選ぶと説明が消えて主ボタンが戻り、その中心を主ボタンが取り、次へで議題 3 へ進む", MeetingReasonPlan);
            Test("経営会議の紙（本物）: 確認の頁で決め直しをせずに確定すると説明が出て主ボタンが隠れ、議題を決め直して確認の頁へ戻ると説明が消えて主ボタンが戻り、その中心を主ボタンが取り、確定して新聞へ進む", MeetingReasonSummary);
            Test("経営会議の紙（本物）: 案内の一言は方針→重みを動かした後→手当て→州の声→確認の段で入れ替わる", MeetingGuideSteps);
            Test("経営会議の紙（本物）: 序章を飛ばすと、紙は本編の初めの値へ戻り（閉じた回数 1）、終わりは 1 回", SkipOnMeeting);
            Test("序章の経営会議の紙（本物）: 進行役の名前と「稟議への効き」は出さず、予定の種と名簿は変わらない", MeetingPaperNoNameNoForecast);
            Test("経営会議を離れた後の遅れた次へは何もしない（終わりは増えず、本編の新聞へ落ちない）", LateNextIsInert);
            Test("確定の札の次へは確定の時点の入力を捕まえて送る（Source を後から読まない）", ConfirmCapturesNext);
            Test("序章の新聞: 帯の題は練習の結果・見出しは練習の札（期末なし）・1 頁だけ（2 頁目・頁送り・頁の数を出さない）・練習の数字を出さない", PrologueNewspaperPaper);
            Test("序章の新聞: 記事を開かなくても「取締役会へ進む」は断りを出さずに進む", NewspaperNeedsArticle);
            Test("画面の番号: 序章は「31 序章」で、序章の机は 04 の札を付けない", ScreenTagMarks);
            Test("判断記録: 1 回目の対局（World が無い）で、前の対局の判断が出ず、序章の判断だけが出て、開閉できる", () => LedgerOnDesk(false));
            Test("判断記録: 2 回目の対局（前の World が残る）で、前の対局の判断が出ず、序章の判断だけが出て、開閉できる", () => LedgerOnDesk(true));
            Test("期を閉じた後（TryClosePeriod）にタイトルへ戻って序章を組むと、判断が通る（机の期の印が対局をまたがない）", DeskAfterClosedPeriod);
            Test("予定の種: FixedNameOf は予定の種を引かず、固定の 4 人（朝倉・久世・水野・榎本）の名前を定義どおり返し、それ以外は例外", FixedNameNoSeed);
            Test("予定の種: 順当な道（場面 1〜6）の前後で GameRun の予定の種・MasterSeed・PersonRoster の作った種が変わらない", PlannedSeedUntouched);
            Test("序章の口（UI/Prologue の .cs）は PersonRoster の NameOf・Find・TryFind・SurnameOf を呼ばない（名前は固定の口だけ）", PrologueNoRosterCall);
            Test("場面 1〜8 → 開始の確認を 1 本で通り、終わりは 1 回・本社と支社は序章の選び・口は空に戻る", FullRouteOnce);
            Test("場面 7: 記事を開かなくても「取締役会へ進む」で取締役会の場面に入り、新聞の一言は取締役会へ進む", NewspaperToBoardGate);
            Test("場面 8: 添付の資料を開くまで記録は断られ（紙の下の一言）、案内は今の一手を出し、記録の後は案内が消える", BoardRecordNeedsSecondPage);
            Test("場面 8: 名札は固定の 4 人だけ名前を出し、固定でない人（aihara）の名札は空", BoardNamesFixedOnly);
            Test("場面 8: 年度計画の札・閲覧資料の見出し・幕が出ず、記録の後の主ボタンは「開始の確認へ」で、押すと次の画面へ 1 回だけ渡る", BoardNoPlanNoCurtain);
            Test("場面 7・8 を通した前後で本編の状態（World・PendingWorld・Phase・判断の記録・ConfirmedPolicies・PendingMapTopic・RulesSession・PendingEffective）が変わらない", BoardPathCoreUntouched);
            Test("飛ばす（場面 7 の新聞の上）: 確認の窓で序章を飛ばすと既定の値で終わりが 1 回・口が空", () => SkipOnScreen(false));
            Test("飛ばす（場面 8 の取締役会の上）: 確認の窓で序章を飛ばすと既定の値で終わりが 1 回・口が空", () => SkipOnScreen(true));
            Test("場面 8: 取締役会から新聞へ戻っても取締役会は組み直さず、記録の状態を残して、戻った新聞から入り直せる", BoardReturnKeepsState);
            Test("場面 8 の記録（押しの経路）: 添付の資料 → 紙の右端の › → 資料の × → 職務報告を記録 で記録まで届く", BoardRecordAfterClose);
            Test("場面 8 の記録（押しの経路）: 添付の資料 → 資料を開いたまま 職務報告を記録 で記録まで届く", BoardRecordOnSecondPage);
            Test("場面 8 の断りの一言（押しの経路）: 添付の資料を開く前の記録の断りが、社長の欄に重ならず出る", BoardRefusalVisible);
            Test("序章の案内の紙は出ず、案内の一言は机・取締役会の下の帯の社長の欄へ出る", NoGuidePaper);
            Test("序章の机の下の帯に社長の一言が出る（場面 1 の机）", DeskBandLine);
            Test("序章の机に秘書の箱は出ない（一言は下の帯の社長の欄だけ）", NoSecretaryBox);
            Test("取締役会の報告の紙: 見出しと 3 項目が出て、どれも空でなく数字を含まない", ReportPaperRows);
            Test("経営会議の議題の見出しは序章の年度の札に隠れない（場面 6）", AgendaHeadingVisible);
            Test("経営会議の議題の欄は序章の年度の札と 6px 以上あく（場面 6）", AgendaBelowYearTag);
            Test("経営会議の範囲: 序章では範囲の札（▼）を出さない", MeetingScopeNotPicked);
            Test("経営会議の範囲: 序章で範囲を変えて終えても、本編の会議の範囲は全国のまま", MeetingScopeStaysNation);
            Test("本編の期 1 の差し戻し: 「押すとこうなる」は残りの回数と「未決箱に残ります。」を出す（序章の上限の無しの対）", ReturnOutcomeLimitInPeriodOne);
            Test("序章の取締役会（報告の頁）: 件数・現金・決算の語・次期と第 2 号の行・発言の頁を出さず、記録の行は §4 P の 3 文だけ", BoardReportNoFigures);
            Test("序章の報告: 要約・本文・証拠の頁は出さず、報告を開いたときの最初の頁は資料（1 頁目）", BoardReportFirstPageIsMaterials);
            Test("開始の確認: 序章を完走して来たときは「準備ができたら始めます。」を出し、飛ばしたときは出さない", FoundingReadyLine);
            Test("開始の確認: 「準備ができたら始めます。」は札の列と「序章で選んだこと」の行に重ならない", FoundingReadyLineClear);
            Test("取締役会の報告の 3 項目: 行どうしが重ならず、紙（板の下の段）の内側に収まる（場面 8）", ReportRowsInPaper);
            Test("取締役会の報告の 3 項目は札（序章の意思決定報告の紙）の矩形と重ならない（場面 8）", ReportRowsBelowCard);
            Test("取締役会の報告の判断の根拠: 短い行から先頭へ入るだけ出し、出した行は短い順に並ぶ（場面 8）", ReportRationaleShortFirst);
            Test("取締役会の板の上の字: 序章の練習の札を板の上の字として出さない（地の無い字が浮かない）", BoardNoFloatingPeriod);
            Test("本編の経営会議の右の紙は年度計画の札のまま（序章の判断材料を出さない）", MainSideUnchanged);
            Test("経営会議の右上の枠（序章）: 議題の途中は争点と今の選びだけ・年度計画の札と利点・懸念を出さない（場面 6）", MeetingSideDisputeAndChoice);
            Test("経営会議の右上の枠（序章）: 確認の頁は決めた議題の名前と選んだ案だけを出す（場面 6）", MeetingSideSummary);
            Test("序章を飛ばすが他の要素と重ならない（場面 1・5・6・7・8 と経営会議の議題ごと・確認の頁）", SkipOverlapFree);
            Test("序章の新聞（表紙）: 増減の字（前期・100.0・102.0・前期比・加入者の単位）が無く、直前の決定の記事の見出しと本文が出る", NewspaperNoGrowth);
            Test("序章の新聞: 「前期」「今期」の字が新聞の全体に出ない（表紙を含む）", NewspaperNoPreviousWords);
            Test("序章の新聞: 記事の見出し（準備を始める｜上場）は上の見出しと 6px 以上あく（場面 7）", NewspaperArticleGap);
            Test("序章の新聞: 札を押すと同じ場所の記事が替わり、読み物の窓は開かない", NewspaperStampSwitchesArticle);
            Test("序章の新聞: 札の字は 2 行で全部出る（「…」を出さず、市の名を切らない）", NewspaperStampLabelsWhole);
            Test("序章の押せるボタンが押せる（場面 7 の新聞・札を押して記事を替えた後）", () => PressableAt("場面 7 の新聞・札を押して記事を替えた後", p => PlayScenes(p, 1) ?? PlayMeeting(p) ?? InScene(p, PrologueScript.NewspaperScene, "場面 7 の新聞") ?? SwitchArticle(p, 0)));
            Test("序章の押せるボタンが押せる（場面 6 の経営会議・確認の頁）", () => PressableAt("場面 6 の経営会議・確認の頁", p => PlayScenes(p, 1) ?? SummaryOnMeeting(p), "meeting"));
            Test("序章の新聞の 2 頁目の字（2 頁の紙のときだけ）を字の検査に通す（字どうしが重ならず・字が地の内側）", NewspaperSecondPageTexts);
            Test("本編の机の判断の紙の字（本編の入力で組んだ机・字の検査）: 字どうしが重ならず、字が地の内側に収まる", MainDeskPaperTexts);
            Test("序章の字（押せる物の全状態と 2 頁目）: 字どうしが重ならず、字が地の内側に収まる（字の検査）", TextsInAllStates);
            Lines.Add("字の検査: 見た状態 " + TextStateCount + " 件・誤検知の除外の一覧 " + TextFalseAlarms.Length + " 件（除外に当たった検出 " + TextFalseAlarmHits + " 件）");
            foreach (var finding in TextFindings) Lines.Add("  字の検査（NG の内訳）: " + finding);
            Lines.Add("押せるボタンの分母（場面ごと・幕の下と当たりだけを除く）: " + string.Join(" / ", PressableLog.Select(item => item.Where + " " + item.Counted)) + "・合計 " + PressableLog.Sum(item => item.Counted) + " 件");
            foreach (var line in PressableDetail) Lines.Add("  押せるボタン（○押せる・×取られる）: " + line);
            foreach (var line in PressableKnown) Lines.Add("  既知の押し不良（他の担当の部品・直しを待つ）: " + line);
        }
        finally
        {
            foreach (var holder in Holders) if (holder != null) UnityEngine.Object.DestroyImmediate(holder);
            Holders.Clear();
            HqProposalView.Script = null;
            GameRun.PrologueHqCity = GameRun.DefaultHqCity;
            GameRun.PrologueBranchCity = GameRun.DefaultBranchCity;
            GameRun.ProloguePlayed = false;
            Write();
        }
    }

    // 例外の発生箇所（スタックの先頭 2 段）。NG の理由から、どの検査のどの行で落ちたかを追う
    private static string Where(Exception error) =>
        string.Join(" / ", (error.StackTrace ?? string.Empty).Split('\n').Take(3).Select(frame => frame.Trim()));

    private static void Test(string name, Func<string> body)
    {
        string reason;
        try
        {
            HqProposalView.Script = null;
            reason = body();
        }
        catch (Exception error)
        {
            reason = "例外: " + error.GetType().Name + " " + error.Message + "（" + Where(error) + "）";
        }
        _total++;
        if (reason == null) _ok++;
        Lines.Add((reason == null ? "OK  " : "NG  ") + name + (reason == null ? string.Empty : "  ← " + reason));
    }

    private static void Write()
    {
        var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", DefaultDir));
        Directory.CreateDirectory(dir);
        Lines.Add("合計 " + _total + " 件中 " + _ok + " 件 OK");
        File.WriteAllText(Path.Combine(dir, CheckName), string.Join("\n", Lines) + "\n", new UTF8Encoding(false));
        Debug.Log("PrologueCheck: " + _ok + " / " + _total);
    }

    // 経営会議の紙は偽物（受けた入力と閉じた回数だけを記録する）。紙そのものを試すときは NewPageProbe
    private static Probe NewProbe()
    {
        var probe = new Probe();
        probe.View = new PrologueView(() => probe.Done++, new PrologueView.MeetingPort
        {
            Show = input => probe.Shown = input,
            Leave = () => probe.Left++,
        });
        return probe;
    }

    // 本物の経営会議の画面（Meeting.uxml）と同じ USS を当てる。USS が無いと押しの矩形が画面と違う（検査の箱は UXML を読まない）
    private static void ApplyMeetingStyles(VisualElement root)
    {
        foreach (var path in new[] { "Assets/UI/Meeting/Meeting.uss", "Assets/UI/Newspaper/Newspaper.uss", "Assets/UI/Hq/HqProposals.uss" })
            root.styleSheets.Add(UnityEditor.AssetDatabase.LoadAssetAtPath<StyleSheet>(path));
    }

    // 本物の経営会議の紙（MeetingController）を組んで序章をつなぐ。作った物は Run の最後に捨てる
    private static readonly List<GameObject> Holders = new List<GameObject>();

    private static Probe NewPageProbe()
    {
        var probe = new Probe();
        probe.Holder = new GameObject("PrologueCheck meeting", typeof(UIDocument));
        Holders.Add(probe.Holder);
        probe.Holder.GetComponent<UIDocument>().panelSettings = UnityEditor.AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/UI/Meeting/MeetingPanelSettings.asset");
        probe.Meeting = probe.Holder.AddComponent<MeetingController>();
        // 編集中のバッチでは AddComponent が OnEnable を呼ばないので、組み立てを直接呼ぶ（本編の OnEnable と同じ Build）
        var pageRoot = probe.Holder.GetComponent<UIDocument>().rootVisualElement;
        ApplyMeetingStyles(pageRoot);
        Call(probe.Meeting, "Build", pageRoot);
        probe.View = new PrologueView(() => probe.Done++, new PrologueView.MeetingPort
        {
            Show = input => { probe.Shown = input; probe.Meeting.ShowPrologueMeeting(input); },
            Leave = () => { probe.Left++; probe.Meeting.LeavePrologueMeeting(); },
            Line = text => probe.Meeting.SetPrologueMeetingLine(text),
        });
        return probe;
    }

    private static T Prop<T>(object target, string name) =>
        (T)(target.GetType().GetProperty(name, Inst) ?? throw new MissingMemberException(target.GetType().Name + "." + name + " が無い")).GetValue(target);

    // ---- 反射の口 ----
    private static object Call(object target, string name, params object[] args)
    {
        var method = target.GetType().GetMethods(Inst).FirstOrDefault(candidate => candidate.Name == name && candidate.GetParameters().Length == args.Length)
            ?? throw new MissingMemberException(target.GetType().Name + "." + name + "（引数 " + args.Length + " 個）が無い");
        try { return method.Invoke(target, args); }
        catch (TargetInvocationException e)
        {
            // 内側の例外の発生箇所（スタック）を残したまま投げ直す（NG の理由に行の番号を出すため）
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException ?? e).Throw();
            throw;
        }
    }

    private static T Field<T>(object target, string name)
    {
        var value = (target.GetType().GetField(name, Inst) ?? throw new MissingMemberException(target.GetType().Name + "." + name + " が無い")).GetValue(target);
        return value is MotionFlag flag && typeof(T) == typeof(bool) ? (T)(object)(bool)flag : (T)value;
    }

    private static void SetField(object target, string name, object value)
    {
        var field = target.GetType().GetField(name, Inst) ?? throw new MissingMemberException(target.GetType().Name + "." + name + " が無い");
        field.SetValue(target, field.FieldType == typeof(MotionFlag) && value is bool flag ? (MotionFlag)flag : value);
    }

    private static void Collect(VisualElement element, List<string> texts)
    {
        if (element.style.display.value == DisplayStyle.None) return;
        if (element is Label label) texts.Add((label.text ?? string.Empty).Replace("\n", string.Empty));
        if (element is Button button) texts.Add(button.text ?? string.Empty);
        foreach (var child in element.Children()) Collect(child, texts);
    }

    private static List<string> Texts(VisualElement root)
    {
        var texts = new List<string>();
        Collect(root, texts);
        return texts;
    }

    private static bool Has(VisualElement root, string text) => Texts(root).Contains(text);

    private static string Expect(string actual, string expected) =>
        actual == expected ? null : "実際 " + actual + " / 期待 " + expected;

    // ---- 序章の進め方（机の部品を通す） ----
    private static HqProposalView Desk(Probe p) => p.View.Desk ?? throw new InvalidOperationException("机が無い（札の画面のまま）");

    private static void EnterDesk(Probe p) => Call(p.View, "EnterDesk");

    private static HqProposalView.Proposal Proposal(Probe p, int index) => p.View.Script.Desk.Proposals[index];

    // 一覧の札を押して開く（SelectCover → 「○○の提案を開く」）
    private static HqProposalView.Proposal Open(Probe p, int index)
    {
        var desk = Desk(p);
        var proposal = Proposal(p, index);
        SetField(desk, "_animating", false);
        Call(desk, "SelectCover", proposal);
        Call(desk, "OpenCoveredProposal");
        SetField(desk, "_animating", false);
        return proposal;
    }

    // 判断を選び（差し戻しは理由も）、押印を押す。断られたら断りの文が _refusalNotice に残る
    private static string Stamp(Probe p, int index, HqProposalView.Decision decision, bool withReason = true)
    {
        var desk = Desk(p);
        Open(p, index);
        Call(desk, "StageDecision", decision);
        SetField(desk, "_animating", false);
        if (decision == HqProposalView.Decision.Return && withReason) Call(desk, "ChooseReturnCard", ReturnReason);
        Call(desk, "PressCommitDecision");
        SetField(desk, "_animating", false);
        return Field<string>(desk, "_refusalNotice");
    }

    private static string Approve(Probe p, int index) => Stamp(p, index, HqProposalView.Decision.Approve);

    // 場面の後の「次へ」の札（帯の右の枠）を確かめて押す
    // 場面 4 の承認の後に届く回覧に閲の印を押したことにする（届いていなければ何もしない）
    private static void ReadCirculation(Probe p)
    {
        var circulation = p.View.Script.Desk.Circulation?.Invoke();
        if (circulation != null) circulation.Read = true;
    }

    private static string PressNext(Probe p, string label = "次へ")
    {
        ReadCirculation(p);
        var desk = Desk(p);
        Call(desk, "ShowInbox");
        if (!Texts(desk.Root).Contains(label)) return "「" + label + "」の札が机に出ない";
        ReadCirculation(p); p.View.Script.Desk.OnNext();
        return null;
    }

    private static string PressStart(Probe p)
    {
        if (!p.View.InterludeShown) return "札の画面でない";
        EnterDesk(p);
        return null;
    }

    private static void FinishEnd(Probe p) => Call(p.View, "Finish", true);

    // 場面 1〜4 を順当に通す（本社 = hq 番目の案・支社 = 本社を除いた先頭 2 つの 1 番目）。場面 5 の練習の札の前まで
    private static string PlayScenes(Probe p, int hq)
    {
        EnterDesk(p);
        var refusal = Approve(p, hq);
        if (!string.IsNullOrEmpty(refusal)) return "場面 1 の承認が断られた: " + refusal;
        var error = PressNext(p);
        if (error != null) return error;
        EnterDesk(p);
        if (!string.IsNullOrEmpty(Approve(p, 0))) return "場面 2 の承認が断られた";
        Stamp(p, 1, HqProposalView.Decision.Reject);
        if ((error = PressNext(p)) != null) return error;
        EnterDesk(p);
        ReturnWithCard(p);
        if (!string.IsNullOrEmpty(Approve(p, 0))) return "場面 3 の直った案の承認が断られた";
        if ((error = PressNext(p)) != null) return error;
        EnterDesk(p);
        if (!string.IsNullOrEmpty(Approve(p, 0))) return "場面 4 の承認が断られた";
        return PressNext(p);
    }

    // 場面 stage の机まで進める（場面 2 は承認と却下の両方、場面 3 は差し戻して承認）
    private static void PlayTo(Probe p, int stage)
    {
        for (var scene = 0; scene < stage; scene++)
        {
            EnterDesk(p);
            if (scene == 2) ReturnWithCard(p);
            Approve(p, 0);
            if (scene == 1) Stamp(p, 1, HqProposalView.Decision.Reject);
            Call(Desk(p), "ShowInbox");
            ReadCirculation(p); p.View.Script.Desk.OnNext();
        }
        EnterDesk(p);
    }

    // 地図を開いて今の州を議題に加え、本社へ戻る（場面 5）
    private static void PickTopic(Probe p)
    {
        Call(p.View, "OpenMap");
        Call(Field<MapView>(p.View, "_map"), "ToggleMeetingTopic");
        Call(p.View, "GoTo", "hq");
    }

    // 場面 5 の机から経営会議の紙まで（地図で州→本社→経営会議を開く→会議を開く）。紙が地図の議題つきで出ていることを確かめる
    private static string OpenMeetingFromDesk(Probe p)
    {
        EnterDesk(p);
        if (p.View.Scene != PrologueScript.MeetingOpenScene) return "場面 5 の机でない";
        PickTopic(p);
        ReadCirculation(p); p.View.Script.Desk.OnNext();
        if (!p.View.StartWindowShown) return "確認の窓が出ない";
        Call(p.View, "TryStartMeeting");
        if (p.Shown == null || p.Shown.Topic == null) return "経営会議の紙が地図の議題つきで出ない";
        return null;
    }

    // 場面 1〜6 を最後まで通す。場面 5 の練習の札から、経営会議の確定（練習の選び）と次へで終わる
    private static string Play(Probe p, int hq)
    {
        var error = PlayScenes(p, hq);
        return error ?? PlayMeeting(p) ?? PlayNewspaperAndBoard(p);
    }

    private static string PlayMeeting(Probe p)
    {
        if (!p.View.InterludeShown) return "練習の札が出ていない";
        var error = OpenMeetingFromDesk(p);
        if (error != null) return error;
        p.Shown.Commit(new[] { 1, 0, 0, 0, 0, 0 }, new[] { "全国", "全国", "全国", "全国", "全国", "全国" }, 0);
        p.Shown.Next();
        return null;
    }

    // 場面 7・8（新聞と取締役会）を通して、開始の確認へ渡す。記事を開かなくても進み、添付の資料を開く前の記録は断られる
    private static string PlayNewspaperAndBoard(Probe p)
    {
        if (p.View.Scene != PrologueScript.NewspaperScene) return "新聞の場面でない（場面 " + p.View.Scene + "）";
        var newspaper = Field<NewspaperView>(p.View, "_newspaper");
        if (newspaper == null) return "新聞が出ていない";
        Call(newspaper, "PrimaryAction");
        if (p.View.Scene != PrologueScript.BoardScene) return "取締役会へ進まない（場面 " + p.View.Scene + "）";
        var board = Field<BoardView>(p.View, "_board");
        if (board == null) return "取締役会が出ていない";
        Call(board, "RecordReport");
        if (Field<bool>(board, "_reportRecorded")) return "添付の資料を開く前に記録できた";
        Call(board, "OpenMaterials");
        Call(board, "RecordReport");
        // 印の窓と幕は schedule で進むので、バッチでは後の処理を直接進める（既存の検査と同じ）
        SetField(board, "_documentTurning", false);
        if (!Field<bool>(board, "_reportRecorded")) return "添付の資料を開いても記録できない";
        Call(board, "StartNextPeriod");
        return p.Done == 1 ? null : "開始の確認へ渡らない（終わり " + p.Done + " 回）";
    }

    // 場面 7 の新聞から「取締役会へ進む」で取締役会の場面に入る（記事は開かなくてよい・Astra 決定 4）
    private static string OpenBoardFromNewspaper(Probe p)
    {
        if (p.View.Scene != PrologueScript.NewspaperScene) return "新聞の場面でない（場面 " + p.View.Scene + "）";
        var newspaper = Field<NewspaperView>(p.View, "_newspaper");
        if (newspaper == null) return "新聞が出ていない";
        Call(newspaper, "PrimaryAction");
        if (p.View.Scene != PrologueScript.BoardScene) return "取締役会へ進まない（場面 " + p.View.Scene + "）";
        return Field<BoardView>(p.View, "_board") == null ? "取締役会が組まれていない" : null;
    }

    // 場面 7: 記事を開かなくても「取締役会へ進む」で取締役会の場面に入る（断りは出ない）。新聞の一言は取締役会へ進む
    private static string NewspaperToBoardGate()
    {
        var p = NewProbe();
        var error = PlayScenes(p, 1) ?? PlayMeeting(p);
        if (error != null) return error;
        if (p.View.Scene != PrologueScript.NewspaperScene) return "新聞の場面でない（場面 " + p.View.Scene + "）";
        if (GuideText(p) != PrologueScript.NewspaperGuideLine) return "新聞の一言が違う: " + GuideText(p);
        Call(Field<NewspaperView>(p.View, "_newspaper"), "PrimaryAction");
        if (Has(p.View.Root, PrologueScript.ResultRefusal)) return "記事を開く前に断りの文が新聞に出た";
        if (p.View.Scene != PrologueScript.BoardScene) return "記事を開かずに取締役会へ進めない（場面 " + p.View.Scene + "）";
        return null;
    }

    // 場面 8: 添付の資料を開くまで記録は断られ（紙の下の一言）、案内は今の一手を社長の欄へ出す。記録の後は開始の確認への一言
    private static string BoardRecordNeedsSecondPage()
    {
        var p = NewProbe();
        var error = PlayScenes(p, 1) ?? PlayMeeting(p) ?? OpenBoardFromNewspaper(p);
        if (error != null) return error;
        var board = Field<BoardView>(p.View, "_board");
        if (GuideText(p) != PrologueScript.BoardMaterialGuideLine) return "取締役会の最初の案内が違う: " + GuideText(p);
        Call(board, "RecordReport");
        if (Field<bool>(board, "_reportRecorded")) return "添付の資料を開く前に記録できた";
        if (Field<string>(board, "_notice") != PrologueScript.MaterialNextRefusal) return "断りの文が紙の下に出ていない: " + Field<string>(board, "_notice");
        Call(board, "OpenMaterials");
        if (GuideText(p) != PrologueScript.BoardRecordGuideLine) return "資料を開いた後の案内が違う: " + GuideText(p);
        Call(board, "RecordReport");
        SetField(board, "_documentTurning", false);
        if (!Field<bool>(board, "_reportRecorded")) return "添付の資料を開いても記録できない";
        return GuideText(p) == PrologueScript.StartGuideLine ? null : "記録の後の一言が違う: " + GuideText(p);
    }

    // 場面 8 の名札: 固定の 4 人（朝倉・久世・水野・榎本）だけ名前を出し、固定でない人（aihara）の名札は空にする
    private static string BoardNamesFixedOnly()
    {
        var p = NewProbe();
        var error = PlayScenes(p, 1) ?? PlayMeeting(p) ?? OpenBoardFromNewspaper(p);
        if (error != null) return error;
        var input = Field<BoardInput>(Field<BoardView>(p.View, "_board"), "_in");
        foreach (var (key, name) in new[] { ("asakura", "朝倉 透"), ("kuze", "久世 修"), ("mizuno", "水野 圭"), ("enomoto", "榎本 茜") })
            if (input.PersonName(key) != name) return key + " の名前が違う: " + input.PersonName(key);
        return input.PersonName("aihara") == string.Empty ? null : "固定でない人（aihara）の名札が空でない: " + input.PersonName("aihara");
    }

    // 場面 8: 年度計画の札・閲覧資料の見出し・幕を出さず、記録の後の主ボタンは「開始の確認へ」で、押すと次の画面へ 1 回だけ渡る
    private static string BoardNoPlanNoCurtain()
    {
        var p = NewProbe();
        var error = PlayScenes(p, 1) ?? PlayMeeting(p) ?? OpenBoardFromNewspaper(p);
        if (error != null) return error;
        var board = Field<BoardView>(p.View, "_board");
        var input = Field<BoardInput>(board, "_in");
        if (input.PlanShown) return "年度計画の札を出す入力になっている";
        if (input.PeriodCurtain) return "幕を出す入力になっている";
        if (Has(board.Root, "年度計画")) return "年度計画の札の字が出ている";
        if (Has(board.Root, "閲覧資料")) return "「閲覧資料」の見出しが出ている";
        Call(board, "OpenMaterials");
        Call(board, "RecordReport");
        SetField(board, "_documentTurning", false);
        if (!Has(board.Root, "本編の開始へ")) return "記録の後に「開始の確認へ」が出ない";
        Call(board, "StartNextPeriod");
        if (p.Done != 1) return "次の画面へ渡らない、または 1 回で済まない（" + p.Done + " 回）";
        Call(board, "StartNextPeriod");
        return p.Done == 1 ? null : "次の画面への渡しが 2 回目で増えた";
    }

    // 場面 7・8 を通した前後で、本編の状態が変わらない（World・PendingWorld・Phase・判断の記録・ConfirmedPolicies・PendingMapTopic・RulesSession・PendingEffective）
    private static string BoardPathCoreUntouched()
    {
        GameRun.ResetAll();
        GameRun.StartNew(1L);
        var world = GameRun.World;
        var pending = GameRun.PendingWorld;
        var phase = GameRun.Phase;
        var policies = GameRun.World.Governance.Meeting.ConfirmedPolicies;
        var count = policies.Count;
        var topic = MeetingController.PendingMapTopic;
        object current = RulesSession.Current;
        object draft = RulesSession.Draft;
        object submitted = RulesSession.Submitted;
        var history = RulesSession.History.Count;
        var outcomes = GameRun.Outcomes;
        var outcomeCount = outcomes.Count;
        object pendingEffective = RulesSession.PendingEffective;
        var p = NewProbe();
        var error = Play(p, 1);
        if (error != null) return error;
        if (!ReferenceEquals(GameRun.World, world)) return "World が変わった";
        if (!ReferenceEquals(GameRun.PendingWorld, pending)) return "PendingWorld が変わった";
        if (GameRun.Phase != phase) return "Phase が変わった（前 " + phase + "・後 " + GameRun.Phase + "）";
        if (!ReferenceEquals(GameRun.World.Governance.Meeting.ConfirmedPolicies, policies) || policies.Count != count) return "ConfirmedPolicies が変わった";
        if (MeetingController.PendingMapTopic != topic) return "PendingMapTopic が変わった";
        if (!ReferenceEquals(GameRun.Outcomes, outcomes) || GameRun.Outcomes.Count != outcomeCount) return "ProposalOutcomes が変わった";
        if (!Equals(pendingEffective, RulesSession.PendingEffective)) return "RulesSession.PendingEffective が変わった";
        if (!Equals(current, RulesSession.Current) || !Equals(draft, RulesSession.Draft) || !Equals(submitted, RulesSession.Submitted) || RulesSession.History.Count != history) return "RulesSession が変わった";
        return null;
    }

    // 飛ばす（場面 7 の新聞・場面 8 の取締役会の上）: 確認の窓の「序章を飛ばす」で終わりが 1 回。既定の値に戻り、口は空になる
    private static string SkipOnScreen(bool board)
    {
        var p = NewProbe();
        var error = PlayScenes(p, 1) ?? PlayMeeting(p);
        if (error != null) return error;
        if (board) error = OpenBoardFromNewspaper(p);
        else if (p.View.Scene != PrologueScript.NewspaperScene) error = "新聞の場面でない（場面 " + p.View.Scene + "）";
        if (error != null) return error;
        Call(p.View, "Skip");
        if (p.Done != 0) return "確認の窓の前に終わった";
        if (!Has(p.View.Root, "序章を飛ばしますか")) return "確認の窓が出ない";
        Call(p.View, "ConfirmSkip");
        if (p.Done != 1) return "終わりが " + p.Done + " 回";
        Call(p.View, "ConfirmSkip");
        if (p.Done != 1) return "終わった後の飛ばすで増えた";
        if (HqProposalView.Script != null) return "飛ばした後も机の口に台本が残る";
        return Expect(GameRun.PrologueHqCity, GameRun.DefaultHqCity)
            ?? Expect(GameRun.PrologueBranchCity, GameRun.DefaultBranchCity)
            ?? (GameRun.ProloguePlayed ? "遊んだ印が立っている" : null);
    }

    // 取締役会から新聞へ戻っても取締役会は組み直さず、記録の状態を残す。戻った新聞からもう一度取締役会へ入れる
    private static string BoardReturnKeepsState()
    {
        var p = NewProbe();
        var error = PlayScenes(p, 1) ?? PlayMeeting(p) ?? OpenBoardFromNewspaper(p);
        if (error != null) return error;
        var board = Field<BoardView>(p.View, "_board");
        Call(board, "OpenMaterials");
        Call(board, "RecordReport");
        SetField(board, "_documentTurning", false);
        // 板の戻りの閉じる処理は schedule で進まないので、その続き（新聞を出す）を直接呼ぶ
        Call(p.View, "ShowNewspaper");
        if (p.View.Scene != PrologueScript.NewspaperScene) return "新聞へ戻らない";
        if (!ReferenceEquals(Field<BoardView>(p.View, "_board"), board)) return "取締役会が組み直された";
        error = OpenBoardFromNewspaper(p);
        if (error != null) return error;
        if (!ReferenceEquals(Field<BoardView>(p.View, "_board"), board)) return "戻った後に取締役会を組み直した";
        return Field<bool>(board, "_reportRecorded") ? null : "記録の状態が消えた";
    }

    // 押しの経路: ボタンの clicked を呼ぶ（GameRunCheck の InvokeClick と同じ反射）
    private static void InvokeClick(Button button) => typeof(Clickable)
        .GetMethod("Invoke", BindingFlags.NonPublic | BindingFlags.Instance)
        .Invoke(button.clickable, new object[] { null });

    // 押す箱が押しを取ることを Pick で確かめてから、clicked を呼ぶ。届かなければ、取った要素を理由に返す
    private static string PressButton(Probe p, VisualElement root, string className, string what)
    {
        var button = root.Q<Button>(className: className);
        if (button == null) return what + " の箱が無い（" + className + "）";
        var error = PickedAt(p, button, what);
        if (error != null) return error;
        InvokeClick(button);
        return null;
    }

    // 記録の頁の状態（記録・見た頁・資料の頁・詳細・頁送り中・閉じ中・断りの文）
    private static string BoardState(BoardView board) =>
        "（記録 " + Field<bool>(board, "_reportRecorded") + "・見た頁 " + Field<int>(Field<BoardInput>(board, "_in"), "_pageSeen") + "・資料の頁 " + Field<int>(board, "_materialPage") + "・詳細 " + Field<bool>(board, "_detailOpen") + "・頁送り中 " + (bool)Field<MotionFlag>(board, "_documentTurning") + "・閉じ中 " + (bool)Field<MotionFlag>(board, "_closing") + "・断り「" + Field<string>(board, "_notice") + "」）";

    // 場面 8 の記録を押しの経路で通す。添付の資料 → （任意で資料の ×）→ 職務報告を記録。資料は 1 頁で中の頁送りは無い
    private static string BoardRecordPath(bool closeMaterials)
    {
        var p = NewPanelProbe();
        var error = PlayScenes(p, 1) ?? PlayMeeting(p) ?? OpenBoardFromNewspaper(p);
        if (error != null) return error;
        var board = Field<BoardView>(p.View, "_board");
        var root = board.Root;
        if ((error = PressButton(p, root, "board__doc-materials", "添付の資料 ›")) != null) return error;
        if (Field<int>(Field<BoardInput>(board, "_in"), "_pageSeen") < 0) return "添付の資料を開いたのに見た印が付かない " + BoardState(board);
        if (closeMaterials && (error = PressButton(p, root, "paper-close", "資料の ×")) != null) return error;
        if ((error = PressButton(p, root, "board__footer-primary", "職務報告を記録")) != null) return error;
        return Field<bool>(board, "_reportRecorded") ? null : "記録の押しで記録されない " + BoardState(board);
    }

    private static string BoardRecordAfterClose() => BoardRecordPath(true);

    private static string BoardRecordOnSecondPage() => BoardRecordPath(false);

    // 添付の資料を開く前に記録を押すと、断りの一言が出て、社長の欄に重ならず読める位置にある
    private static string BoardRefusalVisible()
    {
        var p = NewPanelProbe();
        var error = PlayScenes(p, 1) ?? PlayMeeting(p) ?? OpenBoardFromNewspaper(p);
        if (error != null) return error;
        var board = Field<BoardView>(p.View, "_board");
        if ((error = PressButton(p, board.Root, "board__footer-primary", "職務報告を記録")) != null) return error;
        if (Field<string>(board, "_notice") != PrologueScript.MaterialNextRefusal) return "断りの一言が出ない " + BoardState(board);
        p.Holder.GetComponent<UIDocument>().rootVisualElement.panel.Pick(Vector2.zero);
        var notice = board.Root.Q(className: "board__band-notice");
        var line = board.Root.Q(className: "pres");
        if (notice == null || line == null) return "断りの一言か社長の欄が無い";
        var noticeBox = notice.worldBound;
        var lineBox = line.worldBound;
        return noticeBox.Overlaps(lineBox) ? "断りの一言が社長の欄に重なる: 一言 " + RectText(noticeBox) + " / 欄 " + RectText(lineBox) : null;
    }

    // 場面 1〜8 → 開始の確認を 1 本で通す。終わりは 1 回・経営会議の紙は本編へ戻る・口は空・本社と支社は序章の選び
    private static string FullRouteOnce()
    {
        var p = NewProbe();
        var error = Play(p, 0);
        if (error != null) return error;
        if (p.Done != 1) return "終わりが " + p.Done + " 回";
        if (p.Left != 1) return "経営会議の紙が本編へ戻らない（閉じた回数 " + p.Left + "）";
        if (HqProposalView.Script != null) return "終わりの後も口に台本が残る";
        return Expect(GameRun.PrologueHqCity, "グラハモ")
            ?? Expect(GameRun.PrologueBranchCity, "クレイガ")
            ?? (GameRun.ProloguePlayed ? null : "遊んだ印が立っていない");
    }

    // 序章の取締役会（報告の頁）: 件数・現金・決算の語・次期と第 2 号の行・発言の頁を出さず、記録の行は §4 P「報告・記録」の 3 文だけ（副PL 決定 (a)）
    private static string BoardReportNoFigures()
    {
        var p = NewProbe();
        var error = PlayScenes(p, 1) ?? PlayMeeting(p) ?? OpenBoardFromNewspaper(p);
        if (error != null) return error;
        var board = Field<BoardView>(p.View, "_board");
        var pageType = typeof(BoardView).GetNestedType("BoardPage", BindingFlags.NonPublic | BindingFlags.Public);
        var pageNames = ((Array)Call(board, "Pages")).Cast<object>().Select(page => page.ToString()).ToList();
        if (pageNames.Contains("Remarks")) return "序章の取締役会に発言の頁が出ている";
        var forbidden = new[] { "0件", "0 件", "0.0", "億ドル", "万人", "確定決算", "決算値", "次期予定", "翌四半期の予定", "第2号" };
        foreach (var name in new[] { "Materials", "Record" })
        {
            Call(board, "OpenPage", Enum.Parse(pageType, name));
            // 添付の資料は 1 頁にまとめ、新聞と同じ教材の比較（現金・加入者の前後）も同じ頁に載る（20261121-eaea139a）。その 2 行だけは数字を許す
            var texts = Texts(board.Root).Where(text => name != "Materials" || !(text.StartsWith("現金　", StringComparison.Ordinal) || text.StartsWith("加入者　", StringComparison.Ordinal))).ToList();
            foreach (var word in forbidden)
                if (texts.Any(text => text.Contains(word))) return name + " の頁に「" + word + "」が出ている";
        }
        var recordTexts = Texts(board.Root);
        foreach (var line in new[] { "練習の判断と結果を報告します。", "上場の準備を承認した", "会議の方針を確定した" })
            if (!recordTexts.Contains(line)) return "記録の行が出ない: " + line;
        return null;
    }

    // 開始の確認: 序章を完走して来たときは「準備ができたら始めます。」を出し、飛ばしたときは出さない（G・design-v3 §4）
    private static string FoundingReadyLine()
    {
        GameRun.ProloguePlayed = true;
        var played = new FoundingView(() => { }, () => { });
        var line = played.Root.Q<Label>("foundingReadyLine");
        if (line == null) return "完走したのに「準備ができたら始めます。」が出ない";
        if (line.text != PrologueScript.StartGuideLine) return "一言の文が違う: " + line.text;
        GameRun.ProloguePlayed = false;
        var skipped = new FoundingView(() => { }, () => { });
        return skipped.Root.Q<Label>("foundingReadyLine") == null ? null : "飛ばしたのに「準備ができたら始めます。」が出ている";
    }

    // 序章の報告（副PL の P1）: 要約・本文・証拠の頁は出さず、報告を開いたときの最初の頁は資料の 1 頁目
    private static string BoardReportFirstPageIsMaterials()
    {
        var p = NewProbe();
        var error = PlayScenes(p, 1) ?? PlayMeeting(p) ?? OpenBoardFromNewspaper(p);
        if (error != null) return error;
        var board = Field<BoardView>(p.View, "_board");
        var pageNames = ((Array)Call(board, "Pages")).Cast<object>().Select(page => page.ToString()).ToList();
        foreach (var empty in new[] { "Summary", "Body", "Evidence" })
            if (pageNames.Contains(empty)) return "序章の報告に空の頁が出ている: " + empty;
        Call(board, "OpenCurrentDetail");
        if (pageNames.Count == 0 || pageNames[0] != "Materials" || (int)Call(board, "PageIndex") != 0) return "報告を開いたときの最初の頁が資料でない";
        return Has(board.Root, "1　" + PrologueScript.JudgmentsTitle) ? null : "資料の 1 頁目が出ていない";
    }

    // 開始の確認の一言が、札の列（3 つ）と「序章で選んだこと」の行に重ならない。位置は style の値で比べ、札が読めないときは空振りさせない
    private static string FoundingReadyLineClear()
    {
        GameRun.ProloguePlayed = true;
        var played = new FoundingView(() => { }, () => { });
        GameRun.ProloguePlayed = false;
        var ready = played.Root.Q<Label>("foundingReadyLine");
        var chips = played.Root.Query<Label>(className: "founding__chip").ToList();
        var line = played.Root.Q<Label>("foundingPrologueLine");
        if (ready == null) return "完走したのに「準備ができたら始めます。」が出ない";
        if (line == null || chips.Count != 3 || ready.style.width.value.value <= 0f) return "札と一言の位置が読めない（検査が空振りする）";
        foreach (var other in chips.Append(line))
            if (Overlaps(ready, other)) return "一言が「" + other.text + "」と重なる";
        return null;
    }

    private static bool Overlaps(VisualElement a, VisualElement b) =>
        a.style.left.value.value < b.style.left.value.value + b.style.width.value.value
        && b.style.left.value.value < a.style.left.value.value + a.style.width.value.value
        && a.style.top.value.value < b.style.top.value.value + b.style.height.value.value
        && b.style.top.value.value < a.style.top.value.value + a.style.height.value.value;

    // 画面に出ている社長の欄の案内の一言（机・経営会議・新聞・取締役会の下の帯）。隠れている欄は数えない
    private static string GuideText(Probe p)
    {
        var scope = p.Holder != null ? p.Holder.GetComponent<UIDocument>().rootVisualElement : p.View.Root;
        scope.panel?.Pick(Vector2.zero);
        string found = null;
        scope.Query<Label>(name: "pres-line").ForEach(label => { if (found == null && ShownInTree(label)) found = label.text; });
        return found;
    }

    private static bool ShownInTree(VisualElement element)
    {
        for (var e = element; e != null; e = e.parent)
            if (e.style.display.value == DisplayStyle.None || e.style.visibility.value == Visibility.Hidden) return false;
        return true;
    }

    // 案内の紙（prologueGuide）は出ない。案内の一言は下の帯の社長の欄へ出す（Astra 決定 1）
    private static string NoGuidePaper()
    {
        var p = NewProbe();
        var error = PlayScenes(p, 1) ?? PlayMeeting(p) ?? OpenBoardFromNewspaper(p);
        if (error != null) return error;
        if (p.View.Root.Q("prologueGuide") != null || p.View.Root.Q("prologueGuideOpen") != null) return "案内の紙が出ている";
        return GuideText(p) == PrologueScript.BoardMaterialGuideLine ? null : "取締役会の下の帯の一言が違う: " + GuideText(p);
    }

    // 経営会議（場面 6）の左の議題の見出しが、上の序章の年度の札に重ならない（Astra 崩れの直し・会議の左の見出し）
    private static string AgendaHeadingVisible()
    {
        var p = NewMeetingPanelProbe();
        var error = PlayScenes(p, 1) ?? MeetingShownDesk(p);
        if (error != null) return error;
        var host = p.Holder.GetComponent<UIDocument>().rootVisualElement;
        host.panel?.Pick(Vector2.zero);
        var heading = host.Q(className: "meeting-agenda-heading");
        var tag = Field<Label>(p.View, "_yearTag");
        if (heading == null || tag == null) return "議題の見出しか年度の札が無い";
        // 画面に出ていない札の矩形は NaN になり、比べると常に偽になるので、正の数でない物は落とす
        if (!(tag.worldBound.width > 0f) || !(tag.worldBound.height > 0f)) return "年度の札のレイアウトが無い（画面に出ていない）";
        return heading.worldBound.Overlaps(tag.worldBound) ? "議題の見出しが年度の札に隠れる: 見出し " + RectText(heading.worldBound) + " / 札 " + RectText(tag.worldBound) : null;
    }

    // 数字（半角と全角）。報告の紙の文に数字を含めない検査で使う
    private static readonly char[] DigitChars = "0123456789０１２３４５６７８９".ToCharArray();

    // 序章の机では秘書の箱を出さない（一言は下の帯の社長の欄）。箱の中の一言は組まれたまま、表示の状態で見る
    private static string NoSecretaryBox()
    {
        var p = NewPanelProbe();
        EnterDesk(p);
        var speech = Desk(p).Root.Q<Label>("hqSecretarySpeech");
        if (speech == null) return "秘書の箱の一言が無い";
        return ShownInTree(speech) ? "序章の机に秘書の箱が出ている" : null;
    }

    // 取締役会の報告の紙（場面 8）: 見出しと 3 項目（決めたこと・判断の根拠・今後の確認事項）が出て、どれも空でなく数字を含まない
    private static string ReportPaperRows()
    {
        var p = NewProbe();
        var error = PlayScenes(p, 1) ?? PlayMeeting(p) ?? OpenBoardFromNewspaper(p);
        if (error != null) return error;
        var rows = p.View.Script.ReportRows();
        if (rows.Length != 3) return "報告の項目が 3 つでない: " + rows.Length;
        foreach (var row in rows)
        {
            if (string.IsNullOrEmpty(row.Text)) return row.Label + " が空";
            if (row.Text.IndexOfAny(DigitChars) >= 0) return row.Label + " に数字がある: " + row.Text;
        }
        if (PrologueScript.ReportHeading.IndexOfAny(DigitChars) >= 0) return "見出しに数字がある";
        var board = Field<BoardView>(p.View, "_board");
        var texts = Texts(board.Root);
        if (!texts.Contains(PrologueScript.ReportHeading)) return "見出しが画面に出ていない";
        foreach (var row in rows)
            if (!texts.Contains(row.Label + "　" + row.Text)) return row.Label + " が画面に出ていない";
        return null;
    }

    // 机（場面 1）の下の帯に、秘書の箱と同じ今の一手が出る
    private static string DeskBandLine()
    {
        var p = NewPanelProbe();
        EnterDesk(p);
        var text = GuideText(p);
        return text == "本社を置く都市を決めます。" ? null : "机の下の帯の一言が違う: " + text;
    }

    // ---- 検査 ----
    // 場面 3 の差し戻し（理由を選んで押印）
    private static void ReturnWithCard(Probe p)
    {
        Stamp(p, 0, HqProposalView.Decision.Return);
        ReadSecondPage(p);
    }

    // 場面 3 の直った案を開き、紙の下の「次の頁」で 2 頁目を開く（2 頁目を読むまで承認は断られる）
    private static void ReadSecondPage(Probe p)
    {
        Open(p, 0);
        Call(Desk(p), "ChangeDeskPage", 1, 2);
    }

    // 場面 2: 承認だけでは次へが出ず、次へを呼んでも場面は進まない（もう一案の却下が要る）
    private static string BranchApproveOnlyNoNext()
    {
        var p = NewProbe();
        PlayTo(p, 1);
        if (Approve(p, 0) != string.Empty) return "1 件目の承認が断られた";
        if (Texts(Desk(p).Root).Contains("次へ")) return "承認だけで「次へ」が出ている";
        if (p.View.Script.Done) return "承認だけで場面が済んだ";
        ReadCirculation(p); p.View.Script.Desk.OnNext();
        if (p.View.Scene != 1) return "承認だけで次の場面へ進んだ（場面 " + (p.View.Scene + 1) + "）";
        return Speech(p) == "残りも却下します。" ? null : "秘書の一言が違う: " + Speech(p);
    }

    // 場面 3: 差し戻しは関連書類なしで通る（本編の稟議に関連書類は無い）。案内は稟議書の費用の欄を読ませる
    private static string HrReturnFromPaper()
    {
        var p = NewProbe();
        PlayTo(p, 2);
        if (Speech(p) != "費用の欄を読んで差し戻します。") return "秘書の一言が違う: " + Speech(p);
        if (Stamp(p, 0, HqProposalView.Decision.Return) != string.Empty) return "差し戻しが断られた";
        return Proposal(p, 0).Version == 2 ? null : "差し戻しの後の版が 2 でない: " + Proposal(p, 0).Version;
    }

    // 場面 4: 承認すると本編が始まります。は、場面の机にも承認の後にも出ない
    private static string ListingCirculation()
    {
        var p = NewProbe();
        PlayTo(p, 3);
        var desk = p.View.Script.Desk;
        if (desk.Circulation?.Invoke() != null) return "承認の前に回覧が届いている";
        if (!string.IsNullOrEmpty(Approve(p, 0))) return "場面 4 の承認が断られた";
        var circulation = desk.Circulation?.Invoke();
        if (circulation == null || circulation.Read) return "承認の後に未読の回覧が届かない";
        if (desk.IsDone()) return "回覧を読む前に場面が済んでいる";
        Call(Desk(p), "ShowInbox");
        if (Texts(Desk(p).Root).Contains("次へ")) return "回覧を読む前に「次へ」が出ている";
        if (Speech(p) != "回覧を開いて閲の印を押します。") return "回覧を開くよう言わない: " + Speech(p);
        if (!Texts(Desk(p).Root).Any(t => t.Contains(circulation.Title.Substring(0, 4)))) return "回覧の箱に回覧の札が出ない";
        Call(Desk(p), "OpenScriptCirculation", circulation);
        var stamp = Desk(p).Root.Q<Button>(className: "hq__script-circ-stamp") ?? Desk(p).Root.panel?.visualTree.Q<Button>(className: "hq__script-circ-stamp");
        if (stamp == null) return "回覧の紙に閲の印の札が無い";
        circulation.Read = true;
        circulation.OnRead?.Invoke();
        Call(Desk(p), "CloseScriptCirculation");
        if (!desk.IsDone()) return "閲の印の後も場面が済まない";
        return PressNext(p);
    }

    private static string ListingChairLines()
    {
        var p = NewProbe();
        PlayTo(p, 3);
        var desk = p.View.Script.Desk;
        var proposal = Proposal(p, 0);
        var lines = desk.ChairLinesAfter?.Invoke(proposal, HqProposalView.Decision.Approve);
        if (lines == null || lines.Length != 6) return "場面 4 の承認の後に議長の行が 6 つ無い";
        if (desk.ChairLinesAfter(proposal, HqProposalView.Decision.Reject) != null) return "却下でも議長の行を返す";
        foreach (var line in lines)
        {
            var rows = line.Split('\n');
            if (rows.Length > 3) return "吹き出しが 3 行を超える: " + line;
            foreach (var row in rows)
                if (row.Length > 12) return "1 行が 12 字を超える: " + row;
        }
        var joined = string.Concat(lines).Replace("\n", string.Empty);
        if (!joined.Contains("上場を目指すと聞いた。") || !joined.Contains("社長解任だ。") || !joined.Contains("……期待を裏切らないでくれたまえ。")) return "ユーザーの台詞と字が違う";
        var early = NewProbe();
        PlayTo(early, 2);
        return early.View.Script.Desk.ChairLinesAfter(Proposal(early, 0), HqProposalView.Decision.Approve) == null ? null : "場面 3 でも議長の行を返す";
    }

    private static string ListingNoStartLine()
    {
        const string banned = "承認すると本編が始まります。";
        var p = NewProbe();
        PlayTo(p, 3);
        if (Has(p.View.Root, banned)) return "場面 4 の机に出ている";
        Approve(p, 0);
        return Has(p.View.Root, banned) ? "承認の後に出ている" : null;
    }

    // 飛ばす: 確認の窓に題と 2 文が出て、続けるでは閉じるだけで終わらない。窓の「序章を飛ばす」で一度だけ終わる
    private static string SkipWindow()
    {
        var p = NewProbe();
        EnterDesk(p);
        Call(p.View, "Skip");
        var root = p.View.Root;
        if (!Has(root, "序章を飛ばしますか")) return "窓の題が無い";
        if (!Has(root, "序章で選んだ本社と支社の都市は、最初の都市に戻ります。")) return "1 文目が無い";
        if (!Has(root, "本編では操作の案内は出ません。")) return "2 文目が無い";
        if (!Has(root, "序章を続ける")) return "「序章を続ける」が無い";
        Call(p.View, "CloseSkipWindow");
        if (root.Q("prologueSkipWindow") != null) return "続けるで窓が閉じない";
        if (p.Done != 0) return "続けるで終わった";
        Call(p.View, "Skip");
        Call(p.View, "ConfirmSkip");
        if (p.Done != 1) return "窓の「序章を飛ばす」で終わりが " + p.Done + " 回";
        Call(p.View, "ConfirmSkip");
        return p.Done == 1 ? null : "終わった後の確認で増えた";
    }

    // 序章の操作で、経営会議の確定の札（ConfirmedPolicies）・地図の議題（PendingMapTopic）・規則の場（RulesSession）が変わらない
    // 場面 2 の一言: 先に却下したら「もう一案を承認します。」、先に承認したら「もう一案を却下します。」（fix-after-v3-2 の 3）
    private static string BranchRejectFirstLine()
    {
        var p = NewProbe();
        PlayTo(p, 1);
        Stamp(p, 0, HqProposalView.Decision.Reject);
        if (Speech(p) != "もう1つを承認します。") return "先に却下した後の一言が違う: " + Speech(p);
        p = NewProbe();
        PlayTo(p, 1);
        Approve(p, 0);
        return Speech(p) == "残りも却下します。" ? null : "先に承認した後の一言が違う: " + Speech(p);
    }

    // 序章の差し戻しの「押すとこうなる」は本編の上限（あと N 回・未決箱に残る）を出さない（fix-after-v3-2 の 2）
    private static string ReturnOutcomeNoLimit()
    {
        var p = NewProbe();
        PlayTo(p, 2);
        Open(p, 0);
        var lines = (List<string>)Call(Desk(p), "DecisionOutcomeLines", HqProposalView.Decision.Return);
        if (lines.Count == 0) return "押すとこうなる箱の行が空";
        var limit = lines.FirstOrDefault(line => line.Contains("あと") || line.Contains("未決箱に残ります"));
        return limit == null ? null : "本編の上限の行が出ている: " + limit;
    }

    // 固定の 4 人の名前は定義どおりで、予定の種（GameRun の _plannedSeed）を引かない。固定以外は例外
    private static string FixedNameNoSeed()
    {
        var savedPlanned = StaticField<long>(typeof(GameRun), "_plannedSeed");
        try { return FixedNameNoSeedBody(); }
        finally { SetStatic(typeof(GameRun), "_plannedSeed", savedPlanned); }
    }

    private static string FixedNameNoSeedBody()
    {
        SetStatic(typeof(GameRun), "_plannedSeed", 0L);
        var names = new[] { ("asakura", "朝倉 透"), ("kuze", "久世 修"), ("mizuno", "水野 圭"), ("enomoto", "榎本 茜") };
        foreach (var (key, name) in names)
            if (PersonRoster.FixedNameOf(key) != name) return key + " の名前が違う: " + PersonRoster.FixedNameOf(key);
        if (StaticField<long>(typeof(GameRun), "_plannedSeed") != 0L) return "FixedNameOf が予定の種を引いた";
        try
        {
            PersonRoster.FixedNameOf("aihara");
            return "固定でない人（aihara）の名前が返った";
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    // 順当な道（場面 1〜6）の前後で、予定の種・MasterSeed・PersonRoster の作った種が変わらない（予定の種は先に決めて読んでおく）
    private static string PlannedSeedUntouched()
    {
        GameRun.ResetAll();
        var master = GameRun.MasterSeed;
        var built = StaticField<long>(typeof(PersonRoster), "_builtSeed");
        var savedPlanned = StaticField<long>(typeof(GameRun), "_plannedSeed");
        var savedTable = StaticField<object>(typeof(PersonRoster), "_built");
        // 種と名簿は先に 0・null にする（読んで先に決める形だと、序章の中の書き込みが見えない）。比べるのは静的の字段で、getter は通さない
        SetStatic(typeof(GameRun), "_plannedSeed", 0L);
        SetStatic(typeof(PersonRoster), "_built", (object)null);
        try
        {
            var error = TypicalPath();
            if (error != null) return error;
            if (StaticField<long>(typeof(GameRun), "_plannedSeed") != 0L) return "予定の種が変わった（序章が種を決めた）";
            if (GameRun.MasterSeed != master) return "MasterSeed が変わった";
            if (StaticField<long>(typeof(PersonRoster), "_builtSeed") != built) return "PersonRoster の作った種が変わった";
            if (StaticField<object>(typeof(PersonRoster), "_built") != null) return "PersonRoster の名簿が組まれた（序章が名前を引いた）";
            return null;
        }
        finally
        {
            SetStatic(typeof(GameRun), "_plannedSeed", savedPlanned);
            SetStatic(typeof(PersonRoster), "_built", savedTable);
        }
    }

    // 序章の口（UI/Prologue の .cs）が、種から名前を引く PersonRoster の口を呼んでいないか（字の上の検査）
    private static string PrologueNoRosterCall()
    {
        var calls = new[] { "PersonRoster.NameOf(", "PersonRoster.Find(", "PersonRoster.TryFind(", "PersonRoster.SurnameOf(" };
        foreach (var file in Directory.GetFiles(Path.Combine(Application.dataPath, "UI", "Prologue"), "*.cs"))
        {
            var text = File.ReadAllText(file);
            foreach (var call in calls)
                if (text.Contains(call)) return Path.GetFileName(file) + " が " + call + " を呼んでいる";
        }
        return null;
    }

    private static T StaticField<T>(Type type, string name) =>
        (T)(type.GetField(name, Stat) ?? throw new MissingMemberException(type.Name + "." + name + " が無い")).GetValue(null);

    private static void SetStatic<T>(Type type, string name, T value) =>
        (type.GetField(name, Stat) ?? throw new MissingMemberException(type.Name + "." + name + " が無い")).SetValue(null, value);

    // 要素ごとの中身を、名前つきの字段と性質の並びにする（件数と参照だけでは要素の書き換えが見えない）
    private static string Snapshot(System.Collections.IEnumerable items)
    {
        var parts = new List<string>();
        foreach (var item in items) parts.Add(Describe(item, 0));
        return string.Join(";", parts);
    }

    private static string Describe(object item, int depth)
    {
        if (item == null) return "null";
        var type = item.GetType();
        if (type.IsPrimitive || type.IsEnum || item is string) return item.ToString();
        if (depth >= 2) return type.Name;
        var text = new StringBuilder("{");
        foreach (var field in type.GetFields(Inst)) text.Append(field.Name).Append('=').Append(Describe(field.GetValue(item), depth + 1)).Append(',');
        foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
            if (property.CanRead && property.GetIndexParameters().Length == 0) text.Append(property.Name).Append('=').Append(Describe(property.GetValue(item), depth + 1)).Append(',');
        return text.Append('}').ToString();
    }

    // 序章の地図（全国地図）は「全国集計」を出さず、本編の地図は今どおり出す（MapView の入力元 NationalOff）
    private static string PrologueMapNoNational()
    {
        var p = NewProbe();
        Call(p.View, "OpenMap");
        var map = Field<MapView>(p.View, "_map");
        if (map == null) return "序章の地図が開かない";
        // 全国集計の札は本編からも消した。全国の面を出すか（海を押したとき）は入力元の NationalOff で決まる
        bool Off(MapView m) => ((MapView.MapSource)typeof(MapView).GetField("_source", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(m)).NationalOff;
        if (!Off(map)) return "序章の地図で全国の面を出せる（NationalOff が偽）";
        return Off(new MapView()) ? "本編の地図で全国の面を出せない（NationalOff が真）" : null;
    }

    // 経営会議の範囲の札（▼）は序章に出さない（範囲は字だけ）
    private static string MeetingScopeNotPicked()
    {
        var p = NewPageProbe();
        var error = PlayScenes(p, 1) ?? OpenMeetingFromDesk(p);
        if (error != null) return error;
        var root = p.Holder.GetComponent<UIDocument>().rootVisualElement;
        return Texts(root).Any(text => text.Contains("▼")) ? "序章の経営会議に範囲の札（▼）が出ている" : null;
    }

    // 序章で範囲を変えて終えても、本編の会議の範囲は全国のまま（序章の決めは本編の会議へ残さない）
    private static string MeetingScopeStaysNation()
    {
        var p = NewPageProbe();
        var error = PlayScenes(p, 1) ?? OpenMeetingFromDesk(p);
        if (error != null) return error;
        foreach (var policy in Field<System.Collections.IEnumerable>(p.Meeting, "_policies")) SetField(policy, "Scope", "東京");
        FinishEnd(p);
        foreach (var policy in Field<System.Collections.IEnumerable>(p.Meeting, "_policies"))
            if (Field<string>(policy, "Scope") != "全国") return "序章を終えた後も本編の範囲が変わったまま: " + Field<string>(policy, "Scope");
        return p.Done == 1 ? null : "終わりが " + p.Done + " 回";
    }

    // 本編の期 1 の差し戻し: 「押すとこうなる」は残りの回数と「未決箱に残ります。」を出す（序章の ReturnOutcomeNoLimit の対）
    private static string ReturnOutcomeLimitInPeriodOne()
    {
        GameRun.ResetAll();
        GameRun.StartNew(1L);
        var view = new HqProposalView(() => { });
        var shared = (List<HqProposalView.Proposal>)typeof(HqProposalView).GetField("SharedProposals", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        if (shared == null || shared.Count == 0) return "本編の机に稟議が無い（前提）";
        var proposal = shared[0];
        Call(view, "SelectCover", proposal);
        Call(view, "OpenCoveredProposal");
        Call(view, "FinishOpeningPresenter", proposal);
        SetField(view, "_animating", false);
        var lines = (List<string>)Call(view, "DecisionOutcomeLines", HqProposalView.Decision.Return);
        if (!lines.Contains("あと2回差し戻せます。")) return "残りの回数の行が無い: " + string.Join(" / ", lines);
        return lines.Contains("未決箱に残ります。") ? null : "未決箱に残る行が無い: " + string.Join(" / ", lines);
    }

    private static string CoreExtraUntouched()
    {
        GameRun.ResetAll();
        GameRun.StartNew(1L);
        var policies = GameRun.World.Governance.Meeting.ConfirmedPolicies;
        var count = policies.Count;
        // 要素ごとの中身を比べる（件数と参照だけでは要素の書き換えが見えない）。本編の札が空でも比べられるよう 1 枚入れ、検査の後に外す
        var seed = new Carrier.Core.Model.PolicyCard { Id = 9001, PolicyKind = 1, RegionId = 0, Strength = 2 };
        policies.Add(seed);
        count = policies.Count;
        var policySnapshot = Snapshot(policies);
        var topic = MeetingController.PendingMapTopic;
        object current = RulesSession.Current;
        object draft = RulesSession.Draft;
        object submitted = RulesSession.Submitted;
        var history = RulesSession.History.Count;
        var outcomes = GameRun.Outcomes;
        var outcomeCount = outcomes.Count;
        var outcomeSnapshot = Snapshot(outcomes);
        object pending = RulesSession.PendingEffective;
        var p = NewProbe();
        PlayTo(p, 3);
        Stamp(p, 0, HqProposalView.Decision.Reject);
        Approve(p, 0);
        PressNext(p);
        FinishEnd(p);
        var sameList = ReferenceEquals(GameRun.World.Governance.Meeting.ConfirmedPolicies, policies) && policies.Count == count;
        var policiesAfter = Snapshot(GameRun.World.Governance.Meeting.ConfirmedPolicies);
        policies.Remove(seed);
        if (!sameList) return "ConfirmedPolicies が変わった";
        if (policiesAfter != policySnapshot) return "ConfirmedPolicies の中身（要素の字段）が変わった";
        if (MeetingController.PendingMapTopic != topic) return "PendingMapTopic が変わった";
        if (!ReferenceEquals(GameRun.Outcomes, outcomes) || GameRun.Outcomes.Count != outcomeCount) return "GameRun.ProposalOutcomes（Outcomes）が変わった";
        if (Snapshot(GameRun.Outcomes) != outcomeSnapshot) return "ProposalOutcomes の中身（要素の字段）が変わった";
        if (!Equals(pending, RulesSession.PendingEffective)) return "RulesSession.PendingEffective が変わった";
        if (!Equals(current, RulesSession.Current) || !Equals(draft, RulesSession.Draft) || !Equals(submitted, RulesSession.Submitted) || RulesSession.History.Count != history) return "RulesSession が変わった";
        return null;
    }

    private static string FirstScene()
    {
        var p = NewProbe();
        if (!Has(p.View.Root, "1年度：会社を作る")) return "1 年度の札が無い";
        if (!p.View.InterludeShown) return "札の画面で始まらない";
        if (HqProposalView.Script == null) return "口に台本が入っていない";
        return Has(p.View.Root, "創業時の会社の姿") && Has(p.View.Root, "なし") ? null : "創業時の会社の姿の札（拠点 なし）が無い";
    }

    private static string DeskParts()
    {
        var p = NewProbe();
        if (PressStart(p) != null) return "机へ進めない";
        var desk = Desk(p);
        for (var i = 1; i <= 3; i++)
            if (!(desk.Root.Q<VisualElement>("proposal-paper-00" + i) is Button)) return "未決箱の札 00" + i + " が押せる札として無い";
        if (!Texts(desk.Root).Any(t => t.Contains("の稟議を開く"))) return "「の稟議を開く」が無い";
        Open(p, 0);
        if (desk.Root.Q<VisualElement>("hqDecisionApprove") == null) return "承認の判断が出ない";
        if (desk.Root.Q<VisualElement>("hqDecisionReject") == null) return "却下の判断が出ない";
        if (desk.Root.Q<VisualElement>("hqDecisionReturn") != null) return "差し戻せない案（本社）に差し戻しが出ている";
        if (desk.Root.Q<VisualElement>("hqSecretarySpeech") == null) return "秘書の箱が無い";
        Call(desk, "StageDecision", HqProposalView.Decision.Approve);
        if (!Texts(desk.Root).Contains("承認を押印")) return "「承認を押印」の 2 段目が出ない";
        Call(desk, "PressCommitDecision");
        if (desk.Root.Q<VisualElement>("hqReceiptStamp") == null) return "押印の後に判子が出ない";
        return Has(desk.Root, "承認") ? null : "承認の判子の字が無い";
    }

    private static string DeskWithout()
    {
        var p = NewProbe();
        EnterDesk(p);
        var desk = Desk(p);
        if (desk.Root.Q<VisualElement>("appHeader") != null) return "上の帯が出ている";
        var texts = Texts(desk.Root);
        foreach (var banned in new[] { "経営会議を開く", "回覧", "未読", "現金", "確保済み", "使える額" })
            if (texts.Any(t => t.Contains(banned))) return "「" + banned + "」が出ている";
        Open(p, 0);
        texts = Texts(desk.Root);
        foreach (var banned in new[] { "経営会議を開く", "現金", "確保済み", "使える額", "議長の警告" })
            if (texts.Any(t => t.Contains(banned))) return "紙を開くと「" + banned + "」が出る";
        return null;
    }

    private static string NoCashWords()
    {
        var p = NewProbe();
        EnterDesk(p);
        var desk = Desk(p);
        Open(p, 0);
        if (!Texts(desk.Root).Any(t => t.StartsWith("申請額：", StringComparison.Ordinal))) return "「申請額：」が出ない";
        if (Texts(desk.Root).Any(t => t.Contains("今四半期の申請額"))) return "「今四半期の申請額」が出ている";
        Call(desk, "StageDecision", HqProposalView.Decision.Approve);
        var trial = string.Join(" / ", Texts(desk.Root));
        foreach (var banned in new[] { "使える額", "確保済み", "確保額", "現金" })
            if (trial.Contains(banned)) return "押す前の試算に「" + banned + "」が出ている";
        Call(desk, "PressCommitDecision");
        trial = string.Join(" / ", Texts(desk.Root));
        foreach (var banned in new[] { "使える額", "確保済み", "確保額", "現金", "新聞" })
            if (trial.Contains(banned)) return "判断控えに「" + banned + "」が出ている";
        // 差し戻しの試算（押すとこうなる）にも現金の語を出さない
        var q = NewProbe();
        PlayTo(q, 2);
        var returnDesk = Desk(q);
        Open(q, 0);
        Call(returnDesk, "StageDecision", HqProposalView.Decision.Return);
        trial = string.Join(" / ", Texts(returnDesk.Root));
        foreach (var banned in new[] { "使える額", "確保済み", "確保額", "現金" })
            if (trial.Contains(banned)) return "差し戻しの試算に「" + banned + "」が出ている";
        return trial.Contains("押すとこうなる") ? null : "差し戻しの試算の箱が出ない";
    }

    private static string TypicalPath()
    {
        var p = NewProbe();
        var error = PlayScenes(p, 1);
        if (error != null) return error;
        if (p.Done != 0) return "練習の札の前に終わりが呼ばれた";
        if (!Has(p.View.Root, PrologueScript.PracticeLabel)) return "練習の札が出ない";
        error = PlayMeeting(p) ?? PlayNewspaperAndBoard(p);
        if (error != null) return error;
        if (p.Done != 1) return "終わりが " + p.Done + " 回";
        if (p.Left != 1) return "経営会議の紙が本編へ戻らない（閉じた回数 " + p.Left + "）";
        if (HqProposalView.Script != null) return "終わりの後も口に台本が残る";
        return Expect(GameRun.PrologueHqCity, "クレイガ")
            ?? Expect(GameRun.PrologueBranchCity, "グラハモ")
            ?? (GameRun.ProloguePlayed ? null : "遊んだ印が立っていない");
    }

    private static string NextOnlyWhenDone()
    {
        var p = NewProbe();
        for (var scene = 0; scene < PrologueScript.MeetingOpenScene; scene++)
        {
            EnterDesk(p);
            var desk = Desk(p);
            Call(desk, "ShowInbox");
            if (Texts(desk.Root).Contains("次へ")) return "場面 " + (scene + 1) + ": 判断の前に「次へ」が出ている";
            if (scene == 2) ReturnWithCard(p);
            if (scene == 1)
            {
                Approve(p, 0);
                if (Texts(desk.Root).Contains("次へ")) return "場面 2: 承認だけで「次へ」が出ている";
                Stamp(p, 1, HqProposalView.Decision.Reject);
            }
            else Approve(p, 0);
            // 場面 4 は承認の後に届く回覧の閲の印まで済ませてから（ListingCirculation が回覧の前に「次へ」が出ないことを見る）
            if (scene == 3)
            {
                ReadCirculation(p);
                Call(desk, "ShowInbox");
            }
            if (!Texts(desk.Root).Contains("次へ")) return "場面 " + (scene + 1) + ": 判断が済んだのに「次へ」が出ない";
            ReadCirculation(p); p.View.Script.Desk.OnNext();
        }
        return Has(p.View.Root, PrologueScript.PracticeLabel) ? null : "場面 4 の後に練習の札が出ない";
    }

    private static string SkipAt(int stage, bool deep)
    {
        var p = NewProbe();
        if (deep)
        {
            PlayTo(p, stage);
            if (stage == 3) Stamp(p, 0, HqProposalView.Decision.Reject);
        }
        if (p.View.Scene != stage) return "場面が " + p.View.Scene + "（期待 " + stage + "）";
        var skip = p.View.Root.Query<Button>().ToList().FirstOrDefault(button => button.text == "序章を飛ばす");
        if (skip == null) return "「序章を飛ばす」が無い";
        Call(p.View, "Skip");
        if (p.Done != 0) return "確認の窓の前に終わった";
        if (!Has(p.View.Root, "序章を飛ばしますか")) return "確認の窓が出ない";
        Call(p.View, "ConfirmSkip");
        if (p.Done != 1) return "終わりが " + p.Done + " 回";
        Call(p.View, "ConfirmSkip");
        if (p.Done != 1) return "終わった後の飛ばすで増えた";
        if (HqProposalView.Script != null) return "飛ばした後も机の口に台本が残る";
        return Expect(GameRun.PrologueHqCity, GameRun.DefaultHqCity)
            ?? Expect(GameRun.PrologueBranchCity, GameRun.DefaultBranchCity)
            ?? (GameRun.ProloguePlayed ? "遊んだ印が立っている" : null);
    }

    private static string RefusalLine(Probe p)
    {
        var line = Desk(p).Root.Query<Label>().ToList().FirstOrDefault(label => label.ClassListContains("hq__table-stamp-reason-line"));
        return line?.text;
    }

    private static string Speech(Probe p) => Desk(p).Root.Q<Label>("hqSecretarySpeech")?.text;

    private static string HqSecondApproveRefused()
    {
        var p = NewProbe();
        EnterDesk(p);
        if (Approve(p, 0) != string.Empty) return "1 案目の承認が断られた";
        var refusal = Approve(p, 1);
        if (refusal != "本社は1か所です") return "断りの文が違う: " + refusal;
        var toast = Desk(p).Root.panel?.visualTree.Q<Label>("partsToast")?.text ?? Desk(p).Root.Q<Label>("partsToast")?.text;
        if (toast != refusal) return "断りの文がトーストに出ない: " + toast;
        if (Field<HqProposalView.Decision>(Desk(p), "_stagedDecision") != HqProposalView.Decision.None) return "断りの後も判断の選びが残り、紙が試しの表示のまま";
        if (Proposal(p, 1).Completed) return "2 案目が承認された";
        if (Field<bool>(Desk(p), "_showingResult")) return "断られたのに結果の紙が出た";
        if (Field<HqProposalView.Proposal>(Desk(p), "_selected") != Proposal(p, 1)) return "同じ紙に戻っていない";
        var speech = Speech(p);
        return speech == "ほかの案は却下で見送れます。" ? null : "秘書の一言が違う: " + speech;
    }

    private static string HqRejectAllRefused()
    {
        var p = NewProbe();
        EnterDesk(p);
        if (Stamp(p, 0, HqProposalView.Decision.Reject) != string.Empty) return "1 案目の却下が断られた";
        if (Stamp(p, 1, HqProposalView.Decision.Reject) != string.Empty) return "2 案目の却下が断られた";
        var refusal = Stamp(p, 2, HqProposalView.Decision.Reject);
        if (refusal != "本社が無いと始まりません") return "最後の 1 件の却下の断りが違う: " + refusal;
        if (Proposal(p, 2).Completed) return "最後の 1 件が却下された";
        if (p.View.Script.Done) return "承認が無いのに済んだ";
        if (Approve(p, 2) != string.Empty) return "最後の 1 件の承認が断られた";
        return p.View.Script.Done && p.View.Script.HqCity == "カルロサ" ? null : "承認で進まない・本社が入らない";
    }

    private static string BranchSecondApproveRefused()
    {
        var p = NewProbe();
        PlayTo(p, 1);
        if (Approve(p, 0) != string.Empty) return "1 件目の承認が断られた";
        var refusal = Approve(p, 1);
        if (refusal != "予算は1か所分です") return "断りの文が違う: " + refusal;
        if (Proposal(p, 1).Completed) return "2 件目が承認された";
        if (Speech(p) != "残りも却下します。") return "秘書の一言が違う: " + Speech(p);
        if (Stamp(p, 1, HqProposalView.Decision.Reject) != string.Empty) return "2 件目の却下（見送り）が断られた";
        return PressNext(p);
    }

    private static string BranchRejectBothRefused()
    {
        var p = NewProbe();
        PlayTo(p, 1);
        if (Stamp(p, 0, HqProposalView.Decision.Reject) != string.Empty) return "1 件目の却下が断られた";
        var refusal = Stamp(p, 1, HqProposalView.Decision.Reject);
        if (refusal != "支社が無いと増やせません") return "断りの文が違う: " + refusal;
        if (Proposal(p, 1).Completed) return "2 件目が却下された";
        if (p.View.Script.Done) return "支社が無いのに済んだ";
        if (Approve(p, 1) != string.Empty) return "2 件目の承認が断られた";
        return p.View.Script.Done ? null : "承認で進まない";
    }

    private static string HrApproveRejectRefused()
    {
        var p = NewProbe();
        PlayTo(p, 2);
        var approve = Approve(p, 0);
        if (approve != "費用が未記入です") return "承認の断りが違う: " + approve;
        if (Speech(p) != "費用の欄を読んで差し戻します。") return "秘書の一言が違う: " + Speech(p);
        var reject = Stamp(p, 0, HqProposalView.Decision.Reject);
        if (reject != "人事の部署は必要です") return "却下の断りが違う: " + reject;
        if (Proposal(p, 0).Completed || p.View.Script.Done) return "断られたのに決まった";
        return Proposal(p, 0).ContentLines.Any(line => line.Contains("未記入")) ? null : "紙の費用が未記入でない";
    }

    private static string HrReturnThenApprove()
    {
        var p = NewProbe();
        PlayTo(p, 2);
        Open(p, 0);
        var noReason = Stamp(p, 0, HqProposalView.Decision.Return, false);
        if (Field<bool>(Desk(p), "_showingResult")) return "理由を選ばないのに差し戻せた";
        if (Proposal(p, 0).Version != 1) return "理由なしで版が進んだ";
        if (!string.IsNullOrEmpty(noReason)) return "理由なしは断りでなく「理由を選んでください」の箱のはず: " + noReason;
        Call(Desk(p), "ChooseReturnCard", ReturnReason);
        Call(Desk(p), "PressCommitDecision");
        SetField(Desk(p), "_animating", false);
        var proposal = Proposal(p, 0);
        if (proposal.Version != 2 || proposal.ReturnCount != 1) return "差し戻しの後の版 " + proposal.Version + "・回数 " + proposal.ReturnCount;
        if (proposal.Completed) return "差し戻した案が未決から消えた";
        if (!proposal.ContentLines.Any(line => line.Contains("費用の内訳（直した案）"))) return "直った案の費用の欄が変わらない";
        if (proposal.ConsultationLines.Length == 0) return "直った案に合議の行が無い";
        if (Speech(p) != "「次の頁」を押します。") return "差し戻しの後の秘書の一言: " + Speech(p);
        var early = Approve(p, 0);
        if (early != "2頁目を読んでください") return "2 頁目を読む前の承認の断りが違う: " + early;
        ReadSecondPage(p);
        if (!Texts(Desk(p).Root).Contains("2 / 2")) return "直った案が 2 頁に分かれていない（2 / 2 の字が無い）";
        if (!Texts(Desk(p).Root).Any(t => t.Contains("人件費"))) return "2 頁目に費用の内訳が無い";
        if (Speech(p) != "直った案が戻りました。") return "2 頁目を読んだ後の秘書の一言: " + Speech(p);
        if (Approve(p, 0) != string.Empty) return "直った案の承認が断られた";
        return p.View.Script.Done ? PressNext(p) : "承認で進まない";
    }

    private static string HrReturnTwiceRefused()
    {
        var p = NewProbe();
        PlayTo(p, 2);
        ReturnWithCard(p);
        var refusal = Stamp(p, 0, HqProposalView.Decision.Return);
        return refusal == "直った案です" ? null : "断りの文が違う: " + refusal;
    }

    private static string ListingRefusals()
    {
        var p = NewProbe();
        PlayTo(p, 3);
        var reject = Stamp(p, 0, HqProposalView.Decision.Reject);
        if (reject != "上場の準備は外せません") return "却下の断りが違う: " + reject;
        var back = Stamp(p, 0, HqProposalView.Decision.Return);
        if (back != "上場の準備は外せません") return "差し戻しの断りが違う: " + back;
        if (Proposal(p, 0).Completed || p.View.Script.Done) return "断られたのに決まった";
        if (Field<HqProposalView.Proposal>(Desk(p), "_selected") != Proposal(p, 0)) return "同じ紙に残らない";
        if (Speech(p) != "上場の準備を始めます。") return "秘書の一言が違う: " + Speech(p);
        if (Approve(p, 0) != string.Empty) return "承認が断られた";
        ReadCirculation(p);
        Call(Desk(p), "ShowInbox");
        if (!Has(Desk(p).Root, "本編の開始へ") && !Has(Desk(p).Root, "次へ")) return "承認の後に（回覧を読んだ後）進む札が無い";
        PressNext(p);
        FinishEnd(p);
        return p.Done == 1 ? null : "終わりが " + p.Done + " 回";
    }

    private static string TextsFit()
    {
        var texts = new List<string>();
        var p = NewProbe();
        EnterDesk(p);
        texts.Add(Speech(p));
        Approve(p, 0);
        texts.Add(Speech(p));
        texts.Add(Approve(p, 1));
        texts.Add(Speech(p));
        var rejects = NewProbe();
        EnterDesk(rejects);
        Stamp(rejects, 0, HqProposalView.Decision.Reject);
        Stamp(rejects, 1, HqProposalView.Decision.Reject);
        texts.Add(Speech(rejects));
        texts.Add(Stamp(rejects, 2, HqProposalView.Decision.Reject));
        texts.Add(Speech(rejects));

        var branch = NewProbe();
        PlayTo(branch, 1);
        texts.Add(Speech(branch));
        Approve(branch, 0);
        texts.Add(Approve(branch, 1));
        texts.Add(Speech(branch));
        var branchRejects = NewProbe();
        PlayTo(branchRejects, 1);
        Stamp(branchRejects, 0, HqProposalView.Decision.Reject);
        texts.Add(Stamp(branchRejects, 1, HqProposalView.Decision.Reject));
        texts.Add(Speech(branchRejects));

        var hr = NewProbe();
        PlayTo(hr, 2);
        Open(hr, 0);
        texts.Add(Speech(hr));
        texts.Add(Approve(hr, 0));
        texts.Add(Speech(hr));
        texts.Add(Stamp(hr, 0, HqProposalView.Decision.Reject));
        Stamp(hr, 0, HqProposalView.Decision.Return);
        texts.Add(Speech(hr));
        texts.Add(Stamp(hr, 0, HqProposalView.Decision.Return));
        Approve(hr, 0);
        texts.Add(Speech(hr));

        var listing = NewProbe();
        PlayTo(listing, 3);
        texts.Add(Speech(listing));
        texts.Add(Stamp(listing, 0, HqProposalView.Decision.Reject));
        texts.Add(Speech(listing));
        texts.Add(Stamp(listing, 0, HqProposalView.Decision.Return));
        Approve(listing, 0);
        texts.Add(Speech(listing));

        if (texts.Count(text => !string.IsNullOrEmpty(text)) < 20) return "集めた文が少ない（" + texts.Count(text => !string.IsNullOrEmpty(text)) + " 件）";
        foreach (var text in texts)
            if (!string.IsNullOrEmpty(text) && text.Length > 16) return "16 字を超える: " + text;
        return null;
    }

    private static string NoDocuments()
    {
        var p = NewProbe();
        for (var scene = 0; scene < PrologueScript.MeetingOpenScene; scene++)
        {
            EnterDesk(p);
            var desk = Desk(p);
            Open(p, 0);
            if (desk.Root.Q<VisualElement>(className: "hq__right-entry--materials") != null || Texts(desk.Root).Any(t => t.Contains("関連書類")))
                return "場面 " + (scene + 1) + ": 「関連書類」が出ている";
            if (scene == 2) ReturnWithCard(p);
            Approve(p, 0);
            if (scene == 1) Stamp(p, 1, HqProposalView.Decision.Reject);
            Call(desk, "ShowInbox");
            ReadCirculation(p); p.View.Script.Desk.OnNext();
        }
        return null;
    }

    private static string SecretaryClose()
    {
        var p = NewProbe();
        EnterDesk(p);
        var desk = Desk(p);
        Call(desk, "ShowInbox");
        SetField(desk, "_secretaryClosed", true);
        Call(desk, "ShowDesk");
        if (!Texts(desk.Root).Contains("取締役の案内を開く")) return "開き直す口が無い";
        if (Approve(p, 0) != string.Empty) return "案内を閉じたら判子が効かない";
        SetField(desk, "_secretaryClosed", false);
        Call(desk, "ShowDesk");
        return desk.Root.Q<VisualElement>("hqSecretarySpeech") != null ? null : "開き直せない";
    }

    // 序章には案内の要素を出さない（案内は本編の期 1 から外した）。札・机・判断の後・飛ばしの後の画面の木を見る
    private static string PrologueHasNoGuide()
    {
        var p = NewProbe();
        if (TutorialCheck.GuideCount(p.View.Root) > 0) return "序章の札の間に案内の要素がある";
        EnterDesk(p);
        Approve(p, 0);
        if (TutorialCheck.GuideCount(Desk(p).Root) > 0) return "序章の机に案内の要素がある";
        Call(p.View, "Skip");
        Call(p.View, "ConfirmSkip");
        return TutorialCheck.GuideCount(p.View.Root) == 0 ? null : "序章を飛ばした後に案内の要素が残る";
    }

    private static string CoreUntouched(bool withWorld)
    {
        GameRun.ResetAll();
        if (withWorld) GameRun.StartNew(1L);
        var world = GameRun.World;
        var pending = GameRun.PendingWorld;
        var phase = GameRun.Phase;
        var period = GameRun.PeriodNumber;
        var shared = SharedProposalNumbers();
        var p = NewProbe();
        PlayTo(p, 3);
        Stamp(p, 0, HqProposalView.Decision.Reject);
        Approve(p, 0);
        PressNext(p);
        FinishEnd(p);
        if (!ReferenceEquals(GameRun.World, world)) return "World が変わった";
        if (!ReferenceEquals(GameRun.PendingWorld, pending)) return "PendingWorld が変わった";
        if (GameRun.Phase != phase) return "Phase が変わった（前 " + phase + "・後 " + GameRun.Phase + "）";
        if (GameRun.PeriodNumber != period) return "期の番号が変わった";
        if (!SharedProposalNumbers().SequenceEqual(shared)) return "本編の机の稟議の一覧が変わった";
        return withWorld && world == null ? "World が作れていない" : null;
    }

    private static List<string> SharedProposalNumbers()
    {
        var shared = (List<HqProposalView.Proposal>)typeof(HqProposalView).GetField("SharedProposals", Stat).GetValue(null);
        return shared.Select(item => item.Number + "|" + item.Title + "|" + item.Completed).ToList();
    }

    private static string MainDeskAfterPrologue()
    {
        var p = NewProbe();
        var error = Play(p, 0);
        if (error != null) return error;
        FinishEnd(p);
        GameRun.ResetAll();
        GameRun.StartNew(1L);
        var view = new HqProposalView(() => { });
        var built = ProposalBridge.Build();
        var shared = (List<HqProposalView.Proposal>)typeof(HqProposalView).GetField("SharedProposals", Stat).GetValue(null);
        if (shared.Count != built.Count) return "机の稟議 " + shared.Count + " 件が Core の " + built.Count + " 件と違う";
        if (shared.Any(item => item.DocumentLabel != null || item.Title.Contains("本社を置く") || item.Title.Contains("上場の準備を始める"))) return "台本の稟議が本編の机に残る";
        for (var i = 0; i < built.Count; i++)
            if (shared[i].Number != built[i].Number || shared[i].Title != built[i].Title) return "稟議 " + i + " が Core の物と違う";
        ProposalBridge.CashOfPeriod(out var beginning, out var reserved, out var usable);
        if (!Mathf.Approximately(HqProposalView.BeginningCash, beginning) || !Mathf.Approximately(HqProposalView.CashCapacity, usable) || !Mathf.Approximately(HqProposalView.ReservedCash, reserved))
            return "現金の欄が Core の値でない";
        return view.Root.Q<VisualElement>("appHeader") != null ? null : "本編の机に上の帯が無い";
    }

    private static readonly string[] NonFixedKeys =
    {
        "aihara", "takase", "nishimura", "miyamoto", "kobayashi", "tanabe", "hara", "miura",
        "onishi", "yuzuki", "manabe", "kuroda", "mori", "aoki", "sato", "ishii", "endo", "seo",
    };

    // 固定の 4 人（朝倉・榎本・水野・久世）以外の名前が、見えている字に出ていれば、その名前
    private static string NonFixedNameIn(VisualElement root)
    {
        var texts = Texts(root);
        foreach (var key in NonFixedKeys)
        {
            if (!PersonRoster.TryFind(key, out var person) || string.IsNullOrEmpty(person.Name)) continue;
            if (texts.Any(t => t.Contains(person.Name))) return person.Name;
        }
        return null;
    }

    private static string SpeakerByScene()
    {
        var p = NewProbe();
        var asakura = PersonRoster.NameOf("asakura");
        if (string.IsNullOrEmpty(asakura)) return "朝倉の名前が引けない";
        // 場面 1〜5 の机。話し手は朝倉で、秘書は出ない（場面 5 は稟議が無いので開く稟議を持たない）
        for (var scene = 0; scene <= PrologueScript.MeetingOpenScene; scene++)
        {
            var label = "場面 " + (scene + 1) + ": ";
            // 場面ごとに新しい序章（稟議の一覧の番号が前の場面の物と食い違わないように）
            p = NewProbe();
            PlayTo(p, scene);
            var desk = Desk(p);
            var texts = Texts(desk.Root);
            // 序章では秘書の箱を出さない（組んだまま隠す）。箱の中の話し手の名前と顔は組まれているが、表示はされない
            var speechBox = desk.Root.Q<Label>("hqSecretarySpeech");
            if (speechBox == null) return label + "秘書の箱の一言が無い";
            if (ShownInTree(speechBox)) return label + "序章の机に秘書の箱が出ている";
            if (texts.Contains("秘書からの案内")) return label + "「秘書からの案内」が出ている";
            var nameLabel = desk.Root.Q<Label>(className: "hq__table-secretary-name");
            if (nameLabel?.text != asakura) return label + "名前の欄が朝倉でない: " + nameLabel?.text;
            if (desk.Root.Q(className: "prologue__speaker--asakura") == null) return label + "顔が出ていない";
            var other = NonFixedNameIn(p.View.Root);
            if (other != null) return label + "固定の 4 人以外の名前「" + other + "」が出ている";
            SetField(desk, "_secretaryClosed", true);
            Call(desk, "ShowDesk");
            if (!Texts(desk.Root).Contains("取締役の案内を開く")) return label + "「取締役の案内を開く」が無い";
            SetField(desk, "_secretaryClosed", false);
            Call(desk, "ShowDesk");
        }
        return null;
    }

    private static string CostsAsWritten()
    {
        var expected = new[] { new[] { "1.0", "0.8", "0.6" }, new[] { "0.8", "0.6" }, new[] { "0.4" }, new[] { "1.6" } };
        var p = NewProbe();
        for (var scene = 0; scene < expected.Length; scene++)
        {
            EnterDesk(p);
            var desk = Desk(p);
            for (var i = 0; i < expected[scene].Length; i++)
            {
                Open(p, i);
                var want = "申請額：" + Money.ShowScreen(float.Parse(expected[scene][i], System.Globalization.CultureInfo.InvariantCulture)) + "ドル";
                if (!Texts(desk.Root).Contains(want))
                    return "場面 " + (scene + 1) + "・案 " + (i + 1) + ": 「" + want + "」が出ない（" + string.Join(" / ", Texts(desk.Root).Where(t => t.StartsWith("申請額", StringComparison.Ordinal))) + "）";
            }
            if (scene == 2) ReturnWithCard(p);
            Approve(p, 0);
            if (scene == 1) Stamp(p, 1, HqProposalView.Decision.Reject);
            Call(desk, "ShowInbox");
            ReadCirculation(p); p.View.Script.Desk.OnNext();
        }
        return null;
    }

    // 練習の札（場面 5 の前）: 「序章・会議と報告の練習」と、練習の数値は本編に引き継がない旨。本編の画面と同じとは言わない
    private static string PracticeCard()
    {
        var p = NewProbe();
        var error = PlayScenes(p, 1);
        if (error != null) return error;
        if (!p.View.InterludeShown) return "練習の札が出ていない";
        if (!Has(p.View.Root, PrologueScript.PracticeLabel)) return "練習の札の題が出ていない";
        if (!Has(p.View.Root, "練習の数値と判断は、本編に引き継ぎません。")) return "練習の注が出ていない";
        return Has(p.View.Root, "ここからの数は本編の画面と同じです。") ? "旧い注が残る" : null;
    }

    // 場面 5 の机の上の帯は本社と全国地図だけ。期・現金・情報・稟議の一覧の行き先は出さない
    private static string MeetingDeskHeader()
    {
        var p = NewProbe();
        var error = PlayScenes(p, 1);
        if (error != null) return error;
        EnterDesk(p);
        if (p.View.Root.Q("nav-hq") == null || p.View.Root.Q("nav-map") == null) return "帯の本社・全国地図が出ない";
        if (p.View.Root.Q("nav-docs") != null || p.View.Root.Q("nav-proposals") != null) return "序章の帯に本編の行き先が出ている";
        return Has(p.View.Root, "使える額") ? "帯に現金の札が出ている" : null;
    }

    // 押しを panel の Pick で拾うための箱。batch に UIDocument の panel を作り、基準の画面 960×540 にする
    private static Probe NewHostProbe()
    {
        var probe = new Probe();
        probe.Holder = new GameObject("PrologueCheck panel", typeof(UIDocument));
        Holders.Add(probe.Holder);
        var document = probe.Holder.GetComponent<UIDocument>();
        document.panelSettings = UnityEditor.AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/UI/Meeting/MeetingPanelSettings.asset");
        var host = document.rootVisualElement;
        if (host != null)
        {
            // 本物の画面の根（Meeting.uxml）と同じ三つの USS を当てる。当てないと新聞の札などが全幅に伸び、押しの矩形が画面と違う
            ApplyMeetingStyles(host);
            host.style.width = 960f;
            host.style.height = 540f;
        }
        return probe;
    }

    // 序章の根を箱に入れる（押しを panel の Pick で拾うため）
    private static Probe NewPanelProbe()
    {
        var probe = NewHostProbe();
        probe.View = new PrologueView(() => probe.Done++, new PrologueView.MeetingPort
        {
            Show = input => probe.Shown = input,
            Leave = () => probe.Left++,
        });
        probe.Holder.GetComponent<UIDocument>().rootVisualElement?.Add(probe.View.Root);
        return probe;
    }

    // 序章を本編の経営会議の箱へ入れる（OpenPrologue と同じく、序章の根を会議の根の後ろへ足す）。場面 6 の紙は本物
    private static Probe NewMeetingPanelProbe()
    {
        var probe = NewHostProbe();
        probe.Meeting = probe.Holder.AddComponent<MeetingController>();
        var root = probe.Holder.GetComponent<UIDocument>().rootVisualElement;
        Call(probe.Meeting, "Build", root);
        probe.View = new PrologueView(() => probe.Done++, new PrologueView.MeetingPort
        {
            Show = input => { probe.Shown = input; probe.Meeting.ShowPrologueMeeting(input); },
            Hide = () => probe.Meeting.HidePrologueMeeting(),
            Leave = () => { probe.Left++; probe.Meeting.LeavePrologueMeeting(); },
            Line = text => probe.Meeting.SetPrologueMeetingLine(text),
        });
        // OpenPrologue と同じく、画面を外してから序章の根を会議の根の後ろへ足す（タイトルの画面を残さない）
        Call(probe.Meeting, "CloseAllScreens");
        Field<VisualElement>(probe.Meeting, "_meetingPage").style.display = DisplayStyle.None;
        root.Add(probe.View.Root);
        return probe;
    }

    // ボタンの中心で panel の Pick が返す要素が、そのボタン（か子）なら null。違えば、取った要素の名前とクラスを返す
    private static string PickedAt(Probe p, VisualElement button, string what)
    {
        if (button == null) return what + " のボタンが無い";
        var host = p.Holder.GetComponent<UIDocument>().rootVisualElement;
        if (host?.panel == null) return "panel が無い（batch で押しを拾えない）";
        // 配置は Pick を呼んだときに決まるので、結果は使わずに一度呼ぶ
        host.panel.Pick(Vector2.zero);
        var box = button.worldBound;
        if (box.width <= 0f || box.height <= 0f) return "配置が決まらない（batch で押しを拾えない）";
        var point = box.center;
        var hit = host.panel.Pick(point);
        for (var element = hit; element != null; element = element.parent)
            if (element == button) return null;
        return what + " の中心 (" + (int)point.x + "," + (int)point.y + ") の押しを " + ElementText(hit) + " が取る";
    }

    // 取った要素の型・名前・クラス・地の色の有無・矩形（透明な層か、紙か、どこを覆っているかを見る）
    private static string ElementText(VisualElement element) =>
        element == null ? "何も無い" : element.GetType().Name + "（名前 " + element.name + "・クラス " + string.Join(" ", element.GetClasses()) + "・地 " + (element.resolvedStyle.backgroundColor.a > 0.01f ? "有" : "無") + "・矩形 " + RectText(element.worldBound) + "）";

    // 場面 5 の机の全国地図（帯）の押しを、上に重なる箱が取らない
    private static string BandButtonOnDesk()
    {
        var p = NewPanelProbe();
        var error = PlayScenes(p, 1);
        if (error != null) return error;
        EnterDesk(p);
        if (p.View.Scene != PrologueScript.MeetingOpenScene) return "場面 5 の机でない";
        return PickedAt(p, p.View.Root.Q<Button>("nav-map"), "全国地図");
    }

    // 地図の本社（帯）の押しも同じ。地図は場面 5 の机から開く
    private static string BandButtonOnMap()
    {
        var p = NewPanelProbe();
        var error = PlayScenes(p, 1);
        if (error != null) return error;
        EnterDesk(p);
        Call(p.View, "OpenMap");
        if (!p.View.MapShown) return "地図が開かない";
        return PickedAt(p, p.View.Root.Q<Button>("nav-hq"), "本社");
    }

    // 帯の箱を押しの対象から外した後も、子の「序章を飛ばす」は押せる
    private static string SkipButtonOnDesk()
    {
        var p = NewPanelProbe();
        var error = PlayScenes(p, 1);
        if (error != null) return error;
        EnterDesk(p);
        return PickedAt(p, p.View.Root.Q<Button>(className: "prologue__skip"), "序章を飛ばす");
    }

    // ---- 押せるボタンの集合（序章の各場面で、画面に出ている押せるボタンを全部 Pick する）----
    // 対象は Button（序章の押せる物はどれも Button）。表示されていて、画面の中にあり、押しを受ける物。
    // 押しが窓の幕（parts-window__overlay）に取られるときは、幕の下に隠れる物として分母から外す（幕の下は押せないのが正しい）。
    private static readonly List<(string Where, int Counted, int Modal, int Hidden)> PressableLog = new List<(string Where, int Counted, int Modal, int Hidden)>();
    private static readonly List<string> PressableDetail = new List<string>();

    // 場面の作り方（reach）で組んだ画面の押せるボタンを見る。kind: panel（序章の箱）・meeting（本物の経営会議の箱）・bare（序章なしの箱）
    private static string PressableAt(string where, Func<Probe, string> reach, string kind = "panel")
    {
        var p = kind == "meeting" ? NewMeetingPanelProbe() : kind == "bare" ? NewHostProbe() : NewPanelProbe();
        return reach(p) ?? PressableMisses(p, where);
    }

    private static string PressableMisses(Probe p, string where)
    {
        var host = p.Holder.GetComponent<UIDocument>().rootVisualElement;
        if (host?.panel == null) return "panel が無い（batch で押しを拾えない）";
        // 配置は Pick を呼んだときに決まるので、結果は使わずに一度呼ぶ
        host.panel.Pick(Vector2.zero);
        TextMisses(p, where);
        var buttons = new List<VisualElement>();
        CollectPressable(host, buttons);
        var area = host.worldBound;
        var counted = 0;
        var modal = 0;
        var hidden = 0;
        var scrolled = 0;
        var misses = new List<string>();
        var detail = new List<string>();
        foreach (var button in buttons)
        {
            // 巻き取り（ScrollView）の中の Button は、見える位置まで巻き取ってから押せるかを見る（人が巻き取って押す形）
            if (ScrollIntoViewIfNeeded(host, button)) scrolled++;
            var box = button.worldBound;
            if (box.width <= 0f || box.height <= 0f || !area.Contains(box.center)) continue;
            // 字も地も縁も無い当たり判定だけの Button（地図の region など）は、画面に出ている押せるボタンに数えない
            if (!IsVisibleButton(button)) { hidden++; continue; }
            var hit = host.panel.Pick(box.center);
            if (IsSelfOrChild(hit, button)) { counted++; detail.Add(ButtonText(button) + RectText(box) + " ○"); continue; }
            if (IsUnderModal(hit, button)) { modal++; continue; }
            counted++;
            detail.Add(ButtonText(button) + RectText(box) + " ×");
            var text = ButtonText(button) + " " + RectText(box) + " ← " + ElementText(hit);
            if (IsKnownOpenPress(where, hit)) PressableKnown.Add(where + ": " + text);
            else misses.Add(text);
        }
        PressableLog.Add((where, counted, modal, hidden));
        PressableDetail.Add(where + ": 巻き取って押した " + scrolled + " 件");
        PressableDetail.Add(where + ": " + string.Join(" ", detail));
        return misses.Count == 0 ? null : misses.Count + " 件押せない（分母 " + counted + "・幕の下 " + modal + "・当たりだけ " + hidden + "）: " + string.Join(" / ", misses);
    }

    // 巻き取り（ScrollView）の中で、今の位置では見えない Button を、見える位置まで巻き取る。巻き取ったら true
    private static bool ScrollIntoViewIfNeeded(VisualElement host, VisualElement button)
    {
        var moved = false;
        for (var parent = button.parent; parent != null; parent = parent.parent)
        {
            var view = parent as ScrollView;
            if (view == null) continue;
            host.panel.Pick(Vector2.zero);
            var inside = view.worldBound;
            var box = button.worldBound;
            // 中心が見えていれば巻き取らない（端が少し出ているだけの Button を動かすと、ほかの押しを崩す）
            if (inside.Contains(box.center)) continue;
            view.ScrollTo(button);
            moved = true;
        }
        if (moved) host.panel.Pick(Vector2.zero);
        return moved;
    }

    // 字・地・縁のどれかがある Button だけを「出ている」とする
    private static bool IsVisibleButton(VisualElement element)
    {
        var style = element.resolvedStyle;
        return !string.IsNullOrEmpty(((Button)element).text) || style.backgroundColor.a > 0.01f
            || style.borderTopWidth > 0f || style.borderBottomWidth > 0f || style.borderLeftWidth > 0f || style.borderRightWidth > 0f;
    }

    private static void CollectPressable(VisualElement element, List<VisualElement> found)
    {
        if (element.style.display.value == DisplayStyle.None || !element.visible) return;
        if (element is Button && element.pickingMode == PickingMode.Position && element.enabledInHierarchy) found.Add(element);
        foreach (var child in element.Children()) CollectPressable(child, found);
    }

    private static bool IsSelfOrChild(VisualElement hit, VisualElement button)
    {
        for (var element = hit; element != null; element = element.parent)
            if (element == button) return true;
        return false;
    }

    // 幕（窓の overlay・Scrim・判断の紙・帯）が上から覆っているか。押した物が幕の中の物なら覆われてはいない（幕の閉じる物は押せるまま）
    private static bool IsUnderModal(VisualElement hit, VisualElement button)
    {
        for (var element = hit; element != null; element = element.parent)
            if (IsModalLayer(element) && !IsInside(button, element)) return true;
        return false;
    }

    // 経営会議を開く窓の幕（meeting-open-confirmation）も幕の一つ。その下の机の「経営会議を開く」は窓が開いている間は押せないのが正しい
    private static bool IsModalLayer(VisualElement element) =>
        element.ClassListContains("parts-window__overlay") || element.ClassListContains("layer-scrim") || element.name == "hqProposalPaper" || element.ClassListContains("ah") || element.name == "meeting-open-confirmation";

    private static bool IsInside(VisualElement inner, VisualElement outer)
    {
        for (var element = inner; element != null; element = element.parent)
            if (element == outer) return true;
        return false;
    }

    // 他の担当の部品が押しを取っている箇所（序章の箱の外・直しは担当の仕事）。場所（場面）と取った部品のクラスで限る
    private static readonly (string Scene, string Taker, string Owner)[] KnownOpenPress =
    {
        ("場面 1 の机", "hq__proposal-cover-fact", "HqProposalView（案件の札の事実の字が札の押しを取る）"),
        ("場面 1 の机", "hq__table-secretary", "HqProposalView（秘書の箱が「提案を開く」を覆う）"),
        ("場面 1 の判断の紙", "hq__paper-number", "HqProposalView（紙の番号の字が × を覆う）"),
        ("場面 1 の判断記録", "hq__table-secretary", "HqProposalView（秘書の箱が「提案を開く」を覆う）"),
        ("場面 2 の机", "hq__table-secretary", "HqProposalView（秘書の箱が「提案を開く」を覆う）"),
        ("場面 5 の会議を開く窓", "meeting-open-confirmation-open", "MeetingController（窓の釦が × の釦を覆う）"),
        ("場面 7 の新聞", "newspaper__paper-edge--next", "NewspaperView（紙の端の釦が記事の釦を覆う）"),
    };
    private static readonly List<string> PressableKnown = new List<string>();

    private static bool IsKnownOpenPress(string where, VisualElement hit)
    {
        foreach (var entry in KnownOpenPress)
            if (entry.Scene == where && hit != null && (hit.name == entry.Taker || hit.ClassListContains(entry.Taker))) return true;
        return false;
    }

    private static string ButtonText(VisualElement element) =>
        element is Button button && !string.IsNullOrEmpty(button.text) ? "「" + button.text + "」" : "（字なし " + element.name + " " + string.Join(" ", element.GetClasses()) + "）";

    // ---- 字の検査（押せる物の各状態と 2 頁目で、見えている字が重ならず、地の内側に収まるか）----
    // 字は Label・Button の字（空でなく、表示中）。(a) 字どうしは重ならない（親子は除く）。(b) 字は地（背景を持つ一番近い祖先）の内側に収まる。
    // 後から描かれる幕（窓・判断の紙・帯）の下にある字は見えていないので見ない。外れは TextFindings に積む（NG の行は状態・字の先頭 10 字・相手・矩形）。
    private static readonly List<string> TextFindings = new List<string>();
    private static int TextStateCount;
    private static int TextFalseAlarmHits;
    // 誤検知の除外（状態と字の先頭 10 字で限る・理由つき）。検出がこの一覧に当たったら件数だけ数える
    private static readonly (string Where, string Head, string Reason)[] TextFalseAlarms = new (string Where, string Head, string Reason)[0];

    // 字の矩形（見えている字の範囲）: 余白と縁を除いた内側の箱に、字の寸法（折り返した幅と高さ・nowrap は 1 行）を寄せ方（unityTextAlign）どおりに置く。
    // 字が箱より大きいときは箱の外まで伸びる（箱から出る字を捕まえる）。箱どうしの重なりは見ない（箱が字より大きいだけの重なりを誤検知しないため）
    private static Rect TextRect(TextElement text)
    {
        var style = text.resolvedStyle;
        var box = text.worldBound;
        var inner = new Rect(box.x + style.paddingLeft + style.borderLeftWidth, box.y + style.paddingTop + style.borderTopWidth,
            box.width - style.paddingLeft - style.paddingRight - style.borderLeftWidth - style.borderRightWidth,
            box.height - style.paddingTop - style.paddingBottom - style.borderTopWidth - style.borderBottomWidth);
        // 字の寸法: 改行どおりの寸法が箱に入ればそれ（nowrap も同じ）。入らなければ箱の幅いっぱいに折り返した高さ
        var natural = text.MeasureTextSize(text.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined);
        var size = style.whiteSpace == WhiteSpace.NoWrap || natural.x <= inner.width
            ? natural
            : new Vector2(inner.width, text.MeasureTextSize(text.text, Mathf.Max(inner.width, 1f), VisualElement.MeasureMode.Exactly, 0f, VisualElement.MeasureMode.Undefined).y);
        var anchor = style.unityTextAlign;
        var x = anchor == TextAnchor.UpperLeft || anchor == TextAnchor.MiddleLeft || anchor == TextAnchor.LowerLeft ? inner.xMin
            : anchor == TextAnchor.UpperRight || anchor == TextAnchor.MiddleRight || anchor == TextAnchor.LowerRight ? inner.xMax - size.x
            : inner.x + (inner.width - size.x) / 2f;
        var y = anchor == TextAnchor.UpperLeft || anchor == TextAnchor.UpperCenter || anchor == TextAnchor.UpperRight ? inner.yMin
            : anchor == TextAnchor.LowerLeft || anchor == TextAnchor.LowerCenter || anchor == TextAnchor.LowerRight ? inner.yMax - size.y
            : inner.y + (inner.height - size.y) / 2f;
        return new Rect(x, y, size.x, size.y);
    }

    private static void CollectTexts(VisualElement element, List<TextElement> found)
    {
        if (element.style.display.value == DisplayStyle.None) return;
        if (element is TextElement text && !string.IsNullOrEmpty(text.text) && ShownInTree(element) && text.worldBound.width > 0f && text.worldBound.height > 0f)
            found.Add(text);
        foreach (var child in element.Children()) CollectTexts(child, found);
    }

    // 描く順（親の次に子・兄弟は前から後ろ）の番号。後から描かれる物ほど大きい
    private static void Order(VisualElement element, Dictionary<VisualElement, int> index)
    {
        index[element] = index.Count;
        foreach (var child in element.Children()) Order(child, index);
    }

    private static void CollectModalLayers(VisualElement element, List<VisualElement> found)
    {
        if (element.style.display.value == DisplayStyle.None) return;
        if (IsModalLayer(element) && ShownInTree(element)) found.Add(element);
        foreach (var child in element.Children()) CollectModalLayers(child, found);
    }

    // 字の中心が、字より後に描かれる幕（字の親ではない）の中にあるなら、字は幕の下で見えていない
    private static bool CoveredByLaterLayer(TextElement text, Rect box, List<VisualElement> layers, Dictionary<VisualElement, int> order)
    {
        if (!order.TryGetValue(text, out var textOrder)) return true;
        var center = box.center;
        foreach (var layer in layers)
            if (order.TryGetValue(layer, out var layerOrder) && layerOrder > textOrder && layer.worldBound.Contains(center) && !IsInside(text, layer)) return true;
        return false;
    }

    // 巻き取り（ScrollView）や切り抜き（overflow: hidden）の外へ出た字は、見えていないので見ない
    private static bool ClippedOut(VisualElement text, Rect ink)
    {
        for (var e = text.parent; e != null; e = e.parent)
            if ((e is ScrollView || e.style.overflow.value == Overflow.Hidden) && !e.worldBound.Contains(ink.center)) return true;
        return false;
    }

    private static bool HasGround(VisualElement element)
    {
        var style = element.resolvedStyle;
        var image = style.backgroundImage;
        return style.backgroundColor.a > 0.01f || image.texture != null || image.sprite != null || image.vectorImage != null || image.renderTexture != null;
    }

    // 字の地は、字の箱自身が地を持つならその箱（ボタンの字はボタンの地の上にある）。持たなければ一番近い祖先
    private static VisualElement NearestGround(VisualElement element)
    {
        for (var e = element; e != null; e = e.parent)
            if (HasGround(e)) return e;
        return null;
    }

    private static bool IsAncestorOf(VisualElement ancestor, VisualElement element)
    {
        for (var e = element.parent; e != null; e = e.parent)
            if (e == ancestor) return true;
        return false;
    }

    // 字の箱の 3px 以内の重なりは行送りの余白（字の箱は行の高さの余白を含む）に入るので、字の重なりとも地のはみ出しとも見ない
    private static bool OverlapsWithTolerance(Rect a, Rect b, float tolerance = 3f) =>
        Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin) > tolerance && Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin) > tolerance;

    private static bool WithinTolerance(Rect outer, Rect inner, float tolerance = 3f) =>
        inner.xMin >= outer.xMin - tolerance && inner.xMax <= outer.xMax + tolerance && inner.yMin >= outer.yMin - tolerance && inner.yMax <= outer.yMax + tolerance;

    private static string Head(TextElement text)
    {
        var line = text.text.Replace("\n", "／");
        return line.Substring(0, Math.Min(10, line.Length));
    }

    private static string GroundName(VisualElement element) =>
        element == null ? "（画面の根）" : string.IsNullOrEmpty(element.name) ? string.Join(" ", element.GetClasses()) : element.name;

    private static void AddTextFinding(string where, string headA, string headB, string message)
    {
        foreach (var entry in TextFalseAlarms)
            if (entry.Where == where && (entry.Head == headA || entry.Head == headB)) { TextFalseAlarmHits++; return; }
        TextFindings.Add("状態「" + where + "」・" + message);
    }

    // 押せる物の状態（PressableMisses が呼ぶ）と 2 頁目で、見えている字を検査して、外れを TextFindings に積む
    private static void TextMisses(Probe p, string where)
    {
        var host = p.Holder.GetComponent<UIDocument>().rootVisualElement;
        // 紙の出し入れ（HqProposalView.PlacePaper の translate・rotate・opacity）はバッチではアニメーションが進まず途中の値のまま残る。字の検査は止まった後の画面で見る
        foreach (var paper in host.Query(name: "hqProposalPaper").ToList()) SettlePaper(paper);
        host.panel?.Pick(Vector2.zero);
        var texts = new List<TextElement>();
        CollectTexts(host, texts);
        var order = new Dictionary<VisualElement, int>();
        Order(host, order);
        var layers = new List<VisualElement>();
        CollectModalLayers(host, layers);
        var seen = new List<(TextElement Text, Rect Box)>();
        foreach (var text in texts)
        {
            var box = TextRect(text);
            if (CoveredByLaterLayer(text, box, layers, order) || ClippedOut(text, box)) continue;
            seen.Add((text, box));
        }
        TextStateCount++;
        for (var i = 0; i < seen.Count; i++)
        {
            var a = seen[i];
            var ground = NearestGround(a.Text);
            var area = ground != null ? ground.worldBound : host.worldBound;
            if (!WithinTolerance(area, a.Box))
                AddTextFinding(where, Head(a.Text), null, "字が地からはみ出す: 「" + Head(a.Text) + "」" + RectText(a.Box) + " / 地 " + GroundName(ground) + " " + RectText(area));
            for (var j = i + 1; j < seen.Count; j++)
            {
                var b = seen[j];
                if (IsAncestorOf(a.Text, b.Text) || IsAncestorOf(b.Text, a.Text)) continue;
                if (OverlapsWithTolerance(a.Box, b.Box))
                    AddTextFinding(where, Head(a.Text), Head(b.Text), "字が字と重なる: 「" + Head(a.Text) + "」" + RectText(a.Box) + " と 「" + Head(b.Text) + "」" + RectText(b.Box));
            }
        }
    }

    // 序章の新聞の 2 頁目の字（2 頁の紙のときだけ。表紙の 1 頁の紙には 2 頁目が無い）を、字の検査に通す
    private static string NewspaperSecondPageTexts()
    {
        var p = NewPanelProbe();
        var error = PlayScenes(p, 1) ?? PlayMeeting(p) ?? InScene(p, PrologueScript.NewspaperScene, "場面 7 の新聞");
        if (error != null) return error;
        var newspaper = Field<NewspaperView>(p.View, "_newspaper");
        if (newspaper.Root.Q(className: "newspaper__paper-edge--next") == null) return null;
        Field<VisualElement>(newspaper, "_pageHost").Clear();
        Call(newspaper, "ShowPage", 1);
        TextMisses(p, "場面 7 の新聞・2 頁目");
        return null;
    }

    // 紙の出し入れの動きを止まった値へ戻す（PlacePaper の最後の値は translate・rotate 無し・不透明）
    private static void SettlePaper(VisualElement paper)
    {
        paper.style.translate = StyleKeyword.Null;
        paper.style.rotate = StyleKeyword.Null;
        paper.style.opacity = StyleKeyword.Null;
    }

    // 本編の机（HqProposalView を本編の入力で組む）で、一番目の稟議の判断の紙を開いた画面の字を、字の検査に通す
    private static string MainDeskPaperTexts()
    {
        GameRun.ResetAll();
        GameRun.StartNew(1L);
        var holder = new GameObject("PrologueCheck main desk", typeof(UIDocument));
        Holders.Add(holder);
        var document = holder.GetComponent<UIDocument>();
        document.panelSettings = UnityEditor.AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/UI/Meeting/MeetingPanelSettings.asset");
        var host = document.rootVisualElement;
        ApplyMeetingStyles(host);
        host.style.width = 960f;
        host.style.height = 540f;
        var view = new HqProposalView(() => { });
        host.Add(view.Root);
        var shared = (List<HqProposalView.Proposal>)typeof(HqProposalView).GetField("SharedProposals", Stat).GetValue(null);
        if (shared.Count == 0) return "本編の机に稟議が無い";
        Call(view, "SelectCover", shared[0]);
        Call(view, "OpenCoveredProposal");
        Call(view, "FinishOpeningPresenter", shared[0]);
        SetField(view, "_animating", false);
        TextMisses(new Probe { Holder = holder }, "本編の机・判断の紙");
        return null;
    }

    // 序章の字（押せる物の全状態と 2 頁目）に、字どうしの重なりと地からのはみ出しが無い
    private static string TextsInAllStates()
    {
        if (TextStateCount == 0) return "字を見た状態が 0 件（検査が空振り）";
        if (TextFindings.Count == 0) return null;
        return TextFindings.Count + " 件（先頭 8 件）: " + string.Join(" / ", TextFindings.Take(8));
    }

    private static string RectText(Rect box) => "[" + (int)box.x + "," + (int)box.y + " " + (int)box.width + "x" + (int)box.height + "]";

    // 場面の作り方（reach）の部品。組めなかったときは理由を返し、組めたら null を返す
    private static string InScene(Probe p, int scene, string label) =>
        p.View.Scene == scene ? null : label + " でない（場面 " + p.View.Scene + "）";

    private static string DeskAt(Probe p, int scene)
    {
        PlayTo(p, scene);
        return InScene(p, scene, "場面 " + (scene + 1) + " の机");
    }

    private static string MeetingDeskAt(Probe p)
    {
        EnterDesk(p);
        return InScene(p, PrologueScript.MeetingOpenScene, "場面 5 の机");
    }


    // 判断記録を開いた机（序章の判断を一つ通してから）
    private static string LedgerDesk(Probe p)
    {
        EnterDesk(p);
        Approve(p, 0);
        Call(Desk(p), "ShowInbox");
        Call(Desk(p), "ToggleLedger");
        return null;
    }

    private static string MapDesk(Probe p)
    {
        var error = MeetingDeskAt(p);
        if (error != null) return error;
        Call(p.View, "OpenMap");
        return p.View.MapShown ? null : "地図が開かない";
    }

    private static string StartWindowDesk(Probe p)
    {
        var error = MeetingDeskAt(p);
        if (error != null) return error;
        ReadCirculation(p); p.View.Script.Desk.OnNext();
        return p.View.StartWindowShown ? null : "確認の窓が出ない";
    }

    private static string MeetingShownDesk(Probe p) =>
        OpenMeetingFromDesk(p) ?? (p.View.MeetingShown ? null : "経営会議が開かない");

    private static string ReportOpen(Probe p)
    {
        Call(Field<BoardView>(p.View, "_board"), "OpenCurrentDetail");
        return null;
    }

    private static string SkipWindowOnCard(Probe p)
    {
        Call(p.View, "Skip");
        return p.View.Root.Q("prologueSkipWindow") != null ? null : "序章を飛ばすの確認の窓が出ない";
    }

    private static string FoundingPlayed(Probe p)
    {
        GameRun.ProloguePlayed = true;
        var founding = new FoundingView(() => { }, () => { });
        GameRun.ProloguePlayed = false;
        p.Holder.GetComponent<UIDocument>().rootVisualElement.Add(founding.Root);
        return null;
    }

    // 州を議題に加えないで会議を開くと、本文は変えずにトーストで理由を返し、窓は開いたままになる（会議は始まらない）
    private static string TopicMissing()
    {
        var p = NewProbe();
        var error = PlayScenes(p, 1);
        if (error != null) return error;
        EnterDesk(p);
        ReadCirculation(p); p.View.Script.Desk.OnNext();
        if (!p.View.StartWindowShown) return "確認の窓が出ない";
        Call(p.View, "TryStartMeeting");
        if (p.View.Root.Q<Label>("partsToast")?.text != PrologueScript.TopicMissingLine) return "理由「州を議題に加えてください」がトーストに出ない";
        if (!Has(p.View.Root, "会議を開くと、この机には戻れません。")) return "窓の本文が書き換わった（理由はトーストで出す）";
        if (!p.View.StartWindowShown || p.View.MeetingShown || p.Shown != null) return "窓が閉じたか、会議が始まった";
        return null;
    }

    // 州を議題に加えてから会議を開くと、窓が閉じ、経営会議の紙が地図の議題つきで出る（場面 6）
    private static string TopicThenMeeting()
    {
        var p = NewProbe();
        var error = PlayScenes(p, 1);
        if (error != null) return error;
        error = OpenMeetingFromDesk(p);
        if (error != null) return error;
        if (p.View.StartWindowShown) return "会議を始めた後も窓が残る";
        if (!p.View.MeetingShown || p.View.Scene != PrologueScript.MeetingScene) return "場面 6 に入っていない";
        return p.Shown.Topic == p.View.Script.MapTopic ? null : "議題が紙に渡っていない";
    }

    // 会議を開く窓の「机に戻る」で窓が閉じ、机と選んだ州は残り、会議は開かない
    private static string StartWindowCancel()
    {
        var p = NewProbe();
        var error = PlayScenes(p, 1);
        if (error != null) return error;
        EnterDesk(p);
        PickTopic(p);
        ReadCirculation(p); p.View.Script.Desk.OnNext();
        Call(p.View, "CloseStartWindow");
        if (p.View.StartWindowShown) return "窓が閉じない";
        if (p.View.MeetingShown || p.Shown != null) return "会議が開いた";
        if (p.View.Desk == null) return "机が無い";
        return p.View.Script.MapTopic == null ? "選んだ州が消えた" : null;
    }

    // 全国地図から本社へ戻ると、机と帯が戻り、地図で選んだ州の議題は序章の中に残る
    private static string MapRoundTrip()
    {
        var p = NewProbe();
        var error = PlayScenes(p, 1);
        if (error != null) return error;
        EnterDesk(p);
        Call(p.View, "OpenMap");
        if (!p.View.MapShown) return "地図が開かない";
        Call(Field<MapView>(p.View, "_map"), "ToggleMeetingTopic");
        Call(p.View, "GoTo", "hq");
        if (p.View.MapShown) return "本社へ戻っても地図が残る";
        if (p.View.Desk == null || p.View.Root.Q("nav-hq") == null) return "机と帯が戻らない";
        return p.View.Script.MapTopic == null ? "州の議題が消えた" : null;
    }

    // 場面 6 の確定の値は練習の選びとして凍結され、本編の方針の札・地図の議題・会議の静的な記録は変わらない。終わりは 1 回
    private static string MeetingFreeze()
    {
        GameRun.ResetAll();
        GameRun.StartNew(1L);
        var policies = GameRun.World.Governance.Meeting.ConfirmedPolicies;
        var count = policies.Count;
        var policySnapshot = Snapshot(policies);
        var pending = MeetingController.PendingMapTopic;
        var decided = MeetingController.DecidedVoiceChoice;
        var agenda = GameRun.World.Governance.Meeting.AgendaVoiceIds.Count;
        var p = NewProbe();
        var error = PlayScenes(p, 1);
        if (error != null) return error;
        error = OpenMeetingFromDesk(p);
        if (error != null) return error;
        var counts = new[] { 3, 0, 2, 0, 0, 0 };
        var scopes = new[] { "全国", "全国", "全国", "全国", "全国", "全国" };
        p.Shown.Commit(counts, scopes, 1);
        if (!p.View.Script.FrozenCounts.SequenceEqual(counts)) return "重みが凍結されていない";
        if (p.View.Script.FrozenPlan != 1) return "手当ての案が凍結されていない";
        if (!ReferenceEquals(GameRun.World.Governance.Meeting.ConfirmedPolicies, policies) || policies.Count != count) return "本編の方針の札が変わった";
        if (Snapshot(GameRun.World.Governance.Meeting.ConfirmedPolicies) != policySnapshot) return "本編の方針の札の中身（要素の字段）が変わった";
        if (MeetingController.PendingMapTopic != pending) return "PendingMapTopic が変わった";
        if (MeetingController.DecidedVoiceChoice != decided || GameRun.World.Governance.Meeting.AgendaVoiceIds.Count != agenda) return "会議の静的な記録か議題の声が変わった";
        p.Shown.Next();
        var rest = PlayNewspaperAndBoard(p);
        if (rest != null) return rest;
        return p.Done == 1 ? null : "終わりが " + p.Done + " 回";
    }

    // 本物の紙: 重みを一度も動かさずに次へを押すと「方針の重みを一度選びます」が出て、議題は動かない
    private static string MeetingGatePolicy()
    {
        var p = NewPageProbe();
        var error = PlayScenes(p, 1);
        if (error != null) return error;
        error = OpenMeetingFromDesk(p);
        if (error != null) return error;
        Call(p.Meeting, "DecideAgenda");
        var reason = Field<Label>(p.Meeting, "_footerReason").text;
        if (reason != "方針の重みを選んでください") return "理由が違う: " + reason;
        return Field<bool>(p.Meeting, "_policyTransition") ? "理由があるのに議題が動いた" : null;
    }

    // 本物の紙: 重みを動かした後の次へは通り、手当ての議題で手当てを押さずに次へは「手当ての案を一度選びます」を返す（押し経路の lambda は触らず、フラグの読みを見る）
    private static string MeetingGatePlan()
    {
        var p = NewPageProbe();
        var error = PlayScenes(p, 1);
        if (error != null) return error;
        error = OpenMeetingFromDesk(p);
        if (error != null) return error;
        Call(p.Meeting, "SetWeight", 0, 0);
        Call(p.Meeting, "DecideAgenda");
        if (!Field<bool>(p.Meeting, "_policyTransition")) return "重みを動かした後の次へが通らない";
        SetField(p.Meeting, "_policyTransition", false);
        SetField(p.Meeting, "_agendaIndex", 1);
        Call(p.Meeting, "RebuildPolicies");
        Call(p.Meeting, "DecideAgenda");
        var reason = Field<Label>(p.Meeting, "_footerReason").text;
        return reason == "対策の案を選んでください" ? null : "理由が違う: " + reason;
    }

    // 本物の紙: 決め直しを通さずに確定すると「決め直しを一度試します」で凍結されない。一度通すと確定で凍結される
    private static string MeetingGateRevision()
    {
        var p = NewPageProbe();
        var error = PlayScenes(p, 1);
        if (error != null) return error;
        error = OpenMeetingFromDesk(p);
        if (error != null) return error;
        var summary = Prop<int>(p.Meeting, "AgendaCount");
        SetField(p.Meeting, "_agendaIndex", summary);
        Call(p.Meeting, "RebuildPolicies");
        Call(p.Meeting, "Confirm");
        if (Field<Label>(p.Meeting, "_footerReason").text != "決め直しを試してください") return "理由が違う: " + Field<Label>(p.Meeting, "_footerReason").text;
        if (p.View.Script.FrozenCounts != null) return "決め直しの前に凍結された";
        Call(p.Meeting, "StartRevision");
        Call(p.Meeting, "ToggleRevision", 0);
        Call(p.Meeting, "DecideRevision");
        SetField(p.Meeting, "_agendaIndex", summary);
        SetField(p.Meeting, "_revisionQueue", null);
        Call(p.Meeting, "RebuildPolicies");
        Call(p.Meeting, "Confirm");
        return p.View.Script.FrozenCounts == null ? "一度通したのに凍結されない" : null;
    }

    // 説明の字が出ている札: 字と表示が合い、主ボタンは隠れ、議題は動いていない
    private static string ReasonShown(Probe p, string text)
    {
        var reason = Field<Label>(p.Meeting, "_footerReason");
        if (reason.text != text) return "説明の字が違う: " + reason.text;
        if (reason.style.display != DisplayStyle.Flex) return "説明が出ていない";
        var confirm = Field<Button>(p.Meeting, "_confirmButton");
        if (confirm.style.display != DisplayStyle.None) return "説明が出ているのに主ボタンが出ている" + OverlapText(p, reason, confirm);
        return Field<bool>(p.Meeting, "_policyTransition") ? "説明が出ているのに議題が動いた" : null;
    }

    // 説明の字と主ボタンの矩形、説明の字の押しの扱い、両方の中心を取った要素（NG の理由で、どこが重なり何が押しを取るかを追う）
    private static string OverlapText(Probe p, Label reason, Button confirm)
    {
        var host = p.Holder.GetComponent<UIDocument>().rootVisualElement;
        if (host?.panel == null) return "（矩形は取れない）";
        host.panel.Pick(Vector2.zero);
        var labelBox = reason.worldBound;
        var buttonBox = confirm.worldBound;
        var labelPick = host.panel.Pick(labelBox.center);
        var buttonPick = host.panel.Pick(buttonBox.center);
        return "（説明 " + RectText(labelBox) + " 押し " + reason.pickingMode + "・主ボタン " + RectText(buttonBox) + "・説明の中心の押し " + ElementText(labelPick) + "・主ボタンの中心の押し " + ElementText(buttonPick) + "）";
    }

    // 説明が消えて主ボタンが戻った札: 説明は出ず、主ボタンが出ていて、字が label と同じ
    private static string FooterRestored(Probe p, string label)
    {
        if (Field<Label>(p.Meeting, "_footerReason").style.display != DisplayStyle.None) return "説明が消えていない";
        var confirm = Field<Button>(p.Meeting, "_confirmButton");
        if (confirm.style.display != DisplayStyle.Flex) return "主ボタンが戻っていない";
        return confirm.text == label ? null : "主ボタンの字が違う: " + confirm.text;
    }

    // 議題の移り（次へ）の終わり。batch では動画（experimental.animation）が進まないので、終わりの処理を手で書く（MeetingGatePlan と同じ）
    private static void FinishMove(Probe p, int agenda)
    {
        SetField(p.Meeting, "_policyTransition", false);
        SetField(p.Meeting, "_agendaIndex", agenda);
        Call(p.Meeting, "RebuildPolicies");
        Call(p.Meeting, "RefreshAgenda");
    }

    // 重みを動かして次へを通し、議題 2 の紙へ進める
    private static string ToPlan(Probe p)
    {
        Call(p.Meeting, "SetWeight", 0, 0);
        Call(p.Meeting, "DecideAgenda");
        if (!Field<bool>(p.Meeting, "_policyTransition")) return "重みを動かした後の次へが通らない";
        FinishMove(p, 1);
        return null;
    }

    // 議題 2 で案を選ばずに次へを押した後の札（説明が出て、主ボタンは隠れている）。押せる箱の検査は、この札で押せる物を見る
    private static string ReasonOnPlan(Probe p)
    {
        var error = ToPlan(p);
        if (error != null) return error;
        Call(p.Meeting, "DecideAgenda");
        return ReasonShown(p, "対策の案を選んでください");
    }

    // 本物の紙（押しを Pick で拾う箱）: 議題 1 で重みを選ばずに次へ → 説明が出て主ボタンが隠れる → 重みを選ぶ → 説明が消えて主ボタンが戻り、その中心を主ボタンが取る → 次へで議題 2 へ
    private static string MeetingReasonPolicy()
    {
        var p = NewMeetingPanelProbe();
        var error = PlayScenes(p, 1) ?? OpenMeetingFromDesk(p);
        if (error != null) return error;
        Call(p.Meeting, "DecideAgenda");
        if ((error = ReasonShown(p, "方針の重みを選んでください")) != null) return error;
        Call(p.Meeting, "SetWeight", 0, 0);
        if ((error = FooterRestored(p, "決めて次へ")) != null) return error;
        if ((error = PickedAt(p, Field<Button>(p.Meeting, "_confirmButton"), "主ボタン")) != null) return error;
        Call(p.Meeting, "DecideAgenda");
        if (!Field<bool>(p.Meeting, "_policyTransition")) return "重みを動かした後の次へが通らない";
        FinishMove(p, 1);
        return FooterRestored(p, "決めて次へ");
    }

    // 本物の紙: 議題 2 で案を選ばずに次へ → 説明が出て主ボタンが隠れる → 案を選ぶ → 説明が消えて主ボタンが戻り、その中心を主ボタンが取る → 次へで議題 3 へ
    private static string MeetingReasonPlan()
    {
        var p = NewMeetingPanelProbe();
        var error = PlayScenes(p, 1) ?? OpenMeetingFromDesk(p) ?? ToPlan(p);
        if (error != null) return error;
        Call(p.Meeting, "DecideAgenda");
        if ((error = ReasonShown(p, "対策の案を選んでください")) != null) return error;
        Call(p.Meeting, "ChoosePlan", 0);
        if ((error = FooterRestored(p, "決めて次へ")) != null) return error;
        if ((error = PickedAt(p, Field<Button>(p.Meeting, "_confirmButton"), "主ボタン")) != null) return error;
        Call(p.Meeting, "DecideAgenda");
        if (!Field<bool>(p.Meeting, "_policyTransition")) return "案を選んだ後の次へが通らない";
        FinishMove(p, 2);
        return FooterRestored(p, "決めて確認へ");
    }

    // 本物の紙: 確認の頁で決め直しをせずに確定 → 説明が出て主ボタンが隠れる → 議題を決め直す → 議題 1 を選んで決め直す → 次へで確認の頁へ戻る → 説明が消えて主ボタンが戻り、その中心を主ボタンが取る → 確定して新聞へ進む
    private static string MeetingReasonSummary()
    {
        var p = NewMeetingPanelProbe();
        var error = PlayScenes(p, 1) ?? OpenMeetingFromDesk(p);
        if (error != null) return error;
        SetField(p.Meeting, "_agendaIndex", Prop<int>(p.Meeting, "AgendaCount"));
        Call(p.Meeting, "RebuildPolicies");
        Call(p.Meeting, "RefreshAgenda");
        Call(p.Meeting, "Confirm");
        if ((error = ReasonShown(p, "決め直しを試してください")) != null) return error;
        if (p.View.Script.FrozenCounts != null) return "決め直しの前に凍結された";
        Call(p.Meeting, "StartRevision");
        Call(p.Meeting, "ToggleRevision", 0);
        if ((error = FooterRestored(p, "選んだ議題を決め直す")) != null) return error;
        Call(p.Meeting, "DecideRevision");
        Call(p.Meeting, "SetWeight", 0, 0);
        Call(p.Meeting, "DecideAgenda");
        if (!Field<bool>(p.Meeting, "_policyTransition")) return "決め直した議題の次へが通らない";
        SetField(p.Meeting, "_policyTransition", false);
        Call(p.Meeting, "AdvanceFromAgenda");
        if ((error = FooterRestored(p, "確定して新聞へ")) != null) return error;
        if ((error = PickedAt(p, Field<Button>(p.Meeting, "_confirmButton"), "確認の主ボタン")) != null) return error;
        Call(p.Meeting, "Confirm");
        if (!Field<bool>(p.Meeting, "_confirmed")) return "確定されない";
        if (p.View.Script.FrozenCounts == null) return "確定が凍結されない";
        if (Field<Button>(p.Meeting, "_confirmButton").text != "四半期末の新聞へ") return "確定の主ボタンの字が違う";
        p.Shown.Next();
        return InScene(p, PrologueScript.NewspaperScene, "場面 7 の新聞");
    }

    // 本物の紙: 案内の一言は方針→重みを動かした後→手当て→州の声→確認の段で入れ替わり、本編の文は出ない
    private static string MeetingGuideSteps()
    {
        var p = NewPageProbe();
        var error = PlayScenes(p, 1);
        if (error != null) return error;
        error = OpenMeetingFromDesk(p);
        if (error != null) return error;
        if (GuideText(p) != PrologueScript.PolicyGuideLine) return "方針の段の一言が違う: " + GuideText(p);
        Call(p.Meeting, "SetWeight", 0, 0);
        if (GuideText(p) != PrologueScript.PolicyKeepLine) return "重みを動かした後の一言が違う: " + GuideText(p);
        SetField(p.Meeting, "_agendaIndex", 1);
        Call(p.Meeting, "RebuildPolicies");
        if (GuideText(p) != PrologueScript.PlanGuideLine) return "手当ての段の一言が違う: " + GuideText(p);
        SetField(p.Meeting, "_agendaIndex", 2);
        Call(p.Meeting, "RebuildPolicies");
        if (GuideText(p) != PrologueScript.TopicGuideLine) return "州の声の段の一言が違う: " + GuideText(p);
        SetField(p.Meeting, "_agendaIndex", Prop<int>(p.Meeting, "AgendaCount"));
        Call(p.Meeting, "RebuildPolicies");
        return GuideText(p) == PrologueScript.SummaryGuideLine ? null : "確認の段の一言が違う: " + GuideText(p);
    }

    // 経営会議の紙の上で序章を飛ばすと、紙は本編の初めの値へ戻り（閉じた回数 1）、終わりは 1 回
    private static string SkipOnMeeting()
    {
        var p = NewPageProbe();
        var error = PlayScenes(p, 1);
        if (error != null) return error;
        error = OpenMeetingFromDesk(p);
        if (error != null) return error;
        Call(p.View, "Finish", false);
        if (p.Done != 1) return "終わりが " + p.Done + " 回";
        if (p.Left != 1) return "経営会議の紙が戻らない（閉じた回数 " + p.Left + "）";
        if (Field<VisualElement>(p.Meeting, "_meetingPage").style.display != DisplayStyle.None) return "経営会議の紙が出たまま";
        return Field<object>(p.Meeting, "_input") == null ? null : "入力が残る";
    }

    // 序章の経営会議の紙（本物）: 進行役の名前と「稟議への効き」は出さず、予定の種と名簿は変わらない（副PL 決定 2）
    private static string MeetingPaperNoNameNoForecast()
    {
        GameRun.ResetAll();
        // 画面の組み立て（起動のときの処理。タイトルと名簿が種を読む）は先に済ませ、組み終えた後で種と名簿を 0・null にする。
        // それから序章の操作だけを見る（序章の中で種を読めば 0 から変わる）
        var p = NewPageProbe();
        var built = StaticField<long>(typeof(PersonRoster), "_builtSeed");
        var savedPlanned = StaticField<long>(typeof(GameRun), "_plannedSeed");
        var savedTable = StaticField<object>(typeof(PersonRoster), "_built");
        SetStatic(typeof(GameRun), "_plannedSeed", 0L);
        SetStatic(typeof(PersonRoster), "_built", (object)null);
        try
        {
            var error = PlayScenes(p, 1);
            if (error != null) return error;
            error = OpenMeetingFromDesk(p);
            if (error != null) return error;
            var texts = Texts(p.Holder.GetComponent<UIDocument>().rootVisualElement);
            if (texts.Any(text => text.Contains("進行役"))) return "進行役の字が出ている";
            if (texts.Any(text => text.Contains("稟議への効き"))) return "「稟議への効き」が出ている";
            if (StaticField<long>(typeof(GameRun), "_plannedSeed") != 0L) return "予定の種が変わった（紙が種を決めた）";
            if (StaticField<long>(typeof(PersonRoster), "_builtSeed") != built) return "PersonRoster の名簿が変わった";
            if (StaticField<object>(typeof(PersonRoster), "_built") != null) return "PersonRoster の名簿が組まれた（紙が名前を引いた）";
            return null;
        }
        finally
        {
            SetStatic(typeof(GameRun), "_plannedSeed", savedPlanned);
            SetStatic(typeof(PersonRoster), "_built", savedTable);
        }
    }

    // 経営会議を離れたあとに遅れて来た次へ（確定の札の呼び）は、何もしない（終わりは増えず、本編の新聞も開かない・副PL 決定 3）
    private static string LateNextIsInert()
    {
        var p = NewPageProbe();
        var error = PlayScenes(p, 1);
        if (error != null) return error;
        error = OpenMeetingFromDesk(p);
        if (error != null) return error;
        var late = p.Shown;
        FinishEnd(p);
        if (p.Done != 1) return "終わりが " + p.Done + " 回";
        late.Next();
        if (p.Done != 1) return "遅れた次へで終わりが増えた";
        return Texts(p.Holder.GetComponent<UIDocument>().rootVisualElement).Contains("確定した結果") ? "本編の新聞が開いた" : null;
    }

    // 確定の札の次へは、確定の時点の入力の次へ送る（後から Source を読むと、外した後に本編の新聞へ落ちる・副PL 決定 3）
    private static string ConfirmCapturesNext()
    {
        var text = File.ReadAllText(Path.Combine(Application.dataPath, "UI", "Meeting", "MeetingController.cs"));
        if (text.Contains("() => Source.Next()")) return "確定の札の次へが後から Source を読んでいる";
        return text.Contains("var next = Source.Next;") ? null : "確定の札の次へを確定の時点で捕まえていない";
    }

    // 序章の新聞を、紙面の口（internal）へ反射で組む。入力元は台本の練習の選びと §4 の固定の文だけを読む
    private static NewspaperView NewPrologueNewspaper(PrologueScript script, Action openNext, out object source)
    {
        var sourceType = typeof(PrologueView).Assembly.GetType("PrologueNewspaperSource");
        var iface = typeof(NewspaperView).Assembly.GetType("INewspaperSource");
        source = Activator.CreateInstance(sourceType, script);
        var ctor = typeof(NewspaperView).GetConstructor(Inst, null, new[] { iface, typeof(Action) }, null)
            ?? throw new MissingMemberException("NewspaperView の口（INewspaperSource, Action）が無い");
        return (NewspaperView)ctor.Invoke(new[] { source, openNext });
    }

    // 序章の新聞（本物の紙面）は 1 頁（表紙）だけ: 帯の題は練習の結果、見出しは練習の札（期末なし）。2 頁目・右端の頁送り・頁の数と、練習の数字は出さない
    private static string PrologueNewspaperPaper()
    {
        var view = NewPrologueNewspaper(new PrologueScript(), () => { }, out _);
        var front = Texts(view.Root);
        if (!front.Contains(PrologueScript.ResultTitle)) return "帯の題が「練習の結果」でない";
        if (front.Any(text => text.Contains("保存済み"))) return "保存済みの字が出ている";
        if (!front.Contains(PrologueScript.PracticeLabel)) return "見出しの札が練習の札でない";
        if (front.Any(text => text.Contains("期末"))) return "見出しに「期末」が付いている";
        if (front.Any(text => text.Contains("今四半期の数字"))) return "今四半期の数字が出ている";
        if (view.Root.Q(className: "newspaper__paper-edge--next") != null) return "右端の頁送りが出ている";
        if (view.Root.Q(className: "newspaper__paper-page-count") != null) return "頁の数が出ている";
        var number = new[] { "10.0", "9.0", "100", "102" }.FirstOrDefault(word => front.Any(text => text.Contains(word)));
        return number == null ? null : "練習の数字「" + number + "」が出ている";
    }

    // 記事を開かなくても「取締役会へ進む」は断りの字を出さず一度で進む（記事は札から読める・Astra 決定 4）
    private static string NewspaperNeedsArticle()
    {
        var script = new PrologueScript();
        var opened = 0;
        var view = NewPrologueNewspaper(script, () => opened++, out _);
        Call(view, "PrimaryAction");
        if (Texts(view.Root).Contains(PrologueScript.ResultRefusal)) return "記事を開く前に断りの字が出た";
        return opened == 1 ? null : "記事を開かずに取締役会へ進まない（" + opened + " 回）";
    }

    // ---- 序章の作り直しの検査（報告の行・板の字・経営会議の右の紙・飛ばすの重なり・新聞の表紙と札）----

    // 矩形 inner が outer の中に入る（縁を含む）
    private static bool Inside(Rect outer, Rect inner) =>
        inner.xMin >= outer.xMin && inner.xMax <= outer.xMax && inner.yMin >= outer.yMin && inner.yMax <= outer.yMax;

    // 取締役会の報告の 3 項目（場面 8）: 行どうしは重ならず、紙（板の下の段）の内側に入る
    private static string ReportRowsInPaper()
    {
        var p = NewPanelProbe();
        var error = PlayScenes(p, 1) ?? PlayMeeting(p) ?? OpenBoardFromNewspaper(p);
        if (error != null) return error;
        p.Holder.GetComponent<UIDocument>().rootVisualElement.panel?.Pick(Vector2.zero);
        var region = Field<VisualElement>(Field<BoardView>(p.View, "_board"), "_docRegion");
        var rows = region.Query<Label>(className: "board__report-row").ToList();
        if (rows.Count != 3) return "報告の行が 3 つでない: " + rows.Count;
        for (var i = 0; i < rows.Count; i++)
        {
            var box = rows[i].worldBound;
            if (!(box.width > 0f) || !(box.height > 0f)) return "行 " + (i + 1) + " の矩形が無い";
            // 字が箱から出ていないか（箱の高さが字の行数に届くか）。箱だけを比べると、字が下の行へはみ出しても重なりを捕まえられない
            var wrapped = rows[i].MeasureTextSize(rows[i].text, rows[i].resolvedStyle.width, VisualElement.MeasureMode.Exactly, 0f, VisualElement.MeasureMode.Undefined);
            if (wrapped.y > box.height + 1f) return "行 " + (i + 1) + " の字が箱からはみ出す（字の高さ " + (int)wrapped.y + "・箱 " + (int)box.height + "）";
            if (!Inside(region.worldBound, box)) return "行 " + (i + 1) + " が紙の外: 行 " + RectText(box) + " / 紙 " + RectText(region.worldBound);
            for (var j = i + 1; j < rows.Count; j++)
                if (box.Overlaps(rows[j].worldBound)) return "行 " + (i + 1) + " と行 " + (j + 1) + " が重なる: " + RectText(box) + " / " + RectText(rows[j].worldBound);
        }
        return null;
    }

    // 判断の根拠は短い行から先頭へ入るだけ出す。出した行は短い順に並ぶ（入らない分は出さない）
    private static string ReportRationaleShortFirst()
    {
        var p = NewProbe();
        var error = PlayScenes(p, 1) ?? PlayMeeting(p) ?? OpenBoardFromNewspaper(p);
        if (error != null) return error;
        var rationale = p.View.Script.ReportRows()[1].Text;
        if (string.IsNullOrEmpty(rationale)) return "判断の根拠が空";
        var lengths = rationale.Split('／').Select(line => line.Length).ToList();
        for (var i = 1; i < lengths.Count; i++)
            if (lengths[i] < lengths[i - 1]) return "判断の根拠が短い順でない: " + rationale;
        return null;
    }

    // 取締役会の板の上の字（序章の練習の札）は出さない。地の無い字が板の上に浮かない
    private static string BoardNoFloatingPeriod()
    {
        var p = NewProbe();
        var error = PlayScenes(p, 1) ?? PlayMeeting(p) ?? OpenBoardFromNewspaper(p);
        if (error != null) return error;
        var period = Field<BoardView>(p.View, "_board").Root.Q<Label>(className: "board__heading-period");
        return period != null && !string.IsNullOrEmpty(period.text) ? "板の上に字が出ている: " + period.text : null;
    }

    // 本編の経営会議の右の紙は年度計画の札のまま（序章の判断材料は出さない）
    private static string MainSideUnchanged()
    {
        var p = NewMeetingPanelProbe();
        var texts = Texts(Field<VisualElement>(p.Meeting, "_side"));
        if (texts.Contains("今回の判断材料")) return "本編の右の紙に判断材料が出ている";
        return texts.Contains("年度計画") ? null : "本編の右の紙に年度計画の札が無い: " + string.Join(" / ", texts);
    }

    // 経営会議の右上の枠（序章）: 議題の途中は「今回の判断材料」の争点と今の選び。年度計画の札と利点・懸念は出さない
    private static string MeetingSideDisputeAndChoice()
    {
        var p = NewMeetingPanelProbe();
        var error = PlayScenes(p, 1) ?? OpenMeetingFromDesk(p);
        if (error != null) return error;
        var side = Field<VisualElement>(p.Meeting, "_side");
        var texts = Texts(side);
        if (!texts.Contains("今回の判断材料")) return "枠の見出しが「今回の判断材料」でない: " + string.Join(" / ", texts);
        if (!texts.Contains("論点") || !texts.Contains("今の選択")) return "論点と今の選択の項目が無い";
        if (!texts.Contains("翌四半期に、どの方針に力を入れるか決めます。")) return "方針の議題の争点が出ていない";
        if (texts.Any(text => text.Contains("利点") || text.Contains("懸念"))) return "利点・懸念が出ている";
        if (side.Query<Label>(className: "meeting-plan-material-plan-heading").ToList().Count > 0) return "本編の年度計画の札が出ている";
        var planError = ToPlan(p);
        if (planError != null) return planError;
        if (!Texts(side).Contains("年度計画の遅れ対策を決めます。")) return "手当ての議題の争点が出ていない";
        Call(p.Meeting, "ChoosePlan", 0);
        return Texts(side).Contains("加入者を伸ばす案を先にする") ? null : "今の選びが案の名になっていない";
    }

    // 経営会議の右上の枠（序章）の確認の頁: 決めた議題の名前と選んだ案だけ（判断材料の字と利点・懸念は出さない）
    private static string MeetingSideSummary()
    {
        var p = NewMeetingPanelProbe();
        var error = PlayScenes(p, 1) ?? OpenMeetingFromDesk(p) ?? ToPlan(p);
        if (error != null) return error;
        Call(p.Meeting, "ChoosePlan", 0);
        ShowSummary(p);
        var texts = Texts(Field<VisualElement>(p.Meeting, "_side"));
        if (!texts.Contains("決めた議題と選んだ案")) return "確認の枠の見出しが無い: " + string.Join(" / ", texts);
        if (!texts.Contains("年度計画の遅れ対策")) return "決めた議題の名前が出ていない";
        if (!texts.Contains("加入者を伸ばす案を先にする")) return "選んだ案が出ていない";
        return texts.Any(text => text.Contains("今回の判断材料") || text.Contains("論点") || text.Contains("利点") || text.Contains("懸念")) ? "確認の枠に判断材料の字が残っている" : null;
    }

    // 経営会議の確認の頁を出す（序章の右の紙は決めた議題と選んだ案になる）
    private static void ShowSummary(Probe p)
    {
        SetField(p.Meeting, "_agendaIndex", Prop<int>(p.Meeting, "AgendaCount"));
        Call(p.Meeting, "RebuildPolicies");
    }

    private static string SummaryOnMeeting(Probe p)
    {
        var error = MeetingShownDesk(p);
        if (error != null) return error;
        ShowSummary(p);
        return null;
    }

    // 序章を飛ばす（上端の副操作）の矩形に、字や押せる物が重ならない。経営会議の紙の箱も含め、画面に出ている物を見る
    private static string SkipOverlapAt(Probe p)
    {
        var host = p.Holder.GetComponent<UIDocument>().rootVisualElement;
        host.panel?.Pick(Vector2.zero);
        var skip = p.View.Root.Q<Button>(className: "prologue__skip");
        if (skip == null || !ShownInTree(skip) || !(skip.worldBound.width > 0f)) return "序章を飛ばすが出ていない";
        var box = skip.worldBound;
        var year = Field<Label>(p.View, "_yearTag");
        var hits = new List<string>();
        foreach (var element in host.Query<VisualElement>().ToList())
        {
            if (element == skip || element == year || skip.Contains(element)) continue;
            // 字のある物だけを見る（字の無い押し・飾りは見た目の重なりにならない。机の一面の押しは字が無い）
            var label = element as Label;
            var button = element as Button;
            if (label == null && button == null) continue;
            if (label != null && string.IsNullOrEmpty(label.text)) continue;
            if (button != null && string.IsNullOrEmpty(button.text)) continue;
            if (!ShownInTree(element)) continue;
            var rect = element.worldBound;
            if (!(rect.width > 0f) || !(rect.height > 0f)) continue;
            if (rect.Overlaps(box)) hits.Add(ElementText(element));
        }
        return hits.Count == 0 ? null : "飛ばす " + RectText(box) + " に重なる: " + string.Join(" / ", hits);
    }

    // 序章を飛ばすが他の要素と重ならない（場面ごと・経営会議の議題ごと・確認の頁）
    private static string SkipOverlapFree()
    {
        var problems = new List<string>();
        void Check(string where, Func<Probe, string> reach, string kind = "panel")
        {
            var p = kind == "meeting" ? NewMeetingPanelProbe() : NewPanelProbe();
            var error = reach(p) ?? SkipOverlapAt(p);
            if (error != null) problems.Add(where + "（" + error + "）");
        }
        Check("場面 1 の札", p => null);
        Check("場面 1 の机", p => { EnterDesk(p); return null; });
        Check("場面 5 の机", p => PlayScenes(p, 1) ?? MeetingDeskAt(p));
        Check("場面 5 の地図", p => PlayScenes(p, 1) ?? MapDesk(p));
        Check("場面 7 の新聞", p => PlayScenes(p, 1) ?? PlayMeeting(p) ?? InScene(p, PrologueScript.NewspaperScene, "場面 7 の新聞"));
        Check("場面 8 の取締役会", p => PlayScenes(p, 1) ?? PlayMeeting(p) ?? OpenBoardFromNewspaper(p));
        Check("場面 6 の経営会議・方針", p => PlayScenes(p, 1) ?? MeetingShownDesk(p), "meeting");
        Check("場面 6 の経営会議・案", p => PlayScenes(p, 1) ?? MeetingShownDesk(p) ?? ToPlan(p), "meeting");
        Check("場面 6 の経営会議・確認の頁", p => PlayScenes(p, 1) ?? SummaryOnMeeting(p), "meeting");
        return problems.Count == 0 ? null : string.Join(" / ", problems);
    }

    // 序章の表紙（頁 1）: 増減の字を出さず、直前の決定の記事の見出しと本文を出す
    private static string NewspaperNoGrowth()
    {
        var p = NewPanelProbe();
        var error = PlayScenes(p, 1) ?? PlayMeeting(p) ?? InScene(p, PrologueScript.NewspaperScene, "場面 7 の新聞");
        if (error != null) return error;
        var front = Field<NewspaperView>(p.View, "_newspaper").Root.Q(className: "newspaper__front");
        if (front == null) return "表紙が出ていない";
        var texts = Texts(front);
        var grown = new[] { "前Q", "100.0", "102.0", "前Q比", "加入者（万人）" }.FirstOrDefault(word => texts.Any(text => text.Contains(word)));
        if (grown != null) return "表紙に増減の字が出ている: " + grown;
        if (!texts.Contains("準備を始める｜上場")) return "直前の決定の記事の見出しが出ていない: " + string.Join(" / ", texts);
        return texts.Contains("社外取締役を迎え、報告の手順を確認します。") ? null : "直前の決定の記事の本文が出ていない";
    }

    // 経営会議（場面 6）の議題の欄は、左上の序章の年度の札の下に 6px 以上あく（札と議題の欄の上の線が触れない）
    private static string AgendaBelowYearTag()
    {
        var p = NewMeetingPanelProbe();
        var error = PlayScenes(p, 1) ?? MeetingShownDesk(p);
        if (error != null) return error;
        var host = p.Holder.GetComponent<UIDocument>().rootVisualElement;
        host.panel?.Pick(Vector2.zero);
        var agenda = host.Q(className: "meeting-agenda");
        var tag = Field<Label>(p.View, "_yearTag");
        if (agenda == null || tag == null) return "議題の欄か年度の札が無い";
        if (!(tag.worldBound.height > 0f) || !(agenda.worldBound.height > 0f)) return "議題の欄か年度の札のレイアウトが無い（画面に出ていない）";
        var gap = agenda.worldBound.yMin - tag.worldBound.yMax;
        return gap >= 6f ? null : "議題の欄と年度の札の間が " + gap.ToString("0.0") + "px（6px 以上）: 札 " + RectText(tag.worldBound) + " / 議題 " + RectText(agenda.worldBound);
    }

    // 取締役会の報告の 3 項目（場面 8）は、上の札（序章の意思決定報告の紙・board__doc-host）の矩形と重ならない
    private static string ReportRowsBelowCard()
    {
        var p = NewPanelProbe();
        var error = PlayScenes(p, 1) ?? PlayMeeting(p) ?? OpenBoardFromNewspaper(p);
        if (error != null) return error;
        p.Holder.GetComponent<UIDocument>().rootVisualElement.panel?.Pick(Vector2.zero);
        var board = Field<BoardView>(p.View, "_board");
        var card = Field<VisualElement>(board, "_documentHost").worldBound;
        if (!(card.width > 0f) || !(card.height > 0f)) return "札の矩形が無い（画面に出ていない）";
        var rows = Field<VisualElement>(board, "_docRegion").Query<Label>(className: "board__report-row").ToList();
        if (rows.Count != 3) return "報告の行が 3 つでない: " + rows.Count;
        foreach (var row in rows)
            if (row.worldBound.Overlaps(card)) return "報告の行が札と重なる: 行 " + RectText(row.worldBound) + " / 札 " + RectText(card);
        return null;
    }

    // 序章の新聞の全体（表紙を含む）に「前期」「今期」の字が出ない（練習の増減を今期の業績に見せない・Astra 決定 4）
    private static string NewspaperNoPreviousWords()
    {
        var p = NewPanelProbe();
        var error = PlayScenes(p, 1) ?? PlayMeeting(p) ?? InScene(p, PrologueScript.NewspaperScene, "場面 7 の新聞");
        if (error != null) return error;
        var texts = Texts(Field<NewspaperView>(p.View, "_newspaper").Root);
        var word = new[] { "前期", "今期" }.FirstOrDefault(w => texts.Any(text => text.Contains(w)));
        return word == null ? null : "新聞に「" + word + "」の字が出ている: " + texts.First(text => text.Contains(word));
    }

    // 序章の表紙の記事の見出し（準備を始める｜上場）は、上の大きな見出しと 6px 以上あく。位置は画面に出た矩形で比べる
    private static string NewspaperArticleGap()
    {
        var p = NewPanelProbe();
        var error = PlayScenes(p, 1) ?? PlayMeeting(p) ?? InScene(p, PrologueScript.NewspaperScene, "場面 7 の新聞");
        if (error != null) return error;
        p.Holder.GetComponent<UIDocument>().rootVisualElement.panel?.Pick(Vector2.zero);
        var front = Field<NewspaperView>(p.View, "_newspaper").Root.Q(className: "newspaper__front");
        var headline = front?.Q<Label>(className: "newspaper__headline");
        var article = front?.Q<Label>(className: "newspaper__inplace-title");
        if (headline == null || article == null) return "上の見出しか記事の見出しが無い";
        if (!(headline.worldBound.height > 0f) || !(article.worldBound.height > 0f)) return "見出しの矩形が無い（画面に出ていない）";
        var gap = article.worldBound.yMin - headline.worldBound.yMax;
        return gap >= 6f ? null : "記事の見出しと上の見出しの間が " + gap.ToString("0.0") + "px（6px 以上）: 上 " + RectText(headline.worldBound) + " / 記事 " + RectText(article.worldBound);
    }

    // 札を押すと、表紙の同じ場所の記事が替わる（読み物の窓は開かない）
    private static string NewspaperStampSwitchesArticle()
    {
        var p = NewPanelProbe();
        var error = PlayScenes(p, 1) ?? PlayMeeting(p) ?? InScene(p, PrologueScript.NewspaperScene, "場面 7 の新聞");
        if (error != null) return error;
        var newspaper = Field<NewspaperView>(p.View, "_newspaper");
        var stamp = newspaper.Root.Q<Button>(className: "newspaper__stamp-unit--0");
        if (stamp == null) return "本社の札が無い";
        InvokeClick(stamp);
        var texts = Texts(newspaper.Root.Q(className: "newspaper__front"));
        var hqHeadline = "本社を置く｜" + p.View.Script.HqCity + "市";
        if (!texts.Contains(hqHeadline)) return "札を押しても本社の記事が出ない（" + hqHeadline + "）: " + string.Join(" / ", texts);
        if (texts.Contains("準備を始める｜上場")) return "前の記事が残っている";
        return newspaper.Root.Q(className: "newspaper__reader") == null ? null : "札を押して読み物の窓が開いた";
    }

    // 札の字は 2 行で全部出る（「…」を出さず、市の名を切らない）
    private static string NewspaperStampLabelsWhole()
    {
        var p = NewPanelProbe();
        var error = PlayScenes(p, 1) ?? PlayMeeting(p) ?? InScene(p, PrologueScript.NewspaperScene, "場面 7 の新聞");
        if (error != null) return error;
        var labels = Field<NewspaperView>(p.View, "_newspaper").Root.Query<Label>(className: "newspaper__stamp-word").ToList();
        if (labels.Count != 4) return "札の字が 4 つでない: " + labels.Count;
        var texts = labels.Select(label => label.text).ToList();
        var cut = texts.FirstOrDefault(text => text.Contains("…"));
        if (cut != null) return "札の字が切られている: " + cut.Replace("\n", "／");
        if (!texts.Any(text => text.Contains(p.View.Script.HqCity + "市"))) return "本社の市の名が札に出ていない";
        var branch = (p.View.Script.BranchCity ?? GameRun.DefaultBranchCity) + "市";
        return texts.Any(text => text.Contains(branch)) ? null : "支社の市の名が札に出ていない";
    }

    // 札（番号）を押して表紙の記事を替える（押せる物の状態を作る）
    private static string SwitchArticle(Probe p, int index)
    {
        var stamp = Field<NewspaperView>(p.View, "_newspaper")?.Root.Q<Button>(className: "newspaper__stamp-unit--" + index);
        if (stamp == null) return "札 " + index + " の箱が無い";
        InvokeClick(stamp);
        return null;
    }

    private static string ScreenTagMarks()
    {
        var p = NewProbe();
        if (ScreenTag.MarkOf(p.View.Root) != "31 序章") return "序章の札が違う: " + ScreenTag.MarkOf(p.View.Root);
        EnterDesk(p);
        return ScreenTag.MarkOf(Desk(p).Root) == null ? null : "序章の机に札が付いている: " + ScreenTag.MarkOf(Desk(p).Root);
    }

    private static string LedgerOnDesk(bool withWorld)
    {
        GameRun.ResetAll();
        if (withWorld) GameRun.StartNew(1L);
        var records = (System.Collections.IList)typeof(HqProposalView).GetField("SharedDecisionRecords", Stat).GetValue(null);
        var recordType = typeof(HqProposalView).GetNestedType("DecisionRecord", BindingFlags.NonPublic | BindingFlags.Public);
        var stale = new HqProposalView.Proposal("999", 1, "前の対局の稟議", "部", "起案", string.Empty, "1.0", string.Empty, 0, "x");
        records.Add(Activator.CreateInstance(recordType, Inst, null, new object[] { stale, HqProposalView.Decision.Reject }, null));
        try
        {
            var p = NewProbe();
            EnterDesk(p);
            var desk = Desk(p);
            Call(desk, "ShowInbox");
            if (desk.Root.Q<Button>("hqTrayMode-pending") == null || desk.Root.Q<Button>("hqTrayMode-done") == null) return "未決箱の見出しに判断待ち・対応済の切り替えが無い";
            Call(desk, "ToggleLedger");
            if ((int)Call(desk, "CurrentTrayEntryCount") != 0) return "判断の前から対応済に件がある（前の対局の判断が見える）";
            Call(desk, "ToggleLedger");
            Approve(p, 0);
            Call(desk, "ShowInbox");
            Call(desk, "ToggleLedger");
            var texts = Texts(desk.Root);
            if (texts.Any(t => t.Contains("999") || t.Contains("前の対局の稟議"))) return "前の対局の判断が出ている";
            if (!texts.Contains("001") || !texts.Contains("承認")) return "序章の判断（001・承認）が対応済に出ない: " + string.Join(" / ", texts);
            if (!texts.Contains("対応済")) return "対応済の見出しが出ない";
            if (!desk.Root.Q<Button>("hqTrayMode-done").ClassListContains("parts-segment__item--on")) return "対応済を開いても切り替えの対応済が選ばれていない";
            if ((int)Call(desk, "CurrentTrayEntryCount") != 1) return "対応済の件数が 1 でない";
            Call(desk, "ToggleLedger");
            return desk.Root.Q<Button>("hqTrayMode-pending").ClassListContains("parts-segment__item--on") ? null : "判断待ちへ戻しても切り替えの判断待ちが選ばれていない";
        }
        finally
        {
            records.Clear();
        }
    }

    private static string DeskAfterClosedPeriod()
    {
        GameRun.ResetAll();
        GameRun.StartNew(1L);
        if (!HqProposalView.TryClosePeriod()) return "期を閉じられない（前提）";
        GameRun.ResetAll();
        var p = NewProbe();
        var error = Play(p, 0);
        if (error != null) return "期を閉じた後の序章が通らない: " + error;
        return p.Done == 1 && HqProposalView.Script == null ? null : "終わりが " + p.Done + " 回・口が空でない";
    }

    private static string ResetClearsScript()
    {
        HqProposalView.Script = new HqProposalView.ScriptDesk();
        GameRun.ResetAll();
        return HqProposalView.Script == null ? null : "ResetAll の後も台本の口が残る";
    }

    private static string MainDeskUnchanged()
    {
        GameRun.ResetAll();
        GameRun.StartNew(1L);
        var view = new HqProposalView(() => { });
        var texts = Texts(view.Root);
        if (view.Root.Q<VisualElement>("appHeader") == null) return "上の帯が出ない";
        if ((int)Call(view, "CurrentTrayEntryCount") != HqProposalView.PendingProposalCount) return "未決箱の件数が Core の未決と合わない";
        if (!texts.Contains("経営会議を開く")) return "「経営会議を開く」が出ない";
        return texts.Any(t => t.StartsWith("回覧", StringComparison.Ordinal)) ? null : "回覧の箱が出ない";
    }

    private static string BranchOptionsByHq()
    {
        var expected = new[]
        {
            new[] { "クレイガ", "カルロサ" },
            new[] { "グラハモ", "カルロサ" },
            new[] { "グラハモ", "クレイガ" },
        };
        for (var hq = 0; hq < expected.Length; hq++)
        {
            var p = NewProbe();
            EnterDesk(p);
            Approve(p, hq);
            Call(Desk(p), "ShowInbox");
            ReadCirculation(p); p.View.Script.Desk.OnNext();
            EnterDesk(p);
            var titles = p.View.Script.Desk.Proposals.Select(item => item.Title.Replace("市に支社を置く", string.Empty)).ToArray();
            if (!titles.SequenceEqual(expected[hq])) return "本社 " + hq + " の支社の案: " + string.Join("・", titles);
        }
        return null;
    }

    private static string[] OfficeNames()
    {
        var locations = (Array)typeof(OfficeView).GetField("Locations", Stat).GetValue(null);
        return locations.Cast<object>()
            .Select(item => (string)item.GetType().GetField("Name", Inst).GetValue(item))
            .ToArray();
    }

    private static string OfficeCombos()
    {
        GameRun.StartNew(1L);
        foreach (var combo in Combos)
        {
            GameRun.PrologueHqCity = combo.Hq;
            GameRun.PrologueBranchCity = combo.Branch;
            new OfficeView(() => { });
            var names = OfficeNames();
            if (!names.SequenceEqual(combo.Names)) return "本社 " + combo.Hq + "・支社 " + combo.Branch + ": " + string.Join(" / ", names);
        }
        return null;
    }

    private static string OfficeDefault()
    {
        GameRun.StartNew(1L);
        GameRun.PrologueHqCity = GameRun.DefaultHqCity;
        GameRun.PrologueBranchCity = GameRun.DefaultBranchCity;
        new OfficeView(() => { });
        var expected = new[] { "本社ビル・グラハモ市", "支社・クレイガ市" };
        return OfficeNames().SequenceEqual(expected) ? null : "既定の名前が今の表と違う: " + string.Join(" / ", OfficeNames());
    }

    private static string OfficeAfterChain()
    {
        var p = NewProbe();
        var error = Play(p, 2);
        if (error != null) return error;
        FinishEnd(p);
        if (p.Done != 1) return "終わりが " + p.Done + " 回";
        GameRun.ResetAll();
        GameRun.StartNew(1L);
        var office = new OfficeView(() => { });
        var expected = Combos[4].Names;
        if (!OfficeNames().SequenceEqual(expected)) return "名前が違う: " + string.Join(" / ", OfficeNames());
        // 次の拠点の押しは、画面の切り替えが終わるまで受け付けない（OfficeView.Busy）。バッチでは切り替えを終える時計が回らないので、拠点の番号を直接入れて札を組む
        var label = Field<Label>(office, "_locationLabel");
        var index = typeof(OfficeView).GetField("_locationIndex", Inst);
        var refresh = typeof(OfficeView).GetMethod("RefreshAll", Inst);
        for (var i = 0; i < expected.Length; i++)
        {
            index.SetValue(office, i);
            refresh.Invoke(office, null);
            if (!label.text.Contains(expected[i])) return "拠点 " + (i + 1) + " の札が違う: " + label.text;
        }
        return null;
    }

    private static string FoundingLinePlayed()
    {
        GameRun.PrologueHqCity = "カルロサ";
        GameRun.PrologueBranchCity = "グラハモ";
        GameRun.ProloguePlayed = true;
        var founding = new FoundingView(() => { }, () => { });
        var line = founding.Root.Q<Label>("foundingPrologueLine");
        if (line == null) return "1 行が無い";
        return Expect(line.text, "序章で選んだこと：本社 カルロサ市・最初の支社 グラハモ市");
    }

    private static string FoundingLineSkipped()
    {
        GameRun.PrologueHqCity = GameRun.DefaultHqCity;
        GameRun.PrologueBranchCity = GameRun.DefaultBranchCity;
        GameRun.ProloguePlayed = false;
        var founding = new FoundingView(() => { }, () => { });
        return founding.Root.Q<Label>("foundingPrologueLine") == null ? null : "飛ばしたのに 1 行が出ている";
    }

    private static string FoundingHeadings()
    {
        var founding = new FoundingView(() => { }, () => { });
        var heading = founding.Root.Q<Label>("foundingBoardLabel");
        if (heading == null) return "見出しが無い";
        var outside = founding.Root.Q<Label>("foundingOutsideDirectors");
        if (outside == null) return "独立社外取締役の行が無い";
        return Expect(heading.text, "社内の取締役") ?? Expect(outside.text, "社外取締役2人（議長 久世 修ほか）");
    }

    private static string CaptionLast()
    {
        var captions = (string[,])typeof(OpeningView).GetField("Captions", Stat).GetValue(null);
        return Expect(captions[6, 0], "最初の6年を振り返る。") ?? Expect(captions[6, 1], string.Empty);
    }

    private static string StartResets()
    {
        GameRun.PrologueHqCity = "カルロサ";
        GameRun.PrologueBranchCity = "グラハモ";
        GameRun.ProloguePlayed = true;
        var p = NewProbe();
        if (p.View.Scene != 0) return "場面が 1 つ目でない";
        return Expect(GameRun.PrologueHqCity, GameRun.DefaultHqCity)
            ?? Expect(GameRun.PrologueBranchCity, GameRun.DefaultBranchCity)
            ?? (GameRun.ProloguePlayed ? "遊んだ印が残っている" : null);
    }
}
