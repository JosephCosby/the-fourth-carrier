using System.Collections.Generic;
using Carrier.Core.Model;

namespace Carrier.Core.Governance
{
    /// <summary>
    /// 年次表彰の状態（WorldState #138・goal-system §2・§7.1）。年度の測定の積み上げ（会社別と自社だけの物）と、判定の記録。
    /// 積み上げは年度の最初の期に年初値を取り、年度末（第 4 期）に Awards.Judge へ渡して記録を足し、次の年度へ戻す。
    /// </summary>
    public sealed class AwardState
    {
        // 積み上げている年度（FiscalPlan.PlanYearIndex と同じ数え方）と、積んだ期の数
        public int YearIndex = -1;
        public int Quarters;

        // 会社別（添字は会社）
        public long[] QualitySumRaw = new long[Dim.Companies];
        public long[] ChurnSumRaw = new long[Dim.Companies];
        // 年内の売上の和（Money の生値）と、閉じた年度の年の売上（会社ごとに新しい順 RevenueYears 年分・AW-02 の 3 年の伸び）
        public const int RevenueYears = 3;
        private const int QuartersPerYear = 4;
        public long[] RevenueSumRaw = new long[Dim.Companies];
        // 年内に売上を積んだ期の数（4 に満たない年は、比べる元の年にしない）
        public int[] RevenueQuarters = new int[Dim.Companies];
        public long[] RevenueYearsRaw = new long[Dim.Companies * RevenueYears];
        public int RevenueYearCount;
        // 以下は版 40 までの賞（圏外・ルール・総合・財務・料金）の積み上げ。#138 の並びを変えないため保存に残し、使わない
        public bool StartReady;
        public long[] SubsStart = new long[Dim.Companies];
        public Money[] IcStart = new Money[Dim.Companies];
        public long[] CovStartRaw = new long[Dim.Companies * Dim.Markets];
        public int[] ViolationsStart = new int[Dim.Companies];
        public long[] ArpuSumRaw = new long[Dim.Companies];
        public long ScandalSumRaw;
        public int ExpiredCount;
        public int LastExpiredId;
        // 稼働して加入者がいた期の数（品質・解約・ARPU の平均の分母）
        public int[] ActiveQuarters = new int[Dim.Companies];

        // 自社だけ（部署・声・稟議は自社の統治にしか無い）
        public long MoraleSum;           // 従業員加重の士気（0〜100）の期ごとの和
        public long OverworkVoiceSum;    // 「過重労働」の声の件数の期ごとの和
        public long LeaveSum;            // 期ごとの離職者の和
        public long HeadcountSum;        // 期首の人数の期ごとの和
        // 前の年度の離職率（bp）。まだ無ければ -1（AW-11 の「前年度より低い」）
        public long PrevTurnoverBp = -1;

        public List<AwardRecord> Records = new List<AwardRecord>();

        public AwardState Clone()
        {
            var d = (AwardState)MemberwiseClone();
            d.SubsStart = (long[])SubsStart.Clone();
            d.IcStart = (Money[])IcStart.Clone();
            d.CovStartRaw = (long[])CovStartRaw.Clone();
            d.ViolationsStart = (int[])ViolationsStart.Clone();
            d.QualitySumRaw = (long[])QualitySumRaw.Clone();
            d.ChurnSumRaw = (long[])ChurnSumRaw.Clone();
            d.ArpuSumRaw = (long[])ArpuSumRaw.Clone();
            d.ActiveQuarters = (int[])ActiveQuarters.Clone();
            d.RevenueSumRaw = (long[])RevenueSumRaw.Clone();
            d.RevenueQuarters = (int[])RevenueQuarters.Clone();
            d.RevenueYearsRaw = (long[])RevenueYearsRaw.Clone();
            d.Records = new List<AwardRecord>(Records);
            return d;
        }

        // 年度末: 年内の売上の和を、閉じた年度の年の売上の先頭に足す（古い年から捨てる）。
        // 4 期まるごと積めなかった年（稼働していない期がある・旧版のセーブを年度の途中で読んだ）は 0 を積み、比べる元にしない
        public void CloseRevenueYear()
        {
            for (int c = 0; c < Dim.Companies; c++)
            {
                int b = c * RevenueYears;
                for (int k = RevenueYears - 1; k > 0; k--) RevenueYearsRaw[b + k] = RevenueYearsRaw[b + k - 1];
                RevenueYearsRaw[b] = RevenueQuarters[c] == QuartersPerYear ? RevenueSumRaw[c] : 0;
            }
            if (RevenueYearCount < RevenueYears) RevenueYearCount++;
        }
    }

    /// <summary>
    /// 1 賞 1 年度の判定の記録。三面の 1 行と、選外の理由（自社の測定値と閾値）を運ぶ。
    /// 値の単位は賞ごとに Awards.UnitOf が返す（Fx の生値・bp・百分率など）。
    /// </summary>
    public struct AwardRecord
    {
        public int AwardId;          // 1〜16（AW-01 は 1）
        public int YearIndex;
        public int WinnersMask;      // 受賞した会社のビット（0 なら該当なし）
        public bool PlayerEligible;  // 自社が測れた（測れない賞・年は選外の理由を出さない）
        public long PlayerValue;     // 自社の主な測定値（選外の理由の「0.71」）
        public long Threshold;       // その主な閾値（「必要 0.75」）
        public int FailedCondition;  // 自社が落ちた条件の番号（0 は受賞か測れない。1 から賞ごとの条件の順）
    }
}
