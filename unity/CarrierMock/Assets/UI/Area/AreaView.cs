using System;
using System.Globalization;
using Carrier.Core.Economy;
using Carrier.Core.Model;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.UIElements.Experimental;

public sealed class AreaView
{
    private const int LayerMilliseconds = 200;
    private const float LegendRowHeight = 44f;
    private const int PanelMilliseconds = 200;
    private const int RingMilliseconds = 200;

    // 地図の絵は 928×344（声の札・印・状態の札の置き場は AreaLayout の同じ座標）
    private const float FullWidth = 928f, AtlasHeight = 344f;
    private const float FitWidth = 568f;

    // 他社比較の層は詳細の「電波の数字」から見られるので札を置かない（タスク 20261118-73e1fe2c）
    private static readonly string[] LayerNames = { L.T("屋外"), L.T("屋内"), L.T("地下"), L.T("混雑") };
    private static readonly string[] LayerIds = { "outdoor", "indoor", "underground", "congestion" };
    private static readonly string[] TabNames = { L.T("お客様の声"), L.T("電波の数字"), L.T("記号の意味") };
    // 電波の数字は 2 頁（自社網・他社比較）。州の頁は全国地図で見られるので廃止
    private static readonly int[] PageCounts = { 7, 2, 1 };

    // 地図の絵の地点ごとの声の文（部品）。出すかどうかと弱さは州の Core の値で決める（RefreshVoices・ringi-spec §11.3 の 4 種）
    private static readonly Voice[] Voices =
    {
        new(1, L.T("峠道でナビが途切れる"), L.T("ノヴェク峠道"), L.T("移動中"), L.T("圏外"), SignalKind.NoService),
        new(2, L.T("山側は通話が切れる"), L.T("フィルネク郊外"), L.T("地上鉄道"), L.T("途切れ"), SignalKind.NoService),
        new(3, L.T("モール内は動画が止まる"), L.T("クェルミナ・モール"), L.T("商業ビル"), L.T("屋内弱"), SignalKind.Indoor),
        new(4, L.T("部屋の奥では弱い"), L.T("ルメッカ住宅地"), L.T("住宅"), L.T("屋内弱"), SignalKind.Indoor),
        new(5, L.T("駅から先でつながらない"), L.T("ネリュカ駅から先"), L.T("地下鉄"), L.T("圏外"), SignalKind.Underground),
        new(6, L.T("夕方の駅前は遅い"), L.T("ポルネ・ヴェク駅前"), L.T("駅前"), L.T("夕方の混雑"), SignalKind.Congestion),
        new(7, L.T("海沿いで音楽が途切れる"), L.T("ミュレフ海岸道路"), L.T("海岸道路"), L.T("弱電波"), SignalKind.NoService)
    };

    private readonly Func<WorldState> _worldOf;
    private readonly Func<MapRegions.Area> _stateOf;
    private readonly System.Collections.Generic.List<VisualElement>[] _voiceParts = new System.Collections.Generic.List<VisualElement>[Voices.Length];
    private readonly System.Collections.Generic.List<int> _shown = new System.Collections.Generic.List<int>();
    private MapRegions.Area _state;
    private WorldState _world;
    private MapRegions.Values _values;
    // 見ている州（0〜5＝MapRegions.Areas）。全国から州を選ぶ前は自社のカバーが一番低い州（州の絵と声はこの州で組んでおく）
    private int _areaIndex;
    // 全国の絵（電波の届く所のピンク）を出している。開くたびに全国から（判断 20261118-13895201 の A・人の書き足し 20261207-ec84099e「ピンクはサービスエリアの全国地図においてほしい」）
    private bool _national;
    private VisualElement _nationalView;
    private MapView.CoverageAtlas _coverageAtlas;
    private VisualElement _layerHeading, _layerBox, _detailToggle;
    private Button _picker;
    private VisualElement _pickerList;
    // 声ごとに出す州（見ている州）と、州ごとの値
    private readonly int[] _voiceMarket = new int[Voices.Length];
    private MapRegions.Values[] _marketValues = new MapRegions.Values[0];
    // 声の地名の後ろ半分（前半は州ごとに種で作る・PlaceOf）
    private static readonly string[] PlaceSuffixes = { L.T("峠道"), L.T("郊外"), L.T("・モール"), L.T("住宅地"), L.T("駅から先"), L.T("駅前"), L.T("海岸道路") };
    private static readonly string[] Syllables = { L.T("ノ"), L.T("ヴェ"), L.T("ク"), L.T("フィ"), L.T("ル"), L.T("ネ"), L.T("ミ"), L.T("ナ"), L.T("メ"), L.T("カ"), L.T("ポ"), L.T("レ"), L.T("フ"), L.T("ソ"), L.T("キ"), L.T("タ"), L.T("リ"), L.T("マ"), L.T("コ"), L.T("エ"), L.T("サ"), L.T("ト"), L.T("ハ"), L.T("ロ"), L.T("ユ"), L.T("セ"), L.T("ア"), L.T("オ") };

    // 声ごとの状態の図記号札（圏外・弱い・混雑）。置き場は AreaLayout の Marks
    private static readonly string[] MarkIcons = { "out", "weak", "weak", "weak", "out", "busy", "weak" };

    private readonly VisualElement _root;
    private readonly Button[] _layerTabs = new Button[LayerNames.Length];
    private readonly Button[] _pins = new Button[Voices.Length];
    private readonly VisualElement[] _marks = new VisualElement[Voices.Length];
    private readonly VisualElement[] _leaders = new VisualElement[Voices.Length];
    // 今の州の地形の配置（組めないときは旧の絵の置き場 AreaLayout.Legacy）
    private AreaLayout _layout = AreaLayout.Legacy;
    private readonly VisualElement[] _conditionTags = new VisualElement[Voices.Length];
    private readonly Button[] _panelTabs = new Button[TabNames.Length];

    private VisualElement _header;
    private VisualElement _atlas;
    private VisualElement _holder;
    private AreaLayerArt _layerArt;
    private VisualElement _baseArt;
    private VisualElement _panelWrap;
    private Label _panelHeading;
    private VisualElement _panelBody;
    private Label _panelCount;
    private VisualElement _panelNav;
    private VisualElement _president;
    private Label _voiceLegendNum;
    private ValueAnimation<float> _fitAnim;
    private int _selectedLayer;
    private int _selectedVoice = -1;
    private int _tab;
    private int _page;
    private float _curWidth = FullWidth;
    private float _curLeft;
    private float _curAlpha;
    private bool _panelOpen;
    private MotionFlag _layerChanging;

    // 声の紙の中の面: 0 = 声、1 = 根拠、2 = 関連の提案（「声に戻る」で 0 に戻る）
    private int _subView;

    // 根拠: fullgame-flow.md H5（TOC 103 行「屋外／屋内／地下／混雑、評判と精度→根拠／関連稟議」）。出所の式は ringi-spec §11.3（屋内・地下は 100−品質の推定・混雑は容量不足率・圏外は 100−カバー）。推定の表示は unity-ui-design.md 370 行
    private static readonly (string Layer, string Source)[] BasisRows =
    {
        (L.T("屋外"), L.T("100−人口カバー率")),
        (L.T("屋内"), L.T("推定：100−通信品質")),
        (L.T("地下"), L.T("推定：100−通信品質")),
        (L.T("混雑"), L.T("設備の容量の足りない割合"))
    };

    private sealed class Voice
    {
        public readonly int Number;
        public readonly string Message;
        public readonly string Location;
        public readonly string Kind;
        public readonly string Condition;
        public readonly SignalKind Signal;

        public Voice(int number, string message, string location, string kind, string condition, SignalKind signal)
        {
            Signal = signal;
            Number = number;
            Message = message;
            Location = location;
            Kind = kind;
            Condition = condition;
        }
    }

    public VisualElement Root => _root;

    public AreaView() : this(() => GameRun.ReadWorld, () => MapRegions.Areas[2]) { }

    // 州は地図で選んでいる州（MapView.OpenArea が渡す）。値はその州の Core の市場から読む
    public AreaView(Func<WorldState> world, Func<MapRegions.Area> state)
    {
        _worldOf = world;
        _stateOf = state;
        LoadValues();
        _root = Box("area");
        WoodGrain.Apply(_root);
        ScreenTag.Mark(_root, 20, "サービスエリア拡大");
        _root.name = "areaView";
        var stylesheet = Resources.Load<StyleSheet>("Area/Area");
        if (stylesheet == null)
            Debug.LogWarning("AreaView: Area.uss could not be loaded from Resources.");
        else
            _root.styleSheets.Add(stylesheet);
        Build();
    }

    public void Show()
    {
        _root.style.opacity = StyleKeyword.Null;
        _root.style.translate = StyleKeyword.Null;
        // 帯の金の札は組んだ時点の値で固まる。開くたびに入れ直す（rv-map-info 1・MapView.Show と同じ）
        AppHeader.SetCash(_header, AppHeader.CashText());
        // 開くたびに一番弱い州から。値は閉じた期で変わるので組み直す（R-01）
        _world = _worldOf();
        _areaIndex = WeakestArea();
        ClosePicker();
        _picker.text = AreaName(_areaIndex) + " ▼";
        LoadValues();
        RefreshTerrain();
        RefreshVoices();
        RenderPanel();
        ShowNational();
    }

    private void LoadValues()
    {
        _world = _worldOf();
        _marketValues = new MapRegions.Values[Dim.Markets];
        for (var m = 0; m < Dim.Markets; m++) _marketValues[m] = MapRegions.Of(_world, m);
        _state = MapRegions.Areas[_areaIndex];
        _values = _marketValues[_state.Market];
        for (var i = 0; i < Voices.Length; i++) _voiceMarket[i] = _state.Market;
    }

    // 自社のカバーが一番低い州（同じなら番号の小さい州）。対局の前（世界が無い）は先頭の州
    private int WeakestArea()
    {
        if (_world == null) return 0;
        var best = 0;
        var bestBp = int.MaxValue;
        for (var i = 0; i < MapRegions.Areas.Length; i++)
        {
            var bp = MapRegions.Of(_world, MapRegions.Areas[i].Market).CoverageBp;
            if (bp < bestBp) { bestBp = bp; best = i; }
        }
        return best;
    }

    private static string AreaName(int index) => index < 0 ? L.T("全国") : MapRegions.Areas[index].Name;

    private void TogglePicker()
    {
        var open = _pickerList.style.display == DisplayStyle.None;
        _pickerList.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
        if (open) _pickerList.BringToFront();
    }

    private void ClosePicker()
    {
        if (_pickerList != null) _pickerList.style.display = DisplayStyle.None;
    }

    private void SelectArea(int index)
    {
        ClosePicker();
        if (index < 0) { ShowNational(); return; }
        if (_national)
        {
            _national = false;
            SetNationalShown(false);
            _picker.text = AreaName(_areaIndex) + " ▼";
            President.SetLine(_president, PresidentLine());
        }
        if (index == _areaIndex) return;
        _areaIndex = index;
        _picker.text = AreaName(index) + " ▼";
        LoadValues();
        RefreshTerrain();
        RefreshVoices();
        SetSelectedVoice(-1);
        President.SetLine(_president, PresidentLine());
        if (_panelOpen) OpenPanel(_tab, 0);
        else RenderPanel();
    }

    // 全国の絵を出す。州の層・声と数字の札は州の物なので隠す
    private void ShowNational()
    {
        ClosePicker();
        if (_panelOpen) ClosePanel();
        _national = true;
        _picker.text = AreaName(-1) + " ▼";
        _coverageAtlas.Refresh(_world);
        SetNationalShown(true);
        President.SetLine(_president, PresidentLine());
    }

    private void SetNationalShown(bool shown)
    {
        _nationalView.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
        var state = shown ? DisplayStyle.None : DisplayStyle.Flex;
        _layerHeading.style.display = state;
        _layerBox.style.display = state;
        _detailToggle.style.display = state;
    }

    // 声の地名: 州の名・州ごとに種で作った名前＋地点の種類（声の地名を州ごとに替える・タスク 20261118-73e1fe2c）
    private string PlaceOf(Voice voice)
    {
        var index = Array.IndexOf(Voices, voice);
        var market = _voiceMarket[index];
        var area = Array.Find(MapRegions.Areas, a => a.Market == market);
        var rng = new System.Random(unchecked((int)(GameRun.MasterSeed * 31 + market * 7919 + index * 104729)));
        var length = 3 + rng.Next(2);
        var name = string.Empty;
        for (var i = 0; i < length; i++) name += Syllables[rng.Next(Syllables.Length)];
        return (area == null ? string.Empty : L.F("{0}・", area.Name)) + name + SuffixOf(voice);
    }

    // 市場の型ごとの声の言い換え（声の番号の並び・地名の後ろ半分・声の文・地点の種類）。山間（VALE）は内陸の谷で海が無いので海岸道路を国道に、
    // 辺境（FARN・島）は鉄道が無いので線路・駅・地下鉄の声を一周道路・港・トンネルに言い換える（人の答え 20261205-adc553c1・286be22d・AreaLayout.Inland・NoRail）
    private static readonly (AreaLayout.Market Market, int Index, string Suffix, string Message, string Kind)[] VoiceSwaps =
    {
        (AreaLayout.Market.Vale, 6, L.T("国道"), L.T("谷の国道で音楽が途切れる"), L.T("国道")),
        (AreaLayout.Market.Farn, 1, L.T("一周道路"), L.T("島の道で通話が切れる"), L.T("島の道")),
        (AreaLayout.Market.Farn, 2, L.T("港の待合所"), L.T("待合所では動画が止まる"), L.T("待合所")),
        (AreaLayout.Market.Farn, 4, L.T("トンネルの先"), L.T("トンネルの先でつながらない"), L.T("トンネル")),
        (AreaLayout.Market.Farn, 5, L.T("港前"), L.T("夕方の港前は遅い"), L.T("港前")),
    };

    private int SwapOf(Voice voice)
    {
        var index = Array.IndexOf(Voices, voice);
        return Array.FindIndex(VoiceSwaps, x => x.Index == index && (int)x.Market == _voiceMarket[index]);
    }

    private string SuffixOf(Voice voice)
    {
        var swap = SwapOf(voice);
        return swap >= 0 ? VoiceSwaps[swap].Suffix : PlaceSuffixes[Array.IndexOf(Voices, voice)];
    }

    private string MessageOf(Voice voice) => SwapOf(voice) is var swap && swap >= 0 ? VoiceSwaps[swap].Message : voice.Message;
    private string KindOf(Voice voice) => SwapOf(voice) is var swap && swap >= 0 ? VoiceSwaps[swap].Kind : voice.Kind;

    // 声の弱さ（ringi-spec §11.3 の式・MapRegions）。屋内・地下は 100−品質の推定
    private int WeaknessOf(Voice voice)
    {
        var index = Array.IndexOf(Voices, voice);
        return index < 0 || _marketValues.Length == 0 ? 0 : Weakness(_marketValues[_voiceMarket[index]], voice);
    }

    private static int Weakness(MapRegions.Values values, Voice voice)
    {
        if (values == null) return 0;
        switch (voice.Signal)
        {
            case SignalKind.Indoor:
            case SignalKind.Underground: return values.IndoorWeakness;
            case SignalKind.Congestion: return values.CongestionWeakness;
            default: return values.NoServiceWeakness;
        }
    }

    // 声の層（0 屋外・1 屋内・2 地下・3 混雑）。圏外の声は屋外
    private static int LayerOf(Voice voice) => voice.Signal == SignalKind.Indoor ? 1 : voice.Signal == SignalKind.Underground ? 2 : voice.Signal == SignalKind.Congestion ? 3 : 0;

    private static bool Estimated(Voice voice) => voice.Signal == SignalKind.Indoor || voice.Signal == SignalKind.Underground;

    // 弱さが 0 の種類の声は出さない（地点の札・印・線・状態の札をまとめて隠す）。声の頁は出ている声だけを送る
    private void RefreshVoices()
    {
        _shown.Clear();
        for (var i = 0; i < Voices.Length; i++)
        {
            // 声は選んでいる層（屋外・屋内・地下・混雑）の種類だけを出す（タスク 20261118-73e1fe2c）
            var on = WeaknessOf(Voices[i]) > 0 && LayerOf(Voices[i]) == _selectedLayer;
            if (on) _shown.Add(i);
            var display = on ? DisplayStyle.Flex : DisplayStyle.None;
            _pins[i].style.display = display;
            _conditionTags[i].style.display = display;
            foreach (var part in _voiceParts[i]) part.style.display = display;
        }
        if (_tab == 0) _page = Math.Min(_page, Math.Max(0, _shown.Count - 1));
        RefreshVoiceLegend();
    }

    // 凡例の番号は選んでいる層に出ている声の番号（3 つ以上の連続は a〜b・それ以外は「・」でつなぐ）。出ている声が無い層では札ごと隠す
    private void RefreshVoiceLegend()
    {
        if (_voiceLegendNum == null) return;
        // 出ている声が無い層は「なし」と書く（札ごと隠すと欄が空いて、表示が欠けたように見えた・検収 20261204）
        _voiceLegendNum.EnableInClassList("area__voice-legend-num--none", _shown.Count == 0);
        if (_shown.Count == 0)
        {
            _voiceLegendNum.text = L.T("なし");
            return;
        }
        var first = Voices[_shown[0]].Number;
        var last = Voices[_shown[_shown.Count - 1]].Number;
        var run = _shown.Count >= 3 && last - first == _shown.Count - 1;
        var numbers = new System.Collections.Generic.List<string>();
        foreach (var index in _shown) numbers.Add(Voices[index].Number.ToString(CultureInfo.InvariantCulture));
        _voiceLegendNum.text = run ? first + "〜" + last : string.Join(L.Sep, numbers);
    }

    private int PageCount(int tab) => tab == 0 ? Math.Max(1, _shown.Count) : PageCounts[tab];

    private void Build()
    {
        _root.Clear();
        _header = AppHeader.BuildMap("area");
        _root.Add(_header);
        // 見出しの州名の所は全国と 6 州のプルダウン（判断 20261118-13895201 の A）。押すと選び札が下に開く
        _picker = Button(AreaName(_areaIndex) + " ▼", TogglePicker, "area__state-picker");
        _root.Add(_picker);
        _pickerList = Box("area__state-list");
        for (var choice = -1; choice < MapRegions.Areas.Length; choice++)
        {
            var target = choice;
            _pickerList.Add(Button(AreaName(choice), () => SelectArea(target), "area__state-item"));
        }
        _pickerList.style.display = DisplayStyle.None;
        _root.Add(_pickerList);
        _layerHeading = Text(L.T("地図の表示"), "area__layer-heading");
        _root.Add(_layerHeading);
        _layerBox = BuildLayerTabs();
        _root.Add(_layerBox);
        _detailToggle = Button(L.T("声と数字"), TogglePanel, "area__detail-toggle");
        _root.Add(_detailToggle);
        _root.Add(BuildAtlas());
        _root.Add(BuildPanel());
        _root.Add(BuildFooter());
    }

    private VisualElement BuildLayerTabs()
    {
        var layers = Box("area__layers");
        for (var i = 0; i < LayerNames.Length; i++)
        {
            var index = i;
            // 乗った色は USS で描く（HoverTint が乗った時点の選んでいない色を貼り付けたまま残し、選んだ札が選んでいない色に見えた・検収 20261204）
            var tab = Button(LayerNames[i], () => SwitchLayer(index), "area__layer-tab area__layer-tab--" + i + " uss-hover");
            tab.EnableInClassList("area__layer-tab--active", i == _selectedLayer);
            _layerTabs[i] = tab;
            layers.Add(tab);
        }
        return layers;
    }

    // 地図の絵は 3D の地形（AreaTerrainView・裁定 20261203-b66d55ac）。地形は対局の種と見ている州から作る（AreaLayout・タスク 20261203-ac719603）。
    // 組めないときは PNG の絵のまま（USS の背景）と旧の置き場。GPU の文脈が失われて絵が消えたら Target が組み直すので、開くたびと州を替えるたびに差し替える
    private void RefreshTerrain()
    {
        var layout = AreaTerrainView.Failed ? AreaLayout.Legacy : LayoutFor(_areaIndex);
        var terrain = AreaTerrainView.Target(layout);
        if (terrain == null) layout = AreaLayout.Legacy;
        _baseArt.style.backgroundImage = terrain != null ? new StyleBackground(Background.FromRenderTexture(terrain)) : StyleKeyword.Null;
        _layout = layout;
        // 鉄道の無い州（島）では凡例の「鉄道」を出さない（線路が無いのに凡例にあり、見落としたと思われた・Sol の検収 20261205）
        foreach (var part in _root.Query(name: RailKeyName).ToList()) part.style.display = layout.NoRail ? DisplayStyle.None : DisplayStyle.Flex;
        var netWord = layout.Type == AreaLayout.Kind.Town ? L.T("太い線＝幹線・細い線＝支線") : layout.Place == AreaLayout.Market.Core ? L.T("大きい駅＝乗換駅") : string.Empty;
        foreach (var part in _root.Query<Label>(name: NetKeyName).ToList()) part.text = netWord;
        PlaceVoices();
    }

    private const string RailKeyName = "area-key-rail";
    private const string NetKeyName = "area-key-net";

    // 州の配置の入力: 電波の段（自社のカバー）と家の多さ（加入可能人口の順位）
    private AreaLayout LayoutFor(int areaIndex)
    {
        var level = MapRegions.CoverageLevel(_values);
        var houseLevel = 2;
        if (_values != null)
        {
            var rank = 0;
            foreach (var other in _marketValues) if (other != null && other.Addressable > _values.Addressable) rank++;
            houseLevel = rank <= 1 ? 2 : rank <= 3 ? 1 : 0;
        }
        var key = GameRun.PeekSeed + "|" + areaIndex + "|" + level + "|" + houseLevel;
        if (_layoutCache == null || _layoutCache.Key != key) _layoutCache = AreaLayout.For(GameRun.PeekSeed, areaIndex, level, houseLevel);
        return _layoutCache;
    }

    private AreaLayout _layoutCache;

    // 声の札・印・引き出し線・状態の札を置き、重ね絵の層を配置から描き直す
    private void PlaceVoices()
    {
        if (_layerArt == null) return;
        for (var i = 0; i < Voices.Length; i++)
        {
            var pin = _layout.Pins[i];
            var mark = _layout.Marks[i];
            PlaceCenter(_pins[i], pin.x, pin.y, 22f);
            PlaceCenter(_marks[i], mark.x, mark.y);
            PlaceLeader(_leaders[i], mark.x, mark.y, pin.x, pin.y);
            var tag = _layout.Tags[i];
            _conditionTags[i].style.left = tag.x;
            _conditionTags[i].style.top = tag.y;
            _conditionTags[i].style.width = tag.width;
        }
        _layerArt.Show(_layout, _selectedLayer);
    }

    private VisualElement BuildAtlas()
    {
        _atlas = Box("area__atlas");
        _holder = Box("area__holder");
        _holder.pickingMode = PickingMode.Ignore;
        _baseArt = Box("area__atlas-art");
        _baseArt.pickingMode = PickingMode.Ignore;
        RefreshTerrain();
        _holder.Add(_baseArt);
        _layerArt = new AreaLayerArt();
        _layerArt.AddToClassList("area__layer-art");
        _layerArt.AddToClassList("area__layer-art--" + LayerIds[_selectedLayer]);
        _holder.Add(_layerArt);
        for (var i = 0; i < Voices.Length; i++)
        {
            _voiceParts[i] = new System.Collections.Generic.List<VisualElement>();
            _leaders[i] = Ignore(Box("area__leader"));
            _voiceParts[i].Add(_leaders[i]);
            _holder.Add(_leaders[i]);
        }
        for (var i = 0; i < Voices.Length; i++)
        {
            _marks[i] = Ignore(Box("area__marker area__marker--" + MarkIcons[i]));
            _voiceParts[i].Add(_marks[i]);
            _holder.Add(_marks[i]);
        }
        for (var i = 0; i < Voices.Length; i++)
        {
            _conditionTags[i] = BuildConditionTag(i);
            _holder.Add(_conditionTags[i]);
        }
        RefreshConditionTags();
        for (var i = 0; i < Voices.Length; i++) _holder.Add(BuildPin(i));
        PlaceVoices();
        RefreshVoices();
        _atlas.Add(_holder);

        var frame = Box("area__atlas-frame");
        frame.pickingMode = PickingMode.Ignore;
        _atlas.Add(frame);
        _atlas.Add(BuildLegend());
        _atlas.Add(BuildKey());
        _atlas.Add(Ignore(Text(L.T("模式図"), "area__note")));
        _atlas.Add(BuildNational());
        return _atlas;
    }

    // 全国の絵（MapView.CoverageAtlas）を絵の枠の高さに縮めて真ん中に置き、左下に凡例。州名か陸を押すとその州を開く
    private VisualElement BuildNational()
    {
        _nationalView = Box("area__national map-atlas-host");
        var sheet = Resources.Load<StyleSheet>("Map/Map");
        if (sheet != null) _nationalView.styleSheets.Add(sheet);
        _coverageAtlas = new MapView.CoverageAtlas(SelectArea);
        var scale = AtlasHeight / MapGeometry.PlaneHeight;
        _coverageAtlas.style.scale = new Scale(new Vector2(scale, scale));
        _coverageAtlas.style.left = (FullWidth - MapGeometry.PlaneWidth * scale) / 2f;
        _nationalView.Add(_coverageAtlas);
        var legend = Box("area__national-legend");
        legend.Add(Ignore(Box("map__swatch map__swatch--coverage")));
        // 塗りは州の人口カバー率の分を人の多い所から置く（各社の実測で人口カバー率が面積カバー率より高い・@IT 2026-10・判断 20261206-1a767a57）。面積の割合と読まれた（Sol の検収 sol-3）
        legend.Add(Ignore(Text(L.T("＝自社の電波が届く所（人の多い所から）"), "area__national-word")));
        _nationalView.Add(legend);
        _nationalView.style.display = DisplayStyle.None;
        return _nationalView;
    }

    private static void PlaceCenter(VisualElement element, float x, float y, float half = 16f)
    {
        element.style.left = x - half;
        element.style.top = y - half;
    }

    private Button BuildPin(int index)
    {
        var voice = Voices[index];
        var pin = Button(string.Empty, () => SelectVoice(index), "area__pin");
        pin.name = "areaPin" + voice.Number;
        pin.Add(Ignore(Box("area__pin-ring")));
        pin.Add(Ignore(Box("area__pin-shadow")));
        pin.Add(Ignore(Text(voice.Number.ToString(), "area__pin-disc")));
        _pins[index] = pin;
        return pin;
    }

    private static VisualElement BuildConditionTag(int index)
    {
        var voice = Voices[index];
        return Ignore(Text(voice.Condition == L.T("屋内弱") ? L.T("屋内で弱い") : voice.Condition, "area__condition-tag"));
    }

    // 声の印と札を細い線で結ぶ
    private static void PlaceLeader(VisualElement line, float ax, float ay, float bx, float by)
    {
        var dx = bx - ax;
        var dy = by - ay;
        line.style.left = ax;
        line.style.top = ay - 1f;
        line.style.width = Mathf.Sqrt(dx * dx + dy * dy);
        line.style.rotate = new Rotate(Mathf.Atan2(dy, dx) * Mathf.Rad2Deg);
    }

    private static VisualElement BuildKey()
    {
        var key = Box("area__key");
        string[] words = { L.T("濃緑＝強（推定）"), L.T("淡黄＝弱（推定）"), L.T("鉄道"), L.T("地下圏外（丸＝経路）") };
        string[] swatches = { "area__sw--strong", "area__sw--weak", "area__sw--rail", "area__sw--dash" };
        var left = new[] { 4f, 4f };
        for (var i = 0; i < words.Length; i++)
        {
            var row = i < 3 ? 0 : 1;
            var swatch = BuildSwatch(swatches[i], i);
            if (i == 2) swatch.name = RailKeyName;
            swatch.style.left = left[row];
            swatch.style.top = 9f + 28f * row;
            key.Add(swatch);
            var width = words[i].Length * 14f;
            var swatchWidth = i == 3 ? 36f : i == 2 ? 28f : 18f;
            var label = Ignore(Text(words[i], "area__key-word"));
            if (i == 2) label.name = RailKeyName;
            label.style.left = left[row] + swatchWidth + 8f;
            label.style.top = 4f + 28f * row;
            label.style.width = width;
            key.Add(label);
            left[row] += swatchWidth + 8f + width + 4f;
        }
        // 型ごとの線と駅の見分けを凡例に書く（国土地理院の 2 万 5 千分 1 地形図図式は JR 線と JR 線以外・駅を別の記号にして凡例に載せる）。文は州を開くたびに入れる
        var net = Ignore(Text(string.Empty, "area__key-word"));
        net.name = NetKeyName;
        net.style.left = left[1];
        net.style.top = 4f + 28f;
        net.style.width = 180f;
        key.Add(net);
        return key;
    }

    // 凡例の見本（地図下の帯・記号の意味の紙で同じ物を使う）。kind: 2＝鉄道・3＝地下圏外
    private static VisualElement BuildSwatch(string cls, int kind)
    {
        var swatch = Ignore(Box("area__sw " + cls));
        if (kind == 2)
        {
            for (var tie = 0; tie < 4; tie++) swatch.Add(Ignore(Box("area__sw-rail-tie area__sw-rail-tie--" + tie)));
            for (var d = 0; d < 3; d++)
            {
                var dash = Ignore(Box("area__sw-dash"));
                dash.style.left = 2f + 5f * d;
                swatch.Add(dash);
            }
        }
        if (kind == 3)
        {
            for (var d = 0; d < 3; d++)
            {
                var dash = Ignore(Box("area__sw-dash area__sw-dash--red"));
                dash.style.left = new[] { 0f, 7f, 28f }[d];
                swatch.Add(dash);
            }
            swatch.Add(Ignore(Box("area__sw-node")));
        }
        return swatch;
    }

    private VisualElement BuildLegend()
    {
        var legend = Box("area__legend");
        _voiceLegendNum = Text(string.Empty, "area__voice-legend-num");
        _voiceLegendNum.pickingMode = PickingMode.Ignore;
        legend.Add(_voiceLegendNum);
        legend.Add(Ignore(Text(L.T("お客様の声"), "area__voice-legend-word")));
        string[] words = { L.T("圏外地点"), L.T("弱い"), L.T("混雑") };
        string[] icons = { "out", "weak", "busy" };
        float[] lefts = { 138f, 224f, 284f };
        float[] widths = { 82f, 56f, 56f };
        // 日本語以外は語が長いので、凡例の札の幅を広げる（Congestion は 69px・字は 26px の絵の右）
        if (!L.IsJapanese)
        {
            lefts = new[] { 138f, 224f, 288f };
            widths = new[] { 82f, 60f, 100f };
            legend.style.width = 396f;
        }

        for (var i = 0; i < words.Length; i++)
        {
            var item = Box("area__legend-item");
            item.style.left = lefts[i];
            item.style.width = widths[i];
            if (icons[i] == "out")
            {
                var ring = Ignore(Box("area__legend-icon area__legend-icon--out"));
                ring.Add(Ignore(Box("area__legend-out-art area__marker--out")));
                item.Add(ring);
            }
            else
                item.Add(Ignore(Box("area__legend-icon area__marker--" + icons[i])));
            var word = Ignore(Text(words[i], "area__legend-word"));
            word.style.width = widths[i] - 26f;
            item.Add(word);
            legend.Add(item);
        }
        RefreshVoiceLegend();
        return legend;
    }

    private VisualElement BuildPanel()
    {
        _panelWrap = Box("area__panel-wrap");
        _panelWrap.Add(Box("area__panel-shadow"));
        var panel = Box("area__panel");
        panel.Add(Ignore(Box("area__panel-paper")));
        panel.Add(Ignore(Box("area__paperclip")));
        _panelHeading = Text(string.Empty, "area__panel-heading");
        panel.Add(_panelHeading);
        panel.Add(PaperClose.Create(TogglePanel, shiftLeft: true));
        for (var i = 0; i < TabNames.Length; i++)
        {
            var index = i;
            var tab = Button(TabNames[i], () => OpenPanel(index, 0), "area__panel-tab area__panel-tab--" + i);
            _panelTabs[i] = tab;
            panel.Add(tab);
        }
        _panelBody = Box("area__panel-body");
        panel.Add(_panelBody);
        _panelNav = Box("area__panel-nav");
        // 頁送りはほかの画面と同じ ‹ ›（タスク 20261118-73e1fe2c）
        _panelNav.Add(Button("‹", () => StepPage(-1), "area__panel-step area__panel-step--prev"));
        _panelCount = Text(string.Empty, "area__panel-count");
        _panelNav.Add(_panelCount);
        _panelNav.Add(Button("›", () => StepPage(1), "area__panel-step area__panel-step--next"));
        panel.Add(_panelNav);
        _panelWrap.Add(panel);
        return _panelWrap;
    }

    private VisualElement BuildFooter()
    {
        var footer = Box("area__footer");
        footer.Add(Ignore(Box("area__footer-line")));
        _president = President.Line(PresidentLine());
        _president.style.left = 12f;
        _president.style.top = 0f;
        footer.Add(_president);
        return footer;
    }

    private string PresidentLine()
    {
        if (_national) return L.T("州を押すと、その州の街の電波を見られる。");
        // 根拠: ui-policy.md 画面の文 4（次にすることを一言で言う）。根拠・関連の提案の面では、戻る操作を言う
        if (_subView != 0) return L.T("「声に戻る」で声を読み直せる。");
        // 出ている声が無い層で「番号を押して」と言うと、無い番号を探させた（検収 20261204）
        if (_shown.Count == 0) return L.T("この層には声が出ていない。ほかの層を選ぶ。");
        switch (_selectedLayer)
        {
            case 1: return L.T("番号を押して、屋内の声を読む。");
            case 2: return L.T("番号を押して、地下の声を読む。");
            case 3: return L.T("番号を押して、混雑の声を読む。");
            default: return L.T("番号を押して、圏外の声を読む。");
        }
    }

    private void RenderPanel()
    {
        for (var i = 0; i < _panelTabs.Length; i++)
            _panelTabs[i].EnableInClassList("area__panel-tab--active", i == _tab);
        _panelBody.Clear();
        if (_subView != 0)
        {
            if (_subView == 1) BuildBasisPage();
            else BuildRelatedPage();
            _panelNav.style.display = DisplayStyle.None;
            return;
        }
        switch (_tab)
        {
            case 0:
                if (_shown.Count == 0) BuildNoVoicePage();
                else BuildVoicePage(Voices[_shown[_page]]);
                break;
            case 1:
                if (_page == 0) BuildQualityPage();
                else BuildComparisonPage();
                break;
            default: BuildLegendPage(); break;
        }
        var pages = PageCount(_tab);
        _panelNav.style.display = pages > 1 ? DisplayStyle.Flex : DisplayStyle.None;
        _panelCount.text = L.F("{0}／{1}", (_page + 1), pages);
    }

    private void Line(string text, string classes, float top, float height, float left = 0f, float width = 320f)
    {
        var label = Text(text, classes);
        label.style.left = left;
        label.style.top = top;
        label.style.width = width;
        label.style.height = height;
        _panelBody.Add(label);
    }

    private void BuildVoicePage(Voice voice)
    {
        _panelHeading.text = L.T("地点の声");
        Line(L.F("{0}　お客様の声", voice.Number.ToString("00")), "area__p-meta", 0, 18);
        Line(PlaceOf(voice), "area__p-place", 26, 21);
        Line("「" + MessageOf(voice) + "」", "area__p-quote", 56, 27);
        Line(L.F("{0} ／ {1} ／ 弱さ {2}{3}", KindOf(voice), voice.Condition, WeaknessOf(voice), (Estimated(voice) ? L.T("（推定）") : string.Empty)), "area__p-meta", 94, 18);
        // 根拠: fullgame-flow.md H5（TOC 103 行「評判と精度→根拠／関連稟議」）。入口は声の紙の中に 1 か所ずつ（ui-policy 原則 4）
        _panelBody.Add(Button(L.T("根拠を見る ›"), () => OpenSub(1), "area__p-link area__p-link--basis"));
        // 根拠: fullgame-flow.md H5（TOC 103 行「関連稟議」）と unity-ui-design.md 214 行（根拠を見る）の並び
        _panelBody.Add(Button(L.T("関連の稟議を見る ›"), () => OpenSub(2), "area__p-link area__p-link--related"));
    }

    // 声の出ない州（4 種の弱さがどれも 0）
    private void BuildNoVoicePage()
    {
        _panelHeading.text = L.T("地点の声");
        Line(L.T("この州では、電波の弱さの声が出ていない。"), "area__p-meta", 0, 18);
    }

    // 州の自社網。面積・速度は Core に量が無いので出さない（DEFER(D-33)）。屋内・地下は詳細品質が無いので通信品質からの推定（ringi-spec §11.3）
    private void BuildQualityPage()
    {
        // 見出しは頁を送っても「電波の数字」のまま。頁の中身は 1 行目の小さな字（自社網・他社比較）で言う（タスク 20261118-73e1fe2c）
        _panelHeading.text = L.T("電波の数字");
        Line(L.T("自社網"), "area__p-meta", 0, 18, 0, 160);
        Line(L.T("人口カバー率"), "area__p-meta", 22, 18);
        Line(MapRegions.CoverageText(_values), "area__p-big", 40, 39);
        var bar = Box("area__p-bar");
        var fill = Box("area__p-bar-fill");
        fill.style.width = new Length(_values == null ? 0f : _values.CoverageBp / 100f, LengthUnit.Percent);
        bar.Add(fill);
        bar.style.top = 84;
        _panelBody.Add(bar);
        string[] metrics = _values == null
            ? new[] { L.F("通信品質　{0}", MapRegions.NoValue) }
            : new[]
            {
                L.F("通信品質　{0}／100", _values.QualityPct),
                L.F("屋内・地下の弱さ　{0}（推定）", _values.IndoorWeakness),
                L.F("設備の使用率　{0}%", _values.UtilizationPct),
                L.F("混雑度　{0}", _values.CongestionWeakness),
            };
        for (var i = 0; i < metrics.Length; i++) Line(metrics[i], "area__p-metric", 96 + i * 24, 22);
    }

    // この州の全社（自社と、加入者のいる他社）を Core の値で比べる。1 行 1 社・列は指標（タスク 20261118-73e1fe2c「1社としか比べていない」）
    private void BuildComparisonPage()
    {
        _panelHeading.text = L.T("電波の数字");
        Line(L.T("他社比較"), "area__p-meta", 0, 18, 0, 160);
        var companies = new System.Collections.Generic.List<int> { MapRegions.Player };
        if (_values != null)
            foreach (var share in _values.Shares)
                if (share.Company != MapRegions.Player && share.Subs > 0 && !companies.Contains(share.Company)) companies.Add(share.Company);
        string Value(Func<int, string> value, int company) => _world == null ? MapRegions.NoValue : value(company);
        // その州の値（全国の平均は全国地図の画面で見る）
        var markets = new System.Collections.Generic.List<int> { _state.Market };
        string Coverage(int c)
        {
            decimal sum = 0, w = 0;
            foreach (var m in markets) { var n = (decimal)_marketValues[m].Addressable; sum += _world.Cov[WorldState.IdxCM(c, m)].Raw * 100m / Fx.OneRaw * n; w += n; }
            return w <= 0 ? MapRegions.NoValue : (sum / w).ToString("0", CultureInfo.InvariantCulture) + "%";
        }
        string Quality(int c)
        {
            decimal sum = 0, w = 0;
            foreach (var m in markets) { var n = (decimal)_marketValues[m].Addressable; sum += QualityIndex.Quality100(_world, c, m).Raw / Fx.OneRaw * n; w += n; }
            return w <= 0 ? MapRegions.NoValue : (sum / w).ToString("0", CultureInfo.InvariantCulture);
        }
        string Price(int c)
        {
            decimal sum = 0, w = 0;
            foreach (var m in markets)
            {
                if (!CoreLoop.TryWeightedPriceCuOf(_world, c, m, out var cu)) continue;
                var n = (decimal)Math.Max(1L, CoreLoop.SubsInMarketOf(_world, c, m));
                sum += (decimal)(cu / global::Money.CuPerDollar) * n;
                w += n;
            }
            return w <= 0 ? MapRegions.NoValue : (sum / w).ToString("0.0", CultureInfo.InvariantCulture);
        }
        string Share(int c)
        {
            long own = 0;
            foreach (var m in markets) own += CoreLoop.SubsInMarketOf(_world, c, m);
            return _values == null ? MapRegions.NoValue : MapRegions.ShareText(own, _values.TotalSubs);
        }
        string[] heads = { L.T("会社"), L.T("カバー"), L.T("品質"), L.T("料金（ドル）"), L.T("シェア") };
        // 右寄せの字。日本語の「料金（ドル）」は 72px で枠 64px を左へはみ出すので、品質の列を 8px 左へ寄せて重ならせない（モンキーテスト B-042。日本語以外は Terms.Fit が枠に縮める）
        float[] lefts = { 0f, 96f, 144f, 196f, 262f };
        float[] widths = { 94f, 54f, 42f, 64f, 58f };
        void Row(int index, string[] cells, bool head, bool own)
        {
            for (var c = 0; c < cells.Length; c++)
            {
                var cell = Text(cells[c], "area__cmp-cell" + (head ? " area__cmp-head" : string.Empty) + (own && !head ? " area__cmp-own" : string.Empty));
                cell.style.position = Position.Absolute;
                cell.style.left = lefts[c];
                cell.style.width = widths[c];
                cell.style.top = 26 + index * 24;
                _panelBody.Add(cell);
            }
        }
        Row(0, heads, true, false);
        for (var i = 0; i < companies.Count && i < 5; i++)
        {
            var c = companies[i];
            var name = c == MapRegions.Player ? L.T("自社") : WorldNames.Company(c);
            Row(i + 1, new[] { name, Value(Coverage, c), Value(Quality, c), Value(Price, c), Value(Share, c) }, false, c == MapRegions.Player);
        }
    }

    // 基地局・道路・混雑区域・屋内弱は部品が無く地図の絵（h5-atlas・h5-layer-*）に焼き込まれているため、USS で絵の一部を切り出す
    private static readonly (string Word, string Meaning, string Symbol)[] LegendRows =
    {
        (L.T("電波の強さ"), L.T("左が弱く、右が強い"), "strength"),
        (L.T("基地局"), L.T("電波を出す設備"), "tower"),
        (L.T("道路"), L.T("町と町をつなぐ道"), "road"),
        (L.T("鉄道"), L.T("駅から駅へ走る線路"), "rail"),
        (L.T("混雑区域"), L.T("夕方に人が集まり遅くなる区域"), "congestion"),
        (L.T("地下圏外"), L.T("地下で圏外の経路（丸は経路の点）"), "underground"),
        (L.T("屋内弱"), L.T("建物の中で電波が弱い区域"), "indoor")
    };

    private void BuildLegendPage()
    {
        _panelHeading.text = L.T("記号の意味");
        var scroll = new ScrollView(ScrollViewMode.Vertical) { mouseWheelScrollSize = LegendRowHeight };
        scroll.AddToClassList("area__legend-scroll");
        scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
        foreach (var row in LegendRows)
        {
            var line = Box("area__legend-row");
            var symbol = Ignore(Box("area__legend-symbol"));
            if (row.Symbol == "strength")
            {
                var weak = BuildSwatch("area__sw--weak", 0);
                weak.style.left = 14f;
                var strong = BuildSwatch("area__sw--strong", 1);
                strong.style.left = 48f;
                var arrow = Ignore(Text("→", "area__legend-arrow"));
                symbol.Add(weak);
                symbol.Add(arrow);
                symbol.Add(strong);
                weak.style.top = strong.style.top = 17f;
            }
            else if (row.Symbol == "rail" || row.Symbol == "underground")
            {
                var swatch = BuildSwatch(row.Symbol == "rail" ? "area__sw--rail" : "area__sw--dash", row.Symbol == "rail" ? 2 : 3);
                swatch.style.left = row.Symbol == "rail" ? 26f : 22f;
                swatch.style.top = 17f;
                symbol.Add(swatch);
            }
            else
            {
                symbol.AddToClassList("area__legend-symbol--" + row.Symbol);
            }
            line.Add(symbol);
            var meaning = Ignore(Text(row.Word + "\n" + row.Meaning, "area__legend-meaning"));
            line.Add(meaning);
            scroll.Add(line);
        }
        scroll.Add(Text(L.T("地図の記号は略図で、実際の電波とは違う。"), "area__p-meta area__legend-note"));
        _panelBody.Add(scroll);
    }

    private void SwitchLayer(int index)
    {
        if (_layerChanging || index == _selectedLayer) return;
        _layerChanging = true;
        _layerArt.RemoveFromClassList("area__layer-art--" + LayerIds[_selectedLayer]);
        _selectedLayer = index;
        RefreshKey();
        RefreshConditionTags();
        _layerArt.AddToClassList("area__layer-art--" + LayerIds[_selectedLayer]);
        _layerArt.Show(_layout, _selectedLayer);
        for (var i = 0; i < _layerTabs.Length; i++)
            _layerTabs[i].EnableInClassList("area__layer-tab--active", i == _selectedLayer);
        _layerArt.style.opacity = 0f;
        _layerArt.experimental.animation.Start(0f, 1f, LayerMilliseconds, (element, t) => element.style.opacity = t)
            .OnCompleted(() =>
            {
                _layerArt.style.opacity = StyleKeyword.Null;
                _layerChanging = false;
            });
        // 声は層の種類だけを出すので、層を替えたら出し直す。声の頁を開いていれば 1 件目から
        RefreshVoices();
        President.SetLine(_president, PresidentLine());
        if (_panelOpen && _tab == 0) OpenPanel(0, 0);
        else SetSelectedVoice(-1);
    }

    // 屋内・地下・混雑の層では、その層の声の札だけを濃く残す（屋外と比較は全部の声が対象）
    private void RefreshConditionTags()
    {
        for (var i = 0; i < Voices.Length; i++)
        {
            var voice = Voices[i];
            var inLayer = _selectedLayer switch
            {
                1 => voice.Condition == L.T("屋内弱"),
                2 => voice.Kind == L.T("地下鉄"),
                3 => voice.Condition == L.T("夕方の混雑"),
                _ => true
            };
            _conditionTags[i].EnableInClassList("area__condition-tag--dim", !inLayer);
        }
    }

    // 地の色と線の凡例は屋外の絵の説明なので、ほかの層と詳細パネルを開いている間は隠す
    private void RefreshKey()
    {
        var key = _atlas?.Q(className: "area__key");
        if (key != null) key.style.display = _panelOpen || _selectedLayer != 0 ? DisplayStyle.None : DisplayStyle.Flex;
    }

    private void TogglePanel()
    {
        if (_panelOpen) ClosePanel();
        else OpenPanel(_tab, _page);
    }

    private void OpenPanel(int tab, int page)
    {
        _subView = 0;
        _tab = tab;
        _page = page;
        if (tab == 0) SetSelectedVoice(page);
        RenderPanel();
        var wasOpen = _panelOpen;
        _panelOpen = true;
        if (!wasOpen) _panelWrap.style.display = DisplayStyle.Flex;
        RefreshKey();
        Refit();
        President.SetLine(_president, PresidentLine());
    }

    private void ClosePanel()
    {
        _panelOpen = false;
        // 閉じた後に根拠・関連の一言を残さない（PresidentLine は _subView を見る）
        _subView = 0;
        RefreshKey();
        Refit();
        President.SetLine(_president, PresidentLine());
    }

    // index は声の番号の並び（Voices）。頁は出ている声の並び（_shown）
    private void SelectVoice(int index)
    {
        OpenPanel(0, Math.Max(0, _shown.IndexOf(index)));
    }

    private void StepPage(int delta)
    {
        var pages = PageCount(_tab);
        OpenPanel(_tab, (_page + delta + pages) % pages);
    }

    private void SetSelectedVoice(int page)
    {
        _selectedVoice = page >= 0 && page < _shown.Count ? _shown[page] : -1;
        for (var i = 0; i < _pins.Length; i++)
            _pins[i].EnableInClassList("area__pin--selected", i == _selectedVoice);
        if (_selectedVoice >= 0)
        {
            var ring = _pins[_selectedVoice].Q(className: "area__pin-ring");
            ring.style.opacity = 0f;
            ring.experimental.animation.Start(0f, 1f, RingMilliseconds, (element, t) => element.style.opacity = t)
                .OnCompleted(() => ring.style.opacity = StyleKeyword.Null);
        }
    }

    // 詳細を開くと地図は 568 幅に収め、選んだ地点（なければ街の中心）が見える位置まで絵を送る
    private void Refit()
    {
        var width = _panelOpen ? FitWidth : FullWidth;
        var focus = _selectedVoice >= 0 && _tab == 0 ? _layout.Pins[_selectedVoice].x : _layout.CityFocusX;
        var left = _panelOpen ? Mathf.Clamp(width / 2f - focus, width - FullWidth, 0f) : 0f;
        var alpha = _panelOpen ? 1f : 0f;
        var width0 = _curWidth;
        var left0 = _curLeft;
        var alpha0 = _curAlpha;
        // 終わった動きは回収され、回収後の Stop は例外になる（common-rules.md の動きの扱い）。先に参照を外してから止める
        var previous = _fitAnim;
        _fitAnim = null;
        previous?.Stop();
        var animation = _root.experimental.animation.Start(0f, 1f, PanelMilliseconds, (element, t) =>
        {
            _curWidth = Mathf.Lerp(width0, width, t);
            _curLeft = Mathf.Lerp(left0, left, t);
            _curAlpha = Mathf.Lerp(alpha0, alpha, t);
            _atlas.style.width = _curWidth;
            _holder.style.left = _curLeft;
            _panelWrap.style.opacity = _curAlpha;
            _panelWrap.style.translate = new Translate(24f * (1f - _curAlpha), 0f);
        });
        _fitAnim = animation;
        animation.OnCompleted(() =>
        {
            if (_fitAnim == animation) _fitAnim = null;
            if (!_panelOpen) _panelWrap.style.display = DisplayStyle.None;
        });
    }

    // 根拠: fullgame-flow.md H5（TOC 103 行「屋外／屋内／地下／混雑、評判と精度→根拠／関連稟議」）。根拠と関連の提案は、声の紙の中で面を入れ替えて開く（ui-policy 原則 8）
    private void OpenSub(int kind)
    {
        _subView = kind;
        RenderPanel();
        President.SetLine(_president, PresidentLine());
    }

    // 根拠: ui-policy.md 型 11（戻るは開いている面を閉じるだけ・元の声に戻る）
    private void CloseSub()
    {
        _subView = 0;
        RenderPanel();
        President.SetLine(_president, PresidentLine());
    }

    private void BuildBasisPage()
    {
        _panelHeading.text = L.T("根拠：数字の出所");
        _panelBody.Add(Button(L.T("‹ 声に戻る"), CloseSub, "area__p-back"));
        for (var i = 0; i < BasisRows.Length; i++)
        {
            var top = 40f + 30f * i;
            // 根拠: fullgame-flow.md H5（TOC 103 行の「屋外／屋内／地下／混雑」）。行の見出しは地図の層の名（LayerNames）と同じ
            Line(BasisRows[i].Layer, "area__p-layer", top, 20f, 0f, 52f);
            // 根拠: unity-ui-design.md 370 行（屋内・地下の推定は「推定」と分かる表示）と 270 行（推定は斜線と札）。出所の文は根拠: なし（一通りの段・未裏取り）
            Line(BasisRows[i].Source, "area__p-source", top, 20f, 60f, 260f);
        }
        // 根拠: fullgame-flow.md 56 行（声は実測／推定／不明）と unity-ui-design.md 270 行（不明は専用の色・説明で表す）
        Line(L.T("弱さは 0〜100。屋内・地下は推定。"), "area__p-meta", 170f, 18f);
    }

    // 州（Core の市場）で承認済みの設備の稟議（MapRegions.Plans・地図の地域報告と同じ）
    private void BuildRelatedPage()
    {
        _panelHeading.text = L.T("関連の稟議");
        _panelBody.Add(Button(L.T("‹ 声に戻る"), CloseSub, "area__p-back"));
        var values = _selectedVoice >= 0 && _marketValues.Length > 0 ? _marketValues[_voiceMarket[_selectedVoice]] : _values;
        if (values == null || values.Plans.Count == 0)
        {
            Line(L.T("この州の承認済みの設備の稟議はありません"), "area__p-meta", 40f, 18f);
            return;
        }
        for (var i = 0; i < Math.Min(5, values.Plans.Count); i++)
            Line(ProposalBridge.ListTitleOfState(values.Plans[i]), "area__p-meta", 40f + 24f * i, 18f);
    }

    private static VisualElement Ignore(VisualElement element)
    {
        element.pickingMode = PickingMode.Ignore;
        return element;
    }

    private static VisualElement Box(string classNames)
    {
        var element = new VisualElement();
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) element.AddToClassList(className);
        return element;
    }

    private static Label Text(string value, string classNames)
    {
        var label = new Label(value);
        label.AddToClassList("area__label");
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) label.AddToClassList(className);
        return label;
    }

    private static Button Button(string text, Action action, string classNames)
    {
        var button = new Button(action) { text = text, focusable = false };
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) button.AddToClassList(className);
        return button;
    }
}
