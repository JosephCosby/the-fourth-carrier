using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

// 紙面の組みと操作。値は INewspaperSource から受ける（本編の入力元は NewspaperView.MainSource.cs）。
public sealed partial class NewspaperView
{
    private const int PageTurnMilliseconds = 200;
    private const int ReaderOpenMilliseconds = 200;
    private const int ReaderCloseMilliseconds = 200;
    private const int RootMilliseconds = 200;
    private const int BarMilliseconds = 200;
    private const int StampMilliseconds = 200;
    private const int RevealMilliseconds = 200;
    // 入力元の比較棒は旧い欄幅 360px を基準にした割合。実際の幅は案内の有無で変わるため、描画時に親の幅へ掛ける。
    private const float ComparisonSourceSpan = 360f;
    // 本編の新聞の頁数（統計の頁を含む）。序章の表紙は INewspaperSource.PageCount の 1 を使う
    private const int PaperPageCount = 2;

    private readonly INewspaperSource _source;
    private readonly Action _openNext;
    private readonly VisualElement _root;
    private VisualElement _pageHost;
    private VisualElement _currentPage;
    private Button _primaryAction;
    private Button _nextPage;
    private VisualElement _presidentLine;
    private VisualElement _header;
    private VisualElement _reader;
    private VisualElement _readerPaper;
    private BoardView _board;
    private int _page;
    private MotionFlag _turning;
    private MotionFlag _readerClosing;
    private MotionFlag _rootClosing;
    private StatisticsFace _statisticsFace;

    internal enum ArticleKind { Result, AfterDecision, Remaining, Election, Briefs }

    private enum StatisticsFace { Statistics, Goals, Process }

    private static readonly string[] FaceNames = { L.T("統計"), L.T("目標と実績"), L.T("経緯") };

    internal sealed class ArticleStory
    {
        public readonly string Title;
        public readonly string Position;
        public readonly string[] Paragraphs;
        public readonly string[] Facts;

        public ArticleStory(string title, string position, string[] paragraphs, string[] facts)
        {
            Title = title;
            Position = position;
            Paragraphs = paragraphs;
            Facts = facts;
        }
    }

    internal sealed class Expense
    {
        public readonly string Number;
        public readonly string Name;
        public readonly string Judgment;
        // 扱いの字（未決は残りの言い方で出す）
        public readonly string Word;
        public readonly string Version;
        public readonly string Requested;
        public readonly string Spent;
        public readonly string Reserved;
        public readonly float RequestedAmount;
        public readonly float SpentAmount;
        public readonly bool Inflow;
        public readonly bool Ipo;

        public Expense(string number, string name, string judgment, string version, string requested, string spent, string reserved,
            float requestedAmount, float spentAmount, bool inflow, bool ipo, string word)
        {
            Inflow = inflow;
            Ipo = ipo;
            Number = number;
            Name = name;
            Judgment = judgment;
            Word = word;
            Version = version;
            Requested = requested;
            Spent = spent;
            Reserved = reserved;
            RequestedAmount = requestedAmount;
            SpentAmount = spentAmount;
        }
    }

    internal sealed class Comparison
    {
        public readonly string Icon;
        public readonly float BasisWidth;
        public readonly float CurrentWidth;
        public readonly string Delta;
        public readonly string DeltaClass;
        public readonly string Values;
        public readonly bool MissingPrevious;

        public Comparison(string icon, float basisWidth, float currentWidth, string values, string delta, string deltaClass,
            bool missingPrevious = false)
        {
            Values = values;
            Icon = icon;
            BasisWidth = basisWidth;
            CurrentWidth = currentWidth;
            Delta = delta;
            DeltaClass = deltaClass;
            MissingPrevious = missingPrevious;
        }
    }

    private sealed class RelativeBarTarget
    {
        public readonly float Ratio;

        public RelativeBarTarget(float sourceWidth)
        {
            Ratio = sourceWidth / ComparisonSourceSpan;
        }
    }

    private static readonly string[] ComparisonRowNames = { L.T("現金"), L.T("加入者"), L.T("今四半期の確保済み"), L.T("確保済み") };

    private static string Amount(float amount)
    {
        return (Mathf.Abs(amount) < 0.05f ? 0f : amount).ToString("0.0", CultureInfo.InvariantCulture);
    }

    private static string SignedAmount(float amount)
    {
        if (Mathf.Abs(amount) < 0.05f) return Amount(0f);
        return amount > 0f ? L.F("＋{0}", Amount(amount)) : "−" + Amount(-amount);
    }

    // 旧い億の差を表示の符号つきで出す（差は表示の 0.1 に丸めた項どうしで取った値を渡す。0 は符号なし）
    private static string SignedMoney(float legacyOku)
    {
        var magnitude = Money.Show(Mathf.Abs(legacyOku));
        if (magnitude == "0") return magnitude;
        return legacyOku > 0f ? L.F("＋{0}", magnitude) : "−" + magnitude;
    }

    // 確保済みの増減（億ドルの小数 1 桁・ユーザーの答え 58597ec2「確保済みは億ドルのまま」）
    internal static string SignedOku(float legacyOku)
    {
        var magnitude = Money.ShowOkuFine(Mathf.Abs(legacyOku));
        if (magnitude == Money.ZeroOkuFine) return magnitude;
        return legacyOku > 0f ? L.F("＋{0}", magnitude) : "−" + magnitude;
    }

    // 差 0 は薄い字、そのほかは良し悪しで塗る（現金・加入者は増えが良い。確保済みは良し悪しを決めず本文の色）
    internal static string DeltaClass(float delta, bool? higherIsBetter) =>
        delta == 0f ? "newspaper__delta--flat" : higherIsBetter.HasValue ? Delta.ClassOf(Delta.Judge(delta, higherIsBetter.Value)) : string.Empty;

    public VisualElement Root => _root;

    public NewspaperView() : this(new MainSource(), null)
    {
    }

    // 入力元と「取締役会へ進む」の移動を外から渡す。移動が null のときは本編の取締役会へ進む
    internal NewspaperView(INewspaperSource source, Action openNext)
    {
        _source = source;
        _openNext = openNext ?? new Action(OpenBoard);
        _root = Box("newspaper");
        // 地は社内の画面と同じ白樺の木目（ユーザーの v40 の指摘・地の色は USS の surface-ground）
        WoodGrain.Apply(_root);
        ScreenTag.Mark(_root, 22, "記録（過去の新聞）");
        _root.name = "newspaperView";
        BuildChrome();
        ShowPage(0);
        _root.schedule.Execute(AnimateRootOpen).StartingIn(1);
    }

    public void BeginClose()
    {
        if (_rootClosing) return;
        _rootClosing = true;
        _root.experimental.animation.Start(0f, 1f, RootMilliseconds, (element, progress) =>
        {
            element.style.opacity = 1f - progress;
            element.style.translate = new Translate(0f, -48f * progress);
        });
    }

    private void AnimateRootOpen()
    {
        _rootClosing = false;
        _root.style.opacity = 0f;
        _root.style.translate = new Translate(0f, -48f);
        _root.experimental.animation.Start(0f, 1f, RootMilliseconds, (element, progress) =>
        {
            element.style.opacity = progress;
            element.style.translate = new Translate(0f, -48f * (1f - progress));
        }).OnCompleted(() =>
        {
            _root.style.opacity = StyleKeyword.Null;
            _root.style.translate = StyleKeyword.Null;
        });
    }

    private void BuildChrome()
    {
        _header = AppHeader.BuildSpecial("record", string.Empty, null, _source.HeaderTitle, _source.HeaderStatus);
        _root.Add(_header);

        _pageHost = Box("newspaper__page-host");
        _root.Add(_pageHost);

        var footer = Box("newspaper__footer");
        _presidentLine = President.Line(string.Empty);
        _presidentLine.style.left = 10;
        _presidentLine.style.top = 0;
        footer.Add(_presidentLine);
        // 次の面への入口が紙の右端の細い「›」だけだと気づかれない（20261202-5c23c528 の B22）。下の帯にも置く。最後の面では出さない
        _nextPage = Button(L.T("次の面へ ›"), () => SwitchPage(_page + 1), "newspaper__next-page");
        footer.Add(_nextPage);
        _primaryAction = Button(string.Empty, PrimaryAction, "newspaper__primary-action");
        footer.Add(_primaryAction);
        _root.Add(footer);
    }

    private void PrimaryAction()
    {
        if (_readerClosing) return;
        // 進めない理由があるときは紙の中で言い、進めない（序章の「結果の記事を開いてください」・本編は null）
        var refusal = _source.ProceedRefusal();
        if (refusal != null)
        {
            President.SetLine(_presidentLine, refusal);
            return;
        }
        DismissReader();
        _openNext();
    }

    // 取締役会から戻った紙を、同じ紙面の状態のまま出し直す（序章の取締役会からの「新聞を読み直す」）
    internal void Reopen() => AnimateRootOpen();

    private void DismissReader()
    {
        if (_reader == null) return;
        _reader.RemoveFromHierarchy();
        _reader = null;
        _readerPaper = null;
    }

    private void SwitchPage(int page)
    {
        if (page == _page || _turning || _readerClosing) return;
        DismissReader();
        _turning = true;
        var outgoing = _currentPage;
        _page = page;
        RefreshChrome();

        var incoming = BuildPage(page);
        _pageHost.Add(incoming);
        Reveal(incoming);
        Turn(incoming, 1f, 0f);
        incoming.experimental.animation.Start(0f, 1f, PageTurnMilliseconds, (element, progress) =>
        {
            Turn(element, 1f - progress, progress);
            if (outgoing.parent == _pageHost) Turn(outgoing, -progress, 1f - progress);
        }).OnCompleted(() =>
        {
            ClearTurn(incoming);
            if (outgoing.parent == _pageHost) _pageHost.Remove(outgoing);
            _currentPage = incoming;
            _turning = false;
        });
    }

    private static void Turn(VisualElement paper, float offset, float opacity)
    {
        paper.style.translate = new Translate(132f * offset, 0f);
        paper.style.rotate = new Rotate(3f * offset);
        paper.style.opacity = opacity;
    }

    private static void ClearTurn(VisualElement paper)
    {
        paper.style.translate = StyleKeyword.Null;
        paper.style.rotate = StyleKeyword.Null;
        paper.style.opacity = StyleKeyword.Null;
    }

    private void ShowPage(int page)
    {
        _page = page;
        _currentPage = BuildPage(page);
        _pageHost.Add(_currentPage);
        RefreshChrome();
        Reveal(_currentPage);
    }

    // 序章の案内の一言（今の一手）。入ると社長の欄の字になり、ページが替わっても同じ字を出す（本編は null）
    private string _prologueLine;
    // 序章の表紙の記事（札の番号）と、記事の箱。札を押すと箱の中身だけ替える。-1 は未設定（最初の札を出す）
    private int _articleIndex = -1;
    private VisualElement _articleBox;

    internal void SetPrologueLine(string text)
    {
        _prologueLine = text;
        if (_presidentLine != null) President.SetLine(_presidentLine, text ?? string.Empty);
    }

    private void RefreshChrome()
    {
        _primaryAction.text = L.T("取締役会へ進む");
        _primaryAction.style.display = StyleKeyword.Null;
        var hasNext = _page < _source.PageCount - 1;
        _nextPage.style.display = hasNext ? DisplayStyle.Flex : DisplayStyle.None;
        _primaryAction.EnableInClassList("newspaper__primary-action--after-next", hasNext);
        var line = _prologueLine ?? (_page == 0 ? L.T("紙の右の端を押すと、続きが読める。") : _page == AwardPage ? AwardPresidentLine() : L.T("気になる稟議は、行を押して中身を見よう。"));
        President.SetLine(_presidentLine, line);
        _presidentLine.style.display = DisplayStyle.Flex;
    }

    private VisualElement BuildPage(int page)
    {
        var pageRoot = Box("newspaper__page");
        pageRoot.Add(Box("newspaper__paper-shadow"));

        var paper = Box("newspaper__paper");
        paper.AddToClassList(page == 0 ? "newspaper__paper--front" : "newspaper__paper--statistics");
        paper.Add(BuildMasthead());
        var statistics = page == 1 ? BuildStatistics() : null;
        paper.Add(page == 0 ? BuildFront() : page == AwardPage ? BuildAwardsFace() : statistics);
        if (statistics != null) paper.Add(BuildFaceSwitch(statistics));
        AddPaperNavigation(paper, page);
        pageRoot.Add(paper);
        return pageRoot;
    }

    private void AddPaperNavigation(VisualElement paper, int page)
    {
        AddPaperEdge(paper, page, -1);
        AddPaperEdge(paper, page, 1);
        // 1 頁の紙（序章の表紙）は頁の数を出さない
        if (_source.PageCount > 1) paper.Add(Text((page + 1) + " / " + _source.PageCount, "newspaper__paper-page-count"));
    }

    private void AddPaperEdge(VisualElement paper, int page, int direction)
    {
        var canTurn = direction < 0 ? page > 0 : page < _source.PageCount - 1;
        if (!canTurn) return;
        var side = direction < 0 ? "previous" : "next";
        for (var index = 0; index < 3; index++)
        {
            var sheet = Box("newspaper__paper-edge-sheet newspaper__paper-edge-sheet--" + side + " newspaper__paper-edge-sheet--" + index);
            sheet.pickingMode = PickingMode.Ignore;
            paper.Add(sheet);
        }
        var edge = Button(string.Empty, () => SwitchPage(page + direction), "newspaper__paper-edge newspaper__paper-edge--" + side);
        var tab = Text(direction < 0 ? "‹" : "›", "newspaper__paper-edge-tab");
        tab.pickingMode = PickingMode.Ignore;
        edge.Add(tab);
        paper.Add(edge);
    }

    private VisualElement BuildMasthead()
    {
        var masthead = Box("newspaper__masthead");
        masthead.AddToClassList("newspaper__reveal");
        var seal = Box("newspaper__issue-seal");
        // 号の番号は絵に焼かず字で重ねる（54 点の 215・PL 裁定 fable-k54）
        if (_source.IssueNumber > 0) seal.Add(Text(_source.IssueNumber.ToString(), "newspaper__issue-number"));
        masthead.Add(seal);
        masthead.Add(Text(_source.Masthead, "newspaper__period"));
        masthead.Add(Text(L.T("四半期報"), "newspaper__masthead-title-word"));
        return masthead;
    }

    private VisualElement BuildFront()
    {
        var front = Box("newspaper__front");
        var data = _source.Front();
        // 指標の帯があるときは、見出しの帯・指標・札を帯の 4 行の式が入る寸法に置く（USS の newspaper__front--metrics）
        front.EnableInClassList("newspaper__front--metrics", !data.HideMetrics);

        if (data.ElectionTitle != null) front.Add(ElectionBox(data));
        else
        {
            var photo = Box("newspaper__hero-photo");
            photo.pickingMode = PickingMode.Ignore;
            photo.AddToClassList(data.HeroGrowth ? "newspaper__hero-photo--growth" : "newspaper__hero-photo--flat");
            photo.AddToClassList("newspaper__reveal");
            front.Add(photo);
        }

        var copy = Box("newspaper__hero-copy");
        copy.AddToClassList("newspaper__reveal");
        copy.EnableInClassList("newspaper__hero-copy--above-metrics", !data.HideMetrics);
        // 年度末の号は小見出しを年度の判定にする（太字の墨）
        if (data.Verdict != null) copy.Add(Text(data.Verdict, "newspaper__hero-kicker newspaper__hero-kicker--verdict"));
        else if (!data.HideKicker) copy.Add(Text(L.T("今四半期の会社全体の変化"), "newspaper__hero-kicker"));
        // 1 行に収まらず「増」だけが 2 行目に落ちた（ビルド 106）。禁則が無いので読点の後で手で折る
        copy.Add(Text(data.Headline, "newspaper__headline"));
        // 自社が受賞した年度末の号は判定の字の右に小さな札（goal-system §3.2 の 1）
        // 判定の字と別の押せる札に見せ、押すと三面へ送る（ui-policy.md 原則 1 のシグニファイア）
        foreach (var band in data.AwardBands ?? Array.Empty<string>())
        {
            var label = Text(band, "newspaper__award-band");
            label.AddManipulator(new Clickable(() => SwitchPage(AwardPage)));
            copy.Add(label);
        }
        // 序章は成長の欄の場所に札の記事（見出しと本文）を出す。本編は加入者の棒
        if (data.ArticleInPlace)
        {
            if (_articleIndex < 0) _articleIndex = data.InPlaceDefault;
            copy.Add(InPlaceArticle());
        }
        else copy.Add(SubscriberBars(data));
        copy.Add(Button(L.T("内訳を見る"), () => OpenArticle(ArticleKind.Result, data.ArticleInPlace ? _articleIndex : 0), "newspaper__detail newspaper__hero-detail"));
        front.Add(copy);

        var metrics = Box("newspaper__metrics");
        metrics.AddToClassList("newspaper__reveal");
        metrics.Add(Text(L.T("今四半期の数字"), "newspaper__metrics-title"));
        metrics.Add(Text(data.CashEquation, "newspaper__cash-equation"));
        metrics.Add(Metric("cash", Money.Show(data.Cash), L.T("ドル"), null, null, false, L.T("四半期末の現金")));
        // 承認額と今期の払いの差を名前で示す。設備は発注の期に 50%・次 30%・その次 20% を払う（AuctionBidding.cs:27-28・見比べ ab297）
        var spendName = L.T("今四半期の支払い（稟議分）");
        metrics.Add(Metric("spend", Money.Show(data.ProposalPaid), L.T("ドル"), null, null, false, spendName));
        // 現金・支払いの札と同じ万の書き方（億の小数 2 桁で「0.00 億ドル」と出て並びの単位がそろわなかった・20261208-a2443c5c k3）
        metrics.Add(Metric("reserve", Money.Show(data.Reserved), L.T("ドル"), null, null, true, L.T("確保済み（今四半期分は解除）")));
        if (!data.HideMetrics) front.Add(metrics);

        var judgments = Box("newspaper__judgments");
        judgments.AddToClassList("newspaper__reveal");
        for (var index = 0; index < data.Stamps.Length; index++) judgments.Add(JudgmentStamp(data.Stamps[index], index, data.ArticleInPlace));
        judgments.Add(Text(data.JudgmentsTitle, "newspaper__judgments-title"));
        judgments.Add(Text(data.ArticleInPlace ? L.T("項目を押すと記事が替わる") : L.T("項目を押して記事を読む ›"), "newspaper__judgments-note"));
        front.Add(judgments);
        if (data.VoiceLine != null) front.Add(Text(data.VoiceLine, "newspaper__voice newspaper__reveal"));

        return front;
    }

    // 選挙か短信のあった号の一面の記事（写真の枠と同じ場所・大きさ）。押すと全文（選挙は得票率・政権で変わる率の前後、短信は今期の動きの全部）
    private Button ElectionBox(NewspaperFront data)
    {
        var box = Button(() => OpenArticle(data.TopKind), "newspaper__election newspaper__reveal");
        var title = Text(data.ElectionTitle, "newspaper__election-title");
        title.pickingMode = PickingMode.Ignore;
        box.Add(title);
        foreach (var line in data.ElectionLines)
        {
            var body = Text(line, "newspaper__election-body");
            body.pickingMode = PickingMode.Ignore;
            box.Add(body);
        }
        var more = Text(L.T("記事を読む ›"), "newspaper__election-more");
        more.pickingMode = PickingMode.Ignore;
        box.Add(more);
        return box;
    }

    private static VisualElement SubscriberBars(NewspaperFront data)
    {
        var bars = Box("newspaper__subscriber-bars");
        bars.Add(Box("newspaper__subscriber-baseline"));
        var previous = data.SubscribersBefore;
        var current = data.Subscribers;
        // 物差しは 689 万人で 35px。加入者がそれを超えたら大きい方を 35px にする（棒の枠は 44px で、固定の物差しでは 1,000 万人で見出しに重なる）
        var scale = Mathf.Max(689f, Mathf.Max(previous, current));
        bars.Add(SubscriberBar("newspaper__subscriber-bar newspaper__subscriber-bar--previous", previous, scale));
        bars.Add(SubscriberBar("newspaper__subscriber-bar newspaper__subscriber-bar--current", current, scale));
        var delta = current - previous;
        if (Mathf.Abs(delta) >= 0.05f)
        {
            var arrow = Box("newspaper__subscriber-arrow");
            arrow.pickingMode = PickingMode.Ignore;
            if (delta < 0f) arrow.style.rotate = new Rotate(180f);
            bars.Add(arrow);
        }
        bars.Add(BarCaption(L.T("前Q"), Amount(previous), 2f));
        bars.Add(BarCaption(L.T("今Q"), Amount(current), 50f));
        bars.Add(Text(L.T("加入者（万人）"), "newspaper__bar-unit"));
        var percentage = previous == 0f ? 0f : delta / previous * 100f;
        var difference = L.F("前Q比 {0}％", SignedAmount(percentage));
        // 加入者は増えが良い。表示が 0.0 なら塗らない
        bars.Add(Delta.Toned(Text(difference, ("newspaper__bar-diff " + (Mathf.Abs(percentage) < 0.05f ? string.Empty : Delta.ClassOf(Delta.Judge(percentage, true)))).TrimEnd())));
        if (data.EffectLine != null)
        {
            // 塗るのは承認の効果の値だけ。括弧の「承認しなければ」の増減は向きが逆のことがあり、同じ色だと符号と色が食い違って見えた
            var effect = Box("newspaper__bar-effect");
            effect.pickingMode = PickingMode.Ignore;
            effect.Add(Delta.Toned(Text(data.EffectLine, ("newspaper__bar-effect-value " + Delta.ClassOf(data.EffectJudgement)).TrimEnd())));
            if (data.EffectNote != null) effect.Add(Text(data.EffectNote, "newspaper__bar-effect-note"));
            bars.Add(effect);
        }
        return bars;
    }

    private static VisualElement SubscriberBar(string classNames, float amount, float scale)
    {
        var bar = AnimatedBar(classNames, 32f);
        var maximumHeight = 35f;
        bar.style.height = Mathf.Max(0f, amount) / scale * maximumHeight;
        return bar;
    }

    private static VisualElement BarCaption(string period, string value, float left)
    {
        var caption = Box("newspaper__bar-caption");
        caption.style.left = left;
        caption.Add(Text(period, "newspaper__bar-caption-text"));
        if (value != null) caption.Add(Text(value, "newspaper__bar-caption-text"));
        return caption;
    }

    private static VisualElement Metric(string icon, string value, string unit, string change, string changeClass, bool last, string name)
    {
        var metric = Box("newspaper__metric");
        if (last) metric.AddToClassList("newspaper__metric--last");

        var iconElement = Box("newspaper__metric-icon newspaper__metric-icon--" + icon);
        iconElement.pickingMode = PickingMode.Ignore;
        metric.Add(iconElement);

        var valueLine = Box("newspaper__metric-value-line");
        // ドルは言語の語順で値の前か後ろに付ける（en は「$1.2B」で後ろの単位は空）
        if (unit == L.T("ドル"))
        {
            var (before, after) = Units.DollarParts();
            value = before + value;
            unit = after.Trim();
        }
        valueLine.Add(Text(value, "newspaper__metric-value"));
        valueLine.Add(Text(unit, "newspaper__metric-unit"));
        metric.Add(valueLine);
        if (change != null) metric.Add(Text(change, "newspaper__metric-change " + changeClass));
        metric.Add(Text(name, "newspaper__metric-name"));
        return metric;
    }

    private Button JudgmentStamp(NewspaperStamp data, int index, bool inPlace)
    {
        var judgment = JudgmentClass(data.Judgment);
        var unit = Button(() => { if (inPlace) ShowArticle(index); else OpenArticle(data.Kind, index); }, "newspaper__stamp-unit newspaper__stamp-unit--" + index);
        var stamp = Box("newspaper__stamp newspaper__judgment--" + judgment + " newspaper__stamp--" + index);
        stamp.pickingMode = PickingMode.Ignore;
        stamp.AddToClassList("newspaper__animated-stamp");
        unit.Add(stamp);
        var label = Text(data.Word, "newspaper__stamp-label");
        label.pickingMode = PickingMode.Ignore;
        unit.Add(label);
        var legacyName = data.FullLabel
            ? Text(Terms.Convert(data.Label), "newspaper__stamp-word newspaper__stamp-word--normal " + Terms.NoConvertClass)
            : StampName(data.Label, "newspaper__stamp-word newspaper__stamp-word--normal");
        legacyName.pickingMode = PickingMode.Ignore;
        unit.Add(legacyName);
        return unit;
    }

    // 序章の表紙の記事（見出しと本文）。札を押すと中身だけ替わり、読み物の窓は開かない
    private VisualElement InPlaceArticle()
    {
        _articleBox = Box("newspaper__inplace");
        _articleBox.pickingMode = PickingMode.Ignore;
        FillInPlaceArticle();
        return _articleBox;
    }

    private void ShowArticle(int index)
    {
        if (_articleBox == null) return;
        _articleIndex = index;
        FillInPlaceArticle();
    }

    private void FillInPlaceArticle()
    {
        _articleBox.Clear();
        var story = _source.Article(ArticleKind.Result, _articleIndex);
        _articleBox.Add(Text(story.Title, "newspaper__inplace-title"));
        foreach (var line in story.Paragraphs) _articleBox.Add(Text(line, "newspaper__inplace-body"));
    }

    // 札の名前は箱（案内中 111px・案内の後 80px）の実幅で 2 行に分ける。Terms は NoConvertClass で止め、言葉はここで当てる（MeetingController.LateUpdate が字を置き換え直すため）
    private static Label StampName(string value, string classNames)
    {
        var label = Text(Terms.Convert(value), classNames + " " + Terms.NoConvertClass);
        var fitted = 0f;
        label.RegisterCallback<GeometryChangedEvent>(_ =>
        {
            var width = label.contentRect.width;
            if (width <= 0f || Mathf.Abs(width - fitted) < 0.5f) return;
            fitted = width;
            label.text = StampNameLines(value, width);
        });
        return label;
    }

    // 3 行まで。各行は幅に入る最後の「の」「・」の後に寄せ、無ければ「の」の前、それも無ければ幅いっぱいで折る。3 行目に入らない分は末尾を「…」で切る
    // WrapLines は余裕 1.15 倍で測るので、実幅（12px の字は 12px）で収まる分まで使えるよう幅を 1.1 倍して渡す
    private static string StampNameLines(string value, float width)
    {
        var fit = width * StampWrapSlack;
        var rest = Terms.Convert(value);
        var lines = new List<string>();
        while (true)
        {
            var wrapped = HqProposalView.WrapLines(rest, fit);
            if (wrapped.Count == 1) { lines.Add(rest); break; }
            if (lines.Count == StampNameMaxLines - 1) { lines.Add(FitWithEllipsis(rest, fit)); break; }
            // 助詞で折るのは、残りが残りの行に入るときだけ（入らなければ幅いっぱいで折って、3 行目の「…」を避ける）
            var cut = BreakAtParticle(rest, wrapped[0].Length);
            if (cut > 0 && HqProposalView.WrapLines(rest.Substring(cut).TrimStart(), fit).Count > StampNameMaxLines - lines.Count - 1) cut = 0;
            if (cut == 0) cut = wrapped[0].Length;
            lines.Add(rest.Substring(0, cut).TrimEnd());
            rest = rest.Substring(cut).TrimStart();
        }
        return string.Join("\n", lines);
    }

    // 幅に入る字数 limit のうち、最後の「の」「・」の直後の位置（無ければ「の」の直前）。無ければ 0
    private static int BreakAtParticle(string text, int limit)
    {
        for (var i = limit; i > 0; i--)
            if (text[i - 1] == 'の' || text[i - 1] == '・') return i;
        for (var i = limit; i > 0; i--)
            if (text[i] == 'の') return i;
        return 0;
    }

    private const int StampNameMaxLines = 3;
    private const float StampWrapSlack = 1.1f;

    private static string FitWithEllipsis(string text, float width)
    {
        var line = HqProposalView.WrapLines(text, width)[0];
        while (line.Length > 1 && HqProposalView.WrapLines(line + "…", width).Count > 1) line = line.Substring(0, line.Length - 1);
        return line + "…";
    }

    private static string JudgmentClass(string judgment)
    {
        return GameRun.JudgmentKey(judgment) switch
        {
            "承認" => "approved",
            "却下" => "rejected",
            _ => "held"
        };
    }

    private VisualElement BuildStatistics()
    {
        var statistics = Box("newspaper__statistics");
        FillStatistics(statistics);
        return statistics;
    }

    private void FillStatistics(VisualElement statistics)
    {
        statistics.Clear();
        switch (_statisticsFace)
        {
            case StatisticsFace.Goals:
                statistics.Add(BuildGoalFace());
                break;
            case StatisticsFace.Process:
                statistics.Add(BuildProcessFace());
                break;
            default:
                var data = _source.Statistics();
                statistics.Add(BuildComparison(data));
                if (!data.HideExpenses) statistics.Add(BuildExpenseVisuals(data));
                break;
        }
    }

    // 根拠: fullgame-flow.md H3p2（「統計」と「目標と実績」の面切替）・H3p4（経緯を二面の面内に置く。S03 では四面）・docs/ui/screens/S03-newspaper.md 二面（面内切替）・docs/ui/components/C09-newspaper-frame.md（現在の面を文字・下線・背景で示す）
    private VisualElement BuildFaceSwitch(VisualElement statistics)
    {
        var bar = Box("newspaper__face-switch");
        var buttons = new Button[FaceNames.Length];
        for (var i = 0; i < FaceNames.Length; i++)
        {
            var face = (StatisticsFace)i;
            buttons[i] = Button(FaceNames[i], () => ShowStatisticsFace(statistics, face, buttons), "newspaper__face");
            buttons[i].EnableInClassList("newspaper__face--selected", face == _statisticsFace);
            buttons[i].EnableInClassList("newspaper__face--gap", i > 0);
            bar.Add(buttons[i]);
        }
        return bar;
    }

    private void ShowStatisticsFace(VisualElement statistics, StatisticsFace face, Button[] buttons)
    {
        if (_turning || _readerClosing) return;
        _statisticsFace = face;
        FillStatistics(statistics);
        for (var i = 0; i < buttons.Length; i++) buttons[i].EnableInClassList("newspaper__face--selected", i == (int)face);
        Reveal(statistics);
    }

    // 根拠: fullgame-flow.md H3p2（当初目標・現在目標・実績・外因・評価済み損失の見開き）・docs/ui/screens/S03-newspaper.md 二面・目標と実績（3行。目標は未設定、外因は未取得、評価済み損失は未評価、加入者は当期総数のみ）・docs/ui/components/C09-newspaper-frame.md 状態（値が未取得・成果が未観測）
    private VisualElement BuildGoalFace()
    {
        var goals = _source.Goals();
        var face = Box("newspaper__goal-face newspaper__reveal");
        // 行は年度計画の柱だけ（Core に値のある物）。値の無い項目・列（外因・評価済み損失・応対能力）は出さない（見本の「未設定・未取得」の行を並べていた・ur87 の最終確認の洗い出し）
        // 列の幅は text_width（14px）で測った最長の字に余裕をつけて決めた: 項目 98・評価時点 103・基準 108・目標 136（「…万ドル以上」）・今の値 108・達成度 135（「100%（達成見込み）」）
        var weights = new[] { 120f, 128f, 128f, 160f, 128f, 168f };
        var valueLabel = goals.Midterm ? goals.Verdict == null ? L.T("見込み") : L.T("実績") : L.T("今の値");
        // 今の値と目標が並ぶ表で「71%」と出すと今の値÷目標の割合に見えて合わなかった（20261202-5c23c528 の B24・人も意味が分からなかった）。割合でない判定の点と書く。計算は書かない
        face.Add(FaceRow(new[] { L.T("項目"), L.T("評価時点"), L.T("基準"), L.T("目標"), valueLabel, L.T("判定の点") }, weights, true));
        foreach (var pillar in goals.Pillars)
        {
            // 判定の済んだ年度の号は「見込み」を外す（達成見込み→達成・未達見込み→未達）
            var state = L.T(goals.Verdict != null ? pillar.State.Replace("見込み", string.Empty) : pillar.State);
            var achievement = pillar.Achievement.Length > 0 ? L.F("{0}点（{1}）", pillar.Achievement, state) : "—";
            face.Add(FaceRow(new[] { pillar.Label.Replace("目標", string.Empty) + " " + pillar.Name, goals.PeriodLabel, pillar.With(pillar.BaseText), pillar.TargetShown, pillar.NowText == "—" ? "—" : pillar.With(pillar.NowText), achievement }, weights, false));
        }
        face.Add(FaceRow(new[] { L.T("加入者（万人）"), goals.PeriodLabel, "—", "—", Amount(goals.Subscribers), "—" }, weights, false));
        // 未達は「柱のどれかが 80% 未満、または使える現金が営業費用の 3/4 期分未満」（AnnualReview.cs:86）。柱に未達が無いのに未達なら現金の条件なので、そう書く（柱が「達成」と並んで食い違って見えないように）
        var cashMiss = goals.Verdict != null && goals.Verdict.EndsWith(AppHeader.VerdictWord(2)) && !goals.Pillars.Any(p => p.State.Contains(AppHeader.VerdictWord(2)));
        if (goals.Verdict != null) face.Add(Text(goals.Verdict + (cashMiss ? L.T("（現金不足。取締役会に報告する）") : L.T("（取締役会に報告する）")), "newspaper__face-note newspaper__face-note--verdict"));
        else face.Add(Text(goals.Pillars.Count == 0 ? L.T("計画の目標はまだありません。") : goals.Midterm ? L.T("売上と EBITDA は、最終年度の値で判定する。") : L.T("目標は年度末の取締役会で判定する。"), "newspaper__face-note"));
        if (goals.Pillars.Count > 0)
        {
            face.Add(Text(goals.Midterm ? L.T("判定の点は基準からの伸びで決まり、目標どおりで100点です。") : L.T("判定の点は、目標どおりで100点、80点未満で未達です。"), "newspaper__face-note"));
            if (goals.Verdict == null)
                face.Add(Text(goals.Midterm ? L.T("最終年度は、今年度の年換算に残りの年の伸びを足した見込みです。") : L.T("年度途中は、その年度の実績の年換算です。"), "newspaper__face-note"));
        }
        return face;
    }

    // 根拠: fullgame-flow.md H3p4（適用方針→提案→承認・実行→実績の経緯・未達理由の分類）・docs/ui/screens/S03-newspaper.md 四面・判断の記録と §4（適用方針は未取得。未実行の却下・保留中は成果未達にしない。実行済みで成果未観測は評価前）・§6 標準例（001 条件付き承認、002 却下、008 保留中）
    private VisualElement BuildProcessFace()
    {
        var face = Box("newspaper__process-face newspaper__reveal");
        // 今期の起案に使った方針（前の会議の札・GameRun.AppliedPolicyNamesOf）。札が無い期は「なし」
        var applied = _source.AppliedPolicies();
        face.Add(Text(L.F("今四半期の適用方針：{0}", (applied.Count == 0 ? L.T("なし") : string.Join(L.Sep, applied))), "newspaper__face-line"));
        // 実績・予測との差・未達理由の列は、承認時の見込みを保存して実測と比べる作りが無いので出さない（出すと「評価前」のまま変わらない）DEFER(D-64)
        var weights = new[] { 320f, 190f, 212f, 110f };
        // 2 列目の中身は起案者の名なので見出しも起案者（20261202-5c23c528 の B25）
        face.Add(FaceRow(new[] { L.T("件名"), L.T("起案者"), L.T("判断・条件"), L.T("実行（ドル）") }, weights, true));
        // 行は縦に送る（判断が 8 件を超えると紙の下へはみ出して見切れた・ur87 の最終確認）。見出しの行は送らない
        var rows = new ScrollView(ScrollViewMode.Vertical);
        rows.AddToClassList("newspaper__process-rows");
        // 送りの溝は共通部品の細い墨の棒（parts-scroll）。常に出して、見出しの行の空きと列をそろえる
        rows.AddToClassList("parts-scroll");
        Parts.AttachTokens(rows);
        rows.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
        rows.verticalScrollerVisibility = ScrollerVisibility.AlwaysVisible;
        foreach (var row in _source.Process().Rows)
            rows.Add(FaceRow(new[] { row.Matter, row.Proposer, row.Judgment, row.Amount }, weights, false));
        face.Add(rows);
        return face;
    }

    private static VisualElement FaceRow(string[] values, float[] weights, bool heading)
    {
        var row = Box(heading ? "newspaper__face-row newspaper__face-row--head" : "newspaper__face-row");
        for (var i = 0; i < values.Length; i++)
        {
            var cell = Text(values[i], "newspaper__face-cell");
            cell.style.flexGrow = weights[i];
            row.Add(cell);
        }
        return row;
    }

    private VisualElement BuildComparison(NewspaperStatistics data)
    {
        var comparison = Box("newspaper__comparison");
        comparison.AddToClassList("newspaper__reveal");
        comparison.Add(Text(L.T("前四半期と今四半期の比較"), "newspaper__statistics-title"));
        // 0 件の項は出さない（発注書 3）。「？」は件数の字の後ろに並べる（3 つ揃うと固定の位置では字と重なる・Fable fix4-ui #4）
        if (data.Summary != null)
        {
            var summaryRow = Box("newspaper__comparison-summary-row");
            summaryRow.Add(Text(data.Summary, "newspaper__comparison-summary"));
            // 期 16 の号は「未決とは」の説明札（この期で任期が終わる）。次の期の説明は通常の期だけ（Terms.Explanations）
            if (data.HelpWord != null)
            {
                var help = President.HelpButton(data.HelpWord, () => _root, 0, 0);
                help.AddToClassList("newspaper__comparison-help");
                summaryRow.Add(help);
            }
            comparison.Add(summaryRow);
        }
        comparison.Add(ComparisonLegend());
        comparison.Add(Text(L.T("前Q"), "newspaper__comparison-head newspaper__comparison-head--before"));
        comparison.Add(Text(L.T("今Q"), "newspaper__comparison-head newspaper__comparison-head--after"));
        comparison.Add(Text(L.T("前Q差"), "newspaper__comparison-head newspaper__comparison-head--delta"));
        if (_source.CompanyPosition != null) comparison.Add(Button(L.T("比較内訳"), OpenCompanyComparison, "newspaper__detail newspaper__comparison-detail"));

        comparison.Add(ComparisonGroups());
        comparison.Add(Box("newspaper__comparison-divider"));
        var rows = Box("newspaper__comparison-rows");
        // 行は入力元が渡す並びの数だけ出す（本編は 0・2・3・1 の 4 行・序章は現金と加入者の 2 行）
        var comparisons = data.Comparisons;
        foreach (var index in data.ComparisonOrder) rows.Add(ComparisonRow(comparisons[index], ComparisonRowNames[index]));
        comparison.Add(rows);
        if (data.ComparisonNotes != null) foreach (var note in data.ComparisonNotes) comparison.Add(Text(note, "newspaper__face-note"));
        return comparison;
    }

    private static VisualElement ComparisonGroups()
    {
        var groups = Box("newspaper__comparison-groups");
        groups.Add(Text(L.T("お金（ドル）"), "newspaper__comparison-group newspaper__comparison-group--money"));
        groups.Add(Text(L.T("加入者（万人）"), "newspaper__comparison-group newspaper__comparison-group--people"));
        return groups;
    }

    private static VisualElement ComparisonLegend()
    {
        var legend = Box("newspaper__legend");
        legend.Add(Box("newspaper__legend-swatch newspaper__comparison-bar--basis"));
        legend.Add(Text(L.T("上の灰＝前Q"), "newspaper__legend-text"));
        legend.Add(Box("newspaper__legend-swatch newspaper__comparison-bar--current"));
        legend.Add(Text(L.T("下の青＝今Q"), "newspaper__legend-text"));
        return legend;
    }

    private static VisualElement ComparisonRow(Comparison comparison, string name)
    {
        var row = Box("newspaper__comparison-row");
        var icon = Box("newspaper__comparison-icon newspaper__metric-icon--" + comparison.Icon);
        icon.pickingMode = PickingMode.Ignore;
        row.Add(icon);
        row.Add(Text(name, "newspaper__comparison-name"));

        var bars = Box("newspaper__comparison-bars");
        if (!comparison.MissingPrevious)
        {
            bars.Add(AnimatedRelativeBar("newspaper__comparison-bar newspaper__comparison-bar--basis", comparison.BasisWidth));
            bars.Add(AnimatedRelativeBar("newspaper__comparison-bar newspaper__comparison-bar--current", comparison.CurrentWidth));
        }
        var longest = Mathf.Max(comparison.BasisWidth, comparison.CurrentWidth);
        if (longest < 150f && comparison.Icon != "spend" && comparison.Icon != "reserve")
        {
            var near = Text(comparison.Values, "newspaper__comparison-barvalue");
            // 棒と同じ割合（親の幅に対する％）で置く。px のままだと親が 360px より広いとき棒の先が数字に重なる
            near.style.left = new StyleLength(new Length(longest / ComparisonSourceSpan * 100f, LengthUnit.Percent));
            near.style.marginLeft = 6f;
            bars.Add(near);
        }
        row.Add(bars);
        var parts = comparison.Values.Split('→');
        row.Add(Text(comparison.MissingPrevious ? L.T("記録なし") : parts[0], "newspaper__comparison-before"));
        row.Add(Text(NumberOnly(parts[parts.Length - 1]), "newspaper__comparison-after"));

        if (comparison.Delta != null)
            row.Add(Delta.Toned(Text(comparison.Delta, "newspaper__delta " + comparison.DeltaClass)));
        else if (comparison.MissingPrevious)
            row.Add(Text("—", "newspaper__delta newspaper__delta--flat"));
        else
            row.Add(Box("newspaper__delta-spacer"));
        return row;
    }

    // 末尾の単位（ドル・万人）を外す。億は数の一部（「40億ドル」は「40億」・見出しは「（ドル）」）
    private static string NumberOnly(string value)
    {
        foreach (var unit in new[] { L.T("ドル"), L.T("万人") })
            if (value.EndsWith(unit, StringComparison.Ordinal)) return value.Substring(0, value.Length - unit.Length);
        return value;
    }

    private VisualElement BuildExpenseVisuals(NewspaperStatistics data)
    {
        var section = Box("newspaper__expense-visuals");
        section.AddToClassList("newspaper__reveal");
        section.Add(Text(L.T("稟議"), "newspaper__statistics-title newspaper__expense-visuals-title"));

        var rows = Box("newspaper__expense-rows");
        rows.Add(ExpenseHead());
        var expenses = data.Expenses;
        // 番号が「企画-7-008」のような正式な ID の行があるときは、番号の列を広げる（3 桁の列では隣の印に重なって欠けた）
        rows.EnableInClassList("newspaper__expense-rows--long-number", expenses.Any(expense => expense.Number.Length > 4));
        // 行は指で狙える 44px にし、入り切らない分は縦に送る（21px の行は指で狙えず、10 行目からは箱で切れていた・20261202-5c23c528 の B23）。送りの溝は経緯の面と同じく常に出す
        var list = new ScrollView(ScrollViewMode.Vertical);
        list.AddToClassList("newspaper__expense-list");
        list.AddToClassList("parts-scroll");
        Parts.AttachTokens(list);
        list.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
        list.verticalScrollerVisibility = ScrollerVisibility.AlwaysVisible;
        for (var i = 0; i < expenses.Length; i++) list.Add(ExpenseVisualRow(expenses[i], i + 1));
        rows.Add(list);
        section.Add(rows);
        return section;
    }

    private static VisualElement ExpenseHead()
    {
        var head = Box("newspaper__expense-head");
        head.Add(Text(L.T("番号"), "newspaper__expense-head-text newspaper__expense-head-number"));
        head.Add(Box("newspaper__expense-head-stamp-space"));
        head.Add(Text(L.T("稟議"), "newspaper__expense-head-text newspaper__expense-head-name"));
        head.Add(Text(L.T("扱い"), "newspaper__expense-head-text newspaper__expense-judgment"));
        var money = Box("newspaper__expense-money-head");
        money.Add(Text(L.T("（ドル）"), "newspaper__expense-head-text newspaper__expense-money-unit"));
        var moneyLabels = Box("newspaper__expense-money-head-labels");
        moneyLabels.Add(Text(L.T("申請額"), "newspaper__expense-head-text newspaper__expense-money newspaper__expense-money--requested"));
        moneyLabels.Add(Text(L.T("確保済み"), "newspaper__expense-head-text newspaper__expense-money newspaper__expense-money--spent"));
        money.Add(moneyLabels);
        head.Add(money);
        head.Add(Box("newspaper__expense-bar-spacer"));
        var bars = Box("newspaper__expense-head-bars");
        bars.Add(Text(L.T("金額の棒"), "newspaper__expense-head-text newspaper__expense-legend-item"));
        var legend = Box("newspaper__expense-legend");
        legend.Add(Text(L.T("申請"), "newspaper__expense-head-text newspaper__expense-legend-item"));
        legend.Add(Box("newspaper__expense-requested newspaper__expense-swatch"));
        legend.Add(Text(L.T("承認"), "newspaper__expense-head-text newspaper__expense-legend-item"));
        legend.Add(Box("newspaper__expense-spent newspaper__expense-swatch"));
        bars.Add(legend);
        head.Add(bars);
        return head;
    }

    // 行の番号と名は閉じた期の結果の行から取る（机の今の期の番号では引かない。取締役会待ちを可決した前期の稟議は番号が合わない・Fable code-cycle #4）
    private static (string Number, string Name) ExpenseLabels(Expense expense, int index) => (expense.Number, expense.Name);

    private Button ExpenseVisualRow(Expense expense, int index)
    {
        var labels = ExpenseLabels(expense, index);
        var row = Button(() => OpenExpense(expense), "newspaper__expense-bar-row");
        if (index % 2 == 0) row.AddToClassList("newspaper__expense-bar-row--alt");
        row.Add(Text(labels.Number, "newspaper__expense-number"));
        var stamp = Box("newspaper__expense-mini-stamp newspaper__judgment--" + JudgmentClass(expense.Judgment));
        stamp.pickingMode = PickingMode.Ignore;
        row.Add(stamp);
        row.Add(Text(labels.Name, "newspaper__expense-name"));
        row.Add(Text(expense.Word, "newspaper__expense-judgment"));
        var bars = Box("newspaper__expense-bars");
        bars.Add(AnimatedBar("newspaper__expense-requested", ExpenseWidth(expense.RequestedAmount)));
        bars.Add(AnimatedBar("newspaper__expense-spent", ExpenseWidth(expense.SpentAmount)));
        row.Add(Text(expense.Requested, "newspaper__expense-money newspaper__expense-money--requested"));
        row.Add(Text(expense.Spent, "newspaper__expense-money newspaper__expense-money--spent"));
        row.Add(Box("newspaper__expense-bar-spacer"));
        row.Add(bars);
        return row;
    }

    private static float ExpenseWidth(float amount)
    {
        return amount / 42f * 152f;
    }

    private static VisualElement AnimatedBar(string classNames, float targetWidth)
    {
        var bar = Box(classNames);
        bar.AddToClassList("newspaper__animated-bar");
        bar.userData = targetWidth;
        bar.style.width = 0f;
        return bar;
    }

    private static VisualElement AnimatedRelativeBar(string classNames, float sourceWidth)
    {
        var bar = AnimatedBar(classNames, sourceWidth);
        bar.userData = new RelativeBarTarget(sourceWidth);
        return bar;
    }

    private static VisualElement CompanyTable(NewspaperCompany company)
    {
        var section = Box("newspaper__table-section newspaper__company-section");
        section.Add(TableHeading("01", L.T("会社の比較"), company.Note));
        var table = Box("newspaper__company-table");
        table.Add(CompanyRow(true, L.T("項目"), L.T("前Q末"), L.T("今Q末"), L.T("差"), L.T("単位")));
        foreach (var values in company.Rows) table.Add(CompanyRow(false, values));
        section.Add(table);
        return section;
    }

    private static VisualElement CompanyRow(bool heading, params string[] values)
    {
        var row = Box("newspaper__company-row");
        if (heading) row.AddToClassList("newspaper__table-row--heading");
        var classes = new[]
        {
            "newspaper__company-cell--item",
            "newspaper__company-cell--basis",
            "newspaper__company-cell--current",
            "newspaper__company-cell--delta",
            "newspaper__company-cell--unit"
        };
        for (var i = 0; i < values.Length; i++) row.Add(Text(values[i], "newspaper__table-cell " + classes[i]));
        return row;
    }

    private static VisualElement TableHeading(string number, string title, string note)
    {
        var heading = Box("newspaper__table-heading");
        heading.Add(Text(number, "newspaper__section-number"));
        heading.Add(Text(title, "newspaper__table-title"));
        heading.Add(Text(note, "newspaper__table-note"));
        return heading;
    }

    private void OpenArticle(ArticleKind kind, int index = 0)
    {
        if (_reader != null) return;
        var story = _source.Article(kind, index);
        _source.ArticleOpened(kind, index);
        var content = Box("newspaper__reader-content");
        var carried = kind == ArticleKind.AfterDecision && IsCarriedArticle(index);
        var body = Box("newspaper__reader-body");
        WrapColumn(body, story.Paragraphs, "newspaper__reader-paragraph", carried ? CarriedBodyPx : 12f);
        string paymentFooter = null;
        var payment = kind == ArticleKind.AfterDecision ? PaymentRowsOf(index, out paymentFooter) : null;
        if (payment != null) body.Add(PaymentTable(payment, paymentFooter));
        content.Add(body);

        if (story.Facts.Length > 0)
        {
            var facts = Box("newspaper__reader-facts");
            WrapColumn(facts, story.Facts, "newspaper__reader-fact");
            content.Add(facts);
        }
        OpenReader(story.Position, story.Title, content, carried ? "newspaper__reader-paper--carry" : null);
    }

    // 行頭の「、」を避けるため WrapLines で行に分ける。紙の幅はチュートリアル中に縮むので、列の実幅で折り直す
    private static void WrapColumn(VisualElement column, string[] texts, string boxClass, float fontPx = 12f)
    {
        var items = new List<(VisualElement Target, string Source)>();
        foreach (var text in texts)
        {
            var box = Box(boxClass);
            column.Add(box);
            items.Add((box, text));
        }
        var wrappedWidth = 0f;
        column.RegisterCallback<GeometryChangedEvent>(_ =>
        {
            var width = column.contentRect.width;
            if (width <= 0f || Mathf.Abs(width - wrappedWidth) < 0.5f) return;
            wrappedWidth = width;
            foreach (var (target, source) in items)
            {
                target.Clear();
                foreach (var line in HqProposalView.WrapLinesFor(source, width, fontPx))
                {
                    var label = Text(line, "newspaper__reader-line");
                    label.AddToClassList(Terms.NoConvertClass);
                    target.Add(label);
                }
            }
        });
    }

    private void OpenCompanyComparison()
    {
        var company = _source.Company();
        var content = Box("newspaper__reader-table-content");
        content.Add(CompanyTable(company));
        content.Add(Text(company.SourceLine, "newspaper__reader-source"));
        OpenReader(_source.CompanyPosition, L.T("会社の比較"), content);
    }

    private void OpenExpense(Expense expense)
    {
        var content = Box("newspaper__reader-expense-content");
        content.Add(Text(expense.Number, "newspaper__reader-expense-number"));
        content.Add(ReaderFact(L.T("件名"), expense.Name));
        content.Add(ReaderFact(L.T("判断"), expense.Judgment));
        content.Add(ReaderFact(L.T("最終版"), expense.Version));
        if (!expense.Ipo)
        {
            content.Add(ReaderFact(expense.Inflow ? L.T("入金の申請額") : L.T("申請額"), expense.Requested));
            content.Add(ReaderFact(expense.Inflow ? L.T("入金額") : L.T("確保済み（承認分）"), expense.Spent));
        }
        content.Add(ReaderFact(L.T("確保済みの残り"), expense.Reserved));
        var footer = _source.ExpenseFooter();
        content.Add(Text(L.F("単位：ドル　／　{0}", footer.ReservedNote), "newspaper__reader-source"));
        content.Add(Text(L.F("未払いの設備代（会社全体） {0}ドル", Money.Show(footer.UnpaidCapexOku)), "newspaper__reader-source"));
        // 件数は支出の窓の行の数（根拠: タスク 20261109-9a41cd41）
        OpenReader(L.F("{0}件の支出", footer.Count), expense.Name, content);
    }

    // 承認の記事の小さな表（14px・行高 20）と、直下の 12px の一行
    private static VisualElement PaymentTable((string Label, string Value)[] rows, string footer)
    {
        var table = Box("newspaper__payment-table");
        table.Add(Text(L.T("承認から支払いまで"), "newspaper__payment-title"));
        foreach (var row in rows)
        {
            var line = Box("newspaper__payment-row");
            line.Add(Text(row.Label, "newspaper__payment-label"));
            line.Add(Text(row.Value, "newspaper__payment-value"));
            table.Add(line);
        }
        table.Add(Text(footer, "newspaper__payment-footer"));
        return table;
    }

    private static VisualElement ReaderFact(string label, string value)
    {
        var row = Box("newspaper__reader-detail-row");
        row.Add(Text(label, "newspaper__reader-detail-label"));
        row.Add(Text(value, "newspaper__reader-detail-value"));
        return row;
    }

    private void OpenReader(string position, string title, VisualElement content, string paperClass = null)
    {
        if (_reader != null) return;

        _reader = Box("newspaper__reader");
        _reader.Add(Box("newspaper__paper-shadow"));

        _readerPaper = Box("newspaper__reader-paper");
        if (paperClass != null) _readerPaper.AddToClassList(paperClass);
        var header = Box("newspaper__reader-header");
        header.Add(Text(position, "newspaper__reader-position"));
        _readerPaper.Add(header);
        _readerPaper.Add(PaperClose.Create(CloseReader));
        _readerPaper.Add(Text(title, "newspaper__reader-title"));
        var scroll = new ScrollView(ScrollViewMode.Vertical);
        scroll.AddToClassList("newspaper__reader-scroll");
        scroll.Add(content);
        _readerPaper.Add(scroll);
        _reader.Add(_readerPaper);
        _root.Add(_reader);
        Scrim.Apply(_reader, CloseReader);
        President.SetLine(_presidentLine, L.T("読み終えたら、右上の×で紙面に戻る。"));
        // 記事を読んでいる間は先へ進ませない（閉じると RefreshChrome で戻る）
        _primaryAction.style.display = DisplayStyle.None;
        _nextPage.style.display = DisplayStyle.None;
        AnimateReaderOpen();
    }

    private void AnimateReaderOpen()
    {
        _readerPaper.style.opacity = 0f;
        _readerPaper.style.translate = new Translate(0f, -16f);
        _reader.schedule.Execute(() =>
        {
            _readerPaper.experimental.animation.Start(0f, 1f, ReaderOpenMilliseconds, (element, progress) =>
            {
                element.style.opacity = progress;
                element.style.translate = new Translate(0f, -16f * (1f - progress));
            }).OnCompleted(() =>
            {
                _readerPaper.style.opacity = StyleKeyword.Null;
                _readerPaper.style.translate = StyleKeyword.Null;
            });
        }).StartingIn(1);
    }

    private void OpenBoard()
    {
        if (_root.parent == null || _reader != null) return;
        if (_board == null)
        {
            _board = new BoardView(ReturnFromBoard);
            _root.parent.Add(_board.Root);
            Sfx.Play(Sfx.Cue.Chime);
        }
        else
        {
            _root.parent.Add(_board.Root);
            _board.BeginOpen();
        }
        BeginClose();
    }

    private void ReturnFromBoard()
    {
        if (_board == null) return;
        var closing = _board;
        closing.BeginClose(() =>
        {
            if (closing.Root.parent != null) closing.Root.RemoveFromHierarchy();
            AnimateRootOpen();
        });
    }

    private void CloseReader()
    {
        if (_reader == null || _readerClosing) return;
        _readerClosing = true;
        var closing = _reader;
        var closingPaper = _readerPaper;
        closing.experimental.animation.Start(0f, 1f, ReaderCloseMilliseconds, (element, progress) =>
        {
            element.style.opacity = 1f - progress;
        });
        closingPaper.experimental.animation.Start(0f, 1f, ReaderCloseMilliseconds, (element, progress) =>
        {
            element.style.opacity = 1f - progress;
            element.style.translate = new Translate(0f, -16f * progress);
        });
        closing.schedule.Execute(() =>
        {
            if (closing.parent != null) closing.RemoveFromHierarchy();
            _reader = null;
            _readerPaper = null;
            _readerClosing = false;
            RefreshChrome();
        }).StartingIn(ReaderCloseMilliseconds);
    }

    private static void Reveal(VisualElement page)
    {
        page.Query<VisualElement>(className: "newspaper__reveal").ForEach(element =>
        {
            var reveal = element;
            reveal.style.opacity = 0f;
            reveal.style.translate = new Translate(0f, 6f);
            reveal.schedule.Execute(() =>
            {
                reveal.experimental.animation.Start(0f, 1f, RevealMilliseconds, (animated, progress) =>
                {
                    animated.style.opacity = progress;
                    animated.style.translate = new Translate(0f, 6f * (1f - progress));
                }).OnCompleted(() =>
                {
                    reveal.style.opacity = StyleKeyword.Null;
                    reveal.style.translate = StyleKeyword.Null;
                });
            }).StartingIn(0);
        });

        page.Query<VisualElement>(className: "newspaper__animated-bar").ForEach(element =>
        {
            // 割合の棒は親の幅に対する％で持つ。描く時の案内の有無で親の幅が変わっても、棒が数字に重ならない
            var relative = element.userData as RelativeBarTarget;
            var targetWidth = relative != null ? relative.Ratio * 100f : element.userData is float fixedWidth ? fixedWidth : -1f;
            if (targetWidth < 0f) return;
            var bar = element;
            bar.schedule.Execute(() =>
            {
                bar.experimental.animation.Start(0f, targetWidth, BarMilliseconds, (animated, width) =>
                {
                    animated.style.width = relative != null ? new Length(width, LengthUnit.Percent) : new Length(width, LengthUnit.Pixel);
                });
            }).StartingIn(0);
        });

        page.Query<VisualElement>(className: "newspaper__animated-stamp").ForEach(element =>
        {
            var stamp = element;
            stamp.style.scale = new Scale(new Vector3(1.15f, 1.15f, 1f));
            stamp.schedule.Execute(() =>
            {
                stamp.experimental.animation.Start(1.15f, 1f, StampMilliseconds, (animated, scale) =>
                {
                    animated.style.scale = new Scale(new Vector3(scale, scale, 1f));
                }).OnCompleted(() => stamp.style.scale = StyleKeyword.Null);
            }).StartingIn(0);
        });
    }

    private static VisualElement Box(string classNames)
    {
        var element = new VisualElement();
        foreach (var className in classNames.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            element.AddToClassList(className);
        return element;
    }

    private static Label Text(string value, string classNames)
    {
        var label = new Label(value);
        label.AddToClassList("newspaper__label");
        foreach (var className in classNames.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            label.AddToClassList(className);
        return label;
    }

    private static Button Button(string text, Action action, string classNames)
    {
        var button = new Button(action) { text = text };
        foreach (var className in classNames.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            button.AddToClassList(className);
        return button;
    }

    private static Button Button(Action action, string classNames)
    {
        return Button(string.Empty, action, classNames);
    }
}
