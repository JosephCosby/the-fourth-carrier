using System;
using System.Collections.Generic;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using UnityEngine.UIElements;

// 秘書を呼ぶ（本社の机の右上のボタン）。画面の下半分の会話で、社長が稟議を頼む。頼んだ稟議は部署の手が空いていれば今期に起案して机へ届き（社長指示の札）、
// 空いていなければ秘書がお詫びして次の期の頭に先に書かせる。決めるのは Core（GovernanceFlow.RequestProposal）で、ここは問いの順と字だけを持つ。
// 根拠: 画面の案 https://claude.ai/artifact/MRfvNDFCmKYYYwRGY3n27b の版 11（20261120-ab4411fc）・docs/showcase/rationale.md「秘書を呼ぶ」
public sealed partial class SecretaryTalk
{
    public const string SecretaryKey = "miura";
    // 文字送り（1 文字 12ms・押すと最後まで。schedule.Every は 1 フレームに 1 回しか呼ばれないので 12ms は下限で、実際はフレームの間隔ごとに経過時間の分だけ進む）。端末の「動きを減らす」でも省かない（ab4411fc k3）
    private const long CharMilliseconds = 12;

    private readonly VisualElement _host;
    private readonly Action<int> _drafted;
    private readonly Action _closed;
    private readonly Func<(HqProposalView.Proposal Proposal, bool Open)> _target;
    private VisualElement _layer;
    private Label _say;
    private ScrollView _choices;
    private VisualElement _backs;
    private Label _hint;
    private bool _atRoot;
    // 公表の返事から会見までの間は、下がる・幕の外の押しで閉じない（閉じて開き直した来客の場面が会見と重なる・review5 の返し）
    private bool _hold;
    private IVisualElementScheduledItem _typing;
    private string _fullText = string.Empty;
    private Action _afterTyping;

    // 頼みの中身（画面の選びの途中）
    private PresidentRequestKind _kind;
    private int _region = -1;
    private int _hireDepartment;
    private int _scale = 100;

    private sealed class Choice
    {
        public readonly string Label;
        public readonly Action Go;
        public readonly bool Back;
        public Choice(string label, Action go, bool back = false) { Label = label; Go = go; Back = back; }
    }

    // target: 秘書が見る稟議（開いている紙、無ければ机の表紙）と、紙を開いているか
    public SecretaryTalk(VisualElement host, Action<int> drafted, Action closed, Func<(HqProposalView.Proposal Proposal, bool Open)> target)
    {
        _host = host;
        _drafted = drafted;
        _closed = closed;
        _target = target;
    }

    public bool IsOpen => _layer != null;

    // 鈴（Fluent の alert）と「秘書を呼ぶ」の字を並べる（画面の案の「秘書を呼ぶ」の鈴。絵文字は使わない・AGENTS.md）
    public static Button CallButton(Action open)
    {
        var button = Parts.MakeButton(string.Empty, open);
        Parts.AttachStyle(button);
        button.AddToClassList("hq__secretary-call");
        button.name = "secretaryCall";
        var bell = new VisualElement { pickingMode = PickingMode.Ignore };
        bell.AddToClassList("hq__secretary-bell");
        button.Add(bell);
        button.Add(new Label(L.T("秘書を呼ぶ")) { pickingMode = PickingMode.Ignore });
        return button;
    }

    // 押すと「秘書室の〜が参りました」の知らせを出し、少し後に幕を引いて立ち姿が左から入り、下から会話の箱が上がる（画面の案 版 11 の call と .on）
    public void Open()
    {
        if (_layer != null) return;
        _layer = new VisualElement { name = "secretaryTalk" };
        Parts.AttachStyle(_layer);
        _layer.AddToClassList("parts-talk-veil");
        _layer.RegisterCallback<PointerDownEvent>(e => { if (e.target == _layer && !_hold) Close(); });
        var figure = new VisualElement { name = "secretaryFigure", pickingMode = PickingMode.Ignore };
        figure.AddToClassList("parts-talk__figure");
        figure.AddToClassList("parts-talk__figure--enter");
        FaceArt.Paint(figure, SecretaryKey, FaceArt.Use.Standing);
        var panel = new VisualElement();
        panel.AddToClassList("parts-talk");
        panel.AddToClassList("parts-talk--enter");
        panel.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
        var who = new VisualElement();
        who.AddToClassList("parts-talk__who");
        who.Add(Text(PersonRoster.NameOf(SecretaryKey), "parts-talk__name"));
        who.Add(Text(L.T("秘書室"), "parts-talk__role"));
        panel.Add(who);
        var body = new VisualElement();
        body.AddToClassList("parts-talk__body");
        var bubble = Parts.MakeBubble(null, string.Empty);
        bubble.RegisterCallback<PointerDownEvent>(_ => FinishTyping());
        _say = bubble.Q<Label>(className: "parts__text");
        _say.AddToClassList("parts-talk__say");
        _say.name = "secretarySay";
        body.Add(bubble);
        _choices = new ScrollView(ScrollViewMode.Vertical);
        _choices.AddToClassList("parts-talk__choices");
        _choices.AddToClassList("parts-scroll");
        body.Add(_choices);
        var bar = new VisualElement();
        bar.AddToClassList("parts-talk__bar");
        _backs = new VisualElement();
        _backs.AddToClassList("parts-talk__backs");
        bar.Add(_backs);
        _hint = Text(string.Empty, "parts-talk__hint");
        _hint.name = "secretaryHint";
        bar.Add(_hint);
        var bye = Parts.MakeButton(L.T("下がっていいよ"), () => { if (!_hold) Close(); }, Parts.Kind.Other);
        bye.name = "secretaryBye";
        bar.Add(bye);
        body.Add(bar);
        panel.Add(body);
        _layer.Add(figure);
        _layer.Add(panel);
        _host.Add(_layer);
        // 知らせは出さず、押したらすぐ入る（20261121-eaea139a k3）。入る前の位置で 1 度描いてから外さないと動きが付かない
        var layer = _layer;
        void Enter(GeometryChangedEvent e)
        {
            panel.UnregisterCallback<GeometryChangedEvent>(Enter);
            if (_layer != layer) return;
            figure.RemoveFromClassList("parts-talk__figure--enter");
            panel.RemoveFromClassList("parts-talk--enter");
            Root();
        }
        panel.RegisterCallback<GeometryChangedEvent>(Enter);
    }

    public void Close()
    {
        _typing?.Pause();
        _layer?.RemoveFromHierarchy();
        _layer = null;
        _closed?.Invoke();
    }

    // ── 会話の木 ──

    private void Root()
    {
        _curTop = null;
        _curGroup = null;
        ResetRequest();
        _atRoot = true;
        // 見る稟議が無い（未決 0 件）ときは「この稟議をどう見るか」を並べない（check.md の末尾の案）
        var choices = new List<Choice> { new Choice(L.T("稟議を作って"), Make), new Choice(L.T("操作を教えて"), () => Topic("howto")) };
        if (HasTarget) choices.Add(new Choice(L.T("この稟議の見方を教えて"), () => Topic("judge")));
        AddNumbersChoice(choices);
        choices.Add(new Choice(L.T("数字の読み方を教えて"), () => Topic("read")));
        // 圧力の期（数字の相談が出る期）は、挨拶で知らせる（検収 shots-numbers の A-01・A-02: 入口が他の問いに埋もれる）
        Say(NumbersGreeting() ?? L.T("お呼びでしょうか、社長。"), choices.ToArray());
    }

    private void Make()
    {
        _curTop = null;
        _curGroup = null;
        ResetRequest();
        Say(L.T("どの稟議を書かせましょうか。今四半期のうちに未決箱へ届けさせます。"),
            new Choice(L.T("設備の増強"), () => { _kind = PresidentRequestKind.Congestion; Markets(L.T("どちらの市場でしょうか。"), NetKind); }),
            new Choice(L.T("顧客の獲得"), () => { _kind = PresidentRequestKind.Acquisition; Markets(L.T("どちらの市場のお客様を取りに行きますか。"), CustomerHow); }),
            new Choice(L.T("借入"), () => { _kind = PresidentRequestKind.Funding; Confirm(); }),
            new Choice(L.T("採用"), Hire),
            new Choice(L.T("部署が手いっぱいのとき"), Busy),
            new Choice(L.T("最初に戻る"), Root, true));
    }

    private void Busy()
    {
        Say(L.T("部署ごとに、1四半期に書ける稟議の数は決まっています。使い切った部署は、翌四半期の頭に先に書かせます。"),
            new Choice(L.T("稟議を頼む"), Make, true),
            new Choice(L.T("最初に戻る"), Root, true));
    }

    private void Markets(string question, Action next)
    {
        var choices = new List<Choice>();
        for (var m = 0; m < WorldNames.Markets.Length; m++)
        {
            var market = m;
            choices.Add(new Choice(WorldNames.Market(m), () => { _region = market; next(); }));
        }
        choices.Add(new Choice(L.T("ほかにも頼む"), Make, true));
        Say(question, choices.ToArray());
    }

    private void NetKind()
    {
        Say(L.F("{0}ですね。何のための増強にしますか。", MarketName()),
            new Choice(L.T("混雑の解消"), () => { _kind = PresidentRequestKind.Congestion; Size(); }),
            new Choice(L.T("圏外地域への拡大"), () => { _kind = PresidentRequestKind.Coverage; Size(); }),
            new Choice(L.T("品質の改善"), () => { _kind = PresidentRequestKind.Quality; Size(); }),
            new Choice(L.T("違いを教えて"), NetDiff),
            new Choice(L.T("市場を選び直す"), () => Markets(L.T("どちらの市場でしょうか。"), NetKind), true));
    }

    private void NetDiff()
    {
        // 品質の改善は混雑の解消と同じ設備の稟議（ringi-spec §2.5・Core の PresidentRequestKind.Quality は CongestionRelief を組む）。違いがあるように言わない
        Say(L.T("混雑の解消と品質の改善は、どちらも設備を足して今のお客様の品質を上げ、解約を減らします。圏外地域への拡大は加入できる人を増やしますが、加入者はすぐには増えません。"),
            new Choice(L.T("混雑の解消"), () => { _kind = PresidentRequestKind.Congestion; Size(); }),
            new Choice(L.T("圏外地域への拡大"), () => { _kind = PresidentRequestKind.Coverage; Size(); }),
            new Choice(L.T("品質の改善"), () => { _kind = PresidentRequestKind.Quality; Size(); }),
            new Choice(L.T("市場を選び直す"), () => Markets(L.T("どちらの市場でしょうか。"), NetKind), true));
    }

    private void CustomerHow()
    {
        Say(L.F("{0}ですね。どの手で取りに行きますか。", MarketName()),
            new Choice(L.T("値下げを含める"), () => { _kind = PresidentRequestKind.Acquisition; Size(); }),
            new Choice(L.T("解約の防止"), () => { _kind = PresidentRequestKind.Churn; Size(); }),
            new Choice(L.T("違いを教えて"), CustomerDiff),
            new Choice(L.T("市場を選び直す"), () => Markets(L.T("どちらの市場のお客様を取りに行きますか。"), CustomerHow), true));
    }

    private void CustomerDiff()
    {
        // 画面の案の 1 文目の「効きが早い代わりに」は広告と販売店との比べで、その種類は Core に無いので外した
        Say(L.T("値下げは、今のお客様の売上も下がります。解約の防止は新しいお客様は増えませんが、今のシェアを守ります。"),
            new Choice(L.T("値下げを含める"), () => { _kind = PresidentRequestKind.Acquisition; Size(); }),
            new Choice(L.T("解約の防止"), () => { _kind = PresidentRequestKind.Churn; Size(); }),
            new Choice(L.T("市場を選び直す"), () => Markets(L.T("どちらの市場のお客様を取りに行きますか。"), CustomerHow), true));
    }

    private void Size()
    {
        Say(L.T("規模はどうしますか。"),
            new Choice(L.T("小さく試す"), () => { _scale = 50; Confirm(); }),
            new Choice(L.T("部署の目安どおり"), () => { _scale = 100; Confirm(); }),
            new Choice(L.T("大きく"), () => { _scale = 150; Confirm(); }),
            new Choice(L.T("ほかにも頼む"), Make, true));
    }

    private void Hire()
    {
        var g = GameRun.World?.Governance;
        var choices = new List<Choice>();
        if (g != null)
            foreach (var d in g.Departments)
            {
                if (d.Kind == DepartmentKind.Secretariat) continue;
                var id = d.Id;
                choices.Add(new Choice(ProposalBridge.DepartmentKindName(d.Kind), () => { _kind = PresidentRequestKind.Hire; _hireDepartment = id; Confirm(); }));
            }
        choices.Add(new Choice(L.T("ほかにも頼む"), Make, true));
        Say(L.T("どの部署の採用にしますか。社内の画面で、残業や人手不足の声が出ている部署が分かります。"), choices.ToArray());
    }

    private void Confirm()
    {
        var world = GameRun.World;
        if (world == null) { Root(); return; }
        var request = Request();
        var check = ProposalGenerator.CheckRequest(world, request);
        var dept = DraftingDepartment();
        switch (check)
        {
            case PresidentRequestCheck.Ready:
                // 被覆が 100% の地域の圏外の拡大は、Core が地下・屋内の圏外の設備の増強（CongestionRelief）として組む（ringi-spec §2.5）。頼む前にそう言う
                Say(CoverageFull(world, _kind, _region)
                        ? L.F("{0}の被覆はもう100%です。残る地下や屋内の圏外をなくす設備の増強として、{1}に{2}起案させます。よろしいですか。", MarketName(), dept, ScaleText())
                        : L.F("{0}に、{1}を、{2}起案させます。よろしいですか。", dept, Subject(), ScaleText()),
                    new Choice(L.T("頼む"), () => Order(false)),
                    new Choice(L.T("やめる"), Make, true));
                return;
            case PresidentRequestCheck.Busy:
                Say(L.F("申し訳ありません。{0}は今四半期もう手いっぱいです。翌四半期の頭に、一番先に{1}を書かせます。", dept, Subject()),
                    new Choice(L.T("それで頼む"), () => Order(true)),
                    new Choice(L.T("やめる"), Make, true));
                return;
            case PresidentRequestCheck.Duplicate:
                // 重なる未決の稟議は断らず社長の決裁へ回す（Core の Promoted）。回すだけで部署の手も現金も使わないので、確かめずに頼む
                Order(false);
                return;
            case PresidentRequestCheck.NotNeeded:
                // NotNeeded を返すのは資金の頼みだけ（被覆 100% の圏外の拡大は設備の増強へ回る・ringi-spec §2.5）
                Refuse(L.T("財務部に確認しました。今は手元の資金で足りていて、借入の稟議を書く理由がないそうです。"), request, check);
                return;
            default:
                Refuse(L.F("申し訳ありません。{0}が検討しましたが、今の{1}ではこの稟議を組めないそうです。", dept, (_region >= 0 ? MarketName() : L.T("会社"))), request, check);
                return;
        }
    }

    // 断りの後に次の手を言う（Core の ProposalGenerator.NextMoveAfterRefusal・ringi-spec §2.5）。借入は頼みの道（資金）へ進む押し口を出す。
    // 費用の見直しは頼みの種類が Core に無い（PresidentRequestKind に無い）ので、届いたら通すよう言うだけ
    private void Refuse(string why, PresidentRequest request, PresidentRequestCheck check)
    {
        var world = GameRun.World;
        var move = world == null ? RequestNextMove.None : ProposalGenerator.NextMoveAfterRefusal(world, request, check);
        if (move == RequestNextMove.Borrow && _kind != PresidentRequestKind.Funding)
        {
            Say(Then(why, NextMoveLine(move)),
                new Choice(L.T("借入を頼む"), () => { _kind = PresidentRequestKind.Funding; Confirm(); }),
                new Choice(L.T("ほかにも頼む"), Make, true),
                new Choice(L.T("最初に戻る"), Root, true));
            return;
        }
        if (move == RequestNextMove.CostReview) why = Then(why, NextMoveLine(move));
        Say(why,
            new Choice(L.T("ほかにも頼む"), Make, true),
            new Choice(L.T("最初に戻る"), Root, true));
    }

    // 断りの後の次の手の一言（無ければ null）。GameRunCheck の (z84) も読む
    public static string NextMoveLine(RequestNextMove move) => move switch
    {
        RequestNextMove.Borrow => L.T("先に借入で資金を手当てすれば、組めるかもしれません。"),
        RequestNextMove.CostReview => L.T("広告費を削れば資金を空けられます。費用の見直しの稟議が届いたら、通してください。"),
        _ => null,
    };

    // 重なる未決を社長の決裁へ回したときの一言（GameRunCheck の (z84) も読む）
    public static string PromotedLine(int proposalId) => L.F("同じ稟議（{0}）がもう出ています。社長の決裁に回しました。", ProposalBridge.LabelOfId(proposalId));

    // 2 つの文を続ける（文の間の空白の有無は訳が決める）
    private static string Then(string first, string second) => L.F("{0}{1}", first, second);

    // 頼みの稟議が決裁済みで回せなかった（Core が Duplicate を返す）
    private void SayDuplicate(PresidentRequest request)
    {
        var world = GameRun.World;
        var label = world == null ? string.Empty : ProposalBridge.LabelOfId(ProposalGenerator.OpenDuplicateOf(world, request)?.Id ?? 0);
        Say(L.F("{0}の同じ稟議{1}が、もう出ています。そちらを見てください。", DraftingDepartment(), (string.IsNullOrEmpty(label) ? string.Empty : L.F("（{0}）", label))),
            new Choice(L.T("ほかにも頼む"), Make, true),
            new Choice(L.T("最初に戻る"), Root, true));
    }

    private void Order(bool queue)
    {
        var world = GameRun.World;
        if (world == null) { Root(); return; }
        var request = Request();
        var dept = DraftingDepartment();
        var result = GovernanceFlow.RequestProposal(world, request, queue, out var id);
        if (result == PresidentRequestCheck.Ready && id != 0)
        {
            _drafted?.Invoke(id);
            // 届いた知らせ（画面の案 版 11 の deliver の「〜から稟議 〜 が届きました」）
            Toast.Show(_host, L.F("{0}から稟議 {1} が届きました", dept, ProposalBridge.LabelOfId(id)), true);
            Say(L.F("承知しました。{0}が書き上げて、未決箱へ届けました。見込みの数字は部署が付けたものなので、効果と負担を確認してください。", dept),
                new Choice(L.T("ほかにも頼む"), Make, true),
                new Choice(L.T("最初に戻る"), Root, true));
            return;
        }
        if (result == PresidentRequestCheck.Promoted && id != 0)
        {
            _drafted?.Invoke(id);
            Say(PromotedLine(id),
                new Choice(L.T("ほかにも頼む"), Make, true),
                new Choice(L.T("最初に戻る"), Root, true));
            return;
        }
        if (result == PresidentRequestCheck.Duplicate)
        {
            SayDuplicate(request);
            return;
        }
        if (result == PresidentRequestCheck.Busy && queue)
        {
            Say(L.F("承知しました。翌四半期の頭に、{0}に一番先に書かせて、未決箱へ届けます。", dept),
                new Choice(L.T("ほかにも頼む"), Make, true),
                new Choice(L.T("最初に戻る"), Root, true));
            return;
        }
        // 確かめた後に世界が変わった（同じ稟議が出た・額が組めなくなった）ときは、今の理由を言い直す
        Confirm();
    }

    // ── 字 ──

    private PresidentRequest Request() => new PresidentRequest { Kind = _kind, RegionId = _region, DepartmentId = _hireDepartment, ScalePct = _scale };

    private void ResetRequest()
    {
        _region = -1;
        _hireDepartment = 0;
        _scale = 100;
    }

    private string MarketName() => WorldNames.Market(_region);

    // 圏外の拡大を頼んだ地域の被覆が 100%（Core の TryRequestCandidate が設備の増強へ回す条件と同じ）。GameRunCheck の (z84) も読む
    public static bool CoverageFull(WorldState world, PresidentRequestKind kind, int region) =>
        kind == PresidentRequestKind.Coverage && world != null && region >= 0 && region < Dim.Markets
            && world.Cov[WorldState.IdxCM(0, region)].Raw * 100 / Fx.OneRaw >= 100;

    private string DraftingDepartment()
    {
        var kind = _kind switch
        {
            PresidentRequestKind.Congestion => DepartmentKind.Network,
            PresidentRequestKind.Coverage => DepartmentKind.Network,
            PresidentRequestKind.Quality => DepartmentKind.Network,
            PresidentRequestKind.Acquisition => DepartmentKind.SalesPlanning,
            PresidentRequestKind.Churn => DepartmentKind.CustomerCare,
            PresidentRequestKind.Funding => DepartmentKind.Finance,
            _ => DepartmentKind.HumanResources,
        };
        return ProposalBridge.DepartmentKindName(kind);
    }

    private string Subject()
    {
        switch (_kind)
        {
            case PresidentRequestKind.Congestion: return L.F("{0}の「混雑の解消」", MarketName());
            case PresidentRequestKind.Coverage: return L.F("{0}の「圏外地域への拡大」", MarketName());
            case PresidentRequestKind.Quality: return L.F("{0}の「品質の改善」", MarketName());
            case PresidentRequestKind.Acquisition: return L.F("{0}の「顧客の獲得（値下げを含む）」", MarketName());
            case PresidentRequestKind.Churn: return L.F("{0}の「解約の防止」", MarketName());
            case PresidentRequestKind.Funding: return L.T("全社の「借入」");
            default:
            {
                var g = GameRun.World?.Governance;
                var index = g == null ? -1 : g.Departments.FindIndex(d => d.Id == _hireDepartment);
                return L.F("全社の「{0}の採用」", (index < 0 ? string.Empty : ProposalBridge.DepartmentKindName(g.Departments[index].Kind)));
            }
        }
    }

    // 規模を選ぶ稟議だけ額の言い方を付ける（借入の額と採用の人数は部署が足りない分から決める）
    private string ScaleText()
    {
        if (_kind == PresidentRequestKind.Funding || _kind == PresidentRequestKind.Hire) return string.Empty;
        return _scale switch
        {
            50 => L.T("小さめ（目安の半分）の額で"),
            150 => L.T("大きめ（目安の1.5倍）の額で"),
            _ => L.T("部署の目安どおりの額で"),
        };
    }

    // セリフを文字送りで出し、出し終えたら答えのボタンを出す。答えは 3 つまで 1 列、4 つ以上は 2 列（画面の案は 5 つで 2 列だが、押しやすさの決まり 44 で高さ 300 の箱に収めるため・20261121-f0c011c2 の答え 1）
    private void Say(string text, params Choice[] choices)
    {
        if (_layer == null) return;
        // 最初の問い以外のどの画面にも「最初に戻る」を置く（20261121-eaea139a k1）
        if (!_atRoot && !Array.Exists(choices, c => c.Label == Top)) choices = new List<Choice>(choices) { new Choice(Top, Root, true) }.ToArray();
        _choices.Clear();
        _backs.Clear();
        _fullText = text;
        _atRoot = false;
        _hint.text = L.T("セリフを押すと最後まで出ます");
        _afterTyping = () =>
        {
            ShowChoices(choices);
            // 戻るだけの画面（答えの後）では選ぶ物が無いので、案内を出さない（検収 shots-numbers の A-15）
            _hint.text = Array.Exists(choices, c => !c.Back) ? L.T("選ぶと秘書が答えます") : string.Empty;
        };
        _say.text = string.Empty;
        _typing?.Pause();
        var shown = 0;
        _typing = _say.schedule.Execute(() =>
        {
            shown++;
            _say.text = _fullText.Substring(0, Math.Min(shown, _fullText.Length));
            if (shown >= _fullText.Length) FinishTyping();
        }).Every(CharMilliseconds);
    }

    private void FinishTyping()
    {
        _typing?.Pause();
        if (_say != null) _say.text = _fullText;
        var after = _afterTyping;
        _afterTyping = null;
        after?.Invoke();
    }

    private void ShowChoices(Choice[] choices)
    {
        var answers = new List<Choice>();
        var backs = new List<Choice>();
        foreach (var c in choices)
        {
            if (c.Back) backs.Add(c);
            else answers.Add(c);
        }
        // 戻る系は決まった順で左から並べ、「最初に戻る」はいつも一番左（ユーザーが 20261125-3e2f09b1 に書き足した・ボタンの位置を画面ごとに変えない）
        var order = new List<int>();
        for (var i = 0; i < backs.Count; i++) order.Add(i);
        // List.Sort は安定でないので、同じ順位は来た順を保つ
        order.Sort((a, b) => BackRank(backs[a].Label) != BackRank(backs[b].Label) ? BackRank(backs[a].Label).CompareTo(BackRank(backs[b].Label)) : a.CompareTo(b));
        foreach (var i in order) _backs.Add(Parts.MakeChoice(backs[i].Label, backs[i].Go, true));
        var two = answers.Count > 3;
        for (var i = 0; i < answers.Count; i += two ? 2 : 1)
        {
            if (!two)
            {
                _choices.Add(Parts.MakeChoice(answers[i].Label, answers[i].Go));
                continue;
            }
            var row = new VisualElement();
            row.AddToClassList("parts-talk__row");
            row.Add(Parts.MakeChoice(answers[i].Label, answers[i].Go));
            if (i + 1 < answers.Count) row.Add(Parts.MakeChoice(answers[i + 1].Label, answers[i + 1].Go));
            _choices.Add(row);
        }
    }

    private static readonly string[] BackOrder = { Top, GroupBack, SameGroup, L.T("ほかにも頼む"), L.T("稟議を頼む") };

    // 表に無い戻る系は表の後ろ
    private static int BackRank(string label)
    {
        var i = Array.IndexOf(BackOrder, label);
        return i >= 0 ? i : BackOrder.Length;
    }

    private static Label Text(string value, string classNames)
    {
        var label = new Label(value);
        foreach (var name in classNames.Split(' ')) label.AddToClassList(name);
        return label;
    }
}
