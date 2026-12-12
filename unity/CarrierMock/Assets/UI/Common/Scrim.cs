using System;
using UnityEngine;
using UnityEngine.UIElements;

// 重ねる紙（層 2）の下の場所を暗くする共通の幕。根拠: docs/showcase/ui-policy.md「全画面の型」1
public static class Scrim
{
    private const string ClassName = "layer-scrim";
    private const int FadeMilliseconds = 150;

    // overlayRoot は層 2 の土台（上下の帯の間を覆う）。紙は土台の子で PickingMode.Position にする（Ignore だと紙の押しが土台に届いて閉じる）
    public static void Apply(VisualElement overlayRoot, Action onClose)
    {
        overlayRoot.userData = onClose;
        overlayRoot.pickingMode = PickingMode.Position;
        if (!overlayRoot.ClassListContains(ClassName)) Install(overlayRoot);
        overlayRoot.style.opacity = 0f;
        overlayRoot.experimental.animation.Start(0f, 1f, FadeMilliseconds, (element, t) => element.style.opacity = t);
        overlayRoot.schedule.Execute(Sfx.PlayOpen);
    }

    // 土台を使い回すと押しの登録が重なり、閉じる関数が複数回呼ばれるため、登録は 1 回だけにする
    private static void Install(VisualElement overlayRoot)
    {
        overlayRoot.AddToClassList(ClassName);
        var sheet = Resources.Load<StyleSheet>("Common/Scrim");
        if (sheet == null) Debug.LogWarning("Scrim: Scrim.uss could not be loaded from Resources.");
        else overlayRoot.styleSheets.Add(sheet);
        // 幕の上で押して幕の上で離したときに閉じ、音もそのときだけ鳴らす（音は離したときだけ・タスク 20261118-11f110f2）
        var pressed = false;
        overlayRoot.RegisterCallback<PointerDownEvent>(evt => pressed = evt.target == overlayRoot);
        overlayRoot.RegisterCallback<PointerUpEvent>(evt =>
        {
            var wasPressed = pressed;
            pressed = false;
            if (!wasPressed || evt.target != overlayRoot) return;
            Sfx.Play(Sfx.Cue.Close);
            ((Action)overlayRoot.userData)();
        });
    }
}
