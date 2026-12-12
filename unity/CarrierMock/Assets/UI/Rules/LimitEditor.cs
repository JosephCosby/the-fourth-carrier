using System;
using Carrier.Core.Model;
using UnityEngine.UIElements;

// 承認のルールの専決の割合の編集部品。論理（Press 以下の静的な関数）は UI なしで検査できる。
// 部品（Build）は値を引数で受け、面の位置を持たない。置かれた箱の幅（MinWidthPx 以上）に並ぶ。
// 根拠: PL 裁定 astra-rules-ui-answer.md（割合 0〜100%・5 刻み〔ringi-spec §7.2〕・順の制約なし・設備単独の限度額をドルで併記）・設計 WP6 §2.2・§2.6
public static class LimitEditor
{
    // 内側の幅（広い面 928 から左右の余白 24 を引いた値）。固定の幅とスライダーの箱の合計はこれ以下
    public const int MinWidthPx = 880;
    // ボタン・つまみの幅・高さの下限と、ボタン同士の間隔（px）。Rules.uss の値を LimitEditorCheck が照らす
    public const int ButtonMinPx = 44;
    public const int ButtonGapPx = 8;
    // スライダーの箱の幅の下限（px）
    public const int SliderMinPx = 200;
    // つまみの中心が動く長さと、つまみの幅（px）。箱の幅は両方の和（Rules.uss の値を LimitEditorCheck が照らす）
    public const int SliderTrackPx = 240;
    public const int ThumbPx = 44;
    private const int ThumbHalfPx = ThumbPx / 2;

    public enum Row { Manager, Director, Executive }

    public static OfficerRank RankOf(Row row) =>
        row == Row.Manager ? OfficerRank.SectionChief : row == Row.Director ? OfficerRank.Director : OfficerRank.ExecutiveOfficer;

    // 押された行の割合を deltaPct だけ変えた案を作る。通らなければ next は draft のままで、理由は LimitValues の文
    public static bool Press(LimitValues draft, Row row, int deltaPct, out LimitValues next, out string reason) =>
        draft.TryWith(RankOf(row), draft.PctOf(RankOf(row)) + deltaPct, out next, out reason);

    // 「元に戻す」: 割合を現行へ戻す案を作る。すでに同じなら false で理由を返す
    public static bool Revert(LimitValues draft, LimitValues current, out LimitValues next, out string reason)
    {
        if (draft.Equals(current))
        {
            next = draft;
            reason = L.T("すでに今の決裁規程と同じです。");
            return false;
        }
        next = current;
        reason = null;
        return true;
    }

    public static string SlideDraft(Row row, int pct)
    {
        var proposed = RulesSession.Draft.TryWith(RankOf(row), ToStep(pct), out var next, out var reason);
        return Commit(proposed, next, reason);
    }

    public static string PressDraft(Row row, int deltaPct)
    {
        var proposed = Press(RulesSession.Draft, row, deltaPct, out var next, out var reason);
        return Commit(proposed, next, reason);
    }

    public static string RevertDraft()
    {
        var proposed = Revert(RulesSession.Draft, RulesSession.Current, out var next, out var reason);
        return Commit(proposed, next, reason);
    }

    // 直線の目盛り（つまみの左端からの px）
    public static double SliderPxOf(int pct) => pct / (double)LimitValues.MaxPct * SliderTrackPx;

    public static int PctAtPx(double px) => ToStep(Math.Clamp(px / SliderTrackPx, 0.0, 1.0) * LimitValues.MaxPct);

    // Operate が同じ部品を見つけて作り直さずに更新するため、部品を host に持たせる
    public static void Mount(VisualElement host, bool editable)
    {
        var part = Build(RulesSession.Current, RulesSession.Draft, editable, string.Empty);
        host.userData = part;
        host.Clear();
        host.Add(part.Root);
    }

    // 押す→結果→その場で更新（レビュー R1）
    public static void Operate(VisualElement host, bool editable, Func<string> operation)
    {
        var part = host.userData as Part;
        if (part == null)
        {
            Mount(host, editable);
            part = (Part)host.userData;
        }
        part.Apply(operation);
    }

    public static Part Build(LimitValues current, LimitValues draft, bool editable, string result) =>
        new Part(current, draft, editable, result);

    // 部品の本体。値・札・つまみ・結果の欄は Refresh で更新する（作り直すと、ドラッグ中に捕まえた点が切れる）
    public sealed class Part
    {
        private sealed class RowParts
        {
            public Row Kind;
            public Label Now;
            public Label After;
            public Label Dollar;
            public Label Tag;
            // 閲覧専用では null
            public VisualElement Thumb;
        }

        private readonly RowParts[] _rows = new RowParts[3];
        private readonly Label _result;

        public VisualElement Root { get; }

        internal Part(LimitValues current, LimitValues draft, bool editable, string result)
        {
            Root = Ignored(Box("rules__limit"));
            Root.Add(TitleRow());
            Root.Add(HeadRow());
            _rows[0] = BuildRow(Row.Manager, L.T("課長"), 0, editable);
            _rows[1] = BuildRow(Row.Director, L.T("部長"), 1, editable);
            _rows[2] = BuildRow(Row.Executive, L.T("執行役員"), 2, editable);
            if (editable) Root.Add(ActionRow());
            _result = Ignored(Text(string.Empty, "rules__limit-result"));
            Root.Add(_result);
            Refresh(current, draft, result);
        }

        public void Refresh(LimitValues current, LimitValues draft, string result)
        {
            foreach (var row in _rows)
            {
                var now = current.PctOf(RankOf(row.Kind));
                var edit = draft.PctOf(RankOf(row.Kind));
                var changed = now != edit;
                row.Now.text = now + "%";
                row.After.text = edit + "%";
                row.Dollar.text = RulesPresentation.CapexLimitText(RankOf(row.Kind), edit);
                row.Tag.text = changed ? L.T("変更") : string.Empty;
                row.Tag.EnableInClassList("rules__limit-tag--on", changed);
                // 位置は値から計算するので USS の class では表せない
                if (row.Thumb != null) row.Thumb.style.left = (float)SliderPxOf(edit);
            }
            _result.text = result ?? string.Empty;
        }

        public void Apply(Func<string> operation)
        {
            var result = operation();
            Refresh(RulesSession.Current, RulesSession.Draft, result);
        }

        public void OnPress(Row row, int deltaPct) => ApplyWithTicks(row, () => PressDraft(row, deltaPct));

        public void OnSlide(Row row, int pct) => ApplyWithTicks(row, () => SlideDraft(row, pct));

        // 値が動いた刻みの数だけカチカチ音を鳴らす（スライダーと＋－・タスク 20261118-11f110f2）
        private void ApplyWithTicks(Row row, Func<string> operation)
        {
            var before = RulesSession.Draft.PctOf(RankOf(row));
            Apply(operation);
            var steps = Math.Abs(RulesSession.Draft.PctOf(RankOf(row)) - before) / LimitValues.StepPct;
            for (var i = 0; i < steps; i++) Sfx.PlayTick();
        }

        public void OnRevert() => Apply(RevertDraft);

        private RowParts BuildRow(Row row, string name, int index, bool editable)
        {
            var parts = new RowParts { Kind = row };
            var line = Ignored(Box("rules__limit-row rules__limit-row--" + index));
            line.Add(Ignored(Text(name, "rules__limit-role")));
            parts.Now = Ignored(Text(string.Empty, "rules__limit-now"));
            line.Add(parts.Now);
            line.Add(Ignored(Text("→", "rules__limit-arrow")));
            AddStep(line, editable, "−", () => OnPress(row, -LimitValues.StepPct));
            parts.Thumb = AddSlider(line, editable, row);
            AddStep(line, editable, L.T("＋"), () => OnPress(row, LimitValues.StepPct));
            parts.After = Ignored(Text(string.Empty, "rules__limit-value"));
            line.Add(parts.After);
            parts.Dollar = Ignored(Text(string.Empty, "rules__limit-dollar"));
            line.Add(parts.Dollar);
            parts.Tag = Ignored(Text(string.Empty, "rules__limit-tag"));
            line.Add(parts.Tag);
            Root.Add(line);
            return parts;
        }

        // つまみは押下を受けない（箱が受けて、つまみの上かトラックの上かで動かし方を分ける）
        private VisualElement AddSlider(VisualElement line, bool editable, Row row)
        {
            if (!editable)
            {
                line.Add(Ignored(Box("rules__limit-slider-slot")));
                return null;
            }
            var slider = Box("rules__limit-slider");
            slider.Add(Ignored(Box("rules__limit-track")));
            var thumb = Ignored(Box("rules__limit-thumb"));
            slider.Add(thumb);
            // つまみを掴んだだけで値が飛ばないよう、つまみの上の押しは中心からのずれ（トラックの px）を持ち越す
            var grab = 0.0;
            slider.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0) return;
                slider.CapturePointer(e.pointerId);
                var pointer = e.localPosition.x;
                var thumbPx = SliderPxOf(RulesSession.Draft.PctOf(RankOf(row)));
                if (pointer >= thumbPx && pointer <= thumbPx + ThumbPx)
                {
                    grab = pointer - ThumbHalfPx - thumbPx;
                    return;
                }
                grab = 0.0;
                OnSlide(row, PctAtPx(pointer - ThumbHalfPx));
            });
            slider.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (slider.HasPointerCapture(e.pointerId)) OnSlide(row, PctAtPx(e.localPosition.x - ThumbHalfPx - grab));
            });
            slider.RegisterCallback<PointerUpEvent>(e =>
            {
                if (slider.HasPointerCapture(e.pointerId)) slider.ReleasePointer(e.pointerId);
            });
            line.Add(slider);
            return thumb;
        }

        private VisualElement ActionRow()
        {
            var row = Ignored(Box("rules__limit-action-row"));
            row.Add(Button(L.T("元に戻す"), OnRevert, "rules__limit-action rules__limit-action--revert"));
            row.Add(Ignored(Box("rules__limit-fill")));
            return row;
        }
    }

    private static VisualElement TitleRow()
    {
        var row = Ignored(Box("rules__limit-title-row"));
        row.Add(Ignored(Text(L.T("専決の割合"), "rules__limit-title")));
        row.Add(Ignored(Box("rules__limit-fill")));
        // 割合は基準の限度額（前期売上の 1%×§7.1 の倍数）に掛ける値で、売上に対する割合ではない（検収 A-01）
        row.Add(Ignored(Text(L.T("100%＝基準どおり"), "rules__limit-unit")));
        return row;
    }

    private static VisualElement HeadRow()
    {
        var row = Ignored(Box("rules__limit-head-row"));
        row.Add(Ignored(Text(L.T("役職"), "rules__limit-head rules__limit-head--role")));
        row.Add(Ignored(Text(L.T("今"), "rules__limit-head rules__limit-head--now")));
        row.Add(Ignored(Text(L.T("改定後"), "rules__limit-head rules__limit-head--after")));
        row.Add(Ignored(Text(L.T("限度額（ドル）"), "rules__limit-head rules__limit-head--dollar")));
        row.Add(Ignored(Box("rules__limit-fill")));
        return row;
    }

    // 閲覧専用では同じ幅の空きを置き、値の位置を編集可と同じに保つ
    private static void AddStep(VisualElement line, bool editable, string text, Action action)
    {
        // ＋－は押した音を鳴らさず、値が動いたときのカチカチ音だけ（ApplyWithTicks）
        if (editable) line.Add(Button(text, action, "rules__limit-step " + Sfx.SilentClass));
        else line.Add(Ignored(Box("rules__limit-step-slot")));
    }

    private static int ToStep(double pct) =>
        (int)Math.Clamp(Math.Round(pct / LimitValues.StepPct) * LimitValues.StepPct, LimitValues.MinPct, LimitValues.MaxPct);

    private static string Commit(bool proposed, LimitValues next, string reason)
    {
        var accepted = proposed && RulesSession.TrySetDraft(next, out reason);
        return accepted ? string.Empty : (reason ?? string.Empty);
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
        label.AddToClassList("rules__label");
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) label.AddToClassList(className);
        return label;
    }

    private static Button Button(string text, Action action, string classNames)
    {
        var button = new Button(action) { text = text };
        button.AddToClassList("rules__button");
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) button.AddToClassList(className);
        return button;
    }

    private static T Ignored<T>(T element) where T : VisualElement
    {
        element.pickingMode = PickingMode.Ignore;
        return element;
    }
}
