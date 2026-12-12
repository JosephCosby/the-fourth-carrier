namespace Carrier.Core.People
{
    /// <summary>手描きの絵が残っている席の、絵に合わせる性別と年齢の帯（両端を含む）。<see cref="PeopleGen.Roster(long, System.Collections.Generic.IReadOnlyDictionary{string, SeatArt})"/> の入力。</summary>
    public readonly struct SeatArt
    {
        public readonly bool Female;
        public readonly int AgeLow, AgeHigh;
        public SeatArt(bool female, int ageLow, int ageHigh) { Female = female; AgeLow = ageLow; AgeHigh = ageHigh; }
    }
}
