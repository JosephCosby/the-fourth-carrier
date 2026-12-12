using UnityEngine;
using UnityEngine.UIElements;

// 開発用の画面の札（右下の「番号 名前」）。番号と名前は docs/showcase/screen-ids.md と揃える。
// 出るのは、起動の語 debugtag（撮影・Editor のバッチは -opts debugtag、WebGL は URL の &debugtag）があるとき、
// またはタイトルの設定で保存したオンのとき。既定はオフ（出荷時に出さない）。
public static class ScreenTag
{
    private const string SavedKey = "CarrierMock.DebugTag";
    private const string Word = "debugtag";
    private const string ElementName = "screenTag";

    private static bool? _enabled;
    private static Label _tag;
    private static Entry _shown;
    private static Entry _placedFor;
    private static int _frames;
    private static string _build;

#if UNITYROOM
    private const bool UnityRoomDefined = true;
#else
    private const bool UnityRoomDefined = false;
#endif

    // 公開先（UNITYROOM）の版は札を出さず、保存の値も読まない（一度オンにした人のブラウザに値が残るため）。判定の表は検査が引数で確かめる
    public static bool Allowed(bool unityRoomDefined, bool word, bool saved) => !unityRoomDefined && (word || saved);

    public static bool Enabled => _enabled ??= Allowed(UnityRoomDefined, LaunchOptions.Has(Word), !UnityRoomDefined && LaunchOptions.GetInt(SavedKey, 0) != 0);

    // 語が付いた起動では保存しない（撮影の値が次の起動へ残らないように）。語の起動での切り替えは、その起動の中だけ効く
    public static void SetEnabled(bool value)
    {
        _enabled = value;
        if (!LaunchOptions.Has(Word)) LaunchOptions.SetInt(SavedKey, value ? 1 : 0);
    }

    // 画面（View の Root）に番号と名前を付ける。画面を作るコンストラクタで 1 回だけ呼ぶ
    public static void Mark(VisualElement screen, int number, string name)
    {
        screen.userData = new Entry(number, name);
    }

    // 付いている「NN 名前」。無ければ null
    public static string MarkOf(VisualElement screen)
    {
        return screen.userData is Entry entry ? entry.Label : null;
    }

    // Esc の閉じ先を選ぶ前に札を外す（PaperClose.CloseTop は根の直下で最後に見える物を選ぶため）
    public static void Detach()
    {
        _tag?.RemoveFromHierarchy();
    }

    // host の中で一番上に描かれている番号付きの画面の札を出す。オフのときは札を外す（要素ごと作らない）
    public static void Refresh(VisualElement host)
    {
        if (!Enabled)
        {
            Detach();
            return;
        }

        _tag ??= Create();
        if (_tag.parent != host) host.Add(_tag);
        else if (host[host.childCount - 1] != _tag) _tag.BringToFront();

        // 画面が変わったときだけ文字を作り直す（毎フレームの文字列の連結を避ける）
        var top = FindTop(host);
        if (!ReferenceEquals(top, _shown) || string.IsNullOrEmpty(_tag.text))
        {
            _shown = top;
            _placedFor = null;
            _tag.text = (top == null ? L.T("番号なし") : top.Label) + Build;
        }

        // 押しボタンの字を隠さない隅へ置く。画面が変わったとき、と 30 回に 1 回（画面の中の幕の出入り）だけ調べる
        _frames++;
        if (!ReferenceEquals(_placedFor, _shown) || _frames % 30 == 0) Place(host);
    }

    // 札の置き場の候補（右下→左下→右上→左上）。押しボタン・文字に重なる広さが一番小さい隅へ置く（同点は先の隅）。ボタンは文字の 10 倍の重みで数える
    private static void Place(VisualElement host)
    {
        var area = host.worldBound;
        var width = _tag.resolvedStyle.width;
        var height = _tag.resolvedStyle.height;
        if (area.width <= 0 || float.IsNaN(width) || width <= 0 || float.IsNaN(height) || height <= 0) return;

        _placedFor = _shown;
        var best = 0;
        var bestScore = float.MaxValue;
        for (var corner = 0; corner < 4; corner++)
        {
            var right = corner == 0 || corner == 2;
            var bottom = corner < 2;
            var rect = new Rect(right ? area.xMax - 8 - width : area.x + 8, bottom ? area.yMax - 6 - height : area.y + 6, width, height);
            var score = Overlap(host, rect);
            if (score >= bestScore) continue;
            best = corner;
            bestScore = score;
        }

        Apply(best == 0 || best == 2, best < 2);
    }

    // 札の矩形が、見えている押しボタン（重み 10）・文字（重み 1）と重なる広さの合計
    private static float Overlap(VisualElement host, Rect rect)
    {
        var total = 0f;
        host.Query<TextElement>().ForEach(text =>
        {
            if (text == _tag || string.IsNullOrEmpty(text.text)) return;
            if (text.resolvedStyle.display == DisplayStyle.None || text.resolvedStyle.visibility == Visibility.Hidden || text.resolvedStyle.opacity < 0.01f) return;
            var bound = text.worldBound;
            if (bound.width <= 0 || bound.height <= 0 || !bound.Overlaps(rect)) return;
            var w = Mathf.Min(bound.xMax, rect.xMax) - Mathf.Max(bound.x, rect.x);
            var h = Mathf.Min(bound.yMax, rect.yMax) - Mathf.Max(bound.y, rect.y);
            total += w * h * (text is Button ? 10f : 1f);
        });
        return total;
    }

    private static void Apply(bool right, bool bottom)
    {
        _tag.style.right = right ? 8 : StyleKeyword.Auto;
        _tag.style.left = right ? StyleKeyword.Auto : 8;
        _tag.style.bottom = bottom ? 6 : StyleKeyword.Auto;
        _tag.style.top = bottom ? StyleKeyword.Auto : 6;
    }

    // ビルドの番号（build-and-shoot.sh が CARRIER_BUILD で bundleVersion に入れる）。既定の 1.0 のときは出さない
    private static string Build => _build ??= string.IsNullOrEmpty(Application.version) || Application.version == "1.0"
        ? string.Empty
        : L.F("　ビルド {0}", Application.version);

    private static Label Create()
    {
        var tag = new Label { name = ElementName, pickingMode = PickingMode.Ignore };
        tag.AddToClassList("screen-tag");
        // 札は開発用の正式な名前を出す（業務の言葉の置き換えを受けないと、表と字が揃う）
        tag.AddToClassList(Terms.NoConvertClass);
        var sheet = Resources.Load<StyleSheet>("Title/Title");
        if (sheet != null) tag.styleSheets.Add(sheet);
        return tag;
    }

    // 描画の順で一番上の、表示されている番号付きの画面。子を後ろから見るので、重なって上に出ている物が先に当たる
    private static Entry FindTop(VisualElement element)
    {
        for (var index = element.childCount - 1; index >= 0; index--)
        {
            var child = element[index];
            if (child == _tag || child.style.display == DisplayStyle.None) continue;
            var found = FindTop(child);
            if (found != null) return found;
        }

        return element.userData as Entry;
    }

    private sealed class Entry
    {
        private readonly int _number;
        private readonly string _name;

        public Entry(int number, string name)
        {
            _number = number;
            _name = name;
        }

        public string Label => _number.ToString("00") + " " + _name;
    }
}
