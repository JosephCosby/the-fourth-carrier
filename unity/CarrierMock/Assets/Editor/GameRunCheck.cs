using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Carrier.Core.Governance;
using Carrier.Core.Politics;
using Carrier.Core.Model;
using UnityEngine;
using UnityEngine.UIElements;

// 期の進行（GameRun）を、画面を通さずに値で検査する（RulesBoardFlowCheck と同じ回し方）。
// 回し方: Unity -batchmode -projectPath <unity/CarrierMock> -executeMethod GameRunCheck.Run -quit -logFile <log>
// 出力: scratch/dec097/unityroom/gamerun-check.txt（OK/NG の行と合計）。NG の行には、落ちた期・案件・値の理由を付ける。
// 画面の決裁（CommitStagedDecision）と取締役会の画面は通さない。決裁の窓口（ProposalBridge.Decide）・閉期（TryClosePeriod）・次の期（GameRun.Advance）・取締役会の解決（GovernanceFlow.ResolveBoard）を通す。
public static partial class GameRunCheck
{
    private const string DefaultDir = "scratch/dec097/unityroom";
    private const string CheckName = "gamerun-check.txt";
    private const int ExpectedItems = 102;
    private const float ShelfBottomLimit = 392f;
    private const int Periods = 8;
    private const long SeedA = 950301L;
    private const long SeedB = 424242L;
    private const int BoardSeedSearch = 50;
    private const int TermSeeds = 10;
    private const int TermInjectSeeds = 4;
    private static readonly string[] Labels =
    {
        "7年度 第1四半期", "7年度 第2四半期", "7年度 第3四半期", "7年度 第4四半期",
        "8年度 第1四半期", "8年度 第2四半期", "8年度 第3四半期", "8年度 第4四半期"
    };

    // 落ちた検査の理由。Fail で書き、Line が NG の行に付ける
    private static string _why;
    // 直前に作った資金繰りの世界の数（NG の理由に付ける）
    private static string _shortNote = "";
    // 可決の次の閉期の結果（通ったときのログに付ける）
    private static string _approveNote = "";

    public static void Run()
    {
        _items = ItemsFromArgs();
        var lines = new List<string>();
        lines.Add(Line("(a)", "期の表示が 7年度第1〜第4四半期・8年度第1〜第4四半期と進む", CheckLabels));
        lines.Add(Line("(b)", "閉じた期ごとの一方向の印（SharedPeriodClosed）が次の期で戻り、もう一度閉じられる", CheckStaticsRestored));
        lines.Add(Line("(c)", "各期に新しく出た稟議が Core から作られ 社長決裁と専決の合計で 3〜10 件（持ち越しは数えない）", CheckTrayCounts));
        lines.Add(Line("(d)", "同じシードで 2 回回した期 3 の世界（現金・加入者・稟議の並び）が一致", CheckSameSeedWorld));
        lines.Add(Line("(e)", "例外が出ない（8 期の通し）", CheckNoException));
        lines.Add(Line("(f)", "規程の可決 → 次の期で規程が切り替わり、発効待ちは発効の前に消えない", CheckRulesSwitch));
        lines.Add(Line("(g)", "期の途中で値を変えてから進めても、期ごとの印が戻り、閉じた後の結果が残る", CheckChangedStateThenAdvance));
        lines.Add(Line("(h)", "閉期の二重呼び出し・次の期への二重呼び出し・開始の前の記録の読みが状態を壊さない", CheckDoubleCalls));
        lines.Add(Line("(i)", "案件 ID の違う稟議を全件、決裁の窓口で決裁しても固定表の例外が出ない", CheckDecisionsByID));
        lines.Add(Line("(j)", "閉期後の結果: 却下は実績 0・実行されなかった承認は実績 0・件数が稟議の件数と一致", CheckResults));
        lines.Add(Line("(k)", "同じシードで同じ初期の世界と稟議（seed なしは乱数・-opts の seed 無しは null）", CheckSeed));
        lines.Add(Line("(l)", "取締役会待ち（Kind 15）: 承認 → 閉じる前に採決で可決 → 承認した期の閉じで実行 → 取締役会に可決の記録・新聞に実行された行", CheckBoardWaiting));
        lines.Add(Line("(m)", "何もしない方針で議案の出たシードを数える（出なくても赤にしない）・可決の経路（Ended・進めない・ResetAll）は ForceDismissalMotion で必ず通す", CheckDismissalPath));
        lines.Add(Line("(n)", "開いた期の年度・四半期と閉じた後の期の位置が、GameRun の期番号の年度・四半期（YearOf・QuarterOf）と一致する", CheckFiscalPeriods));
        lines.Add(Line("(o)", "画面に出す柱の今の値（AppHeader.PlanPillars）が、読み直した値と一致する", CheckPillarText));
        lines.Add(Line("(p)", "慣らしの年の 4 期は、現金を 0 にして閉じても議案も段階 2 以上も出ない（B・C も含む）", CheckTrainingYear));
        lines.Add(Line("(q)", "debugdismiss は UNITYROOM の定義で無効（判定の表を実行で確かめる）・起動語が無ければ議案を出さない", CheckDebugDismissGate));
        lines.Add(Line("(r)", "解職を採決 → 社長室を去る（一択）→ 最終業績録（採決の後の値）→ タイトルへ（ResetAll）→ 再開始", CheckEndingPath));
        lines.Add(Line("(s)", "ギャラリーの社長室を去る画面は従来の三択（選択のボタン 3 つ）のまま", CheckGalleryLeave));
        lines.Add(Line("(z67)", "解職の採決の演出の台本: 取締役 4 人が 1 回ずつ票を言い、賛成の数と可決・否決が Core の採決（ResolveDismissal）と一致する（可決と否決の 2 通り）・議長の 1 枚目は経路で分かれ、経路 C で「未達」と言わない", CheckVoteMovieScript));
        lines.Add(Line("(t)", "終了の通知（GameEnded）は可決のときだけ 1 回出る（否決では出ない）", CheckEndNotice));
        lines.Add(Line("(u)", "最終業績録の値は採決の後の世界（GameRun.EndWorld）の値と一致する", CheckEndingWorld));
        lines.Add(Line("(n2)", "通常版の勝ち（FR-113・debugwin）: 期 1 の閉期で最終業績録へ進み、続きからを消さず、「会社を続ける」で同じ閉じた期に戻り、次の期を閉じても二度は終わらない", CheckNormalWinContinue));
        lines.Add(Line("(n1)", "通常版（短縮モードなし・創業から）を全部承認で 48 期まで無人で進め、稟議の題が空にならず、閉期・解職の採決・次の期が止まらない（seed 1・2）", CheckNormalLongRun));
        lines.Add(Line("(v)", "自然に出た議案（全部承認・シード 1〜20・最大 40 期）の画面の数字が、その経路の条件を満たす（経路 B は前の年度末に予告が立っていたことも見る・経路ごとの件数）", CheckNaturalReasonFigures));
        lines.Add(Line("(z50)", "解職の理由の字（直近 3 年度の営業利益・使用可能現金と 0.75 期分）が、新聞と同じ換算（Money.Show の旧い億 → 億ドル）の字と全部一致する", CheckReasonFiguresNewspaperConversion));
        lines.Add(Line("(z51)", "閉期後の確保済み（新聞・取締役会の持ち越し・次の期の帯）が、閉期後の予約の字で揃う。取締役会で可決しない期は 0 の行を出さず、可決して予約が足された期は持ち越しと次の期の帯が同じ", CheckClosedReservedAgreement));
        lines.Add(Line("(w)", "短縮（16 期）の通し: 期 16 の閉じの直後は終わっておらず、取締役会を閉じる操作（CloseBoardAtTermEnd）で初めて終わる。解任されないシードは勝ちか準備未了で終わり、終わりは Judge と一致し、字が合う。GameEnded は各シード 1 回（解任のシードは解任で終わる）。期 16 は次の期へ進めず（CanAdvance が偽・Advance は動かない）、終わった後の取締役会を閉じる操作は真を返さない", CheckTermEnds));
        lines.Add(Line("(z)", "撮影の口 debugterm の判定の表（(q) と同じ形）: UNITYROOM の定義があれば無効・値は won か unfinished だけ有効・起動語が無ければ無効。バッチは無効", CheckDebugTermGate));
        lines.Add(Line("(x)", "準備未了の文: 未達の年度が 1 以上の世界は期 16 の閉じで準備未了になり、文に未達の年数（N ≥ 1）が出る（期 16 の初めに未達を 1 にして作る）", CheckTermUnfinished));
        lines.Add(Line("(z70)", "出荷物の始め方（Start.Unityroom・関所 16 期・最長 40 期）: 期 16 は語だけ最後の期で、方針と声の議題・取締役会待ちの議題・段階の印は止めない。期 16 を閉じると関所に止まり、期 40 だけが本当の最後の期（Opus のレビュー P2-A）", CheckGateKeepsNextPeriodMechanics));
        lines.Add(Line("(z77)", "関所なしの始め方（アーリーアクセス版・関所 0・最長 40 期）: 期 16 で止まらず期 17 へ進み、期 17 は中計になり、未上場なら期 40 の閉期で準備の途中で終わる（20261202-aac35fd8）", CheckNoGateRunsToForty));
        lines.Add(Line("(y)", "短縮モードの解任: 期 1 の強制議案を可決すると解任で終わり、通知は 1 回、勝ちと準備未了の札と文は出ない（解任の経路は短縮でも従来どおり）", CheckTermDismissal));
        lines.Add(Line("(z2)", "期 16（短縮の最後の期）の字（本社の机・新聞・取締役会・最終業績録）に「次の期」「次期」「持越し」「持ち越し」が出ない", CheckPeriodSixteenWords));
        lines.Add(Line("(z3)", "期 16 の議事と議題: 取締役会の必要な手続きは職務報告の 1 件で、改定議案の札と投票の字は出ない・解職の議案の札は見える順の 02・取締役会待ちの稟議は札にも件数にも出ない・「チュートリアル」の札は出ない・年度計画の札の下端は 392 以内（03 の有る無しで決まり、待ちの件数には依らない）。会議の左の議題は年度計画と確認だけで、社員の声の議題は出せない。事務所でも声を議題に上げる選択は出ない（期 16 を開いた時点）。期 1 は必要な手続き 2 件・方針の議題・声の議題と、事務所の選択を出せる", CheckLastTermAgenda));
        lines.Add(Line("(z4)", "稟議の見込みの一言（有利・不利）が行の向きと食い違わない: 期 1 の 2 つのシードの全件で、「：有利」の行がある案件の一言に「有利な見込み：なし」が出ず、「：不利」か「（不利）」の行がある案件の一言に「／不利：なし」が出ない", CheckForecastSummaryDirections));
        lines.Add(Line("(z5)", "取締役会の下の帯の右の主ボタン: 全議事を閉じると、期 1〜15 は「（次の期の名前）へ」（例「7年度 第2四半期へ」）・期 16 は「業績録へ」が出る。採決が残る間は出ない。採決の途中・後の板に「次期を始める」は出ない（板の判定は BoardView.NextButtonWord・画面の字で見る）", CheckNextFooterButton));
        lines.Add(Line("(z6)", "期 1 の本社の机・閉じた後の新聞の表の頁・取締役会の字に前の年を前提にする語が無い（昨年・前年・去年・前回・数字つきの 6年度。統計の頁は見ていない）。議長の自動の開きと経営会議の右の紙の結果の塊は期 1 で偽（判定の表の真の側も確かめる）", CheckFirstPeriodNoPriorYearWords));
        lines.Add(Line("(z7)", "開始の確認・タイトル・エンディングの勝ち／準備の文に、会社設立・就任・創業の・創業から・標準開業・創業の4年が出ない（字を集めるか、文の定数と関数を読む）", CheckOnboardingWords));
        lines.Add(Line("(z8)", "取締役会の「次の期の判断待ち N 件」が、次の期を始めた直後の机の未決の件数（HqProposalView.PendingProposalCount）と一致する（シード 1〜10・期 1〜4 の閉じる直前に読み、進めた後の机と突き合わせる）", CheckBoardNextCountMatchesDesk));
        lines.Add(Line("(z9)", "机で最初の稟議を開いた画面に稟議の紙（名前 hqProposalPaper）があり、「下に続きがあります」の印が出ない（シード 1〜10 の最初の稟議・印は名前 hqPaperContinuation で見る）", CheckDeskHasNoContinuationMark));
        lines.Add(Line("(z10)", "稟議の見込みの行の列（名前・評価・値）を組み直した「名前：評価（値）」（評価の無い見込みの幅と内訳は「名前：値」）が、見込みの文字列（一言と (z4) が読む行）と全件一致し、評価は得る物・払う物・危うさの行だけに付く（シード 1〜10 の全稟議）", CheckForecastRowsMatchLines));
        lines.Add(Line("(z11)", "判断待ちの箱の頁送り: 範囲と件数の字（例「1–5 / 6件」・0 件は「0件」）と左右の矢印の有無が、表の 5 行と一致する（画面の箱と同じ純関数を読む）", CheckTrayPagerTable));
        lines.Add(Line("(z12)", "下の帯の右の枠（主ボタン）の字: 紙を開いていない・紙を開いて判断が未選択・判断を選んだ・結果を表示中の 4 状態で、帯の字が想定どおり（「次の提案を開く」は帯に出ない）", CheckFooterMainButton));
        lines.Add(Line("(z13)", "部屋の色の組: 経営会議の既定（壁・腰壁・机・机の胴・床・椅子・光）が今の値と全項目一致し、取締役会の組は壁・机・机の胴・床・椅子の 5 つとも既定と違い、取締役会の机の胴は取締役会の腰壁とも違う。取締役会の組で組んだ部屋の床・壁・腰壁・机・机の胴・椅子の材質の色と光の色が、その組の値と一致する", CheckRoomPalettes));
        lines.Add(Line("(z14)", "取締役会の整理: 期 1 を閉じた直後の板で、議題の札は「未記録」。記録の欄を置くと「記録済み」になる。記録の後と議事が全部閉じた後の板（議題 01 と議題 02 の頁）に「決議待ち」「件の議事を閉じました」「残る議事は」が出ない。頁の番号札は 1〜N", CheckBoardTidy));
        lines.Add(Line("(z15)", "期の切り替えの演出: 幕の純関数 PeriodTransition.Parts（閉じた期と次の期の年度・四半期）が期 1〜15 の全てで形どおり・期 4→5 の境（7→8・4→1）と期 12→13（9→10・4→1）を字で比べる。取締役会の主ボタンの字は期 1〜15 で「（次の期の名前）へ」・期 1 と期 4 は文字で（「7年度 第2四半期へ」「8年度 第1四半期へ」）・期 16 で「業績録へ」（BoardView.NextLabel を読む）", CheckPeriodTransitionText));
        lines.Add(Line("(z15b)", "期の切り替えの幕の木（PeriodTransition.BuildLine）: 期 1→2 は四半期の枠だけに 1 と 2 が入り年度は枠にならない・期 4→5 は年度（7 と 8）と四半期（4 と 1）の両方の枠・期 12→13 は年度の枠が 9 と 10 で幅を決める字が 2 字、四半期は 4 と 1", CheckPeriodTransitionTree));
        lines.Add(Line("(z19)", "期 2 以降の取締役会の行き止まり: 期 1 を可決（①）・持ち越し（②）で閉じて期 2 へ進んでも、期 2 の板で議題 02 が出ないか記録でき、議題を全部閉じると主ボタンが「7年度 第3四半期へ」で出る。期 1 の既定の板は 02 を出す（③）", CheckRevisionDeadEnd));
        lines.Add(Line("(z20)", "規程から戻った板と持ち越しの続き: ①期 1 の 02 の頁から承認のルールを開き現行に戻して閉じると、板の 02 の札が消え報告の頁が選ばれる②期 1 持ち越し→期 2 持ち越し→期 3 で 02 が出て可決を記録できる③期 2 の取締役会の主ボタンの字が「7年度 第3四半期へ」（字で比べる）", CheckRevisionReturnAndCarry));
        lines.Add(Line("(z22)", "取締役会の左の棚の札: 02・03・取締役会待ち 0〜3 件の 16 通りで、札の上端と高さを板から読む（札はスクロールの中身・上端に BoardView.ShelfScrollTop を足す）。札は 01・02・03・待ち（1 件ずつ）・閲覧資料・年度計画の順に上から並び、重ならない。期 1（02 あり・待ち 0・03 なし）の 01・02・閲覧資料・年度計画は上 32・118・210・234、03 あり・待ち 0 は 02 118・03 194・閲覧資料 270・年度計画 298、期 16（02・03 なし・待ち 0）は閲覧資料 118・年度計画 142、02 なし・待ち 1 件は待ち 118・閲覧資料 208・年度計画 232。棚の高さ 392 を超える板はスクロールで見るので、下端を _note に書く", CheckShelfPlacement));
        lines.Add(Line("(z60)", "会議の右の紙の年度と残りの期: 期 1〜16 の経営会議（閉じた直後）で、年度計画の年は次の期の年（Core の年の位置と暦が一致）、残りの期は QuartersToJudgment と一致（暦の式とも一致）、結果の見出しの年は年度末の期なら閉じた年・それ以外は前の年で、判定済みの年度が無い期には結果の見出しが出ない。期 9 と期 13 を確かめる", CheckMeetingPaperYearsAndRemaining));
        lines.Add(Line("(z61)", "会議の右の紙の柱の字: 結果の塊のある経営会議（次の年度の間ずっと）は柱ごとの目標の％と達成・ぎりぎり・未達を最後に閉じた年度の柱（Core の値）から出す。固定の 72%・91% が出ない。期 9 と期 13 の結果の見出しは違う", CheckMeetingPaperPillars));
        lines.Add(Line("(z63)", "取締役会待ちの稟議の札: 02・03 の 4 通りで待ち 1 件の板を組み、札は番号つきの押せる札で中に釦が無く、押すと紙に採決する・持ち越しが出て重ならず、持ち越すと札と紙の字が変わり閉じた数が 1 増える（20261202-248a6593）", CheckWaitingButtonsInsideCard));
        lines.Add(Line("(z65)", "合議の印: 机の稟議の紙に「合議」の見出しと、Core の合議（起案者本人を除く）と同じ数・同じ賛否の「部署 氏名 役職：賛成／留保／懸念」の行が出る", CheckConsultationMarks));
        lines.Add(Line("(z66)", "閉じる × の押せる範囲は 44px 四方（見た目 24〜28px のまま中心から広げる・作った × は HitButton）", CheckCloseHitArea));
        lines.Add(Line("(z16)", "回覧の束（段 A）: Core の回覧（割合 100% の専決）の数が束の見出し・札と一致し、閲を Core に記録すると束から減り、札を開くと紙が出て × で戻る。期限は 2 期後の開始。閲と意見の札は期を越えて残り、意見は次期の同種の専決の得点に効く。未閲は 2 期後に綴じる。回覧の無い束は「回覧なし」と用途", CheckCirculationTray));
        lines.Add(Line("(z17)", "回覧の台帳と紙の折り目（段 B）: 副タブ「回覧」の行き先は台帳（見出し「回覧の台帳　2件」・行 2・Core の期限）・台帳 0 件で「台帳の回覧はありません」・二度目に開いた紙に意見の操作・紙の「全文・費用・承認記録」に Core の基準額・版・承認者・期限があり、現金変動・完成・異議は無い", CheckReadCirculations));
        lines.Add(Line("(z18)", "旧い回覧の画面の語（段 C）: 本社の机・机の紙・台帳の字に「回覧の一覧を開く」「ほかの束」「単独承認の一覧」「判断は本社の提案」「異議」「見本」が出ない", CheckOldCirculationWords));

        lines.Add(Line("(z21)", "回覧の紙・束・台帳の枠が上の帯の下端と下の帯の上端の間に入り、左の稟議の箱（右端 230）に食い込まない（層は押しを通す）。実行の印の期の字は回覧が置かれた期（期 2 に開いても期 1）", CheckCirculationFrames));
        lines.Add(Line("(z23)", "回覧の紙の × と期限の札と「？」の窓の矩形: 紙の × と期限の札は inline の位置と大きさで比べ、「？」の窓（確認印）は画面（960×540）の内に入り、窓の × も窓と画面の内に入る。紙の × と期限の札・「？」の窓の × は互いに重ならない", CheckCirculationRects));
        lines.Add(Line("(z24)", "全文の幕（折り目）: 開くと右の欄の札は出ず、幕の中の「押す」が紙の内に出て押せ（押印の途中の印が立つ）、押印の後は幕の既読の印と「現在：閲覧済」が映り、閉じると右の欄と紙の押すが読了の状態に戻る（batch では押印の動きが終わらないので、途中の印と終わった後の処理を直接見る）", CheckFoldStamp));
        lines.Add(Line("(z25)", "最後の期（期 16）の本社の机: 取締役会待ちの稟議（資金繰りの防衛の借入・国債）は「承認」が出ず、押印の理由の箱に「最終期は取締役会に回せません」が出る。期末でない世界の同じ稟議では「承認」が出て理由の字は出ない", CheckTermEndApprovalBlock));
        lines.Add(Line("(z26)", "情報・統計に頁送りと続きの印が無い: 節 0〜3（財務は 3 タブ）の画面に ‹ ›・「n / m」の番号・「下に続きがあります」の印（名前 hqPaperContinuation）が無く、財務の明細の ScrollView の横バーが Hidden", CheckInfoNoPagerNoContinuation));
        lines.Add(Line("(z27)", "情報・統計の節が 4 つで旧い入口が無い: 札の字が 会社・設備／財務／市場・料金／承認のルール・firstSection: 1 で財務の三表のタブが出る・「料金」「設備」「制度」だけの札が無い・市場・料金の節に市場の 6 つの名（都心〜辺境）と会社の 7 つの名（自社・メリディアン〜ヘロン）が 1 回ずつで「見本」「第1市場」「他社1」「今の料金」「競合の動き」が無い・会社・設備の節に社名の見出しと「設備」の見出しがあり、未取得の行の値が「0」でない", CheckInfoSections));
        lines.Add(Line("(z28)", "財務の右の常設説明が無く、行内の説明が開閉する: 三表のタブに info__note が 0 個・全 ScrollView の横バーが Hidden・説明のある行（B/S の使える額・確保済み・C/F の 3 区分・各表の端数処理）を押すと ▼ と直下の説明（高さが 20 の倍数）が出て、もう一度押すと閉じる。P/L・B/S の比べる図の面（infoFinanceChart）が absolute で出て、C/F には出ない", CheckInfoFinanceExplain));
        lines.Add(Line("(z29)", "社内の部署の表: 部署タブに見出し（階／部署／人数）と階数ぶんの行があり、行を押すと同じ行の直下に士気の行が開いて（office__paper は増えない）もう一度押すと閉じる。部署・声・人物タブの字に項目区切りの「｜」が無い", CheckInsideDepartmentTable));
        lines.Add(Line("(z30)", "社内の顔: 社員の声（Core）すべてで、吹き出しと人物タブの顔が人事情報と同じ hi__face--<話し手の鍵> を持ち、旧い office__portrait-- が無い", CheckInsideFaces));
        lines.Add(Line("(z31)", "人事の部署切替: 10 単位すべてで、矢印と「n / 10」の札が紙の内の下端にあり、右上に矢印が無い・先頭に ‹ と末尾に › が無い・札の n が単位の番号・hi__card と重ならない（経営会議を含む）・人の紙を開くと切替の行が隠れる", CheckHrUnitPager));
        lines.Add(Line("(z32)", "地図の面の切替: 州の詳細・地域報告のタブが同じ top・大きさ、全国集計のボタンは別の段（左下でない）で紙の内・×・州の名・タブ・担当の字と交わらず、3 面とも字が「全国集計」で National 面だけ選択の見た目、字「概況」「全体の様子」が出ない、縮めた紙の広げるボタンの字がタブと違い、シェアの見出しは縮めた紙と大きい紙とも「会社別シェア」で始まる", CheckMapFaceSwitch));
        lines.Add(Line("(z33)", "社内と人事情報の人数: 人事情報の 8 部署＝Core の部署の人数、本社の階の合計＝本社の合計＝8 部署の合計、各階＝その階の部署の和、部署タブの行の人数の字が Core と一致、課員の和＝部署から長と課長を除いた数", CheckOrgHeadcount));
        lines.Add(Line("(z34)", "サービスエリアの記号の意味: 紙の行が 7 つで、各行に記号（地図と同じ area__sw の部品か地図の絵の切り出し）と意味の字があり、字に「斜線」「点模様」「破線」が出ない。見本データ（Core 未接続）", CheckAreaLegendPage));
        lines.Add(Line("(z35)", "承認のルールの重ね: 情報・統計を残して重ねる紙を開き、× と紙の外で閉じる。← 情報・統計は出ず、取締役会の経路は従来どおり", CheckRulesOverlay));
        lines.Add(Line("(z36)", "決裁表の役職: 役職名を添えた 4 段の記号が課長から社長まで 1〜4 段でそろう", CheckRulesRoleMarks));
        lines.Add(Line("(z37)", "議長の警告: 予告の札が危機の印と名称を持ち、押すと中央の言葉の説明札（720px・最大12行）が開く。幕または×で閉じると札が残り、右の参照紙は開かない", CheckChairWarningSlip));
        lines.Add(Line("(z38)", "本編の机に秘書の案内の箱（「秘書からの案内」の字・hq__table-secretary）が出ない。箱の USS の寸法と下の右欄の札の位置は USS の値のまま", CheckSecretaryGuideBox));
        lines.Add(Line("(z39)", "期 1 の情報・統計・全国地図・サービスエリアの加入者の字が Core の全社加入者と一致し、固定の 684.0万人と州別の前期比を出さない", CheckFirstPeriodSubscriberTexts));
        lines.Add(Line("(z40)", "規程を提出したゲームを ResetAll して始め直すと、提出済み・可決待ち・否決・履歴が残らず、既定の現行・下書きへ戻る", CheckRulesResetForNewGame));
        lines.Add(Line("(z41)", "情報・統計／会社・地図／全国集計・サービスエリアに、Core に無い固定の会社現況（混雑・計画・更新）が出ない", CheckNoFixedCompanyCurrentTexts));
        lines.Add(Line("(z42)", "情報・統計／会社と地図／全国集計が共通して出す全社加入者の字が、期 1 の Core の値と一致する", CheckSharedCompanyTextMatches));
        lines.Add(Line("(z43)", "戻した信用格付（情報・統計・全国地図・サービスエリア）と全国人口カバー（全国地図）の字が、Core の値と Godot と同じ書式で一致する", CheckRestoredCompanyCurrentTexts));
        lines.Add(Line("(z44)", "会社・設備に人口カバー率と局数（今）の行があり、増強の計画は承認が無いとき「なし」と出て、Core に無い固定の字が出ない", CheckUnavailableCompanyCurrentTexts));
        lines.Add(Line("(z45)", "設備の承認済みの件数（1件・実施済みのみで「なし」）、実施済みの除外、地域の2面の見本注記を確認", CheckApprovedNetworkProposalAndRegionNote));
        lines.Add(Line("(z46)", "候補比較のボタンの角丸と下縁を USS で確認", CheckCompareButtonShape));
        lines.Add(Line("(z47)", "集計・不成立通知のボタンの角丸と下縁を USS で確認", CheckProgressButtonShape));
        lines.Add(Line("(z48)", "創業の話のボタンの角丸と下縁を USS で確認", CheckOpeningButtonShape));
        lines.Add(Line("(z49)", "社員の声・本社・経営会議・共通・タイトル・開始確認・取締役会・情報・人事・社員一覧・全国地図・サービスエリア・社内風景・新聞・エンディング・株主総会・回覧・起案机・承認のルール・メニュー・退任・変更稟議・判断・計画・観戦・見本一覧のボタンの角丸と下縁を USS で確認", CheckVoicesButtonShape));
        lines.Add(Line("(z68)", "取締役会で止まった・否決された・実行されなかった稟議の回覧: 紙と全文の幕の状態と印が Core の決裁の記録（承認＝実行済・取締役会待ち＝決議待・否決・未実行）と合い、「実行済」と書かない", CheckBoardCirculationWords));
        lines.Add(Line("(z69)", "選挙の記事: 16 期の通しで選挙は期 16 を閉じたときだけ（FirstElectionTick 19）・新聞の一面に「総選挙、」の欄と Core の得票率・記事に政権で変わる率の前後・期 1〜15 の号には出ない・閉じた後の情報・統計は次の選挙を「任期の間はありません」と言う", CheckElectionNews));
        lines.Add(Line("(z71)", "裏の手の発覚の新聞: A1・B1・D1 の発覚で一面（Rank 0）に発覚の短信が 1 件・題は 16 字以内・発覚していない世界には出ない", CheckMisconductNews));
        lines.Add(Line("(z72)", "解職の理由 4: 重大の手（A6・D1）の発覚で解職の議案と理由 4（不正の発覚）が立ち、採決の台本の議長の 1 枚目が不正の発覚の筋で営業赤字の理由と違う", CheckMisconductDismissal));
        lines.Add(Line("(z73)", "皮肉の終わり: 不正の手を使い未発覚なら IronicEnding が真で上場の一言が IronicClearLines・発覚後と B1（グレー）だけでは偽", CheckMisconductIronic));
        lines.Add(Line("(z74)", "続きから: 期 3 の始めの保存を読み直して同じ決裁で 2 期進めた対局が、切らずに進めた対局と Core の保存のバイト列・数字・可決・決算・結果で一致する。消した保存と壊れた保存では続きからを出さない", CheckAutoSaveRoundTrip));
        lines.Add(Line("(z75)", "稟議の見込みの減収・費用・増収・削減できる費用に負の額が出ず（負は増収・削減できる費用の正の額）、未決の同じ料金の競合の一言は相手の番号を持ち「承認できません」と言わない。料金の申請内容の行は今→後の料金と値上げ・値下げ・据え置きを持つ（シード 1〜10 の全稟議）", CheckForecastSignsAndRivalText));
        lines.Add(Line("(z76)", "unityroom 版の年度計画の紙の 2 行: 上場までの道のり（1年目は慣らし・以後は慣らしを除く達成 N / 3・未達があれば準備の途中）と解職までの段階（段階ごとに次の年度末に起きること）を FiscalPlanView から作り、通常の始め方では出さない", CheckShowcaseRoadLines));
        lines.Add(Line("(z78)", "免許の更新の短信: 自社の免許の更新で一面に更新料つきの短信が 1 件・他社の更新では出ない・他社の免許の失効では出ず、自社の免許が全部失効した世界では Rank 0 の失効の短信が 1 件（網を借りる段落つき）・題は 16 字以内", CheckLicenseRenewalNews));
        lines.Add(Line("(z79)", "本物の流れでの免許の更新・失効の短信: 関所なしの始め方で稟議を決めずに 40 期まで回し、始まりの免許が満了する期 37 を閉じた後の新聞に自社の更新か失効の短信が 1 件だけ出る（上場で先に終わるシードは次へ）", CheckLicenseRenewalNewsInRun));
        lines.Add(Line("(z80)", "創業からの始まり: タイトルの「創業から始める」で始めると FoundedTick が 0 以上・加入者 0・期 1 は 1年度・机に稟議が届く。普通に始めると FoundedTick -1・期 1 は 7年度", CheckFoundingStart));
        lines.Add(Line("(z81)", "競りの短信: 同じ帯域で落札があった回の売れ残りは不成立と書かず売れ残りの短信・落札の無い回は不成立・自社の資格停止で Rank 1 の短信が 1 件で他社の停止では出ない・題は 16 字以内", CheckAuctionNews));
        lines.Add(Line("(z82)", "審理と制裁の短信: 審理の公示（4四半期後に裁定）・処分なし・裁定の是正命令は 1 件で違反・過料の字なし・制裁金は裁定と段で行が分かれ段は次の重さを言う・他社の制裁金と工事停止では出ない・工事停止と条件の加重で 1 件ずつ・題は 16 字以内", CheckRulingSanctionNews));
        lines.Add(Line("(z83)", "首位の連続の短信: 首位に立った期・4 と 8 四半期守った期・明け渡した期に Rank 1 の短信が 1 件ずつ・連続の途中と unityroom の始め方と達成の後は出ない・題は 16 字以内", CheckLeadStreakNews));
        lines.Add(Line("(z84)", "社長の頼みの新しい返り: 同じ地域の品質の改善を 2 度頼むと 2 度目は Promoted で同じ系列の稟議を返し社長指示の印が付き、秘書の一言がその番号を言う。被覆 100% の地域の圏外の拡大は CongestionRelief で組まれ CoverageFull が真。断りの次の手（借入・費用の見直し）に文があり、なしは文が無い", CheckPresidentRequestReturns));
        lines.Add(Line("(z85)", "条件の「増やして」: 設備か広告の増額のある稟議に 1.25 倍・1.5 倍の札が出て、押せる札は額の前後・押せない札は理由を持つ。現金を安全の線＋今期の額にすると「資金の安全の線を割ります」の押せない札が出る（シード 1〜10）", CheckRaiseConditionCards));
        lines.Add(Line("(z86)", "政権待ち: 印を付けた稟議で「選挙後に回す」を選べ、見込みの内訳に 3 政権の 1 年の効きの行・理由の箱に再開の期が出る。回すと印が回した段になり、結果の号の選挙の記事に見出しと判定（正解・待ち損・同じ）の段落が載る", CheckRegimeWaitScreens));

        lines.RemoveAll(line => line == null);
        var passed = 0;
        foreach (var line in lines) if (line.StartsWith("OK ", StringComparison.Ordinal)) passed++;
        lines.Add("合計 " + lines.Count + " 件中 " + passed + " 件 OK" + (_items == null ? string.Empty : "（-items で絞った回・全件は " + ExpectedItems + "）"));
        if (_items != null && lines.Count - 1 != _items.Count) lines.Add("NG 項目の記号が見つからない: " + string.Join(",", _items) + "（回した " + (lines.Count - 1) + " 件）");
        var dir = OutputDir();
        Directory.CreateDirectory(dir);
        var checkPath = Path.Combine(dir, _items == null ? CheckName : Path.GetFileNameWithoutExtension(CheckName) + "-items.txt");
        File.WriteAllText(checkPath, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        Debug.Log("GameRunCheck: " + passed + " / " + ExpectedItems + " OK を書いた: " + checkPath);
    }

    private static bool CheckVoicesButtonShape()
    {
        var path = Path.Combine(Application.dataPath, "UI", "Voices", "Resources", "Voices", "Voices.uss");
        var uss = File.ReadAllText(path);
        foreach (var expected in new[]
        {
            new[] { ".voices__card", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { ".voices__card--back", "border-radius: var(--radius-control)" }
        })
        {
            var match = Regex.Match(uss, Regex.Escape(expected[0]) + @"\s*\{([^}]*)\}");
            if (!match.Success) return Fail(expected[0] + " が無い");
            for (var index = 1; index < expected.Length; index++)
                if (!match.Groups[1].Value.Contains(expected[index])) return Fail(expected[0] + " に " + expected[index] + " が無い");
        }
        return CheckHqButtonShape() && CheckMeetingButtonShape() && CheckCommonButtonShape() && CheckTitleButtonShape() && CheckFoundingButtonShape() && CheckBoardButtonShape() && CheckInfoHrRosterButtonShape() && CheckNewspaperEndingShareholdersButtonShape() && CheckOtherButtonShapes();
    }

    private static bool CheckOtherButtonShapes()
    {
        var directory = Path.Combine(Application.dataPath, "UI");
        foreach (var expected in new[]
        {
            new[] { "Menu", ".menu__button", "var(--radius-control)" },
            new[] { "Leave", ".leave__button", "var(--radius-control)" },
            new[] { "Leave", ".leave__choice", "var(--radius-control)" },
            new[] { "Amend", ".amend__btn", "var(--radius-control)" },
            new[] { "Judge", ".judge__chip", "var(--radius-control)" },
            new[] { "Plan", ".plan__paper", "var(--radius-control)" },
            new[] { "Plan", ".plan__button", "var(--radius-control)" },
            new[] { "Watch", ".watch__button", "var(--radius-control)" },
            new[] { "Gallery", ".gallery__title-back", "" },
            new[] { "Gallery", ".gallery__back", "" },
            new[] { "Gallery", ".gallery__entry", "var(--radius-control)" }
        })
        {
            var path = Path.Combine(directory, expected[0], "Resources", expected[0], expected[0] + ".uss");
            var uss = File.ReadAllText(path);
            foreach (var state in new[] { "", ":active" })
            {
                var selector = expected[1] + state;
                var match = Regex.Match(uss, @"(?m)^" + Regex.Escape(selector) + @"\s*(?:,\s*[^{}]+)?\s*\{([^}]*)\}");
                if (!match.Success) return Fail(expected[0] + " の " + selector + " が無い");
                var required = state == "" ? new[] { "border-bottom-width: 5px" } : new[] { "border-top-width: 5px", "border-bottom-width: 2px" };
                foreach (var value in required)
                    if (!match.Groups[1].Value.Contains(value)) return Fail(selector + " に " + value + " が無い");
                // 同じ詳しさの規則は後ろが勝つので、角丸は「そのセレクタで始まる塊のうち角丸を書いた最後の塊」を読む（群の規則の後ろに 8px の別規則を足した形を偽の合格にしない）
                var radiusBlock = Regex.Matches(uss, @"(?m)^" + Regex.Escape(selector) + @"\s*(?:,\s*[^{}]+)?\s*\{([^}]*)\}").Cast<Match>().Select(m => m.Groups[1].Value).LastOrDefault(b => b.Contains("border-radius:")) ?? string.Empty;
                if (state == "" && expected[2] != "" && !radiusBlock.Contains("border-radius: " + expected[2]))
                    return Fail(selector + " の角丸が違う");
            }
        }
        foreach (var expected in new[]
        {
            new[] { "Leave", ".leave__button--short", "var(--radius-control)" },
            new[] { "Amend", ".amend__btn--small", "var(--radius-control)" },
            new[] { "Gallery", ".gallery__title-back", "var(--radius-control)" },
            new[] { "Gallery", ".gallery__back", "var(--radius-control)" }
        })
        {
            var path = Path.Combine(directory, expected[0], "Resources", expected[0], expected[0] + ".uss");
            var match = Regex.Match(File.ReadAllText(path), @"(?m)^" + Regex.Escape(expected[1]) + @"\s*\{([^}]*)\}");
            if (!match.Success || !match.Groups[1].Value.Contains("border-radius: " + expected[2]))
                return Fail(expected[1] + " の角丸が違う");
        }
        return true;
    }

    private static bool CheckNewspaperEndingShareholdersButtonShape()
    {
        var directory = Path.Combine(Application.dataPath, "UI");
        foreach (var expected in new[]
        {
            new[] { "Newspaper/Newspaper.uss", ".newspaper__paper-edge-tab", "var(--radius-control)" },
            new[] { "Newspaper/Newspaper.uss", ".newspaper__detail", "var(--radius-control)" },
            new[] { "Newspaper/Newspaper.uss", ".newspaper__stamp-unit", "var(--radius-control)" },
            new[] { "Newspaper/Newspaper.uss", ".newspaper__expense-bar-row", "var(--radius-control)" },
            new[] { "Newspaper/Newspaper.uss", ".newspaper__primary-action", "var(--radius-control)" },
            new[] { "Newspaper/Newspaper.uss", ".newspaper__face", "var(--radius-control)" },
            new[] { "Ending/Resources/Ending/Ending.uss", ".ending__press", "var(--radius-control)" },
            new[] { "Shareholders/Resources/Shareholders/Shareholders.uss", ".shareholders__press", "var(--radius-control)" }
        })
        {
            var uss = File.ReadAllText(Path.Combine(directory, expected[0]));
            foreach (var state in new[] { "", ":active" })
            {
                // 頁送りは押す範囲（紙の端の全長）と見た目の札が別の要素で、札は押した親の :active で沈む（ur77 の検収で全長の帯がスクロールバーに見えた）
                var selector = expected[1] == ".newspaper__paper-edge-tab" && state != ""
                    ? ".newspaper__paper-edge" + state + " .newspaper__paper-edge-tab"
                    : expected[1] + state;
                // 行頭に固定する: 同じ字を含む別の規則（複合のセレクタ）を先に拾って、下縁が無いと誤って落ちた（1e2cbab3）
                var match = Regex.Match(uss, @"(?m)^" + Regex.Escape(selector) + @"\s*\{([^}]*)\}");
                var thickness = expected[1] == ".newspaper__stamp-unit" ? "3px" : "5px";
                var required = state == ""
                    ? new[] { "border-bottom-width: " + thickness, "border-radius: " + expected[2] }
                    : new[] { "border-top-width: " + thickness, "border-bottom-width: 2px" };
                if (!match.Success) return Fail(expected[0] + " の " + selector + " が無い");
                foreach (var value in required)
                    if (!match.Groups[1].Value.Contains(value)) return Fail(expected[0] + " の " + selector + " に " + value + " が無い");
            }
        }
        var newspaper = File.ReadAllText(Path.Combine(directory, "Newspaper", "Newspaper.uss"));
        var pageEdge = Regex.Match(newspaper, @"(?m)^" + Regex.Escape(".newspaper__paper-edge") + @"\s*\{([^}]*)\}");
        if (!pageEdge.Success || !pageEdge.Groups[1].Value.Contains("border-radius: var(--radius-control)"))
            return Fail("Newspaper.uss の頁送りの角丸が違う");
        var ending = File.ReadAllText(Path.Combine(directory, "Ending", "Resources", "Ending", "Ending.uss"));
        var main = Regex.Match(ending, Regex.Escape(".ending__main") + @"\s*\{([^}]*)\}");
        if (!main.Success || !main.Groups[1].Value.Contains("border-radius: var(--radius-control)"))
            return Fail("Ending.uss の主ボタンの角丸が違う");
        return true;
    }

    private static bool CheckInfoHrRosterButtonShape()
    {
        var directory = Path.Combine(Application.dataPath, "UI");
        foreach (var expected in new[]
        {
            new[] { "Info", "Info", ".info__shelf", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { "Info", "Info", ".info__btn", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { "Info", "Info", ".info__tab", "border-radius: var(--radius-control)" },
            new[] { "Info", "Info", ".info__fin-toggle", "border-width: 0", "border-radius: var(--radius-control)" },
            new[] { "Hr", "HrInfo", ".hi__content .hi__card", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { "Hr", "HrInfo", ".hi__content .hi__card--tab", "border-radius: var(--radius-control)" },
            new[] { "Hr", "HrInfo", ".hi__content .hi__card--arrow", "border-radius: var(--radius-control)" },
            new[] { "Roster", "Roster", ".roster__card", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            // 州名は押せるが、盤の駒に見えないよう細い縁だけの薄い紙の札にした（Map.uss の .map__name・C13・桜井さんレビュー 5f8b3e8a k8）
            new[] { "Map", "Map", ".map__name", "border-width: var(--border-thin)", "border-radius: var(--radius-tag)" },
            new[] { "Map", "Map", ".map__isle", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { "Map", "Map", ".map__tab", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { "Map", "Map", ".map__detail-btn", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { "Map", "Map", ".map__entry", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { "Area", "Area", ".area__layer-tab", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { "Area", "Area", ".area__detail-toggle", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { "Area", "Area", ".area__pin-disc", "border-bottom-width: 5px", "border-radius: var(--radius-circle)" },
            new[] { "Area", "Area", ".area__panel-tab", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { "Area", "Area", ".area__panel-step", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { "Area", "Area", ".area__p-link", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { "Area", "Area", ".area__p-back", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { "Office", "Office", ".office__btn.office__control", "border-width: 2px", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { "Office", "Office", ".office__btn.office__control:active", "border-top-width: 5px", "border-bottom-width: 2px" },
            new[] { "Office", "Office", ".office__btn.office__control.office__bar-prev", "border-radius: var(--radius-control)" },
            new[] { "Office", "Office", ".office__btn.office__control.office__bar-next", "border-radius: var(--radius-control)" },
            new[] { "Office", "Office", ".office__btn.office__control.office__all-floors", "border-radius: var(--radius-control)" },
            new[] { "Office", "Office", ".office__btn.office__control.office__main-detail", "border-radius: var(--radius-control)" },
            new[] { "Office", "Office", ".office__btn.office__control.office__tab", "border-radius: var(--radius-control)" },
            new[] { "Office", "Office", ".office__btn.office__control.office__mini-floor", "border-radius: var(--radius-control)" },
            new[] { "Office", "Office", ".office__btn.office__control.office__person-row", "border-radius: var(--radius-control)" },
            new[] { "Office", "Office", ".office__btn.office__control.office__floor-back", "border-radius: var(--radius-control)" },
            new[] { "Office", "Office", ".office__btn.office__control.office__speech-action", "border-radius: var(--radius-control)" },
            new[] { "Office", "Office", ".office__btn.office__control.office__page-prev", "border-radius: var(--radius-control)" },
            new[] { "Office", "Office", ".office__btn.office__control.office__page-next", "border-radius: var(--radius-control)" },
            new[] { "Office", "Office", ".office__btn.office__control.office__ops-list", "border-radius: var(--radius-control)" },
            new[] { "Circulation", "Circulation", ".circ__stamp-button", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { "Circulation", "Circulation", ".circ__stamp-button:active", "border-top-width: 5px", "border-bottom-width: 2px" },
            new[] { "Circulation", "Circulation", ".circ__opinion-control", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { "Circulation", "Circulation", ".circ__detail-button", "border-bottom-width: 5px" },
            new[] { "Circulation", "Circulation", ".circ__detail-button", "border-radius: var(--radius-control)" },
            new[] { "Circulation", "Circulation", ".circ__opinion-control:active", "border-top-width: 5px", "border-bottom-width: 2px" },
            new[] { "Circulation", "Circulation", ".circ__detail-button:active", "border-top-width: 5px", "border-bottom-width: 2px" },
            new[] { "Draft", "Draft", ".draft__candidate", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { "Draft", "Draft", ".draft__director", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { "Draft", "Draft", ".draft__btn", "border-bottom-width: 5px" },
            new[] { "Draft", "Draft", ".draft__link", "border-bottom-width: 5px" },
            new[] { "Draft", "Draft", ".draft__btn", "border-radius: var(--radius-control)" },
            new[] { "Draft", "Draft", ".draft__choice", "border-radius: var(--radius-control)" },
            new[] { "Draft", "Draft", ".draft__choice--long", "border-radius: var(--radius-control)" },
            new[] { "Draft", "Draft", ".draft__link", "border-radius: var(--radius-control)" },
            new[] { "Draft", "Draft", ".draft__candidate:active", "border-top-width: 5px", "border-bottom-width: 2px" },
            new[] { "Draft", "Draft", ".draft__director:active", "border-top-width: 5px", "border-bottom-width: 2px" },
            new[] { "Draft", "Draft", ".draft__btn:active", "border-top-width: 5px", "border-bottom-width: 2px" },
            new[] { "Draft", "Draft", ".draft__link:active", "border-top-width: 5px", "border-bottom-width: 2px" },
            new[] { "Rules", "Rules", ".rules__picker-return", "border-width: 2px", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { "Rules", "Rules", ".rules__limit-step", "border-width: 2px", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { "Rules", "Rules", ".rules__limit-action", "border-width: 2px", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { "Rules", "Rules", ".rules__picker-return", "border-radius: var(--radius-control)" },
            new[] { "Rules", "Rules", ".rules__cmp-limit-open", "border-radius: var(--radius-control)" },
            new[] { "Rules", "Rules", ".rules .ah__back", "border-radius: var(--radius-control)" },
            new[] { "Rules", "Rules", ".rules__picker-return:active", "border-top-width: 5px", "border-bottom-width: 2px" },
            new[] { "Rules", "Rules", ".rules__limit-step:active", "border-top-width: 5px", "border-bottom-width: 2px" },
            new[] { "Rules", "Rules", ".rules__limit-action:active", "border-top-width: 5px", "border-bottom-width: 2px" }
        })
        {
            var path = Path.Combine(directory, expected[0], "Resources", expected[0], expected[1] + ".uss");
            var uss = File.ReadAllText(path);
            var matches = Regex.Matches(uss, Regex.Escape(expected[2]) + @"\s*(?:,[^{}]*)?\{([^}]*)\}");
            var found = false;
            foreach (Match match in matches)
            {
                found = true;
                for (var index = 3; index < expected.Length; index++)
                    if (!match.Groups[1].Value.Contains(expected[index])) found = false;
                if (found) break;
            }
            if (!found) return Fail(expected[1] + ".uss の " + expected[2] + " の角丸または縁が違う");
        }
        return true;
    }

    private static bool CheckBoardButtonShape()
    {
        var path = Path.Combine(Application.dataPath, "UI", "Board", "Resources", "Board", "Board.uss");
        var uss = File.ReadAllText(path);
        foreach (var expected in new[]
        {
            new[] { "Button.board__agenda-item", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { ".board__doc-open", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { ".board__doc-materials", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { ".board__remark-row", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { ".board__link", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { ".board__rule-action", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { ".board__footer-primary", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { ".board__doc-materials", "border-radius: var(--radius-control)" },
            new[] { ".board__link", "border-radius: var(--radius-control)" },
            new[] { ".board__rule-action", "border-radius: var(--radius-control)" },
            new[] { ".board__stage-edge", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { ".board__stage-tab", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { ".board__footer-primary:active", "border-top-width: 5px", "border-bottom-width: 2px" },
            new[] { ".board__stage-tab:active", "border-top-width: 5px", "border-bottom-width: 2px" }
        })
        {
            var found = false;
            foreach (Match match in Regex.Matches(uss, @"([^{}]+)\{([^{}]*)\}"))
            {
                if (!match.Groups[1].Value.Split(',').Any(selector => selector.Trim() == expected[0])) continue;
                found = true;
                for (var index = 1; index < expected.Length; index++)
                    if (!match.Groups[2].Value.Contains(expected[index])) found = false;
                if (found) break;
            }
            if (!found) return Fail(expected[0] + " の角丸または縁が違う");
        }
        return true;
    }

    private static bool CheckFoundingButtonShape()
    {
        var path = Path.Combine(Application.dataPath, "UI", "Founding", "Resources", "Founding", "Founding.uss");
        var uss = File.ReadAllText(path);
        foreach (var expected in new[]
        {
            new[] { ".founding__btn", "border-top-width: 2px", "border-right-width: 2px", "border-bottom-width: 5px", "border-left-width: 2px", "border-radius: var(--radius-control)" },
            new[] { ".founding__btn--sub", "border-radius: var(--radius-control)" },
            new[] { ".founding__btn--emblem", "border-radius: var(--radius-control)" },
            new[] { ".founding__btn:active", "border-top-width: 5px", "border-bottom-width: 2px" }
        })
        {
            var matches = Regex.Matches(uss, Regex.Escape(expected[0]) + @"\s*(?:,[^{}]*)?\{([^}]*)\}");
            var found = false;
            foreach (Match match in matches)
            {
                found = true;
                for (var index = 1; index < expected.Length; index++)
                    if (!match.Groups[1].Value.Contains(expected[index])) found = false;
                if (found) break;
            }
            if (!found) return Fail(expected[0] + " の角丸または縁が違う");
        }
        foreach (var selector in new[] { ".founding__btn--main", ".founding__btn--sub", ".founding__btn--emblem", ".founding__btn--emblem-confirm", ".founding__emblem-choice", ".founding__emblem-color-choice", ".founding__emblem-name-choice" })
        {
            var matches = Regex.Matches(uss, Regex.Escape(selector) + @"\s*(?:,[^{}]*)?\{([^}]*)\}");
            if (matches.Count == 0) return Fail(selector + " が無い");
            foreach (Match match in matches)
            {
                var block = match.Groups[1].Value;
                if (Regex.IsMatch(block, @"border-(?:(?:top|right|bottom|left)-)?width\s*:"))
                    return Fail(selector + " が共通の縁幅を上書きしている");
                if (selector != ".founding__btn--sub" && selector != ".founding__btn--emblem" && block.Contains("border-radius:"))
                    return Fail(selector + " が共通の角丸を上書きしている");
            }
        }
        return true;
    }

    private static bool CheckTitleButtonShape()
    {
        var path = Path.Combine(Application.dataPath, "UI", "Title", "Resources", "Title", "Title.uss");
        var uss = File.ReadAllText(path);
        foreach (var expected in new[]
        {
            new[] { ".title__btn", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { ".title__settings-choice", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { ".title__gallery", "border-radius: var(--radius-control)" },
            new[] { ".title__settings-debug", "border-bottom-width: 5px", "border-radius: var(--radius-control)" }
        })
        {
            var match = Regex.Match(uss, Regex.Escape(expected[0]) + @"\s*\{([^}]*)\}");
            if (!match.Success) return Fail(expected[0] + " が無い");
            for (var index = 1; index < expected.Length; index++)
                if (!match.Groups[1].Value.Contains(expected[index])) return Fail(expected[0] + " に " + expected[index] + " が無い");
        }
        foreach (var selector in new[] { ".title__btn--main", ".title__btn--sub", ".title__settings-open", ".title__info-open", ".title__gallery" })
        {
            var match = Regex.Match(uss, Regex.Escape(selector) + @"\s*\{([^}]*)\}");
            if (!match.Success) return Fail(selector + " が無い");
            if (Regex.IsMatch(match.Groups[1].Value, @"border-(?:(?:top|right|bottom|left)-)?width\s*:"))
                return Fail(selector + " が共通の縁幅を上書きしている");
            if (selector != ".title__gallery" && match.Groups[1].Value.Contains("border-radius:"))
                return Fail(selector + " が共通の角丸を上書きしている");
        }
        return true;
    }

    private static bool CheckCommonButtonShape()
    {
        var directory = Path.Combine(Application.dataPath, "UI", "Common", "Resources", "Common");
        foreach (var expected in new[]
        {
            new[] { "AppHeader.uss", ".ah__btn", "border-bottom-width: 5px", "border-radius: 8px" },
            new[] { "AppHeader.uss", "Button.ah__cash", "border-bottom-width: 3px", "border-radius: 8px" },
            new[] { "AppHeader.uss", "Button.ah__plan", "border-bottom-width: 3px" },
            new[] { "AppHeader.uss", "Button.ah__plan", "border-radius: 8px" },
            new[] { "AppHeader.uss", ".ah__back", "border-bottom-width: 5px" },
            new[] { "AppHeader.uss", ".ah__back", "border-radius: 8px" },
            new[] { "President.uss", ".help", "border-bottom-width: 5px", "border-radius: 12px" },
            new[] { "PersonSheet.uss", ".hi__card--arrow", "border-bottom-width: 5px", "border-radius: 14px" }
        })
        {
            var uss = File.ReadAllText(Path.Combine(directory, expected[0]));
            var matches = Regex.Matches(uss, Regex.Escape(expected[1]) + @"\s*(?:,[^{}]*)?\{([^}]*)\}");
            var found = false;
            foreach (Match match in matches)
            {
                found = true;
                for (var index = 2; index < expected.Length; index++)
                    if (!match.Groups[1].Value.Contains(expected[index])) found = false;
                if (found) break;
            }
            if (!found) return Fail(expected[0] + " の " + expected[1] + " の角丸または縁が違う");
        }
        return true;
    }

    private static bool CheckMeetingButtonShape()
    {
        var path = Path.Combine(Application.dataPath, "UI", "Meeting", "Meeting.uss");
        var uss = File.ReadAllText(path);
        foreach (var expected in new[]
        {
            new[] { ".meeting-button.meeting-control", "border-width: 2px", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { ".meeting-button.meeting-control:active", "border-top-width: 5px", "border-bottom-width: 2px" },
            new[] { ".meeting-button.meeting-control.meeting-weight-dot", "border-radius: var(--radius-circle)" },
            new[] { ".meeting-button.meeting-control.meeting-start-confirmation-open", "border-radius: var(--radius-control)" },
            new[] { ".meeting-button.meeting-control.meeting-start-confirmation-cancel", "border-radius: var(--radius-control)" }
        })
        {
            var found = false;
            foreach (Match match in Regex.Matches(uss, @"([^{}]+)\{([^{}]*)\}"))
            {
                if (!match.Groups[1].Value.Split(',').Any(selector => selector.Trim() == expected[0])) continue;
                found = true;
                for (var index = 1; index < expected.Length; index++)
                    if (!match.Groups[2].Value.Contains(expected[index])) found = false;
                if (found) break;
            }
            if (!found) return Fail(expected[0] + " の角丸または縁が違う");
        }
        return true;
    }

    private static bool CheckHqButtonShape()
    {
        var path = Path.Combine(Application.dataPath, "UI", "Hq", "HqProposals.uss");
        var uss = File.ReadAllText(path);
        foreach (var expected in new[]
        {
            new[] { ".hq__control", "border-width: 2px", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { ".hq__control:active", "border-top-width: 5px", "border-bottom-width: 2px" },
            new[] { ".hq__control.hq__circ-arrow", "border-radius: var(--radius-control)" },
            new[] { ".hq__control.hq__decision-approve", "border-radius: var(--radius-control)" },
            new[] { ".hq__control.hq__decision-return", "border-radius: var(--radius-control)" },
            new[] { ".hq__control.hq__paper-prev", "border-radius: var(--radius-control)" },
            new[] { ".hq__control.hq__paper-next", "border-radius: var(--radius-control)" },
            new[] { ".hq__control.hq__proposal-cover-open", "border-radius: var(--radius-control)" },
            new[] { ".hq__control.hq__note-option", "border-radius: var(--radius-control)" },
            new[] { ".hq__control.hq__note-read", "border-radius: var(--radius-control)" },
            new[] { ".hq__control.hq__table-reference", "border-radius: var(--radius-control)" },
            new[] { ".hq__control.hq__consultation-open", "border-radius: var(--radius-control)" },
            new[] { ".hq__control.hq__tray-prev", "border-radius: var(--radius-control)" },
            new[] { ".hq__control.hq__tray-next", "border-radius: var(--radius-control)" },
            new[] { ".hq__control.hq__footer-main", "border-radius: var(--radius-control)" },
            new[] { ".hq__control.hq__table-primary", "border-radius: var(--radius-control)" }
        })
        {
            var matches = Regex.Matches(uss, Regex.Escape(expected[0]) + @"\s*(?:,[^{}]*)?\{([^}]*)\}");
            var found = false;
            foreach (Match match in matches)
            {
                found = true;
                for (var index = 1; index < expected.Length; index++)
                    if (!match.Groups[1].Value.Contains(expected[index])) found = false;
                if (found) break;
            }
            if (!found) return Fail(expected[0] + " の角丸または縁が違う");
        }
        return true;
    }

    private static bool CheckOpeningButtonShape()
    {
        var path = Path.Combine(Application.dataPath, "UI", "Opening", "Resources", "Opening", "Opening.uss");
        var uss = File.ReadAllText(path);
        foreach (var selector in new[] { ".opening__skip", ".opening__next" })
        {
            var match = Regex.Match(uss, Regex.Escape(selector) + @"\s*\{([^}]*)\}");
            if (!match.Success) return Fail(selector + " が無い");
            foreach (var expected in new[] { "border-bottom-width: 5px", "border-radius: var(--radius-control)" })
                if (!match.Groups[1].Value.Contains(expected)) return Fail(selector + " に " + expected + " が無い");
        }
        return true;
    }

    private static bool CheckProgressButtonShape()
    {
        var path = Path.Combine(Application.dataPath, "UI", "Progress", "Resources", "Progress", "Progress.uss");
        var uss = File.ReadAllText(path);
        var match = Regex.Match(uss, @"\.progress__btn\s*\{([^}]*)\}");
        if (!match.Success) return Fail(".progress__btn が無い");
        foreach (var expected in new[] { "border-bottom-width: 5px", "border-radius: var(--radius-control)" })
            if (!match.Groups[1].Value.Contains(expected)) return Fail(".progress__btn に " + expected + " が無い");
        return true;
    }

    private static bool CheckCompareButtonShape()
    {
        var path = Path.Combine(Application.dataPath, "UI", "Compare", "Resources", "Compare", "Compare.uss");
        var uss = File.ReadAllText(path);
        foreach (var expected in new[]
        {
            new[] { ".compare__btn", "border-bottom-width: 5px", "border-radius: var(--radius-control)" },
            new[] { ".compare__btn--secondary", "border-radius: var(--radius-control)" }
        })
        {
            var match = Regex.Match(uss, Regex.Escape(expected[0]) + @"\s*\{([^}]*)\}");
            if (!match.Success) return Fail(expected[0] + " が無い");
            for (var index = 1; index < expected.Length; index++)
                if (!match.Groups[1].Value.Contains(expected[index])) return Fail(expected[0] + " に " + expected[index] + " が無い");
        }
        return true;
    }

    private static bool Fail(string why)
    {
        _why = why;
        return false;
    }

    // 検査が付ける補足（分母など）。OK の行の末尾に付ける
    private static string _note;

    // 回す項目を絞る: -executeMethod GameRunCheck.Run -items z39,z41（括弧なしの記号をカンマで）。無いときは全件。絞った回は出力の名に -items を付け、全件の結果を上書きしない
    private static HashSet<string> _items;

    private static HashSet<string> ItemsFromArgs()
    {
        var args = Environment.GetCommandLineArgs();
        for (var i = 0; i + 1 < args.Length; i++)
            if (args[i] == "-items")
                return new HashSet<string>(args[i + 1].Split(',').Select(x => "(" + x.Trim().Trim('(', ')') + ")"));
        return null;
    }

    private static string Line(string item, string text, Func<bool> test)
    {
        if (_items != null && !_items.Contains(item)) return null;
        _why = null;
        _note = null;
        try
        {
            if (test()) return "OK " + item + " " + text + (_note == null ? string.Empty : "（" + _note + "）");
            return "NG " + item + " " + text + " 理由: " + (_why ?? "理由を書いていない条件が偽");
        }
        catch (Exception e)
        {
            return "NG " + item + " " + text + " 例外 " + e.GetType().Name + ": " + e.Message.Replace('\n', ' ');
        }
    }

    // 1 期ぶん: 決裁待ちの稟議を、3 つに 1 つ承認・3 つに 1 つ却下・残りは未決のまま（持ち越し）にする
    // (z66) ur87 の指摘 hq 15（タスク 20261114-3850078c の k6）。28px の丸の外 8px は押せ、44px の外は押せない。24px の丸も 44px 四方
    private static bool CheckCloseHitArea()
    {
        if (!(PaperClose.Create(() => { }) is PaperClose.HitButton)) return Fail("PaperClose.Create の × が HitButton でない");
        var s28 = new Vector2(28f, 28f);
        var s24 = new Vector2(24f, 24f);
        if (!PaperClose.HitContains(s28, new Vector2(-8f, -8f)) || !PaperClose.HitContains(s28, new Vector2(36f, 36f))) return Fail("28px の × の外 8px が押せない");
        if (PaperClose.HitContains(s28, new Vector2(-8.5f, 14f)) || PaperClose.HitContains(s28, new Vector2(14f, 36.5f))) return Fail("28px の × の 44px 四方の外が押せる");
        if (!PaperClose.HitContains(s24, new Vector2(-10f, 34f)) || PaperClose.HitContains(s24, new Vector2(-10.5f, 12f))) return Fail("24px の × が 44px 四方でない");
        return true;
    }

    private static bool PlayPeriod()
    {
        var rows = ProposalBridge.Build();
        var ok = true;
        string why = null;
        for (var j = 0; j < rows.Count; j++)
        {
            if (j % 3 == 2) continue;
            var decision = j % 3 == 0 ? HqProposalView.Decision.Approve : HqProposalView.Decision.Reject;
            // 承認が押せない案（同じ料金を承認済み・実行できない）は決めずに飛ばす。却下は部署の士気を下げ、押せた頃（承認しても実行されず効果なし）と筋が変わる
            if (decision == HqProposalView.Decision.Approve && ProposalBridge.ApprovalBlockedText(rows[j]) != null) continue;
            if (ProposalBridge.Decide(rows[j], decision, out var reason)) continue;
            ok = false;
            if (why == null)
                why = "期 " + GameRun.PeriodNumber + " の案件 " + rows[j].Number + "（Core の id " + rows[j].CoreId + "・" + decision + "）の決裁が拒否: " + reason;
        }

        return ok || Fail(why);
    }

    // 閉じて、次の期へ進む（最後の期は進まない）
    private static bool CloseAndAdvance()
    {
        if (!HqProposalView.TryClosePeriod())
            return Fail("期 " + GameRun.PeriodNumber + " を閉じられない（TryClosePeriod が false・期の状態 " + GameRun.Phase + "・決裁の途中 " + HqProposalView.IsDecisionCommitPending + "）");
        // 解職の議案は遊び手が取締役会で採決を受けて閉じる（BoardView.ResolveMotion と同じ窓口）。否決なら続け、可決なら終わり（3 件に 1 件承認でも期 5 に資金の議案が出るシードがある）
        if (GameRun.PendingWorld is { FiscalPlan: { MotionPending: true } } motionWorld)
        {
            var reason = motionWorld.FiscalPlan.MotionReason;
            var vote = GameRun.ResolveDismissal();
            if (vote.Outcome != Carrier.Core.Governance.DecisionOutcome.Ok) return Fail("期 " + GameRun.PeriodNumber + " の解職の議案を採決できない（" + vote.Outcome + "）");
            UnityEngine.Debug.Log("[gamerun-check] 期 " + GameRun.PeriodNumber + " に解職の議案（理由 " + reason + "）・" + (vote.Passed ? "可決" : "否決"));
            if (vote.Passed) return Fail("期 " + GameRun.PeriodNumber + " の解職の議案（理由 " + reason + "）が可決して終わった");
        }
        if (!GameRun.CanAdvance) return Fail("期 " + GameRun.PeriodNumber + " を閉じた後に次の期へ進めない（CanAdvance が false・期の状態 " + GameRun.Phase + "）");
        GameRun.Advance();
        return true;
    }

    // 画面の字（Label は改行を除く・Button も含む）
    // 表示中の字だけ（inline の display が none の要素とその下の字は数えない）。USS の display は解決されないので、判定は inline の値
    private static List<string> ShownTexts(VisualElement root)
    {
        var texts = new List<string>();
        CollectShown(root, texts);
        return texts;
    }

    private static void CollectShown(VisualElement element, List<string> texts)
    {
        if (element.style.display.value == DisplayStyle.None) return;
        if (element is Label label) texts.Add((label.text ?? string.Empty).Replace("\n", string.Empty));
        if (element is Button button) texts.Add(button.text ?? string.Empty);
        foreach (var child in element.Children()) CollectShown(child, texts);
    }

    private static List<string> ShownButtons(VisualElement root, string className)
    {
        return root.Query<Button>(className: className).ToList().Where(button => button.style.display.value != DisplayStyle.None).Select(button => button.text ?? string.Empty).ToList();
    }

    private static List<string> ViewTexts(VisualElement root)
    {
        var texts = root.Query<Label>().ToList().Select(label => (label.text ?? string.Empty).Replace("\n", string.Empty)).ToList();
        texts.AddRange(root.Query<Button>().ToList().Select(button => button.text ?? string.Empty));
        return texts;
    }

    private static string OutputDir()
    {
        var root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
        return Path.GetFullPath(Path.Combine(root, DefaultDir));
    }
}
