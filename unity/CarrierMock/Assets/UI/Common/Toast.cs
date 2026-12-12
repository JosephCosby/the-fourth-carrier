using UnityEngine.UIElements;

// 断りのトースト（押せない・進めない理由）。本文を書き換えず、画面の上寄りの真ん中に一言を出してエラー音（deny）を鳴らし、しばらくして消える
// 根拠: ユーザーの指摘（タスク 20261118-25889b09「エラー文は本文を書き換えず、エラートーストを出してエラー音を出して」）
public static class Toast
{
    private const string Name = "partsToast";
    private const long ShowMilliseconds = 2200;

    // notice が true なら断りでなく知らせ（秘書が参った・稟議が届いた）で、エラー音を鳴らさず金の縁にする（画面の案 20261120-ab4411fc 版 11 の .notice）
    public static void Show(VisualElement host, string text, bool notice = false)
    {
        if (!notice) Sfx.Play(Sfx.Cue.Deny);
        if (host == null) return;
        // 画面の一番上（文書の根・設定の紙と同じ所）に出す。画面の根の中だと紙の層の下に隠れ、panel の根の直下だと書体と色の変数を受け継がず見えなかった
        var tree = host.panel?.visualTree;
        if (tree != null) host = tree.childCount > 0 ? tree[0] : tree;
        host.Q(Name)?.RemoveFromHierarchy();
        var toast = new Label(text) { name = Name, pickingMode = PickingMode.Ignore };
        Parts.AttachStyle(toast);
        toast.AddToClassList("parts-toast");
        if (notice) toast.AddToClassList("parts-toast--notice");
        host.Add(toast);
        toast.BringToFront();
        // 出した後に画面が組み直されて上に重なる（机の作り直しで画面の根が後ろに足された）ので、消えるまで一番上に保つ
        toast.schedule.Execute(() => { if (toast.parent != null && toast.parent.IndexOf(toast) != toast.parent.childCount - 1) toast.BringToFront(); }).Every(50).Until(() => toast.parent == null);
        toast.schedule.Execute(() => toast.AddToClassList("parts-toast--hide")).StartingIn(ShowMilliseconds);
        toast.schedule.Execute(() => toast.RemoveFromHierarchy()).StartingIn(ShowMilliseconds + 300);
    }
}
