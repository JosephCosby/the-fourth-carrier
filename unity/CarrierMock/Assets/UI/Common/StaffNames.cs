using Carrier.Core.People;

// 名簿に居ない課員（人事情報の「ほか N人」）の名前を遊びの種から作る。個人は Core に無いので、名前と役職を見せるだけに使う。
// 姓は名前の表の重み（NameTables.Default）で、名は PeopleGen と同じ生年の区分の表で引く。席の表の personKey（〜数百）と重ならないよう 1,000,000 から振る
public static class StaffNames
{
    private const int KeyBase = 1_000_000;
    private const int PerGroup = 10_000;

    public static string Name(long seed, string deptKey, string section, int index)
    {
        var names = NameTables.Default;
        var key = KeyBase + (int)(Hash(deptKey + "/" + (section ?? string.Empty)) % 900u) * PerGroup + index % PerGroup;
        var h = Mix((ulong)seed ^ (ulong)key * 0x9E3779B97F4A7C15UL);
        var surname = names.SurnameFromRoll((long)(h % (ulong)names.SurnameTotal));
        h = Mix(h);
        var female = h % 1000UL < 400UL;
        h = Mix(h);
        var age = 22 + (int)(h % 41UL);
        return surname + " " + PeopleGen.DraftGivenName(seed, key, names, female, age);
    }

    // FNV-1a（string.GetHashCode は実行ごとに変わりうるので使わない）
    private static uint Hash(string text)
    {
        var h = 2166136261u;
        foreach (var c in text) { h ^= c; h *= 16777619u; }
        return h;
    }

    // splitmix64 の混ぜ
    private static ulong Mix(ulong x)
    {
        x += 0x9E3779B97F4A7C15UL;
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
        return x ^ (x >> 31);
    }
}
