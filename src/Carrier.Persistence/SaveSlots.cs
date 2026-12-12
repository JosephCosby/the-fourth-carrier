using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Carrier.Core.Model;

namespace Carrier.Persistence
{
    /// <summary>セーブスロットの種別（`G-6`。`docs/core/architecture.md` §6.3・`docs/core/data/serialization.md` §6.3）。</summary>
    public enum SaveSlotKind
    {
        /// <summary>オートセーブ（10 世代リング）。</summary>
        Autosave = 0,
        /// <summary>手動スロット（無制限・独立管理・FR-938）。</summary>
        Manual = 1,
    }

    public sealed record SaveSlotInfo(
        SaveSlotKind Kind,
        int Id,
        string Path,
        bool Readable,
        string Error,
        int Tick,
        long MasterSeed,
        Stage Stage,
        bool IntegrityCompromised);

    public static class SaveSlots
    {
        public const int AutosaveGenerations = 10;

        private const string AutosaveSubDir = "autosave";
        private const string ManualSubDir = "manual";

        private static readonly Regex AutosaveName = new(@"^autosave-(\d{10})\.sav$", RegexOptions.Compiled);
        private static readonly Regex ManualName = new(@"^manual-(\d{4})\.sav$", RegexOptions.Compiled);

        public static string AutosaveDir(string root) => Path.Combine(root, AutosaveSubDir);
        public static string ManualDir(string root) => Path.Combine(root, ManualSubDir);

        // ── パス割当 ────────────────────────────────────────────────────
        public static (int Seq, string Path) AllocateNextAutosavePath(string root)
        {
            string dir = AutosaveDir(root);
            Directory.CreateDirectory(dir);
            int next = NextId(dir, AutosaveName);
            return (next, Path.Combine(dir, "autosave-" + next.ToString("D10") + ".sav"));
        }

        public static (int Id, string Path) AllocateNewManualPath(string root)
        {
            string dir = ManualDir(root);
            Directory.CreateDirectory(dir);
            int next = NextId(dir, ManualName);
            return (next, Path.Combine(dir, "manual-" + next.ToString("D4") + ".sav"));
        }

        private static int NextId(string dir, Regex pattern)
        {
            int max = -1;
            foreach (string f in Directory.EnumerateFiles(dir))
            {
                Match m = pattern.Match(Path.GetFileName(f));
                if (m.Success)
                {
                    int id = int.Parse(m.Groups[1].Value);
                    if (id > max) max = id;
                }
            }
            return max + 1;
        }

        // ── 剪定（オートセーブのみ。手動スロットは剪定しない＝ FR-938）───────────
        /// <summary>
        /// **最古から削除し `keep` 件に収める。**
        /// `WriteAtomic` は新規パスにしか書かない設計（seq は使い捨て）なので、
        /// 剪定対象に `.bak` が付くことは通常無いが、**万一残っていれば道連れに消す**
        /// （存在しなくても例外にしない）。
        /// </summary>
        public static void PruneAutosaves(string root, int keep = AutosaveGenerations)
        {
            string dir = AutosaveDir(root);
            if (!Directory.Exists(dir)) return;
            var files = new List<(int Seq, string Path)>();
            foreach (string f in Directory.EnumerateFiles(dir))
            {
                Match m = AutosaveName.Match(Path.GetFileName(f));
                if (m.Success) files.Add((int.Parse(m.Groups[1].Value), f));
            }
            files.Sort((a, b) => a.Seq.CompareTo(b.Seq));   // 昇順＝最古が先頭
            int excess = files.Count - keep;
            for (int i = 0; i < excess; i++)
            {
                TryDelete(files[i].Path);
                TryDelete(files[i].Path + ".bak");
                TryDelete(files[i].Path + ".tmp");
            }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (IOException) { /* 次回の剪定でも再試行される。握り潰しではなく先送り */ }
            catch (UnauthorizedAccessException) { }
        }

        // ── 削除（手動スロット・SC-05 の「削除」操作）─────────────────────────
        public static bool Delete(string root, SaveSlotKind kind, int id)
        {
            string? path = ResolvePath(root, kind, id);
            if (path is null) return false;
            TryDelete(path);
            TryDelete(path + ".bak");
            TryDelete(path + ".tmp");
            return true;
        }

        public static string? ResolvePath(string root, SaveSlotKind kind, int id)
        {
            string dir = kind == SaveSlotKind.Autosave ? AutosaveDir(root) : ManualDir(root);
            string name = kind == SaveSlotKind.Autosave
                ? "autosave-" + id.ToString("D10") + ".sav"
                : "manual-" + id.ToString("D4") + ".sav";
            string path = Path.Combine(dir, name);
            return File.Exists(path) ? path : null;
        }

        // ── 列挙（SC-05・SC-00「続きから」）──────────────────────────────────
        /// <summary>**新しい順**（`seq` 降順）。</summary>
        public static IReadOnlyList<SaveSlotInfo> ListAutosaves(string root)
            => List(AutosaveDir(root), AutosaveName, SaveSlotKind.Autosave, descending: true);

        /// <summary>**新しい順**（`id` 降順＝作成が新しいスロットが先頭）。</summary>
        public static IReadOnlyList<SaveSlotInfo> ListManualSlots(string root)
            => List(ManualDir(root), ManualName, SaveSlotKind.Manual, descending: true);

        private static IReadOnlyList<SaveSlotInfo> List(string dir, Regex pattern, SaveSlotKind kind, bool descending)
        {
            var result = new List<SaveSlotInfo>();
            if (!Directory.Exists(dir)) return result;
            var ids = new List<int>();
            var paths = new Dictionary<int, string>();
            foreach (string f in Directory.EnumerateFiles(dir))
            {
                Match m = pattern.Match(Path.GetFileName(f));
                if (!m.Success) continue;
                int id = int.Parse(m.Groups[1].Value);
                ids.Add(id);
                paths[id] = f;
            }
            ids.Sort();
            if (descending) ids.Reverse();
            foreach (int id in ids) result.Add(Describe(kind, id, paths[id]));
            return result;
        }

        private static SaveSlotInfo Describe(SaveSlotKind kind, int id, string path)
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                SaveFile.DecodeResult d = SaveFile.Decode(bytes);
                if (d.State is null)
                {
                    return new SaveSlotInfo(kind, id, path, Readable: false,
                        Error: d.Error ?? "デコード失敗", Tick: -1, MasterSeed: 0,
                        Stage: default, IntegrityCompromised: d.IntegrityCompromisedHeader);
                }
                return new SaveSlotInfo(kind, id, path, Readable: true, Error: "",
                    Tick: d.State.Tick.Value, MasterSeed: d.State.MasterSeed,
                    Stage: d.State.Stage, IntegrityCompromised: d.State.IntegrityCompromised);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return new SaveSlotInfo(kind, id, path, Readable: false, Error: e.Message,
                    Tick: -1, MasterSeed: 0, Stage: default, IntegrityCompromised: false);
            }
        }
    }
}
