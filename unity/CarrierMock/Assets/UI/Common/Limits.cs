using System.Globalization;

// 万ドルの数の書き方（承認のルール・回覧の金額の字）。専決の限度額そのものは Core（ProposalDelegation）が持つ
public static class Limits
{
    public static string Num(int man) => man.ToString("N0", CultureInfo.InvariantCulture);
    public static string Man(int man) => L.F("{0}", Units.Man(Num(man)));
}
