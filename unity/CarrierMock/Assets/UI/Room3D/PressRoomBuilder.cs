using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

public sealed class PressRoomPalette
{
    public Color Backdrop, Wall, Floor, Cloth, Wood, Metal, Crowd, Hair, Skin, SuitB, SuitC, Screen;
    public readonly Color[] Flags = new Color[4];
    readonly HashSet<string> _resolved = new HashSet<string>();
    const int RoleCount = 16;
    public bool Ready => _resolved.Count == RoleCount;

    public void Bind(VisualElement root)
    {
        root.AddToClassList("paint-press-room");
        Watch("--press-backdrop", color => Backdrop = color);
        Watch("--press-wall", color => Wall = color);
        Watch("--press-floor", color => Floor = color);
        Watch("--press-cloth", color => Cloth = color);
        Watch("--press-wood", color => Wood = color);
        Watch("--press-metal", color => Metal = color);
        Watch("--press-crowd", color => Crowd = color);
        Watch("--press-hair", color => Hair = color);
        Watch("--press-skin", color => Skin = color);
        Watch("--press-suit-b", color => SuitB = color);
        Watch("--press-suit-c", color => SuitC = color);
        Watch("--press-screen", color => Screen = color);
        Watch("--press-flag-a", color => Flags[0] = color);
        Watch("--press-flag-b", color => Flags[1] = color);
        Watch("--press-flag-c", color => Flags[2] = color);
        Watch("--press-flag-d", color => Flags[3] = color);
        void Watch(string role, Action<Color> set) => UiRole.Watch(root, role, color => { set(color); _resolved.Add(role); });
    }
}

public sealed class PressHall
{
    public GameObject Root;
    public Camera Camera;
    public readonly HqMaterialShare Share = new HqMaterialShare();
    public readonly List<Transform> People = new List<Transform>();
    public readonly List<Renderer> Plates = new List<Renderer>();
    public readonly List<Texture> Textures = new List<Texture>();
    // 立ち絵とお辞儀の絵（板と同じ並び）。お辞儀の絵が無い人は null で、動きは傾きに戻す
    public readonly List<Texture> Standing = new List<Texture>();
    public readonly List<Texture> Bowing = new List<Texture>();
    // 板の厚みの白い影絵（人ごとに立ち絵用とお辞儀用）と、その材料
    public readonly List<Material> Backs = new List<Material>();
    public readonly List<Texture> StandingBacks = new List<Texture>();
    public readonly List<Texture> BowingBacks = new List<Texture>();

    // i 番目の人を立ち絵かお辞儀の絵にする（厚みの影絵も合わせる）
    public void Pose(int i, bool bowing)
    {
        var useBow = bowing && Bowing[i] != null;
        Plates[i].sharedMaterial.mainTexture = useBow ? Bowing[i] : Standing[i];
        Backs[i].mainTexture = useBow ? BowingBacks[i] : StandingBacks[i];
    }
}

public enum PressShot { Wide, President }

// 会場の構成: research-notes/press-conference-venue.md。
// 寸法の規格は不明。以下は試作用の m。中心床が原点、+Z が登壇者側。
public static class PressRoomBuilder
{
    // 式典と同時に出さない会場なので、その描画層を借りる。
    public const int RoomLayer = IpoCeremonyBuilder.RoomLayer;
    const float Gloss = 0.06f;
    const float Skin = 0.06f;
    const float HallWidth = 10f, HallDepth = 11f, HallHeight = 3.8f;
    // 机の高さは立ち姿の板の切れ目（床から 0.94 m）より高くし、前の布を床まで垂らして腰から下を隠す（657ea8c8「下半身が無いのがバレる」）
    const float TableWidth = 4.2f, TableHeight = 1.0f, TableDepth = 0.6f, TableZ = 3.45f;
    const float BackdropWidth = 6f, BackdropHeight = 2.8f, BackdropZ = 4.3f;
    const float PersonX = 0.85f, PersonZ = 3.85f, WaistY = 0.78f;
    // 式典と同じ板の縮尺とあごの行（ArtSource/make-person-art.py）。
    const float PlateMeter = 0.0011f, ChinY = 1.45f;
    const int ChinRow = 470;
    const int Rows = 3, DeskColumns = 2, SeatsPerDesk = 2;
    const float DeskWidth = 1.8f, DeskDepth = 0.45f, DeskHeight = 0.72f;
    const float DeskX = 1.65f, FirstRowZ = 0.8f, RowGap = 1.5f;
    const float ChairGap = 0.88f, ChairBackZ = 0.65f, SeatHeight = 0.43f;
    const float ChairSize = 0.4f, ChairBackHeight = 0.4f, LegInset = 0.14f;
    // 座った記者: 胴と肩・首・頭（後ろからは髪）・肘で曲げて PC の手前に手を置いた腕・机の上のノート（75b06bdc「記者が雑」）
    const float TorsoY = 0.78f, TorsoHeight = 0.62f, TorsoWidth = 0.36f, TorsoDepth = 0.22f, ShoulderY = 0.98f, ShoulderWidth = 0.46f, ShoulderThick = 0.13f;
    const float NeckY = 1.06f, NeckSize = 0.08f, SkullY = 1.17f, SkullSize = 0.19f, HairLift = 0.02f, HairBack = 0.012f, HairScale = 1.08f;
    // 腕は肩から肘へ下ろし、肘から手を前へ出して手を PC の手前に置く（前へ伸ばした 1 本の棒は、後ろから見ると PC に脚を載せたように見えた・ユーザーの一言 47ca7f9e「PCに脚が置かれてない？」）
    const float ArmSide = 0.2f, ArmThick = 0.075f, ElbowY = 0.76f, ElbowForward = 0.12f, ElbowOut = 0.03f, HandIn = 0.08f, HandLift = 0.06f, HandFront = 0.05f;
    const float LaptopWidth = 0.32f, LaptopDepth = 0.22f, LaptopThin = 0.02f, LaptopScreen = 0.21f, LaptopOpen = -18f, LaptopBack = 0.1f;
    // 人の板の厚み: 白い影絵を少しずつ後ろへ重ねる（紙の板に見えた・75b06bdc「ペラペラ」）
    const int BackLayers = 6;
    const float BackStep = 0.005f;
    // 空ける席の間隔（4 席に 1 席空ける）
    const int EmptySeatEvery = 4;
    // 一人の前にマイクを束で置く（各社のマイクが並ぶ会見の形・657ea8c8「マイクが少ない」）。束の中の x のずれ・柱の長さ
    // マイクは握りの筒・網の頭・局の札（四角い色の札）。各局の札が並ぶ会見の束（75b06bdc「マイクが雑」）
    // 頭は顎（床から 1.45 m）より下に収め、正面の寄りで顔を隠さない（茎を短く）。網の頭は話す人（奥の +Z）へ向ける（前後が逆と言われた・ユーザーの一言 c7b0ae75）
    const float MicZ = 3.3f, MicHead = 0.075f, MicGrip = 0.032f, MicGripLength = 0.16f, FlagSize = 0.055f, FlagDown = 0.05f;
    static readonly float[] MicOffsets = { -0.28f, -0.14f, 0f, 0.14f, 0.28f }, MicStems = { 0.04f, 0.09f, 0.06f, 0.1f, 0.03f };
    const float MicFoot = 0.1f, MicThin = 0.025f;
    // どのマイクも同じ角度 MicPitch で話す人（奥の +Z）へ倒し、束の外の物ほど束の真ん中へ寄せる（1 本ずつ平行に立って見えた・ユーザーの一言 dab02724）。
    // 束の中心からのずれ 1 m あたりの横の傾き（度・外の 2 本で約 17°）。口の一点を狙うと外の 2 本が横へ寝て絡んだ塊に見えた（Terra terra-v4・v6）
    const float MicPitch = 35f, MicConverge = 60f;
    // テレビカメラは記者席の後ろの壁際に撮り手つきで一列に並べる（局の撮影は後ろ・ペンの記者は前に座らせ、三脚で後ろの席の視界をふさがない
    // https://eventspartner.com.sg/?p=58989 ・後ろの壁際に台 https://videographynetwork.ce21.com/venue-instructions ・ユーザーの答え 4c309223「Bで見せて。」）。
    // 引きの視点は列の後ろの左の隅で、列の左の端の 1 台が手前の左の隅に少し入る。列の残り（右の 4 台）は引きの画の右の外にある。視点と端の台の間の通路の台は、引きの画の真ん中に大きく入るので置かない
    const float CameraY = 1.55f, CameraFoot = 0.38f, CameraLeg = 0.035f;
    // 列は後ろの席の頭越しに撮れるよう台に載せる。台の前の縁は後ろの列の椅子の背（z -3.05）に触れない
    const float RiserHeight = 0.3f, RiserZ = -3.5f, RiserDepth = 0.9f, RiserLeft = -4.2f, RiserRight = 4.3f;
    static readonly Vector2[] CameraSpots = { new Vector2(-3.45f, -3.45f), new Vector2(0.5f, -3.45f), new Vector2(1.6f, -3.45f), new Vector2(2.7f, -3.45f), new Vector2(3.8f, -3.45f) };
    // 本体は明るい金属、長い鏡胴と本体より広いフードは暗い色にして、どちらが前かを形と明暗で分ける
    const float CameraBodyWidth = 0.26f, CameraBodyHeight = 0.22f, CameraBodyDepth = 0.4f;
    const float LensDiameter = 0.16f, LensDepth = 0.36f, LensTurn = 90f, HoodWidth = 0.3f, HoodHeight = 0.24f, HoodDepth = 0.08f;
    const float MonitorX = 0.16f, MonitorY = 0.06f, MonitorSize = 0.14f, MonitorAspect = 0.75f;
    const float ViewfinderX = -0.06f, ViewfinderY = 0.13f, ViewfinderSize = 0.08f, ViewfinderDepth = 0.14f, ViewfinderZ = -0.14f;
    // 撮り手はカメラの真後ろに立つ人（脚・胴・肩・首・顔・髪・手は記者と同じ部品）。右手はパン棒、左手は鏡胴に掛ける
    const float OperatorBackZ = 0.34f, OperatorLegY = 0.42f, OperatorLegHeight = 0.84f, OperatorLegSide = 0.09f, OperatorLegWidth = 0.12f, OperatorLegDepth = 0.14f;
    const float OperatorTorsoY = 1.15f, OperatorShoulderY = 1.4f, OperatorNeckY = 1.5f, OperatorSkullY = 1.63f, HandSize = 0.07f;
    const float PanBarStartX = 0.1f, PanBarEndX = 0.28f, PanBarDrop = 0.08f, PanBarBack = 0.42f, PanBarThick = 0.025f, GripX = -0.08f;
    const float LecternX = -3.7f, LecternZ = 3.5f, LecternWidth = 0.65f, LecternHeight = 1.05f, LecternDepth = 0.45f;
    const float LightPower = 1.05f, FillPower = 0.5f, ShadowStrength = 0.45f;
    // 引き（司会の言葉）は構図 B: 後ろの左の隅から斜めに、左手前にカメラの列の端・奥に登壇者。
    // 寄り（謝罪・お辞儀・質問）は構図 A: 正面の目の高さで二人を画面の高さの 6 割ほどに（下絵 A・B・ユーザーの答え 06f2045b・657ea8c8「人が小さすぎる」）
    const float Near = 0.05f, Far = 30f, WideFov = 26f, CloseFov = 34f;
    static readonly Vector3 WideEye = new Vector3(-3.6f, 2.2f, -5.3f);
    static readonly Vector3 WideLook = new Vector3(0.3f, 1.3f, 3.8f);
    static readonly Vector3 CloseEye = new Vector3(0f, 1.45f, 1.0f);
    static readonly Vector3 CloseLook = new Vector3(0f, 1.5f, PersonZ);
    static readonly Vector3 KeyDirection = new Vector3(0.5f, -0.7f, 0.7f);
    static readonly Vector3 FillDirection = new Vector3(-0.4f, -0.3f, 1f);

    public static PressHall Build(Texture company, PressRoomPalette colors)
    {
        var hall = new PressHall { Root = new GameObject("PressHall") };
        try
        {
            var root = hall.Root.transform;
            var wall = Lit(hall, colors.Wall);
            var metal = Lit(hall, colors.Metal);
            var wood = Lit(hall, colors.Wood);
            var cloth = Lit(hall, colors.Cloth);
            var crowd = Lit(hall, colors.Crowd);
            var looks = new ReporterLooks
            {
                Suits = new[] { crowd, Lit(hall, colors.SuitB), Lit(hall, colors.SuitC) },
                Hair = Lit(hall, colors.Hair),
                Skin = Lit(hall, colors.Skin),
                Screen = Own(hall, new Material(Shader.Find("Unlit/Color")) { color = colors.Screen }),
                Metal = Lit(hall, colors.Metal),
                Wood = Lit(hall, colors.Wood),
            };
            var flags = new Material[colors.Flags.Length];
            for (var f = 0; f < flags.Length; f++) flags[f] = Lit(hall, colors.Flags[f]);
            Box(hall, root, "floor", new Vector3(0f, -Skin / 2f, 0f), new Vector3(HallWidth, Skin, HallDepth), Lit(hall, colors.Floor));
            Box(hall, root, "wall-back", new Vector3(0f, HallHeight / 2f, HallDepth / 2f), new Vector3(HallWidth, HallHeight, Skin), wall);
            foreach (var side in new[] { -1, 1 })
                Box(hall, root, "wall-side", new Vector3(side * HallWidth / 2f, HallHeight / 2f, 0f), new Vector3(Skin, HallHeight, HallDepth), wall);
            Box(hall, root, "screen-frame", new Vector3(0f, BackdropHeight / 2f, BackdropZ), new Vector3(BackdropWidth, BackdropHeight, Skin), Lit(hall, colors.Backdrop));
            var face = Own(hall, new Material(Shader.Find("Unlit/Texture")) { mainTexture = company });
            // screen-face は Ceremony のラフ処理が字を潰さず残す部品名。
            Prim(hall, root, PrimitiveType.Quad, "screen-face", new Vector3(0f, BackdropHeight / 2f, BackdropZ - Skin), new Vector3(BackdropWidth, BackdropHeight, 1f), face);
            Box(hall, root, "desk-body-speakers", new Vector3(0f, TableHeight / 2f, TableZ), new Vector3(TableWidth, TableHeight, TableDepth), cloth);
            Box(hall, root, "cloth-top", new Vector3(0f, TableHeight, TableZ), new Vector3(TableWidth + Skin, Skin, TableDepth + Skin), cloth);
            foreach (var side in new[] { -1, 1 })
            {
                var x = side * PersonX;
                for (var m = 0; m < MicOffsets.Length; m++) Mic(hall, root, x + MicOffsets[m], MicStems[m], Quaternion.Euler(MicPitch, 0f, MicOffsets[m] * MicConverge), metal, flags[(m + (side < 0 ? 0 : 2)) % flags.Length]);
                Person(hall, side < 0 ? "asakura" : "mizuno", x, colors.Cloth);
            }
            for (var row = 0; row < Rows; row++)
            for (var column = 0; column < DeskColumns; column++)
            {
                var x = (column * 2 - 1) * DeskX;
                var z = FirstRowZ - row * RowGap;
                Box(hall, root, "desk-top", new Vector3(x, DeskHeight, z), new Vector3(DeskWidth, Skin, DeskDepth), wood);
                foreach (var side in new[] { -1, 1 })
                    Box(hall, root, "desk-leg", new Vector3(x + side * (DeskWidth / 2f - Skin), DeskHeight / 2f, z), new Vector3(Skin, DeskHeight, DeskDepth - Skin), metal);
                for (var seat = 0; seat < SeatsPerDesk; seat++)
                {
                    var sx = x + (seat - (SeatsPerDesk - 1) / 2f) * ChairGap;
                    Chair(hall, sx, z - ChairBackZ, wood, metal);
                    if ((row * DeskColumns * SeatsPerDesk + column * SeatsPerDesk + seat) % EmptySeatEvery != EmptySeatEvery - 1) Reporter(hall, root, sx, z - ChairBackZ, z, looks, row * DeskColumns * SeatsPerDesk + column * SeatsPerDesk + seat);
                }
            }
            Box(hall, root, "camera-riser", new Vector3((RiserLeft + RiserRight) / 2f, RiserHeight / 2f, RiserZ), new Vector3(RiserRight - RiserLeft, RiserHeight, RiserDepth), wood);
            foreach (var spot in CameraSpots) Tripod(hall, spot.x, spot.y, metal, crowd, looks.Suits[2], looks);
            Box(hall, root, "lectern", new Vector3(LecternX, LecternHeight / 2f, LecternZ), new Vector3(LecternWidth, LecternHeight, LecternDepth), wood);
            Light(hall, "Key", KeyDirection, LightPower, colors.Cloth, true);
            Light(hall, "Fill", FillDirection, FillPower, colors.Cloth, false);
            var cam = new GameObject("PressCamera").AddComponent<Camera>();
            cam.transform.SetParent(root, false);
            cam.enabled = false;
            cam.nearClipPlane = Near;
            cam.farClipPlane = Far;
            cam.aspect = (float)PressRoomView.Width / PressRoomView.Height;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = colors.Wall;
            cam.cullingMask = 1 << RoomLayer;
            hall.Camera = cam;
            foreach (var t in hall.Root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = RoomLayer;
            Aim(cam, PressShot.Wide);
            return hall;
        }
        catch { Release(hall); throw; }
    }

    sealed class ReporterLooks { public Material[] Suits; public Material Hair, Skin, Screen, Metal, Wood; }

    // 卓上のマイク立て: 1 本ずつ離した丸い台・まっすぐ立つ短い柱・柱の先で話す人へ倒したマイク（握り・網の頭・局の札）
    static void Mic(PressHall hall, Transform root, float x, float stem, Quaternion turn, Material metal, Material flag)
    {
        var foot = new Vector3(x, TableHeight + Skin / 2f + MicThin / 2f, MicZ);
        Prim(hall, root, PrimitiveType.Cylinder, "mic-foot", foot, new Vector3(MicFoot, MicThin / 2f, MicFoot), metal);
        Prim(hall, root, PrimitiveType.Cylinder, "mic-stem", foot + Vector3.up * (stem / 2f), new Vector3(MicThin, stem / 2f, MicThin), metal);
        var top = foot + Vector3.up * stem;
        var grip = Prim(hall, root, PrimitiveType.Cylinder, "mic-grip", top + turn * (Vector3.up * (MicGripLength / 2f)), new Vector3(MicGrip, MicGripLength / 2f, MicGrip), metal);
        grip.transform.localRotation = turn;
        Prim(hall, root, PrimitiveType.Sphere, "mic-head", top + turn * (Vector3.up * (MicGripLength + MicHead / 2f)), new Vector3(MicHead, MicHead, MicHead), metal);
        var flagBox = Box(hall, root, "mic-flag", top + turn * (Vector3.up * (MicGripLength - FlagDown)), new Vector3(FlagSize, FlagSize, FlagSize), flag);
        flagBox.transform.localRotation = turn;
    }

    // 座った記者。服の色は席ごとに 3 色を順に回す。後ろからは髪と肩、斜めからはPC の手前に置いた手と机のノートが見える
    static void Reporter(PressHall hall, Transform root, float x, float chairZ, float deskZ, ReporterLooks looks, int index)
    {
        var suit = looks.Suits[index % looks.Suits.Length];
        var torso = Prim(hall, root, PrimitiveType.Capsule, "reporter-torso", new Vector3(x, TorsoY, chairZ), new Vector3(TorsoWidth, TorsoHeight / 2f, TorsoDepth), suit);
        var shoulders = Prim(hall, root, PrimitiveType.Capsule, "reporter-shoulders", new Vector3(x, ShoulderY, chairZ), new Vector3(ShoulderThick, ShoulderWidth / 2f, ShoulderThick), suit);
        shoulders.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
        Prim(hall, root, PrimitiveType.Cylinder, "reporter-neck", new Vector3(x, NeckY, chairZ), new Vector3(NeckSize, NeckSize / 2f, NeckSize), looks.Skin);
        Prim(hall, root, PrimitiveType.Sphere, "reporter-skull", new Vector3(x, SkullY, chairZ), new Vector3(SkullSize, SkullSize, SkullSize), looks.Skin);
        Prim(hall, root, PrimitiveType.Sphere, "reporter-hair", new Vector3(x, SkullY + HairLift, chairZ - HairBack), Vector3.one * SkullSize * HairScale, looks.Hair);
        foreach (var side in new[] { -1f, 1f })
        {
            var shoulder = new Vector3(x + side * ArmSide, ShoulderY, chairZ);
            var elbow = new Vector3(x + side * (ArmSide + ElbowOut), ElbowY, chairZ + ElbowForward);
            var hand = new Vector3(x + side * (ArmSide - HandIn), DeskHeight + HandLift, deskZ - LaptopBack - LaptopDepth / 2f - HandFront);
            Limb(hall, root, "reporter-upper-arm", shoulder, elbow, ArmThick, suit);
            Limb(hall, root, "reporter-forearm", elbow, hand, ArmThick, suit);
            Prim(hall, root, PrimitiveType.Sphere, "reporter-hand", hand, Vector3.one * HandSize, looks.Skin);
        }
        var laptopZ = deskZ - LaptopBack;
        Box(hall, root, "laptop-base", new Vector3(x, DeskHeight + Skin, laptopZ), new Vector3(LaptopWidth, LaptopThin, LaptopDepth), looks.Metal);
        var screen = Box(hall, root, "laptop-screen", new Vector3(x, DeskHeight + Skin + LaptopScreen / 2f, laptopZ + LaptopDepth / 2f), new Vector3(LaptopWidth, LaptopScreen, LaptopThin), looks.Screen);
        screen.transform.localRotation = Quaternion.Euler(LaptopOpen, 0f, 0f);
    }

    static void Chair(PressHall hall, float x, float z, Material wood, Material metal)
    {
        var root = hall.Root.transform;
        Box(hall, root, "chair-seat", new Vector3(x, SeatHeight, z), new Vector3(ChairSize, Skin, ChairSize), wood);
        Box(hall, root, "chair-back", new Vector3(x, SeatHeight + ChairBackHeight / 2f, z - ChairSize / 2f), new Vector3(ChairSize, ChairBackHeight, Skin), wood);
        foreach (var sx in new[] { -1, 1 })
        foreach (var sz in new[] { -1, 1 })
            Box(hall, root, "chair-leg", new Vector3(x + sx * LegInset, SeatHeight / 2f, z + sz * LegInset), new Vector3(CameraLeg, SeatHeight, CameraLeg), metal);
    }

    static void Tripod(PressHall hall, float x, float z, Material metal, Material dark, Material operatorSuit, ReporterLooks looks)
    {
        var rig = new GameObject("press-camera").transform;
        rig.SetParent(hall.Root.transform, false);
        rig.localPosition = new Vector3(x, RiserHeight, z);
        rig.localRotation = Quaternion.LookRotation(new Vector3(-x, 0f, TableZ - z));
        var top = new Vector3(0f, CameraY, 0f);
        foreach (var foot in new[] { new Vector3(-CameraFoot, 0f, -CameraFoot), new Vector3(CameraFoot, 0f, -CameraFoot), new Vector3(0f, 0f, CameraFoot) })
            Limb(hall, rig, "tripod-leg", foot, top, CameraLeg, metal);
        Box(hall, rig, "camera-body", top, new Vector3(CameraBodyWidth, CameraBodyHeight, CameraBodyDepth), metal);
        var lensZ = CameraBodyDepth / 2f + LensDepth / 2f;
        var lens = Prim(hall, rig, PrimitiveType.Cylinder, "camera-lens", top + new Vector3(0f, 0f, lensZ), new Vector3(LensDiameter, LensDepth / 2f, LensDiameter), dark);
        lens.transform.localRotation = Quaternion.Euler(LensTurn, 0f, 0f);
        Box(hall, rig, "camera-hood", top + new Vector3(0f, 0f, lensZ + LensDepth / 2f + HoodDepth / 2f), new Vector3(HoodWidth, HoodHeight, HoodDepth), dark);
        Box(hall, rig, "camera-viewfinder", top + new Vector3(ViewfinderX, ViewfinderY, ViewfinderZ), new Vector3(ViewfinderSize, ViewfinderSize, ViewfinderDepth), dark);
        Box(hall, rig, "camera-monitor", top + new Vector3(MonitorX, MonitorY, -CameraBodyDepth / 2f), new Vector3(MonitorSize, MonitorSize * MonitorAspect, Skin), dark);
        var panEnd = top + new Vector3(PanBarEndX, -PanBarDrop, -PanBarBack);
        Limb(hall, rig, "camera-pan-bar", top + new Vector3(PanBarStartX, -PanBarDrop, -CameraBodyDepth / 2f), panEnd, PanBarThick, metal);
        var back = -OperatorBackZ;
        foreach (var side in new[] { -1f, 1f })
            Box(hall, rig, "operator-leg", new Vector3(side * OperatorLegSide, OperatorLegY, back), new Vector3(OperatorLegWidth, OperatorLegHeight, OperatorLegDepth), dark);
        Prim(hall, rig, PrimitiveType.Capsule, "operator-torso", new Vector3(0f, OperatorTorsoY, back), new Vector3(TorsoWidth, TorsoHeight / 2f, TorsoDepth), operatorSuit);
        var shoulders = Prim(hall, rig, PrimitiveType.Capsule, "operator-shoulders", new Vector3(0f, OperatorShoulderY, back), new Vector3(ShoulderThick, ShoulderWidth / 2f, ShoulderThick), operatorSuit);
        shoulders.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
        Prim(hall, rig, PrimitiveType.Cylinder, "operator-neck", new Vector3(0f, OperatorNeckY, back), new Vector3(NeckSize, NeckSize / 2f, NeckSize), looks.Skin);
        Prim(hall, rig, PrimitiveType.Sphere, "operator-skull", new Vector3(0f, OperatorSkullY, back), Vector3.one * SkullSize, looks.Skin);
        Prim(hall, rig, PrimitiveType.Sphere, "operator-hair", new Vector3(0f, OperatorSkullY + HairLift, back - HairBack), Vector3.one * SkullSize * HairScale, looks.Hair);
        var grip = top + new Vector3(GripX, 0f, lensZ);
        foreach (var (side, hand) in new[] { (1f, panEnd), (-1f, grip) })
        {
            Limb(hall, rig, "operator-arm", new Vector3(side * ShoulderWidth / 2f, OperatorShoulderY, back), hand, ArmThick, operatorSuit);
            Prim(hall, rig, PrimitiveType.Sphere, "operator-hand", hand, Vector3.one * HandSize, looks.Skin);
        }
    }

    static void Person(PressHall hall, string key, float x, Color back)
    {
        var texture = Plate(hall, "meeting-person-" + key);
        if (texture == null) throw new InvalidOperationException("人物の板が無い: " + key);
        // お辞儀の絵（Astra の SVG を立ち絵の板と同じ縮尺・腰の行にそろえた板・scratch/cinema/press-comp/make_bow_plates.py・ユーザーの答え 06f2045b）。
        // 無い人は傾きに戻す。LoadRuntimeTag は無いと投げるので、先に有無を見る（投げると会見ごと飛ぶ）
        var bowTag = "meeting-person-" + key + "-bow";
        var bowing = HqRoomBuilder.HasRuntimeTag(bowTag) ? Plate(hall, bowTag) : null;
        var material = Own(hall, new Material(Shader.Find("Unlit/Transparent")) { mainTexture = texture });
        var pivot = new GameObject("bow-" + key).transform;
        pivot.SetParent(hall.Root.transform, false);
        pivot.localPosition = new Vector3(x, WaistY, PersonZ);
        var height = texture.height * PlateMeter;
        var bottom = ChinY - (texture.height - ChinRow) * PlateMeter;
        var plate = Prim(hall, pivot, PrimitiveType.Quad, "person-" + key, new Vector3(0f, bottom + height / 2f - WaistY, 0f), new Vector3(texture.width * PlateMeter, height, 1f), material).GetComponent<Renderer>();
        plate.shadowCastingMode = ShadowCastingMode.Off;
        plate.receiveShadows = false;
        hall.Plates.Add(plate);
        hall.People.Add(pivot);
        hall.Standing.Add(texture);
        hall.Bowing.Add(bowing);
        var standingBack = Silhouette(hall, texture, back);
        // 透明どうしは距離で描く順が決まらず、白い影絵が前の絵に重なって人が白く見えた。影絵を先に描き、名前は「person-」で始めない（RoomRough が人の板として前に描く）
        var backMaterial = Own(hall, new Material(Shader.Find("Unlit/Transparent")) { mainTexture = standingBack, renderQueue = material.renderQueue - 1 });
        for (var layer = 1; layer <= BackLayers; layer++)
        {
            var slab = Prim(hall, pivot, PrimitiveType.Quad, "slab-" + key, plate.transform.localPosition + new Vector3(0f, 0f, layer * BackStep), plate.transform.localScale, backMaterial).GetComponent<Renderer>();
            slab.shadowCastingMode = ShadowCastingMode.Off;
            slab.receiveShadows = false;
        }
        hall.Backs.Add(backMaterial);
        hall.StandingBacks.Add(standingBack);
        hall.BowingBacks.Add(bowing != null ? Silhouette(hall, bowing, back) : null);
    }

    // 板と同じ形の白い影絵（透明はそのまま・色は会場の布の色）
    static Texture2D Silhouette(PressHall hall, Texture2D source, Color color)
    {
        var pixels = source.GetPixels32();
        var tint = (Color32)color;
        for (var i = 0; i < pixels.Length; i++) pixels[i] = new Color32(tint.r, tint.g, tint.b, pixels[i].a);
        var white = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
        white.SetPixels32(pixels);
        white.Apply();
        hall.Textures.Add(white);
        return white;
    }

    static Texture2D Plate(PressHall hall, string tag)
    {
        var texture = HqRoomBuilder.LoadRuntimeTag(tag);
        if (texture == null) return null;
        hall.Textures.Add(texture);
        var pixels = texture.GetPixels32();
        for (var i = 0; i < pixels.Length; i++) if (pixels[i].a == 0) pixels[i] = new Color32(byte.MaxValue, byte.MaxValue, byte.MaxValue, 0);
        texture.SetPixels32(pixels);
        texture.Apply();
        return texture;
    }

    public static void Aim(Camera cam, PressShot shot)
    {
        var eye = shot == PressShot.Wide ? WideEye : CloseEye;
        var look = shot == PressShot.Wide ? WideLook : CloseLook;
        cam.transform.position = eye;
        cam.transform.rotation = Quaternion.LookRotation(look - eye, Vector3.up);
        cam.fieldOfView = shot == PressShot.Wide ? WideFov : CloseFov;
    }

    static void Light(PressHall hall, string name, Vector3 direction, float power, Color color, bool shadow)
    {
        var light = new GameObject(name).AddComponent<Light>();
        light.transform.SetParent(hall.Root.transform, false);
        light.transform.rotation = Quaternion.LookRotation(direction);
        light.type = LightType.Directional;
        light.color = color;
        light.intensity = power;
        light.shadows = shadow ? LightShadows.Soft : LightShadows.None;
        light.shadowStrength = ShadowStrength;
        light.cullingMask = 1 << RoomLayer;
    }

    static Material Own(PressHall hall, Material material) { hall.Share.Owned.Add(material); return material; }
    static Material Lit(PressHall hall, Color color)
    {
        var material = Own(hall, new Material(Shader.Find("Standard")) { color = color });
        material.SetFloat("_Glossiness", Gloss);
        return material;
    }
    // 二点を結ぶ細い棒（腕・パン棒）
    static void Limb(PressHall hall, Transform parent, string name, Vector3 from, Vector3 to, float thick, Material material)
    {
        var limb = Box(hall, parent, name, (from + to) / 2f, new Vector3(thick, (to - from).magnitude, thick), material);
        limb.transform.localRotation = Quaternion.FromToRotation(Vector3.up, to - from);
    }

    static GameObject Box(PressHall hall, Transform parent, string name, Vector3 at, Vector3 size, Material material) => Prim(hall, parent, PrimitiveType.Cube, name, at, size, material);
    static GameObject Prim(PressHall hall, Transform parent, PrimitiveType kind, string name, Vector3 at, Vector3 size, Material material)
    {
        return HqRoomBuilder.Prim(kind, name, parent, at, size, material, Vector2.one);
    }

    public static void Release(PressHall hall)
    {
        if (hall == null) return;
        if (hall.Root != null) hall.Root.SetActive(false);
        MeetingRoomBuilder.Kill(hall.Root);
        foreach (var owned in hall.Share.Owned) MeetingRoomBuilder.Kill(owned);
        foreach (var texture in hall.Textures) MeetingRoomBuilder.Kill(texture);
    }
}
