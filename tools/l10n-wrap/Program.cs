// 画面の C# の日本語の文字列を L.T（そのままの文）・L.F（$"" の組み立て）で包み、表（Localization/ui.csv）に原文の行を足す（20261201-d623f9db）。
// 何度流しても同じ結果になる（包んだ物は飛ばす）。包まない物は理由つきで一覧に出す（手で直す・残す）。
// 使い方: dotnet run --project tools/l10n-wrap -- <unity/CarrierMock の場所> [--dry]
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

var project = Path.GetFullPath(args[0]);
var dry = args.Contains("--dry");
var ui = Path.Combine(project, "Assets", "UI");
var csvPath = Path.Combine(project, "Localization", "ui.csv");
var reportPath = Path.Combine(project, "Localization", "unwrapped.tsv");
// 見本の一覧（開発用・出荷物では出さない）は訳さない
string[] skipDirs = { "Gallery" };
// 言語の名前の一覧（訳さない）・目安箱（作者のフォームへ日本語のまま送る）・撮影の道具（台本の字を L で引く側）・日本語どうしの言葉の置き換えの表
string[] skipFiles = { "Assets/UI/Common/L.cs", "Assets/UI/Common/ShotRunner.cs", "Assets/UI/Common/Terms.cs", "Assets/UI/Common/Units.cs", "Assets/UI/Common/PersonNames.cs", "Assets/UI/Common/FeedbackForm.cs" };

var table = Csv.Read(csvPath);
var keys = new HashSet<string>(table.Rows.Select(r => r[0]));
var report = new List<string>();
var used = new HashSet<string>();
int wrapped = 0, templated = 0, files = 0;

foreach (var path in Directory.EnumerateFiles(ui, "*.cs", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
{
    var rel = Path.GetRelativePath(project, path).Replace('\\', '/');
    // 「？」の説明札の文（Terms.Explanations）は Terms.Explain が表示の直前に L.T で引くので、包まずに表へ載せる（載せないと EA で日本語のまま出た・20261201-d623f9db）
    if (rel.EndsWith("Assets/UI/Common/Terms.cs"))
    {
        var termsRoot = CSharpSyntaxTree.ParseText(File.ReadAllText(path), new CSharpParseOptions(LanguageVersion.Latest, preprocessorSymbols: new[] { "UNITY_EDITOR" })).GetRoot();
        foreach (var field in termsRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>().Where(v => v.Identifier.Text == "Explanations"))
            foreach (var lit in field.DescendantNodes().OfType<LiteralExpressionSyntax>().Where(l => l.IsKind(SyntaxKind.StringLiteralExpression) && Jp.Has(l.Token.ValueText)))
                AddKey(lit.Token.ValueText, "Terms.cs");
    }
    if (skipDirs.Any(d => rel.Contains("/" + d + "/")) || skipFiles.Any(f => rel.EndsWith(f))) continue;
    var bytes = File.ReadAllBytes(path);
    var bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
    var text = Encoding.UTF8.GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
    var tree = CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(LanguageVersion.Latest, preprocessorSymbols: new[] { "UNITY_EDITOR" }));
    var root = tree.GetRoot();
    var module = rel.Split('/')[3];
    var edits = new List<(TextSpan Span, string Text)>();

    // 包み済みの L.T(原文[, 文脈])・L.F(原文, …)・L.FC(原文, 文脈, …) のキーを集める。版ごとの #if の枝（EARLYACCESS・UNITYROOM）の物も集める
    // （UNITY_EDITOR だけで読むと EA だけの文が表に載らず、訳されなかった・20261201-d623f9db）。包むのは UNITY_EDITOR の読みだけ
    var branchRoots = new[] { new[] { "UNITY_EDITOR", "EARLYACCESS" }, new[] { "UNITY_EDITOR", "UNITYROOM" }, new[] { "UNITYROOM", "EARLYACCESS" } }
        .Select(symbols => CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(LanguageVersion.Latest, preprocessorSymbols: symbols)).GetRoot());
    foreach (var inv in branchRoots.Prepend(root).SelectMany(r => r.DescendantNodes().OfType<InvocationExpressionSyntax>()))
    {
        if (!(inv.Expression is MemberAccessExpressionSyntax lm && lm.Expression.ToString() == "L")) continue;
        var argsOf = inv.ArgumentList.Arguments;
        if (argsOf.Count == 0 || !(argsOf[0].Expression is LiteralExpressionSyntax k0)) continue;
        var name = lm.Name.Identifier.Text;
        string ctx = null;
        if ((name == "T" && argsOf.Count == 2 || name == "FC") && argsOf[1].Expression is LiteralExpressionSyntax k1) ctx = k1.Token.ValueText;
        if (name is "T" or "F" or "FC")
        {
            var full = ctx == null ? k0.Token.ValueText : k0.Token.ValueText + "｜" + ctx;
            used.Add(full);
            if (Jp.Has(full)) AddKey(full, module);
        }
    }
    var handled = new List<TextSpan>();
    foreach (var node in root.DescendantNodes())
    {
        if (handled.Any(h => h.Contains(node.Span))) continue;
        // + で組む文: 一番外の足し算を、字の部分は型に、ほかは {0}… にして L.F で包む
        if (node is BinaryExpressionSyntax add && add.IsKind(SyntaxKind.AddExpression) && !(add.Parent is BinaryExpressionSyntax pa && pa.IsKind(SyntaxKind.AddExpression)))
        {
            var leaves = Chain.Flatten(add);
            if (leaves == null || !leaves.Any(l => l is LiteralExpressionSyntax ll && ll.IsKind(SyntaxKind.StringLiteralExpression) && Jp.Has(ll.Token.ValueText))) continue;
            var why = Rules.Skip(add, chain: true);
            if (why == "") continue;
            if (why != null) { Report(rel, add, why, add.ToString()); handled.Add(add.Span); continue; }
            var template = new StringBuilder();
            var argsList = new List<string>();
            foreach (var leaf in leaves)
            {
                if (leaf is LiteralExpressionSyntax sl && sl.IsKind(SyntaxKind.StringLiteralExpression))
                    template.Append(sl.Token.ValueText.Replace("{", "{{").Replace("}", "}}"));
                else
                {
                    template.Append('{').Append(argsList.Count).Append('}');
                    argsList.Add(leaf.ToString());
                }
            }
            // 値の側（関数の呼び出しの引数など）にも日本語があると、この包みでは訳されない。手で直す
            foreach (var leaf in leaves.Where(l => !(l is LiteralExpressionSyntax)))
                if (leaf.DescendantTokens().Any(t => (t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken)) && Jp.Has(t.ValueText)))
                    Report(rel, leaf, "nested-in-chain", leaf.ToString());
            var key = template.ToString();
            edits.Add((add.Span, argsList.Count == 0 ? $"L.T({SymbolDisplay.FormatLiteral(key, true)})" : $"L.F({SymbolDisplay.FormatLiteral(key, true)}, {string.Join(", ", argsList)})"));
            AddKey(key, module);
            handled.Add(add.Span);
            templated++;
            continue;
        }
        if (node is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression))
        {
            var value = lit.Token.ValueText;
            if (!Jp.Has(value)) continue;
            used.Add(value);
            var why = Rules.Skip(lit);
            if (why == "") continue;
            if (why != null)
            {
                Report(rel, lit, why, value);
                if (why is "const" or "dictionary" or "default-param" or "ui-allowlisted") AddKey(value, module);
                continue;
            }
            edits.Add((lit.Span, $"L.T({lit.Token.Text})"));
            AddKey(value, module);
            wrapped++;
        }
        else if (node is InterpolatedStringExpressionSyntax interp)
        {
            var raw = interp.Contents.OfType<InterpolatedStringTextSyntax>().Select(t => t.TextToken.ValueText);
            if (!raw.Any(Jp.Has)) continue;
            var why = Rules.Skip(interp) ?? (interp.Contents.OfType<InterpolationSyntax>().Any(i => i.DescendantTokens().Any(t => t.IsKind(SyntaxKind.StringLiteralToken) && Jp.Has(t.ValueText))) ? "nested" : null);
            if (why == "") continue;
            if (why != null) { Report(rel, interp, why, interp.ToString()); continue; }
            var template = new StringBuilder();
            var argsList = new List<string>();
            foreach (var part in interp.Contents)
            {
                if (part is InterpolatedStringTextSyntax t) template.Append(t.TextToken.ValueText.Replace("{", "{{").Replace("}", "}}"));
                else if (part is InterpolationSyntax i)
                {
                    template.Append('{').Append(argsList.Count);
                    if (i.AlignmentClause != null) template.Append(i.AlignmentClause.ToString());
                    if (i.FormatClause != null) template.Append(i.FormatClause.ToString());
                    template.Append('}');
                    argsList.Add(i.Expression.ToString());
                }
            }
            var key = template.ToString();
            edits.Add((interp.Span, $"L.F({SymbolDisplay.FormatLiteral(key, true)}, {string.Join(", ", argsList)})"));
            AddKey(key, module);
            templated++;
        }
    }
    if (edits.Count == 0) continue;
    files++;
    if (dry) continue;
    var sb = new StringBuilder(text);
    foreach (var (span, repl) in edits.OrderByDescending(e => e.Span.Start))
        sb.Remove(span.Start, span.Length).Insert(span.Start, repl);
    var output = Encoding.UTF8.GetBytes(sb.ToString());
    File.WriteAllBytes(path, bom ? new byte[] { 0xEF, 0xBB, 0xBF }.Concat(output).ToArray() : output);
}

var before = table.Rows.Count;
table.Rows = table.Rows.Where(r => used.Contains(r[0])).ToList();
Console.WriteLine($"表の行 {before} → {table.Rows.Count}（使っていないキーを外した）");
if (!dry) Csv.Write(csvPath, table);
File.WriteAllLines(reportPath, new[] { "file\tline\treason\ttext" }.Concat(report.OrderBy(r => r, StringComparer.Ordinal)));
Console.WriteLine($"files {files}・包んだ {wrapped}・組み立て {templated}・包まない {report.Count}（{reportPath}）");
foreach (var g in report.GroupBy(r => r.Split('\t')[2]).OrderByDescending(g => g.Count())) Console.WriteLine($"  {g.Key} {g.Count()}");

void AddKey(string ja, string module)
{
    used.Add(ja);
    if (!keys.Add(ja)) return;
    var row = new string[table.Header.Count];
    row[0] = ja;
    row[1] = module;
    row[table.Header.IndexOf("ja")] = ja;
    table.Rows.Add(row);
}

void Report(string rel, SyntaxNode node, string why, string value)
{
    var line = node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
    report.Add($"{rel}\t{line}\t{why}\t{value.Replace("\t", " ").Replace("\n", "⏎").Replace("\r", "")}");
}

static class Jp
{
    static readonly Regex Re = new("[぀-ヿ㐀-鿿！-｠]");
    public static bool Has(string s) => Re.IsMatch(s);
}

static class Rules
{
    // 表示に使わない・式の形で包めない所。返す字は一覧の理由
    static readonly HashSet<string> NonDisplayCalls = new()
    {
        "Log", "LogWarning", "LogError", "LogException", "LogFormat", "LogWarningFormat", "LogErrorFormat", "Assert",
        "Mark", "Load", "LoadAll", "Q", "Query", "AddToClassList", "RemoveFromClassList", "EnableInClassList", "ClassListContains",
        "Value", "Contains", "StartsWith", "EndsWith", "IndexOf", "Replace", "Split", "Equals", "TryGetValue", "ContainsKey",
    };

    static readonly System.Text.RegularExpressions.Regex Allowlisted = new(@"\.ToString\(\s*""[^""]+""|new Button\s*\(|\.style\.\w+\s*=\s*-?[0-9]|:[NFCP#0][^}""]*\}");

    public static string Skip(ExpressionSyntax expr, bool chain = false)
    {
        if (expr.Ancestors().Any(a => a is AttributeSyntax)) return "attribute";
        // "字".Length のように字そのものを処理に使う所
        if (expr.Parent is MemberAccessExpressionSyntax ma && ma.Expression == expr) return "member";
        // UI の規約の検査が許可の指紋で通している直書き（数値の書式・new Button・寸法）を含む文は、書き換えると指紋が変わって止まる。手で直す
        var statement = expr.Ancestors().FirstOrDefault(a => a is StatementSyntax || a is MemberDeclarationSyntax)?.ToString() ?? "";
        // 包み済みの鍵の引数（L.T("設定") など）は許可の文に入っていても報告しない
        if (expr.Parent is ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "L" } } } } } && expr.Ancestors().OfType<ArgumentListSyntax>().First().Arguments.IndexOf(a => a.Expression == expr) == 0) return "";
        if (Allowlisted.IsMatch(statement)) return "ui-allowlisted";
        if (expr.Ancestors().OfType<FieldDeclarationSyntax>().Any(f => f.Modifiers.Any(SyntaxKind.ConstKeyword))
            || expr.Ancestors().OfType<LocalDeclarationStatementSyntax>().Any(l => l.Modifiers.Any(SyntaxKind.ConstKeyword))) return "const";
        if (expr.Parent is CaseSwitchLabelSyntax || expr.Parent is ConstantPatternSyntax || expr.Ancestors().Any(a => a is CasePatternSwitchLabelSyntax)) return "case";
        if (expr.Ancestors().Any(a => a is ParameterSyntax)) return "default-param";
        var field = expr.Ancestors().OfType<FieldDeclarationSyntax>().FirstOrDefault();
        var prop = expr.Ancestors().OfType<PropertyDeclarationSyntax>().FirstOrDefault(p => p.Initializer != null && p.Initializer.Span.Contains(expr.Span));
        if (expr.Ancestors().OfType<InitializerExpressionSyntax>().Any(i => i.IsKind(SyntaxKind.ComplexElementInitializerExpression))) return "dictionary";
        if (expr.Parent is BinaryExpressionSyntax b)
        {
            if (b.IsKind(SyntaxKind.EqualsExpression) || b.IsKind(SyntaxKind.NotEqualsExpression)) return "compare";
            if (b.IsKind(SyntaxKind.AddExpression) && !chain) return "concat";
        }
        if (expr.Parent is AssignmentExpressionSyntax asg && asg.Left is IdentifierNameSyntax id && id.Identifier.Text == "name") return "name";
        if (expr.Parent is AssignmentExpressionSyntax asg2 && asg2.IsKind(SyntaxKind.AddAssignmentExpression)) return "concat";
        if (expr.Ancestors().OfType<ObjectCreationExpressionSyntax>().FirstOrDefault()?.Type.ToString().EndsWith("Exception") == true) return "exception";
        // new Person(key, 名前, …) の名前
        var creation = expr.Ancestors().OfType<ObjectCreationExpressionSyntax>().FirstOrDefault();
        if (creation?.Type.ToString() == "Person" && creation.ArgumentList?.Arguments.Count > 1 && creation.ArgumentList.Arguments[1].Expression == expr) return "";
        var call = expr.Ancestors().OfType<InvocationExpressionSyntax>().FirstOrDefault(i => i.ArgumentList.Span.Contains(expr.Span));
        if (call != null)
        {
            var name = call.Expression switch
            {
                MemberAccessExpressionSyntax m => m.Name.Identifier.Text,
                IdentifierNameSyntax n => n.Identifier.Text,
                _ => "",
            };
            // 包み済み（L.T など）と人の名前（PersonNames.Show・ローマ字の表で読む）は黙って飛ばす
            if (call.Expression is MemberAccessExpressionSyntax lm && lm.Expression.ToString() == "PersonNames") return "";
            if (call.Expression is MemberAccessExpressionSyntax lk && lk.Expression.ToString() == "L")
            {
                // キーの引数（第 1 と、T(原文, 文脈)・FC の第 2）は飛ばす。値の引数（L.F の {0} に入る字）は包む
                var argsL = call.ArgumentList.Arguments;
                var at = argsL.IndexOf(a => a.Span.Contains(expr.Span));
                var keyArg = at == 0 || (at == 1 && (lk.Name.Identifier.Text == "FC" || (lk.Name.Identifier.Text == "T" && argsL.Count == 2)));
                if (keyArg) return "";
                return null;
            }
            if (NonDisplayCalls.Contains(name)) return "call:" + name;
            if (name == "Format" || name == "Concat" || name == "Join") return "format:" + name;
        }
        if (expr.Ancestors().OfType<ElementAccessExpressionSyntax>().Any(e => e.ArgumentList.Span.Contains(expr.Span))) return "index";
        return null;
    }
}

sealed class Table
{
    public List<string> Header = new();
    public List<string[]> Rows = new();
}

static class Csv
{
    public static Table Read(string path)
    {
        var all = Parse(File.ReadAllText(path, Encoding.UTF8));
        return new Table { Header = all[0], Rows = all.Skip(1).Where(r => r.Count > 0 && r[0] != "").Select(r => r.ToArray()).ToList() };
    }

    public static void Write(string path, Table t)
    {
        var sb = new StringBuilder();
        sb.Append(string.Join(",", t.Header.Select(Quote))).Append('\n');
        foreach (var r in t.Rows) sb.Append(string.Join(",", Enumerable.Range(0, t.Header.Count).Select(i => Quote(i < r.Length ? r[i] ?? "" : "")))).Append('\n');
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    static string Quote(string s) => s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    static List<List<string>> Parse(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else cell.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { row.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\n' || c == '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(cell.ToString()); cell.Clear(); rows.Add(row); row = new List<string>();
            }
            else cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row); }
        return rows;
    }
}

static class Chain
{
    // a + "字" + b の足し算を左から並べる。字の無い足し算（数の足し算かもしれない）はほどかずに 1 つの値として扱う
    public static List<ExpressionSyntax> Flatten(BinaryExpressionSyntax add)
    {
        var list = new List<ExpressionSyntax>();
        Walk(add, list);
        return list;
    }

    static bool HasString(ExpressionSyntax e) => e is LiteralExpressionSyntax l && l.IsKind(SyntaxKind.StringLiteralExpression)
        || e is InterpolatedStringExpressionSyntax
        || e is BinaryExpressionSyntax b && b.IsKind(SyntaxKind.AddExpression) && (HasString(b.Left) || HasString(b.Right));

    static void Walk(ExpressionSyntax e, List<ExpressionSyntax> list)
    {
        if (e is ParenthesizedExpressionSyntax p && p.Expression is BinaryExpressionSyntax pb && pb.IsKind(SyntaxKind.AddExpression) && HasString(pb)) { Walk(pb, list); return; }
        if (e is BinaryExpressionSyntax b && b.IsKind(SyntaxKind.AddExpression) && HasString(b))
        {
            Walk(b.Left, list);
            Walk(b.Right, list);
            return;
        }
        list.Add(e);
    }
}
