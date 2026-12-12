using System;
using System.Collections.Generic;

namespace Carrier.Core.Model
{
    /// <summary>全エンティティの同一性。Int32・単調増加・再利用禁止。data/types-ids §2.2。</summary>
    public readonly struct EntityId : IComparable<EntityId>, IEquatable<EntityId>
    {
        public int Value { get; }
        public EntityId(int value) { Value = value; }
        public void Deconstruct(out int value) { value = Value; }
        public bool Equals(EntityId other) => EqualityComparer<int>.Default.Equals(Value, other.Value);
        public override bool Equals(object? obj) => obj is EntityId other && Equals(other);
        public override int GetHashCode() => EqualityComparer<int>.Default.GetHashCode(Value);
        public static bool operator ==(EntityId a, EntityId b) => a.Equals(b);
        public static bool operator !=(EntityId a, EntityId b) => !a.Equals(b);
        /// <summary>0 = 無効・未割当（予約値）。</summary>
        public static readonly EntityId None = new EntityId(0);
        public bool IsValid => Value != 0;
        public int CompareTo(EntityId other) => Value.CompareTo(other.Value);
    }

    /// <summary>絶対ティック（t = 0 起点）。1 ティック ＝ 1 四半期。</summary>
    public readonly struct TickIndex : IComparable<TickIndex>, IEquatable<TickIndex>
    {
        public int Value { get; }
        public TickIndex(int value) { Value = value; }
        public void Deconstruct(out int value) { value = Value; }
        public bool Equals(TickIndex other) => EqualityComparer<int>.Default.Equals(Value, other.Value);
        public override bool Equals(object? obj) => obj is TickIndex other && Equals(other);
        public override int GetHashCode() => EqualityComparer<int>.Default.GetHashCode(Value);
        public static bool operator ==(TickIndex a, TickIndex b) => a.Equals(b);
        public static bool operator !=(TickIndex a, TickIndex b) => !a.Equals(b);
        public int CompareTo(TickIndex other) => Value.CompareTo(other.Value);
        public static TickIndex operator +(TickIndex t, int k) => new TickIndex(t.Value + k);
    }

    /// <summary>
    /// オークション／政治カレンダーの内部位相 0..19。[NotForDisplay]。
    /// int への暗黙変換を持たない（contracts/rounding-determinism §1.8 の型追跡②）。
    /// </summary>
    [NotForDisplay]
    public readonly struct Phase : IEquatable<Phase>
    {
        private readonly int _v;
        public Phase(int v)
        {
            if (v < 0 || v > 19) throw new ArgumentOutOfRangeException(nameof(v), v, "Phase は 0..19");
            _v = v;
        }
        /// <summary>明示変換はコア内部の算術に限る。</summary>
        public int ToIntExplicit() => _v;
        public override string ToString() => "Phase(<not for display>)";
        public bool Equals(Phase other) => EqualityComparer<int>.Default.Equals(_v, other._v);
        public override bool Equals(object? obj) => obj is Phase other && Equals(other);
        public override int GetHashCode() => EqualityComparer<int>.Default.GetHashCode(_v);
        public static bool operator ==(Phase a, Phase b) => a.Equals(b);
        public static bool operator !=(Phase a, Phase b) => !a.Equals(b);
    }

    /// <summary>
    /// 固定長の環状バッファ ＋ 書込位置。履歴系列（data/types-ids §1.2 の Ring&lt;T&gt;）。
    /// 計数単位は「1 系列につき 1 フィールド」（data/types-ids §1.3）。
    /// </summary>
    public sealed class Ring<T>
    {
        private readonly T[] _buf;
        public int Head { get; private set; }
        public int Length => _buf.Length;

        public Ring(int length)
        {
            if (length <= 0) throw new ArgumentOutOfRangeException(nameof(length));
            _buf = new T[length];
            Head = 0;
        }

        public void Push(T value)
        {
            _buf[Head] = value;
            Head = (Head + 1) % _buf.Length;
        }

        /// <summary>back = 1 が最新、back = Length が最古。</summary>
        public T Peek(int back)
        {
            if (back < 1 || back > _buf.Length) throw new ArgumentOutOfRangeException(nameof(back));
            int i = ((Head - back) % _buf.Length + _buf.Length) % _buf.Length;
            return _buf[i];
        }

        /// <summary>直列化・ハッシュ用の添字順アクセス（列挙ではなく添字順反復。34 §8.4）。</summary>
        public T At(int index) => _buf[index];
        public void SetAt(int index, T value) => _buf[index] = value;
        public void SetHead(int head) => Head = ((head % _buf.Length) + _buf.Length) % _buf.Length;

        public Ring<T> Clone()
        {
            var r = new Ring<T>(_buf.Length);
            Array.Copy(_buf, r._buf, _buf.Length);
            r.Head = Head;
            return r;
        }
    }

    // ── 5 標識（data/types-ids §2.1）───────────────────────────────────────────
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct)]
    public sealed class GameStateAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property | AttributeTargets.Class | AttributeTargets.Struct)]
    public sealed class DerivedAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property | AttributeTargets.Class | AttributeTargets.Struct)]
    public sealed class UiTransientAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property | AttributeTargets.Class | AttributeTargets.Struct)]
    public sealed class NonDisclosureAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property | AttributeTargets.Class | AttributeTargets.Struct)]
    public sealed class NotForDisplayAttribute : Attribute { }

    /// <summary>
    /// 直列化のフィールド ID（SER-1／SER-5）。ID の再利用・詰め直しを禁止。
    /// data/gamestate-catalog §3 の番号と 1 対 1 に対応させる。#89 は永久欠番。
    /// </summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
    public sealed class FieldAttribute : Attribute
    {
        public int Id { get; }
        /// <summary>data/gamestate-catalog 上の綴り（マニフェスト照合 C1 に用いる）。</summary>
        public string DocName { get; }
        public FieldAttribute(int id, string docName) { Id = id; DocName = docName; }
    }
}
