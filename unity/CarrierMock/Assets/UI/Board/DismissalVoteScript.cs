using System;
using System.Collections.Generic;

// 解職の採決の演出の台本（話し手と台詞）。世界を変えない純粋な関数で、票と可決は Core の DismissalVote.DirectorVotes から受け取る（規則を二か所に書かない）。
// 流れはタスク 20261119-eaed34cb のユーザーの指示: 議長の理由と宣言 → 取締役が 1 人ずつ票と理由 → 議長の票 → 結果 → 結果に応じた一言。
// 個別の票を見せるのは GS:229（個別の票は出さない）をユーザーの指示で変えた所。理由の文は Core にある物（議案の理由・各人の賛否）だけから作り、数字を足さない。
public static class DismissalVoteScript
{
    // Remark は議長の場面（ChairSceneScript）で議長以外が一言そえる台詞。採決の演出は使わない
    public enum BeatKind { Chair, Vote, Result, Remark }

    public readonly struct Beat
    {
        public readonly string Portrait;
        public readonly string Tag;
        public readonly string Text;
        public readonly BeatKind Kind;
        // 票の台詞のときだけ値がある（true が賛成）
        public readonly bool? Vote;

        public Beat(string portrait, string tag, string text, BeatKind kind, bool? vote = null)
        {
            Portrait = portrait;
            Tag = tag;
            Text = text;
            Kind = kind;
            Vote = vote;
        }
    }

    // 台詞の改行は意味の切れ目で手で入れる（23px の吹き出しで 1 行 12 字まで。自動の折り返しは語の途中で切れた・Terra の検収 A-01）
    public const string Chair = "kuze";
    // Core の DirectorTrust の添字の人（BoardVoteResult.Votes の注記: 0 榎本・1 水野・2 久世・3 相原）
    public static readonly string[] DirectorPortraits = { "enomoto", "mizuno", "kuze", "aihara" };

    private static readonly string[] YesDistrust =
    {
        L.T("賛成します。未達が続き、もう社長を\n信任できません。"),
        L.T("賛成です。予告の後も、計画は\n立て直せていません。"),
        L.T("賛成します。年度計画を守れない\n経営は任せられません。"),
    };
    private static readonly string[] YesLoss =
    {
        L.T("賛成します。営業赤字を\n止められませんでした。"),
        L.T("賛成です。赤字が続く経営は\n任せられません。"),
        L.T("賛成します。赤字の責任は\n重いと考えます。"),
    };
    private static readonly string[] YesCash =
    {
        L.T("賛成します。使える現金が\n尽きかけています。"),
        L.T("賛成です。資金繰りを\n任せてはおけません。"),
        L.T("賛成します。現金の不足は\n見過ごせません。"),
    };
    private static readonly string[] YesScandal =
    {
        L.T("賛成します。不正の発覚で、\n会社の信用は傷つきました。"),
        L.T("賛成です。隠していたことが、\n許せません。"),
        L.T("賛成します。社長を\n信頼できなくなりました。"),
    };
    private static readonly string[] YesOther =
    {
        L.T("賛成します。社長への信任は\n失われました。"),
        L.T("賛成です。経営を任せることは\nできません。"),
        L.T("賛成します。新しい社長に\n託すべきです。"),
    };
    private static readonly string[] No =
    {
        L.T("反対します。まだ社長に任せたいと\n考えます。"),
        L.T("反対です。立て直しの時間を\n与えるべきです。"),
        L.T("反対します。社長への信任は\n残っています。"),
    };

    // order: 議長を除く取締役を、カメラが回る順（画面の左から）に並べた絵の名。votes は Core の添字の順
    public static List<Beat> Build(int reason, bool forced, int reasonDistrust, int reasonLoss, int reasonCash, int agendaNumber,
        bool[] votes, bool passed, IReadOnlyList<string> order, Func<string, string> nameOf, int reasonScandal = -1)
    {
        var beats = new List<Beat>();
        var chairTag = L.F("{0}｜議長", nameOf(Chair));
        beats.Add(new Beat(Chair, chairTag, ChairReason(reason, forced, reasonDistrust, reasonLoss, reasonCash, reasonScandal), BeatKind.Chair));
        beats.Add(new Beat(Chair, chairTag, L.F("これより議案第{0}号、\n代表取締役の解職について\n採決を取る。本人は議決に加わらない。", agendaNumber), BeatKind.Chair));
        var yesLines = forced ? YesOther : reason == reasonDistrust ? YesDistrust : reason == reasonLoss ? YesLoss : reason == reasonCash ? YesCash : reason == reasonScandal ? YesScandal : YesOther;
        var yes = 0;
        for (var i = 0; i < order.Count; i++)
        {
            var vote = VoteOf(votes, order[i]);
            if (vote) yes++;
            var line = (vote ? yesLines : No)[i % No.Length];
            beats.Add(new Beat(order[i], L.F("{0}｜取締役", nameOf(order[i])), line, BeatKind.Vote, vote));
        }
        var chairVote = VoteOf(votes, Chair);
        var chairLine = chairVote ? L.F("{0}賛成する。経営の立て直しは、\n新しい社長に託す。", (yes > 0 ? L.T("私も") : L.T("私は"))) : L.T("私は反対する。もう一度だけ\n機会を与えたい。");
        if (chairVote) yes++;
        beats.Add(new Beat(Chair, chairTag, chairLine, BeatKind.Vote, chairVote));
        var no = votes.Length - yes;
        beats.Add(new Beat(Chair, chairTag, L.F("賛成{0}、反対{1}。本議案は{2}された。", yes, no, (passed ? L.T("可決") : L.T("否決"))), BeatKind.Result));
        beats.Add(new Beat(Chair, chairTag, passed
            ? L.T("朝倉君、\nこれまでご苦労だった。今後は、1人の取締役として\n携わってほしい。")
            : L.T("今回は続投とする。だが、次は無いと\n思ってくれたまえ。"), BeatKind.Result));
        return beats;
    }

    // 議長の 1 枚目は議案の理由で分ける（経路 B・C と開発用の強制議案で「未達」と言わない）。文は BoardView.MotionReasonText と同じ理由
    private static string ChairReason(int reason, bool forced, int reasonDistrust, int reasonLoss, int reasonCash, int reasonScandal)
    {
        if (forced) return L.T("これは開発用の強制議案だ。理由の数字は出さない。");
        if (reason == reasonDistrust) return L.T("年度計画の未達が2回残った。予告の後も、取締役の\n過半数が不信任のままだ。");
        if (reason == reasonLoss) return L.T("営業赤字が続いた。取締役会として、\n見過ごすことはできない。");
        if (reason == reasonCash) return L.T("使える現金が\n足りなくなった。取締役会として、\n見過ごすことはできない。");
        if (reason == reasonScandal) return L.T("不正が明るみに出た。\n信用を傷つけた責任を、\n取締役会として問う。");
        return L.T("取締役会として、\n社長の解職を諮る。");
    }

    private static bool VoteOf(bool[] votes, string portrait)
    {
        var index = Array.IndexOf(DirectorPortraits, portrait);
        return index >= 0 && index < votes.Length && votes[index];
    }

    // 演出の賛成の数（検査が Core の結果と突き合わせる）
    public static int YesCount(IReadOnlyList<Beat> beats)
    {
        var yes = 0;
        foreach (var beat in beats)
            if (beat.Vote == true) yes++;
        return yes;
    }
}
