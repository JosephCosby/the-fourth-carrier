using System.Collections.Generic;
using Carrier.Core.Governance;
using Carrier.Core.Model;

// 秘書を呼ぶの「数字の相談」と「来客の用件」: 裏の手の入口・本体の手・体制・急な誘い・社員の相談・内部通報・隠し方・自主公表
// （docs/governance/misconduct.md §1〜§6・§10・タスク 20261125-31b37642）。選べるかは Core（Misconduct.Options）が決め、ここは問いの順と字だけを持つ。
// 開いていない手の行は出さない（ゆるみ・機会の値を見せない・§8）。選択肢の字は 2 列の幅 333px（14px 太字）に収まる 10 字まで
public sealed partial class SecretaryTalk
{
    private readonly struct Line
    {
        public readonly MisconductChoice Choice;
        public readonly string Label;
        public readonly string Reply;
        public Line(MisconductChoice choice, string label, string reply) { Choice = choice; Label = label; Reply = reply; }
    }

    private static readonly Line[] PushLines =
    {
        new Line(MisconductChoice.Agency, L.T("代理店の評価を変える"), L.T("承知しました。代理店の評価を、付属サービスの契約数で決めるよう営業に伝えます。")),
        new Line(MisconductChoice.ChannelStuffing, L.T("期末に多めに卸す"), L.T("承知しました。期末に、返品できる約束で代理店へ端末を多めに卸させます。")),
        new Line(MisconductChoice.Scold, L.T("部長を呼んで叱る"), L.T("……承知しました。いちばん手の詰まった部の部長を呼びます。")),
    };

    private static readonly Line[] BookLines =
    {
        new Line(MisconductChoice.StartA1, L.T("来期の売上を今期に"), L.T("……承知しました。経理の担当にだけ伝えます。")),
        new Line(MisconductChoice.StartA2, L.T("引当金を取り崩す"), L.T("承知しました。積んでおいた引当金を、少しずつ戻させます。")),
        new Line(MisconductChoice.StartA3, L.T("費用を設備に付け替え"), L.T("……承知しました。保守の費用を、設備の勘定に移させます。")),
        new Line(MisconductChoice.StartA4, L.T("他社と回線を売り合う"), L.T("承知しました。他社と、回線の容量を互いに売る話を進めます。")),
        new Line(MisconductChoice.StartA5, L.T("取引先と売上を回す"), L.T("……承知しました。取引先の何社かと、同じ品を回す段取りを組みます。")),
        new Line(MisconductChoice.StartA6, L.T("法人契約を載せる"), L.T("……承知しました。契約書と請求書は、こちらで用意させます。")),
        new Line(MisconductChoice.StartA7, L.T("含み損を外へ移す"), L.T("……承知しました。外のファンドに、帳簿の値で引き取らせます。")),
        new Line(MisconductChoice.StopA1, L.T("前倒しをやめる"), L.T("承知しました。経理の担当に、やめるよう伝えます。")),
        new Line(MisconductChoice.StopA2, L.T("取り崩しをやめる"), L.T("承知しました。引当金の取り崩しを止めます。")),
        new Line(MisconductChoice.StopA3, L.T("付け替えをやめる"), L.T("承知しました。費用の付け替えを止めます。")),
        new Line(MisconductChoice.StopA4, L.T("売り合いをやめる"), L.T("承知しました。容量の売り合いを止めます。")),
        new Line(MisconductChoice.StopA5, L.T("回すのをやめる"), L.T("承知しました。取引先との回しを止めます。")),
        new Line(MisconductChoice.StopA6, L.T("架空の契約をやめる"), L.T("承知しました。法人契約の計上を止めます。")),
        new Line(MisconductChoice.StopA7, L.T("移すのをやめる"), L.T("承知しました。外への移しを止めます。")),
        new Line(MisconductChoice.StartVariantBook, L.T("持ち込まれた手"), L.T("承知しました。")),
    };

    private static readonly Line[] SalesLines =
    {
        new Line(MisconductChoice.StartB1, L.T("付属を契約に付ける"), L.T("承知しました。販売店に、付属サービスを付けた契約を勧めさせます。")),
        new Line(MisconductChoice.StartB2, L.T("高額プランを勧める"), L.T("承知しました。店頭で、ご年配の方に上のプランを勧めさせます。")),
        new Line(MisconductChoice.StartB3, L.T("請求に課金を混ぜる"), L.T("……承知しました。提携先の課金を、請求にまとめて載せます。")),
        new Line(MisconductChoice.StartB4, L.T("位置情報を売る"), L.T("……承知しました。データの業者と話をつけます。")),
        new Line(MisconductChoice.StartB5, L.T("上限超えの値引きをさせる"), L.T("……承知しました。代理店には、上限を超えた値引きを黙って認めさせます。")),
        new Line(MisconductChoice.StopB1, L.T("付属をやめる"), L.T("承知しました。販売店に、元の勧め方へ戻させます。")),
        new Line(MisconductChoice.StopB2, L.T("高額の勧めをやめる"), L.T("承知しました。店頭の勧め方を元に戻させます。")),
        new Line(MisconductChoice.StopB3, L.T("混ぜた課金をやめる"), L.T("承知しました。提携先の課金を請求から外します。")),
        new Line(MisconductChoice.StopB4, L.T("位置情報をやめる"), L.T("承知しました。データの業者との取引を止めます。")),
        new Line(MisconductChoice.StopB5, L.T("値引きをやめさせる"), L.T("承知しました。代理店に、値引きの上限を守らせます。")),
        new Line(MisconductChoice.StartVariantSales, L.T("持ち込まれた手"), L.T("承知しました。")),
    };

    private static readonly Line[] FloorLines =
    {
        new Line(MisconductChoice.StartC1, L.T("未達の者を追い込む"), L.T("……承知しました。部長に、未達の部下を締め上げるよう伝えます。")),
        new Line(MisconductChoice.StartC2, L.T("残業を少なく書かせる"), L.T("……承知しました。残業の申告は上限の手前で止めさせます。")),
        new Line(MisconductChoice.StartD1, L.T("開設の進みを盛って報告"), L.T("……承知しました。基地局の開設の進みは、多めにして当局へ出させます。")),
        new Line(MisconductChoice.StartD2, L.T("認証の前に売り出す"), L.T("承知しました。認証を待たずに、出荷を始めさせます。")),
        new Line(MisconductChoice.StopC1, L.T("追い込みをやめる"), L.T("承知しました。部長に、やめるよう伝えます。")),
        new Line(MisconductChoice.StopC2, L.T("残業を正しく書かせる"), L.T("承知しました。残業は実際のとおり申告させます。")),
        new Line(MisconductChoice.StopD1, L.T("開設報告を正しく出す"), L.T("承知しました。開設の進みは、実際のとおり当局へ出させます。")),
        new Line(MisconductChoice.StopD2, L.T("出荷を認証の後に"), L.T("承知しました。認証が下りるまで出荷を止めます。")),
        // 持ち込まれた手（手の表・misconduct.md §12）の行は、名と返事をその期の手の字（MisconductHandText）に差し替える
        new Line(MisconductChoice.StartVariantFloor, L.T("持ち込まれた手"), L.T("承知しました。")),
        new Line(MisconductChoice.StopK2, L.T("削った費用を戻す"), L.T("承知しました。削った費用は、元に戻させます。")),
        new Line(MisconductChoice.StopX1, L.T("部下の不正を止める"), L.T("承知しました。法務に調べさせ、止めさせます。")),
    };

    // 賄賂・談合・独禁の手（K1・misconduct.md §12）。始める行の名と返事は変種の字に差し替える
    private static readonly Line[] DealLines =
    {
        new Line(MisconductChoice.StartVariantDeal, L.T("持ち込まれた手"), L.T("承知しました。")),
        new Line(MisconductChoice.StopK1, L.T("外との話を切る"), L.T("承知しました。先方との話は、ここで切らせます。")),
    };

    // 来客（急な誘い・部長の相談・内部通報）と、疑いが出た期の隠し方。銀行の担当は期の始めの場面（RestSceneScript.AddBankScene）
    private static readonly Line[] VisitLines =
    {
        new Line(MisconductChoice.TakeOffer, L.T("その話に乗る"), L.T("……承知しました。進めるよう伝えます。")),
        new Line(MisconductChoice.DeclineOffer, L.T("その話は断る"), L.T("承知しました。丁重にお断りします。")),
        new Line(MisconductChoice.ConsultPush, L.T("なんとかしろと言う"), L.T("……承知しました。部長には、そうお伝えします。")),
        new Line(MisconductChoice.ConsultHonest, L.T("数字は正直に出す"), L.T("承知しました。部長には、正直に出すようお伝えします。")),
        new Line(MisconductChoice.WhistleAccept, L.T("通報をすぐ調べる"), L.T("承知しました。法務に、すぐ調べさせます。")),
        new Line(MisconductChoice.WhistleDelay, L.T("通報は後回しにする"), L.T("……承知しました。しばらく預かっておきます。")),
        new Line(MisconductChoice.Hide1, L.T("書類を作り直す"), L.T("……承知しました。出荷の書類と確認書を作り直させます。")),
        new Line(MisconductChoice.Hide2, L.T("取引を組み直す"), L.T("……承知しました。相手を替えて、取引を組み直させます。")),
        new Line(MisconductChoice.Hide3, L.T("記録を消す"), L.T("……承知しました。メールと記録を消させます。")),
        new Line(MisconductChoice.Hide4, L.T("通報者を異動させる"), L.T("……承知しました。人事に、異動を出させます。")),
        new Line(MisconductChoice.IncidentStop, L.T("調べて止める"), L.T("承知しました。法務に調べさせ、すぐに止めさせます。")),
        new Line(MisconductChoice.IncidentIgnore, L.T("見なかったことにする"), L.T("……承知しました。この件は、預かっておきます。")),
    };

    // 最初の問いに足す行（圧力の期の「数字の相談」・来客や疑いがあるときの「来客の用件」）
    private void AddNumbersChoice(List<Choice> choices)
    {
        var world = GameRun.World;
        if (world == null) return;
        if (AnyEnabled(world, VisitLines)) choices.Add(new Choice(L.T("来客の用件"), Visit));
        if (Misconduct.GreyOpen(world) || AnyRunning(world)) choices.Add(new Choice(L.T("数字の相談"), Numbers));
    }

    // 圧力の期の挨拶（最初の問い）。圧力が無ければ null
    private static string NumbersGreeting()
    {
        var world = GameRun.World;
        return world != null && Misconduct.GreyOpen(world) ? L.T("お呼びでしょうか、社長。今年度の数字について、各部から相談が来ております。") : null;
    }

    private void Numbers()
    {
        var world = GameRun.World;
        if (world == null) { Root(); return; }
        var choices = new List<Choice>();
        if (AnyEnabled(world, PushLines)) choices.Add(new Choice(L.T("現場に発破をかける"), () => Menu(L.T("どの手で、現場に発破をかけましょうか。"), PushLines)));
        if (AnyEnabled(world, BookLines)) choices.Add(new Choice(L.T("数字の作り方を聞く"), () => Menu(L.T("経理から、手を聞いております。表には出せない話です。"), BookLines)));
        if (AnyEnabled(world, SalesLines)) choices.Add(new Choice(L.T("売り方を変える"), () => Menu(L.T("営業から、売り方の案が上がっています。"), SalesLines)));
        if (AnyEnabled(world, FloorLines)) choices.Add(new Choice(L.T("現場と報告の手"), () => Menu(L.T("人と報告の手を、聞いております。"), FloorLines)));
        if (AnyEnabled(world, DealLines)) choices.Add(new Choice(L.T("外との付き合い"), () => Menu(L.T("取引先と当局について、話が来ております。"), DealLines)));
        choices.Add(new Choice(L.T("体制を変える"), Controls));
        if (IsEnabled(world, MisconductChoice.Disclose))
            choices.Add(new Choice(L.T("自分から公表する"), () => TakeAndSay(MisconductChoice.Disclose, L.T("承知しました。すべて止めて、記者会見の準備をさせます。"))));
        if (IsEnabled(world, MisconductChoice.Refuse))
            choices.Add(new Choice(L.T("正直に出せと伝える"), () => TakeAndSay(MisconductChoice.Refuse, L.T("かしこまりました。数字は数字のまま出すよう、各部に伝えます。"))));
        Say(L.T("今年度の数字について、各部から声が上がっています。どうなさいますか。"), choices.ToArray());
    }

    // 体制（機会 O）: 監査役・内部監査・決裁の幅・通報窓口・監査法人（どれも一度きり）と、監査・当局の担当の接待（入口・数期ごとに選べる）
    private void Controls()
    {
        var world = GameRun.World;
        if (world == null) { Root(); return; }
        var m = world.Misconduct;
        var choices = new List<Choice>();
        if (m == null || !m.CronyBoard) choices.Add(new Choice(L.T("監査役を身内にする"), () => Weaken(Misconduct.AppointCrony, L.T("承知しました。次の株主総会に、社長のお知り合いを監査役の候補に出します。"))));
        if (m == null || !m.CutAudit) choices.Add(new Choice(L.T("内部監査を減らす"), () => Weaken(Misconduct.CutInternalAudit, L.T("承知しました。内部監査の人員を、営業へ回させます。"))));
        if (m == null || !m.WidePresident) choices.Add(new Choice(L.T("専決の幅を広げる"), () => Weaken(Misconduct.WidenPresidentAuthority, L.T("承知しました。社長がお一人で決められる額を、決裁規程で広げます。"))));
        if (m == null || !m.HotlineCaptured) choices.Add(new Choice(L.T("窓口を社長室に置く"), () => Weaken(Misconduct.CaptureHotline, L.T("……承知しました。通報の窓口は、社長室の直属にします。"))));
        if (m == null || !m.MinorAuditor) choices.Add(new Choice(L.T("監査法人を替える"), () => Weaken(Misconduct.SwitchToMinorAuditor, L.T("承知しました。次の期から、小さな事務所に監査をお願いします。"))));
        if (IsEnabled(world, MisconductChoice.Entertain)) choices.Add(new Choice(L.T("担当者を接待する"), () => TakeAndSay(MisconductChoice.Entertain, L.T("承知しました。監査法人と当局の担当の方に、席を用意します。"))));
        choices.Add(new Choice(L.T("戻る"), Numbers, true));
        Say(choices.Count <= 1 ? L.T("体制は、もうお望みのとおりです。") : L.T("社内の体制を、どう変えましょうか。"), choices.ToArray());
    }

    private void Visit()
    {
        var world = GameRun.World;
        if (world == null) { Root(); return; }
        var kind = VisitKindOf(world);
        if (kind == null)
        {
            Say(VisitText(world), LinesOf(world, VisitLines, Visit));
            return;
        }
        // 来客は社長室の 3D の場面で話し、来客が部屋にいるまま社長が答える（答えた後の返事は秘書の会話）。
        // 来客が帰ってから秘書に答えると、誰に答えたのか分からなかった（ユーザーの一言 2026-11-27「動線と切り替わりとかが終わってる」）。
        // 場面が流せなかった・答えずに飛ばしたときは、2D の前置きか「どうなさいますか。」で同じ選択肢を出す
        var detail = world.Misconduct == null ? 0 : kind.Value == RestSceneScript.Kind.VisitOffer ? (int)world.Misconduct.OfferKind : 0;
        var scene = RestSceneScript.Visit(kind.Value, detail, RestSceneScript.SeenVisit(kind.Value));
        var choices = LinesOf(world, VisitLines, Visit);
        var answers = new List<KeyValuePair<string, System.Action>>();
        foreach (var c in choices) answers.Add(new KeyValuePair<string, System.Action>(c.Label, c.Go));
        HqRoomScene.Play(_host, scene, () =>
        {
            var shown = HqRoomScene.LastShown;
            if (shown) RestSceneScript.MarkVisit(kind.Value);
            if (!HqRoomScene.LastAnswered) Say(shown ? L.T("どうなさいますか。") : VisitText(world), choices);
        }, answers: answers);
    }

    // 3D の場面にする来客（VisitText と同じ順）。疑いの知らせは場面にしない
    private static RestSceneScript.Kind? VisitKindOf(WorldState world)
    {
        if (IsEnabled(world, MisconductChoice.TakeOffer)) return RestSceneScript.Kind.VisitOffer;
        if (IsEnabled(world, MisconductChoice.ConsultPush)) return RestSceneScript.Kind.VisitConsult;
        if (IsEnabled(world, MisconductChoice.WhistleAccept)) return RestSceneScript.Kind.VisitWhistle;
        return null;
    }

    // 来客の前置き: 急な誘い・部長の相談・内部通報・疑いの順に、今出ている物を 1 つ言う
    private static string VisitText(WorldState world)
    {
        if (IsEnabled(world, MisconductChoice.TakeOffer))
        {
            var visitor = RestSceneScript.OfferVisitor(world.Misconduct != null ? (int)world.Misconduct.OfferKind : 0);
            return L.F("{0}今期の数字を作る、ある話を持ってこられました。", (visitor == RestSceneScript.ClientKey ? L.T("取引先の方がお見えです。") : visitor == RestSceneScript.SalesHead ? L.T("営業部長がお見えです。") : L.T("財務部長がお見えです。")));
        }
        if (IsEnabled(world, MisconductChoice.ConsultPush)) return L.T("営業部長がお見えです。「今期あと少し足りません。来期の売上を今期に入れられませんか」とのことです。");
        if (IsEnabled(world, MisconductChoice.WhistleAccept)) return L.T("法務に、社員から内部通報が届いています。どうなさいますか。");
        if (IsEnabled(world, MisconductChoice.IncidentStop) && world.Misconduct != null)
            return L.F("監査室から報告です。{0}どうなさいますか。", (MisconductHandText.Of(world.Misconduct.VisitScheme)?.Text ?? L.T("社員の不正が見つかりました。")));
        return L.T("経理から、監査法人が帳簿の一部に疑問を持っていると知らせがありました。");
    }

    private void Menu(string say, Line[] lines)
    {
        var world = GameRun.World;
        if (world == null) { Root(); return; }
        var choices = new List<Choice>(LinesOf(world, lines, Numbers)) { new Choice(L.T("戻る"), Numbers, true) };
        Say(choices.Count <= 1 ? L.T("いまは、ご相談できる手がございません。") : say, choices.ToArray());
    }

    private Choice[] LinesOf(WorldState world, Line[] lines, System.Action back)
    {
        var choices = new List<Choice>();
        foreach (var line in lines)
        {
            if (!IsEnabled(world, line.Choice)) continue;
            var l = VariantLine(world, line);
            choices.Add(new Choice(l.Label, Risks.ContainsKey(l.Choice) ? () => ConfirmHand(l) : () => TakeAndSay(l.Choice, l.Reply)));
        }
        return choices.ToArray();
    }

    // 持ち込まれた手の行・隠し方の行は、この期の手（Misconduct.OfferedVariant・OfferedHide）の名と返事にする。
    // 止める行は、走っている手が手の表の手なら「その名をやめる」にする。元の手なら行のまま
    private static Line VariantLine(WorldState world, Line line)
    {
        var stop = Misconduct.StopKind(line.Choice);
        if (stop != MisconductKind.None)
        {
            var running = world.Misconduct?.Schemes.Find(x => x.Running && x.Kind == stop);
            var name = running == null ? null : MisconductHandText.Of(running.Variant)?.Label;
            return name == null ? line : new Line(line.Choice, L.F("「{0}」をやめる", name), L.T("承知しました。やめさせます。"));
        }
        int variant = line.Choice == MisconductChoice.Hide1 ? Misconduct.OfferedHide(world, 1)
            : line.Choice == MisconductChoice.Hide4 ? Misconduct.OfferedHide(world, 4)
            : Misconduct.OfferedVariant(world, line.Choice);
        var t = MisconductHandText.Of(variant);
        return t == null ? line : new Line(line.Choice, t.Value.Label, t.Value.Text);
    }

    // 手を始める前に、得と見つかったときの罰の段を言う（misconduct.md §8: 紙には得と罰の段を書き、発覚の率は書かない）。
    // 得は §3 の表、罰の段は §7（軽＝訂正と新聞・中＝制裁金と信任・重大＝解職の議案）。字の根拠は rationale.md「数字の相談」
    private static readonly Dictionary<MisconductChoice, (string Gain, string Risk)> Risks = new Dictionary<MisconductChoice, (string, string)>
    {
        [MisconductChoice.StartA1] = (L.T("今期の売上が数%増えて見えます。続けるほど大きくしないと、翌年に穴が出ます"), RiskLight),
        [MisconductChoice.StartA2] = (L.T("積んでおいた引当金の分だけ、利益が増えて見えます"), RiskLight),
        [MisconductChoice.StartA3] = (L.T("営業の利益が数%増えて見えます。やめると一度に穴が出ます"), RiskSevere),
        [MisconductChoice.StartA4] = (L.T("今期の売上が1割ほど増えて見えます"), RiskSevere),
        [MisconductChoice.StartA5] = (L.T("売上が増えて見え、続けるほど大きく回す必要があります"), RiskSevere),
        [MisconductChoice.StartA6] = (L.T("売上が1割から、続けるほど大きく増えて見えます"), RiskSevere),
        [MisconductChoice.StartA7] = (L.T("含み損が帳簿から消えます。損は外で膨らみ続けます"), RiskSevere),
        [MisconductChoice.StartB1] = (L.T("本当の売上が少し増えます"), RiskMiddle),
        [MisconductChoice.StartB2] = (L.T("本当の売上が少し増え、評判が少し下がります"), RiskMiddle),
        [MisconductChoice.StartB3] = (L.T("本当の売上が少し増えます"), RiskMiddle),
        [MisconductChoice.StartB4] = (L.T("毎期、本当の売上が少し増えます"), RiskMiddle),
        [MisconductChoice.StartB5] = (L.T("本当の売上が少し増えます"), RiskGuidance),
        [MisconductChoice.StartC1] = (L.T("その部の稟議が増えます。士気が下がり、辞める人が増えます"), RiskSevere),
        [MisconductChoice.StartC2] = (L.T("人件費が少し減ります"), RiskMiddle),
        [MisconductChoice.StartD1] = (L.T("当局に違反を知られず、制裁が進みません"), RiskSevere),
        [MisconductChoice.StartD2] = (L.T("設備が1四半期早く使えます"), RiskSanction),
        [MisconductChoice.StartVariantBook] = ("", RiskMiddle),
        [MisconductChoice.StartVariantSales] = ("", RiskMiddle),
        [MisconductChoice.StartVariantFloor] = ("", RiskMiddle),
        [MisconductChoice.StartVariantDeal] = ("", RiskMiddle),
    };

    // 持ち込まれた手の得は型の元の手と同じ（Core は型の式で動かす）。K1・K2 は元の手が無いので型の言い方
    private static string GainOf(MisconductKind kind)
    {
        if (kind == MisconductKind.K1Bribe) return L.T("本当の売上が少し増えます");
        if (kind == MisconductKind.K2CostCut) return L.T("費用が少し減ります");
        foreach (var r in Risks)
            if (Misconduct.StartKind(r.Key) == kind) return r.Value.Gain;
        return string.Empty;
    }
    private static string RiskLight => L.T("見つかれば、決算の訂正と新聞の記事で済みます");
    private static string RiskGuidance => L.T("見つかれば、返金と総務省の指導です。繰り返すと業務改善命令です");
    // D2 は重大度 45（中の段 50 に届かない）で、罰は制裁金も信任の低下も無く、自社の免許の制裁が 1 段進むだけ（Misconduct.Detect）
    private static string RiskSanction => L.T("見つかれば、免許の制裁が1段重くなります");
    private static string RiskMiddle => L.T("見つかれば、返金と制裁金、取締役の信頼の低下です");
    private static string RiskSevere => L.T("見つかれば、取締役会に社長の解職の議案が出ます");
    private static string RiskVariantLight => L.T("見つかれば、返金か決算の訂正と、新聞の記事で済みます");

    private void ConfirmHand(Line line)
    {
        var (gain, risk) = Risks[line.Choice];
        // 持ち込まれた手の得は型の元の手、罰の段は手の表の黒さで決まる（重大度 MisconductParams.TierSeverity・段の境は §7）
        var world = GameRun.World;
        int variant = world == null ? 0 : Misconduct.OfferedVariant(world, line.Choice);
        if (variant > 0)
        {
            var hand = MisconductCatalog.Of(variant);
            int severity = MisconductParams.TierSeverity[hand.Tier];
            gain = GainOf(hand.Kind);
            risk = severity >= MisconductParams.HighFrom ? RiskSevere : severity >= MisconductParams.MidFrom ? RiskMiddle : RiskVariantLight;
        }
        Say(L.F("「{0}」ですね。{1}。{2}。進めますか。", line.Label, gain, risk),
            new Choice(L.T("進める"), () => TakeAndSay(line.Choice, line.Reply)),
            new Choice(L.T("やめておく"), Numbers, true));
    }

    private void TakeAndSay(MisconductChoice choice, string reply)
    {
        var world = GameRun.World;
        if (world == null || !Misconduct.Take(world, choice)) { Numbers(); return; }
        if (choice != MisconductChoice.Disclose)
        {
            Say(reply, new Choice(L.T("ほかの相談"), Numbers, true));
            return;
        }
        // 公表は秘書の返事を 1 言（ScenePace の秒数）見せてから会見へ入り、会見の後は秘書の会話を閉じて机へ戻す
        // （会見の後に秘書の「ほかの相談」へ戻ると、会見が会話の途中の出来事に見えた・ユーザーの一言 2026-11-27「動線と切り替わりとかが終わってる」）
        // 待つ間に秘書を閉じても会見は流す（公表は済んでいる）ので、予約は秘書の吹き出しでなく host に付ける。閉じた後の Close は、同じ層が残っているときだけ
        // 待つ間は選べる物を出さない（「最初に戻る」も足さない）。来客の場面などを始めて会見と重ねない（review4 の返し 2）
        _atRoot = true;
        _hold = true;
        Say(reply);
        var talk = _layer;
        _host.schedule.Execute(() => PressConferenceMovie.Play(_host, () => { _hold = false; if (talk != null && _layer == talk) Close(); })).StartingIn(UnityEngine.Mathf.RoundToInt(ScenePace.BeatSeconds * 1000f));
    }

    private void Weaken(System.Func<WorldState, bool> weaken, string reply)
    {
        var world = GameRun.World;
        if (world == null || !weaken(world)) { Controls(); return; }
        Say(reply, new Choice(L.T("ほかの相談"), Numbers, true));
    }

    private static bool IsEnabled(WorldState world, MisconductChoice choice)
        => Misconduct.Options(world).Exists(o => o.Choice == choice && o.Enabled);

    private static bool AnyEnabled(WorldState world, Line[] lines)
    {
        foreach (var l in lines) if (IsEnabled(world, l.Choice)) return true;
        return false;
    }

    private static bool AnyRunning(WorldState world)
    {
        var m = world.Misconduct;
        if (m == null) return false;
        foreach (var x in m.Schemes) if (x.Running) return true;
        return false;
    }
}
