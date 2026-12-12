using System;
using System.IO;
using System.Security.Cryptography;
using Carrier.Core.Model;

namespace Carrier.Tests
{
    // 始まりの状態の指紋。直す前後の同一性（自社 / 自社以外の不変部分 / 全状態）を比べるために使う。
    // ipo-probe/StartFingerprint.cs と Carrier.Tests/StartFingerprint.cs は名前空間以外同一。
    internal static class StartFingerprint
    {
        private static void W(BinaryWriter w, long v) => w.Write(v);

        private static string Hash(MemoryStream ms)
        {
            using var sha = SHA256.Create();
            byte[] h = sha.ComputeHash(ms.ToArray());
            return BitConverter.ToString(h, 0, 8).Replace("-", "").ToLowerInvariant();
        }

        // 会社 c の将来の計算に影響する状態: セル別加入者・価格・設備の明細（取得原価・簿価・年齢）・被覆・勘定・現金・借入・借入余力・
        // 資本・格付け・株式・違反履歴・免許。
        private static void Company(BinaryWriter w, WorldState s, int c)
        {
            for (int m = 0; m < Dim.Markets; m++)
            {
                for (int g = 0; g < Dim.Segments; g++)
                {
                    W(w, s.SubN[WorldState.IdxCMS(c, m, g)]);
                    W(w, s.P[WorldState.IdxCMS(c, m, g)].Raw);
                }
                for (int g = 0; g < Dim.Gens; g++)
                {
                    int k = WorldState.IdxCMG(c, m, g);
                    W(w, s.EquipCost[k].Raw); W(w, s.Equip[k].Raw); W(w, s.EquipAge[k].Raw);
                }
                W(w, s.Cov[WorldState.IdxCM(c, m)].Raw);
                W(w, s.UsoBreachSince[WorldState.IdxCM(c, m)].Value);
            }
            for (int a = 0; a < Dim.Accounts; a++) W(w, s.Accounts[WorldState.IdxCA(c, a)].Raw);
            W(w, s.Cash[c].Raw); W(w, s.Debt[c].Raw); W(w, s.Undrawn[c].Raw);
            W(w, s.EquityPaid[c].Raw); W(w, s.Retained[c].Raw);
            W(w, (long)s.RatingArr[c]); W(w, s.S[c]); W(w, s.FriendlyShares[c]); W(w, s.NegStreak[c]);
            Company co = s.CompaniesArr[c];
            W(w, co.Active ? 1 : 0); W(w, co.Listed ? 1 : 0); W(w, co.Id.Value);
        }

        private static void Licenses(BinaryWriter w, WorldState s, int holderId, bool onlyHolder)
        {
            foreach (License l in s.Licenses)
            {
                if (onlyHolder && l.Holder.Value != holderId) continue;
                W(w, l.Id.Value); W(w, l.Holder.Value); W(w, (long)l.Status); W(w, l.Band); W(w, l.Gen);
                W(w, l.Expiry.Value); W(w, l.Tier); W(w, l.GrantedTick.Value); W(w, l.VPubFrozen.Raw);
            }
        }

        public static string Player(WorldState s)
        {
            var ms = new MemoryStream(); var w = new BinaryWriter(ms);
            Company(w, s, 0); Licenses(w, s, s.CompaniesArr[0].Id.Value, true);
            w.Flush(); return Hash(ms);
        }

        // 変えてよいのは「選抜 AI の m3〜m5 の設備と、それに伴う財務・派生状態」だけ。
        // 選抜 AI は加入者・稼働・上場・株式・免許、非選抜スロットは全状態を指紋にする。
        public static string AiUnchanged(WorldState s, int[] selected)
        {
            var ms = new MemoryStream(); var w = new BinaryWriter(ms);
            W(w, selected.Length); foreach (int c in selected) W(w, c);
            for (int c = 1; c < Dim.Companies; c++)
            {
                if (Array.IndexOf(selected, c) >= 0)
                {
                    for (int m = 0; m < Dim.Markets; m++)
                    for (int g = 0; g < Dim.Segments; g++) W(w, s.SubN[WorldState.IdxCMS(c, m, g)]);
                    W(w, s.S[c]); W(w, s.FriendlyShares[c]); W(w, s.Cash[c].Raw);
                    W(w, s.CompaniesArr[c].Active ? 1 : 0); W(w, s.CompaniesArr[c].Listed ? 1 : 0);
                }
                else Company(w, s, c);
            }
            Licenses(w, s, 0, false);
            w.Flush(); return Hash(ms);
        }

        public static string Full(WorldState s)
        {
            var ms = new MemoryStream(Carrier.Persistence.Serializer.ToCanonicalBytes(s));
            return Hash(ms);
        }
    }
}
