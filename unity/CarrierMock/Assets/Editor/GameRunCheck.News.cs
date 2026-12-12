using System.Collections.Generic;
using System.Linq;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Carrier.Core.Commands;
using Carrier.Core.TickPipeline;

// 新聞の短信のうち、出来事を作って当てる検査（期を回して起こすと 37 期までかかる物）
public static partial class GameRunCheck
{
    // (z78) 免許の更新の短信: 自社の免許の更新（LicenseRenewed）で一面に更新料つきの短信が 1 件、他社の更新では出ない。
    // 他社の免許の失効では出ず、自社の免許が全部失効した世界（ローミング）では何枚失効しても Rank 0 の失効の短信が 1 件で網を借りる段落つき。題は 16 字以内（20261208-bdcc8a6a の e1）
    private static bool CheckLicenseRenewalNews()
    {
        GameRun.ResetAll();
        GameRun.StartNew(GameRun.Start.Unityroom(SeedA));
        var world = GameRun.World;
        var player = Antitrust.PlayerId(world);
        var own = Enumerable.Range(0, world.Licenses.Count).Where(i => world.Licenses[i].Holder == player).ToList();
        var other = Enumerable.Range(0, world.Licenses.Count).Where(i => world.Licenses[i].Holder != player && LicenseRules.IsActive(world.Licenses[i].Status)).DefaultIfEmpty(-1).First();
        if (own.Count == 0) return Fail("自社の免許が無い");
        if (other < 0) return Fail("他社の免許が無い");
        for (var k = 0; k < own.Count; k++)
        {
            var lic = world.Licenses[own[k]];
            lic.VPubFrozen = new Carrier.Core.Model.Money(1_000_000_000_000L);
            world.Licenses[own[k]] = lic;
        }
        var first = world.Licenses[own[0]];
        var renewed = NewsBriefs.Of(With(world, new LawEvent.LicenseRenewed(first.Id, first.Expiry, first.Tier, 1)), world);
        var hits = renewed.Where(b => b.Title == L.T("自社の電波の免許を更新")).ToList();
        if (hits.Count != 1) return Fail("自社の更新の短信が " + hits.Count + " 件（想定 1）");
        if (hits[0].Title.Length > NewsTitleLimit) return Fail("更新の題が " + hits[0].Title.Length + " 字");
        if (!hits[0].Line.Contains("ドル") || hits[0].Line.Contains("更新料0ドル")) return Fail("更新の行に更新料が無い: " + hits[0].Line);
        var otherLic = world.Licenses[other];
        if (NewsBriefs.Of(With(world, new LawEvent.LicenseRenewed(otherLic.Id, otherLic.Expiry, otherLic.Tier, 1)), world).Any(b => b.Title == L.T("自社の電波の免許を更新")))
            return Fail("他社の更新で自社の更新の短信が出た");

        // 失効は Core が持ち主を消してから知らせるので、持ち主は閉じる前の世界（opening）から引く
        var opening = world.Clone();
        foreach (var i in own.Append(other))
        {
            var lic = world.Licenses[i];
            lic.Status = LicenseStatus.Expired;
            lic.Holder = EntityId.None;
            world.Licenses[i] = lic;
        }
        var events = new List<GameEvent> { new LawEvent.LicenseExpired(otherLic.Id, (int)RenewalDenial.CannotPayFee) };
        if (NewsBriefs.Of(new TickResult(world, events, new List<Rejection>()), world, opening).Any(b => b.Rank == 0))
            return Fail("他社の免許の失効で自社の失効の短信が出た");
        events.AddRange(own.Select(i => (GameEvent)new LawEvent.LicenseExpired(opening.Licenses[i].Id, (int)RenewalDenial.MilestonesUnmet)));
        var expired = NewsBriefs.Of(new TickResult(world, events, new List<Rejection>()), world, opening).Where(b => b.Rank == 0).ToList();
        if (expired.Count != 1) return Fail("失効の短信（Rank 0）が " + expired.Count + " 件（想定 1・自社の免許 " + own.Count + " 枚）");
        if (expired[0].Title.Length > NewsTitleLimit) return Fail("失効の題が " + expired[0].Title.Length + " 字");
        if (expired[0].Paragraphs.Length != 2) return Fail("免許が 0 枚になったのに網を借りる段落が無い");
        GameRun.ResetAll();
        return true;
    }

    // 始まりの免許が満了する期（tick 40・期 1 が tick 4）
    private const int LicenseExpiryPeriod = 37;

    // (z79) 本物の流れでの免許の更新・失効の短信: 関所なしの始め方で稟議を決めずに 40 期まで回し、始まりの免許が満了する期 37 を閉じた後の新聞（GameRun.LastBriefs）に、
    // 自社の更新か失効の短信が 1 件だけ出る（決めない通しでは開設の目標に届かず失効する）。上場して先に終わるシードは次へ（z77 と同じ回し方）
    private static bool CheckLicenseRenewalNewsInRun()
    {
        var titles = new[] { L.T("自社の電波の免許を更新"), L.T("自社の電波の免許が失効") };
        for (var seed = SeedA; seed < SeedA + 5; seed++)
        {
            GameRun.ResetAll();
            GameRun.StartNew(new GameRun.Start(seed, GameRun.UnityroomMaxPeriods, 0, true));
            var shown = new List<(int Period, string Line)>();
            while (GameRun.Phase != GameRun.PhaseKind.Ended)
            {
                var period = GameRun.PeriodNumber;
                var f = GameRun.World.FiscalPlan;
                for (var d = 0; d < f.DirectorTrust.Length; d++) f.DirectorTrust[d] = Fx.FromInt(100);
                if (!HqProposalView.TryClosePeriod()) return Fail("シード " + seed + " の期 " + period + " を閉じられない");
                foreach (var b in GameRun.LastBriefs.Where(b => titles.Contains(b.Title))) shown.Add((period, b.Title + "：" + b.Line));
                if (GameRun.Phase == GameRun.PhaseKind.Ended) break;
                if (GameRun.PendingWorld != null && GameRun.PendingWorld.FiscalPlan.MotionPending)
                {
                    GameRun.ResolveDismissal();
                    if (GameRun.Phase == GameRun.PhaseKind.Ended) break;
                }
                if (GameRun.IsLastTermPeriod) { GameRun.CloseBoardAtTermEnd(); break; }
                if (!GameRun.CanAdvance) return Fail("シード " + seed + " の期 " + period + " の後に次の期へ進めない");
                GameRun.Advance();
            }
            if (GameRun.EndPeriodNumber < LicenseExpiryPeriod) continue;
            if (shown.Count != 1) return Fail("シード " + seed + ": 更新か失効の短信が " + shown.Count + " 件（想定 1）");
            if (shown[0].Line.Contains("更新料0ドル")) return Fail("シード " + seed + ": 更新料が 0: " + shown[0].Line);
            if (shown[0].Period != LicenseExpiryPeriod) return Fail("シード " + seed + ": 短信が期 " + shown[0].Period + "（想定 期 " + LicenseExpiryPeriod + "）");
            _note = "シード " + seed + " の期 " + shown[0].Period + " の新聞: " + shown[0].Line;
            GameRun.ResetAll();
            return true;
        }
        return Fail("5 シードとも満了の期より前に終わった");
    }

    // (z82) 審理と制裁の短信（regulation.md REG-13〜15・§4.5・SanctionLadder・k30 A2）: 審理の公示で「4四半期後に裁定」の短信が 1 件・処分なしの短信・
    // 裁定の是正命令は裁定の短信 1 件だけで「違反」「過料」の字を含まない・制裁金は裁定（Step 0）と段（Step 2）で行が分かれ段は次の重さを言う・
    // 他社の制裁金と工事停止では出ない・自社の工事停止と条件の加重で 1 件ずつ。題は 16 字以内
    private static bool CheckRulingSanctionNews()
    {
        GameRun.ResetAll();
        GameRun.StartNew(GameRun.Start.Unityroom(SeedA));
        var world = GameRun.World;
        var player = Antitrust.PlayerId(world);
        var own = Enumerable.Range(0, world.Licenses.Count).Where(i => world.Licenses[i].Holder == player && LicenseRules.IsActive(world.Licenses[i].Status)).OrderBy(i => world.Licenses[i].Id.Value).ToList();
        var other = Enumerable.Range(0, world.Licenses.Count).Where(i => world.Licenses[i].Holder != player && LicenseRules.IsActive(world.Licenses[i].Status)).DefaultIfEmpty(-1).First();
        if (own.Count == 0 || other < 0) return Fail("自社か他社の免許が無い");
        var mine = world.Licenses[own[0]];
        var theirs = world.Licenses[other];
        int closed = world.Tick.Value - 1;
        var all = new List<NewsBrief>();
        List<NewsBrief> Of(params GameEvent[] es) { var b = NewsBriefs.Of(new TickResult(world, es.ToList(), new List<Rejection>()), world, world); all.AddRange(b); return b; }

        var opened = Of(new LawEvent.RulingOpened(new TickIndex(closed + 4), new TickIndex(closed + 4), RulingKind.Spectrum));
        if (opened.Count != 1 || opened[0].Title != L.T("当局、自社の審理を始める")) return Fail("審理の公示の短信が " + opened.Count + " 件");
        if (opened[0].Line != L.F("{0}四半期後に裁定が出る。見通しは非公表", 4)) return Fail("審理の公示の行: " + opened[0].Line);
        if (Of(new LawEvent.RulingResolved(new EntityId(9999), RulingOutcome.Dismissed)).Count(b => b.Title == L.T("当局の審理、自社は処分なし")) != 1) return Fail("処分なしの短信が無い");

        var order = Of(new LawEvent.CorrectionOrder(mine.Id, LawParams.RulingCorrectionDeadlineTicks), new LawEvent.RulingResolved(new EntityId(9999), RulingOutcome.CorrectionOrder));
        var orders = order.Where(b => b.Title == L.T("当局、自社に是正命令")).ToList();
        if (orders.Count != 1) return Fail("裁定の是正命令の短信が " + orders.Count + " 件（想定 1）");
        if ((orders[0].Line + string.Concat(orders[0].Paragraphs)).Contains("違反") || orders[0].Line.Contains("過料")) return Fail("裁定の是正命令に違反か過料の字: " + orders[0].Line);

        if (LawParams.RulingCorrectionDeadlineTicks != 8) return Fail("是正命令の期限が 8 でない: " + LawParams.RulingCorrectionDeadlineTicks);
        if (!orders[0].Line.Contains("8") || !orders[0].Line.Contains("課徴金") || orders[0].Line.Contains("罰は無い") || string.Concat(orders[0].Paragraphs).Contains("猶予")) return Fail("是正命令の短信が期限 8 と課徴金を言わない: " + orders[0].Line);
        // 期限の課徴金（Step 0・RulingResolved 無し）は期限の物と分かる文・裁定の制裁金（RulingResolved が付く）は従来の文
        var dlFine = Of(new LawEvent.FineImposed(player, mine.Id, new Carrier.Core.Model.Money(1_000_000_000L), 0)).Single(b => b.Title == L.T("当局、自社に制裁金"));
        if (!dlFine.Line.Contains("是正命令の期限")) return Fail("期限の課徴金の行が期限の物と分からない: " + dlFine.Line);
        var rulFine = Of(new LawEvent.FineImposed(player, mine.Id, new Carrier.Core.Model.Money(1_000_000_000L), 0), new LawEvent.RulingResolved(new EntityId(9999), RulingOutcome.Fine)).Single(b => b.Title == L.T("当局、自社に制裁金"));
        if (rulFine.Line.Contains("是正命令の期限")) return Fail("裁定の制裁金が期限の物と書かれた: " + rulFine.Line);
        // AUC-17f の告知（世界に 17f の予告がある）は「追加の 1 枠（自社だけ）」・通常の告知はそのまま
        {
            var scWorld = world.Clone();
            scWorld.SecondChance.Band = 1; scWorld.SecondChance.Gen = 2;
            scWorld.SecondChance.SettleTick = scWorld.Tick.Value + Carrier.Core.Politics.AuctionCalendar.AnnounceLead;
            var ann = new Carrier.Core.Politics.AuctionEvent.AuctionAnnounced(scWorld.Tick, 1, 2, 1, 0, new Carrier.Core.Model.Money(1L), new Carrier.Core.Model.Money(1L), 0, new Carrier.Core.Model.Money(1L), new Carrier.Core.Model.Money(1L));
            var b17 = NewsBriefs.Of(new TickResult(scWorld, new List<GameEvent> { ann }, new List<Rejection>()), scWorld, world).Single(b => b.Title == L.T("周波数オークションを告知"));
            if (!b17.Line.Contains("自社だけ")) return Fail("17f の告知の行が追加の 1 枠と言わない: " + b17.Line);
            var bNorm = NewsBriefs.Of(new TickResult(world, new List<GameEvent> { ann }, new List<Rejection>()), world, world).Single(b => b.Title == L.T("周波数オークションを告知"));
            if (bNorm.Line.Contains("自社だけ")) return Fail("通常の告知が 17f の文: " + bNorm.Line);
        }
        // 是正済み（事象 80）: 自社は 1 件・他社は出ない
        if (Of(new LawEvent.RulingCorrectionCured(new EntityId(9999), mine.Id)).Count(b => b.Title == L.T("当局、自社の是正を確認")) != 1) return Fail("是正済みの短信が無い");
        if (Of(new LawEvent.RulingCorrectionCured(new EntityId(9999), theirs.Id)).Any(b => b.Title == L.T("当局、自社の是正を確認"))) return Fail("他社の是正済みで短信が出た");
        var fine0 = Of(new LawEvent.FineImposed(player, mine.Id, new Carrier.Core.Model.Money(1_000_000_000L), 0)).Single(b => b.Title == L.T("当局、自社に制裁金"));
        var fine2 = Of(new LawEvent.FineImposed(player, mine.Id, new Carrier.Core.Model.Money(1_000_000_000L), 2)).Single(b => b.Title == L.T("当局、自社に制裁金"));
        if (fine0.Line == fine2.Line) return Fail("裁定と段の制裁金の行が同じ: " + fine0.Line);
        if (!string.Concat(fine2.Paragraphs).Contains(L.T("次も直らなければ、制裁金は倍になる。"))) return Fail("段の制裁金が次の重さを言わない");
        if (Of(new LawEvent.FineImposed(theirs.Holder, theirs.Id, new Carrier.Core.Model.Money(1_000_000_000L), 2)).Any(b => b.Title == L.T("当局、自社に制裁金"))) return Fail("他社の制裁金で短信が出た");

        if (Of(new LawEvent.DeploymentHalted(mine.Id, LawParams.DeploymentHaltCureTicks)).Count(b => b.Title == L.T("当局、自社の局の工事を止める")) != 1) return Fail("自社の工事停止の短信が無い");
        if (Of(new LawEvent.DeploymentHalted(theirs.Id, LawParams.DeploymentHaltCureTicks)).Any(b => b.Title == L.T("当局、自社の局の工事を止める"))) return Fail("他社の工事停止で短信が出た");
        // 段の上がった加重は 1 件・段が変わらない加重（既に最上位）は加重の短信を出さず処分なし（k78）
        var raisedWorld = world.Clone();
        var lic = raisedWorld.Licenses[own[0]];
        lic.Tier = mine.Tier + 1;
        raisedWorld.Licenses[own[0]] = lic;
        if (NewsBriefs.Of(new TickResult(raisedWorld, new List<GameEvent> { new LawEvent.ObligationTierRaised(mine.Id, lic.Tier) }, new List<Rejection>()), raisedWorld, world).Count(b => b.Title == L.T("当局、自社の免許の条件を加重")) != 1) return Fail("条件の加重の短信が無い");
        var flat = Of(new LawEvent.ObligationTierRaised(mine.Id, mine.Tier), new LawEvent.RulingResolved(new EntityId(9999), RulingOutcome.ObligationTierRaised));
        if (flat.Any(b => b.Title == L.T("当局、自社の免許の条件を加重")) || flat.Count(b => b.Title == L.T("当局の審理、自社は処分なし")) != 1) return Fail("段が上がらない加重で加重の短信が出た");
        // 是正命令の結果でも CorrectionOrder が続かない（自社の有効な免許が無い）なら是正命令と書かない
        var noOrder = Of(new LawEvent.RulingResolved(new EntityId(9999), RulingOutcome.CorrectionOrder));
        if (noOrder.Any(b => b.Title == L.T("当局、自社に是正命令")) || noOrder.Count(b => b.Title == L.T("当局の審理、自社は処分なし")) != 1) return Fail("是正命令が出ていないのに是正命令の短信が出た");
        // 開いた理由の公開の値（k76・regulation.md §4.5。見通しは出さない REG-15）: 種別ごとに義務の水準と自社の今の値が、短信の 2 段落目と情報の「審理中」の行に出る
        string Pct(long bp) => (bp / 10 / 10m).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        if (RulingEngine.CauseValueOf(world, RulingKind.Access).HasValue) return Fail("網の貸し出しの審理に値が出た");
        var facts = world.Clone();
        foreach (var i in own)
        {
            var fl = facts.Licenses[i];
            fl.Milestones = (Milestone[])fl.Milestones.Clone();
            for (var k = 0; k < fl.Milestones.Length; k++)
            {
                var m = fl.Milestones[k];
                m.Met = true;
                fl.Milestones[k] = m;
            }
            facts.Licenses[i] = fl;
        }
        if (RulingEngine.CauseValueOf(facts, RulingKind.Spectrum).HasValue) return Fail("未達の段が無いのに基地局の整備の値が出た");
        var sl = facts.Licenses[own[0]];
        var sm = sl.Milestones[0];
        sm.Met = false;
        sm.Deadline = facts.Tick;
        sm.TargetCov = Carrier.Core.Model.Fx.One;
        sl.Milestones[0] = sm;
        facts.Licenses[own[0]] = sl;
        var spectrum = RulingEngine.CauseValueOf(facts, RulingKind.Spectrum);
        long spectrumTarget = LicenseRules.MilestoneTargetBp(in sm);
        if (!spectrum.HasValue || spectrum.Value.TargetBp != spectrumTarget || spectrum.Value.NowBp > spectrumTarget) return Fail("基地局の整備の値が未達の段の目標と合わない");
        var spectrumFact = NewsBriefs.RulingFactText(facts, RulingKind.Spectrum);
        if (spectrumFact == null || !spectrumFact.Contains(Pct(spectrumTarget) + "%") || !spectrumFact.Contains(Pct(spectrum.Value.NowBp) + "%")) return Fail("基地局の整備の値の文に目標と今の値が無い: " + spectrumFact);
        var spectrumBrief = NewsBriefs.Of(new TickResult(facts, new List<GameEvent> { new LawEvent.RulingOpened(new TickIndex(closed + 4), new TickIndex(closed + 4), RulingKind.Spectrum) }, new List<Rejection>()), facts, world).Single(b => b.Title == L.T("当局、自社の審理を始める"));
        if (spectrumBrief.Paragraphs.Length != 3 || spectrumBrief.Paragraphs[1] != L.F("開いた理由の公開の値は、{0}。", spectrumFact)) return Fail("審理の公示の 2 段落目が値でない: " + string.Join("|", spectrumBrief.Paragraphs));
        if (opened[0].Paragraphs.Length != 2 && RulingEngine.CauseValueOf(world, RulingKind.Spectrum).HasValue == false) return Fail("値が無いのに審理の公示に段落が足された");
        facts.RulingActive.Add(new RulingCase { Id = new EntityId(9000), SlotTick = facts.Tick + 4, Kind = RulingKind.Spectrum });
        var rulingText = typeof(InfoView).GetMethod("RulingText", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        var spectrumRow = (string)rulingText.Invoke(null, new object[] { facts });
        if (!spectrumRow.Contains(spectrumFact) || spectrumRow.Contains("見通し")) return Fail("情報の審理中の行が値の行でない: " + spectrumRow);
        if (!spectrumRow.Contains("第") || !spectrumRow.Contains("四半期に裁定")) return Fail("情報の審理中の行の期が「年度 第n四半期」の形でない: " + spectrumRow);
        // 目標に届いている（不足 0）なら理由が成り立たないので値を出さない
        var metMilestone = sm;
        metMilestone.TargetCov = Carrier.Core.Model.Fx.Zero;
        sl.Milestones[0] = metMilestone;
        var metFact = NewsBriefs.RulingFactText(facts, RulingKind.Spectrum);
        sl.Milestones[0] = sm;
        if (metFact != null) return Fail("目標に届いているのに基地局の整備の値が出た: " + metFact);

        var usoWorld = world.Clone();
        int usoMarket = Dim.Markets - 1;
        usoWorld.UsoBreachSince[WorldState.IdxCM(0, usoMarket)] = new TickIndex(1);
        usoWorld.Cov[WorldState.IdxCM(0, usoMarket)] = Carrier.Core.Model.Fx.Zero;
        var uso = RulingEngine.CauseValueOf(usoWorld, RulingKind.Uso);
        var usoFact = NewsBriefs.RulingFactText(usoWorld, RulingKind.Uso);
        if (!uso.HasValue || uso.Value.Market != usoMarket || uso.Value.TargetBp != LawParams.UsoMinCoverageBp || usoFact == null || !usoFact.Contains(WorldNames.Market(usoMarket)) || !usoFact.Contains(Pct(LawParams.UsoMinCoverageBp) + "%")) return Fail("エリアの被覆の値が合わない: " + usoFact);
        usoWorld.Cov[WorldState.IdxCM(0, usoMarket)] = LicenseRules.BpToFx(LawParams.UsoMinCoverageBp + 1_000);
        if (RulingEngine.CauseValueOf(usoWorld, RulingKind.Uso).HasValue) return Fail("被覆が足りているのにエリアの被覆の値が出た（品質の条項だけの割り込み）");

        var tariffWorld = world.Clone();
        int seg = PriceCapRules.RegulatedSegment;
        int tariffMarket = Enumerable.Range(0, Dim.Markets).Where(m => PriceCapRules.ReferenceArpu(tariffWorld, m, seg).Raw > 0).DefaultIfEmpty(-1).First();
        if (tariffMarket < 0) return Fail("市場平均の ARPU が出る市場が無い");
        tariffWorld.P[WorldState.IdxCMS(0, tariffMarket, seg)] = new Carrier.Core.Model.Money(PriceCapRules.ReferenceArpu(tariffWorld, tariffMarket, seg).Raw * 3);
        var tariff = RulingEngine.CauseValueOf(tariffWorld, RulingKind.Tariff);
        var tariffFact = NewsBriefs.RulingFactText(tariffWorld, RulingKind.Tariff);
        if (!tariff.HasValue || tariff.Value.TargetBp != LawParams.RulingArpuExcessBp || tariff.Value.NowBp < LawParams.RulingArpuExcessBp || tariffFact == null || !tariffFact.Contains(Pct(LawParams.RulingArpuExcessBp) + "%")) return Fail("料金の値が合わない: " + tariffFact);
        var longTitle = all.FirstOrDefault(b => b.Title.Length > NewsTitleLimit);
        if (longTitle != null) return Fail("題が " + longTitle.Title.Length + " 字: " + longTitle.Title);
        GameRun.ResetAll();
        return true;
    }

    // (z83) 首位の連続の短信（k74）: 首位に立った期・4 と 8 四半期守った期・明け渡した期に Rank 1 の短信が 1 件ずつ。
    // 連続の途中（2・3 期）・unityroom の始め方（ShowcaseTerm あり）・達成の後は出ない。題は 16 字以内
    private static bool CheckLeadStreakNews()
    {
        GameRun.ResetAll();
        GameRun.StartNew(GameRun.Start.Unityroom(SeedA));
        var world = GameRun.World;
        var showcase = world.ShowcaseTerm;
        world.ShowcaseTerm = null;
        string[] titles = { L.T("自社、全国シェアで首位に"), L.F("自社、首位を{0}四半期守る", 4), L.F("自社、首位を{0}四半期守る", 8), L.T("自社、全国シェアの首位を明け渡す") };
        int Count(int prev, int now)
        {
            var opening = world.Clone();
            opening.ShareLeadStreak = prev;
            var next = world.Clone();
            next.ShareLeadStreak = now;
            var b = NewsBriefs.Of(new TickResult(next, new List<GameEvent>(), new List<Rejection>()), next, opening);
            var hit = b.Where(x => titles.Contains(x.Title)).ToList();
            if (hit.Any(x => x.Title.Length > NewsTitleLimit || x.Rank != 1)) return -1;
            return hit.Count;
        }
        if (Count(0, 1) != 1) return Fail("首位に立った期の短信が無い");
        if (Count(3, 4) != 1 || Count(7, 8) != 1) return Fail("4・8 四半期の短信が無い");
        if (Count(5, 0) != 1) return Fail("明け渡した期の短信が無い");
        if (Count(1, 2) != 0 || Count(2, 3) != 0 || Count(0, 0) != 0) return Fail("連続の途中で短信が出た");
        // 勝ちの条件は上場と首位の連続の両方（CampaignJudgment）。上場していない間だけ、行に上場の条件を言う
        string FirstLine(bool listed)
        {
            var opening = world.Clone();
            opening.ShareLeadStreak = 0;
            var next = world.Clone();
            next.ShareLeadStreak = 1;
            next.CompaniesArr[0].Listed = listed;
            return NewsBriefs.Of(new TickResult(next, new List<GameEvent>(), new List<Rejection>()), next, opening).Single(x => x.Title == titles[0]).Line;
        }
        int left = Carrier.Core.Campaign.CampaignJudgment.LeadStreakTargetTicks - 1;
        if (FirstLine(false) != L.F("勝ちは上場が条件。首位はあと{0}四半期", left)) return Fail("上場していないのに首位の短信の行が上場を言わない: " + FirstLine(false));
        if (FirstLine(true) != L.F("勝ちまで、あと{0}四半期", left)) return Fail("上場しているのに首位の短信の行が上場を言う: " + FirstLine(true));
        world.ShowcaseTerm = showcase;
        if (Count(0, 1) != 0) return Fail("unityroom の始め方で首位の短信が出た");
        world.ShowcaseTerm = null;
        world.CampaignAchievedTick = world.Tick;
        if (Count(5, 0) != 0) return Fail("達成の後に首位の短信が出た");
        GameRun.ResetAll();
        return true;
    }

    private static TickResult With(WorldState world, GameEvent e) => new TickResult(world, new List<GameEvent> { e }, new List<Rejection>());

    // (z81) 競りの短信: 同じ帯域で落札があった回の売れ残りは「不成立」と書かず売れ残りの短信（決済で削らない AUC-5 の後に増えた）・落札の無い回は不成立。
    // 自社の資格停止（AUC-8c ③）で Rank 1 の短信が 1 件・他社の停止では出ない。題は 16 字以内
    private static bool CheckAuctionNews()
    {
        GameRun.ResetAll();
        GameRun.StartNew(GameRun.Start.Unityroom(SeedA));
        var world = GameRun.World;
        var player = Antitrust.PlayerId(world);
        var other = new EntityId(player.Value == 1 ? 2 : 1);
        var tick = world.Tick;
        var partial = NewsBriefs.Of(new TickResult(world, new List<GameEvent>
        {
            new Carrier.Core.Politics.AuctionEvent.AuctionResult(tick, 2, PoolKind.Normal, other, new EntityId(9999), new Carrier.Core.Model.Money(1)),
            new Carrier.Core.Politics.AuctionEvent.AuctionUnsold(tick, 2, PoolKind.Normal, 1),
        }, new List<Rejection>()), world);
        if (partial.Any(b => b.Title == L.T("周波数オークションは不成立"))) return Fail("落札のある回を不成立と書いた");
        if (!partial.Any(b => b.Title == L.F("周波数の{0}枠が売れ残り", 1))) return Fail("一部の売れ残りの短信が無い");
        var none = NewsBriefs.Of(With(world, new Carrier.Core.Politics.AuctionEvent.AuctionUnsold(tick, 2, PoolKind.Normal, 3)), world);
        if (!none.Any(b => b.Title == L.T("周波数オークションは不成立"))) return Fail("落札の無い回の不成立の短信が無い");
        var mine = NewsBriefs.Of(With(world, new Carrier.Core.Politics.AuctionEvent.BidderSuspended(player, tick + 20)), world);
        if (mine.Count(b => b.Title == L.T("自社、落札の代金を払えず") && b.Rank == 1) != 1) return Fail("自社の資格停止の短信が 1 件でない");
        if (NewsBriefs.Of(With(world, new Carrier.Core.Politics.AuctionEvent.BidderSuspended(other, tick + 20)), world).Any(b => b.Title == L.T("自社、落札の代金を払えず")))
            return Fail("他社の停止で自社の短信が出た");
        foreach (var b in partial.Concat(none).Concat(mine))
            if (b.Title.Length > 16) return Fail("題が 16 字を超える: " + b.Title);
        GameRun.ResetAll();
        return true;
    }
}

// 創業からの始まり（20261208-0bdcbdf0）
public static partial class GameRunCheck
{
    // (z80) タイトルの「創業から始める」（GameRun.NextStartFounding）で始めると、Core の FoundedTick が 0 以上・自社の加入者 0・期 1 は 1年度・机に稟議が届き、
    // 始めた後は NextStartFounding が戻る。続けて普通に始めると FoundedTick -1・期 1 は 7年度
    private static bool CheckFoundingStart()
    {
        GameRun.ResetAll();
        GameRun.NextStartFounding = true;
        GameRun.StartNew(GameRun.Start.Unityroom(SeedA));
        var world = GameRun.World;
        if (world.FoundedTick < 0) return Fail("創業から始めたのに FoundedTick が " + world.FoundedTick);
        if (GameRun.NextStartFounding) return Fail("始めた後も NextStartFounding が真");
        if (Carrier.Core.Economy.BusinessEconomy.SubscriberTotal(world, 0) != 0) return Fail("創業の会社の加入者が 0 でない");
        if (!GameRun.LabelOf(1).StartsWith("1年度", System.StringComparison.Ordinal)) return Fail("創業の期 1 が " + GameRun.LabelOf(1));
        if (GameRun.FirstTrayNumber == null) return Fail("創業の期 1 の机に稟議が無い");
        var drafted = world.Governance.Proposals.Count;
        // C3: 創業の会社の人は全員 1年度入社（席から作る人・久世）。自動保存を読み直しても同じ
        var joined = FoundingJoinedYears();
        if (joined != null) return Fail("創業の人の入社年度: " + joined);
        var enabledBefore = AutoSave.Enabled;
        AutoSave.Enabled = true;
        try
        {
            AutoSave.Write();
            GameRun.ResetAll();
            if (!AutoSave.TryLoad()) return Fail("創業の自動保存を読めない");
        }
        finally
        {
            AutoSave.Clear();
            AutoSave.Enabled = enabledBefore;
        }
        joined = FoundingJoinedYears();
        if (joined != null) return Fail("読み直した後の創業の人の入社年度: " + joined);
        GameRun.ResetAll();
        GameRun.StartNew(GameRun.Start.Unityroom(SeedA));
        if (GameRun.World.FoundedTick != -1) return Fail("普通に始めたのに FoundedTick が " + GameRun.World.FoundedTick);
        if (!GameRun.LabelOf(1).StartsWith("7年度", System.StringComparison.Ordinal)) return Fail("IPO 直前の期 1 が " + GameRun.LabelOf(1));
        if (PersonRoster.Find("kuze").Joined != "4年度") return Fail("IPO 直前の久世が " + PersonRoster.Find("kuze").Joined);
        // C1: 始める前と用意の途中の「N年度を始めます」は世界でなく始め方から（前の対局の世界が残っていても）
        GameRun.NextStartFounding = true;
        if (GameRun.StartingYear != 1) return Fail("創業を選んだ後の始める前の年度が " + GameRun.StartingYear);
        var stages = GameRun.StartNewStages(GameRun.Start.Unityroom(SeedA)).GetEnumerator();
        stages.MoveNext();
        stages.MoveNext();
        if (GameRun.StartingYear != 1 || GameRun.YearOf(1) != 1) return Fail("創業の用意の途中の年度が " + GameRun.StartingYear + "／" + GameRun.YearOf(1) + "（前の世界は IPO 直前）");
        while (stages.MoveNext()) { }
        if (GameRun.Start.Normal(SeedA).Founding != true) return Fail("通常版の始め方が創業でない");
        _note = "創業の期 1 の稟議 " + drafted + " 件";
        return true;
    }

    // 創業の対局で、席から作る人と久世の入社年度が全員 1年度か。違えば最初の人と年度、同じなら null
    private static string FoundingJoinedYears()
    {
        PersonRoster.Find("kuze");   // 名簿を今の対局で作らせる
        var built = (System.Collections.Generic.Dictionary<string, PersonRoster.Person>)typeof(PersonRoster).GetField("_built", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).GetValue(null);
        if (!built.ContainsKey("kuze")) return "久世が名簿に無い";
        foreach (var pair in built)
        {
            var joined = pair.Value.Joined;
            if (pair.Key == "enomoto" || joined.Length == 0) continue;
            if (joined != "1年度") return pair.Key + " " + joined;
        }
        return null;
    }
}
