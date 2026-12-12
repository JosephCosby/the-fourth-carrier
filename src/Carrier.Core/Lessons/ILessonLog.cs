using System;
using Carrier.Core.Model;

namespace Carrier.Core.Lessons
{
    public interface ILessonLog
    {
        /// <summary>レッスン <paramref name="lessonIndex"/>（0..20）を既読にする（`#81`）。</summary>
        void MarkLessonRead(WorldState s, int lessonIndex);

        void MarkAchievement(WorldState s, int achievementIndex);
    }

    /// <summary>
    /// <see cref="ILessonLog"/> の唯一の実装。呼び手が 1 個所有し、ライブの `WorldState`
    /// （ティックごとに入れ替わる参照）を毎呼び出しで引数として受け取る——
    /// 構築時に `WorldState` を捕まえない（`Tick.Run` は毎ティック `WorldState` を複製して
    /// 差し替えるため、captured 参照は次のティック以降で古くなる。判定記録 99 §2 で検証済み）。
    /// </summary>
    public sealed class LessonLog : ILessonLog
    {
        public void MarkLessonRead(WorldState s, int lessonIndex)
        {
            if (lessonIndex < 0 || lessonIndex >= Dim.Lessons)
                throw new ArgumentOutOfRangeException(nameof(lessonIndex));
            s.LessonRead[lessonIndex] = true;
        }

        public void MarkAchievement(WorldState s, int achievementIndex)
        {
            if (achievementIndex < 0 || achievementIndex >= Dim.Achievements)
                throw new ArgumentOutOfRangeException(nameof(achievementIndex));
            s.Achievements[achievementIndex] = true;
        }
    }
}
