using System;
using System.Collections.Generic;

// 稟議の会話文は出典タグ付きの表からだけ作る。
public static class RingiSpeech
{
    public enum Judgment { Approve, Return, Reject, Hold }

    public readonly struct Request
    {
        public readonly long Seed;
        public readonly int Number;
        public readonly string Title;
        public readonly string Cost;
        public readonly int ReturnCount;
        public readonly IReadOnlyList<string> ReturnReasons;

        public Request(long seed, int number, string title, string cost, int returnCount = 0, IReadOnlyList<string> returnReasons = null)
        {
            Seed = seed == 0 ? GameRun.PlannedSeed : seed;
            Number = number;
            Title = title ?? string.Empty;
            Cost = cost ?? string.Empty;
            ReturnCount = returnCount;
            ReturnReasons = returnReasons;
        }
    }

    public readonly struct Line
    {
        public readonly string Text;
        public readonly string SourceTag;
        public Line(string text, string sourceTag) { Text = text; SourceTag = sourceTag; }
    }

    public static Line Opening(Request request)
    {
        if (request.ReturnCount > 0)
        {
            var reasons = Reasons(request.ReturnReasons);
            var text = reasons.Length == 0
                ? L.F("前回のご指摘を踏まえ、{0}、{1}の承認をお願いいたします。", request.Title, request.Cost)
                : L.F("前回のご指摘を踏まえ、{0}を直して再提出いたしました。{1}、{2}の承認をお願いいたします。", reasons, request.Title, request.Cost);
            return Fit(text, "R8", request, true);
        }
        var templates = new[] { L.T("{案件}につきまして、{金額}の承認をお願いいたします。"), L.T("{案件}の件、{金額}の承認をお願い申し上げます。") };
        return Fit(Expand(Pick(templates, request, 11), request), PickTag(request, 11, "E4", "E2"), request, false);
    }

    public static Line President(Judgment judgment, Request request)
    {
        switch (judgment)
        {
            case Judgment.Approve: return new Line(L.T("原案のとおり承認する。"), "M1");
            case Judgment.Reject: return new Line(L.T("内容が適当でないため、この案は否決する。"), "M2");
            case Judgment.Hold: return new Line(L.T("今は決めない。"), L.T("創作"));
            default:
                var reason = FirstReason(request.ReturnReasons);
                if (reason == L.T("規模")) return ExpandLine(L.T("{金額}は大きい。規模を八割に絞ってほしい。"), L.T("創作"), request);
                if (reason == L.T("見込み")) return new Line(L.T("見込みが甘い。数字を見直してほしい。"), L.T("創作"));
                if (reason == L.T("配分")) return new Line(L.T("広告より、設備に回してほしい。"), L.T("創作"));
                if (reason == L.T("対象")) return new Line(L.T("いちばん困っている所に向けてほしい。"), L.T("創作"));
                if (reason == L.T("費用内訳")) return ExpandLine(L.T("{金額}の内訳を見せてほしい。資金はどこから出すのか。"), "S1", request);
                if (reason == L.T("検証方法")) return new Line(L.T("効果を数字で確かめられるようにしてほしい。"), "S3");
                return new Line(L.T("実施内容がこれでは判断できない。"), "S8");
        }
    }

    public static Line Reply(Judgment judgment, Request request)
    {
        var openings = new[] { L.T("承知いたしました。"), L.T("承りました。"), L.T("かしこまりました。") };
        var head = Pick(openings, request, 31);
        if (judgment == Judgment.Approve) return new Line(L.F("{0}、着手いたします。", head + request.Title), "R1");
        if (judgment == Judgment.Return)
        {
            var reasons = Reasons(request.ReturnReasons);
            return new Line(reasons.Length == 0 ? L.F("{0}再提出いたします。", head) : L.F("{0}を直して、再提出いたします。", head + reasons), "R2");
        }
        return new Line(head, head == "承知いたしました。" ? "R1" : L.T("創作"));
    }

    // 3D の部屋の吹き出し用（HqProposalView.BeginReturnScene）。社長は理由を 1 つだけ言い、金額は言わない。行は手で切る（1 行は全角 12 字）
    public static Line PresidentReturnRows(IReadOnlyList<string> reasons)
    {
        var reason = FirstReason(reasons);
        if (reason == L.T("規模")) return new Line(L.T("規模を\n八割に絞って\nほしい。"), L.T("創作"));
        if (reason == L.T("見込み")) return new Line(L.T("見込みが甘い。\n数字を\n見直してほしい。"), L.T("創作"));
        if (reason == L.T("配分")) return new Line(L.T("広告より\n設備に\n回してほしい。"), L.T("創作"));
        if (reason == L.T("対象")) return new Line(L.T("いちばん\n困っている所に\n向けてほしい。"), L.T("創作"));
        if (reason == L.T("費用内訳")) return new Line(L.T("内訳を見せてほしい。\n資金はどこから出すのか。"), "S1");
        if (reason == L.T("検証方法")) return new Line(L.T("効果を数字で\n確かめられるように\nしてほしい。"), "S3");
        return new Line(L.T("実施内容が\nこれでは判断できない。"), "S8");
    }

    // 起案者の返事（3D の吹き出し用）。理由の句は「直し、」に縮める。行は全角 12 字以内で「・」「、」の直後だけで切り、3 行を超えるときは頭を落とす
    public static Line ReplyReturnRows(Request request)
    {
        var openings = new[] { L.T("承知いたしました。"), L.T("承りました。"), L.T("かしこまりました。") };
        var head = Pick(openings, request, 31);
        var reasons = Reasons(request.ReturnReasons);
        if (reasons.Length == 0) return new Line(L.T("再提出いたします。"), "R2");
        var pieces = new List<string>();
        var pieceSource = L.F("{0}を直し、", reasons);
        var start = 0;
        for (var i = 0; i < pieceSource.Length; i++)
        {
            if (pieceSource[i] != '・' && pieceSource[i] != '、' && pieceSource[i] != ',') continue;
            pieces.Add(pieceSource.Substring(start, i + 1 - start));
            start = i + 1;
        }
        pieces.Add(L.T("再提出いたします。"));
        var body = Pack(pieces);
        var lines = new List<string>();
        if (body.Count + 1 <= 3) lines.Add(head);
        lines.AddRange(body);
        return new Line(string.Join("\n", lines), "R2");
    }

    private static List<string> Pack(List<string> pieces)
    {
        var lines = new List<string>();
        var current = string.Empty;
        foreach (var piece in pieces)
        {
            if (current.Length > 0 && current.Length + piece.Length > 12)
            {
                lines.Add(current);
                current = string.Empty;
            }
            current += piece;
        }
        if (current.Length > 0) lines.Add(current);
        return lines;
    }

    public static IEnumerable<Line> AllLines(Request request, Judgment judgment)
    {
        yield return Opening(request);
        yield return President(judgment, request);
        yield return Reply(judgment, request);
    }

    private static Line ExpandLine(string template, string tag, Request request) => Fit(Expand(template, request), tag, request, false);
    private static string Expand(string template, Request request) => template.Replace("{案件}", request.Title).Replace("{金額}", request.Cost);
    private static string Reasons(IReadOnlyList<string> reasons)
    {
        if (reasons == null) return string.Empty;
        var values = new List<string>();
        foreach (var reason in reasons)
        {
            var shortName = ShortNameOf(reason);
            if (shortName.Length > 0 && !values.Contains(shortName)) values.Add(shortName);
        }
        return string.Join(L.Sep, values);
    }
    private static string FirstReason(IReadOnlyList<string> reasons)
    {
        if (reasons == null) return string.Empty;
        foreach (var preferred in new[] { L.T("規模"), L.T("見込み"), L.T("配分"), L.T("対象"), L.T("費用内訳"), L.T("検証方法"), L.T("実施内容") })
            for (var i = 0; i < reasons.Count; i++) if (ShortNameOf(reasons[i]) == preferred) return preferred;
        return string.Empty;
    }
    // 差し戻しの理由は画面の選択肢の字（本編は札の名・ProposalBridge.ReturnCardTexts、序章は HqProposalView.DecisionOptions の文）で来る。字・名・短い名のどれからでも短い名を引く
    private static readonly (string Label, string Text, string Short)[] ReasonNames =
    {
        (L.T("費用を絞る"), L.T("費用を絞る"), L.T("規模")),
        (L.T("見込みを見直す"), L.T("見込みを見直す"), L.T("見込み")),
        (L.T("設備に回す"), L.T("設備に回す"), L.T("配分")),
        (L.T("対象を変える"), L.T("対象を変える"), L.T("対象")),
        (L.T("費用内訳を足す"), L.T("費用の内訳を示してください。"), L.T("費用内訳")),
        (L.T("実施内容を示す"), L.T("実施内容を示してください。"), L.T("実施内容")),
        (L.T("検証方法を示す"), L.T("効果の確かめ方を示してください。"), L.T("検証方法")),
    };

    public static string ShortNameOf(string reason)
    {
        foreach (var name in ReasonNames)
            if (reason == name.Text || reason == name.Label || reason == name.Short) return name.Short;
        return string.Empty;
    }
    private static string Pick(string[] values, Request request, int salt) => values[Hash(request, salt) % values.Length];
    private static string PickTag(Request request, int salt, string first, string second) => Hash(request, salt) % 2 == 0 ? first : second;
    private static int Hash(Request request, int salt)
    {
        unchecked { return (int)((request.Seed * 1103515245L + request.Number * 486187739L + salt) & 0x7fffffff); }
    }
    // 2 行×40 字を越す場合は、決めた順（再提出の理由句、金額）で短くする。
    private static Line Fit(string text, string tag, Request request, bool canDropReason)
    {
        if (text.Length > 80 && canDropReason && request.ReturnReasons != null && request.ReturnReasons.Count > 0)
            text = text.Replace(Reasons(request.ReturnReasons) + "を直して再提出いたしました。", string.Empty);
        if (text.Length > 80 && request.Cost.Length > 0)
            text = text.Replace(request.Cost + "の", string.Empty).Replace("、" + request.Cost, string.Empty);
        return new Line(Wrap(text), tag);
    }

    private static string Wrap(string text)
    {
        // 日本語以外は語の途中で割らない（40 字目の強制の改行は和文の行の長さの決まり。吹き出しは幅 680px で自然に折り返す）
        if (!L.IsJapanese || text.Length <= 40) return text;
        if (text.Length <= 80)
        {
            // 40 字目で機械的に折ると題・申請額・定型句の途中に入る。2 行目も 40 字に収まる最後の読点・句点の直後で折る。
            for (var i = 39; i >= text.Length - 41; i--)
                if (text[i] == '、' || text[i] == '。') return text.Insert(i + 1, "\n");
            return text.Insert(40, "\n");
        }
        return text;
    }
}
