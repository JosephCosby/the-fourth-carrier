using System.Collections.Generic;
using Carrier.Core.Model;

namespace Carrier.Core.Governance
{
    /// <summary>
    /// 期首の起案（<see cref="ProposalGenerator.Generate(WorldState, IProposalEstimator)"/>）を小刻みに進める仕事（WebGL で 1 フレームのメインスレッド占有を 4ms 前後に収める・PL 裁定 answer-v2 の D）。
    /// 世界は最後の 1 歩まで変えない。試しの起案（世界の写し）で予測の要る束を集め、束の予測を Tick.Run 1 回ずつ進めて覚え、全部そろったら本番の Generate を覚えた予測で回す。
    /// 予測は束ごとに独立（同じ写し・同じ派生シード）なので、作られる稟議は一括の Generate と同じ。予測期間の短縮・候補の事前選抜・稟議の間引きはしない
    /// </summary>
    public sealed class ProposalGenerationJob
    {
        private readonly WorldState _state;
        private readonly IProposalEstimator? _inner;
        private readonly Recorder? _recorder;
        private IEnumerator<bool>? _current;
        private int _currentIndex = -1;
        private readonly ProposalForecast[] _one = new ProposalForecast[1];

        public bool Done { get; private set; }

        public ProposalGenerationJob(WorldState state, IProposalEstimator? estimator)
        {
            _state = state;
            _inner = estimator;
            if (estimator is ProposalEstimator) _recorder = new Recorder(estimator);
        }

        /// <summary>1 歩進める（試しの起案 1 回・Tick.Run 1 回・本番の起案のどれか）。終わったら true（以後は何もしない）</summary>
        public bool Step()
        {
            if (Done) return true;
            // Generate が何もしない期（稟議の制度でない・この期は起案済み）と、予測器が無い・使えない世界は、その場で一括（何も予測しない）
            if (_recorder == null || !_recorder.CanEstimate(_state) || _state.GovernanceMode != GovernanceMode.Ringi || _state.Tick.Value <= _state.Governance.GeneratedThroughTick.Value)
            {
                ProposalGenerator.Generate(_state, _inner);
                return Done = true;
            }

            if (_current != null)
            {
                if (_current.MoveNext()) return false;
                _recorder.Store(_currentIndex, _one[0]);
                _current = null;
                return false;
            }

            int next = _recorder.NextPending();
            if (next >= 0)
            {
                _currentIndex = next;
                _one[0] = default;
                _current = _recorder.Session!.Steps(_recorder.Pending[next], _one, 0).GetEnumerator();
                return false;
            }

            // 試しの起案で、まだ予測の無い束を集める。1 つも無ければ本番
            _recorder.BeginPass();
            ProposalGenerator.Drafts(_state, _recorder);
            if (_recorder.NextPending() >= 0) return false;
            _recorder.Final = true;
            ProposalGenerator.Generate(_state, _recorder);
            return Done = true;
        }

        /// <summary>終わるまで進める（同期の呼び出しと同じ結果）</summary>
        public void RunToEnd()
        {
            while (!Step()) { }
        }

        // 予測を覚える予測器。試しの起案では、1 回の起案の中で最初に覚えていない束が出た呼び出しの束だけを集め（後の呼び出しは前の結果に依るので集めない）、既定値を返す
        private sealed class Recorder : IProposalEstimator
        {
            private readonly IProposalEstimator _inner;
            private readonly List<ProposalState> _known = new List<ProposalState>();
            private readonly List<ProposalForecast> _values = new List<ProposalForecast>();
            public readonly List<ProposalState> Pending = new List<ProposalState>();
            private readonly List<bool> _done = new List<bool>();
            private bool _missed;
            public bool Final;
            public ProposalEstimator.Session? Session;

            public Recorder(IProposalEstimator inner) { _inner = inner; }

            public bool CanEstimate(WorldState state) => _inner.CanEstimate(state);

            public void BeginPass() { _missed = false; }

            public int NextPending()
            {
                for (int i = 0; i < Pending.Count; i++) if (!_done[i]) return i;
                return -1;
            }

            public void Store(int i, ProposalForecast f)
            {
                _done[i] = true;
                _known.Add(Pending[i]);
                _values.Add(f);
            }

            public ProposalForecast[] Estimate(WorldState state, IReadOnlyList<ProposalState> proposals)
            {
                // 予測の写しは最初の呼び出しの世界から 1 回だけ作る（試しも本番も、起案の作業点を足した後の同じ世界）
                Session ??= new ProposalEstimator.Session(state);
                var result = new ProposalForecast[proposals.Count];
                bool missedHere = false;
                for (int i = 0; i < proposals.Count; i++)
                {
                    int k = IndexOf(_known, proposals[i]);
                    if (k >= 0) { result[i] = _values[k]; continue; }
                    if (Final)
                    {
                        // 本番で覚えていない束は無いはず。出たらその場で回す（結果は同じ）
                        var one = new ProposalForecast[1];
                        foreach (bool _ in Session.Steps(proposals[i], one, 0)) { }
                        _known.Add(Copy(proposals[i]));
                        _values.Add(one[0]);
                        result[i] = one[0];
                        continue;
                    }

                    missedHere = true;
                    if (_missed || IndexOf(Pending, proposals[i]) >= 0) continue;
                    Pending.Add(Copy(proposals[i]));
                    _done.Add(false);
                }

                if (missedHere) _missed = true;
                return result;
            }

            private static ProposalState Copy(ProposalState p) =>
                new ProposalState { Kind = p.Kind, RegionId = p.RegionId, SegmentId = p.SegmentId, Actions = new List<ProposalAction>(p.Actions) };

            // 予測が同じになる束（型・測る地域と客層・命令の並び）
            private static int IndexOf(List<ProposalState> list, ProposalState p)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    ProposalState q = list[i];
                    if (q.Kind != p.Kind || q.RegionId != p.RegionId || q.SegmentId != p.SegmentId || q.Actions.Count != p.Actions.Count) continue;
                    bool same = true;
                    for (int a = 0; a < p.Actions.Count && same; a++) same = q.Actions[a].Equals(p.Actions[a]);
                    if (same) return i;
                }

                return -1;
            }
        }
    }
}
