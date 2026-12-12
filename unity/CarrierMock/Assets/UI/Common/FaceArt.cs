using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.UIElements;

// 顔の絵の口（Unity 側）。切り替えは Enabled の 1 か所。false のときは今の 1 枚絵（USS の背景）のまま。
// 枠・板・円は今の USS（共通部品）が描き、ここで作る絵は枠の無い切り出しだけ。
// 移すのは席のある 77 人（役員 7 を含む）と中途採用の候補の市場の席（PersonRoster.IsFaceKey）。固定の 4 人は今の絵のまま。名簿と部品は Resources/FaceParts/sketch/（tools/face_tuner/export_parts.py が書く）。
// 人ごとに全層を 1 回だけ合成し、その 1 枚から全用途を切り出す（合成は一時的に作って捨てる）。
// Bust は対局中保持し、Sketch と Standing を使った人だけ LRU で管理する。
// 表・合成が例外を出したら、その遊びの間は今の絵に戻す（理由は Debug.LogError）。
public static class FaceArt
{
    // 全帯で 200 種を配りきれた（FaceCompositorCheck・組 155）ので ON
    public static bool Enabled = true;

    // 今の USS が指す絵の用途。None は絵を替えない
    public enum Use { None, Sketch, Face, Desk, Hr, Portrait, Rules, BoardPortrait, Bust, Standing }

    // Standing は Bust に 3D の板と同じ紙の縁を付けた立ち姿（秘書を呼ぶ）。縁の計算が重いので頼まれた人だけ作る（AllUses に入れない）
    // Sketch と Standing を残す人数（最近使った順）
    public const int LruPeople = 8;

    private const string Folder = "FaceParts/sketch/";
    private static readonly Use[] LruUses = { Use.Sketch, Use.Standing };
    private static readonly Use[] AllUses = { Use.Sketch, Use.Face, Use.Desk, Use.Hr, Use.Portrait, Use.Rules, Use.BoardPortrait, Use.Bust };
    private static FaceManifest _manifest;
    private static long _seed;
    private static Dictionary<string, FaceAppearance> _byKey;
    private static readonly Dictionary<string, Person> _people = new Dictionary<string, Person>(StringComparer.Ordinal);
    private static readonly List<Cell> _retired = new List<Cell>();
    private static long _epoch;
    private static long _tick;
    private static bool _hooked;
    private static bool _stopped;
    private static long _stoppedSeed;

    // 3D の部屋の板（488×932）の画素。最近使った LruPlates 人分だけ残す（1 人 約 1.8MB）。種を変えたら捨てる
    // 経営会議の 6 人・取締役会の 1 人・起案者が入る数（WarmPlates で前もって組んだ板が部屋を組むまでに追い出されない）
    public const int LruPlates = 12;
    private static readonly Dictionary<string, byte[]> _plates = new Dictionary<string, byte[]>(StringComparer.Ordinal);
    private static readonly List<string> _plateOrder = new List<string>();

    // 合成を作った人の回数（人ごとに 1 回。検査が数える）
    public static int Composites { get; private set; }

    private sealed class Person
    {
        public readonly Dictionary<Use, Cell> Cells = new Dictionary<Use, Cell>();
        public long Tick;
    }

    private sealed class Cell
    {
        public Texture2D Texture;
        public long Epoch;
        public long RetiredAt = -1;
        public readonly List<WeakReference<VisualElement>> Shown = new List<WeakReference<VisualElement>>();
    }

    // 要素ごとに貼る人と用途（付き直しに使う）
    private sealed class Binding
    {
        public string Key;
        public Use Use;
    }

    private static readonly ConditionalWeakTable<VisualElement, Binding> _bindings = new ConditionalWeakTable<VisualElement, Binding>();

    // 人事の顔（PersonSheet.AddFace）の用途。PersonArt.g.uss は PersonSheet.uss の後に読まれ、同じ人の hi__face を上書きする。
    // 上書きされずに残るのは takase・nishimura・kobayashi・hara（h1）と aihara（板の小さな肖像）だけ
    public static Use FaceUseOf(string key)
    {
        switch (key)
        {
            case "takase":
            case "nishimura":
            case "kobayashi":
            case "hara":
                return Use.Desk;
            case "aihara":
                return Use.BoardPortrait;
            default:
                return Use.Face;
        }
    }

    // 絵を当てる。替えないとき（OFF・席の無い人・用途が None・止まった後）は要素に何もしない。要素を返すので呼び出しは 1 行で書ける
    public static VisualElement Paint(VisualElement element, string key, Use use)
    {
        TryPaint(element, key, use);
        return element;
    }

    // 絵を当て、当たったときだけ true（焼き込みの枠を持たない絵に枠のクラスを足す判断に使う）。
    // 要素は人と用途を覚え、画面に付くたびに絵を当て直す（外れている間に絵が退けられて破棄されても、破棄済みの絵を指したままにしない）
    public static bool TryPaint(VisualElement element, string key, Use use)
    {
        if (key == null)
        {
            // 前に貼った人の絵を外す（付き直しでは Key が空なので何もしない）。外れた後は USS の背景に戻る。
            // 対応を消すと、同じ要素に次に貼ったとき AttachToPanelEvent をもう一度登録して溜まる（wave1 レビュー・4b71cbba k4）
            if (_bindings.TryGetValue(element, out var old)) old.Key = null;
            element.style.backgroundImage = StyleKeyword.Null;
            return false;
        }
        if (!_bindings.TryGetValue(element, out var binding))
        {
            binding = new Binding();
            _bindings.Add(element, binding);
            element.RegisterCallback<AttachToPanelEvent>(_ => Repaint(element));
        }
        binding.Key = key;
        binding.Use = use;
        return Repaint(element);
    }

    // WebGL の GC はフレームの終わりにしか回らない（Unity Manual「Memory in Unity Web」）。1 人の合成は Lanczos の double 配列などで数十 MB の一時配列を作るので、
    // 画面に貼る絵の新しい合成は 1 フレームに ComposesPerFrame 人までにし、残りは次のフレームへ回す（人事情報の部の頁で 6 人を一度に組み、スマホで OOM・ur87）
    // 次の試しは UI の予約で回す（onBeforeRender はカメラの無い画面で呼ばれず、待たせた顔が空のまま残った）
    public const int ComposesPerFrame = 1;
    private const long RetryMs = 30;
    private static int _composeFrame = -1;
    private static int _composedThisFrame;

    private static bool Repaint(VisualElement element)
    {
        if (!_bindings.TryGetValue(element, out var binding) || binding.Key == null) return false;
        if (Application.isPlaying && !Ready(binding.Key, binding.Use))
        {
            if (_composeFrame != Time.frameCount)
            {
                _composeFrame = Time.frameCount;
                _composedThisFrame = 0;
            }
            if (_composedThisFrame >= ComposesPerFrame)
            {
                element.style.backgroundImage = StyleKeyword.None;
                element.schedule.Execute(() => Repaint(element)).ExecuteLater(RetryMs);
                return true;
            }
            _composedThisFrame++;
        }
        var cell = CellOf(binding.Key, binding.Use);
        if (cell == null)
        {
            element.style.backgroundImage = StyleKeyword.Null;
            return false;
        }
        element.style.backgroundImage = new StyleBackground(cell.Texture);
        Remember(cell, element);
        return true;
    }

    // 画面に付いている要素は外さない（付いていない要素の参照だけ捨てる）。付いていない要素は付くときに Repaint し直す
    private static void Remember(Cell cell, VisualElement element)
    {
        cell.Shown.RemoveAll(weak => !weak.TryGetTarget(out var shown) || shown == element || shown.panel == null);
        cell.Shown.Add(new WeakReference<VisualElement>(element));
    }

    // その人のその用途の絵がもう出来ている（合成が要らない）。表を組む前は false（初めの 1 人の合成と一緒に数える）
    private static bool Ready(string key, Use use)
    {
        if (!Enabled || use == Use.None || !PersonRoster.IsFaceKey(key)) return true;
        if (_byKey == null || _seed != PersonRoster.FaceSeed()) return false;
        if (!_byKey.TryGetValue(key, out var appearance)) return true;
        return _people.TryGetValue(appearance.PersonId, out var person) && person.Cells.ContainsKey(use);
    }

    public static Texture2D TextureOf(string key, Use use)
    {
        var cell = CellOf(key, use);
        return cell == null ? null : cell.Texture;
    }

    // 3D の部屋の人の切り絵の板（488×932・meeting-person-<鍵> の代わり）。OFF・席の無い人・止まった後・失敗のときは null（焼き込みの板を使う）。
    // 呼ぶたびに新しい Texture2D を返す（受け取った側が捨てる。LoadRuntimeTag と同じ）。画素は LRU に残す
    // 読める絵で返す: HqRoomBuilder.MakePlate が GetPixels32 で写してから捨てる（読めない絵だと例外で本社の部屋が組めない・ur67）
    public static Texture2D PlateOf(string key)
    {
        var pixels = PlatePixelsOf(key);
        var plate = pixels == null ? null : ToTexture(pixels, FacePlate.Width, FacePlate.Height, true, true);
        // 予告動画の撮影専用: 廊下の秘書の板を PNG に書き出す（動画への重ねは外で行う・20261209-803d0a27 k1）
        var dump = LaunchOptions.Value("faceplate");
        if (plate != null && dump != null && key == "miura") System.IO.File.WriteAllBytes(dump, ImageConversion.EncodeToPNG(plate));
        return plate;
    }

    // 人の板を実行中に作れるか（PlateOf が null を返さない見込み）。絵は作らない
    public static bool HasPlate(string key)
    {
        if (!Enabled || key == null || !PersonRoster.IsFaceKey(key)) return false;
        if (_stopped && _stoppedSeed == PersonRoster.FaceSeed()) return false;
        try { return Table().ContainsKey(key); }
        catch (Exception) { return false; }
    }

    private static byte[] PlatePixelsOf(string key)
    {
        if (!Enabled || key == null || !PersonRoster.IsFaceKey(key)) return null;
        var seed = PersonRoster.FaceSeed();
        if (_stopped && _stoppedSeed == seed) return null;
        try
        {
            if (!Table().TryGetValue(key, out var appearance)) return null;
            return PlatePixels(appearance);
        }
        catch (Exception e)
        {
            _stopped = true;
            _stoppedSeed = seed;
            Debug.LogError("顔の絵を止め、今の絵に戻す（この遊びの間）: " + e.Message);
            return null;
        }
    }

    // 3D の部屋の板を、部屋を組む前に 1 人ずつ組んでおく（部屋を組む 1 フレームで何人も合成しない・ComposesPerFrame と同じ理由）。
    // host の UI の予約で 1 回に 1 人。済んだ人・席の無い人は飛ばす。同時に 2 本は回さない
    private static bool _warming;

    public static void WarmPlates(VisualElement host, IEnumerable<string> keys)
    {
        if (_warming || !Enabled || !Application.isPlaying) return;
        _warming = true;
        var queue = new Queue<string>(keys);
        IVisualElementScheduledItem item = null;
        item = host.schedule.Execute(() =>
        {
            // 1 人で 1 秒余り止まるので、操作が止まっている間だけ組む（WarmUse と同じ。始まりの演出の後、議長の話を押す手が止まった・20261206-c383b84a）
            if (!Idle) return;
            while (queue.Count > 0)
                if (WarmPlate(queue.Dequeue())) return;
            _warming = false;
            item.Pause();
        }).Every(50);
        host.RegisterCallback<DetachFromPanelEvent>(_ => { _warming = false; item.Pause(); });
    }

    // ローディングで組む時間の上限（ms）と人数の上限。1 人は全用途で約 0.6 秒（Editor）で、全 77 人だと待ち画面の 10 秒を超える
    // （20261122-42d0c9e7 k2・loading-screen.md）。すぐ画面に出る人（呼び手が渡す順）から組み、上限で止め、残りは WarmUse が操作の合間に組む（判断 20261123-a3c16106 の問 1）
    public const int LoadingBudgetMs = 5000;
    public const int LoadingMaxPeople = 12;

    public static int LoadingStageCount(IList<string> priority) => Enabled ? Math.Min(LoadingMaxPeople, priority.Count) : 0;

    // WebGL の GC が回れるよう、次の人物を合成する前に LoadingCurtain へ制御を返す。組むのは全用途（机の顔・一覧の顔・胸像）。席の無い人と済んだ人は飛ばす
    public static IEnumerable<string> WarmLoadingStages(IList<string> priority)
    {
        if (!Enabled) yield break;
        var seed = PersonRoster.FaceSeed();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var count = 0;
        foreach (var key in priority)
        {
            if (count >= LoadingMaxPeople || watch.ElapsedMilliseconds >= LoadingBudgetMs || (_stopped && _stoppedSeed == seed)) yield break;
            if (key == null || !PersonRoster.IsFaceKey(key) || Ready(key, Use.Bust)) continue;
            count++;
            yield return L.T("人物の絵を用意しています");
            CellOf(key, Use.Bust);
        }
    }

    // 1 人の立ち姿を読み込みの段で組む（まだ組めていないときだけ）
    public static IEnumerable<string> WarmStandingStage(string key)
    {
        if (!Enabled || key == null || !PersonRoster.IsFaceKey(key) || Ready(key, Use.Standing)) yield break;
        yield return L.T("人物の絵を用意しています");
        CellOf(key, Use.Standing);
    }

    // 画面に貼る絵（人事情報の顔など）を、開く前に 1 人ずつ組んでおく（開いたときに 1 フレーム 1 人ずつ描かれて遅かった）。
    // 部屋の板を組んでいる間（WarmPlates）は待ち、1 回に 1 人（ComposesPerFrame と同じ理由）。席のある人を全員組む
    private static bool _warmingUse;
    // 最後に押す・動かす・回した時刻（MeetingController の根が書く）。1 人の合成は WebGL で目に見えて止まるので、操作が止まって IdleSeconds たってから組む
    private static float _lastInput;
    private const float IdleSeconds = 2f;

    public static void NoteInput() => _lastInput = MotionClock.Now;

    // 操作が止まって IdleSeconds たったか（WarmUse と同じ見張り。社内の 3D の建物が人の板を組む間合い）
    public static bool Idle => MotionClock.Now - _lastInput >= IdleSeconds;

    // 人の板の画素が組んである（PlateOf が合成せずに返る）か
    public static bool PlateReady(string key)
    {
        if (!HasPlate(key)) return false;
        try { return Table().TryGetValue(key, out var appearance) && _plates.ContainsKey(appearance.PersonId); }
        catch (Exception) { return false; }
    }

    // 人の板を 1 人だけ組んでおく（済んでいる・組めない人は何もしない）
    public static void WarmPlateOf(string key) => WarmPlate(key);

    public static void WarmUse(VisualElement host, Use use)
    {
        if (_warmingUse || !Enabled || !Application.isPlaying) return;
        Queue<string> queue;
        // 市場の席（中途採用の候補 30）は年に 3 人しか出ないので、先に組まない（携帯の WebGL のヒープを見えない人に使わない）
        try
        {
            queue = new Queue<string>();
            foreach (var key in Table().Keys) if (!PersonRoster.IsOccasionalKey(key)) queue.Enqueue(key);
        }
        catch (Exception) { return; }
        _warmingUse = true;
        IVisualElementScheduledItem item = null;
        item = host.schedule.Execute(() =>
        {
            if (_warming || MotionClock.Now - _lastInput < IdleSeconds) return;
            while (queue.Count > 0)
            {
                var key = queue.Dequeue();
                if (_stopped && _stoppedSeed == PersonRoster.FaceSeed()) break;
                if (Ready(key, use)) continue;
                // 画面に貼る絵の合成（Repaint）と同じ数えに入れ、同じフレームで 2 人を組まない
                if (_composeFrame != Time.frameCount)
                {
                    _composeFrame = Time.frameCount;
                    _composedThisFrame = 0;
                }
                if (_composedThisFrame >= ComposesPerFrame)
                {
                    queue.Enqueue(key);
                    return;
                }
                _composedThisFrame++;
                CellOf(key, use);
                return;
            }
            _warmingUse = false;
            item.Pause();
        }).Every(300);
        host.RegisterCallback<DetachFromPanelEvent>(_ => { _warmingUse = false; item.Pause(); });
    }

    // 組んだら true（済んでいた・組めない人は false）
    private static bool WarmPlate(string key)
    {
        if (key == null || !PersonRoster.IsFaceKey(key) || (_stopped && _stoppedSeed == PersonRoster.FaceSeed())) return false;
        Dictionary<string, FaceAppearance> table;
        try { table = Table(); } catch (Exception) { return false; }
        if (!table.TryGetValue(key, out var appearance) || _plates.ContainsKey(appearance.PersonId)) return false;
        return PlatePixelsOf(key) != null;
    }

    // 検査用: 席の表を通さずに人の板の画素を取る（488×932・上から並ぶ RGBA）
    public static byte[] PlatePixels(FaceAppearance appearance)
    {
        var id = appearance.PersonId;
        if (_plates.TryGetValue(id, out var cached))
        {
            _plateOrder.Remove(id);
            _plateOrder.Add(id);
            return cached;
        }
        var pixels = FacePlate.Make(Composite(appearance), FacePlate.ChinOf(MouthTops(), appearance.Combo));
        _plates[id] = pixels;
        _plateOrder.Add(id);
        while (_plateOrder.Count > LruPlates)
        {
            _plates.Remove(_plateOrder[0]);
            _plateOrder.RemoveAt(0);
        }
        return pixels;
    }

    // 検査用: 人の絵を席の表を通さずに取る
    public static Texture2D TextureFor(FaceAppearance appearance, Use use) => CellFor(appearance, use).Texture;

    // 検査用: その人が今持っている用途の数
    public static int CachedUses(string personId) => _people.TryGetValue(personId, out var person) ? person.Cells.Count : 0;

    // 種と席から表を作って今の表にする。前の表の絵は組み直しの合図（EndFrame）の後に消す
    public static Dictionary<string, FaceAppearance> SetTable(long seed, IList<FaceSeat> seats, IList<FaceSeat> extras = null, IList<FaceSeat> after = null)
    {
        var table = LaunchOptions.Has("faceorig") ? AssignOriginals(seed, seats, extras, after) : FaceCore.Assign(seed, seats, Manifest(), extras, after);
        foreach (var person in _people.Values)
            foreach (var cell in person.Cells.Values) Retire(cell);
        _people.Clear();
        _plates.Clear();
        _plateOrder.Clear();
        _byKey = table;
        _seed = seed;
        return table;
    }

    // 予告動画の撮影専用: 2 回目に描き足した元の絵（21〜28 番の部品を混ぜない組）だけで配る（20261209-803d0a27 k3）。
    // 候補の無い席（60 代など）はその席だけ全組から配り、元の絵に戻った席の数を Debug.Log に出す。使い回し可の段（extras）で配るので容量不足で止まらない
    private static Dictionary<string, FaceAppearance> AssignOriginals(long seed, IList<FaceSeat> seats, IList<FaceSeat> extras, IList<FaceSeat> after)
    {
        var full = Manifest();
        var originals = new List<FaceCombo>();
        foreach (var c in full.combos)
            if (c.hair == c.face && c.face == c.body && c.hair.Length >= 2 && int.TryParse(c.hair.Substring(0, 2), out var n) && n >= 21 && n <= 28) originals.Add(c);
        var narrowed = new FaceManifest { schema = full.schema, parts = full.parts, sources = full.sources, combos = originals.ToArray(), glassRates = full.glassRates };
        var all = new List<FaceSeat>(seats);
        if (extras != null) all.AddRange(extras);
        if (after != null) all.AddRange(after);
        var table = FaceCore.Assign(seed, new List<FaceSeat>(), narrowed, all);
        var missing = new List<FaceSeat>();
        foreach (var seat in all) if (!table.ContainsKey(seat.Key)) missing.Add(seat);
        // 年代と服の決まりで候補が 0 の席（60 代・来客の専用の服など）も、muse の 80 人から性別だけ合わせて選ぶ（動画の人物は全員その 80 人から・人の頼み 12/11）
        var relaxed = new List<FaceSeat>();
        foreach (var seat in missing) relaxed.Add(new FaceSeat(seat.Key, seat.PersonId, seat.Female, 0, 99));
        foreach (var pair in FaceCore.Assign(seed, new List<FaceSeat>(), narrowed, relaxed)) table[pair.Key] = pair.Value;
        var still = new List<FaceSeat>();
        foreach (var seat in missing) if (!table.ContainsKey(seat.Key)) still.Add(seat);
        var fallback = FaceCore.Assign(seed, new List<FaceSeat>(), full, still);
        foreach (var pair in fallback) table[pair.Key] = pair.Value;
        Debug.Log("faceorig: 元の絵 " + (all.Count - still.Count) + " 席（年代と服を外して選んだ席 " + (missing.Count - still.Count) + "）・絞る前の組に戻った席 " + still.Count + "（うち席が無いまま " + (still.Count - fallback.Count) + "）/ 組 " + originals.Count);
        return table;
    }

    // 種が変わったときだけ割り当て直す（最初に絵を求められたときに作る）
    private static Dictionary<string, FaceAppearance> Table()
    {
        var seed = PersonRoster.FaceSeed();
        if (_byKey != null && _seed == seed) return _byKey;
        return SetTable(seed, PersonRoster.FaceSeats(), PersonRoster.MarketFaceSeats(), PersonRoster.OutsideFaceSeats());
    }

    private static Cell CellOf(string key, Use use)
    {
        if (!Enabled || use == Use.None || !PersonRoster.IsFaceKey(key)) return null;
        var seed = PersonRoster.FaceSeed();
        if (_stopped && _stoppedSeed == seed) return null;
        try
        {
            if (!Table().TryGetValue(key, out var appearance)) return null;
            return CellFor(appearance, use);
        }
        catch (Exception e)
        {
            _stopped = true;
            _stoppedSeed = seed;
            Debug.LogError("顔の絵を止め、今の絵に戻す（この遊びの間）: " + e.Message);
            return null;
        }
    }

    private static Cell CellFor(FaceAppearance appearance, Use use)
    {
        Hook();
        if (!_people.TryGetValue(appearance.PersonId, out var person))
        {
            person = new Person();
            _people[appearance.PersonId] = person;
        }
        if (!person.Cells.TryGetValue(use, out var cell))
        {
            Compose(appearance, person, use);
            cell = person.Cells[use];
        }
        cell.Epoch = _epoch;
        if (use == Use.Sketch || use == Use.Standing) person.Tick = ++_tick;
        Evict(appearance.PersonId);
        return cell;
    }

    // 人の全層を 1 回だけ合成し、足りない用途をすべて切り出す（用途ごとに合成し直さない）
    private static void Compose(FaceAppearance appearance, Person person, Use wanted)
    {
        var full = Composite(appearance);
        Composites++;
        foreach (var use in wanted == Use.Standing ? new List<Use>(AllUses) { Use.Standing } : new List<Use>(AllUses))
        {
            if (person.Cells.ContainsKey(use) || (wanted == Use.Bust && use == Use.Sketch)) continue;
            var (width, height) = SizeOf(use);
            person.Cells[use] = new Cell { Texture = ToTexture(Cut(full, use), width, height, false), Epoch = _epoch };
        }
    }

    // 今のフレームに使った人と、画面に付いている人は外さない
    private static void Evict(string keep)
    {
        while (LruCount() > LruPeople)
        {
            string victim = null;
            foreach (var pair in _people)
            {
                if (pair.Key == keep || !pair.Value.Cells.ContainsKey(Use.Sketch) || !Evictable(pair.Value)) continue;
                if (victim == null || pair.Value.Tick < _people[victim].Tick) victim = pair.Key;
            }
            if (victim == null) return;
            var person = _people[victim];
            foreach (var use in LruUses)
            {
                if (!person.Cells.TryGetValue(use, out var cell)) continue;
                person.Cells.Remove(use);
                Retire(cell);
            }
        }
    }

    private static int LruCount()
    {
        var count = 0;
        foreach (var person in _people.Values)
            if (person.Cells.ContainsKey(Use.Sketch)) count++;
        return count;
    }

    private static bool Evictable(Person person)
    {
        foreach (var use in LruUses)
            if (person.Cells.TryGetValue(use, out var cell) && (cell.Epoch == _epoch || Attached(cell))) return false;
        return true;
    }

    private static void Retire(Cell cell)
    {
        cell.RetiredAt = _epoch;
        _retired.Add(cell);
        Hook();
    }

    // 組み直しの合図を描画ごとに受ける。最初の絵を作るときに付ける（退けるまで付けないと、遊びの初めは epoch が進まず LRU が何も追い出せない）
    private static void Hook()
    {
        if (_hooked) return;
        _hooked = true;
        Application.onBeforeRender += EndFrame;
    }

    // 組み直しの合図（描画の前に呼ばれる。検査は直接呼ぶ）。退けた絵は 2 回目の合図の後に消す。画面に付いている絵は消さない
    public static void EndFrame()
    {
        _epoch++;
        for (var i = _retired.Count - 1; i >= 0; i--)
        {
            var cell = _retired[i];
            if (cell.RetiredAt >= _epoch - 1 || Attached(cell)) continue;
            Discard(cell.Texture);
            _retired.RemoveAt(i);
        }
    }

    private static bool Attached(Cell cell)
    {
        foreach (var weak in cell.Shown)
            if (weak.TryGetTarget(out var element) && element.panel != null) return true;
        return false;
    }

    public static FaceManifest Manifest()
    {
        if (_manifest != null) return _manifest;
        var asset = Resources.Load<TextAsset>(Folder + "manifest.json");
        if (asset == null) throw new InvalidOperationException("顔の名簿が Resources に無い: " + Folder + "manifest.json");
        var manifest = JsonUtility.FromJson<FaceManifest>(System.Text.Encoding.UTF8.GetString(asset.bytes));
        FaceCore.Validate(manifest, name => Resources.Load<TextAsset>(Folder + name + ".png") != null);
        _manifest = manifest;
        return manifest;
    }

    [Serializable] private sealed class MouthSource { public string id; public int mouthTop; }
    [Serializable] private sealed class MouthList { public MouthSource[] sources; }
    private static Dictionary<string, int> _mouthTops;

    // 名簿の sources[].mouthTop（板の CHIN の元。FaceCore の FaceSource には無いのでここで読む）
    public static Dictionary<string, int> MouthTops()
    {
        if (_mouthTops != null) return _mouthTops;
        var asset = Resources.Load<TextAsset>(Folder + "manifest.json");
        if (asset == null) throw new InvalidOperationException("顔の名簿が Resources に無い: " + Folder + "manifest.json");
        var list = JsonUtility.FromJson<MouthList>(System.Text.Encoding.UTF8.GetString(asset.bytes));
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var s in list.sources) map[s.id] = s.mouthTop;
        _mouthTops = map;
        return map;
    }

    // 合成の絵（488×672・仕上げ後・一時的）。重なり順と部品ごとの変換は組の値（FaceCore.Compose）
    public static byte[] Composite(FaceAppearance appearance) => FaceCore.Compose(Manifest(), appearance.Combo, Layer);

    // 用途の大きさの絵（上から並ぶ RGBA・非乗算）。紙の絵（Sketch）は全体を縮め、ほかは頭の位置で切る
    public static byte[] Pixels(FaceAppearance appearance, Use use) => Cut(Composite(appearance), use);

    private static byte[] Cut(byte[] full, Use use)
    {
        if (use == Use.Standing) return FaceCore.CropAt(FacePlate.Edged(full), FaceCore.HeadTopRow(full), FaceCore.UseBust);
        return use == Use.Sketch
            ? FaceCore.Fit(full, FaceCore.SketchOutW, FaceCore.SketchOutH)
            : FaceCore.Crop(full, UseOf(use));
    }

    // PNG のバイト列を、上から並ぶ RGBA にする（GetPixels32 は下の行から並ぶので反転する）
    public static byte[] Decode(byte[] png, out int width, out int height)
    {
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        try
        {
            if (!texture.LoadImage(png)) throw new InvalidOperationException("PNG を読めない");
            width = texture.width;
            height = texture.height;
            var colors = texture.GetPixels32();
            var rgba = new byte[colors.Length * 4];
            for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                {
                    var c = colors[(height - 1 - y) * width + x];
                    var o = (y * width + x) * 4;
                    rgba[o] = c.r;
                    rgba[o + 1] = c.g;
                    rgba[o + 2] = c.b;
                    rgba[o + 3] = c.a;
                }
            return rgba;
        }
        finally
        {
            Discard(texture);
        }
    }

    // 切り出した部品（名簿の w×h）。位置は名簿の x・y
    public static (byte[] Rgba, int W, int H) Layer(string name)
    {
        var asset = Resources.Load<TextAsset>(Folder + name + ".png");
        if (asset == null) throw new InvalidOperationException("顔の部品が Resources に無い: " + Folder + name + ".png");
        var rgba = Decode(asset.bytes, out var width, out var height);
        return (rgba, width, height);
    }

    // 上から並ぶ RGBA を Texture2D にする（Decode の逆）。readable が false なら CPU 側の複製を捨てる
    public static Texture2D ToTexture(byte[] rgba, int width, int height, bool readable, bool mipmaps = false)
    {
        // 行ごとに上下を入れ替えて写す（1 画素ずつ Color32 に詰め替えると 320×320 で約 80ms かかった・20261122-42d0c9e7 k2）
        var stride = width * 4;
        var flipped = new byte[stride * height];
        for (var row = 0; row < height; row++) Buffer.BlockCopy(rgba, (height - 1 - row) * stride, flipped, row * stride, stride);
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, mipmaps) { wrapMode = TextureWrapMode.Clamp };
        texture.SetPixelData(flipped, 0);   // mip 0 だけを入れ、ほかの段は Apply が作る
        texture.Apply(mipmaps, !readable);
        return texture;
    }

    private static (int, int) SizeOf(Use use)
    {
        if (use == Use.Sketch) return (FaceCore.SketchOutW, FaceCore.SketchOutH);
        var size = UseOf(use);
        return (size.OutW, size.OutH);
    }

    private static FaceUse UseOf(Use use)
    {
        switch (use)
        {
            case Use.Face: return FaceCore.UseFace;
            case Use.Desk: return FaceCore.UseDesk;
            case Use.Hr: return FaceCore.UseHr;
            case Use.Portrait: return FaceCore.UsePortrait;
            case Use.Rules: return FaceCore.UseRules;
            case Use.BoardPortrait: return FaceCore.UseBoardPortrait;
            case Use.Bust:
            case Use.Standing: return FaceCore.UseBust;
            default: throw new InvalidOperationException("切り出しの用途が無い: " + use);
        }
    }

    private static void Discard(UnityEngine.Object o)
    {
        if (Application.isPlaying) UnityEngine.Object.Destroy(o);
        else UnityEngine.Object.DestroyImmediate(o);
    }
}
