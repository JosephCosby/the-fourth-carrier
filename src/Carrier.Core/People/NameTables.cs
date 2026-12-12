using System;

namespace Carrier.Core.People
{
    /// <summary>
    /// 名前の表（部品）。姓・名の字列だけを持ち、重みは全て 1（年代 0=1960 年代…4=2000 年以降ごとの名の表）。値は NameTables.Data.g.cs。
    /// 読みは持たない。
    /// </summary>
    public sealed class NameSet
    {
        public readonly string[] Surnames; public readonly int[] SurnameWeights; public readonly long SurnameTotal;
        public readonly string[][] Given; public readonly int[][] GivenWeights;

        public NameSet(string[] surnames, int[] surnameWeights, string[][] given, int[][] givenWeights)
        {
            if (surnames.Length != surnameWeights.Length || given.Length != 10 || givenWeights.Length != 10) throw new ArgumentException("名前の表の形が違う");
            Surnames = surnames; SurnameWeights = surnameWeights; Given = given; GivenWeights = givenWeights;
            long t = 0; for (int i = 0; i < surnameWeights.Length; i++) t += surnameWeights[i];
            SurnameTotal = t;
        }

        public string SurnameFromRoll(long roll)
        {
            for (int i = 0; i < Surnames.Length; i++) { if (roll < SurnameWeights[i]) return Surnames[i]; roll -= SurnameWeights[i]; }
            throw new ArgumentOutOfRangeException(nameof(roll));
        }

        public long GivenTotal(bool female, int bucket)
        {
            int[] w = GivenWeights[(female ? 5 : 0) + bucket]; long t = 0;
            for (int i = 0; i < w.Length; i++) t += w[i];
            return t;
        }

        public string GivenFromRoll(bool female, int bucket, long roll)
        {
            int[] w = GivenWeights[(female ? 5 : 0) + bucket]; string[] n = Given[(female ? 5 : 0) + bucket];
            for (int i = 0; i < n.Length; i++) { if (roll < w[i]) return n[i]; roll -= w[i]; }
            throw new ArgumentOutOfRangeException(nameof(roll));
        }
    }

    public static partial class NameTables
    {
        /// <summary>生まれ年 → 名の表の年代の添字（0=1960 年代・1=1970・2=1980・3=1990・4=2000 年以降。1960 年より前は 0）。</summary>
        public static int BucketOfBirthYear(int birthYear) => birthYear >= 2000 ? 4 : birthYear < 1960 ? 0 : (birthYear - 1960) / 10;
    }

    /// <summary>
    /// 旧・名前のある固定 11 人の氏名。固定のままなのは朝倉・榎本・水野・久世の 4 人だけ（その氏名は Unity の PersonRoster）で、
    /// 残る 7 人は席から生成する。Core はこの表を、生成した人が旧い名前や固定の 4 人と同じ姓・氏名にならないための禁止表として持つ。
    /// </summary>
    public static class FixedPeople
    {
        public static readonly string[,] Names =
        {
            { "asakura", "朝倉", "透" }, { "kuze", "久世", "修" }, { "mizuno", "水野", "圭" }, { "enomoto", "榎本", "茜" },
            { "aihara", "相原", "直子" }, { "takase", "高瀬", "茜" }, { "nishimura", "西村", "悟" }, { "miyamoto", "宮本", "真" },
            { "kobayashi", "小林", "澄" }, { "tanabe", "田辺", "梓" }, { "hara", "原", "直子" },
        };

        public static int Count => Names.GetLength(0);
        public static bool IsFixedSurname(string surname)
        {
            for (int i = 0; i < Count; i++) if (Names[i, 1] == surname) return true;
            return false;
        }
    }
}
