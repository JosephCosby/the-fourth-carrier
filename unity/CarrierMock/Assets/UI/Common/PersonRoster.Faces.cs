using System.Collections.Generic;

// 顔の絵の口（FaceArt）が読む席の表と種。固定の 4 人（FixedKeys）は SketchSeats と MemberArt に無いので、絵も組の割り当ても持たない。
public static partial class PersonRoster
{
    public static int FaceSeatCount => SketchSeats.Length + MemberArt.Length + 1;

    // 口が絵を替える人＝席のある 77 人（SketchSeats の 20 席・MemberArt の 56 席・役員 7）と市場の席（中途採用の候補）
    public static bool IsFaceKey(string key)
    {
        if (key == OfficerSevenKey || IsMarketKey(key) || IsOutsideKey(key)) return true;
        foreach (var sketch in SketchSeats) if (sketch.Key == key) return true;
        foreach (var member in MemberArt) if (member.Key == key) return true;
        return false;
    }

    // 77 人。人物 ID は安定した席の ID（SketchSeats は Seat、MemberArt と役員 7 は鍵）。役員 7 の性別と年齢は PeopleGen の値（名前と同じ）。
    // 年齢の帯は [年齢, 年齢]（FaceCore の帯の判定は年代の重なりなので、年代ごとの候補の組は変わらない）
    public static List<FaceSeat> FaceSeats()
    {
        var seats = new List<FaceSeat>(FaceSeatCount);
        foreach (var sketch in SketchSeats)
            seats.Add(new FaceSeat(sketch.Key, sketch.Seat, sketch.Female, sketch.AgeLow, sketch.AgeHigh, System.Array.IndexOf(FormalKeys, sketch.Key) >= 0 ? FaceOutfit.Formal : FaceOutfit.Any));
        foreach (var member in MemberArt)
            seats.Add(new FaceSeat(member.Key, member.Key, member.Female, member.AgeLow, member.AgeHigh));
        Seeded();
        var officerSeven = _specs[OfficerSevenKey];
        seats.Add(new FaceSeat(OfficerSevenKey, OfficerSevenKey, officerSeven.Sex == Carrier.Core.People.Sex.Female, officerSeven.Age, officerSeven.Age));
        return seats;
    }

    // 中途の課長採用の候補（市場の席）。性別・年齢は名前と同じ PeopleGen の値。FaceCore.Assign の extras に渡す
    public static List<FaceSeat> MarketFaceSeats()
    {
        Seeded();
        var seats = new List<FaceSeat>();
        foreach (var key in MarketKeys())
        {
            var spec = _specs[key];
            seats.Add(new FaceSeat(key, key, spec.Sex == Carrier.Core.People.Sex.Female, spec.Age, spec.Age));
        }
        return seats;
    }

    // 背広の胴だけから選ぶ社内の人（来客の場面に立つ営業の執行役員）。来客の席は専用の服（FaceCore.BankBodies・ClientBodies）
    private static readonly string[] FormalKeys = { "miyamoto" };

    // 来客の席（銀行の担当・取引先）。市場の席を配り終えてから配る（FaceCore.Assign の after）
    public static List<FaceSeat> OutsideFaceSeats()
    {
        Seeded();
        var seats = new List<FaceSeat>();
        foreach (var outside in OutsideSeats)
        {
            var spec = _specs[outside.Key];
            seats.Add(new FaceSeat(outside.Key, outside.Key, spec.Sex == Carrier.Core.People.Sex.Female, spec.Age, spec.Age,
                outside.Key == RestSceneScript.BankKey ? FaceOutfit.Bank : FaceOutfit.Client));
        }
        return seats;
    }

    // Seeded と同じ種（対局の前は予定の種）
    public static long FaceSeed() => GameRun.MasterSeed == 0 ? GameRun.PlannedSeed : GameRun.MasterSeed;
}
