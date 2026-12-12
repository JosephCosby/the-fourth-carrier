using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

// 申請額の字（ProposalBridge.CostTextOf）を机が読む経路（float.Parse → Money.Show）と、新聞の経路（Money.Show(OkuLegacy)）が同じ字になるかを、旧い億 x.85〜x.90 の値で確かめる。
// 旧い書き方（0.0 で丸める）で新聞と違った件数は参考の行に出す。出力は scratch/dec097/tutorial-test/cost-roundtrip.txt。
public static class CostRoundTripCheck
{
    public static void Run()
    {
        var lines = new List<string>();
        var total = 0;
        var passed = 0;
        var oldMismatches = 0;
        for (var whole = 0; whole <= 12; whole++)
        {
            for (var hundredths = 85; hundredths <= 90; hundredths++)
            {
                var legacy = whole + hundredths / 100f;
                var cu = Money.FromLegacy(legacy);
                var raw = Money.OkuLegacy(cu);
                var paper = Money.Show(raw);
                var cost = ProposalBridge.CostTextOf(cu);
                var desk = Money.Show(float.Parse(cost, CultureInfo.InvariantCulture));
                var roundTrip = float.Parse(cost, CultureInfo.InvariantCulture) == raw;
                var oldDesk = Money.Show(float.Parse(raw.ToString("0.0", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture));
                total++;
                if (desk == paper && roundTrip) passed++;
                else lines.Add("NG " + legacy.ToString("0.00", CultureInfo.InvariantCulture) + " cu=" + cu + " 机=" + desk + " 新聞=" + paper + " 往復=" + roundTrip + " 字=" + cost);
                if (oldDesk != paper) oldMismatches++;
            }
        }
        lines.Add("参考: 旧い書き方（0.0 で丸める）で新聞と違った件数 " + oldMismatches + " / " + total);
        lines.Add("合計 " + total + " 件中 " + passed + " 件 OK");
        var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "scratch", "dec097", "tutorial-test"));
        Directory.CreateDirectory(dir);
        File.WriteAllLines(Path.Combine(dir, "cost-roundtrip.txt"), lines);
    }
}
