using UnityEngine;

// 動きの間だけ押しを止める旗。true を入れてから HoldSeconds たつと、戻されなくても false に読める。
// 動きの終わり（OnCompleted）は、動いている要素が途中で画面から外れると来ないので、終わりだけで戻す旗は立ったままになり、
// 紙が開かずボタンが明滅するだけの進行不能になった（最終確認 20261117-08de1504 の k18・k47）。bool の欄の型をこれに替えるだけで使える
public struct MotionFlag
{
    // 画面の動きは長くて 0.4 秒の 3 段（期の替わりの幕で計 1.3 秒）。それより長く止めない
    public const float HoldSeconds = 2f;

    private float _until;

    public static implicit operator MotionFlag(bool value) =>
        new MotionFlag { _until = value ? MotionClock.Now + HoldSeconds : 0f };

    public static implicit operator bool(MotionFlag flag) => flag._until > 0f && MotionClock.Now < flag._until;
}
