namespace Carrier.Core.Governance
{
    public enum SameGradeDelegateOrderKind
    {
        OfficerIdAscending = 0,
    }

    // 未定値の仮置き一か所（docs/governance/core-decision-service.md「未定値と無効化」）。裁定後はここだけを調整し、他へ複製しない。
    public static class GovernanceConstants
    {
        // 資金繰りの防衛の安全資金は営業費用の何期分か（PL 裁定 M2・ユーザーの答え 20261115-f43a35d0 の 2）。年度計画と解職の線は 0.75 期分で別
        public const int SafeCashQuarters = 1;
        // 未定: 同格内の専決順位（97-ringi-spec 未定の一覧「起案順・同点」）。
        public const SameGradeDelegateOrderKind SameGradeDelegateOrder = SameGradeDelegateOrderKind.OfficerIdAscending;

        // 未定: 責任者が欠員の部署で「同格」とみなす格。部署責任者を部長と見なす（97-ringi-spec §7.1 の役職表に責任者の格の記載なし）。
        public const Carrier.Core.Model.OfficerRank VacantLeaderGrade = Carrier.Core.Model.OfficerRank.Director;

        // 未定: 本部長の初期権限（97-ringi-spec §7.1）。0 は本部長専決なし。Money.Raw 単位。
        public const long HeadquartersAuthorityLimit = 0;

        // 未定: 多額借入・重要財産の重要性基準（97-ringi-spec §8）。0 は資金繰り防衛の借入・国債処分を全件取締役会待ちにする。Money.Raw 単位。
        public const long BoardMaterialityThreshold = 0;
        // 取締役会に付議する設備投資・借入・国債処分の金額の基準＝総資産の 100bp（1%）超（ProposalPresidentDecision.IsBoardMatter）
        public const long BoardMaterialityAssetBp = 100;

        // 方針一致 F＝clip(±60, 5Σ 印×一致度 m×重み w)（policy.md §6）。印は札の型と地域が合う物の和で最大 3・Core は札を型の完全一致で読むので m は強の 2・w は忖度の歪みの起案の正の成分だけ 2（G-03）
        public const int PolicyMaxMarks = 3, PolicyMatchStrong = 2, PolicyDeferenceWeight = 2, PolicyAlignmentCap = 60, PolicyAlignmentFactor = 5;

        // 未定: 需要増による品質低下のリスク点の算定式。0 とし、リスク点は予測幅＋資金リスク点 L（G-04）。
        public const int UndefinedQualityDeclineRisk = 0;

        // 未定: コスト・資金の KPI 換算に使う前期売上 U の保存位置・参照期（97-detail-03「未定値と無効化」）。基準売上が 0 以下なら不明として 0 点。
        public const int UnknownRevenueKpiPoints = 0;

        // 未定: 初期規程の影響部署の CommandId 対応（§3 の部署割当に対する全 CommandId マッピングが未定）。
        // 設備=技術、料金・広告=営業、借入・国債=財務、組織施策=人事。法定手続き=法務は対応する CommandId が未定のため未対応。
        public const int CommandIdPlaceCapex = 1;
        public const int CommandIdSetPlanPrice = 3;
        public const int CommandIdSetAdBudget = 4;
        public const int CommandIdDrawOrRepayLoan = 8;
        public const int CommandIdTradeGovBond = 12;
        public const int CommandIdDeclareDividend = 6;
        // 18 型の増配の案の目印: 配当の行の RateBp（配当を出す案は 0。起案が稟議の中身から作り直されるので、理由の番号には持てない）
        public const int DividendRaiseMark = 1;
        public const int CommandIdExecuteIpo = 25;
        public const int CommandIdSetBidCap = 15;
        public const int CommandIdSubmitBid = 16;
        public const int CommandIdIssueEquity = 9;
        public const int CommandIdProposeAuthorizedCapital = 13;
        // 人事の稟議の費用（C-29 PayOrganizationCost）。効き（人数・研修・老朽）は実行の後に部署へ当てる（OrganizationStep.ApplyExecuted）
        public const int CommandIdPayOrganizationCost = 29;

        // 未定: 社長判断の得点の 0.4F・規模点・リスク点・意見補正の各項（97-ringi-spec §5.1 は専決の式のみ）。主観会社得点に足す補正を 0 とする。
        public const int UndefinedPresidentScoreAdjustment = 0;

        // 未定: 既存取引単位（Core に数量の刻みを表す定義がない）。Money 最小単位・bp の 1 で丸める。最小単位未満は拒否する（§4.3）。
        public const long TradeUnitRaw = 1;
        public const long MinimumQuantityRaw = 1;

        // 条件付き承認「増やして」（ringi-spec §4.3）の段の倍率（bp）。選択割数が段の番号（1 始まり）。設備の発注額・広告の増額分だけに当てる
        public static readonly int[] ScaleUpStepBp = { 12500, 15000 };

        // 未定: 却下時の必要度の保存位置（ProposalState に必要度の項目がない）。解除条件「必要度＋20」は 0 起点で判定される。
        public const int UndefinedNeedAtRejection = 0;

        // 未定: 経路上で取締役会を表す記号（役員 ID は 1 以上）。取締役会を代替する経路の拒否に使う。
        public const int BoardSeatOfficerId = 0;

        // 未定: 合議の印を保存する値（ConsultationState.Verdict に設計上の定義なし）。
        public const int VerdictSupport = 1;
        public const int VerdictReserve = 0;
        public const int VerdictConcern = -1;

        // 未定: 束の依存対応表と共通束実行器の本接続（97-detail-03「未定値と無効化」）。両方が接続されるまで通常入口の専決成立を止める。
        public const bool DelegatedExecutionEnabled = false;

        // 政権待ち（elections-and-opinion.md §3.9 PL-13）: 次の選挙の確定まで何期以内に起案した稟議に印を付けるか・1 回の選挙で付ける数・
        // 3 政権の E_r の差（最大−最小）が直近 4 ティックの売上のこの割合（bp）以上なら印。閾値は自動の通し 6 シード × 11 回の選挙で、印の付いた選挙が 55/66（各シード 9〜10 回）になる値
        public const int RegimeWaitMarkWindow = 3;
        public const int RegimeWaitMaxMarks = 2;
        public const long RegimeWaitThresholdBp = 4;

        public static int DelegatedBoldnessBonus(int idleQuarters, int boldness, int ambition, int caution)
        {
            int tier = ProposalConsultationScoring.FloorDiv(boldness + ambition - caution, 50);
            return GovernanceMath.Min(4, idleQuarters) * GovernanceMath.Max(0, GovernanceMath.Min(3, tier));
        }
    }
}
