namespace Carrier.Core.People
{
    /// <summary>
    /// 「眼鏡をかけた人物」の確率（千分率）。性別 × 年代（20〜29・30〜39・40〜49・50〜59・60 以上）。
    /// 出典 ID: Vol.173 表 1・20261104-2ff2c6e5（プラネット「From プラネット Vol.173」2021 年 12 月・n=4000・表 1「常にメガネを使用」。
    /// glasses-research.md §追加）。区分は「常に」だけ。70 代以上は使わない。暫定ではない。
    /// </summary>
    public static class GlassesTable
    {
        private static readonly int[] Male = { 347, 336, 385, 382, 461 };
        private static readonly int[] Female = { 127, 186, 183, 235, 280 };

        /// <summary>年代の添字 0〜4（20 歳未満は 0、60 歳以上は 4）。</summary>
        public static int DecadeIndex(int age) => age < 30 ? 0 : age >= 60 ? 4 : (age - 20) / 10;

        public static int Permille(bool female, int age) => (female ? Female : Male)[DecadeIndex(age)];
    }
}
