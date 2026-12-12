using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// 上場の式典（勝ちの終わり・期 16 の取締役会の「業績録へ」の後、最終業績録の前）。流れはユーザーの草案（タスク 20261119-e767ea10 の k2）:
// 0 本社で水野が書面決議の同意がそろったと言い、株主総会の決議の省略（会社法 319 条）の窓（ユーザー 11/19）→ 1 暗転 → 2 回るチッカー 3 秒 → 3 1 秒で鐘の場へ・議長から順に鳴らす（替わるたび 0.5 秒の暗転・社長の前は 1.5 秒・社長の番は長め）
// → 4 暗転し記念スクリーンの前に 5 人が花束で 5 秒 → 5 チッカーへフェードで戻り、クリアの言葉。
// 16期で終了し申請準備を完了した場合の後日談。額・株数・期は出さない（20261119-fed6d009）。
// 時刻は実時間の差から毎回求める（他のアプリとの行き来でコマが止まっても、戻れば追いつく・20261118-4d2992b6）。会場を作れない・描けないときは式典を飛ばして onDone へ進む
public sealed class IpoCeremonyMovie
{
    public const string LayerName = "ipoCeremony";
    // 鐘を鳴らす順（議長から取締役、最後に社長）。取締役の並びは解任の採決と同じ（DismissalVoteScript.DirectorPortraits から議長を除く）
    public static readonly string[] BellOrder = { "kuze", "enomoto", "mizuno", "aihara", "asakura" };
    // 記念撮影の並び（左から）。社長が中央
    public static readonly string[] PhotoOrder = { "mizuno", "enomoto", "asakura", "kuze", "aihara" };

    // 秒数（草案の数字。無い所は案）
    const float FadeIn = 0.5f;
    const float BlackHold = 1f;
    const float TickerHold = 3f;
    const float ToBell = 1f;
    const float Turn = 2.4f;
    const float PresidentTurn = 4.8f;
    const float Gap = 0.5f;
    const float PresidentGap = 1.5f;
    const float ToScreenOut = 0.5f;
    const float ToScreenBlack = 0.3f;
    const float ScreenHold = 5f;
    const float CrossFade = 1.2f;
    const float ClearDelay = 0.6f;
    const float ClearFade = 0.8f;
    // 1 回の打ちの中の拍（構え → 打つ → 戻す）。打った瞬間に鐘が鳴り揺れ始める
    const float WindUp = 0.5f;
    const float StrikeAt = 0.68f;
    const float Recoil = 1.1f;
    // チッカーの字の流れ（帯の絵 1 枚ぶんを 10 秒）。parts.md の 0.025 は遅すぎて流れて見えなかった（案）
    const float TickerSpeed = 0.1f;
    // 式典の曲（Resources/Bgm/ipo）の割合。根拠はタスク 20261119-22a131ed（試作の Artifact の音量 0.6 の 8 割）。
    // ゲームは設定の音量（既定 70・Sfx.Volume）を掛けるので、既定の音量で Artifact と同じ大きさになるよう ÷0.7
    const float IpoMusicShare = 0.6f * 0.8f / 0.7f;

    readonly VisualElement _host;
    readonly Action _onDone;
    // false は準備の途中の終わり（上場を見送る）: 水野の 2 行 → 株価を流すチッカー → 最後の 2 行（書面決議・鐘・記念撮影は無い）
    readonly bool _listed;
    readonly VisualElement _layer;
    readonly VisualElement _picture;
    readonly VisualElement _frozenView;
    readonly VisualElement _curtain;
    readonly VisualElement _caption;
    readonly VisualElement _clear;
    readonly Button _skip;
    readonly float[] _turnStart = new float[BellOrder.Length];
    readonly float[] _swing = new float[BellOrder.Length];
    readonly bool[] _rung = new bool[BellOrder.Length];
    CeremonyText _text;
    IpoCeremonyView _view;
    RenderTexture _frozen;
    IVisualElementScheduledItem _tick;
    float _start;
    float _end;
    int _person = -1;
    IpoShot _lastShot;
    bool _drawnOnce;
    bool _finished;
    AudioClip _bell;
    int _filmFrame;

    public static bool Busy { get; private set; }

    // true は通常版の上場（遊びが続く）: 字幕に「その後」「審査を経て」を付けず、最後の紙のボタンを「経営を続ける」にする
    readonly bool _continuing;

    IpoCeremonyMovie(VisualElement host, Action onDone, bool listed, bool continuing)
    {
        _host = host;
        _onDone = onDone;
        _listed = listed;
        _continuing = continuing;
        _layer = Fill(new VisualElement());
        _layer.name = LayerName;
        Parts.AttachStyle(_layer);
        _layer.pickingMode = PickingMode.Position;
        _picture = Fill(new VisualElement());
        _picture.pickingMode = PickingMode.Ignore;
        _frozenView = Fill(new VisualElement());
        _frozenView.pickingMode = PickingMode.Ignore;
        _frozenView.style.display = DisplayStyle.None;

        // 結末の場面であることを最初のチッカーの間に言う（Core では上場していない・判断の紙の案 A の「審査を経て上場した」）
        _caption = Parts.MakePaper();
        _caption.pickingMode = PickingMode.Ignore;
        Place(_caption, 210f, 452f, 540f, 44f);
        // 17〜40 期に Core で本当に上場した終わりは、もう上場しているので「その後」「審査を経て」を付けない
        _caption.Add(Text(continuing || GameRun.EndedBy == GameRun.EndKind.Listed
            ? L.F("{0}は、{1}に上場した。", AppHeader.CompanyName, CeremonyText.Exchange)
            : L.F("その後、{0}は審査を経て、{1}に上場した。", AppHeader.CompanyName, CeremonyText.Exchange), "parts__text"));
        Center(_caption);
        _caption.style.display = DisplayStyle.None;
        // 終わった世界が無いのはタイトルからの撮影の口（debugipo=postpone）だけ。そのときは 1 年として出す
        var world = GameRun.EndWorld ?? GameRun.ReadWorld;
        _clear = BuildClear(listed ? (world != null && Carrier.Core.Governance.Misconduct.IronicEnding(world) ? IronicClearLines : ClearLines) : LongEnd ? EndingView.LongClearLines() : PostponedClearLines(world == null ? 1 : CoreLoop.PlanOf(world).MissedYears));
        _clear.style.display = DisplayStyle.None;
        _curtain = Fill(new VisualElement());
        _curtain.AddToClassList("parts-curtain");
        _curtain.style.opacity = 0f;
        _curtain.pickingMode = PickingMode.Ignore;
        _skip = Parts.MakeButton(L.T("スキップ"), Finish);
        Place(_skip, 852f, 12f, 92f, 36f);
        _skip.style.display = DisplayStyle.None;
        _layer.Add(_picture);
        _layer.Add(_frozenView);
        _layer.Add(_caption);
        _layer.Add(_clear);
        _layer.Add(_curtain);
        _layer.Add(_skip);
    }

    // host の上に特別決議の窓を出し、押されたら暗転して式典を始める。式典の最後（または飛ばした・描けなかった）に onDone を 1 回呼ぶ
    public static void Play(VisualElement host, Action onDone, bool listed = true, bool continuing = false)
    {
        if (Busy)
        {
            onDone();
            return;
        }
        Busy = true;
        IpoCeremonyMovie movie = null;
        try
        {
            movie = new IpoCeremonyMovie(host, onDone, listed, continuing);
            movie.ShowOffice();
        }
        catch (Exception e)
        {
            // 始められなくても最終業績録へ進む（行き止まりにしない・rev-ipo の P1）
            Debug.LogWarning("[ipo] 式典を始められない。飛ばす: " + e.Message);
            Busy = false;
            movie?._resolution?.RemoveFromHierarchy();
            movie?._layer.RemoveFromHierarchy();
            onDone();
        }
    }

    // 0a. 本社の部屋に水野が現れて話す（議長の予告と同じ舞台・1 字ずつ出して押すと進む・ユーザー 11/19）。部屋を描けなければ台詞を飛ばして決議の窓へ
    public static readonly string[] OfficeLines =
    {
        L.T("先ほど、蒼穹キャピタルから上場に関する書面決議への同意のメールが届いたよ。"),
        L.T("君も賛成しているから、これで株主全員の同意がそろった。上場だ。"),
    };
    // 準備の途中: 主幹事（引受審査をする証券会社）が申請の見送りを勧めた体（主幹事の引受審査を通らないと取引所へ申請できない・EY「IPOの基礎 2026 第10章」）
    public static readonly string[] PostponedLines =
    {
        L.T("主幹事の証券会社から、今年の上場の申請は見送るよう言われたよ。"),
        L.T("来年の数字で、もう一度挑もう。"),
    };
    // 最長枠の末の準備未了: 見送って続ける話はせず、届かなかった事実だけを言う（EndingView.LongUnfinishedLines と同じ区別）
    public static string[] LongLines(bool applied) => applied
        ? new[] { L.F("上場の申請はしたけれど、{0}末までに上場は成立しなかったよ。", GameRun.YearLabelOf(GameRun.UnityroomMaxPeriods)), L.T("ここまでの歩みを、最終業績録で振り返ろう。") }
        : new[] { L.F("{0}末までに、上場の申請には届かなかったよ。", GameRun.YearLabelOf(GameRun.UnityroomMaxPeriods)), L.T("ここまでの歩みを、最終業績録で振り返ろう。") };
    static bool LongEnd => GameRun.EndWorld != null && GameRun.EndPeriodNumber > GameRun.ShortTermPeriods;
    // 上場するときは、水野が取引所の審査が通ったと告げてから書面決議の話に入る（C6・RestSceneScript.ReviewPassedLine）
    string[] Lines => _listed ? ListedLines : LongEnd ? LongLines(GameRun.EndWorld.IpoApplyTick.HasValue) : PostponedLines;
    static string[] ListedLines => new[] { RestSceneScript.ReviewPassedLine(CeremonyText.Exchange), OfficeLines[0], OfficeLines[1] };
    const string OfficeSpeaker = "mizuno";
    VisualElement _bubble;
    int _line = -1;

    void ShowOffice()
    {
        _host.Add(_layer);
        _layer.RegisterCallback<PointerUpEvent>(_ => Press());
        Tween(FadeIn, t => _curtain.style.opacity = t, () =>
        {
            if (!DrawOffice())
            {
                Guard(AfterOffice);
                return;
            }
            // 幕が明ける前に部屋の絵を入れる（rev-ipo2 の P2）。null は WebGL で catch に届かないので条件で除く
            var office = HqProposalView.Room3D?.Target;
            if (office != null) _picture.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(office));
            Tween(FadeIn, t => _curtain.style.opacity = 1f - t, () => Guard(() => Speak(0)));
        });
    }

    static bool DrawOffice()
    {
        try
        {
            if (!HqProposalView.EnsureRoom3D() || HqProposalView.Room3D == null) return false;
            var room = HqProposalView.Room3D;
            // 板を替えたら、描けなくても戻す（rev-ipo2 の P1-4）
            _officeDrawn = true;
            room.SetPerson(OfficeSpeaker, HqRoomBuilder.LoadRuntimeTag("meeting-person-" + OfficeSpeaker));
            return room.TrySetFrame(HqRoomView.FrameCount - 1);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[ipo] 本社の部屋を描けない。水野の台詞を飛ばす: " + e.Message);
            return false;
        }
    }

    // 台詞・窓の段で投げたら式典を閉じて最終業績録へ（Tween と押しの後は Play の try の外・rev-ipo2 の P1-1）
    void Guard(Action step)
    {
        try { step(); }
        catch (Exception e)
        {
            Debug.LogWarning("[ipo] 式典を進められない。飛ばす: " + e.Message);
            Finish();
        }
    }

    static bool _officeDrawn;
    ScenePace _typer;

    void Speak(int line)
    {
        if (_finished) return;
        _bubble?.RemoveFromHierarchy();
        if (line >= Lines.Length)
        {
            _line = -1;
            AfterOffice();
            return;
        }
        _line = line;
        // 吹き出しは水野の左に置くので、しっぽは右の端（話し手の側）に付ける
        _bubble = Parts.MakeBubble(PersonRoster.NameOf(OfficeSpeaker), Lines[line], rightSide: true);
        // 名前は右寄せにすると後ろの掛け軸に重なって読めないので、左の壁の上に残す
        var speaker = _bubble.Q<Label>(className: "parts-bubble__speaker");
        if (speaker != null) speaker.style.unityTextAlign = TextAnchor.UpperLeft;
        _bubble.pickingMode = PickingMode.Ignore;
        // 台詞は 1 字ずつ出し、出終わってから右下の ▶（最後は ×）を出す。印は台詞の下の行に場所だけ取っておく
        var body = _bubble.Q(className: "parts-bubble__body");
        var mark = ScenePace.MakeMark(line == Lines.Length - 1);
        mark.style.width = StyleKeyword.Auto;
        mark.style.alignSelf = Align.FlexEnd;
        body.Add(mark);
        Place(_bubble, 150f, 170f, 320f, -1f);
        _layer.Insert(_layer.IndexOf(_curtain), _bubble);
        Sfx.Play(Sfx.Cue.Click);
        _typer?.Stop();
        _typer = ScenePace.Begin(_layer, new[] { body.Q<Label>(className: "parts__text") }, mark, keepLayout: true);
    }

    // 押し: 出ている途中は最後まで出す・出終わっていれば次の台詞へ（最後は窓へ）
    void Press()
    {
        if (_line < 0 || _finished) return;
        if (_typer != null && _typer.FinishIfTyping()) return;
        Guard(() => Speak(_line + 1));
    }

    // 本社の部屋を借りた分を戻す（人の板を久世に・置き場を放す。本社を開き直すと作り直す）
    static void ReleaseOffice()
    {
        if (!_officeDrawn) return;
        _officeDrawn = false;
        try
        {
            HqProposalView.Room3D?.RestoreKuzePerson();
            HqProposalView.ReleaseRoom3DTargets();
        }
        catch (Exception e)
        {
            Debug.LogWarning("[ipo] 本社の部屋を戻せない: " + e.Message);
        }
    }

    // 上場するときは書面決議の窓、見送るときはそのまま暗転してチッカーへ
    void AfterOffice()
    {
        if (_listed) ShowResolution();
        else Cover();
    }

    // 0b. 株主総会の決議の省略（書面決議）。根拠: 会社法 319 条 1 項（議決権のある株主の全員が書面か電磁的記録で同意すれば、提案を可決する決議があったものとみなす）。
    // 事項は 309 条 2 項（特別決議）の物。額と株数は出さない
    void ShowResolution()
    {
        var window = Parts.MakeWindow(L.T("株主総会の決議の省略（書面決議）"), Cover, Parts.WindowWidth.Narrow, Parts.ScrimSpan.Full);
        window.Overlay.name = LayerName + "-resolution";
        foreach (var (title, result) in Resolutions)
            window.Body.Add(Parts.MakeRow(title, result));
        window.Body.Add(Text(L.T("議決権のある株主の全員から、電磁的記録（メール）で提案への同意が届いた。会社法 319 条 1 項により、株主総会の特別決議があったものとみなす。"), "parts__text"));
        var go = Parts.MakeButton(L.T("上場の式典へ"), Cover, Parts.Kind.Primary);
        go.name = "ipoCeremonyGo";
        window.Body.Add(go);
        _host.Add(window.Overlay);
        _resolution = window.Overlay;
        Sfx.Play(Sfx.Cue.Paper);
    }

    VisualElement _resolution;

    public static readonly (string Title, string Result)[] Resolutions =
    {
        (L.T("第1号議案　定款の変更（株式の譲渡制限の廃止）"), L.T("可決とみなす")),
        (L.T("第2号議案　上場に伴う募集株式の発行"), L.T("可決とみなす")),
        (L.T("第3号議案　オーバーアロットメントに伴う第三者割当増資"), L.T("可決とみなす")),
    };

    // 1. 暗転。暗い間に字の絵と会場を作る（会場の表は 1〜2 秒かかる）
    void Cover()
    {
        if (_listed)
        {
            if (_resolution == null) return;
            _resolution.RemoveFromHierarchy();
            _resolution = null;
            Sfx.EnterSceneMusic("ipo", IpoMusicShare);
        }
        if (_layer.parent == null) _host.Add(_layer);
        Tween(FadeIn, t => _curtain.style.opacity = Mathf.Max(_curtain.style.opacity.value, t), () =>
        {
            ReleaseOffice();
            try { _text = new CeremonyText(AppHeader.CompanyName, _listed ? null : StockItems(GameRun.EndWorld ?? GameRun.ReadWorld)); }
            catch (Exception e) { Debug.LogWarning("[ipo] 字の絵を作れない: " + e.Message); }
            if (_text == null || !_text.Ok)
            {
                Finish();
                return;
            }
            WaitText(0);
        });
    }

    void WaitText(int tries)
    {
        _layer.schedule.Execute(() =>
        {
            if (_finished) return;
            if (!_text.Ready && tries < 30)
            {
                WaitText(tries + 1);
                return;
            }
            if (!BuildHall())
            {
                Finish();
                return;
            }
            _layer.schedule.Execute(Begin).StartingIn(Mathf.RoundToInt(BlackHold * 1000f));
        }).StartingIn(16);
    }

    bool BuildHall()
    {
        try
        {
            var hall = IpoCeremonyBuilder.Build(_text.Ticker, _text.Screen, _text.Backdrop, _text.Podium, _text.Booth, PlateOf, PhotoOrder);
            // 会場の層を画面側のカメラと光から外す（外さないと本体のカメラが式典の間ずっと会場も描く）
            MeetingRoomBuilder.ExcludeLayerFromScene(hall.Root.transform, IpoCeremonyBuilder.RoomLayer);
            try { _view = new IpoCeremonyView(hall, rough: !LaunchOptions.Has("rtrough0")); }
            catch
            {
                IpoCeremonyBuilder.Release(hall);
                throw;
            }
            if (_view.Target == null) return false;
            _picture.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(_view.Target));
            _bell = IpoBellSound.Clip();
            return _view.Draw(IpoShot.Ticker, true);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[ipo] 会場を作れない。式典を飛ばす: " + e.Message);
            return false;
        }
    }

    internal static Texture2D PlateOf(string key) => HqRoomBuilder.HasRuntimeTag("meeting-person-" + key) ? MeetingRoomView.LoadRuntimeTexture("meeting-person-" + key) : null;

    // 2〜5 の時刻を決めて、毎コマの更新を始める
    void Begin()
    {
        if (_finished) return;
        var t = FadeIn + TickerHold + ToBell;
        for (var i = 0; i < BellOrder.Length; i++)
        {
            if (i > 0) t += i == BellOrder.Length - 1 ? PresidentGap : Gap;
            _turnStart[i] = t;
            // 揺れ幅はランダム（草案の 3）。社長は大きめ
            _swing[i] = i == BellOrder.Length - 1 ? UnityEngine.Random.Range(14f, 18f) : UnityEngine.Random.Range(7f, 12f);
            t += i == BellOrder.Length - 1 ? PresidentTurn : Turn;
        }
        _end = t;
        _start = Time.realtimeSinceStartup;
        _skip.style.display = DisplayStyle.Flex;
        _tick = _layer.schedule.Execute(Step).Every(16);
    }

    float BellEnd => _end;
    float ScreenIn => BellEnd + ToScreenOut + ToScreenBlack;
    float CrossStart => ScreenIn + FadeIn + ScreenHold;
    float ClearAt => _listed ? CrossStart + CrossFade + ClearDelay : FadeIn + TickerHold + ClearDelay;

    void Step()
    {
        if (_finished) return;
        var t = Time.realtimeSinceStartup - _start;
#if UNITY_EDITOR
        // 撮影の口（ipofilm・エディタだけ）: 時刻を 1/Fps 秒ずつ進め、前のコマの画面を JPG に書く（Artifact で式典だけを見せる・タスク e767ea10 の k3）
        if (LaunchOptions.Has("ipofilm") || LaunchOptions.Value("ipofilm") != null)
        {
            if (!IpoFilm.Step(_filmFrame, _turnStart, StrikeAt, ClearAt + ClearFade + 1f, out t)) return;
            _filmFrame++;
        }
#endif
        var shot = ShotAt(t);
        var moving = false;
        var curtain = CurtainAt(t);


        // チッカーは帯の字をいつも流す
        var flow = (t * TickerSpeed) % 1f;
        _view.Hall.TickerOuter.mainTextureOffset = new Vector2(flow, 0f);
        _view.Hall.TickerInner.mainTextureOffset = new Vector2((flow * 0.7f) % 1f, 0f);
        if (shot == IpoShot.Ticker) moving = true;

        if (shot == IpoShot.Bell)
        {
            var who = TurnAt(t);
            if (who != _person)
            {
                _person = who;
                IpoCeremonyBuilder.SetPlate(_view.Hall.BellPerson, _view.Hall.BellPersonMaterial, PersonTexture(BellOrder[who]), IpoCeremonyBuilder.BellPersonSpot);
                moving = true;
            }
            var u = t - _turnStart[who];
            if (u >= 0f)
            {

                IpoCeremonyBuilder.HammerAt(_view.Hall, HammerPhase(u));
                var since = u - StrikeAt;
                var angle = since <= 0f ? 0f : -_swing[who] * Mathf.Exp(-since * 1.3f) * Mathf.Sin(since * Mathf.PI * 2f / 1.1f);
                _view.Hall.BellPivot.localRotation = Quaternion.Euler(0f, 0f, angle);
                if (since > 0f && !_rung[who])
                {
                    _rung[who] = true;
                    // 半鐘は小さく聞こえる（タスク 20261119-22a131ed）ので、取り込みで最大にそろえたうえ設定の音量の 1.3 倍（社長は 1.43 倍）で鳴らす
            Sfx.PlayMade(_bell, who == BellOrder.Length - 1 ? 1.43f : 1.3f);
                }
                moving = true;
            }
        }

        if (_listed && t >= CrossStart && _frozen == null) Freeze();
        if (_frozen != null)
        {
            var a = Mathf.Clamp01(1f - (t - CrossStart) / CrossFade);
            _frozenView.style.opacity = a;
            _frozenView.style.display = a > 0f ? DisplayStyle.Flex : DisplayStyle.None;
        }

        if (moving || !_drawnOnce || shot != _lastShot)
        {
            if (!_view.Draw(shot, moving || shot != _lastShot))
            {
                Debug.LogWarning("[ipo] 式典の絵を描けない。飛ばす: " + _view.FailReason);
                Finish();
                return;
            }
            _drawnOnce = true;
            _lastShot = shot;
            _picture.MarkDirtyRepaint();
        }
        _curtain.style.opacity = curtain;

        _caption.style.display = _listed && t < FadeIn + TickerHold && t > FadeIn * 0.5f ? DisplayStyle.Flex : DisplayStyle.None;

        if (t >= ClearAt)
        {
            _clear.style.display = DisplayStyle.Flex;
            _clear.style.opacity = Mathf.Clamp01((t - ClearAt) / ClearFade);
            _skip.style.display = DisplayStyle.None;
        }
    }

    IpoShot ShotAt(float t)
    {
        if (!_listed) return IpoShot.Ticker;
        if (t < FadeIn + TickerHold + ToBell / 2f) return IpoShot.Ticker;
        if (t < BellEnd + ToScreenOut + ToScreenBlack / 2f) return IpoShot.Bell;
        if (t < CrossStart) return IpoShot.Screen;
        return IpoShot.Ticker;
    }

    // 黒の幕の濃さ。暗転の間は 1、場面の間は 0
    float CurtainAt(float t)
    {
        if (t < FadeIn) return 1f - t / FadeIn;
        if (!_listed) return 0f;
        var toBell = FadeIn + TickerHold;
        if (t < toBell) return 0f;
        if (t < toBell + ToBell) return Dip(t - toBell, ToBell, 0f);
        for (var i = 1; i < BellOrder.Length; i++)
        {
            var gap = i == BellOrder.Length - 1 ? PresidentGap : Gap;
            var from = _turnStart[i] - gap;
            if (t >= from && t < _turnStart[i]) return Dip(t - from, gap, i == BellOrder.Length - 1 ? 0.7f : 0.1f);
        }
        if (t < BellEnd) return 0f;
        if (t < ScreenIn) return Mathf.Clamp01((t - BellEnd) / ToScreenOut);
        if (t < ScreenIn + FadeIn) return 1f - (t - ScreenIn) / FadeIn;
        return 0f;
    }

    // 長さ length の暗転（暗くなる・hold の間は黒・明るくなる）
    static float Dip(float u, float length, float hold)
    {
        var side = (length - hold) / 2f;
        if (u < side) return u / side;
        if (u < side + hold) return 1f;
        return Mathf.Clamp01(1f - (u - side - hold) / side);
    }

    int TurnAt(float t)
    {
        var who = 0;
        for (var i = 0; i < BellOrder.Length; i++)
            if (t >= _turnStart[i] - (i == BellOrder.Length - 1 ? PresidentGap : Gap) / 2f) who = i;
        return who;
    }

    // 木槌の姿勢（0 が構え・1 が打点）。構えて小さく浮き、打って戻る
    static float HammerPhase(float u)
    {
        if (u < WindUp) return -0.12f * Mathf.SmoothStep(0f, 1f, u / WindUp);
        if (u < StrikeAt)
        {
            var k = (u - WindUp) / (StrikeAt - WindUp);
            return Mathf.Lerp(-0.12f, 1f, k * k);
        }
        if (u < Recoil) return Mathf.Lerp(1f, 0f, Mathf.SmoothStep(0f, 1f, (u - StrikeAt) / (Recoil - StrikeAt)));
        return 0f;
    }


    readonly Dictionary<string, Texture2D> _people = new Dictionary<string, Texture2D>();

    Texture2D PersonTexture(string key)
    {
        if (_people.TryGetValue(key, out var made)) return made;
        made = IpoCeremonyBuilder.Plate(_view.Hall, PlateOf(key));
        _people[key] = made;
        return made;
    }

    // 記念撮影の絵を写して、上に重ねて薄くする（下でチッカーを描く）
    void Freeze()
    {
        _frozen = new RenderTexture(IpoCeremonyView.Width, IpoCeremonyView.Height, 0, RenderTextureFormat.ARGB32) { name = "ipo-frozen" };
        if (!_frozen.Create())
        {
            // 写せなければ重ねずにチッカーへ切り替える（RT は消して null に戻さない＝毎コマ作り直さない）
            _frozen.Release();
            _frozenView.style.display = DisplayStyle.None;
            return;
        }
        var previous = RenderTexture.active;
        Graphics.Blit(_view.Target, _frozen);
        RenderTexture.active = previous;
        _frozenView.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(_frozen));
        _frozenView.style.display = DisplayStyle.Flex;
    }

    // 5. クリアの言葉（草案の 5 の文）と、最終業績録へ進むボタン
    VisualElement BuildClear(string[] lines)
    {
        var paper = Parts.MakePaper();
        Place(paper, 190f, 340f, 580f, 150f);
        paper.style.paddingTop = 20f;
        paper.style.alignItems = Align.Center;
        foreach (var line in lines)
        {
            var label = Text(line, "parts__text--bold");
            label.AddToClassList("parts__text");
            label.style.fontSize = 18f;
            paper.Add(label);
        }
        var go = Parts.MakeButton(_continuing ? L.T("経営を続ける") : L.T("最終業績録へ"), Finish, Parts.Kind.Primary);
        go.name = "ipoCeremonyDone";
        go.style.marginTop = 16f;
        paper.Add(go);
        return paper;
    }

    public static readonly string[] ClearLines =
    {
        L.T("上場しても、経営は続く。"),
    };

    // 「不正」の手を使い、最後まで見つからずに上場したときだけ（docs/governance/misconduct.md §8・判断 20261125-c6709933 の一言の文）。
    // 循環取引のまま上場の審査を通った実例（オルツ・虎の巻 ethics-accounting-cases.md §15）
    public static readonly string[] IronicClearLines =
    {
        L.T("おめでとう。これで君も上場企業の社長だ。"),
        L.T("この輝かしい功績が、末永く語り継がれることを願っている。"),
    };

    // 準備の途中の最後の幕（タスク 20261119-e767ea10 の k20）。N は年度計画の未達の年（EndingView.UnfinishedLines と同じ）
    public static string[] PostponedClearLines(int missedYears) => new[]
    {
        L.F("慣らしの後の3年度で、未達は{0}年あった。", missedYears.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        PostponedFiled,
    };
    // 業績録の紙（EndingView.UnfinishedLines）と同じ文
    public const string PostponedFiled = "上場の申請は来年に見送った。";

    // 上場している他社の銘柄と、前の期からの騰落率（Core の P̂ と株価の履歴・自社は出さない）。比で出すので額の単位に左右されない
    static List<string> StockItems(Carrier.Core.Model.WorldState s)
    {
        var items = new List<string>();
        // 世界が無いのはタイトルからの撮影の口だけ。社名と「―」だけを並べる（値は出さない）
        if (s == null) { for (var c = 1; c < WorldNames.Companies.Length; c++) items.Add(WorldNames.Company(c) + "　―"); return items; }
        for (var c = 1; c < s.CompaniesArr.Length && c < WorldNames.Companies.Length; c++)
        {
            if (!s.CompaniesArr[c].Listed || !s.CompaniesArr[c].Active) continue;
            var ring = Carrier.Core.Model.Dim.RingLen;
            var prev = s.PriceHistPrice[c * ring + (s.PriceHistHead[c] - 2 + 2 * ring) % ring].Raw;
            var now = s.PHat[c].Raw;
            items.Add(prev <= 0 ? WorldNames.Company(c) + "　―" : StockLine(WorldNames.Company(c), (now - prev) * 100.0 / prev));
        }
        if (items.Count == 0) items.Add("―");
        return items;
    }

    // 帯の 1 項目「名前　▲1.2%」。上げは赤・下げは緑（日本の相場の表示の慣例）
    public static string StockLine(string name, double pct) => name + "　" + (pct >= 0
        ? "<color=#ff8f80>▲" + pct.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%</color>"
        : "<color=#7fd3a0>▼" + (-pct).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%</color>");

    // 式典を閉じて onDone（最終業績録）へ。飛ばしたときも同じ。2 回目からは何もしない
    void Finish()
    {
        if (_finished) return;
        _finished = true;
        _typer?.Stop();
        _tick?.Pause();
        _resolution?.RemoveFromHierarchy();
        _resolution = null;
        Busy = false;
        void Done()
        {
            ReleaseOffice();
            _layer.RemoveFromHierarchy();
            _view?.Dispose();
            _text?.Dispose();
            if (_frozen != null)
            {
                _frozen.Release();
                MeetingRoomBuilder.Kill(_frozen);
            }
            _onDone();
        }
        if (_layer.parent == null)
        {
            Done();
            return;
        }
        Tween(FadeIn, t => _curtain.style.opacity = Mathf.Max(_curtain.style.opacity.value, t), Done);
    }

    void Tween(float seconds, Action<float> step, Action done)
    {
        var start = Time.realtimeSinceStartup;
        IVisualElementScheduledItem item = null;
        item = _layer.schedule.Execute(() =>
        {
            var t = Mathf.Clamp01((Time.realtimeSinceStartup - start) / seconds);
            step(t);
            if (t < 1f) return;
            item.Pause();
            done?.Invoke();
        }).Every(16);
    }

    static Label Text(string text, string className)
    {
        var label = new Label(text) { pickingMode = PickingMode.Ignore };
        label.AddToClassList(className);
        return label;
    }

    static void Center(VisualElement element)
    {
        element.style.justifyContent = Justify.Center;
        element.style.alignItems = Align.Center;
    }

    static void Place(VisualElement element, float left, float top, float width, float height)
    {
        element.style.position = Position.Absolute;
        element.style.left = left;
        element.style.top = top;
        if (width > 0f) element.style.width = width;
        if (height > 0f) element.style.height = height;
    }

    static VisualElement Fill(VisualElement element)
    {
        Place(element, 0f, 0f, 960f, 540f);
        return element;
    }
}

#if UNITY_EDITOR
// 撮影の口 ipofilm の書き出し（エディタの撮影 uishot.sh の中だけ）。ShotRunner が画面を描かせている RT を、1/Fps 秒ごとの時刻で JPG に書く。
// 書き出し先は scratch/dec097/ipo-ceremony/film（打つ時刻と刻みは film.txt）
public static class IpoFilm
{
    // 既定は 1 秒 12 コマ（Artifact 用）。ipofilm=30 のように値を付けるとその速さ（予告動画・20261209-803d0a27）
    public static int Fps => int.TryParse(LaunchOptions.Value("ipofilm"), out var fps) && fps > 0 ? fps : 12;
    static bool _written;

    static string Dir => System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "../../../scratch/dec097/ipo-ceremony/film"));

    // frame 番目の時刻を t に入れる。前のコマ（frame−1 の時刻の画面）を書く。終わりを過ぎたら記録を書いて false
    public static bool Step(int frame, float[] turnStart, float strikeAt, float end, out float t)
    {
        t = frame / (float)Fps;
        System.IO.Directory.CreateDirectory(Dir);
        if (frame > 0) Capture(System.IO.Path.Combine(Dir, (frame - 1).ToString("0000") + ".jpg"));
        if (t <= end) return true;
        if (!_written)
        {
            _written = true;
            var lines = new List<string> { "fps " + Fps, "frames " + frame };
            for (var i = 0; i < turnStart.Length; i++) lines.Add("strike " + (turnStart[i] + strikeAt).ToString("F3", System.Globalization.CultureInfo.InvariantCulture));
            System.IO.File.WriteAllLines(System.IO.Path.Combine(Dir, "film.txt"), lines);
            Debug.Log("[ipo] film frames=" + frame);
        }
        t = end;
        return false;
    }

    static void Capture(string path)
    {
        RenderTexture target = null;
        foreach (var document in UnityEngine.Object.FindObjectsByType<UIDocument>(FindObjectsSortMode.None))
            if (!CeremonyText.Owns(document) && document.panelSettings != null && document.panelSettings.targetTexture != null) target = document.panelSettings.targetTexture;
        if (target == null) return;
        var previous = RenderTexture.active;
        var tex = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
        RenderTexture.active = target;
        tex.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
        tex.Apply();
        RenderTexture.active = previous;
        System.IO.File.WriteAllBytes(path, tex.EncodeToJPG(88));
        UnityEngine.Object.DestroyImmediate(tex);
    }
}
#endif

// 上場の鐘の音（実行中に作る・録音の素材を足さない）。鐘の倍音（基音に対して非整数の比）を、高い音ほど早く減衰させて重ねる。
// 根拠: 鐘の倍音の比（hum 0.5・prime 1・tierce 1.2・quint 1.5・nominal 2・上の 2.5・2.67・3）と減衰の傾向は、鐘の音響の一般の資料（Rossing, The Science of Sound の鐘の節）。値は案
public static class IpoBellSound
{
    static AudioClip _clip;

    // 録音の鐘（Resources/Sfx/ipo-bell・公開リポジトリには含めない・docs/ui/audio-credits.md）があればそれを鳴らし、無ければ合成する
    public static AudioClip Clip()
    {
        if (_clip != null) return _clip;
        var recorded = Resources.Load<AudioClip>("Sfx/ipo-bell");
        if (recorded != null) return _clip = recorded;
        const int rate = 22050;
        const float seconds = 3.2f;
        const float fundamental = 330f;
        var ratios = new[] { 0.5f, 1f, 1.2f, 1.5f, 2f, 2.5f, 2.67f, 3f };
        var gains = new[] { 0.35f, 0.6f, 0.4f, 0.25f, 0.45f, 0.18f, 0.14f, 0.1f };
        var decay = new[] { 0.7f, 1.1f, 1.6f, 2.0f, 1.8f, 3.2f, 3.6f, 4.5f };
        var data = new float[(int)(rate * seconds)];
        var peak = 0f;
        for (var i = 0; i < data.Length; i++)
        {
            var t = i / (float)rate;
            var attack = Mathf.Clamp01(t / 0.004f);
            var s = 0f;
            for (var k = 0; k < ratios.Length; k++)
                s += gains[k] * Mathf.Exp(-t * decay[k]) * Mathf.Sin(2f * Mathf.PI * fundamental * ratios[k] * t + k);
            // 打った瞬間の金属の当たり（短い雑音）
            if (t < 0.02f) s += (Mathf.PerlinNoise(i * 0.37f, 0.5f) - 0.5f) * (1f - t / 0.02f) * 0.6f;
            data[i] = s * attack;
            peak = Mathf.Max(peak, Mathf.Abs(data[i]));
        }
        if (peak > 0f) for (var i = 0; i < data.Length; i++) data[i] *= 0.8f / peak;
        _clip = AudioClip.Create("ipo-bell", data.Length, 1, rate, false);
        _clip.SetData(data, 0);
        return _clip;
    }
}
