using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Carrier.Core.Governance;

// 序章の台本（タスク 20261110-efa93272・設計 scratch/dec097/prologue/design-v3.md の §1・§4・§6）。
// 稟議の中身と、判断を受けて通すか断るかを決める。机（HqProposalView）へは HqProposalView.Script の口から渡し、Core（GameRun.World・ProposalBridge）には書かない。
// 場面 5・6（会議）の地図の議題と会議の選びは、この台本の中だけに持つ（本編の PendingMapTopic・GameRun.SetConfirmedPolicies へは書かない）。
// 申請額と年表の数は話の数で、現金の欄は持たない（見本の数字を本物の数字のように出さない）。申請額は画面に出す億ドルの値で書く（Make が机の基準に直す）。
public sealed class PrologueScript
{
    // 場面 1〜6（添字 0〜5）。場面 7・8（新聞・取締役会）は塊 4・5 で足す
    public const int SceneCount = 6;
    // 場面 5「会議を開く」（添字 4）: 机の「経営会議を開く」で確認の窓を開く
    public const int MeetingOpenScene = 4;
    // 場面 6「経営会議」（添字 5）: 紙は PrologueView が経営会議の紙に替える
    public const int MeetingScene = 5;

    public static readonly string[] HqChoices = { L.T("グラハモ"), L.T("クレイガ"), L.T("カルロサ") };
    private static readonly string[] BranchPool = { L.T("グラハモ"), L.T("クレイガ"), L.T("カルロサ"), L.T("イブラヒマ") };
    private static readonly string[] Proposers = { L.T("朝倉"), L.T("榎本"), L.T("水野") };

    public static readonly string[] YearLabels =
    {
        L.T("1年度：会社を作る"), L.T("2年度：最初の支社"), L.T("4年度：人を雇う仕組み"), L.T("6年度：上場を目指す"),
    };
    // 場面 5・6 の上の札（design-v3 §4 H・同じ練習の札）。6 年度の本物の決算ではない
    public const string PracticeLabel = "序章・会議と報告の練習";
    // 場面 7（新聞）と場面 8（取締役会）の添字
    public const int NewspaperScene = 6;
    public const int BoardScene = 7;
    // 新聞と取締役会の固定の教材（design-v3 §1・§4）。両方がこの値だけを読み、別の数字を持たない
    public const float CashBefore = 10.0f;
    public const float CashAfter = 9.0f;
    public const float SubscribersBefore = 100f;
    public const float SubscribersAfter = 102f;
    public const string PracticeCompareNote = "練習用の数字です。本編には引き継ぎません。";
    // 場面 7 の見出しと記事（design-v3 §4 の H・P の文だけ）
    public const string ResultTitle = "練習の結果";
    public const string ResultRefusal = "結果の記事を開いてください";
    public const string JudgmentsTitle = "練習の判断";
    public const string VoiceNote = "この州の声を会議で取り上げた。";
    public const string ResultLead = "上場の準備を始めました。";
    public const string ResultBody = "社外取締役を迎え、報告の手順を確認します。";

    public static string TopLabel(int scene) => scene < YearLabels.Length ? YearLabels[scene] : PracticeLabel;

    // 案内の一言（design-v3 §4 の G）。場面の今の一手だけを言う
    private const string Step1Line = "本社を置く都市を決めます。";
    private const string Step2Line = "1つ承認し、残りを却下します。";
    private const string Step2NextLine = "残りも却下します。";
    // 場面 2: 先に却下したあと（承認の方を待つ）。text_width で 200・12 regular の OK を確認済み
    private const string Step2ApproveLine = "もう1つを承認します。";
    // 本編の稟議に関連書類は無いので、序章も稟議書の本文（費用の内訳）を読ませる（序章は本編と食い違わない・タスク 20261118-2484f529）
    private const string Step3Line = "費用の欄を読んで差し戻します。";
    private const string HrReturnedLine = "直った案が戻りました。";
    // 直した案は 2 頁（本編の稟議書も行が多いと頁に分かれ、紙の下の「次の頁」で送る）。2 頁目の費用の内訳を読むまで承認を断る（判断票 20261118-7688a166 の「合議と 2 頁目」）
    private const string HrPageLine = "「次の頁」を押します。";
    private const string HrPageRefusal = "2頁目を読んでください";
    private const string Step4Line = "上場の準備を始めます。";
    private const string CirculationLine = "回覧を開いて閲の印を押します。";
    // 場面 4 の上場の準備の承認の後、議長の久世だけが話す（判断票 20261118-7688a166 の年度計画と議長の警告・字はユーザーの文のまま・吹き出しは 1 行 12 字・3 行まで）
    public static readonly string[] ChairListingLines =
    {
        L.T("上場を目指すと聞いた。\n君の経営手腕に\n期待しているよ。"),
        L.T("だが、年度計画の\n未達が見込まれれば、"),
        L.T("取締役たちの\n評価は下がる。"),
        L.T("実際に未達となれば、\n君の解任議案が提出される\nこともあるだろう。"),
        L.T("議案が可決されれば、\n社長解任だ。"),
        L.T("……期待を\n裏切らないでくれたまえ。"),
    };
    private const string MapLine = "地図で州を議題に加えます。";
    private const string MeetingNextLine = "次は、会議で方針を決めます。";
    private const string NextHint = "「次へ」を押します。";
    private const string PickHint = "ほかの案は却下で見送れます。";

    // 経営会議の案内の一言（G・場面 6 の今の一手）。MeetingController が画面の議題に合わせて出す
    public const string PolicyGuideLine = "強めたい方針の重みを選びます。";
    public const string PolicyKeepLine = "重みは残しても構いません。";
    public const string PlanGuideLine = "手当ての案を選びます。";
    public const string TopicGuideLine = "取り上げた州の声を確認します。";
    public const string SummaryGuideLine = "確定前なら決め直せます。";
    // 場面 5 で、州を議題に加えないまま会議を開いたときの理由（E）
    public const string TopicMissingLine = "州を議題に加えてください";
    // 場面 6 の地図の議題の札（議題の 3 番目・方針 1・年度計画 2）
    public const string TopicAgendaTag = "会議の議題3";
    // 場面 7・8 の案内の一言（G・design-v3 §4）と、添付の資料を開くまでの記録の断り（E）
    public const string NewspaperGuideLine = "「取締役会へ進む」を押します。";
    public const string BoardMaterialGuideLine = "添付の資料を開きます。";
    public const string BoardRecordGuideLine = "職務報告を記録します。";
    public const string MaterialNextRefusal = "添付の資料を開いてください";
    // 取締役会の主ボタン「開始の確認へ」の行き先の名（NextLabel の「へ」の前）
    public const string BoardNextLabel = "本編の開始";
    // 開始の確認（序章を完走して来たとき）の一言（G・design-v3 §4）
    public const string StartGuideLine = "準備ができたら始めます。";
    // 取締役会の報告の紙（Astra 決定 2・副PL の答え）。見出しと 3 項目。判断の根拠は稟議の紙の文のうち数字を含まない行だけ（言い換えない）
    public const string ReportHeading = "序章の報告｜練習の記録";
    public const string ReportFollowUp = "本編の新聞と取締役会で、決めたことの結果を確かめる。";
    // 方針の名前（序章の入力が渡す）。重みを置いた方針だけを決めたことに出す
    public Func<int, string> PolicyName;
    // 判断の根拠に出す行（承認した案の稟議の紙の文のうち、数字を含まない行）
    private readonly List<string> _ground = new List<string>();
    // 報告の紙に入る行数の上限（BoardView の報告の段の上端 90px から紙の下端まで。6 行目は紙の外に出る）。1 行は字の幅の余裕（約 1.15 倍）を込めて 43 字と見積もる。判断の根拠は入る分だけ出す
    private const int ReportMaxLines = 5;
    private const int ReportLineChars = 43;

    private static int ReportLines(string text) => Math.Max(1, (text.Length + ReportLineChars - 1) / ReportLineChars);

    // 3 項目。決めたことと今後の確認事項は全部出し、判断の根拠は短い行から先頭へ入るだけ出す（入らない分は出さない）
    public (string Label, string Text)[] ReportRows()
    {
        var decided = DecidedText();
        var followUp = ReportFollowUp;
        var room = ReportMaxLines - ReportLines(L.F("決めたこと　{0}", decided)) - ReportLines(L.F("今後の確認事項　{0}", followUp));
        var ground = new List<string>();
        foreach (var line in _ground.OrderBy(text => text.Length))
        {
            var next = ground.Concat(new[] { line });
            if (ReportLines(L.F("判断の根拠　{0}", string.Join("／", next))) > room) break;
            ground.Add(line);
        }
        return new[]
        {
            (L.T("決めたこと"), decided),
            (L.T("判断の根拠"), string.Join("／", ground)),
            (L.T("今後の確認事項"), followUp),
        };
    }

    // 決めたこと: 序章の記録にある実際の選び（本社・支社・人事総務部・上場の準備・重みを置いた方針の名前）
    private string DecidedText()
    {
        var parts = new List<string>
        {
            L.F("本社：{0}市", _hq),
            L.F("支社：{0}市", (BranchCity ?? GameRun.DefaultBranchCity)),
            L.T("人事総務部を新設する（直した案）"),
            L.T("上場の準備を始める"),
        };
        if (_frozenCounts != null && PolicyName != null)
        {
            var chosen = new List<string>();
            for (var i = 0; i < _frozenCounts.Length; i++)
                if (_frozenCounts[i] > 0) chosen.Add(PolicyName(i));
            if (chosen.Count > 0) parts.Add(L.F("会議の方針：{0}", string.Join("、", chosen)));
        }
        return string.Join("／", parts);
    }

    // 承認した案の稟議の紙の文（見込みと本文）のうち、数字を含まない行だけを判断の根拠に残す。あわせて、場面の記事（新聞の札）を残す
    private void KeepGround(HqProposalView.Proposal proposal)
    {
        if (!proposal.Forecast.Any(char.IsDigit)) _ground.Add(proposal.Forecast);
        foreach (var line in proposal.ContentLines)
            if (!line.Any(char.IsDigit)) _ground.Add(line);
        if (_scene < _articles.Length)
            _articles[_scene] = new Clipping { Headline = proposal.ListTitle, Lines = new[] { proposal.Forecast }.Concat(proposal.ContentLines).ToArray() };
    }

    // 新聞の札の記事。場面 0〜3 の承認した案の題と稟議の文（台本の文そのまま）
    private sealed class Clipping
    {
        public string Headline;
        public string[] Lines;
    }

    // 新聞の札の数（場面 0〜3 の決定）。最後の札は直前の決定（上場の準備）
    public const int ArticleCount = 4;
    private readonly Clipping[] _articles = new Clipping[ArticleCount];

    // 札 index の記事（見出しと本文）。最後の札（上場の準備＝直前の決定）の本文は、練習の結果の既存の本文（ResultLead・ResultBody）
    public (string Headline, string[] Lines) ArticleOf(int index)
    {
        var clip = index >= 0 && index < _articles.Length ? _articles[index] : null;
        var headline = clip?.Headline ?? ResultTitle;
        if (index == _articles.Length - 1) return (headline, new[] { ResultLead, ResultBody });
        return clip == null ? (headline, new[] { ResultLead, ResultBody }) : (headline, clip.Lines);
    }

    // 経営会議の画面の段から案内の一言を引く（段が無いときは null で、案内を出さない）
    public static string GuideText(MeetingController.GuideStep step) => step switch
    {
        MeetingController.GuideStep.Policy => PolicyGuideLine,
        MeetingController.GuideStep.PolicyKeep => PolicyKeepLine,
        MeetingController.GuideStep.Plan => PlanGuideLine,
        MeetingController.GuideStep.Topic => TopicGuideLine,
        MeetingController.GuideStep.Summary => SummaryGuideLine,
        _ => null,
    };

    // 机は金額を旧い億で持ち、出すときに Money.Show で億ドルへ直す。台本の値は画面の値で書くので、渡す直前に机の基準へ戻す（review5-desk #18・0.5億ドルと出ていた）
    private static string DeskCost(string oku) =>
        (decimal.Parse(oku, CultureInfo.InvariantCulture) * Money.CuPerOku / Money.LegacyCuPerOku).ToString(CultureInfo.InvariantCulture);

    private readonly HqProposalView.ScriptDesk _desk = new HqProposalView.ScriptDesk();
    private int _scene;
    private HqProposalView.Proposal _approved;
    // 場面 2: もう一案の却下が済んだか。承認と却下の両方が済んで初めて次へ進める
    private bool _rejected;
    // 場面 4: 承認の後に届く回覧（専決された稟議を知らせる紙）
    private readonly HqProposalView.ScriptCirculation _circulation = new HqProposalView.ScriptCirculation
    {
        Title = L.T("採用の窓口を開く｜人事総務部"),
        Lines = new[]
        {
            L.T("人事総務部長が専決で決めた稟議です。"),
            L.T("社長の判は要りませんが、回覧で中身を知らせます。"),
            L.T("読んだら閲の印を押します。"),
        },
    };
    // 場面 3: 差し戻しを済ませたか・直した案の 2 頁目を開いたか
    private bool _returned;
    private bool _secondPageRead;
    private bool _done;
    private string _hint;
    private string _hq = GameRun.DefaultHqCity;
    // 場面 5: 地図で加えた州の議題（MapView.MeetingTopic の形）。null は議題が無い
    private string _mapTopic;
    // 場面 6: 確定した練習の選び（重み・範囲・案）。序章の中だけで凍結する
    private int[] _frozenCounts;
    private string[] _frozenScopes;
    private int _frozenPlan = -1;

    // 机の秘書の箱の一言が出るたびに知らせる（PrologueView が下の帯の社長の欄へ同じ文を出す）
    public Action<string> Spoke;
    public HqProposalView.ScriptDesk Desk => _desk;
    public int Scene => _scene;
    public bool Done => _done;
    public string HqCity => _hq;
    public string MapTopic => _mapTopic;
    public int[] FrozenCounts => _frozenCounts;
    public string[] FrozenScopes => _frozenScopes;
    public int FrozenPlan => _frozenPlan;

    // 序章の 4 場面を通したときに選んだ支社。承認が無い間は null
    public string BranchCity { get; private set; }

    public PrologueScript()
    {
        _desk.Decide = Decide;
        _desk.Speech = Speech;
        _desk.IsDone = () => (_done && (_scene != 3 || _circulation.Read)) || _scene == MeetingOpenScene;
        _desk.Speaker = Speaker;
        _desk.ReturnCards = ReturnCards;
        _desk.PageShown = OnPageShown;
        _desk.ChairLinesAfter = (proposal, decision) => _scene == 3 && decision == HqProposalView.Decision.Approve ? ChairListingLines : null;
        // 場面 4 の承認の後に回覧が 1 枚届き、確認印を押すまで次へ進まない（年表と場面の数は変えない・判断票 20261118-7688a166 の回覧）
        _desk.Circulation = () => _scene == 3 && _done ? _circulation : null;
    }

    // 差し戻しの理由の札（本編と同じ形で 1 枚選ぶ）。場面 3 の初版は費用の欄が未記入なので費用の札だけが押せ、ほかは押せない理由を添える（本編の押せない札と同じ見せ方）
    private static readonly string[] ReturnEffects = { L.T("費用の内訳を書き足して出し直す"), L.T("実施内容を書き足して出し直す"), L.T("効果の確かめ方を書き足して出し直す") };
    private static readonly string[] ReturnWhyNot = { string.Empty, L.T("実施内容は書いてある"), L.T("この案は効果を確かめる段ではない") };
    private static readonly ReturnCardKind[] ReturnKinds = { ReturnCardKind.Cost, ReturnCardKind.Target, ReturnCardKind.Evidence };

    private List<ProposalBridge.ReturnCardChoice> ReturnCards(HqProposalView.Proposal proposal)
    {
        var options = HqProposalView.DecisionOptions();
        var list = new List<ProposalBridge.ReturnCardChoice>();
        for (var i = 0; i < options.Length; i++)
        {
            var available = _scene != 2 || _returned || i == 0;
            list.Add(new ProposalBridge.ReturnCardChoice { Kind = ReturnKinds[i], Label = options[i].label, Effect = ReturnEffects[i], Available = available, Why = available ? string.Empty : ReturnWhyNot[i] });
        }
        return list;
    }

    // 地図の議題を入れる・外す（場面 5 の地図だけが書く）
    public void SetMapTopic(string topic) => _mapTopic = topic;

    // 場面 7: 結果の記事を開いた（記事を開くまで「取締役会へ進む」は進めない）
    private bool _resultOpened;
    public bool ResultOpened => _resultOpened;
    public void MarkResultOpened() => _resultOpened = true;

    // 場面 6 の確定: 練習の選びを凍結する。本編の方針の札・記録へは書かない
    public void FreezeMeeting(int[] counts, string[] scopes, int plan)
    {
        _frozenCounts = (int[])counts.Clone();
        _frozenScopes = (string[])scopes.Clone();
        _frozenPlan = plan;
        _done = true;
    }

    // 話し手は場面 1〜6 とも取締役の朝倉（固定の人だけ・名前の欄も固定）。場面 4 から秘書を出さない（design-v3 §2）
    private HqProposalView.SpeakerInfo Speaker() =>
        new HqProposalView.SpeakerInfo { Role = L.T("取締役からの案内"), Name = PersonRoster.FixedNameOf("asakura"), PortraitClass = "prologue__speaker--asakura", OpenLabel = L.T("取締役の案内を開く") };

    // 場面を机に出す。稟議の一覧・状態を作り直す（前の場面の稟議は残さない）
    public void LoadScene(int scene)
    {
        _scene = scene;
        _done = false;
        _approved = null;
        _rejected = false;
        _returned = false;
        _secondPageRead = false;
        _circulation.Read = false;
        _hint = null;
        _desk.Proposals.Clear();
        _desk.NextLabel = scene == MeetingOpenScene ? L.T("経営会議を開く") : L.T("次へ");
        switch (scene)
        {
            case 0:
                for (var i = 0; i < HqChoices.Length; i++)
                    _desk.Proposals.Add(Make(i + 1, L.F("{0}市に本社を置く", HqChoices[i]), L.F("本社を置く｜{0}市", HqChoices[i]), L.T("創業準備"), Proposers[i], i == 0 ? "1.0" : i == 1 ? "0.8" : "0.6",
                        L.T("本社ができる"), false, L.F("本社：{0}市に事務所を借りる", HqChoices[i]), L.T("ここを会社の最初の拠点にする")));
                break;
            case 1:
                var branches = BranchPool.Where(city => city != _hq).Take(2).ToArray();
                for (var i = 0; i < branches.Length; i++)
                    _desk.Proposals.Add(Make(i + 1, L.F("{0}市に支社を置く", branches[i]), L.F("支社を置く｜{0}市", branches[i]), L.T("創業準備"), Proposers[i], i == 0 ? "0.8" : "0.6",
                        L.T("拠点が1つ増える"), false, L.F("支社：{0}市に事務所を借りる", branches[i]), L.T("予算は1か所分")));
                break;
            case 2:
                var hr = Make(1, L.T("人事総務部を作る"), L.T("部署を作る｜人事総務部"), L.T("人事総務"), Proposers[1], "0.4",
                    L.T("採用の窓口ができる"), true, L.T("部署：人事総務部を新設する"), L.T("費用の内訳：未記入"));
                // 合議の印は本編の稟議書と同じ形（ProposalBridge.ConsultationLinesOf の「部署 名前 役：賛否」）。序章の取締役は固定の 3 人
                hr.StatusLines = HrStatus(1, 0);
                hr.ConsultationLines = new[]
                {
                    L.F("{0} 取締役：賛成", PersonRoster.FixedNameOf("asakura")),
                    L.F("{0} 取締役：留保", PersonRoster.FixedNameOf("mizuno")),
                };
                _desk.Proposals.Add(hr);
                break;
            case 3:
                _desk.Proposals.Add(Make(1, L.T("上場の準備を始める"), L.T("準備を始める｜上場"), L.T("経営企画"), Proposers[0], "1.6",
                    L.T("上場の審査に進める体制になる"), true, L.T("上場：4年で審査に申請できる体制を整える"), L.T("社外取締役2人（議長 久世 修ほか）を迎える")));
                break;
            default:
                // 場面 5・6 は机に稟議を置かない（場面 5 は地図と会議を開く口・場面 6 は経営会議の紙）
                break;
        }
    }

    private HqProposalView.Proposal Make(int number, string title, string listTitle, string department, string proposer, string cost,
        string forecast, bool canReturn, params string[] content)
    {
        var numberText = number.ToString("000");
        var proposal = new HqProposalView.Proposal(numberText, 1, title, department, proposer, string.Empty, DeskCost(cost), string.Empty, 0, forecast)
        {
            ListTitle = listTitle,
            ContentLines = content,
            DocumentLabel = L.F("序章 {0}–{1}", (_scene + 1), numberText),
        };
        proposal.SetCanReturn(canReturn);
        return proposal;
    }

    // 通すなら null・断るなら断りの文（押印の理由の箱・1 行に収まる長さ）。通ったときは場面の状態を進める
    private string Decide(HqProposalView.Proposal proposal, HqProposalView.Decision decision, string note)
    {
        switch (_scene)
        {
            case 0:
            case 1: return DecidePick(proposal, decision);
            case 2: return DecideHr(proposal, decision);
            default: return DecideListing(proposal, decision);
        }
    }

    private string Refuse(string text, string hint)
    {
        _hint = hint;
        return text;
    }

    private string DecidePick(HqProposalView.Proposal proposal, HqProposalView.Decision decision)
    {
        var first = _scene == 0;
        switch (decision)
        {
            case HqProposalView.Decision.Approve:
                if (_approved != null) return first ? Refuse(L.T("本社は1か所です"), PickHint) : Refuse(L.T("予算は1か所分です"), Step2NextLine);
                _approved = proposal;
                KeepGround(proposal);
                _hint = null;
                if (first)
                {
                    _hq = HqChoices[_desk.Proposals.IndexOf(proposal)];
                    _done = true;
                }
                else
                {
                    BranchCity = BranchPool.Where(city => city != _hq).Take(2).ToArray()[_desk.Proposals.IndexOf(proposal)];
                    // 支社は 1 承認と 1 却下の両方を記録して済む（順序は自由・design-v3 §1 の場面 2）
                    _done = _rejected;
                }
                return null;
            case HqProposalView.Decision.Reject:
                if (_approved == null && !_desk.Proposals.Any(other => other != proposal && !other.Completed))
                    return Refuse(first ? L.T("本社が無いと始まりません") : L.T("支社が無いと増やせません"), first ? Step1Line : Step2Line);
                _hint = null;
                if (!first)
                {
                    _rejected = true;
                    _done = _approved != null;
                }
                return null;
            default:
                return Refuse(L.T("この案は差し戻せません"), null);
        }
    }

    private string DecideHr(HqProposalView.Proposal proposal, HqProposalView.Decision decision)
    {
        switch (decision)
        {
            case HqProposalView.Decision.Return:
                if (_returned) return Refuse(L.T("直った案です"), null);
                _returned = true;
                _hint = null;
                proposal.Version = 2;
                proposal.ReturnCount = 1;
                proposal.StatusLines = HrStatus(2, 1);
                // 要点・合議・申請内容で 16 行になり、紙が 2 頁に分かれる（1 頁 10 行・HqProposalView.DeskBodyHeight）。費用の内訳は 2 頁目に入る
                proposal.KeyPoints = new[] { L.T("効果：採用の窓口ができる"), L.T("負担：今四半期の支出 4,000万ドル") };
                proposal.ContentLines = new[]
                {
                    L.T("部署：人事総務部を新設する"),
                    L.T("費用の内訳（直した案）"),
                    L.T("・人件費 2,000万ドル（3人）"),
                    L.T("・事務所 1,000万ドル"),
                    L.T("・採用の広告 1,000万ドル"),
                };
                return null;
            case HqProposalView.Decision.Approve:
                if (!_returned) return Refuse(L.T("費用が未記入です"), HrHint());
                if (!_secondPageRead) return Refuse(HrPageRefusal, HrPageLine);
                KeepGround(proposal);
                _done = true;
                _hint = null;
                return null;
            default:
                return Refuse(L.T("人事の部署は必要です"), _returned ? null : HrHint());
        }
    }

    // 初版の断りの後の案内（費用の欄を読んで差し戻す）
    private string HrHint() => Step3Line;

    // 書類の状態の行（本編の ProposalBridge.StatusLinesOf と同じ形・起案期は序章の年表の 4 年度）
    private static string[] HrStatus(int version, int returns) => new[]
    {
        L.F("第{0}版・今四半期の差し戻し {1}/3回", version, returns),
        L.F("起案 人事総務　{0}", Proposers[1]),
        L.T("起案時期 4年度"),
    };

    // 頁送りの知らせ（ScriptDesk.PageShown）。場面 3 の直した案で 2 頁目を開いたら承認できる
    private void OnPageShown(HqProposalView.Proposal proposal, int page)
    {
        if (_scene != 2 || !_returned || page < 1) return;
        _secondPageRead = true;
        if (_hint == HrPageLine) _hint = null;
    }

    private string DecideListing(HqProposalView.Proposal proposal, HqProposalView.Decision decision)
    {
        if (decision == HqProposalView.Decision.Approve)
        {
            KeepGround(proposal);
            _done = true;
            _hint = null;
            return null;
        }
        return Refuse(L.T("上場の準備は外せません"), Step4Line);
    }

    // 場面の今の一手（案内の一言）。押す前・結果の紙・断りの後のどれでも、この場面の文だけを出す
    private string StepLine()
    {
        switch (_scene)
        {
            case 0: return Step1Line;
            case 1: return _approved != null ? Step2NextLine : _rejected ? Step2ApproveLine : Step2Line;
            case 2: return !_returned ? Step3Line : _secondPageRead ? HrReturnedLine : HrPageLine;
            default: return Step4Line;
        }
    }

    // 秘書の箱の一言。断りの文が出ている間はその文。場面 5 は地図の議題と会議の次の一手、場面 1〜4 は済んだら次へ、それ以外は今の一手（本編の箱の文は出さない）
    private string Speech(HqProposalView.Proposal selected, HqProposalView.Decision decision, bool isResult)
    {
        var text = _scene == MeetingOpenScene
            ? _hint ?? (_mapTopic == null ? MapLine : MeetingNextLine)
            : _hint ?? (_done ? (_scene == 3 && !_circulation.Read ? CirculationLine : NextHint) : StepLine());
        Spoke?.Invoke(text);
        return text;
    }

    // 会社の札（年表）の行。どの数も話の数で、本編の画面の数とは別（社内・人事情報の人数は Core の部署の人数（CompanyOrg）で、序章の値とは別・review5-desk #5）。途中の年の加入者・現金は計算していないので出さない
    // 場面 5 の札は場面 4 の承認の後の年表（取締役は 3 → 5 人）
    public IEnumerable<(string, string)> CompanyRows(int scene, bool end)
    {
        // 行はどの年も 取締役 → 社員 → 拠点 → 部署 の順に揃え、年をまたいで同じ行を追えるようにする（ur54p A-11・A-12: 4 年度で社員の行が消え、拠点と部署が飛んで見えた）。
        // 社員は雇う仕組みを決める 4 年度（場面 2）まで 0 人。その後の人数は話で数えていないので出さない
        if (end || scene == MeetingOpenScene) return new[] { (L.T("取締役"), L.T("3 → 5人")), (L.T("拠点"), "5") };
        switch (scene)
        {
            case 0: return new[] { (L.T("取締役"), L.T("3人")), (L.T("社員"), L.T("0人")), (L.T("拠点"), L.T("なし")) };
            case 1: return new[] { (L.T("取締役"), L.T("3人")), (L.T("社員"), L.T("0人")), (L.T("拠点"), L.T("本社 1")), (L.T("本社"), L.F("{0}市", _hq)) };
            case 2: return new[] { (L.T("取締役"), L.T("3人")), (L.T("社員"), L.T("0人")), (L.T("拠点"), "2"), (L.T("部署"), "3") };
            default: return new[] { (L.T("取締役"), L.T("3人")), (L.T("拠点"), "5") };
        }
    }
}
