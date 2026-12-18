using System.Globalization;
using System.Text.RegularExpressions;

namespace GZCTF.Services.Scoring;

public sealed record FormulaError(string Message, int StartPos, int Length);

public sealed record FormulaComponentStats(
    string Key,
    string Name,
    decimal MaxRaw,
    decimal MinRaw,
    decimal AvgRaw,
    decimal FullScore);

public sealed record FormulaEvalContext(
    IReadOnlyDictionary<string, decimal> RawByKey,
    IReadOnlyDictionary<string, FormulaComponentStats> StatsByKey,
    int SolvedCount);

public sealed record FormulaEvalOutcome(
    decimal Value,
    bool Overflowed,
    bool DivisionByZeroOccurred);

public sealed class FormulaParseResult
{
    public bool IsValid => Errors.Count == 0 && Formula is not null;
    public CompiledScoreFormula? Formula { get; init; }
    public IReadOnlyList<FormulaError> Errors { get; init; } = [];
    public IReadOnlySet<string> ReferencedKeys { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
}

public sealed class CompiledScoreFormula
{
    private readonly ScoreFormulaEngine.ExprNode _root;

    internal CompiledScoreFormula(
        string source,
        ScoreFormulaEngine.ExprNode root,
        IReadOnlySet<string> referencedKeys,
        bool usesGlobalStats,
        bool usesSolvedCount)
    {
        Source = source;
        _root = root;
        ReferencedKeys = referencedKeys;
        UsesGlobalStats = usesGlobalStats;
        UsesSolvedCount = usesSolvedCount;
    }

    public string Source { get; }
    public IReadOnlySet<string> ReferencedKeys { get; }
    public bool UsesGlobalStats { get; }
    public bool UsesSolvedCount { get; }

    public FormulaEvalOutcome Evaluate(FormulaEvalContext ctx)
    {
        var state = new ScoreFormulaEngine.EvalState();
        try
        {
            var val = _root.EvalNumber(ctx, state);
            return new FormulaEvalOutcome(val, state.Overflowed, state.DivisionByZeroOccurred);
        }
        catch (OverflowException)
        {
            return new FormulaEvalOutcome(0m, true, state.DivisionByZeroOccurred);
        }
    }
}

public static partial class ScoreFormulaEngine
{
    public const int MaxExpressionLength = 2000;
    public const int MaxTokens = 256;
    public const int MaxAstDepth = 32;
    public const int MaxAstNodes = 256;
    public const int MaxFunctionArgs = 16;

    [GeneratedRegex("^[a-z][a-z0-9_]{0,31}$")]
    public static partial Regex ValidKeyRegex();

    public static readonly IReadOnlySet<string> ReservedKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "if", "and", "or", "not",
        "div", "mod", "round", "floor", "ceil", "abs",
        "min", "max", "clamp", "sum", "avg",
        "raw", "max_raw", "min_raw", "avg_raw", "full", "solved",
        "true", "false"
    };

    public static bool IsValidFormulaKey(string? key) =>
        !string.IsNullOrWhiteSpace(key) &&
        ValidKeyRegex().IsMatch(key) &&
        !ReservedKeywords.Contains(key);

    public static string NormalizeLegacyKey(string rawKey, ISet<string> existingKeys)
    {
        var lower = (rawKey ?? string.Empty).Trim().ToLowerInvariant();
        var chars = lower.Select(c => (c is >= 'a' and <= 'z') || (c is >= '0' and <= '9') || c == '_' ? c : '_').ToArray();
        var candidate = new string(chars).Trim('_');
        if (string.IsNullOrEmpty(candidate) || candidate[0] is not (>= 'a' and <= 'z'))
            candidate = $"item_{candidate}";
        if (candidate.Length > 32)
            candidate = candidate[..32];
        if (ReservedKeywords.Contains(candidate))
            candidate = $"item_{candidate}";
        if (candidate.Length > 32)
            candidate = candidate[..32];

        if (!existingKeys.Contains(candidate) && IsValidFormulaKey(candidate))
            return candidate;

        var idx = 1;
        while (true)
        {
            var suffix = $"_{idx++}";
            var prefix = candidate.Length + suffix.Length > 32
                ? candidate[..(32 - suffix.Length)]
                : candidate;
            var numbered = $"{prefix}{suffix}";
            if (!existingKeys.Contains(numbered) && IsValidFormulaKey(numbered))
                return numbered;
        }
    }

    public static FormulaParseResult Parse(string? source, IReadOnlySet<string>? validComponentKeys)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return new FormulaParseResult
            {
                Errors = [new FormulaError("公式不能为空", 0, 0)]
            };
        }

        if (source.Length > MaxExpressionLength)
        {
            return new FormulaParseResult
            {
                Errors = [new FormulaError($"公式长度不能超过 {MaxExpressionLength} 个字符", MaxExpressionLength, source.Length - MaxExpressionLength)]
            };
        }

        var trimmedLeading = source.TrimStart();
        if (trimmedLeading.StartsWith('='))
        {
            var eqPos = source.IndexOf('=');
            return new FormulaParseResult
            {
                Errors = [new FormulaError("请直接输入表达式，无需以 '=' 开头", eqPos, 1)]
            };
        }

        var lexErrors = new List<FormulaError>();
        var tokens = Tokenize(source, lexErrors);
        if (lexErrors.Count > 0)
        {
            return new FormulaParseResult { Errors = lexErrors };
        }

        if (tokens.Count - 1 > MaxTokens)
        {
            var tok = tokens[MaxTokens];
            return new FormulaParseResult
            {
                Errors = [new FormulaError($"公式过于复杂（Token 数超过上限 {MaxTokens}）", tok.Start, tok.Length)]
            };
        }

        var parser = new Parser(tokens, validComponentKeys);
        var root = parser.ParseRoot();
        if (parser.Errors.Count > 0 || root is null)
        {
            return new FormulaParseResult
            {
                Errors = parser.Errors.Count > 0 ? parser.Errors : [new FormulaError("公式解析失败", 0, source.Length)],
                ReferencedKeys = parser.ReferencedKeys
            };
        }

        if (root.ValueType != ExprValueType.Number)
        {
            return new FormulaParseResult
            {
                Errors = [new FormulaError("总分公式的结果必须是数值，不能是布尔条件表达式（请用 IF 包裹）", root.Start, root.Length)],
                ReferencedKeys = parser.ReferencedKeys
            };
        }

        return new FormulaParseResult
        {
            Formula = new CompiledScoreFormula(source, root, parser.ReferencedKeys, parser.UsesGlobalStats, parser.UsesSolvedCount),
            ReferencedKeys = parser.ReferencedKeys
        };
    }

    internal enum ExprValueType
    {
        Number,
        Bool
    }

    private enum TokenKind
    {
        Number,
        Identifier,
        Plus,
        Minus,
        Star,
        Slash,
        Percent,
        LParen,
        RParen,
        Comma,
        Gt,
        Ge,
        Lt,
        Le,
        Eq,
        Ne,
        Eof
    }

    private readonly record struct Token(TokenKind Kind, string Text, int Start, int Length, decimal NumberValue = 0m);

    private static List<Token> Tokenize(string src, List<FormulaError> errors)
    {
        var tokens = new List<Token>();
        var i = 0;
        var n = src.Length;

        while (i < n)
        {
            var c = src[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }

            if (c is >= '0' and <= '9')
            {
                var start = i;
                var dotCount = 0;
                while (i < n && ((src[i] is >= '0' and <= '9') || src[i] == '.'))
                {
                    if (src[i] == '.') dotCount++;
                    i++;
                }

                // Reject scientific notation or trailing identifier glued to number (e.g. 0day or 1e5)
                if (i < n && (char.IsLetter(src[i]) || src[i] == '_'))
                {
                    var badEnd = i;
                    while (badEnd < n && (char.IsLetterOrDigit(src[badEnd]) || src[badEnd] == '_'))
                        badEnd++;
                    errors.Add(new FormulaError($"非法的数字或变量名 '{src[start..badEnd]}'（变量名不能以数字开头）", start, badEnd - start));
                    i = badEnd;
                    continue;
                }

                var text = src[start..i];
                if (dotCount > 1 || text.EndsWith('.') ||
                    !decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var val))
                {
                    errors.Add(new FormulaError($"非法的数字字面量 '{text}'", start, text.Length));
                    continue;
                }

                tokens.Add(new Token(TokenKind.Number, text, start, text.Length, val));
                continue;
            }

            if (c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or '_')
            {
                var start = i;
                while (i < n && (src[i] is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_'))
                    i++;
                var text = src[start..i];
                tokens.Add(new Token(TokenKind.Identifier, text, start, text.Length));
                continue;
            }

            switch (c)
            {
                case '+':
                    tokens.Add(new Token(TokenKind.Plus, "+", i, 1));
                    i++;
                    break;
                case '-':
                    tokens.Add(new Token(TokenKind.Minus, "-", i, 1));
                    i++;
                    break;
                case '*':
                    tokens.Add(new Token(TokenKind.Star, "*", i, 1));
                    i++;
                    break;
                case '/':
                    tokens.Add(new Token(TokenKind.Slash, "/", i, 1));
                    i++;
                    break;
                case '%':
                    tokens.Add(new Token(TokenKind.Percent, "%", i, 1));
                    i++;
                    break;
                case '(':
                    tokens.Add(new Token(TokenKind.LParen, "(", i, 1));
                    i++;
                    break;
                case ')':
                    tokens.Add(new Token(TokenKind.RParen, ")", i, 1));
                    i++;
                    break;
                case ',':
                    tokens.Add(new Token(TokenKind.Comma, ",", i, 1));
                    i++;
                    break;
                case '>':
                    if (i + 1 < n && src[i + 1] == '=')
                    {
                        tokens.Add(new Token(TokenKind.Ge, ">=", i, 2));
                        i += 2;
                    }
                    else
                    {
                        tokens.Add(new Token(TokenKind.Gt, ">", i, 1));
                        i++;
                    }
                    break;
                case '<':
                    if (i + 1 < n && src[i + 1] == '=')
                    {
                        tokens.Add(new Token(TokenKind.Le, "<=", i, 2));
                        i += 2;
                    }
                    else if (i + 1 < n && src[i + 1] == '>')
                    {
                        tokens.Add(new Token(TokenKind.Ne, "<>", i, 2));
                        i += 2;
                    }
                    else
                    {
                        tokens.Add(new Token(TokenKind.Lt, "<", i, 1));
                        i++;
                    }
                    break;
                case '=':
                    if (i + 1 < n && src[i + 1] == '=')
                    {
                        tokens.Add(new Token(TokenKind.Eq, "==", i, 2));
                        i += 2;
                    }
                    else
                    {
                        tokens.Add(new Token(TokenKind.Eq, "=", i, 1));
                        i++;
                    }
                    break;
                case '!':
                    if (i + 1 < n && src[i + 1] == '=')
                    {
                        tokens.Add(new Token(TokenKind.Ne, "!=", i, 2));
                        i += 2;
                    }
                    else
                    {
                        errors.Add(new FormulaError("不支持单独的 '!' 运算符，请使用 NOT(...) 或 '!='", i, 1));
                        i++;
                    }
                    break;
                default:
                    errors.Add(new FormulaError($"无法识别的字符 '{c}'", i, 1));
                    i++;
                    break;
            }
        }

        tokens.Add(new Token(TokenKind.Eof, string.Empty, n, 0));
        return tokens;
    }

    internal sealed class EvalState
    {
        public bool Overflowed { get; set; }
        public bool DivisionByZeroOccurred { get; set; }
    }

    internal abstract class ExprNode(ExprValueType valueType, int start, int length)
    {
        public ExprValueType ValueType { get; } = valueType;
        public int Start { get; } = start;
        public int Length { get; } = length;

        public virtual decimal EvalNumber(FormulaEvalContext ctx, EvalState state) =>
            throw new InvalidOperationException("Expression is not numeric");

        public virtual bool EvalBool(FormulaEvalContext ctx, EvalState state) =>
            throw new InvalidOperationException("Expression is not boolean");
    }

    private sealed class NumberLiteralNode(decimal value, int start, int length)
        : ExprNode(ExprValueType.Number, start, length)
    {
        public decimal Value { get; } = value;
        public override decimal EvalNumber(FormulaEvalContext ctx, EvalState state) => Value;
    }

    private sealed class BoolLiteralNode(bool value, int start, int length)
        : ExprNode(ExprValueType.Bool, start, length)
    {
        public override bool EvalBool(FormulaEvalContext ctx, EvalState state) => value;
    }

    private sealed class RawVarNode(string key, int start, int length)
        : ExprNode(ExprValueType.Number, start, length)
    {
        public override decimal EvalNumber(FormulaEvalContext ctx, EvalState state) =>
            ctx.RawByKey.GetValueOrDefault(key, 0m);
    }

    private enum StatAccessorKind
    {
        MaxRaw,
        MinRaw,
        AvgRaw,
        Full
    }

    private sealed class StatAccessorNode(StatAccessorKind kind, string key, int start, int length)
        : ExprNode(ExprValueType.Number, start, length)
    {
        public override decimal EvalNumber(FormulaEvalContext ctx, EvalState state)
        {
            if (!ctx.StatsByKey.TryGetValue(key, out var stats))
                return 0m;
            return kind switch
            {
                StatAccessorKind.MaxRaw => stats.MaxRaw,
                StatAccessorKind.MinRaw => stats.MinRaw,
                StatAccessorKind.AvgRaw => stats.AvgRaw,
                StatAccessorKind.Full => stats.FullScore,
                _ => 0m
            };
        }
    }

    private sealed class SolvedCountNode(int start, int length)
        : ExprNode(ExprValueType.Number, start, length)
    {
        public override decimal EvalNumber(FormulaEvalContext ctx, EvalState state) => ctx.SolvedCount;
    }

    private sealed class UnaryNode(TokenKind op, ExprNode operand, int start, int length)
        : ExprNode(ExprValueType.Number, start, length)
    {
        public override decimal EvalNumber(FormulaEvalContext ctx, EvalState state)
        {
            var v = operand.EvalNumber(ctx, state);
            return op == TokenKind.Minus ? checked(-v) : v;
        }
    }

    private sealed class PercentNode(ExprNode operand, int start, int length)
        : ExprNode(ExprValueType.Number, start, length)
    {
        public override decimal EvalNumber(FormulaEvalContext ctx, EvalState state) =>
            checked(operand.EvalNumber(ctx, state) / 100m);
    }

    private sealed class BinaryArithNode(TokenKind op, ExprNode left, ExprNode right, int start, int length)
        : ExprNode(ExprValueType.Number, start, length)
    {
        public override decimal EvalNumber(FormulaEvalContext ctx, EvalState state)
        {
            var l = left.EvalNumber(ctx, state);
            var r = right.EvalNumber(ctx, state);
            switch (op)
            {
                case TokenKind.Plus:
                    return checked(l + r);
                case TokenKind.Minus:
                    return checked(l - r);
                case TokenKind.Star:
                    return checked(l * r);
                case TokenKind.Slash:
                    if (r == 0m)
                    {
                        state.DivisionByZeroOccurred = true;
                        return 0m;
                    }
                    return checked(l / r);
                default:
                    return 0m;
            }
        }
    }

    private sealed class ComparisonNode(TokenKind op, ExprNode left, ExprNode right, int start, int length)
        : ExprNode(ExprValueType.Bool, start, length)
    {
        public override bool EvalBool(FormulaEvalContext ctx, EvalState state)
        {
            var l = left.EvalNumber(ctx, state);
            var r = right.EvalNumber(ctx, state);
            return op switch
            {
                TokenKind.Gt => l > r,
                TokenKind.Ge => l >= r,
                TokenKind.Lt => l < r,
                TokenKind.Le => l <= r,
                TokenKind.Eq => l == r,
                TokenKind.Ne => l != r,
                _ => false
            };
        }
    }

    private sealed class LogicalNode(string name, List<ExprNode> args, int start, int length)
        : ExprNode(ExprValueType.Bool, start, length)
    {
        public override bool EvalBool(FormulaEvalContext ctx, EvalState state)
        {
            switch (name)
            {
                case "and":
                    foreach (var arg in args)
                    {
                        if (!arg.EvalBool(ctx, state))
                            return false; // short-circuit
                    }
                    return true;
                case "or":
                    foreach (var arg in args)
                    {
                        if (arg.EvalBool(ctx, state))
                            return true; // short-circuit
                    }
                    return false;
                case "not":
                    return !args[0].EvalBool(ctx, state);
                default:
                    return false;
            }
        }
    }

    private sealed class IfNode(ExprNode cond, ExprNode thenBranch, ExprNode elseBranch, int start, int length)
        : ExprNode(thenBranch.ValueType, start, length)
    {
        public override decimal EvalNumber(FormulaEvalContext ctx, EvalState state) =>
            cond.EvalBool(ctx, state)
                ? thenBranch.EvalNumber(ctx, state)
                : elseBranch.EvalNumber(ctx, state);

        public override bool EvalBool(FormulaEvalContext ctx, EvalState state) =>
            cond.EvalBool(ctx, state)
                ? thenBranch.EvalBool(ctx, state)
                : elseBranch.EvalBool(ctx, state);
    }

    private sealed class MathFuncNode(string name, List<ExprNode> args, int staticDigits, int start, int length)
        : ExprNode(ExprValueType.Number, start, length)
    {
        public override decimal EvalNumber(FormulaEvalContext ctx, EvalState state)
        {
            switch (name)
            {
                case "div":
                {
                    var a = args[0].EvalNumber(ctx, state);
                    var b = args[1].EvalNumber(ctx, state);
                    if (b == 0m)
                    {
                        state.DivisionByZeroOccurred = true;
                        return args.Count == 3 ? args[2].EvalNumber(ctx, state) : 0m;
                    }
                    return checked(a / b);
                }
                case "mod":
                {
                    var a = args[0].EvalNumber(ctx, state);
                    var b = args[1].EvalNumber(ctx, state);
                    if (b == 0m)
                    {
                        state.DivisionByZeroOccurred = true;
                        return 0m;
                    }
                    return checked(a % b);
                }
                case "round":
                    return ScoreboardScoringEngine.RoundScore(args[0].EvalNumber(ctx, state), staticDigits);
                case "floor":
                    return Math.Floor(args[0].EvalNumber(ctx, state));
                case "ceil":
                    return Math.Ceiling(args[0].EvalNumber(ctx, state));
                case "abs":
                    return checked(Math.Abs(args[0].EvalNumber(ctx, state)));
                case "min":
                {
                    var m = args[0].EvalNumber(ctx, state);
                    for (var i = 1; i < args.Count; i++)
                    {
                        var v = args[i].EvalNumber(ctx, state);
                        if (v < m) m = v;
                    }
                    return m;
                }
                case "max":
                {
                    var m = args[0].EvalNumber(ctx, state);
                    for (var i = 1; i < args.Count; i++)
                    {
                        var v = args[i].EvalNumber(ctx, state);
                        if (v > m) m = v;
                    }
                    return m;
                }
                case "clamp":
                {
                    var x = args[0].EvalNumber(ctx, state);
                    var lo = args[1].EvalNumber(ctx, state);
                    var hi = args[2].EvalNumber(ctx, state);
                    // Safe bounds when lo > hi (e.g. CLAMP(ctf, 10, MAX_RAW(ctf)) when MAX_RAW == 0)
                    var actualLo = lo <= hi ? lo : hi;
                    var actualHi = lo <= hi ? hi : lo;
                    return Math.Clamp(x, actualLo, actualHi);
                }
                case "sum":
                {
                    decimal total = 0m;
                    foreach (var arg in args)
                        total = checked(total + arg.EvalNumber(ctx, state));
                    return total;
                }
                case "avg":
                {
                    decimal total = 0m;
                    foreach (var arg in args)
                        total = checked(total + arg.EvalNumber(ctx, state));
                    return checked(total / args.Count);
                }
                default:
                    return 0m;
            }
        }
    }

    private sealed class Parser(List<Token> tokens, IReadOnlySet<string>? validComponentKeys)
    {
        private int _pos;
        private int _depth;
        private int _nodeCount;

        public List<FormulaError> Errors { get; } = [];
        public HashSet<string> ReferencedKeys { get; } = new(StringComparer.OrdinalIgnoreCase);
        public bool UsesGlobalStats { get; private set; }
        public bool UsesSolvedCount { get; private set; }

        private Token Current => tokens[_pos];
        private Token Peek(int offset = 1) => _pos + offset < tokens.Count ? tokens[_pos + offset] : tokens[^1];

        private Token Advance()
        {
            var t = Current;
            if (_pos < tokens.Count - 1)
                _pos++;
            return t;
        }

        private void AddError(string msg, Token tok)
        {
            if (Errors.Count < 8)
                Errors.Add(new FormulaError(msg, tok.Start, Math.Max(1, tok.Length)));
        }

        private T? TrackNode<T>(T node) where T : ExprNode
        {
            _nodeCount++;
            if (_nodeCount > MaxAstNodes)
            {
                AddError($"公式节点数超过上限 {MaxAstNodes}", new Token(TokenKind.Eof, string.Empty, node.Start, node.Length));
                return null;
            }
            return node;
        }

        public ExprNode? ParseRoot()
        {
            var expr = ParseComparison();
            if (Errors.Count == 0 && Current.Kind != TokenKind.Eof)
            {
                AddError($"意外的多余内容 '{Current.Text}'", Current);
                return null;
            }
            return expr;
        }

        private ExprNode? ParseComparison()
        {
            if (!EnterDepth()) return null;
            try
            {
                var left = ParseAdditive();
                if (left is null) return null;

                if (Current.Kind is TokenKind.Gt or TokenKind.Ge or TokenKind.Lt or TokenKind.Le or TokenKind.Eq or TokenKind.Ne)
                {
                    var op = Advance();
                    var right = ParseAdditive();
                    if (right is null) return null;

                    if (left.ValueType != ExprValueType.Number || right.ValueType != ExprValueType.Number)
                    {
                        AddError($"比较运算符 '{op.Text}' 两侧必须是数值表达式", op);
                        return null;
                    }

                    if (Current.Kind is TokenKind.Gt or TokenKind.Ge or TokenKind.Lt or TokenKind.Le or TokenKind.Eq or TokenKind.Ne)
                    {
                        AddError("不支持连续链式比较（如 a < b < c），请改用 AND(a < b, b < c)", Current);
                        return null;
                    }

                    var end = right.Start + right.Length;
                    return TrackNode(new ComparisonNode(op.Kind, left, right, left.Start, end - left.Start));
                }

                return left;
            }
            finally
            {
                _depth--;
            }
        }

        private ExprNode? ParseAdditive()
        {
            if (!EnterDepth()) return null;
            try
            {
                var left = ParseMultiplicative();
                if (left is null) return null;

                while (Current.Kind is TokenKind.Plus or TokenKind.Minus)
                {
                    var op = Advance();
                    var right = ParseMultiplicative();
                    if (right is null) return null;

                    if (left.ValueType != ExprValueType.Number || right.ValueType != ExprValueType.Number)
                    {
                        AddError($"运算符 '{op.Text}' 两侧必须是数值表达式", op);
                        return null;
                    }

                    var end = right.Start + right.Length;
                    left = TrackNode(new BinaryArithNode(op.Kind, left, right, left.Start, end - left.Start));
                    if (left is null) return null;
                }

                return left;
            }
            finally
            {
                _depth--;
            }
        }

        private ExprNode? ParseMultiplicative()
        {
            if (!EnterDepth()) return null;
            try
            {
                var left = ParseUnary();
                if (left is null) return null;

                while (Current.Kind is TokenKind.Star or TokenKind.Slash)
                {
                    var op = Advance();
                    var right = ParseUnary();
                    if (right is null) return null;

                    if (left.ValueType != ExprValueType.Number || right.ValueType != ExprValueType.Number)
                    {
                        AddError($"运算符 '{op.Text}' 两侧必须是数值表达式", op);
                        return null;
                    }

                    var end = right.Start + right.Length;
                    left = TrackNode(new BinaryArithNode(op.Kind, left, right, left.Start, end - left.Start));
                    if (left is null) return null;
                }

                return left;
            }
            finally
            {
                _depth--;
            }
        }

        // Unary -> ('+' | '-') Unary | Postfix
        // Ensures -20% parses as -(20%) = -0.2m (matches Excel)
        private ExprNode? ParseUnary()
        {
            if (!EnterDepth()) return null;
            try
            {
                if (Current.Kind is TokenKind.Plus or TokenKind.Minus)
                {
                    var op = Advance();
                    var operand = ParseUnary();
                    if (operand is null) return null;
                    if (operand.ValueType != ExprValueType.Number)
                    {
                        AddError($"一元运算符 '{op.Text}' 仅支持数值表达式", op);
                        return null;
                    }
                    var end = operand.Start + operand.Length;
                    return TrackNode(new UnaryNode(op.Kind, operand, op.Start, end - op.Start));
                }

                return ParsePostfix();
            }
            finally
            {
                _depth--;
            }
        }

        // Postfix -> Primary ('%')*
        private ExprNode? ParsePostfix()
        {
            if (!EnterDepth()) return null;
            try
            {
                var expr = ParsePrimary();
                if (expr is null) return null;

                while (Current.Kind == TokenKind.Percent)
                {
                    var pct = Advance();
                    if (expr.ValueType != ExprValueType.Number)
                    {
                        AddError("百分号 '%' 只能作用于数值表达式", pct);
                        return null;
                    }
                    var end = pct.Start + pct.Length;
                    expr = TrackNode(new PercentNode(expr, expr.Start, end - expr.Start));
                    if (expr is null) return null;

                    if (Current.Kind is TokenKind.Number or TokenKind.Identifier or TokenKind.LParen)
                    {
                        AddError("百分号 '%' 是百分比后缀（如 20% = 0.2），如需取模请使用 MOD(a, b)", pct);
                        return null;
                    }
                }

                return expr;
            }
            finally
            {
                _depth--;
            }
        }

        private ExprNode? ParsePrimary()
        {
            if (!EnterDepth()) return null;
            try
            {
                if (Current.Kind == TokenKind.Number)
                {
                    var t = Advance();
                    return TrackNode(new NumberLiteralNode(t.NumberValue, t.Start, t.Length));
                }

                if (Current.Kind == TokenKind.LParen)
                {
                    var open = Advance();
                    var inner = ParseComparison();
                    if (inner is null) return null;
                    if (Current.Kind != TokenKind.RParen)
                    {
                        AddError("缺少右括号 ')'", Current.Kind == TokenKind.Eof ? open : Current);
                        return null;
                    }
                    Advance();
                    return inner;
                }

                if (Current.Kind == TokenKind.Identifier)
                {
                    if (Peek().Kind == TokenKind.LParen)
                        return ParseFunctionCall();

                    var id = Advance();
                    var lower = id.Text.ToLowerInvariant();
                    if (lower == "true")
                        return TrackNode(new BoolLiteralNode(true, id.Start, id.Length));
                    if (lower == "false")
                        return TrackNode(new BoolLiteralNode(false, id.Start, id.Length));
                    if (ReservedKeywords.Contains(lower))
                    {
                        AddError($"'{id.Text}' 是内置函数或保留字，请按函数形式调用（如 {id.Text.ToUpperInvariant()}(...)）", id);
                        return null;
                    }

                    var resolvedKey = ResolveComponentKey(id);
                    if (resolvedKey is null) return null;
                    ReferencedKeys.Add(resolvedKey);
                    return TrackNode(new RawVarNode(resolvedKey, id.Start, id.Length));
                }

                if (Current.Kind == TokenKind.Percent)
                {
                    AddError("百分号 '%' 只能作为数值后缀（如 20%）；如需取模请使用 MOD(a, b)", Current);
                    return null;
                }

                AddError(Current.Kind == TokenKind.Eof ? "表达式不完整，缺少操作数" : $"意外的符号 '{Current.Text}'", Current);
                return null;
            }
            finally
            {
                _depth--;
            }
        }

        private ExprNode? ParseFunctionCall()
        {
            var nameTok = Advance();
            var funcName = nameTok.Text.ToLowerInvariant();
            Advance(); // consume '('

            // Special static-key accessor functions: RAW / MAX_RAW / MIN_RAW / AVG_RAW / FULL
            if (funcName is "raw" or "max_raw" or "min_raw" or "avg_raw" or "full")
            {
                if (Current.Kind != TokenKind.Identifier)
                {
                    AddError($"{nameTok.Text.ToUpperInvariant()}(...) 参数必须是单个评分项变量名（Key）", Current);
                    return null;
                }

                var keyTok = Advance();
                if (Current.Kind != TokenKind.RParen)
                {
                    AddError($"{nameTok.Text.ToUpperInvariant()}(...) 只接受 1 个评分项变量名参数", Current);
                    return null;
                }
                var closeTok = Advance();

                var resolvedKey = ResolveComponentKey(keyTok);
                if (resolvedKey is null) return null;

                ReferencedKeys.Add(resolvedKey);
                var spanLen = closeTok.Start + closeTok.Length - nameTok.Start;

                if (funcName == "raw")
                    return TrackNode(new RawVarNode(resolvedKey, nameTok.Start, spanLen));

                UsesGlobalStats = true;
                var kind = funcName switch
                {
                    "max_raw" => StatAccessorKind.MaxRaw,
                    "min_raw" => StatAccessorKind.MinRaw,
                    "avg_raw" => StatAccessorKind.AvgRaw,
                    "full" => StatAccessorKind.Full,
                    _ => StatAccessorKind.MaxRaw
                };
                return TrackNode(new StatAccessorNode(kind, resolvedKey, nameTok.Start, spanLen));
            }

            // Special 0-arg accessor: SOLVED()
            if (funcName == "solved")
            {
                if (Current.Kind != TokenKind.RParen)
                {
                    AddError("SOLVED() 不接受参数", Current);
                    return null;
                }
                var closeTok = Advance();
                UsesSolvedCount = true;
                return TrackNode(new SolvedCountNode(nameTok.Start, closeTok.Start + closeTok.Length - nameTok.Start));
            }

            // Parse general argument list
            var args = new List<ExprNode>();
            if (Current.Kind != TokenKind.RParen)
            {
                while (true)
                {
                    if (args.Count >= MaxFunctionArgs)
                    {
                        AddError($"函数 {nameTok.Text.ToUpperInvariant()} 参数数量不能超过 {MaxFunctionArgs} 个", Current);
                        return null;
                    }
                    var arg = ParseComparison();
                    if (arg is null) return null;
                    args.Add(arg);

                    if (Current.Kind == TokenKind.Comma)
                    {
                        Advance();
                        continue;
                    }
                    break;
                }
            }

            if (Current.Kind != TokenKind.RParen)
            {
                AddError($"函数 {nameTok.Text.ToUpperInvariant()} 缺少右括号 ')'", Current);
                return null;
            }
            var endTok = Advance();
            var totalLen = endTok.Start + endTok.Length - nameTok.Start;

            switch (funcName)
            {
                case "if":
                    if (args.Count != 3)
                    {
                        AddError("IF(条件, 真值, 假值) 必须传入 3 个参数", nameTok);
                        return null;
                    }
                    if (args[0].ValueType != ExprValueType.Bool)
                    {
                        AddError("IF 的第 1 个参数必须是布尔条件表达式", new Token(TokenKind.Eof, "", args[0].Start, args[0].Length));
                        return null;
                    }
                    if (args[1].ValueType != args[2].ValueType)
                    {
                        AddError("IF 的真值分支与假值分支返回类型必须一致", nameTok);
                        return null;
                    }
                    return TrackNode(new IfNode(args[0], args[1], args[2], nameTok.Start, totalLen));

                case "and":
                case "or":
                    if (args.Count < 2)
                    {
                        AddError($"{funcName.ToUpperInvariant()}(...) 至少需要 2 个布尔条件参数", nameTok);
                        return null;
                    }
                    if (args.Any(a => a.ValueType != ExprValueType.Bool))
                    {
                        AddError($"{funcName.ToUpperInvariant()}(...) 的所有参数必须是布尔条件表达式", nameTok);
                        return null;
                    }
                    return TrackNode(new LogicalNode(funcName, args, nameTok.Start, totalLen));

                case "not":
                    if (args.Count != 1 || args[0].ValueType != ExprValueType.Bool)
                    {
                        AddError("NOT(条件) 必须传入 1 个布尔条件参数", nameTok);
                        return null;
                    }
                    return TrackNode(new LogicalNode(funcName, args, nameTok.Start, totalLen));

                case "div":
                    if (args.Count is < 2 or > 3 || args.Any(a => a.ValueType != ExprValueType.Number))
                    {
                        AddError("DIV(被除数, 除数[, 零值回退]) 需要 2 或 3 个数值参数", nameTok);
                        return null;
                    }
                    return TrackNode(new MathFuncNode(funcName, args, 0, nameTok.Start, totalLen));

                case "mod":
                    if (args.Count != 2 || args.Any(a => a.ValueType != ExprValueType.Number))
                    {
                        AddError("MOD(a, b) 必须传入 2 个数值参数", nameTok);
                        return null;
                    }
                    return TrackNode(new MathFuncNode(funcName, args, 0, nameTok.Start, totalLen));

                case "round":
                    if (args.Count != 2 || args[0].ValueType != ExprValueType.Number)
                    {
                        AddError("ROUND(数值, 小数位数) 必须传入 2 个数值参数", nameTok);
                        return null;
                    }
                    if (args[1] is not NumberLiteralNode digitsLit ||
                        digitsLit.Value != decimal.Truncate(digitsLit.Value) ||
                        digitsLit.Value < 0m || digitsLit.Value > 4m)
                    {
                        AddError("ROUND 的第 2 个参数必须是 0 到 4 之间的整数常量", new Token(TokenKind.Eof, "", args[1].Start, args[1].Length));
                        return null;
                    }
                    return TrackNode(new MathFuncNode(funcName, args, (int)digitsLit.Value, nameTok.Start, totalLen));

                case "floor":
                case "ceil":
                case "abs":
                    if (args.Count != 1 || args[0].ValueType != ExprValueType.Number)
                    {
                        AddError($"{funcName.ToUpperInvariant()}(x) 必须传入 1 个数值参数", nameTok);
                        return null;
                    }
                    return TrackNode(new MathFuncNode(funcName, args, 0, nameTok.Start, totalLen));

                case "clamp":
                    if (args.Count != 3 || args.Any(a => a.ValueType != ExprValueType.Number))
                    {
                        AddError("CLAMP(值, 下限, 上限) 必须传入 3 个数值参数", nameTok);
                        return null;
                    }
                    return TrackNode(new MathFuncNode(funcName, args, 0, nameTok.Start, totalLen));

                case "min":
                case "max":
                case "sum":
                case "avg":
                    if (args.Count < 1 || args.Any(a => a.ValueType != ExprValueType.Number))
                    {
                        AddError($"{funcName.ToUpperInvariant()}(...) 至少需要 1 个数值参数", nameTok);
                        return null;
                    }
                    return TrackNode(new MathFuncNode(funcName, args, 0, nameTok.Start, totalLen));

                default:
                    AddError($"不支持的函数 '{nameTok.Text}'", nameTok);
                    return null;
            }
        }

        private string? ResolveComponentKey(Token keyTok)
        {
            var lower = keyTok.Text.ToLowerInvariant();
            if (ReservedKeywords.Contains(lower))
            {
                AddError($"'{keyTok.Text}' 是保留关键字，不是有效的评分项变量名", keyTok);
                return null;
            }

            if (validComponentKeys is not null)
            {
                if (!validComponentKeys.Contains(lower))
                {
                    AddError($"未知或已归档的评分项变量 '{keyTok.Text}'", keyTok);
                    return null;
                }
            }

            return lower;
        }

        private bool EnterDepth()
        {
            _depth++;
            if (_depth > MaxAstDepth)
            {
                AddError($"公式嵌套深度超过上限 {MaxAstDepth}", Current);
                return false;
            }
            return true;
        }
    }
}
