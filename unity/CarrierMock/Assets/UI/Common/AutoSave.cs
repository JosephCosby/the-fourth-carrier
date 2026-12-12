using System;
using System.IO;
using System.Text;
using Carrier.Persistence;
using UnityEngine;

// 続きから（20261203-9cb4361b）。各期の始め（GameRun の Phase が Open になった直後）に 1 回、端末に保存する。
// タイトルへ戻る（WebGL はページの読み直し）・ブラウザを閉じた人が、その期の始めから遊び直せる。期中の決裁は保存しない。
// 置き場は PlayerPrefs の文字列（WebGL は IndexedDB・全部で 1MB まで）。圧縮しないと期 3 で 22.8 万字・1 期に約 7.7 千字ずつ増え（z74 の実測）、
// 期 40 で 50 万字を超えるので、下の小さな LZ で縮める（期 3 で 3.7 万字・1 期に約 4.3 千字）（GZipStream は WebGL に zlib が無く、例外なしの本番の版では作った所で止まった・20261204-11e5a30e）。
// 本番の WebGL は例外を拾えない（try/catch が効かず、投げた所で止まる）ので、読む前に版と中身のハッシュを例外を出さずに確かめ、
// 合わない保存（形が変わった版・壊れた保存）は捨てて続きからを出さない（行き止まりにしない）
public static class AutoSave
{
    // GameRunCheck (z74) が保存を取り置いて戻すのに読む
    public const string Key = "autosave";
    private const string Magic = "CSAV";
    // GameRun.WriteRun と下の Write の並びを変えたら 1 つ上げる
    private const int Format = 3;
    // WebGL の PlayerPrefs は全部で 1MB を超えると例外を投げる（本番の版では止まる）。字を 2 バイトと見ても収まる長さを超える保存は書かない
#if NORMAL
    // 通常版は長く遊ぶので、PlayerPrefs（WebGL で約 1MB・1 期に約 4.3 千字ずつ増え期 100 前後で書けなくなる）でなく、
    // persistentDataPath のファイル（WebGL は IndexedDB・ひな形の autoSyncPersistentDataPath）に置く（docs/showcase/normal-edition.md の N1 ③）。上限は 1 保存 20MB（game-design.md §14.2・NFR-008）
    private const int MaxChars = 20_000_000;
    private static string FilePath => Path.Combine(Application.persistentDataPath, Key + ".sav");
    private static bool HasStored() => File.Exists(FilePath);
    private static string ReadStored() => File.ReadAllText(FilePath, Encoding.ASCII);
    private static void WriteStored(string text) => File.WriteAllText(FilePath, text, Encoding.ASCII);
    private static void DeleteStored() { if (File.Exists(FilePath)) File.Delete(FilePath); }
#else
    private const int MaxChars = 450_000;
    private static bool HasStored() => PlayerPrefs.HasKey(Key);
    private static string ReadStored() => PlayerPrefs.GetString(Key);
    private static void WriteStored(string text) { PlayerPrefs.SetString(Key, text); PlayerPrefs.Save(); }
    private static void DeleteStored() { PlayerPrefs.DeleteKey(Key); PlayerPrefs.Save(); }
#endif

    private static string _schema;

    // 書くのは unityroom の版だけ。Editor と検査（GameRunCheck の約 90 件）で開発機の保存を上書きしない。z74 は自分で立てて戻す
#if UNITYROOM
    public static bool Enabled = true;
#else
    public static bool Enabled;
#endif

    // Core の保存の版（SaveFile.SchemaVersion・並びが変わると上がる）と欄（ID と名前）の並びのハッシュ。変わった版の保存は読まない
    private static string Schema
    {
        get
        {
            if (_schema != null) return _schema;
            var text = new StringBuilder().Append('v').Append(SaveFile.SchemaVersion).Append('|');
            foreach (var (id, name) in Serializer.HandledFields) text.Append(id).Append(':').Append(name).Append(';');
            _schema = Hash(Encoding.UTF8.GetBytes(text.ToString()), 0, -1);
            return _schema;
        }
    }

    public static bool Exists
    {
        get
        {
            if (!HasStored()) return false;
            if (TryPayload(ReadStored(), out _)) return true;
            Debug.LogWarning("[autosave] 版が違うか壊れた保存を捨てる");
            Clear();
            return false;
        }
    }

    public static void Write()
    {
        if (!Enabled || GameRun.Phase != GameRun.PhaseKind.Open || GameRun.World == null) return;
        try
        {
            using var raw = new MemoryStream();
            using (var w = new BinaryWriter(raw, Encoding.UTF8, true))
            {
                var world = Serializer.ToCanonicalBytes(GameRun.World);
                w.Write(world.Length);
                w.Write(world);
                GameRun.WriteRun(w);
                w.Write(AppHeader.CompanyName ?? AppHeader.DefaultCompanyName);
                w.Write((int)Emblem.Frame);
                w.Write((int)Emblem.Mark);
                w.Write((int)Emblem.Color);
                w.Write(Emblem.IncludeCompanyName);
                WriteInts(w, ChairSceneScript.SavePlayed());
                WriteInts(w, RestSceneScript.SavePlayed());
                var history = RulesSession.History;
                w.Write(history.Count);
                foreach (var row in history) w.Write(row);
                WriteInts(w, RulesSession.SaveStage());
                w.Write(ChairWarning.FirstPeriodSeen);
            }
            var plain = raw.ToArray();
            var bytes = Pack(plain);
            var text = Magic + "|" + Format + "|" + Schema + "|" + Hash(bytes, 0, bytes.Length) + "|" + plain.Length + "|" + Convert.ToBase64String(bytes);
            if (text.Length > MaxChars)
            {
                Debug.LogWarning("[autosave] 保存が大きすぎて書かない: " + text.Length + " 字");
                return;
            }
            WriteStored(text);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[autosave] 保存できなかった: " + e.Message);
        }
    }

    // 保存を読んで今の期の始めに戻す。読めなければ保存を捨てて false（呼ぶ側は新しく始める）
    public static bool TryLoad()
    {
        try
        {
            if (!HasStored()) return false;
            if (!TryPayload(ReadStored(), out var payload))
            {
                Debug.LogWarning("[autosave] 版が違うか壊れた保存を捨てる");
                Discard();
                return false;
            }
            using var r = new BinaryReader(new MemoryStream(payload), Encoding.UTF8);
            var world = Serializer.FromCanonicalBytes(r.ReadBytes(r.ReadInt32()));
            GameRun.ReadRun(r, world);
            AppHeader.CompanyName = r.ReadString();
            Emblem.Set(new EmblemParts((EmblemFrame)r.ReadInt32(), (EmblemMark)r.ReadInt32(), (EmblemColor)r.ReadInt32(), r.ReadBoolean()));
            ChairSceneScript.LoadPlayed(ReadInts(r));
            RestSceneScript.LoadPlayed(ReadInts(r));
            var rows = new string[r.ReadInt32()];
            for (var i = 0; i < rows.Length; i++) rows[i] = r.ReadString();
            RulesSession.RestoreHistory(rows);
            RulesSession.LoadStage(ReadInts(r));
            // 読み込みの ResetAll が消した「最初の予告を見た」を戻す（戻さないと見た後の期で出し直す）
            if (r.ReadBoolean()) ChairWarning.MarkFirstPeriodSeen();
            return true;
        }
        catch (Exception e)
        {
            // Editor だけの道（本番の WebGL は投げた所で止まる。ハッシュが合えば書いた並びのとおりに読めるので、ここへは来ない）
            Debug.LogWarning("[autosave] 読めない保存を捨てる: " + e.Message);
            Discard();
            return false;
        }
    }

    // 後ろの読みで落ちたとき、先に読めた社名と紋章を次の対局に残さない
    private static void Discard()
    {
        Clear();
        GameRun.ResetAll();
        AppHeader.CompanyName = AppHeader.DefaultCompanyName;
        Emblem.Reset();
    }

    // 対局が終わったとき（解職・最後の期）。終わった対局は続きからに出さない
    public static void Clear()
    {
        try
        {
            DeleteStored();
        }
        catch (Exception e)
        {
            Debug.LogWarning("[autosave] 消せなかった: " + e.Message);
        }
    }

    // 「印|版|欄のハッシュ|縮めた中身のハッシュ|元の長さ|縮めた中身の base64」を例外を出さずに確かめ、合えば元の中身を返す
    private static bool TryPayload(string text, out byte[] payload)
    {
        payload = null;
        var parts = text?.Split('|');
        if (parts == null || parts.Length != 6) return false;
        if (parts[0] != Magic || parts[1] != Format.ToString() || parts[2] != Schema) return false;
        if (!int.TryParse(parts[4], out var plainLength) || plainLength < 0 || plainLength > MaxChars * 4) return false;
        var buffer = new byte[parts[5].Length / 4 * 3 + 3];
        if (!Convert.TryFromBase64String(parts[5], buffer, out var length)) return false;
        if (Hash(buffer, 0, length) != parts[3]) return false;
        return TryUnpack(buffer, length, plainLength, out payload);
    }

    // 小さな LZ77（並び: 文字の数・文字・遡る距離・重なりの長さ を繰り返し、距離 0 で終わる。数は 7 ビットずつの可変長）。
    // 世界のバイト列は同じ並びが多く、gzip で約 8 分の 1 になる（scratch/autosave/measure）
    private static byte[] Pack(byte[] src)
    {
        var o = new MemoryStream(src.Length / 3 + 16);
        var table = new int[1 << 15];
        for (var k = 0; k < table.Length; k++) table[k] = -1;
        int i = 0, anchor = 0, n = src.Length;
        while (i + 4 <= n)
        {
            var key = (uint)(src[i] | src[i + 1] << 8 | src[i + 2] << 16 | src[i + 3] << 24);
            var slot = (int)((key * 2654435761u) >> 17);
            var at = table[slot];
            table[slot] = i;
            if (at < 0 || i - at > 65535 || src[at] != src[i] || src[at + 1] != src[i + 1] || src[at + 2] != src[i + 2] || src[at + 3] != src[i + 3]) { i++; continue; }
            var m = 4;
            while (i + m < n && src[at + m] == src[i + m]) m++;
            PutCount(o, i - anchor);
            o.Write(src, anchor, i - anchor);
            PutCount(o, i - at);
            PutCount(o, m);
            i += m;
            anchor = i;
        }
        PutCount(o, n - anchor);
        o.Write(src, anchor, n - anchor);
        PutCount(o, 0);
        return o.ToArray();
    }

    private static bool TryUnpack(byte[] src, int length, int plainLength, out byte[] plain)
    {
        plain = new byte[plainLength];
        int p = 0, q = 0;
        while (true)
        {
            if (!TryCount(src, length, ref p, out var literals) || literals > length - p || literals > plainLength - q) return false;
            Array.Copy(src, p, plain, q, literals);
            p += literals;
            q += literals;
            if (!TryCount(src, length, ref p, out var distance)) return false;
            if (distance == 0) return p == length && q == plainLength;
            if (!TryCount(src, length, ref p, out var count) || distance > q || count > plainLength - q) return false;
            for (var k = 0; k < count; k++, q++) plain[q] = plain[q - distance];
        }
    }

    private static void PutCount(MemoryStream o, int value)
    {
        var v = (uint)value;
        while (v >= 0x80) { o.WriteByte((byte)(v | 0x80)); v >>= 7; }
        o.WriteByte((byte)v);
    }

    private static bool TryCount(byte[] src, int length, ref int p, out int value)
    {
        value = 0;
        for (var shift = 0; shift < 32; shift += 7)
        {
            if (p >= length) return false;
            var b = src[p++];
            value |= (b & 0x7F) << shift;
            if (b < 0x80) return value >= 0;
        }
        return false;
    }

    // FNV-1a 64 ビット（壊れた・途中で切れた保存を見分けるだけ。改ざんは防がない）
    private static string Hash(byte[] bytes, int start, int length)
    {
        if (length < 0) length = bytes.Length - start;
        var h = 14695981039346656037UL;
        for (var i = start; i < start + length; i++) { h ^= bytes[i]; h *= 1099511628211UL; }
        return h.ToString("x16");
    }

    private static void WriteInts(BinaryWriter w, int[] values)
    {
        w.Write(values.Length);
        foreach (var v in values) w.Write(v);
    }

    private static int[] ReadInts(BinaryReader r)
    {
        var values = new int[r.ReadInt32()];
        for (var i = 0; i < values.Length; i++) values[i] = r.ReadInt32();
        return values;
    }
}
