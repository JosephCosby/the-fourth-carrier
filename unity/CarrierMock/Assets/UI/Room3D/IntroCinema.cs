using System;
using UnityEngine;

// 始まりの演出（タスク 20261202-16cf1f0a）の場と動きを、経過時間で進めて 960×540 の RenderTexture へ描く。実行中の IntroMovie と、Editor の撮影（IntroMovieShot）が同じ動きを使う。
// 場面: かご（揺れの繰り返し）→ 降りて右へ曲がる → 秘書が出て斜め後ろにつき廊下を歩く → 暗転（呼び手）→ 社長室の扉から椅子まで（一人称）→ 座る → 座った姿勢で止まる。
// 本物の 3D（IntroHallBuilder・HqRoomBuilder の IntroSpace）に本社と同じラフ画の処理（RoomRough）をかける。ラフ画を作れない・描けないときはふつうの 3D に落とし、それも描けなければ Draw が false（呼び手は演出を飛ばす）。失敗は投げない
public sealed class IntroCinema : IDisposable
{
    public const int Width = 960;
    public const int Height = 540;

    public enum Part { Car, Exit, Walk, OfficeWalk, Sit, Seated }

    // 秒数（撮影の版 6 と同じ）。かごは 3 秒で繰り返す
    public const float CarLoop = 3f;
    public const float ExitSeconds = 5f;
    // 秘書が朝倉の斜め後ろに追いつく（歩きの始まりから）
    public const float JoinSeconds = 2.6f;
    public const float SitSeconds = 6.2f;
    // 歩きの速さ（m/s）と、廊下の残りの長さで止まる所（区画 6 m × 7 の手前）
    const float WalkSpeed = 1.1f;
    const float WalkLimit = 36f;

    public Part Current { get; private set; }
    public float PartTime { get; private set; }
    public Camera Camera { get; private set; }
    public RenderTexture Target => _target;
    public string FailReason { get; private set; }
    // 一人称の歩きの長さ（道の長さから決まる）
    public float OfficeWalkSeconds { get; private set; }

    IntroHall _hall;
    HqRoom _room;
    RoomRough _rough;
    RenderTexture _target;
    RenderTexture _msaa;
    bool _litFailed;
    bool _disposed;
    Rig _rig;
    float _plateA, _plateS;
    float _clock;
    // 一人称の道
    Vector3[] _eyes;
    float[] _cumulative;
    float _pathLen;
    Vector3 _sitFromPos, _sitFromLook;
    HqCameraPose _seat;
    // 社長の椅子（座るときに回す）。歩いてくる間は扉の側（+x）へ座面を向けて置き、腰を落としながら机へ回す
    Transform _chair;
    Quaternion _chairBase;
    const float ChairOpenYaw = 70f;

    // ---- 組む

    // かごと廊下。asakura・secretary は人の板（488×932・あごは行 470。読める絵）
    public bool BuildHall(Texture2D asakura, Texture2D secretary, bool rough = true)
    {
        try
        {
            _hall = IntroHallBuilder.Build(asakura, secretary);
            Camera = _hall.Camera;
            Exclude(new[] { IntroHallBuilder.RoomLayer, IntroHallBuilder.MirrorHiddenLayer, IntroHallBuilder.MirrorOnlyLayer });
            _plateA = _hall.Asakura.localPosition.y;
            _plateS = _hall.Secretary.localPosition.y;
            if (!EnsureTargets()) return false;
            if (rough) _rough = RoomRough.TryCreate(_hall.Root, Camera, RoomRoughStyle.Intro, _hall.Share.Owned);
            if (_rough != null)
            {
                var ok = true;
                foreach (var (eye, look) in new[] { (new Vector3(-1.25f, 1.5f, -2.05f), new Vector3(0.6f, 1.4f, 0.4f)), (new Vector3(0.42f, 1.52f, 0.08f), new Vector3(0f, 1.62f, 1.05f)), (new Vector3(0f, 1.42f, 0.3f), new Vector3(0f, 1.3f, 1.2f)), (new Vector3(-0.6f, 1.45f, -1.4f), new Vector3(0.4f, 1.3f, 0.6f)), (new Vector3(-6f, 1.45f, -1.1f), new Vector3(-3f, 1.3f, -1.2f)) })
                {
                    Aim(eye, look, 50f, 0f, 0f);
                    _litFailed = false;
                    WithEnvironment(() => ok &= _rough.AddLutSample(Width, Height, ShootLit));
                    ok &= !_litFailed;
                }
                if (!ok || !_rough.FreezeLut()) Drop(L.T("廊下の表（LUT）を作れない"));
            }
            Begin(Part.Car);
            return true;
        }
        catch (Exception e)
        {
            FailReason = L.F("廊下を組めない: {0}", e.Message);
            Debug.LogWarning("[intro] " + FailReason);
            return false;
        }
    }

    // 秘書の板を替える（シードの顔が組めた後）
    public void SetSecretary(Texture2D plate)
    {
        if (_hall != null && plate != null) IntroHallBuilder.SetPlate(_hall, _hall.Secretary, plate);
    }

    // 廊下を捨てて社長室を組む（椅子の後ろを広げた本社の部屋。本編の部屋は変えない）
    public bool BuildOffice(bool rough = true)
    {
        ReleaseHall();
        try
        {
            HqRoomBuilder.IntroSpace = true;
            try { _room = HqRoomBuilder.Build(HqPreset.P2, HqRoomBuilder.RoomLayer, HqRoomBuilder.LoadRuntimeTag); }
            finally { HqRoomBuilder.IntroSpace = false; }
            _room.Person.gameObject.SetActive(false);
            if (_room.PersonShadow != null) _room.PersonShadow.gameObject.SetActive(false);
            Camera = _room.Camera;
            Camera.aspect = 16f / 9f;
            Exclude(new[] { HqRoomBuilder.RoomLayer });
            if (!EnsureTargets()) return false;
            // 座り終わりは本社の机の画面と同じ姿勢（コマ 0・机を見下ろす）。顔を上げたコマ 53 で終えると、本社へ替わるとき背景が跳んだ（検収役）
            _seat = HqRoomView.CameraPoseAt(0, HqRoomView.Default);
            _chair = _room.Root.transform.Find("president-chair");
            if (_chair != null) _chairBase = _chair.localRotation;
            BuildPath();
            if (rough) _rough = RoomRough.TryCreate(_room.Root, Camera, RoomRoughStyle.Intro, _room.Share != null ? _room.Share.Owned : new System.Collections.Generic.List<UnityEngine.Object>());
            if (_rough != null)
            {
                var ok = true;
                var looks = new[] { new Vector3(-0.8f, 1.0f, 1.6f), new Vector3(-0.4f, 0.95f, 0.9f), new Vector3(-0.3f, 0.85f, 0.2f), new Vector3(0f, 0.9f, 0.05f), new Vector3(0f, 0.6f, 0.0f) };
                for (var k = 0; k <= looks.Length; k++)
                {
                    if (k < looks.Length) Aim(_eyes[k], looks[k], 55f, 0f, 0f);
                    else { Camera.transform.SetPositionAndRotation(_seat.Position, _seat.Rotation); Camera.fieldOfView = _seat.Fov; }
                    _litFailed = false;
                    WithEnvironment(() => ok &= _rough.AddLutSample(Width, Height, ShootLit));
                    ok &= !_litFailed;
                }
                if (!ok || !_rough.FreezeLut()) Drop(L.T("社長室の表（LUT）を作れない"));
            }
            Begin(Part.OfficeWalk);
            return true;
        }
        catch (Exception e)
        {
            FailReason = L.F("社長室を組めない: {0}", e.Message);
            Debug.LogWarning("[intro] " + FailReason + "\n" + e);
            return false;
        }
    }

    // ---- 進める

    public void Begin(Part part)
    {
        Current = part;
        PartTime = 0f;
        if (part == Part.Exit) _rig = new Rig(new Vector3(-1.25f, 1.5f, -2.05f), new Vector3(0f, 1.45f, 0.7f));
        if (part == Part.Exit) _framed = false;
        if (part == Part.Walk && _hall != null) _hall.Secretary.gameObject.SetActive(false);
        if (part == Part.OfficeWalk) { _rig = new Rig(_eyes[0], new Vector3(-0.4f, 1.0f, 1.2f)); TurnChair(ChairOpenYaw); }
        if (part == Part.Sit) { _sitFromPos = Camera.transform.position; _sitFromLook = _rig.Look; }
        Pose(0f);
    }

    // dt 秒進める。かごは繰り返し、降りる→歩き、一人称の歩き→座る→座った後は自分で進む（歩きは呼び手が暗転へ移すまで続く）
    public void Step(float dt)
    {
        if (_disposed) return;
        // コマが長く止まった後（他のアプリとの行き来）に動きが跳ばないよう、1 回の進みは 0.1 秒まで
        dt = Mathf.Min(dt, 0.1f);
        _clock += dt;
        PartTime += dt;
        if (Current == Part.Exit && PartTime >= ExitSeconds) { Begin(Part.Walk); return; }
        if (Current == Part.OfficeWalk && PartTime >= OfficeWalkSeconds) { Begin(Part.Sit); return; }
        if (Current == Part.Sit && PartTime >= SitSeconds) { Begin(Part.Seated); return; }
        Pose(dt);
    }

    public bool SecretaryJoined => Current == Part.Walk && PartTime >= JoinSeconds;

    // 廊下（降りる・歩き）の写し方: 写っている人の板の下端（胸から下の無い所）が画面の下端より下に来る中で一番引いた画角（上限 42°）と見上げを、コマごとに求めて追う。
    // 寄るのは、42° のままでは頭の上端が上から FrameHead の行より下がる（人が画面の下に小さく沈む）ときだけ（20261207-00decd54・測りは Editor の IntroHallProbe）
    const float HallFov = 42f, FrameBottom = 552f, FrameHead = 170f, FrameSmooth = 0.3f, FrameCatch = 0.04f;
    // 板の上から頭の上端までの割合（人の板 488×932 の絵の上端の行 191）
    public const float HeadRow = 191f / 932f;
    float _frameFov, _framePitch, _frameFovVel, _framePitchVel;
    // 降り始めの 1 コマだけ目標へ直に合わせ、歩きへ移る所では追い続ける
    bool _framed;

    // 撮影の動画には秘書の板を描かない（秘書は対局の種の顔なので、ゲームが同じカメラの位置に重ねる・IntroMovie・20261207-d0ff0b64）
    public void HideSecretaryPlate()
    {
        _secretaryHidden = true;
        if (_hall != null) _hall.Secretary.GetComponent<Renderer>().enabled = false;
    }

    bool _secretaryHidden;

    // 重ねる秘書の濃さ 0〜1。扉の口を出る間（扉の枠に隠れる所）は出さず、出切る頃から 0.4 秒で現れる（1.1 秒からでは扉の枠の前に貼り付いて見えた・Sol の検収 sol-intro2）
    public float SecretaryReveal => Current == Part.Walk && _hall != null && _hall.Secretary.gameObject.activeSelf ? Smooth(Mathf.InverseLerp(1.35f, 1.75f, PartTime)) : 0f;

    // 人の板の四隅の画面の位置（左下・右下・右上・左上。画面の左上が原点・W×H の画素）。板が出ていない・カメラの後ろなら false
    public bool PlateCorners(bool secretary, Vector2[] corners)
    {
        if (_hall == null || Camera == null) return false;
        var plate = secretary ? _hall.Secretary : _hall.Asakura;
        if (!plate.gameObject.activeInHierarchy) return false;
        Vector2[] local = { new(-0.5f, -0.5f), new(0.5f, -0.5f), new(0.5f, 0.5f), new(-0.5f, 0.5f) };
        for (var i = 0; i < 4; i++)
        {
            var p = Camera.WorldToScreenPoint(plate.TransformPoint(local[i]));
            if (p.z <= 0f) return false;
            corners[i] = new Vector2(p.x * Width / Camera.pixelWidth, Height - p.y * Height / Camera.pixelHeight);
        }
        return true;
    }

    void Pose(float dt)
    {
        var t = PartTime;
        switch (Current)
        {
            case Part.Car:
            {
                // 斜め前（操作盤の側）から胸から上を撮る据え置き。エレベーターの細かい震え（周期 1/2・1/3 秒）と、ゆっくりした手持ちの揺れ（周期 3 秒）
                var c = t % CarLoop;
                var hum = 0.0018f * Mathf.Sin(2f * Mathf.PI * 2f * c) + 0.0012f * Mathf.Sin(2f * Mathf.PI * 3f * c);
                var yaw = 0.18f * Mathf.Sin(2f * Mathf.PI * c / 3f);
                var pitch = 0.12f * Mathf.Sin(2f * Mathf.PI * 2f * c / 3f + 1f);
                Put(_hall.Asakura, new Vector3(0f, 0f, 1.05f), _plateA + hum * 0.6f);
                Aim(new Vector3(0.42f, 1.52f + hum, 0.08f), new Vector3(0f, 1.68f, 1.05f), 54f, yaw, pitch);
                break;
            }
            case Part.Exit:
            {
                var open = Smooth(Mathf.InverseLerp(0.3f, 1.2f, t));
                _hall.DoorLeft.localPosition = new Vector3(-IntroHallBuilder.DoorHalf / 2f - open * (IntroHallBuilder.DoorHalf - 0.02f), 1.05f, -0.03f);
                _hall.DoorRight.localPosition = new Vector3(IntroHallBuilder.DoorHalf / 2f + open * (IntroHallBuilder.DoorHalf - 0.02f), 1.05f, -0.03f);
                // 朝倉: 戸の外 0.6 m まで出て、3.0 秒から右へ曲がりつつ廊下の真ん中へ
                var step = Smooth(Mathf.InverseLerp(1.0f, 3.2f, t));
                var turn = Smooth(Mathf.InverseLerp(3.0f, 5.0f, t));
                var az = Mathf.Lerp(1.05f, -0.6f, step) + Mathf.Lerp(0f, -0.55f, turn);
                var ax = Mathf.Lerp(0f, -0.4f, turn);
                var moving = Mathf.Clamp01(Mathf.InverseLerp(1.3f, 1.8f, t));
                Put(_hall.Asakura, new Vector3(ax, 0f, az), _plateA + moving * 0.008f * Mathf.Abs(Mathf.Sin(Mathf.PI * t / 0.55f)));
                // カメラは朝倉の胸を少し遅れて追い、曲がるのに合わせて廊下の側へ下がる
                var desired = Vector3.Lerp(new Vector3(-1.25f, 1.5f, -2.05f), new Vector3(ax - 1.9f, 1.5f, -1.22f), Smooth(Mathf.InverseLerp(3.0f, 5f, t)));
                _rig.Step(desired, new Vector3(ax, 1.5f, az), 0.8f, 0.5f, dt);
                Frame(dt);
                break;
            }
            case Part.Walk:
            {
                // 止まった所から 0.5 秒で歩みに乗り、廊下の終わりの手前で 1 秒かけて止まる
                var start = new Vector3(-0.4f, 0f, -1.15f);
                var dist = Mathf.Min(WalkSpeed * (t - 0.5f * (1f - Mathf.Exp(-t / 0.5f))), WalkLimit);
                var ax = start.x - dist;
                var walking = dist < WalkLimit ? 1f : 0f;
                Put(_hall.Asakura, new Vector3(ax, 0f, start.z), _plateA + walking * 0.01f * Mathf.Abs(Mathf.Sin(Mathf.PI * t / 0.55f)));
                // 扉は秘書室の内側へ開き、秘書は扉の口を真っすぐ出切ってから朝倉の斜め後ろへ
                var doorOpen = Smooth(Mathf.InverseLerp(0.2f, 1.0f, t)) * (1f - Smooth(Mathf.InverseLerp(2.4f, 3.2f, t)));
                _hall.SecretaryDoor.localRotation = Quaternion.Euler(0f, -80f * doorOpen, 0f);
                var s = _hall.Secretary;
                if (t >= 0.6f)
                {
                    s.gameObject.SetActive(true);
                    var outOf = Smooth(Mathf.InverseLerp(0.6f, 1.6f, t));
                    var join = Smooth(Mathf.InverseLerp(1.6f, JoinSeconds, t));
                    var from = IntroHallBuilder.SecretaryDoorSpot + new Vector3(0f, 0f, -0.5f);
                    var doorway = IntroHallBuilder.SecretaryDoorSpot + new Vector3(0f, 0f, 0.45f);
                    var to = new Vector3(ax + 0.4f, 0f, start.z - 0.55f);
                    var spot = join <= 0f ? Vector3.Lerp(from, doorway, outOf) : Vector3.Lerp(doorway, to, join);
                    Put(s, spot, _plateS + walking * 0.009f * Mathf.Abs(Mathf.Sin(Mathf.PI * (t + 0.27f) / 0.5f)));
                }
                // 朝倉の 2.2 m 前を少し遅れて後ずさる。見る先は朝倉と秘書の間を少し朝倉寄りに
                var lookAt = new Vector3(ax + (s.gameObject.activeSelf ? 0.12f : 0f), 1.52f, start.z - 0.15f);
                _rig.Step(new Vector3(ax - 2.2f, 1.5f, -1.22f), lookAt, 0.8f, 0.5f, dt);
                Frame(dt);
                break;
            }
            case Part.OfficeWalk:
            {
                // 速さは 0.6 秒で上げて 1.0 m/s、最後の 0.9 秒で緩めて椅子の横で止まる。歩みの上下 7 mm・左右 4 mm
                var d = Mathf.Clamp(Trapezoid(t, OfficeWalkSeconds, 0.6f, 0.9f) * _pathLen, 0f, _pathLen);
                var pace = Mathf.Clamp01(Mathf.Min(t / 0.6f, (OfficeWalkSeconds - t) / 0.9f));
                var body = PathAt(d) + new Vector3(0f, pace * 0.007f * Mathf.Sin(2f * Mathf.PI * 1.8f * t), 0f) + Vector3.Cross(Vector3.up, (PathAt(d + 0.1f) - PathAt(d)).normalized) * pace * 0.004f * Mathf.Sin(2f * Mathf.PI * 0.9f * t);
                var near = Smooth(Mathf.InverseLerp(OfficeWalkSeconds * 0.35f, OfficeWalkSeconds - 0.2f, t));
                var lookTarget = Vector3.Lerp(new Vector3(-0.4f, 1.0f, 1.2f), new Vector3(0f, 0.75f, -0.1f), near);
                _rig.Step(body, lookTarget, 0.12f, 0.5f, dt);
                _rig.Apply(this, 46f, _clock, 0.5f);
                break;
            }
            case Part.Sit:
            {
                // 椅子は扉の側（+x）へ座面を向けてある。椅子の前で振り向き（ほぼ半回転なので 3.6 秒・2.4 秒では 1 コマ 10° 回った）、腰を落とし（2.8〜4.6 秒）、
                // 座ってから椅子ごと机へ回る（4.4〜6.0 秒・目は椅子の軸の回りを回る）。立ったまま机へ俯くと机だけのコマになった
                var standAt = new Vector3(0.12f, 1.52f, 0.02f);
                var turn = Smooth(Mathf.InverseLerp(0f, 3.6f, t));
                var down = Smooth(Mathf.InverseLerp(2.8f, 4.6f, t));
                var swivel = Smooth(Mathf.InverseLerp(4.4f, 6.0f, t));
                var settle = -0.01f * Mathf.Sin(Mathf.PI * Mathf.Clamp01((t - 4.5f) / 0.4f));
                var yaw = ChairOpenYaw * (1f - swivel);
                var pivot = _chair != null ? _chair.position : _seat.Position;
                pivot.y = 0f;
                var seatedPos = pivot + Quaternion.Euler(0f, yaw, 0f) * (_seat.Position - pivot);
                var seatedRot = Quaternion.Euler(0f, yaw, 0f) * _seat.Rotation;
                var side = Quaternion.Euler(0f, ChairOpenYaw, 0f) * _seat.Rotation * Vector3.forward;
                side.y = 0f;
                var pos = Vector3.Lerp(Vector3.Lerp(_sitFromPos, standAt, turn), seatedPos, down) + new Vector3(0f, settle, 0f);
                // 振り向きは見る点でなく向きで補う（見る点を混ぜると目の近くを通る所で 1 コマ 7° 回った）
                var standRot = Quaternion.Slerp(Quaternion.LookRotation(_sitFromLook - _sitFromPos, Vector3.up), Quaternion.LookRotation(side.normalized * 6f + new Vector3(0f, -0.3f, 0f), Vector3.up), turn);
                Camera.transform.position = pos;
                Camera.transform.rotation = Quaternion.Slerp(standRot, seatedRot, down);
                Camera.fieldOfView = Mathf.Lerp(46f, _seat.Fov, down);
                TurnChair(yaw);
                break;
            }
            case Part.Seated:
                TurnChair(0f);
                // 息づかいほどの上下（2 mm）
                Camera.transform.SetPositionAndRotation(_seat.Position + new Vector3(0f, 0.002f * Mathf.Sin(2f * Mathf.PI * 0.25f * t), 0f), _seat.Rotation);
                Camera.fieldOfView = _seat.Fov;
                break;
        }
    }

    void TurnChair(float yaw)
    {
        if (_chair != null) _chair.localRotation = _chairBase * Quaternion.Euler(0f, yaw, 0f);
    }

    void Put(Transform person, Vector3 spot, float y)
    {
        IntroHallBuilder.Place(person, spot);
        person.localPosition = new Vector3(person.localPosition.x, y, person.localPosition.z);
    }

    void BuildPath()
    {
        // 扉の内（右の壁の奥）→ 机の右を通り → 椅子の後ろ（奥行き -0.3 m より後ろへ回ると紙の地の一色になった）
        _eyes = new[] { new Vector3(2.95f, 1.6f, 5.0f), new Vector3(2.7f, 1.6f, 3.1f), new Vector3(2.6f, 1.6f, 1.0f), new Vector3(2.2f, 1.58f, 0.55f), new Vector3(0.8f, 1.5f, 0.05f) };
        // 道の長さの表（u を 400 に刻んだ所までの長さ）。道のりから u を引いて、どの区間でも同じ速さで進む
        const int samples = 400;
        _cumulative = new float[samples + 1];
        _pathLen = 0f;
        var prev = _eyes[0];
        for (var i = 1; i <= samples; i++)
        {
            var p = CurveAt(i / (float)samples);
            _pathLen += (p - prev).magnitude;
            _cumulative[i] = _pathLen;
            prev = p;
        }
        OfficeWalkSeconds = _pathLen / 1.0f + 0.75f;
    }

    Vector3 CurveAt(float u)
    {
        u = Mathf.Clamp01(u) * (_eyes.Length - 1);
        var k = Mathf.Min(_eyes.Length - 2, Mathf.FloorToInt(u));
        return CatmullRom(_eyes, k, u - k);
    }

    Vector3 PathAt(float d)
    {
        d = Mathf.Clamp(d, 0f, _pathLen);
        var n = _cumulative.Length - 1;
        var i = Array.BinarySearch(_cumulative, d);
        if (i < 0) i = ~i;
        i = Mathf.Clamp(i, 1, n);
        var f = Mathf.InverseLerp(_cumulative[i - 1], _cumulative[i], d);
        return CurveAt((i - 1 + f) / n);
    }

    // ---- 描く

    public bool Draw()
    {
        if (_disposed || Camera == null) return false;
        var previous = RenderTexture.active;
        try
        {
            if (!EnsureTargets()) return false;
            if (_hall != null)
            {
                foreach (var plate in _hall.Plates) IntroHallBuilder.Face(plate.transform, Camera.transform.position);
                WithEnvironment(() => IntroHallBuilder.UpdateMirror(_hall, Camera));
            }
            if (_rough != null)
            {
                var ok = false;
                _litFailed = false;
                WithEnvironment(() => ok = _rough.RenderFrame(_target, ShootLit, true, Vector2.zero));
                if (ok && !_litFailed) return true;
                Drop(_litFailed ? L.T("光ありの絵の段を作れない") : L.T("RenderFrame が失敗を返した"));
            }
            var drawn = false;
            WithEnvironment(() => drawn = ShootMsaa(_target));
            return drawn;
        }
        catch (Exception e)
        {
            FailReason = L.F("描けない: {0}", e.Message);
            Debug.LogWarning("[intro] " + FailReason);
            return false;
        }
        finally
        {
            RenderTexture.active = previous;
        }
    }

    // 人の板を隠した光ありの絵（板は RoomRough が ID の深度で重ねる）
    void ShootLit(RenderTexture dst)
    {
        if (_hall != null) foreach (var plate in _hall.Plates) if (plate != null) plate.enabled = false;
        try { if (!ShootMsaa(dst)) _litFailed = true; }
        finally { if (_hall != null) foreach (var plate in _hall.Plates) if (plate != null) plate.enabled = !(_secretaryHidden && plate.transform == _hall.Secretary); }
    }

    bool ShootMsaa(RenderTexture dst)
    {
        if (_msaa == null || _msaa.antiAliasing != RoomMsaa.Current)
        {
            Kill(ref _msaa);
            _msaa = RoomMsaa.CreateCurrent(Width, Height, 24, out _);
            if (_msaa == null) { FailReason = L.T("RenderTexture を作れない（光ありの絵の段）"); return false; }
        }
        Camera.targetTexture = _msaa;
        Camera.Render();
        Camera.targetTexture = null;
        Graphics.Blit(_msaa, dst);
        return true;
    }

    bool EnsureTargets()
    {
        if (_target != null && _target.IsCreated()) return true;
        Kill(ref _target);
        _target = new RenderTexture(Width, Height, 0, RenderTextureFormat.ARGB32) { antiAliasing = 1, name = "intro" };
        if (_target.Create()) return true;
        Kill(ref _target);
        FailReason = L.T("RenderTexture を作れない（演出の絵）");
        return false;
    }

    void Drop(string reason)
    {
        Debug.LogWarning("[intro] ラフ画の処理を外す。ふつうの 3D で描く: " + reason + (_rough?.FailReason != null ? " ／ " + _rough.FailReason : string.Empty));
        ReleaseRough();
    }

    void ReleaseRough()
    {
        if (_rough == null) return;
        _rough.ReleaseTargets();
        _rough.Dispose();
        _rough.ReleaseCopies();
        _rough = null;
    }

    void ReleaseHall()
    {
        ReleaseRough();
        if (_hall == null) return;
        IntroHallBuilder.Release(_hall);
        _hall = null;
    }

    // 演出の層を、画面側の有効なカメラから外す（演出のカメラは自分の層だけを描く）
    void Exclude(int[] layers)
    {
        var bits = 0;
        foreach (var layer in layers) bits |= 1 << layer;
        foreach (var camera in Camera.allCameras)
            if (camera != Camera && (_hall == null || camera != _hall.MirrorCamera)) camera.cullingMask &= ~bits;
        var root = _hall != null ? _hall.Root.transform : _room.Root.transform;
        foreach (var light in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
            if (!light.transform.IsChildOf(root)) light.cullingMask &= ~bits;
    }

    // ---- 小道具

    void Aim(Vector3 eye, Vector3 look, float fov, float yaw, float pitch)
    {
        Camera.transform.position = eye;
        Camera.transform.rotation = Quaternion.LookRotation(look - eye, Vector3.up) * Quaternion.Euler(pitch, yaw, 0f);
        Camera.fieldOfView = fov;
    }

    // 廊下の写し方（上の HallFov の説明）。見る向きの左右は Rig のまま、上下と画角を板の下端と頭から決める
    void Frame(float dt)
    {
        var pos = _rig.Pos;
        var flat = _rig.Look - pos;
        flat.y = 0f;
        if (flat.sqrMagnitude < 1e-6f) flat = Vector3.forward;
        flat.Normalize();
        var right = Vector3.Cross(Vector3.up, flat);
        var aspect = Width / (float)Height;
        // 左右は上限の画角より 2 割広く見る（画面の端から入ってくる人を入る前から数え、追う遅れで下端が見えないように）
        var halfWide = Mathf.Tan(HallFov * Mathf.Deg2Rad / 2f) * aspect * 1.2f;
        // low は板の下端の見上げ角のうち一番高い物（奥の人の下端ほど画面の上に来るので、全員の下端を外へ出すにはこれを画面の下端より下へ）。high は頭の上端の一番高い物
        float low = float.MinValue, high = float.MinValue;
        foreach (var plate in new[] { _hall.Asakura, _hall.Secretary })
        {
            if (plate == null || !plate.gameObject.activeInHierarchy) continue;
            var bottom = plate.TransformPoint(new Vector3(0f, -0.5f, 0f));
            var head = plate.TransformPoint(new Vector3(0f, 0.5f - HeadRow, 0f));
            var ahead = Vector3.Dot(bottom - pos, flat);
            // カメラの後ろと、画面の左右の外にいる人は数えない
            if (ahead < 0.2f || Mathf.Abs(Vector3.Dot(bottom - pos, right)) / ahead > halfWide) continue;
            low = Mathf.Max(low, Mathf.Atan2(bottom.y - pos.y, ahead));
            high = Mathf.Max(high, Mathf.Atan2(head.y - pos.y, Vector3.Dot(head - pos, flat)));
        }
        float fov, pitch;
        var kb = (FrameBottom - Height / 2f) / (Height / 2f);
        var kh = (Height / 2f - FrameHead) / (Height / 2f);
        if (low == float.MinValue)
        {
            fov = HallFov;
            pitch = Mathf.Atan2(_rig.Look.y - pos.y, Vector3.Dot(_rig.Look - pos, flat));
        }
        else
        {
            // 見上げ c を、頭が上から FrameHead・下端が FrameBottom に来る所で二分して求める（tan(high-c)/tan(c-low) = kh/kb）
            float lo = low, hi = high;
            for (var i = 0; i < 30; i++)
            {
                var c = (lo + hi) / 2f;
                if (Mathf.Tan(high - c) * kb > Mathf.Tan(c - low) * kh) lo = c; else hi = c;
            }
            pitch = (lo + hi) / 2f;
            var half = Mathf.Tan(pitch - low) / kb;
            fov = 2f * Mathf.Atan(half) * Mathf.Rad2Deg;
            // 上限の画角で下端を外へ出しても頭が FrameHead より上に来る（人が十分大きく写る）ときは、上限の画角のまま下端の条件だけで見上げを決める
            if (fov > HallFov)
            {
                fov = HallFov;
                pitch = low + Mathf.Atan(kb * Mathf.Tan(HallFov * Mathf.Deg2Rad / 2f));
            }
        }
        if (!_framed)
        {
            _frameFov = fov;
            _framePitch = pitch;
            _frameFovVel = _framePitchVel = 0f;
            _framed = true;
        }
        else if (dt > 0f)
        {
            // 今の画角と見上げのままでは下端が画面に入るとき（人が出てきた・近づいた）は速く追う。引くときはゆっくり
            var exposed = low != float.MinValue && Mathf.Tan(_framePitch - low) < Mathf.Tan(_frameFov * Mathf.Deg2Rad / 2f) * kb;
            var smooth = exposed ? FrameCatch : FrameSmooth;
            _frameFov = Mathf.SmoothDamp(_frameFov, fov, ref _frameFovVel, smooth, Mathf.Infinity, dt);
            _framePitch = Mathf.SmoothDamp(_framePitch, pitch, ref _framePitchVel, smooth, Mathf.Infinity, dt);
        }
        var look = pos + flat + Vector3.up * Mathf.Tan(_framePitch);
        Shake(_clock, 1f, out var yaw, out var tilt);
        Aim(pos, look, _frameFov, yaw, tilt);
    }

    // ゆっくりした手持ちの揺れ（Perlin・0.25°）
    static void Shake(float t, float shake, out float yaw, out float pitch)
    {
        yaw = (Mathf.PerlinNoise(t * 0.25f, 3.1f) - 0.5f) * 0.24f * shake;
        pitch = (Mathf.PerlinNoise(7.3f, t * 0.22f) - 0.5f) * 0.2f * shake;
    }

    // 目標へ少し遅れて付くカメラ（位置と見る先を別々の臨界減衰で追う）。Apply で手持ちの揺れを足す
    sealed class Rig
    {
        public Vector3 Pos, Look;
        Vector3 _posVel, _lookVel;
        public Rig(Vector3 pos, Vector3 look) { Pos = pos; Look = look; }
        public void Step(Vector3 pos, Vector3 look, float posSmooth, float lookSmooth, float dt)
        {
            if (dt <= 0f) return;
            Pos = Vector3.SmoothDamp(Pos, pos, ref _posVel, posSmooth, Mathf.Infinity, dt);
            Look = Vector3.SmoothDamp(Look, look, ref _lookVel, lookSmooth, Mathf.Infinity, dt);
        }
        public void Apply(IntroCinema owner, float fov, float t, float shake = 1f)
        {
            Shake(t, shake, out var yaw, out var pitch);
            owner.Aim(Pos, Look, fov, yaw, pitch);
        }
    }

    // 台形の速さで進んだ割合（0〜1）。total 秒のうち up 秒で上げ、down 秒で下げる
    static float Trapezoid(float t, float total, float up, float down)
    {
        var cruise = total - up - down;
        var full = up / 2f + cruise + down / 2f;
        float d;
        if (t <= up) d = t * t / (2f * up);
        else if (t <= up + cruise) d = up / 2f + (t - up);
        else { var r = Mathf.Min(t - up - cruise, down); d = up / 2f + cruise + r - r * r / (2f * down); }
        return d / full;
    }

    static Vector3 CatmullRom(Vector3[] p, int k, float t)
    {
        Vector3 p0 = p[Mathf.Max(0, k - 1)], p1 = p[k], p2 = p[k + 1], p3 = p[Mathf.Min(p.Length - 1, k + 2)];
        float t2 = t * t, t3 = t2 * t;
        return 0.5f * (2f * p1 + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
    }

    static float Smooth(float t) { t = Mathf.Clamp01(t); return t * t * (3f - 2f * t); }

    static void WithEnvironment(Action draw)
    {
        var saved = HqRoomBuilder.SaveEnvironment();
        HqRoomBuilder.ApplyEnvironment();
        try { draw(); }
        finally { HqRoomBuilder.RestoreEnvironment(saved); }
    }

    static void Kill(ref RenderTexture rt)
    {
        if (rt == null) return;
        if (RenderTexture.active == rt) RenderTexture.active = null;
        rt.Release();
        MeetingRoomBuilder.Kill(rt);
        rt = null;
    }

    // 人の板。立ち姿のラフ画（488×672・読める絵）を板（488×932・あごは行 470）の高さに置き直す（頭の上端を板の上から 79 行目に置く）。
    // ラフ画の下の端は平らに切れているので、下の 32 行で透明へぼかす（立ち姿の板の胴が真横に切れて見えた・検収役。160 行では胴が透けて見えた）
    public static Texture2D SketchPlate(Texture2D sketch)
    {
        const int plateH = 932, offset = 79, fade = 32;
        var plate = new Texture2D(sketch.width, plateH, TextureFormat.RGBA32, false);
        plate.SetPixels32(new Color32[sketch.width * plateH]);
        var pixels = sketch.GetPixels();
        for (var y = 0; y < fade && y < sketch.height; y++)
        {
            var k = Mathf.SmoothStep(0f, 1f, y / (float)fade);
            for (var x = 0; x < sketch.width; x++) pixels[y * sketch.width + x].a *= k;
        }
        plate.SetPixels(0, plateH - offset - sketch.height, sketch.width, sketch.height, pixels);
        plate.Apply();
        return plate;
    }

    // Resources の人のラフ画（Room3D/person-sketch-<鍵>.png の写し）から板を作る。無ければ null
    public static Texture2D SketchPlate(string key)
    {
        var asset = Resources.Load<TextAsset>("Room3D/person-sketch-" + key + ".png");
        if (asset == null) return null;
        var sketch = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        sketch.LoadImage(asset.bytes);
        var plate = SketchPlate(sketch);
        MeetingRoomBuilder.Kill(sketch);
        return plate;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseHall();
        if (_room != null)
        {
            _room.Root.SetActive(false);
            MeetingRoomBuilder.Kill(_room.Root);
            if (_room.Share != null) foreach (var owned in _room.Share.Owned) MeetingRoomBuilder.Kill(owned);
            _room = null;
        }
        Kill(ref _target);
        Kill(ref _msaa);
    }
}
