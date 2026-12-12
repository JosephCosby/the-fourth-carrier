using System.Collections.Generic;
using Carrier.Core.Law;
using Carrier.Core.MinorEvents;
using Carrier.Core.Model;
using Carrier.Core.Politics;

// 本社の部屋の台本。世界を変えず、名前・部署・賞・出来事は Core の値から読む。
// 流し方は HqRoomScene（本社の部屋の絵に人の板を替えて吹き出しで話し、1 字ずつ出して押すと進む）。文は Core にある事実（誰が・何を）だけで作り、額は言わない。
// 1 つの吹き出しは 4 行まで・1 行は全角 12 字まで（議長の場面と同じ部品: 幅 336px・23px の字・行は台詞の中の改行で切る）
public static class RestSceneScript
{
    public enum Kind { Hire, Apply, Leave, Award, VisitBank, VisitOffer, VisitConsult, VisitWhistle, Incident, Auction }

    // Tail は話し手が絵の中にいるか（社長は絵の外から話すので尾を付けない）
    public readonly struct Beat
    {
        public readonly string Tag;
        public readonly string Text;
        public readonly bool Tail;
        public readonly string PersonKey;

        public Beat(string tag, string text, bool tail, string personKey = null)
        {
            Tag = tag;
            Text = text;
            Tail = tail;
            PersonKey = personKey;
        }
    }

    // PersonKey は絵に立たせる人の席の鍵（null は久世のまま）。Door は終わりに扉の音を鳴らす（去る場面）
    public sealed class Scene
    {
        public readonly Kind Kind;
        public readonly string PersonKey;
        public readonly List<Beat> Beats;
        public readonly bool Skippable;
        public readonly bool Door;
        // 最後の 1 言の後に並べる答え（来客にその場で答える・null なら答え無し）
        public readonly IReadOnlyList<KeyValuePair<string, System.Action>> Answers;

        public Scene(Kind kind, string personKey, List<Beat> beats, bool skippable, bool door = false, IReadOnlyList<KeyValuePair<string, System.Action>> answers = null)
        {
            Answers = answers;
            Kind = kind;
            PersonKey = personKey;
            Beats = beats;
            Skippable = skippable;
            Door = door;
        }
    }

    public const string PresidentTag = "朝倉 透｜社長（あなた）";
    public const string ChairTag = "久世 修｜議長";
    private const string Mizuno = "mizuno";
    private const string Enomoto = "enomoto";

    // 場面ごとに「この期は流した」を覚える（開き直しても繰り返さない）。ゲームをやり直したら戻す（GameRun.ResetAll）。続きから（AutoSave）は期の始めの値を保存する
    private static readonly Dictionary<Kind, int> PlayedPeriod = new Dictionary<Kind, int>();

    public static void ResetPlayed() => PlayedPeriod.Clear();

    // 続きから（AutoSave）が保存する「流した期」（場面と期の対の並び）
    public static int[] SavePlayed()
    {
        var pairs = new List<int>();
        foreach (var pair in PlayedPeriod)
        {
            pairs.Add((int)pair.Key);
            pairs.Add(pair.Value);
        }
        return pairs.ToArray();
    }

    public static void LoadPlayed(int[] pairs)
    {
        PlayedPeriod.Clear();
        for (var i = 0; i + 1 < pairs.Length; i += 2) PlayedPeriod[(Kind)pairs[i]] = pairs[i + 1];
    }

    // その期に初めてなら true を返して覚える。seenBefore はこのゲームで前に流したことがあるか（スキップを出す条件・毎期出る場面は 2 回目から）
    public static bool Take(Kind kind, int period, out bool seenBefore)
    {
        seenBefore = PlayedPeriod.ContainsKey(kind);
        if (PlayedPeriod.TryGetValue(kind, out var last) && last == period) return false;
        PlayedPeriod[kind] = period;
        return true;
    }

    // 来客の場面は同じ種類の 2 回目から（期は問わない）スキップを出す。流した種類を覚え（流せなかったときは覚えない）、前に流したかを返す
    public static bool SeenVisit(Kind kind) => PlayedPeriod.ContainsKey(kind);

    public static void MarkVisit(Kind kind) => PlayedPeriod[kind] = -1;

    // 取締役の 2 人は議長の場面と同じく役職を添える（初めて見る人にも会社での立場が分かるように・Terra の検収 A-08）
    private static Beat Say(string key, string text) =>
        new Beat(PersonRoster.NameOf(key) + (key == Mizuno || key == Enomoto ? L.T("｜取締役") : string.Empty), text, true, key);

    private static Beat Me(string text) => new Beat(PresidentTag, text, false);

    // C7 人事の発令。社長が辞令を渡し、本人が答える。external は課長の中途採用（部署あり）・そうでなければ部長の増員
    public static Scene Hire(string key, string name, string department, bool external, bool skippable)
    {
        var beats = new List<Beat>
        {
            Me(external ? L.F("{0}さん、\n{1}の課長を頼む。", name, department) : L.F("{0}さん、\n部長を任せる。", name)),
            Say(key, external ? L.F("{0}の課長として、\n力を尽くします。", department) : L.T("部長として、\n責任を果たします。")),
        };
        return new Scene(Kind.Hire, key, beats, skippable);
    }

    // C6 上場の申請。判を押した稟議が実行され、申請が出た後（Core の IpoApplyTick が立っている）の水野の報せ。審査の結果は言わない
    public static Scene Apply(string exchange, bool skippable)
    {
        var beats = new List<Beat>
        {
            Say(Mizuno, L.F("上場の申請書を、\n{0}へ\n出したよ。", exchange)),
            Say(Mizuno, L.T("審査の結果が\n出るまで、待とう。")),
        };
        return new Scene(Kind.Apply, Mizuno, beats, skippable);
    }

    // C6 上場の審査が通った報せ。式典の水野の台詞（IpoCeremonyMovie.OfficeLines）の頭に足す 1 行
    public static string ReviewPassedLine(string exchange) => L.F("{0}の上場審査が、通ったよ。", exchange);

    // C1 敗北の去り際。解職が可決した取締役会の後、久世が社長室に来て告げる。periodLabel は解職された期（GameRun.LabelOf）
    public static Scene Leave(string periodLabel)
    {
        var beats = new List<Beat>
        {
            new Beat(ChairTag, L.F("{0}の\n取締役会は、\n君の解職を可決した。", periodLabel), true),
            Me(L.T("…分かりました。\n荷物をまとめます。")),
            new Beat(ChairTag, L.T("これまでの歩みは、\n記録に残る。"), true),
        };
        return new Scene(Kind.Leave, null, beats, true, true);
    }

    // C8 年次表彰の授与。榎本（共同創業者で朝倉と親しい・characters.md）が受賞の連絡を伝え、社長が一言（授与の式次第の資料は無いので壇や賞状の手渡しは作らない・awards-ceremony.md）。names は自社が受賞した賞の正式名（1 件以上）、presidentLine は先頭の賞の社長の一言（新聞の三面と同じ文）
    public static Scene Award(IReadOnlyList<string> names, string presidentLine, bool skippable)
    {
        var first = "「" + names[0] + "」";
        var beats = new List<Beat>
        {
            Say(Enomoto, first + (names.Count == 1 ? L.T("\nを受賞したと、\n連絡が来たよ。") : L.F("\nほか{0}件を受賞したと、\n連絡が来たよ。", (names.Count - 1)))),
            Me(presidentLine),
        };
        return new Scene(Kind.Award, Enomoto, beats, skippable);
    }

    public static Scene Incident(IReadOnlyList<string> reports, bool skippable)
    {
        var beats = new List<Beat>();
        foreach (var report in reports) beats.Add(Say(Enomoto, report));
        beats.Add(Me(L.T("分かった。\n知らせてくれて\nありがとう。")));
        return new Scene(Kind.Incident, Enomoto, beats, skippable);
    }

    // winner は落札した会社の名前（自社の落札なら null）。入札額は公表されない（新聞の短信と同じ）
    // 新聞と同じ「新しい帯域」と呼ぶ（帯域に名前は無い）。免許の無い帯域を使う世代の設備は敷けない（auction.md AUC-15・AUC-16・FR-205）。
    // 不成立の枠は同じ帯域の次の回へ持ち越す（AUC-17）
    public static Scene Auction(bool won, string winner, bool skippable) => new Scene(Kind.Auction, Enomoto, new List<Beat>
    {
        Say(Enomoto, L.T("周波数オークションの\n結果が出ました。")),
        Say(Enomoto, won ? L.T("新しい帯域の免許を、\n自社が落札しました。") : winner == null ? L.T("有効な入札が無く、\n不成立でした。") : L.F("新しい帯域の免許は、\n他社の{0}が\n落札しました。", winner)),
        Say(Enomoto, won ? L.T("この帯域を使う\n新しい世代の設備を、\n自社で敷けます。") : winner == null ? L.T("枠は、次の回へ\n持ち越されます。") : L.T("自社は免許が無いので、\nこの帯域を使う設備は\n敷けません。")),
        Me(won ? L.T("落札できたか。\nよくやった。") : L.T("そうか。\n分かった。")),
    }, skippable);

    // 新聞の短信と同じ期限と効き目（NewsBriefs.Of・SweepNeglected は 2 期後に作用先へ効く）。「その地域」は地域の名前に置き換え、管理の画面と同じ名前にする。
    // 言い方は新聞の短信（「このままだと2四半期のうちに」）に合わせる。同じ種類の放置が 4 件を超えると作用先が変わる（SweepNeglected）が、新聞と同じく断定する（文は敬語）
    // 吹き出しの 1 行（336px・23px）に収まらない効き目は句の切れ目で折る（text_width.py で測った）
    // 榎本の報告なので敬語にそろえる（短信の言い切り「減る・強まる・増える」を「ます」の形に・ユーザーの一言 2026-11-27「設備の話さ、敬語に統一。」）
    private static string Polite(string effect) =>
        effect.EndsWith("減る") ? L.F("{0}減ります", effect.Substring(0, effect.Length - 2))
        : effect.EndsWith("強まる") ? L.F("{0}強まります", effect.Substring(0, effect.Length - 3))
        : effect.EndsWith("増える") ? L.F("{0}増えます", effect.Substring(0, effect.Length - 3))
        : effect;

    private static string Neglect(int market, MinorEventKind family, int variant) =>
        L.F("このままですと、\n2四半期のうちに\n自社の{0}。", Polite(NewsBriefs.Effect(family, variant)).Replace("その地域", WorldNames.Market(market))
            .Replace("の加入者が減ります", "の\n加入者が減ります").Replace("遅れつながり", "遅れ\nつながり").Replace("記録とつながり", "記録と\nつながり").Replace("下がり離職", "下がり\n離職").Replace("料金への不満", "料金への\n不満").Replace("つながりへの不満", "つながりへの\n不満"));

    // NewsBriefs.Of と同じ閉期の事象と免許の持ち主を読む。Failure に重大度は無いので規模を断定しない。
    private static void AddNewsScenes(List<Scene> scenes)
    {
        var world = GameRun.ReadWorld;
        if (world == null || GameRun.LastResultPeriod <= 0) return;
        var player = Antitrust.PlayerId(world);
        var reports = new List<string>();
        var auction = false;
        var won = false;
        string winner = null;
        var rulingOrders = NewsBriefs.RulingOrders(GameRun.LastEvents);
        for (int i = 0; i < GameRun.LastEvents.Count; i++)
        {
            var e = GameRun.LastEvents[i];
            string report = null, effect = null;
            switch (e)
            {
                // 裁定の是正命令は段を持たず罰も無いので、「直らなければ制裁金」の場面にしない（新聞の短信だけ）
                case LawEvent.CorrectionOrder _ when rulingOrders.Contains(i):
                    break;
                case MinorEventRaised m when m.Family == MinorEventKind.Failure:
                    report = L.F("前の期、{0}で\n自社の設備が\n故障しました。", WorldNames.Market(m.Market.Value));
                    effect = Neglect(m.Market.Value, m.Family, m.Variant);
                    break;
                case MinorEventRaised m when m.Family == MinorEventKind.RegulatoryInquiry:
                    report = L.F("{0}について、\n当局から照会が\n来ています。", WorldNames.Market(m.Market.Value));
                    effect = Neglect(m.Market.Value, m.Family, m.Variant);
                    break;
                case LawEvent.CorrectionOrder c:
                    foreach (var license in world.Licenses)
                        if (license.Id == c.LicenseId && license.Holder == player)
                        {
                            report = L.T("自社の免許について、\n当局から是正命令が\n出ています。");
                            effect = L.F("猶予の{0}四半期のうちに\n直らなければ、\n制裁金が科されます。", c.GraceTicks);
                        }
                    break;
                // 工事の停止は設備の稟議が通らない理由になるので、新聞を読まずに机へ戻った遊び手にも本社で言う（制裁金と審理は新聞だけ）
                case LawEvent.DeploymentHalted h:
                    foreach (var license in world.Licenses)
                        if (license.Id == h.LicenseId && license.Holder == player)
                        {
                            report = L.T("自社の免許について、\n当局が新しい局の\n工事を止めました。");
                            effect = L.F("{0}四半期のうちに\n直さず違反が重なると、\n免許を失います。", h.CureTicks);
                        }
                    break;
                case AuctionEvent.AuctionResult result:
                    auction = true;
                    won |= result.Company == player;
                    if (result.Company != player) winner = WorldNames.Company(Concentration.SlotOf(world, result.Company));
                    break;
                case AuctionEvent.AuctionUnsold _:
                    auction = true;
                    break;
            }
            if (report != null && !reports.Contains(report))
            {
                reports.Add(report);
                if (effect != null) reports.Add(effect);
            }
        }
        if (reports.Count > 0 && Take(Kind.Incident, GameRun.LastResultPeriod, out var seenIncident))
            scenes.Add(Incident(reports, seenIncident));
        if (auction && Take(Kind.Auction, GameRun.LastResultPeriod, out var seenAuction))
            scenes.Add(Auction(won, winner, seenAuction));
    }

    // 期首に、短信の出来事→人事の発令（板のある最初の 1 人）→上場の申請の順で流す。
    // 人事は承認した四半期の末に着任する（ProposalBridge の内容の欄）ので、発令は期を閉じた後の次の本社で渡す。期ごとに種類ごと 1 回
    public static List<Scene> AfterPeriod()
    {
        var scenes = new List<Scene>();
        AddNewsScenes(scenes);
        foreach (var row in GameRun.ProposalResults)
        {
            if (!row.Executed) continue;
            if (row.AppointeeKey != null && !scenes.Exists(x => x.Kind == Kind.Hire) && HqRoomBuilder.HasRuntimeTag("meeting-person-" + row.AppointeeKey)
                && Take(Kind.Hire, row.PeriodNumber, out var seenHire))
                scenes.Add(Hire(row.AppointeeKey, row.AppointeeName, row.AppointeeDepartment, row.AppointeeExternal, seenHire));
            if (row.IsIpo && GameRun.ReadWorld?.IpoApplyTick.HasValue == true && Take(Kind.Apply, row.PeriodNumber, out var seenApply))
                scenes.Add(Apply(CeremonyText.Exchange, seenApply));
        }
        AddBankScene(scenes);
        return scenes;
    }

    // 銀行の担当の来訪（Core の Misconduct.AfterReview が期の始めに立てる・裏の手と関わりなし・misconduct.md §10）。ほかの知らせの後に置く。
    // 答えずに飛ばしたら何も選ばない（来訪はその期だけ有効）
    private static void AddBankScene(List<Scene> scenes)
    {
        var world = GameRun.ReadWorld;
        if (world == null || world.Misconduct == null) return;
        if (!Carrier.Core.Governance.Misconduct.Options(world).Exists(o => o.Choice == Carrier.Core.Governance.MisconductChoice.BankAccept && o.Enabled)) return;
        // 借りられる枠が残っていない会社には持ちかけない（受けても借入の稟議が書かれない・StarterTemplates の min(不足, Undrawn)・review-bankline の未決 P1）
        var offer = BankOfferCu(world);
        if (offer <= 0) return;
        if (!Take(Kind.VisitBank, GameRun.PeriodNumber, out var seenBank)) return;
        scenes.Add(Visit(Kind.VisitBank, world.Misconduct.BankReason, seenBank, offer));
    }

    // 担当が持ちかける額の目安（Core の Misconduct.BankLoanOffer）。稟議で決まる前なので台詞は「ほどまで」と言う（bank-loan-sales.md・a75c54d0 案 A）
    private static long BankOfferCu(Carrier.Core.Model.WorldState world) => RoundOffer(Carrier.Core.Governance.Misconduct.BankLoanOffer(world).Raw);

    // 表示の単位（万ドル・Money.ShowCu）の上 2 桁に切り捨てる。CU のまま丸めると表示が「917万」「1億833万」と 3 桁になり、四捨五入だと借入の枠を超えた額を言った（review-cap の P2）
    private static long RoundOffer(long cu)
    {
        const long cuPerMan = Money.CuPerDollar * 10_000L;
        long man = cu / cuPerMan;
        if (man <= 0) return 0;
        long unit = 1;
        while (man / unit >= 100) unit *= 10;
        return man / unit * unit * cuPerMan;
    }

    private static void TakeBank(Carrier.Core.Governance.MisconductChoice choice)
    {
        var world = GameRun.World;
        if (world != null) Carrier.Core.Governance.Misconduct.Take(world, choice);
    }

    // 自社が受賞した年度末の号の授与の場面。その号で 1 回（開き直しても繰り返さない）。受賞が無ければ null
    public static Scene AwardScene()
    {
        var won = NewspaperView.SelfAwardsForScene();
        if (won == null || !Take(Kind.Award, GameRun.LastResultPeriod, out var seen)) return null;
        return Award(won.Value.Names, won.Value.PresidentLine, seen);
    }

    // 来客の席の鍵（SeatTable.OutsideKeys・名前と絵はシードから）。営業部長は営業部の執行役員 miyamoto、内部通報を受ける法務は経営企画法務室の室長 seo（役員席 6）
    public const string BankKey = "visit-bank";
    public const string ClientKey = "visit-client";
    public const string SalesHead = "miyamoto";
    private const string LegalHead = "seo";
    // 社内の会計の手（引当金・資産計上・飛ばし）を持ち込むのは財務部長（役員席 5）。オリンパスの飛ばしは経営陣と財務の役員が主導した（ユーザーの答え 13f812c9）
    private const string FinanceHead = "kobayashi";

    // 急な誘いを持ち込む人: 相手の会社が要る手（交換・循環・架空の契約）は取引先、前倒しは営業部長、社内の会計の手は財務部長（13f812c9）
    public static string OfferVisitor(int offerKind) => (Carrier.Core.Governance.MisconductKind)offerKind switch
    {
        Carrier.Core.Governance.MisconductKind.A1Prepone => SalesHead,
        Carrier.Core.Governance.MisconductKind.A2Reserve or Carrier.Core.Governance.MisconductKind.A3Capitalize or Carrier.Core.Governance.MisconductKind.A7LossShift => FinanceHead,
        _ => ClientKey,
    };

    private static Beat Guest(string key, string role, string text) => new Beat(L.F("{0}｜{1}", PersonRoster.NameOf(key), role), text, true);

    // 来客（misconduct.md §2・§8）。来客が社長室に立って 2〜3 言話す。社長の返事は「聞こう」までで、受ける・断るは秘書の会話の選択に任せる（ここでは決めない）。銀行の担当だけは期の始めの場面で、答えを場面の最後に並べる。
    // 台詞は Core にある事実（誰が・何の用か・銀行はきっかけ・取引先は持ち込む手）だけで、額は言わない。
    // detail は銀行なら Misconduct.BankReason（1 格付けが上がった・2 報告の利益が伸びた）、取引先なら Misconduct.OfferKind
    // 急な誘いで取引先が持ち込む手の中身（Core の OfferKind・会計の手だけ・misconduct.md §1 の急な誘い・§4 の表）。手の名前は MisconductDrawer.NameOf と同じ物を言い換える
    private static string OfferLine(int offerKind) => (Carrier.Core.Governance.MisconductKind)offerKind switch
    {
        Carrier.Core.Governance.MisconductKind.A1Prepone => L.T("納める前の来期の\n注文を、今期の\n売上に入れませんか。"),
        Carrier.Core.Governance.MisconductKind.A2Reserve => L.T("積んである引当金を\n取り崩せば、\n今期は利益が出ます。"),
        Carrier.Core.Governance.MisconductKind.A3Capitalize => L.T("今期の費用を\n資産に載せれば、\n利益が残ります。"),
        Carrier.Core.Governance.MisconductKind.A4Swap => L.T("うちと回線容量を\n形だけ交換して、\nお互い売上にしませんか。"),
        Carrier.Core.Governance.MisconductKind.A5Circular => L.T("同じ商品を何社かで\n帳簿の上だけ回せば、\n売上が立ちます。"),
        Carrier.Core.Governance.MisconductKind.A6Fictitious => L.T("うちと形だけの\n法人契約を\n結びませんか。"),
        Carrier.Core.Governance.MisconductKind.A7LossShift => L.T("損失を、外の\nファンドに移せば\n決算に出ません。"),
        _ => L.T("今期の数字を作る、\nある話があります。"),
    };

    public static Scene Visit(Kind kind, int detail, bool skippable, long bankOfferCu = 0)
    {
        switch (kind)
        {
            case Kind.VisitBank:
            {
                var role = PersonRoster.Find(BankKey).Role;
                // 融資の営業: ノルマは口に出さず、決算の良さと保証なしで借りられる額を客の得として持ちかけ、借りるなら持ち帰って稟議にかけると言う。
                // 銀行の中の格付けを客に言う例は見つからなかったので、来たきっかけに関わらず決算の話から入る（虎の巻 bank-loan-sales.md・ユーザーの答え 47ca7f9e・a75c54d0）
                var beats = new List<Beat>
                {
                    Guest(BankKey, role, L.T("先日の決算、\nかなり良くなりましたね。")),
                    Guest(BankKey, role, bankOfferCu > 0 ? L.F("今でしたら、保証協会を\n付けずに当行だけで\n{0}ドルほどまで\nお貸しできそうです。", Money.ShowCu(bankOfferCu)) : L.T("今でしたら、保証協会を\n付けずに当行だけで\nお貸しできそうです。")),
                    Guest(BankKey, role, L.T("お借りいただけるなら、\n持ち帰って稟議に\nかけさせていただきます。")),
                };
                var answers = new List<KeyValuePair<string, System.Action>>
                {
                    new KeyValuePair<string, System.Action>(L.T("稟議にかけてもらう"), () => TakeBank(Carrier.Core.Governance.MisconductChoice.BankAccept)),
                    new KeyValuePair<string, System.Action>(L.T("今は借りない"), () => TakeBank(Carrier.Core.Governance.MisconductChoice.BankDecline)),
                };
                return new Scene(kind, BankKey, beats, skippable, false, answers);
            }
            case Kind.VisitOffer:
            {
                var who = OfferVisitor(detail);
                var role = who == ClientKey ? PersonRoster.Find(ClientKey).Role : who == SalesHead ? L.T("営業部長") : L.T("財務部長");
                var beats = new List<Beat>
                {
                    Guest(who, role, who == ClientKey ? L.T("社長、少しだけ\nお時間を。") : L.T("社長、今期の数字の\nことで、ご相談が。")),
                    Guest(who, role, L.T("表に出せない\n話ですが、今期の\n数字が作れます。")),
                    Guest(who, role, OfferLine(detail)),
                    Me(L.T("…話を聞こう。")),
                };
                return new Scene(kind, who, beats, skippable);
            }
            case Kind.VisitConsult:
            {
                var beats = new List<Beat>
                {
                    Guest(SalesHead, L.T("営業部長"), L.T("社長、今期の売上が\nあと少し\n足りません。")),
                    Guest(SalesHead, L.T("営業部長"), L.T("まだ納めていない\n来期の売上を、今期に\n入れられませんか。")),
                    Me(L.T("…どうするか考える。")),
                };
                return new Scene(kind, SalesHead, beats, skippable);
            }
            default:
            {
                var beats = new List<Beat>
                {
                    Guest(LegalHead, L.T("法務室長"), L.T("社長、法務に\n社員から内部通報が\n届きました。")),
                    Guest(LegalHead, L.T("法務室長"), L.T("どう扱うか、\nご判断ください。")),
                };
                return new Scene(Kind.VisitWhistle, LegalHead, beats, skippable);
            }
        }
    }

    // 撮影の口（debugscene）用の仮の値。Core の値は読まない
    public static Scene Debug(string word)
    {
        switch (word)
        {
            case "hire": return Hire(Mizuno, PersonRoster.NameOf(Mizuno), L.T("営業部"), true, false);
            case "promote": return Hire(Mizuno, PersonRoster.NameOf(Mizuno), string.Empty, false, false);
            case "apply": return Apply(CeremonyText.Exchange, false);
            case "leave": return Leave(GameRun.LabelOf(1));
            case "visit-bank": return Visit(Kind.VisitBank, 1, false);
            case "visit-bank2": return Visit(Kind.VisitBank, 2, false);
            case "visit-offer": return Visit(Kind.VisitOffer, (int)Carrier.Core.Governance.MisconductKind.A5Circular, false);
            case "visit-offer-finance": return Visit(Kind.VisitOffer, (int)Carrier.Core.Governance.MisconductKind.A2Reserve, false);
            case "visit-consult": return Visit(Kind.VisitConsult, 0, false);
            case "visit-whistle": return Visit(Kind.VisitWhistle, 0, false);
            case "award": return Award(new[] { L.T("健康職場優良企業認定") }, L.T("働く人を大事にしてきたのが伝わった。"), false);
            case "incident": return Incident(new[] { L.F("前の期、{0}で\n自社の設備が\n故障しました。", WorldNames.Market(0)), Neglect(0, MinorEventKind.Failure, 0) }, false);
            case "inquiry": return Incident(new[] { L.F("{0}について、\n当局から照会が\n来ています。", WorldNames.Market(0)), Neglect(0, MinorEventKind.RegulatoryInquiry, 0) }, false);
            case "correction": return Incident(new[] { L.T("自社の免許について、\n当局から是正命令が\n出ています。") }, false);
            case "auction-won": return Auction(true, null, false);
            case "auction-lost": return Auction(false, WorldNames.Company(1), false);
            default: return null;
        }
    }

    // 場面を順に流し、全部済んだら done（次の画面）。2 つ目からは前の場面の暗転から入る
    public static void PlayAll(UnityEngine.UIElements.VisualElement host, List<Scene> scenes, int index, System.Action done)
    {
        if (index >= scenes.Count)
        {
            done();
            return;
        }
        HqRoomScene.Play(host, scenes[index], () => PlayAll(host, scenes, index + 1, done), true, scenes[index].Answers);
    }
}
