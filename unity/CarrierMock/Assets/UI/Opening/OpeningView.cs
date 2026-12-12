using System;
using UnityEngine;
using UnityEngine.UIElements;

// 新規開業の導入。物語と人物設定は docs/showcase/characters.md を正本とする。
public sealed class OpeningView
{
    private const int EntranceMilliseconds = 250;

    private static readonly string[,] Captions =
    {
        { L.T("この国の携帯電話は、3社が分け合っていた。"), L.T("料金は3社とも横並びだった。") },
        { L.T("山あいと島は、"), L.T("いつまでもつながらない。") },
        { L.T("通信の役所の発表は、"), L.T("新しい会社の参入を認めた。") },
        { L.T("朝倉 透。圏外の町で育った技術者。"), L.T("山あいと島の整備案を2度却下され、大手を辞めた。") },
        { L.T("なら、4本目は自分で立てる。前の職場の同僚、榎本 茜も飛び出した。"), L.T("水野 圭は投資会社から出資をまとめた。") },
        { L.T("あけぼの通信、創業。"), L.T("朝倉・榎本・水野の3人で、最初の地域へ。") },
        { L.T("最初の6年を振り返る。"), string.Empty }
    };

    private readonly Action _onComplete;
    private readonly VisualElement _root;
    private readonly VisualElement _scene;
    private readonly Label _captionFirst;
    private readonly Label _captionSecond;
    private readonly Label _pageMark;
    private readonly Button _next;
    private int _slideIndex;
    private int _frameToken;
    private bool _finished;

    public VisualElement Root => _root;

    public OpeningView(Action onComplete)
    {
        _onComplete = onComplete;
        _root = new VisualElement { name = "openingView" };
        ScreenTag.Mark(_root, 2, "はじめの紹介");
        _root.AddToClassList("opening");
        var sheet = Resources.Load<StyleSheet>("Opening/Opening");
        if (sheet == null) Debug.LogWarning("OpeningView: Opening.uss could not be loaded from Resources.");
        else _root.styleSheets.Add(sheet);

        _scene = Art("opening__scene");
        _root.Add(_scene);

        var advance = new Button(Advance) { name = "openingAdvance", text = string.Empty };
        advance.AddToClassList("opening__advance");
        _root.Add(advance);

        var caption = Art("opening__caption");
        _captionFirst = Text(string.Empty, "opening__caption-line opening__caption-line--first");
        _captionSecond = Text(string.Empty, "opening__caption-line opening__caption-line--second");
        caption.Add(_captionFirst);
        caption.Add(_captionSecond);
        // 何枚のうち何枚目か（全体の長さが分からないと飛ばすか読むか決められない・20261202-5c23c528 の B14。稟議の紙・新聞の「1 / 3」と同じ書き方）
        _pageMark = Text(string.Empty, "opening__page");
        caption.Add(_pageMark);
        _root.Add(caption);

        var skip = new Button(Finish) { name = "openingSkip", text = L.T("創業の話を飛ばす") };
        skip.AddToClassList("opening__skip");
        _root.Add(skip);

        _next = new Button(Advance) { name = "openingNext", text = string.Empty };
        _next.AddToClassList("opening__next");
        _root.Add(_next);

        ShowSlide();
    }

    private void Advance()
    {
        if (_finished) return;
        if (_slideIndex == Captions.GetLength(0) - 1)
        {
            Finish();
            return;
        }

        _slideIndex++;
        ShowSlide();
    }

    private void Finish()
    {
        if (_finished) return;
        _finished = true;
        _frameToken++;
        _onComplete?.Invoke();
    }

    private void ShowSlide()
    {
        _frameToken++;
        var token = _frameToken;
        _scene.Clear();
        _scene.Add(Art("opening__diagonal-band"));
        switch (_slideIndex)
        {
            case 0:
                BuildMarketSlide();
                break;
            case 1:
                BuildCoverageSlide();
                break;
            case 2:
                BuildAuctionSlide();
                break;
            case 3:
                BuildAsakuraSlide();
                break;
            case 4:
                BuildFoundersSlide();
                break;
            default:
                BuildFoundingSlide();
                break;
        }

        _captionFirst.text = Captions[_slideIndex, 0];
        _captionSecond.text = Captions[_slideIndex, 1];
        _pageMark.text = (_slideIndex + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + " / " + Captions.GetLength(0).ToString(System.Globalization.CultureInfo.InvariantCulture);
        _next.text = _slideIndex == Captions.GetLength(0) - 1 ? L.T("序章へ") : L.T("次へ");

        _scene.style.opacity = 0f;
        _scene.style.translate = new Translate(-56f, 18f);
        _root.schedule.Execute(() => StartEntrance(token)).StartingIn(1);
    }

    private void StartEntrance(int token)
    {
        if (_finished || token != _frameToken) return;
        _scene.experimental.animation.Start(0f, 1f, EntranceMilliseconds, (element, t) =>
        {
            element.style.opacity = t;
            element.style.translate = new Translate(-56f * (1f - t), 18f * (1f - t));
        }).OnCompleted(() =>
        {
            if (_finished || token != _frameToken) return;
            _scene.style.opacity = 1f;
            _scene.style.translate = StyleKeyword.Null;
        });
    }

    private void BuildMarketSlide()
    {
        var frame = Frame();
        frame.Add(Art("opening__city"));
        frame.Add(Art("opening__city-shade"));
        frame.Add(Art("opening__market-map-shadow"));
        frame.Add(Art("opening__market-map"));
        frame.Add(Art("opening__company-marker opening__company-marker--first"));
        frame.Add(Art("opening__company-marker opening__company-marker--second"));
        frame.Add(Art("opening__company-marker opening__company-marker--third"));
        // 既存の 3 社は本編と同じ会社（種で選ばれる他社・NewGameWorld.InitialAiSlots）。固定の 3 社だと本編の競合と名が合わなかった（版 20 の通しプレイ A・B）
        var rivals = Carrier.Core.Economy.NewGameWorld.InitialAiSlots(GameRun.PlannedSeed);
        var positions = new[] { "opening__company-name--first", "opening__company-name--second", "opening__company-name--third" };
        for (var i = 0; i < positions.Length; i++) frame.Add(CompanyName(WorldNames.CompanyKeys[rivals[i]], WorldNames.Company(rivals[i]), positions[i]));
    }

    private void BuildCoverageSlide()
    {
        var frame = Frame();
        frame.Add(Art("opening__atlas"));
        frame.Add(Art("opening__atlas-shade"));
        frame.Add(Text(L.T("似たような料金"), "opening__rate-heading"));
        frame.Add(Text(L.T("3社の料金表"), "opening__rate-note"));
        frame.Add(Art("opening__rate-card opening__rate-card--first"));
        frame.Add(Art("opening__rate-card opening__rate-card--second"));
        frame.Add(Art("opening__rate-card opening__rate-card--third"));
        frame.Add(Text(L.T("同水準"), "opening__rate-value opening__rate-value--first"));
        frame.Add(Text(L.T("同水準"), "opening__rate-value opening__rate-value--second"));
        frame.Add(Text(L.T("同水準"), "opening__rate-value opening__rate-value--third"));
        frame.Add(Art("opening__out-icon opening__out-icon--mountain"));
        frame.Add(Art("opening__out-icon opening__out-icon--island"));
        frame.Add(Text(L.T("山あい"), "opening__out-label opening__out-label--mountain"));
        frame.Add(Text(L.T("島"), "opening__out-label opening__out-label--island"));
    }

    private void BuildAuctionSlide()
    {
        var frame = Frame();
        frame.Add(Art("opening__paper"));
        frame.Add(Text(L.T("四半期報"), "opening__masthead-title"));
        frame.Add(Text(L.T("創業前年　9月18日　通信・経済面"), "opening__paper-date"));
        frame.Add(Text(L.T("ベレ州で4社目の免許を入札へ"), "opening__paper-headline"));
        frame.Add(Text(L.T("通信の役所は、ベレ州の携帯電話免許を新たに一枠、\n競争入札にかけると発表した。"), "opening__paper-deck"));
        frame.Add(Text(L.T("落札した後にすること"), "opening__paper-column-heading opening__paper-column-heading--left"));
        frame.Add(Text(L.T("地域の声も条件に"), "opening__paper-column-heading opening__paper-column-heading--right"));
        frame.Add(Text(L.T("落札した事業者は、基地局の整備計画と\n料金案を示したうえで、州内のサービスを始める。\n既存の3社だけだった市場に、4社目が入る。"), "opening__paper-column opening__paper-column--first"));
        frame.Add(Text(L.T("入札公告"), "opening__auction-tag-label"));
        frame.Add(Text(L.T("山あいと島を含む地域の声が、\n入札の条件にも盛り込まれた。\n公告は来月から受け付ける。"), "opening__paper-column opening__paper-column--third"));
    }

    private void BuildAsakuraSlide()
    {
        var frame = Frame();
        frame.Add(Art("opening__asakura-ground"));
        frame.Add(Art("opening__asakura-bust"));
        frame.Add(Art("opening__tower opening__tower--q0 opening__asakura-tower"));
        frame.Add(Text(PersonNames.Show("朝倉 透"), "opening__asakura-name"));
        frame.Add(Text(L.T("圏外の町で育った技術者"), "opening__asakura-role"));
        frame.Add(Text(L.T("山あいと島の整備案は、\n2度とも採算を理由に却下された。"), "opening__asakura-note"));
    }

    private void BuildFoundersSlide()
    {
        var frame = Frame();
        frame.Add(Text(L.T("4本目を、自分たちの手で。"), "opening__growth-heading"));
        // 字幕の 2 人を大きく置く。成長の段の塔の列は字幕と関係が無いので置かない（#1 スレッド 58e98bc2）
        frame.Add(Art("opening__growth-bust opening__bust--enomoto"));
        frame.Add(Art("opening__growth-bust opening__growth-bust--mizuno opening__bust--mizuno"));
        frame.Add(Text(PersonNames.Show("榎本 茜"), "opening__growth-name opening__growth-name--enomoto"));
        frame.Add(Text(PersonNames.Show("水野 圭"), "opening__growth-name opening__growth-name--mizuno"));
    }

    private void BuildFoundingSlide()
    {
        var frame = Frame();
        frame.Add(Art("opening__desk"));
        frame.Add(Art("opening__founder opening__founder--asakura opening__bust--asakura"));
        frame.Add(Art("opening__founder opening__founder--enomoto opening__bust--enomoto"));
        frame.Add(Art("opening__founder opening__founder--mizuno opening__bust--mizuno"));
        frame.Add(Text(PersonNames.Show("朝倉 透"), "opening__founder-name opening__founder-name--asakura"));
        frame.Add(Text(PersonNames.Show("榎本 茜"), "opening__founder-name opening__founder-name--enomoto"));
        frame.Add(Text(PersonNames.Show("水野 圭"), "opening__founder-name opening__founder-name--mizuno"));

        // 縦長の申請書に、項目と中身を罫線の行で並べる（法務局の株式会社設立登記申請書の記載例・#2 スレッド 6c18bf1b）
        var paper = Art("opening__founding-paper");
        paper.Add(Text(L.T("株式会社設立登記申請書"), "opening__founding-paper-title"));
        PaperRow(paper, L.T("商号"), L.T("あけぼの通信"), 0, "opening__founding-paper-name");
        PaperRow(paper, L.T("登記の事由"), L.T("発起設立の手続終了"), 1, null);
        PaperRow(paper, L.T("取締役"), L.T("朝倉 透\n榎本 茜\n水野 圭"), 2, "opening__founding-paper-members");
        paper.Add(Art("opening__president-seal"));
        frame.Add(paper);
    }

    private static readonly float[] PaperRowTops = { 48f, 88f, 122f };

    private static void PaperRow(VisualElement paper, string label, string value, int row, string valueClass)
    {
        var line = Art("opening__founding-paper-row");
        line.style.top = PaperRowTops[row];
        if (valueClass != null) line.AddToClassList(valueClass + "-row");
        line.Add(Text(L.F("１．{0}", label), "opening__founding-paper-label"));
        line.Add(Text(value, "opening__founding-paper-value" + (valueClass == null ? string.Empty : " " + valueClass)));
        paper.Add(line);
    }

    private VisualElement Frame()
    {
        var frame = Art("opening__picture-frame");
        _scene.Add(frame);
        return frame;
    }

    private static VisualElement Art(string classes)
    {
        var element = new VisualElement { pickingMode = PickingMode.Ignore };
        AddClasses(element, "opening__art " + classes);
        return element;
    }

    private static Label Text(string value, string classes)
    {
        var label = new Label(value) { pickingMode = PickingMode.Ignore };
        AddClasses(label, "opening__label " + classes);
        return label;
    }

    private static VisualElement CompanyName(string companyKey, string value, string positionClass)
    {
        var tag = Art("opening__company-name " + positionClass);
        var mark = new RivalMark(companyKey);
        mark.AddToClassList("opening__rival-mark");
        tag.Add(mark);
        tag.Add(Text(value, "opening__company-name-text"));
        return tag;
    }

    private static void AddClasses(VisualElement element, string classes)
    {
        foreach (var className in classes.Split(' ')) element.AddToClassList(className);
    }
}
