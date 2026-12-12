using System.Collections.Generic;
using Carrier.Core.Law;
using Carrier.Core.MinorEvents;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;

// 見えずに進む出来事を期末の新聞の短信にする（判断 20261122-c59d75f5 の問 1・問 3: unityroom 版では応えられない出来事も新聞で知らせる）。
// 出来事は Core が期の締めで出した事象だけから作る。並びは自社に効く順（是正命令・USO・オークション・小粒の事象）
public sealed class NewsBrief
{
    public int Rank;
    public string Title;   // 一面の箱の題（22px・376px に収まる 16 字まで）
    public string Line;    // 一面の箱の 1 行（13px・28 字まで）
    public string[] Paragraphs;
}

public static class NewsBriefs
{
    // 未対応の小粒の事象は 2 期後に作用先へ効く（MinorEventEngine.SweepNeglected・game-design.md §11.2 の「未対応時の作用先」）
    private static readonly string[] FamilyNames = { L.T("設備の故障"), L.T("他社の局地的な値下げ"), L.T("地域の苦情"), L.T("社員の引き抜き"), L.T("当局の照会") };

    // 放置したときに Core が動かす物（MinorEventEffects.ApplyNeglect）
    internal static string Effect(MinorEventKind family, int variant) => (family, variant) switch
    {
        (MinorEventKind.Failure, _) => L.T("その地域の加入者が減る"),
        (MinorEventKind.LocalPriceCut, _) => L.T("その地域の加入者が減る"),
        (MinorEventKind.Complaint, 2) => L.T("料金への不満が強まる"),
        (MinorEventKind.Complaint, 3) => L.T("工事が遅れつながりの不満が増える"),
        (MinorEventKind.Complaint, _) => L.T("つながりへの不満が強まる"),
        (MinorEventKind.Poaching, 2) => L.T("その地域の加入者が減る"),
        (MinorEventKind.Poaching, _) => L.T("賃金の水準が下がり離職が増える"),
        (MinorEventKind.RegulatoryInquiry, 3) => L.T("違反の記録とつながりの不満が増える"),
        _ => L.T("違反の記録が増える"),
    };

    private static long OwnSubscribers(WorldState s, int slot, int market)
    {
        long n = 0;
        for (var seg = 0; seg < Carrier.Core.Model.Dim.Segments; seg++) n += s.SubN[WorldState.IdxCMS(slot, market, seg)];
        return n;
    }

    // opening は期を閉じる前の世界。免許の失効は Core が持ち主を消してから知らせるので、持ち主は閉じる前の世界から引く
    public static List<NewsBrief> Of(TickResult result, WorldState next, WorldState opening = null)
    {
        var briefs = new List<NewsBrief>();
        bool expiryShown = false;
        long years = LawParams.TLic / Carrier.Core.Economy.EconParams.TicksPerYear;
        EntityId player = Antitrust.PlayerId(next);
        var usoMarkets = new List<int>();
        var bidders = new List<string>();
        var soldBands = new List<int>();
        bool playerListed = false;
        bool normal = GameRun.Start.IsNormalEdition;
        int closed = next.Tick.Value - 1;
        // 裁定の是正命令は段を持たないので、制裁の段の是正命令の短信（違反・制裁金と重くなる）でなく裁定の短信だけにする
        var rulingOrders = RulingOrders(result.Events);
        foreach (var e in result.Events)
        {
            switch (e)
            {
                case AuctionEvent.AuctionResult sold:
                    if (!soldBands.Contains(sold.Band)) soldBands.Add(sold.Band);
                    break;
                case LawEvent.UsoBreach b when b.Company == player:
                    if (!usoMarkets.Contains(b.Market)) usoMarkets.Add(b.Market);
                    break;
                // 名簿は入札できる会社（AuctionBidding.IsRegistered・AUC-2）。自社は入札しない（unityroom 版）ので数に入れず、自社だけのときは別の短信にする
                case AuctionEvent.BidderRosterEntry r when r.Company == player:
                    playerListed = true;
                    break;
                case AuctionEvent.BidderRosterEntry r:
                    var name = WorldNames.Company(Concentration.SlotOf(next, r.Company));
                    if (!bidders.Contains(name)) bidders.Add(name);
                    break;
            }
        }
        string usoText = usoMarkets.Count == 0 ? null : string.Join(L.Sep, usoMarkets.ConvertAll(WorldNames.Market));
        for (int i = 0; i < result.Events.Count; i++)
        {
            var e = result.Events[i];
            switch (e)
            {
                case LawEvent.CorrectionOrder _ when rulingOrders.Contains(i):
                    break;
                case LawEvent.CorrectionOrder c when HolderOf(next, c.LicenseId) == player:
                    briefs.Add(new NewsBrief
                    {
                        Rank = 0,
                        Title = L.T("当局、自社に是正命令"),
                        Line = L.F("猶予{0}四半期。直さないと制裁金", c.GraceTicks),
                        Paragraphs = new[]
                        {
                            L.F("通信の当局は、自社の免許の条件に違反があるとして是正命令を出した。{0}", (usoText != null ? L.F("{0}で、カバー率が義務に届いていない。", usoText) : string.Empty)),
                            L.F("猶予の{0}四半期のうちに直らなければ、制裁は制裁金、工事の停止と重くなる。", c.GraceTicks),
                        },
                    });
                    break;
                // 審理の公示（REG-14: 確定の 4 ティック前）。審理は自社の状態で開く（REG-13）ので持ち主を見ない。見通しは出さない（REG-15）
                case LawEvent.RulingOpened o:
                    // 2 段落目は開いた理由の公開の値（義務の水準と自社の今の値・k76）。今その理由が成り立っていなければ段落を足さない
                    var openFact = RulingFactText(next, o.Kind);
                    var openParagraphs = new List<string>
                    {
                        L.F("通信の当局は、自社の{0}について審理を始めた。裁定は{1}四半期後に出る。", RulingKindName(o.Kind), o.ResolveAt.Value - closed),
                        L.T("処分は、処分なし・是正命令・制裁金・免許の条件の加重のどれか。審理の見通しは開示されていない。"),
                    };
                    if (openFact != null) openParagraphs.Insert(1, L.F("開いた理由の公開の値は、{0}。", openFact));
                    briefs.Add(new NewsBrief
                    {
                        Rank = 1,
                        Title = L.T("当局、自社の審理を始める"),
                        Line = L.F("{0}四半期後に裁定が出る。見通しは非公表", o.ResolveAt.Value - closed),
                        Paragraphs = openParagraphs.ToArray(),
                    });
                    break;
                // 結果が続く事象を出さなかった裁定（制裁金 0・自社の有効な免許が無い・段が既に最上位の加重）は、処分なしと同じ扱い（k78）
                case LawEvent.RulingResolved d when d.Outcome == RulingOutcome.Dismissed || !RulingTookEffect(result.Events, i, d, player, opening, next):
                    briefs.Add(new NewsBrief
                    {
                        Rank = 1,
                        Title = L.T("当局の審理、自社は処分なし"),
                        Line = d.Outcome == RulingOutcome.Dismissed ? L.T("審理は棄却され、処分は無かった") : L.T("審理は処分なしで終わった"),
                        Paragraphs = new[] { L.T("通信の当局は、自社への審理を処分なしで終えた。") },
                    });
                    break;
                case LawEvent.RulingResolved d when d.Outcome == RulingOutcome.CorrectionOrder:
                    briefs.Add(new NewsBrief
                    {
                        Rank = 0,
                        Title = L.T("当局、自社に是正命令"),
                        Line = L.F("審理の結果。{0}四半期以内に直さないと課徴金", RulingDeadline(result.Events, i)),
                        Paragraphs = new[] { L.F("通信の当局は、審理の結果、自社に{0}の是正を命じた。期限まで{1}四半期。直さないと課徴金を科す。", RulingKindName(KindOf(opening, d.CaseId)), RulingDeadline(result.Events, i)) },
                    });
                    break;
                // 是正命令の期限に違反が直っていた（Regulation.CorrectionDeadline・k94）。課徴金は無い
                case LawEvent.RulingCorrectionCured c when HolderOf(next, c.LicenseId) == player:
                    briefs.Add(new NewsBrief
                    {
                        Rank = 1,
                        Title = L.T("当局、自社の是正を確認"),
                        Line = L.T("期限までに直ったため課徴金は無い"),
                        Paragraphs = new[] { L.T("通信の当局は、是正命令の期限に自社の違反が直っていることを確かめた。課徴金は科さず、命令は終わった。") },
                    });
                    break;
                // 制裁金: Step 0 は裁定（Regulation.Apply）、それ以外は制裁の段（SanctionLadder・新しい段）
                case LawEvent.FineImposed f when f.Company == player:
                    var amount = Money.ShowCu(f.Amount.Raw);
                    // Step 0 の制裁金は裁定（同じ期に RulingResolved が付く）か是正命令の期限の課徴金（RulingResolved 無し）
                    bool deadlineFine = f.Step == 0 && !HasRulingFine(result.Events);
                    briefs.Add(new NewsBrief
                    {
                        Rank = 0,
                        Title = L.T("当局、自社に制裁金"),
                        Line = f.Step == 0 ? (deadlineFine ? L.F("{0}ドルを払う。是正命令の期限までに直らず", amount) : L.F("{0}ドルを払う。当局の審理の結果", amount)) : L.F("{0}ドルを払う。違反が直らないため", amount),
                        Paragraphs = f.Step == 0
                            ? new[] { deadlineFine ? L.F("是正命令の期限になっても、命じられた違反が直っていなかった。当局は課徴金{0}ドルを科した。現金から払う。", amount) : L.F("通信の当局は、審理の結果、自社に{0}ドルの制裁金を科した。現金から払う。", amount) }
                            : new[] { L.F("免許の条件の違反が直らず、当局は制裁を1段重くし、{0}ドルの制裁金を科した。", amount) + LadderNext(f.Step) },
                    });
                    break;
                case LawEvent.ObligationTierRaised t when HolderOf(next, t.LicenseId) == player && TierRose(opening, next, t.LicenseId):
                    briefs.Add(new NewsBrief
                    {
                        Rank = 0,
                        Title = L.T("当局、自社の免許の条件を加重"),
                        Line = L.T("未達の基地局の開設の目標が上がる"),
                        Paragraphs = new[] { L.T("通信の当局は、審理の結果、自社の免許の基地局の開設の目標を引き上げた。") },
                    });
                    break;
                case LawEvent.DeploymentHalted h when HolderOf(next, h.LicenseId) == player:
                    briefs.Add(new NewsBrief
                    {
                        Rank = 0,
                        Title = L.T("当局、自社の局の工事を止める"),
                        Line = L.F("{0}四半期で直さず違反が重なると免許を失う", h.CureTicks),
                        Paragraphs = new[]
                        {
                            L.T("免許の条件の違反が直らず、当局は自社の新しい基地局の工事を止めた。違反を直すための工事だけは続けられる。"),
                            L.F("{0}四半期のうちに直さず、さらに違反が重なると、免許を失う。オークションの入札と買収の申請もできない。", h.CureTicks),
                        },
                    });
                    break;
                // 通常版は自社も入札の稟議（23 型）で入札できるので、自社が見送ると言い切らない（EA は自社が入札しない作り）
                case AuctionEvent.AuctionAnnounced a when SecondChanceNotice(next, a):
                    briefs.Add(new NewsBrief
                    {
                        Rank = 2,
                        Title = L.T("周波数オークションを告知"),
                        Line = L.T("追加の1枠（自社だけ）・最低価格で買える"),
                        Paragraphs = new[] { L.F("世代{0}の最初の競りで負けた自社に、追加の1枠が告知された。入札できるのは自社だけで、最低価格で買える。", next.SecondChance.Gen + 1) },
                    });
                    break;
                case AuctionEvent.AuctionAnnounced a:
                    briefs.Add(new NewsBrief
                    {
                        Rank = 2,
                        Title = L.T("周波数オークションを告知"),
                        Line = normal ? L.F("新しい帯域{0}枠・名乗りは後の号で", a.LotCount) : L.F("新しい帯域{0}枠・自社は今回見送る", a.LotCount),
                        Paragraphs = new[]
                        {
                            L.F("当局は、新しい帯域{0}枠の周波数オークションを告知した。", a.LotCount),
                            normal ? L.T("入札に名乗りを上げた会社は、後の号で伝える。") : L.T("自社は今回の入札を見送る。入札に名乗りを上げた会社は、後の号で伝える。"),
                        },
                    });
                    break;
                // AUC-8c ③: 自社が落札の代金を払えなかった（保証金の没収・次の通常の競りの決済まで入札できない）。知らせないと入札の稟議が来ない理由が読めない
                case AuctionEvent.BidderSuspended bs when bs.Company == player:
                    briefs.Add(new NewsBrief
                    {
                        Rank = 1,
                        Title = L.T("自社、落札の代金を払えず"),
                        Line = L.T("次の通常の競りが終わるまで入札できない"),
                        Paragraphs = new[] { L.T("自社は落札した周波数の代金を払えず、入札の保証金を没収された。次の通常の周波数オークションが終わるまで、入札に名乗りを上げられない。") },
                    });
                    break;
                case AuctionEvent.AuctionResult w:
                    var winner = WorldNames.Company(Concentration.SlotOf(next, w.Company));
                    briefs.Add(new NewsBrief
                    {
                        Rank = 3,
                        Title = L.F("{0}が周波数を落札", winner),
                        Line = L.T("入札額は公表されない"),
                        Paragraphs = new[] { L.F("周波数オークションの結果が公表され、{0}が新しい帯域の免許を落札した。", winner) },
                    });
                    break;
                // 同じ帯域で落札があった回は一部の売れ残り（有効入札がロットより少ないと全員が R で落札し、余りを繰り越す・AUC-5）。不成立と書かない
                case AuctionEvent.AuctionUnsold u when soldBands.Contains(u.Band):
                    briefs.Add(new NewsBrief
                    {
                        Rank = 3,
                        Title = L.F("周波数の{0}枠が売れ残り", u.CarriedLots),
                        Line = L.F("落札者の無い{0}枠は次へ持ち越し", u.CarriedLots),
                        Paragraphs = new[] { L.F("周波数オークションで落札者の無かった{0}枠は、次のオークションへ持ち越す。", u.CarriedLots) },
                    });
                    break;
                case AuctionEvent.AuctionUnsold u:
                    briefs.Add(new NewsBrief
                    {
                        Rank = 3,
                        Title = L.T("周波数オークションは不成立"),
                        Line = L.F("有効な入札が無く{0}枠は次へ持ち越し", u.CarriedLots),
                        Paragraphs = new[] { L.F("周波数オークションは有効な入札が無く不成立となった。{0}枠は次のオークションへ持ち越す。", u.CarriedLots) },
                    });
                    break;
                // 始まりの免許は 37 期（tick 40）に満了し、自動の更新審査で更新料が現金から出る（LIC-6・LIC-8）。知らせないと現金だけが黙って減る（20261208-bdcc8a6a の e1）
                case LawEvent.LicenseRenewed r when HolderOf(next, r.LicenseId) == player:
                    var fee = Money.ShowCu(LicenseFees.RenewalFee(VPubOf(next, r.LicenseId)).Raw);
                    briefs.Add(new NewsBrief
                    {
                        Rank = 1,
                        Title = L.T("自社の電波の免許を更新"),
                        Line = L.F("更新料{0}ドルを払い、{1}年延長", fee, years),
                        Paragraphs = new[]
                        {
                            L.F("通信の当局は、自社の電波の免許の更新を認めた。有効期間は{0}年延び、次の更新までに新しい基地局の開設の目標が付く。", years),
                            L.F("更新料の{0}ドルは免許の資産に計上し、新しい期間で償却する。", fee),
                        },
                    });
                    break;
                // 自社の免許の失効は 1 件にまとめる。他の免許が残るときは網を借りる段落を出さない（ForcedRoaming は免許が 0 枚のときだけ）
                case LawEvent.LicenseExpired x when !expiryShown && opening != null && HolderOf(opening, x.LicenseId) == player:
                    expiryShown = true;
                    var story = L.F("通信の当局は、自社の電波の免許の更新を認めなかった。{0}。", DenialText(x.Reason));
                    briefs.Add(new NewsBrief
                    {
                        Rank = 0,
                        Title = L.T("自社の電波の免許が失効"),
                        Line = DenialText(x.Reason),
                        Paragraphs = ForcedRoaming.IsRoaming(next, Concentration.SlotOf(next, player))
                            ? new[] { story, L.T("免許の無い間は自社の局を動かせず、他社の網を借りて営業を続ける。借りる料金がかかり、つながりも落ちる。") }
                            : new[] { story },
                    });
                    break;
                case MinorEventRaised m:
                    var market = WorldNames.Market(m.Market.Value);
                    var family = FamilyNames[(int)m.Family];
                    var effect = Effect(m.Family, m.Variant);
                    // 自社の加入者がいない地域では減る加入者がいない（創業の会社に「その地域の加入者が減る」と出た・検収 20261208-0bdcbdf0）
                    if (effect == L.T("その地域の加入者が減る") && OwnSubscribers(next, Concentration.SlotOf(next, player), m.Market.Value) == 0) break;
                    briefs.Add(new NewsBrief
                    {
                        Rank = 4,
                        Title = L.F("{0}で{1}", market, family),
                        Line = L.F("このままだと2四半期のうちに{0}", effect),
                        Paragraphs = new[] { L.F("{0}で{1}があった。このままだと2四半期のうちに{2}。", market, family, effect) },
                    });
                    break;
            }
        }
        if (usoText != null && !briefs.Exists(b => b.Rank == 0))
            briefs.Add(new NewsBrief
            {
                Rank = 1,
                Title = L.T("自社、カバー率が義務に届かず"),
                Line = L.F("{0}でカバー率が義務に届かない", usoText),
                Paragraphs = new[] { L.F("{0}で、カバー率が義務に届いていない。続くと当局の是正命令が出る。", usoText) },
            });
        if (bidders.Count > 0)
            briefs.Add(new NewsBrief
            {
                Rank = 3,
                Title = L.F("オークションに{0}社", bidders.Count),
                Line = L.F("{0}が名乗り", (bidders.Count <= 3 ? string.Join(L.Sep, bidders) : L.F("{0}・{1}ほか{2}社", bidders[0], bidders[1], (bidders.Count - 2)))),   // 4 社以上は 376px に入らない
                Paragraphs = new[]
                {
                    !normal ? L.F("周波数オークションの入札者が公表された。{0}の{1}社で、入札額は公表されない。自社は今回見送った。", string.Join(L.Sep, bidders), bidders.Count)
                    : playerListed ? L.F("周波数オークションの入札の資格者が公表された。{0}の{1}社と自社で、入札額は公表されない。", string.Join(L.Sep, bidders), bidders.Count)
                    : L.F("周波数オークションの入札者が公表された。{0}の{1}社で、入札額は公表されない。", string.Join(L.Sep, bidders), bidders.Count),
                },
            });
        if (bidders.Count == 0 && playerListed)
            briefs.Add(new NewsBrief
            {
                Rank = 3,
                Title = L.T("オークションの資格は自社だけ"),
                Line = L.T("他社は同じ世代の免許を持ち名乗れない"),
                Paragraphs = new[]
                {
                    normal ? L.T("周波数オークションの入札の資格者が公表された。他社は同じ世代の免許をすでに持つため名乗れず、資格があるのは自社だけだった。自社が入札しなければ、枠は次へ持ち越す。")
                    : L.T("周波数オークションの入札の資格者が公表された。他社は同じ世代の免許をすでに持つため名乗れず、資格があるのは自社だけだった。自社は今回見送るため、入札が無ければ枠は次へ持ち越す。"),
                },
            });
        // 倒産の予告（資金が尽きた 1 期目・次の期も尽きたままなら倒産・fullgame-flow.md の倒産）
        if (Carrier.Core.Economy.BusinessEconomy.PlayerBankruptcyWarned(next))
            briefs.Add(new NewsBrief
            {
                Rank = 1,
                Title = L.T("自社の資金が尽きる"),
                Line = L.T("次の期も尽きたままなら倒産"),
                Paragraphs = new[] { L.T("自社の資金が尽き、借入枠を全部使っても足りない。水野財務部長は「次の期も資金が尽きたままなら倒産です」と告げた。") },
            });
        AddLeadStreak(briefs, next, opening);
        AddMisconduct(briefs, next);
        briefs.Sort((x, y) => x.Rank.CompareTo(y.Rank));
        return briefs;
    }

    // 勝ちまでの途中のご褒美（FR-113 の首位の連続 #151・桜井さんレビュー 12/10 の §3「小さな喜びの間隔を短く」）: 首位に立った期・4 と 8 四半期守った期・明け渡した期。
    // 勝ちの条件が首位の連続なのは期の上限の無い始め方だけ（unityroom 版は上場で終える）。達成の後は出さない
    private static void AddLeadStreak(List<NewsBrief> briefs, WorldState next, WorldState opening)
    {
        if (opening == null || next.ShowcaseTermEnabled || next.CampaignAchievedTick.HasValue) return;
        int target = Carrier.Core.Campaign.CampaignJudgment.LeadStreakTargetTicks;
        int prev = opening.ShareLeadStreak, now = next.ShareLeadStreak;
        // 勝ちの条件は上場と首位の連続の両方（CampaignJudgment）。上場していない間は、その条件を言う
        bool listed = Carrier.Core.Campaign.CampaignJudgment.Fr113Condition2Listed(next);
        if (now == 1 && prev == 0)
            briefs.Add(new NewsBrief
            {
                Rank = 1, Title = L.T("自社、全国シェアで首位に"), Line = listed ? L.F("勝ちまで、あと{0}四半期", target - now) : L.F("勝ちは上場が条件。首位はあと{0}四半期", target - now),
                Paragraphs = new[] { listed ? L.F("自社の全国シェアが、他社のすべてを上回った。この首位を{0}四半期続ければ勝ち。", target) : L.F("自社の全国シェアが、他社のすべてを上回った。この首位を{0}四半期続け、上場していれば勝ち。", target) },
            });
        else if ((now == 4 || now == 8) && prev == now - 1)
            briefs.Add(new NewsBrief
            {
                Rank = 1, Title = L.F("自社、首位を{0}四半期守る", now), Line = listed ? L.F("勝ちまで、あと{0}四半期", target - now) : L.F("勝ちは上場が条件。首位はあと{0}四半期", target - now),
                Paragraphs = new[] { listed ? L.F("自社は全国シェアの首位を{0}四半期続けている。あと{1}四半期で勝ち。", now, target - now) : L.F("自社は全国シェアの首位を{0}四半期続けている。あと{1}四半期続け、上場していれば勝ち。", now, target - now) },
            });
        else if (now == 0 && prev > 0)
            briefs.Add(new NewsBrief
            {
                Rank = 1, Title = L.T("自社、全国シェアの首位を明け渡す"), Line = L.T("首位の連続は途切れ、最初から数え直し"),
                Paragraphs = new[] { listed ? L.F("自社の全国シェアが他社に並ばれるか抜かれ、{0}四半期続いた首位は途切れた。勝ちには、また首位を{1}四半期続ける。", prev, target) : L.F("自社の全国シェアが他社に並ばれるか抜かれ、{0}四半期続いた首位は途切れた。勝ちには、また首位を{1}四半期続け、上場している必要がある。", prev, target) },
            });
    }

    // 裏の手の発覚（docs/governance/misconduct.md §3・§7・§10。ルールの賞の取り消しは賞と一緒に通常版）。閉じた期（next の 1 つ前）に Core が記録した物だけ。
    // 罰の段は Core の重大度（Misconduct.Severity）から読む。実例の処分は虎の巻 ethics-*.md（根拠は docs/showcase/rationale.md の「裏の手の新聞の短信」）
    private static void AddMisconduct(List<NewsBrief> briefs, WorldState next)
    {
        var m = next.Misconduct;
        if (m == null) return;
        int closed = next.Tick.Value - 1;
        bool motion = next.FiscalPlan.MotionPending && next.FiscalPlan.MotionReason == AnnualReview.ReasonScandal;
        foreach (var e in m.Events)
        {
            // 接待そのものが表に出た（Core は信任と世間の目を下げ、接待の効きを消している・根拠は rationale.md の「体制を変える」の行・2021 年の NTT の総務省幹部への接待）
            if (e.Tick == closed && e.Code == MisconductEventCode.Entertained)
                briefs.Add(new NewsBrief
                {
                    Rank = 1, Title = L.T("自社、担当者への接待が発覚"), Line = L.T("取締役の信任が下がり、世間の目が厳しい"),
                    Paragraphs = new[] { L.T("自社が、監査法人と当局の担当者を接待していたことが分かった。"), L.T("取締役の信任は下がり、世間の目も厳しくなった。接待の効き目はなくなった。") },
                });
            if (e.Tick != closed || e.Code != MisconductEventCode.Detected) continue;
            var kind = (MisconductKind)e.Arg;
            MisconductScheme scheme = SchemeOf(m, kind, closed);
            // 手の表の変種（misconduct.md §12）は手の名で書く。社長の手は「社長の指示で」、部下の出来事は「社長が見逃していた」
            var name = scheme == null ? null : MisconductHandText.Of(scheme.Variant)?.Label;
            MisconductFact fact;
            if (name != null)
                fact = scheme.Incident
                    ? new MisconductFact(L.T("自社、社員の不正の見逃しが発覚"), L.F("「{0}」を社長が止めずにいた", name), L.F("自社の社員の「{0}」を、社長が知りながら止めていなかったことが分かった。", name))
                    : new MisconductFact(L.T("自社、不正な手が発覚"), L.F("「{0}」が表に出た", name), L.F("自社が、社長の指示で「{0}」の手を使っていたことが分かった。", name));
            else if (!Facts.TryGetValue(kind, out fact)) continue;
            int severity = scheme == null ? 0 : Misconduct.Severity(scheme);
            bool high = severity >= MisconductParams.HighFrom, mid = severity >= MisconductParams.MidFrom;
            var paragraphs = new List<string> { fact.Story, PenaltyText(kind, mid, high, e.Value > 0) };
            if (scheme != null && scheme.WipedRecords) paragraphs.Add(L.T("記録を消していたことも分かり、罰は重くなった。"));
            if (scheme != null && scheme.SilencedReporter) paragraphs.Add(L.T("通報した社員を異動させていたことも分かった。"));
            if (high && motion) paragraphs.Add(L.T("取締役会に、社長の解職の議案が出る。"));
            briefs.Add(new NewsBrief { Rank = 0, Title = fact.Title, Line = high && motion ? L.T("取締役会に社長の解職の議案が出る") : fact.Line, Paragraphs = paragraphs.ToArray() });
        }
        // 重大の発覚で上場の株が特設注意になった期（SpecialAlertTick は発覚の期）
        if (m.SpecialAlertTick == closed && next.ListedSince.HasValue && !next.ShowcaseTermEnabled)   // unityroom 版は上場した期に勝ちで終わるので特設注意の後が無い（misconduct.md §10）
            briefs.Add(new NewsBrief { Rank = 1, Title = L.T("自社株、特設注意に"), Line = L.T("改善の期間が付き、再発すれば廃止へ"),
                Paragraphs = new[] { L.T("重大な不正の発覚を受け、取引所は自社の株を特設注意の銘柄に指定した。"), L.T("改善の期間は4四半期。そのうちに重大な不正が再び出れば、上場廃止の対象になる。") } });
    }

    private static MisconductScheme SchemeOf(MisconductState m, MisconductKind kind, int closed)
    {
        foreach (var x in m.Schemes)
            if (x.Kind == kind && x.DetectedTick == closed) return x;
        return null;
    }

    // 罰の文は Core が当てる物だけを言う（返金・制裁金・過去の決算の訂正と年度計画の見直し・信任の低下・D2 の制裁の段）
    private static string PenaltyText(MisconductKind kind, bool mid, bool high, bool paid)
    {
        // 部下の抜き取りは会社が被害者なので返金も制裁金も無く、見逃した責任だけが問われる（Misconduct.Detect の罰は得に対する割合で 0）
        if (kind == MisconductKind.X1Embezzle)
            return mid ? L.T("見逃していた責任を問われ、取締役の信任が下がった。") : L.T("会社は流れ出たお金を取り戻せないまま、管理の甘さを問われた。");
        if (kind == MisconductKind.D1QualityReport || kind == MisconductKind.D2Uncertified)
            return L.F("当局は違反を記録し、自社の免許の制裁の段を引き上げた。{0}{1}", (paid ? L.T("制裁金も払う。") : string.Empty), (mid ? L.T("取締役の信任も下がった。") : string.Empty));
        // 残業（C2）と費用の削り（K2）の得は浮かせた人件費なので、返すのでなく払い直す（Misconduct の K2 の Gain は人件費の割合）
        string lead = Misconduct.IsAccounting(kind) ? L.T("過去の決算を訂正する。")
            : kind == MisconductKind.C2Overtime || kind == MisconductKind.K2CostCut ? L.T("浮かせた人件費を払い直す。") : L.T("受け取った額を返す。");
        if (high) return L.F("{0}重い制裁金を払い、{1}", lead, (Misconduct.IsAccounting(kind) ? L.T("年度計画の判定も遡って見直す。") : L.T("取締役の信任も大きく下がった。")));
        if (mid) return L.F("{0}制裁金を払い、取締役の信任も下がった。", lead);
        return L.F("{0}新聞は社会面で大きく伝えた。", lead);
    }

    private readonly struct MisconductFact
    {
        public readonly string Title, Line, Story;
        public MisconductFact(string title, string line, string story) { Title = title; Line = line; Story = story; }
    }

    // 題は 16 字まで（376px・22px 太字）、行は 28 字まで（376px・13px）。実例は虎の巻（会計・通信・販売）の事実を一般の言い方にした物
    private static readonly Dictionary<MisconductKind, MisconductFact> Facts = new Dictionary<MisconductKind, MisconductFact>
    {
        [MisconductKind.A1Prepone] = new MisconductFact(L.T("自社、売上の前倒し計上が発覚"), L.T("過去の決算を訂正し、計画の判定を見直す"),
            L.T("自社が次の期の売上を前の期に入れて報告していたことが分かった。")),
        [MisconductKind.A2Reserve] = new MisconductFact(L.T("自社、引当金の取り崩しが発覚"), L.T("積んだ引当金を戻して利益を均していた"),
            L.T("自社が積み立てた引当金を少しずつ戻し、利益を均して報告していたことが分かった。")),
        [MisconductKind.A3Capitalize] = new MisconductFact(L.T("自社、費用の資産計上が発覚"), L.T("費用を設備に付け替え、利益を大きく見せた"),
            L.T("自社が回線費・保守費を設備の資産に付け替え、営業利益を大きく見せていたことが分かった。")),
        [MisconductKind.A4Swap] = new MisconductFact(L.T("自社、回線容量の交換取引が発覚"), L.T("他社と容量を売り合い、売上を載せていた"),
            L.T("自社が他社と回線の容量を互いに売り合い、実態のない売上を一括で載せていたことが分かった。")),
        [MisconductKind.A5Circular] = new MisconductFact(L.T("自社、循環取引が発覚"), L.T("取引先と同じ商品を回し、売上を立てた"),
            L.T("自社が取引先の数社と同じ商品を回し、売上を立てていたことが分かった。決裁の限度の下に切って、気づかれにくくしていた。")),
        [MisconductKind.A6Fictitious] = new MisconductFact(L.T("自社、架空の売上計上が発覚"), L.T("存在しない法人契約を載せていた"),
            L.T("自社が存在しない法人契約を売上に載せ、偽の請求書まで作っていたことが分かった。")),
        [MisconductKind.A7LossShift] = new MisconductFact(L.T("自社、損失の飛ばしが発覚"), L.T("含み損を連結外のファンドへ移していた"),
            L.T("自社が含み損のある設備・投資を、連結の外のファンドに帳簿の値で買わせていたことが分かった。")),
        [MisconductKind.B1Bundling] = new MisconductFact(L.T("自社、付属の無断契約が発覚"), L.T("受け取った額を返し、制裁金を払う"),
            L.T("自社の販売店が、契約に頼まれていない付属サービスを付けていたことが分かった。")),
        [MisconductKind.B2HighPlan] = new MisconductFact(L.T("自社、高齢者への強い勧誘が発覚"), L.T("店頭で高額プランを強く勧めていた"),
            L.T("自社の販売店が、店頭で高齢の客に高額プランと端末を強く勧めていたことが分かった。")),
        [MisconductKind.B3Cramming] = new MisconductFact(L.T("自社、身に覚えのない課金が発覚"), L.T("提携先の課金を請求に混ぜていた"),
            L.T("自社が、第三者の有料サービスの課金を客の請求に混ぜ、手数料を取っていたことが分かった。")),
        [MisconductKind.B4Location] = new MisconductFact(L.T("自社、位置情報の外販が発覚"), L.T("加入者の位置情報を業者に売っていた"),
            L.T("自社が、加入者の位置情報をデータの業者に売っていたことが分かった。")),
        [MisconductKind.B5CapExceed] = new MisconductFact(L.T("自社、値引き上限の超過が発覚"), L.T("代理店に上限を超えた値引きをさせていた"),
            L.T("自社が、端末の値引きの上限を超える販売を、代理店にさせていたことが分かった。総務省が指導する。")),
        [MisconductKind.C1Harassment] = new MisconductFact(L.T("自社、追い込みの指示が発覚"), L.T("未達の部下を追い込ませた指示が表に"),
            L.T("自社の部長が、社長の指示で未達の部下を追い込んでいたことが、社員の声から明らかになった。部署の士気は大きく落ちている。")),
        [MisconductKind.C2Overtime] = new MisconductFact(L.T("自社、残業の過少申告が発覚"), L.T("未払いの残業代を払い、是正する"),
            L.T("自社が、残業の申告を上限の手前に抑えさせていたことが分かった。")),
        [MisconductKind.D1QualityReport] = new MisconductFact(L.T("自社、開設報告の水増しが発覚"), L.T("当局が違反を記録し、制裁を引き上げ"),
            L.T("自社が当局に出す基地局の開設の進み具合の報告を、水増ししていたことが分かった。")),
        [MisconductKind.D2Uncertified] = new MisconductFact(L.T("自社、認証前の無線機の販売が発覚"), L.T("認証の手続きを待たずに売っていた"),
            L.T("自社が認証の手続きを待たず、仕様の違う無線機を売り、局を開いていたことが分かった。電波法に違反する。")),
    };

    // 更新を認めない理由（Licensing.RenewalDenial。申請の窓の外は満了の審査では起きない）
    private static string DenialText(int reason) => (RenewalDenial)reason switch
    {
        RenewalDenial.MilestonesUnmet => L.T("基地局の開設の目標に届かなかった"),
        RenewalDenial.RecentSanction => L.T("重い制裁を受けてから日が浅い"),
        RenewalDenial.CannotPayFee => L.T("更新料を払う現金が足りなかった"),
        _ => L.T("更新の条件を満たさなかった"),
    };

    // 更新料は更新のときに固定した V_pub から求める（LicenseFees.Renew が VPubFrozen に書く）
    private static Carrier.Core.Model.Money VPubOf(WorldState s, EntityId licenseId)
    {
        foreach (var l in s.Licenses)
            if (l.Id == licenseId) return l.VPubFrozen;
        return Carrier.Core.Model.Money.Zero;
    }

    // 審理の種別の呼び名（RulingKind・REG-13 の開く条件の順。Conduct はロビイングの発覚で、1.0 では開かない・DEFER(D-138)）
    internal static string RulingKindName(RulingKind kind) => kind switch
    {
        RulingKind.Spectrum => L.T("基地局の整備"),
        RulingKind.Uso => L.T("エリアの被覆"),
        RulingKind.Tariff => L.T("料金"),
        RulingKind.Access => L.T("網の貸し出し"),
        _ => L.T("ロビー活動"),
    };

    // 審理を開いた理由の公開の値（regulation.md §4.5・REG-15 の外。見通しは出さない）。小数 1 桁の切り捨て・整数のときは小数なし（四捨五入だと義務に届かないのに届いて見える）。
    // 今その理由が成り立っていなければ null
    public static string RulingFactText(WorldState world, RulingKind kind)
    {
        var v = RulingEngine.CauseValueOf(world, kind);
        if (!v.HasValue) return null;
        var c = v.Value;
        string now = PercentText(c.NowBp), target = PercentText(c.TargetBp);
        switch (kind)
        {
            case RulingKind.Spectrum:
                // 目標に届いている（不足 0）なら理由が成り立たないので出さない。開局の段以外は免許の世代以上の局で数える（設備の頁の人口カバー率とは別の数）
                if (c.NowBp >= c.TargetBp) return null;
                return c.Opening ? L.F("最低の市場の被覆{0}%／義務{1}%", now, target) : L.F("第{0}世代以上の局の被覆{1}%／義務{2}%", SpectrumGen(world) + 1, now, target);
            case RulingKind.Uso:
                return L.F("{0}の被覆{1}%／最低{2}%", WorldNames.Market(c.Market), now, target);
            case RulingKind.Tariff:
                return L.F("料金は市場平均の最大{0}%／目安{1}%", now, target);
            default:
                return null;
        }
    }

    // CauseValueOf（Spectrum）が選ぶ免許の世代の添字（期限の過ぎた未達の段がある自社の最初の有効な免許）
    private static int SpectrumGen(WorldState world)
    {
        var player = Carrier.Core.Law.Antitrust.PlayerId(world);
        foreach (var l in world.Licenses)
        {
            if (l.Holder != player || l.Status != LicenseStatus.Active || l.Milestones == null) continue;
            foreach (var ms in l.Milestones)
                if (!ms.Met && ms.Deadline.Value <= world.Tick.Value) return l.Gen;
        }
        return 0;
    }

    private static string PercentText(long bp)
    {
        var tenths = bp / 10;
        var whole = (tenths / 10).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return tenths % 10 == 0 ? whole : whole + "." + (tenths % 10).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    // 確定した審理の種別。案件は確定の期に除かれるので、閉じる前の世界から引く（渡されないときは REG-13 の最初の条件の種別）
    private static RulingKind KindOf(WorldState opening, EntityId caseId)
    {
        if (opening != null)
            foreach (var c in opening.RulingActive)
                if (c.Id == caseId) return c.Kind;
        return RulingKind.Spectrum;
    }

    // 是正命令の期限（直前の CorrectionOrder.GraceTicks）。無ければ Core の定数
    private static int RulingDeadline(IReadOnlyList<Carrier.Core.Commands.GameEvent> events, int at)
        => at > 0 && events[at - 1] is LawEvent.CorrectionOrder o ? o.GraceTicks : LawParams.RulingCorrectionDeadlineTicks;

    private static bool HasRulingFine(IReadOnlyList<Carrier.Core.Commands.GameEvent> events)
    {
        foreach (var e in events) if (e is LawEvent.RulingResolved r && r.Outcome == RulingOutcome.Fine) return true;
        return false;
    }

    // 告知が AUC-17f の追加の 1 枚か（17f の窓は通常の告知より前に終わり重ならない）
    private static bool SecondChanceNotice(WorldState next, AuctionEvent.AuctionAnnounced a)
        => AuctionSecondChance.StageAt(next) == AuctionStage.Announce && next.SecondChance.Band == a.Band;

    // 制裁の段の次の重さ（SanctionLadder: 2 制裁金 → 3 制裁金の加重 → 4 新しい局の工事の停止）
    private static string LadderNext(int step) => step switch
    {
        2 => L.T("次も直らなければ、制裁金は倍になる。"),
        3 => L.T("次も直らなければ、新しい局の工事が止まる。"),
        _ => string.Empty,
    };

    // 裁定が帰結を出したか（Regulation.Apply: 是正命令は直前に CorrectionOrder、制裁金は Step 0 の FineImposed、加重は段の上がった ObligationTierRaised）
    private static bool RulingTookEffect(IReadOnlyList<Carrier.Core.Commands.GameEvent> events, int at, LawEvent.RulingResolved d, EntityId player, WorldState opening, WorldState next)
    {
        switch (d.Outcome)
        {
            case RulingOutcome.CorrectionOrder:
                return at > 0 && events[at - 1] is LawEvent.CorrectionOrder;
            case RulingOutcome.Fine:
                foreach (var e in events)
                    if (e is LawEvent.FineImposed f && f.Company == player && f.Step == 0) return true;
                return false;
            case RulingOutcome.ObligationTierRaised:
                foreach (var e in events)
                    if (e is LawEvent.ObligationTierRaised t && HolderOf(next, t.LicenseId) == player && TierRose(opening, next, t.LicenseId)) return true;
                return false;
            default:
                return true;
        }
    }

    // 加重で段が上がったか。段が既に最上位でも Core は事象を出すので、閉じる前と比べる（閉じる前の世界が無いときは上がったとみなす）
    private static bool TierRose(WorldState opening, WorldState next, EntityId licenseId)
    {
        if (opening == null) return true;
        int before = -1, after = -1;
        foreach (var l in opening.Licenses) if (l.Id == licenseId) before = l.Tier;
        foreach (var l in next.Licenses) if (l.Id == licenseId) after = l.Tier;
        return after > before;
    }

    // 裁定の是正命令の添字: Regulation.Apply は CorrectionOrder を出した直後に RulingResolved(CorrectionOrder) を出す（世界の状態に依らず並びで見分ける）
    internal static HashSet<int> RulingOrders(IReadOnlyList<Carrier.Core.Commands.GameEvent> events)
    {
        var found = new HashSet<int>();
        for (int i = 1; i < events.Count; i++)
            if (events[i] is LawEvent.RulingResolved r && r.Outcome == RulingOutcome.CorrectionOrder && events[i - 1] is LawEvent.CorrectionOrder)
                found.Add(i - 1);
        return found;
    }

    private static EntityId HolderOf(WorldState s, EntityId licenseId)
    {
        foreach (var l in s.Licenses)
            if (l.Id == licenseId) return l.Holder;
        return default;
    }
}
