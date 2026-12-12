using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// 演出の台詞の進め方（本社の部屋の場面・議長・解職・会見・上場の式典・差し戻し・本社の議長の警告で同じ）。
// 台詞は 1 字ずつ出し、出ている途中の押しで最後まで出し、出終わったら右下の印（続きは ▶・最後は ×）を出す。次へは押したときだけ進む（時間では進めない）。
// 秘書の会話の文字送り（SecretaryTalk・押すと最後まで）と同じ形（ユーザーの答え 20261127-f71e91cc「Cかな。」）。
// 1 字の秒数は決める資料が無い（日本語の字幕の 1 秒 4〜7 字は黙読の速さで、1 字ずつ出す速さではない）。秘書の 12ms は速すぎて演出の間にならないので、1 字 0.05 秒（1 秒 20 字）にした
public sealed class ScenePace
{
    // 会見の前に秘書の返事を見せる間（SecretaryTalk.Misconduct）。台詞の進みには使わない
    public const float BeatSeconds = 5f;
    public const long CharMilliseconds = 50;
    private const string HiddenTag = "<alpha=#00>";

    private readonly List<Label> _labels = new List<Label>();
    private readonly List<string> _texts = new List<string>();
    private readonly VisualElement _mark;
    private readonly Action _onDone;
    private readonly bool _keepLayout;
    private IVisualElementScheduledItem _item;
    private int _shown;
    private int _total;

    private ScenePace(IEnumerable<Label> labels, VisualElement mark, Action onDone, bool keepLayout)
    {
        _keepLayout = keepLayout;
        foreach (var label in labels)
        {
            _labels.Add(label);
            _texts.Add(label.text ?? string.Empty);
            _total += _texts[_texts.Count - 1].Length;
            label.text = string.Empty;
        }
        if (_keepLayout) Show(0);
        _mark = mark;
        _onDone = onDone;
        if (_mark != null) _mark.style.visibility = Visibility.Hidden;
    }

    // 出ている途中か（出終わる・止めると偽）
    public bool Typing { get; private set; }

    // 右下の印。出終わるまで見えない（背の高さは変わらない）。最後の台詞は ×
    public static Label MakeMark(bool close)
    {
        var mark = new Label(close ? "×" : "▶");
        mark.AddToClassList("hq3d-speech-mark");
        if (close) mark.AddToClassList("hq3d-speech-mark--close");
        mark.pickingMode = PickingMode.Ignore;
        return mark;
    }

    // 台詞の Label の並び（空にして 1 字ずつ足す）。出終わったら mark を見せて onDone を呼ぶ。mark と onDone は無くてよい。
    // keepLayout は 1 つの Label が折り返す吹き出し用: まだ出ていない字を透明で置き、出ていく間に吹き出しの背が伸びないようにする
    // charMilliseconds は 1 字の秒数（既定は演出の 50ms。始まりの演出は「秘書を呼ぶ」と同じ 12ms・人の答え）
    public static ScenePace Begin(VisualElement owner, IEnumerable<Label> labels, VisualElement mark = null, Action onDone = null, bool keepLayout = false, long charMilliseconds = CharMilliseconds)
    {
        var typer = new ScenePace(labels, mark, onDone, keepLayout);
        if (typer._total == 0)
        {
            typer.Complete();
            return typer;
        }
        typer.Typing = true;
        // Every は 1 フレームに 1 回しか呼ばれないので、経った時間の分だけ字を進める
        typer._item = owner.schedule.Execute(t => typer.Step((int)Math.Max(1L, t.deltaTime / charMilliseconds))).Every(charMilliseconds);
        return typer;
    }

    // 出ている途中なら最後まで出して真を返す（押しの処理が「次へ進まない」ことを知る）。出終わっていれば偽
    public bool FinishIfTyping()
    {
        if (!Typing) return false;
        Show(_total);
        Complete();
        return true;
    }

    // 場面が閉じる・飛ばすとき
    public void Stop()
    {
        _item?.Pause();
        _item = null;
        Typing = false;
    }

    private void Step(int count)
    {
        if (!Typing) return;
        _shown += count;
        if (_shown >= _total)
        {
            Show(_total);
            Complete();
            return;
        }
        Show(_shown);
    }

    private void Show(int count)
    {
        var left = count;
        for (var i = 0; i < _labels.Count; i++)
        {
            var take = Math.Min(left, _texts[i].Length);
            var shown = _texts[i].Substring(0, take);
            _labels[i].text = _keepLayout && take < _texts[i].Length ? shown + HiddenTag + _texts[i].Substring(take) : shown;
            left -= take;
        }
    }

    private void Complete()
    {
        Stop();
        if (_mark != null) _mark.style.visibility = Visibility.Visible;
        _onDone?.Invoke();
    }
}
