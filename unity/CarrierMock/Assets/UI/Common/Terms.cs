using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

// 画面に出す業務の言葉をユーザーの統合案にそろえる（bd KI-vsydk・タスク 20261013-f70ecfa1）。
// 画面のコードは正式な業務の言葉（稟議・決裁など）で書き、表示の直前にここで置き換える。
// 置き換えは MeetingController.LateUpdate が毎フレーム字の要素をなめて当てる（コードが後から書き換えた字にも当たるように）。
public static partial class Terms
{
    public const string NoConvertClass = "terms-no-convert";

    private const string FriendlyPreferenceKey = "CarrierMock.Terms.Friendly";
    private static bool? _friendly;

    // 既定は正式な言葉（稟議・決裁・合議など）。やさしい言葉はタイトルの設定で選ぶ
    public static bool UseFriendlyWords => _friendly ??= LaunchOptions.GetInt(FriendlyPreferenceKey, 0) != 0;

    public static void SetUseFriendlyWords(bool value)
    {
        _friendly = value;
        LaunchOptions.SetInt(FriendlyPreferenceKey, value ? 1 : 0);
    }

    // 1 語ずつの置き換え。画面ごとの言い回し（語の置き換えだけでは不自然になる文）は Terms*.cs の各表に書く。
    // 長い語から順に当てるので「稟議書」と「稟議」のように重なってよい。統合案で正式な言葉のまま残す語
    // （可決・否決・議決・差し戻し・改定・次期）は表に入れない。
    private static readonly (string Formal, string Shown)[] Words =
    {
        ("操作の案内", "チュートリアル"),
        ("稟議書", "提案書"), ("稟議", "提案"),
        ("未決箱", "判断待ち"), ("未決", "判断待ち"),
        ("決裁規程", "承認のルール"), ("決裁者", "承認者"), ("決裁", "承認"),
        ("現行規程", "今のルール"), ("規程", "ルール"),
        ("判定額", "基準額"),
        ("試走", "お試し"),
        ("専決", "単独承認"), ("確認印", "読んだ印"),
        ("起案者", "提案者"), ("起案", "提案"),
        ("合議", "相談"),
        ("定款", "会社の規則"),
        ("職務報告", "仕事の報告"),
        ("採決", "投票"),
        ("懸念", "心配"),
        ("継続審議", "次回に持ち越し"),
        ("追認", "後から承認"),
        ("異議期限", "反対意見の期限"), ("異議", "反対意見"),
        ("施行中", "実施中"), ("施行", "実施"),
        ("減収", "収入減"), ("増収", "収入増"),
        ("原契約", "元の契約"),
        ("人物評", "人物の評価"),
        ("議案", "議題"),
    };

    // 「？」で開く説明札（President.ShowTerm）。鍵と本文は正式な業務の言葉で書く（表示の直前に上の表が置き換える）。出典: docs/governance/goal-system.md §1・docs/showcase/fullgame-flow.md「確保済み」の節・
    // docs/governance/ringi-spec.md §能力・各画面の既存の注記（回覧・決裁規程）。1 行は 14px で 32 字以内。
    private static readonly Dictionary<string, string[]> Explanations = new Dictionary<string, string[]>
    {
        ["確保済み"] = new[] { "承認して取り置いたお金。", "現金からはまだ消えないが、ほかの案には使えない。", "四半期末の実行で現金が動く。" },
        ["使える額"] = new[] { "これから追加で承認できる残りのお金。", "現金から確保済みを引いた額。", "承認すると確保済みが増え、使える額が減る。" },
        ["差し戻し"] = new[] { "左は差し戻した回数、右は差し戻せる上限。", "上限の3回に達すると、差し戻せなくなる。" },
        ["確認印"] = new[] { "読んだことを示す印。承認ではない。", "押すと、反対意見が書けるようになる。", "未読が残っても経営会議へ進める。" },
        // 経営会議の方針の表（MeetingController・policy.md の重みと起案の得点）
        ["使える重み"] = new[] { "方針に配れる力。全部で6、1つに3まで。", "重みを置いた方針に合う稟議が、次の四半期に出やすくなる。", "右の「届く稟議」は、その稟議の増え方の見込み。", "使い切らずに進んでもよい。" },
        ["年度計画"] = new[] { "毎年度の初めに取締役会が出す計画。", "目標2つと安全条件1つで、年度末に判定する。", "未達と不信は、解職議案につながる。" },
        ["目標"] = new[] { "年度計画で判定する数字。1年目は①売上だけで、前の年を保つ。", "2年目から①売上②EBITDA の伸び。上場の次の年から③ROE。", "目標の達成度は100%以上で達成、80%未満で未達。", "維持目標は目標との差、成長目標は基準からの伸びで判定。" },
        ["執行役員"] = new[] { "社長の下で、決められた金額までの承認を任される役員。", "取締役（取締役会で議決に加わる役員）とは別の立場。" },
        ["持ち越し"] = new[] { "今四半期に決めなかった稟議。", "翌四半期の未決事項に残る。" },
        ["未決"] = new[] { "まだ決めていない稟議。", "決めずに四半期を締めると、持ち越しになる。" },
        ["士気"] = new[] { "社員のやる気。100点満点。", "40未満で危機。" }
    };

    // 説明の文は表（ui.csv）に載せてあり、言語ごとの訳を表示の直前に引く（l10n-wrap が Explanations の字を集める）
    // 鍵は日本語の原文でも、画面で L.T した訳でもよい（l10n-wrap が「？」の鍵の字を包むので、日本語以外では訳が届く）
    public static string[] Explain(string key)
    {
        if (!Explanations.TryGetValue(key, out var lines))
            foreach (var pair in Explanations)
                if (L.T(pair.Key) == key) { lines = pair.Value; break; }
        return lines == null ? null : System.Array.ConvertAll(lines, line => L.T(line));
    }

    private sealed class Seen
    {
        public string Original;
        public string Text;
    }

    private static readonly ConditionalWeakTable<TextElement, Seen> State = new ConditionalWeakTable<TextElement, Seen>();
    private static readonly Dictionary<string, string> Cache = new Dictionary<string, string>();
    private static (string Formal, string Shown)[] _table;

    public static void Apply(VisualElement root)
    {
        var fit = !L.IsJapanese;
        root?.Query<TextElement>().ForEach(element =>
        {
            if (!element.ClassListContains(NoConvertClass)) Swap(element);
            if (fit) Fit(element);
        });
    }

    // 日本語の長さで組んだ枠に訳が入りきらないとき、字を枠に収まるまで縮める（20261201-d623f9db）。
    // Unity の TextAutoSize は Advanced の文字生成（ICU 約 4.8MB を WebGL に足す・動的な書体だけ）でしか効かないので使わず、字の幅を測って字の大きさを決める。
    // 上限は要素のもとの字の大きさ（大きくはしない）。字・枠・今の大きさのどれかが変わったときだけ測る
    private sealed class FitState
    {
        public float Base;
        public string Text;
        public Rect Box;
        public float Size;
    }

    private static readonly ConditionalWeakTable<TextElement, FitState> FitStates = new ConditionalWeakTable<TextElement, FitState>();
    // 縮める下限: 元の大きさの 6 割、ただし 8px より小さくしない（8px 未満は 960×540 で読めない）
    private const float FitFloorRatio = 0.6f;
    private const float FitFloorPx = 8f;
    // この差より小さい大きさの変化は当てない（折り返す字は高さの見積もりが粗く、行ったり来たりしないように）
    private const float FitStepPx = 0.5f;

    private static void Fit(TextElement element)
    {
        var box = element.contentRect;
        var size = element.resolvedStyle.fontSize;
        if (box.width <= 0f || box.height <= 0f || !(size > 0f) || string.IsNullOrEmpty(element.text)) return;
        var state = FitStates.GetOrCreateValue(element);
        if (state.Base <= 0f) state.Base = size;
        var unchanged = state.Text == element.text && state.Box == box;
        if (unchanged && Mathf.Approximately(state.Size, size)) return;
        state.Text = element.text;
        state.Box = box;
        state.Size = size;
        float want;
        if (element.resolvedStyle.whiteSpace == WhiteSpace.Normal)
        {
            // 折り返す字は高さで見る。字の面積は大きさの 2 乗に比例するので平方根で縮める
            var measured = element.MeasureTextSize(element.text, box.width, VisualElement.MeasureMode.Exactly, 0f, VisualElement.MeasureMode.Undefined);
            want = measured.y > 0f ? size * Mathf.Sqrt(box.height / measured.y) : size;
        }
        else
        {
            // 1 行の字の幅は大きさに比例する
            var measured = element.MeasureTextSize(element.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined);
            want = measured.x > 0f ? size * box.width / measured.x : size;
        }
        want = Mathf.Clamp(want, Mathf.Max(FitFloorPx, state.Base * FitFloorRatio), state.Base);
        // 字も枠も同じなのに大きさだけ違うのは自分が縮めた後。折り返す字は行の数が段で変わり、空きがあると「大きくする→溢れる→縮める」を毎フレーム行き来するので、縮める向きにしか動かさない（字か枠が変わったときは大きくもする）
        if (unchanged) want = Mathf.Min(want, size);
        if (Mathf.Abs(want - size) < FitStepPx) return;
        element.style.fontSize = want;
    }

    private static void Swap(TextElement element)
    {
        var seen = State.GetOrCreateValue(element);
        if (element.text != seen.Text) seen.Original = element.text;
        var want = Convert(seen.Original);
        if (element.text != want) element.text = want;
        seen.Text = want;
    }

    // 日本語以外の画面で、コードが組んだ全角の記号（＋−＝％｜？・全角の空白）を半角にする（多言語の撮影で残った字・20261201-d623f9db）。
    // 繁体字は全角の約物が普通の書き方なので変えない。全角の英数記号（U+FF01〜FF5E）は U+0021〜007E と同じ並び
    private static string HalfWidth(string text)
    {
        if (L.Code == "zh-TW" || string.IsNullOrEmpty(text)) return text;
        StringBuilder builder = null;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var half = c == '　' ? ' ' : c >= '！' && c <= '～' ? (char)(c - 0xFEE0) : c;
            if (half == c && builder == null) continue;
            builder ??= new StringBuilder(text, 0, i, text.Length);
            builder.Append(half);
        }
        return builder?.ToString() ?? text;
    }

    // 1 回なめるだけで置き換える（置き換えた後の字をもう一度置き換えない）
    public static string Convert(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        // 日本語でないときは言葉の置き換えの代わりに、字全体の訳を当てる（L.WholeText・20261201-d623f9db）
        if (!L.IsJapanese) return HalfWidth(L.WholeText(text));
        if (!UseFriendlyWords) return text;
        if (Cache.TryGetValue(text, out var shown)) return shown;
        var table = Table;
        var builder = new StringBuilder(text.Length + 8);
        for (var i = 0; i < text.Length;)
        {
            var hit = false;
            foreach (var (from, to) in table)
            {
                if (i + from.Length > text.Length || string.CompareOrdinal(text, i, from, 0, from.Length) != 0) continue;
                builder.Append(to);
                i += from.Length;
                hit = true;
                break;
            }
            if (!hit) builder.Append(text[i++]);
        }
        return Cache[text] = builder.ToString();
    }

    // 画面ごとの言い回しを語より先に当てる（同じ長さなら先に並んだ方。OrderBy は並びを保つ）
    private static (string Formal, string Shown)[] Table => _table ??=
        MeetingNewsBoardPhrases.Concat(HqHrPhrases).Concat(RulesOfficePhrases).Concat(CircMapAreaPhrases).Concat(Words)
            .OrderByDescending(pair => pair.Formal.Length).ToArray();
}
