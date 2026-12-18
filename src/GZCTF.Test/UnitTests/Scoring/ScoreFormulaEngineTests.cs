using System;
using System.Collections.Generic;
using System.Linq;
using GZCTF.Services.Scoring;
using Xunit;

namespace GZCTF.Test.UnitTests.Scoring;

public class ScoreFormulaEngineTests
{
    private static readonly IReadOnlySet<string> Keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "ctf", "roadshow", "zeroday"
    };

    private static FormulaEvalContext MakeCtx(
        decimal ctf = 185m,
        decimal roadshow = 86.75m,
        decimal zeroday = 112.5m,
        decimal maxCtf = 185m,
        decimal maxRoadshow = 95.5m,
        decimal maxZeroday = 112.5m,
        decimal minCtf = 0m,
        decimal avgCtf = 109.5m,
        decimal fullCtf = 500m,
        decimal fullRoadshow = 100m,
        int solvedCount = 55)
    {
        return new FormulaEvalContext(
            new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
            {
                ["ctf"] = ctf,
                ["roadshow"] = roadshow,
                ["zeroday"] = zeroday
            },
            new Dictionary<string, FormulaComponentStats>(StringComparer.OrdinalIgnoreCase)
            {
                ["ctf"] = new("ctf", "现场测评", maxCtf, minCtf, avgCtf, fullCtf),
                ["roadshow"] = new("roadshow", "答辩路演", maxRoadshow, 0m, 67.625m, fullRoadshow),
                ["zeroday"] = new("zeroday", "附加分", maxZeroday, 0m, 49.4375m, 0m)
            },
            solvedCount);
    }

    private static decimal EvalOk(string formula, FormulaEvalContext? ctx = null)
    {
        var parsed = ScoreFormulaEngine.Parse(formula, Keys);
        Assert.True(parsed.IsValid, string.Join("; ", parsed.Errors.Select(e => e.Message)));
        var res = parsed.Formula!.Evaluate(ctx ?? MakeCtx());
        Assert.False(res.Overflowed);
        return res.Value;
    }

    [Fact]
    public void ExactDecimal_NoFloatingPointDrift()
    {
        Assert.Equal(0.3m, EvalOk("0.1 + 0.2"));
        Assert.Equal(10m, EvalOk("DIV(1 * 30, 3)")); // multiply before divide stays exact!
        Assert.Equal(2.23m, EvalOk("ROUND(2.225, 2)")); // AwayFromZero, not ToEven
        Assert.Equal(-2.23m, EvalOk("ROUND(-2.225, 2)"));
    }

    [Fact]
    public void Ohctf20_30_50_MatchesCompositeExactDigits()
    {
        const string formula =
            "ROUND(DIV(MAX(ctf, 0) * 20, MAX_RAW(ctf)), 2) + " +
            "ROUND(DIV(MAX(roadshow, 0) * 30, MAX_RAW(roadshow)), 2) + " +
            "ROUND(DIV(MAX(zeroday, 0) * 50, MAX_RAW(zeroday)), 2)";

        // Tplus: 20.00 + 27.25 + 50.00 = 97.25
        Assert.Equal(97.25m, EvalOk(formula, MakeCtx(185m, 86.75m, 112.5m)));
        // Zephyr: 11.35 + 27.72 + 26.67 = 65.74
        Assert.Equal(65.74m, EvalOk(formula, MakeCtx(105m, 88.25m, 60m)));
        // test1: 16.00 + 30.00 + 11.22 = 57.22
        Assert.Equal(57.22m, EvalOk(formula, MakeCtx(148m, 95.5m, 25.25m)));
        // OC_Blind_Docker: 0
        Assert.Equal(0m, EvalOk(formula, MakeCtx(0m, 0m, 0m)));
    }

    [Theory]
    [InlineData("20%", "0.2")]
    [InlineData("-20%", "-0.2")]
    [InlineData("+20%", "0.2")]
    [InlineData("-(10 + 10)%", "-0.2")]
    [InlineData("100 * 20% + 50 * 30%", "35")]
    [InlineData("100%%", "0.01")]
    [InlineData("ctf * 20% + roadshow * 30%", "63.025")]
    public void PostfixPercent_AndUnaryPrecedence_MatchesExcel(string formula, string expected)
    {
        Assert.Equal(decimal.Parse(expected), EvalOk(formula));
    }

    [Fact]
    public void UnaryPlusMinus_AndOperatorPrecedence()
    {
        Assert.Equal(14m, EvalOk("2 + 3 * 4"));
        Assert.Equal(20m, EvalOk("(2 + 3) * 4"));
        Assert.Equal(-5m, EvalOk("-5"));
        Assert.Equal(5m, EvalOk("--5"));
        Assert.Equal(5m, EvalOk("+5"));
        Assert.Equal(-12m, EvalOk("-3 * 4"));
        Assert.Equal(12m, EvalOk("-3 * -4"));
    }

    [Fact]
    public void SafeDivision_AndMod_ZeroDenominatorReturnsZero()
    {
        var parsedSlash = ScoreFormulaEngine.Parse("ctf / 0", Keys);
        Assert.True(parsedSlash.IsValid);
        var outSlash = parsedSlash.Formula!.Evaluate(MakeCtx());
        Assert.Equal(0m, outSlash.Value);
        Assert.True(outSlash.DivisionByZeroOccurred);

        Assert.Equal(0m, EvalOk("DIV(ctf, 0)"));
        Assert.Equal(42m, EvalOk("DIV(ctf, 0, 42)"));
        Assert.Equal(1m, EvalOk("MOD(10, 3)"));
        Assert.Equal(0m, EvalOk("MOD(10, 0)"));
    }

    [Fact]
    public void Clamp_HandlesInvertedBoundsSafely()
    {
        // Normal bounds
        Assert.Equal(10m, EvalOk("CLAMP(5, 10, 20)"));
        Assert.Equal(15m, EvalOk("CLAMP(15, 10, 20)"));
        Assert.Equal(20m, EvalOk("CLAMP(25, 10, 20)"));

        // Inverted bounds (e.g. CLAMP(ctf, 10, MAX_RAW(ctf)) when MAX_RAW == 0)
        var zeroCtx = MakeCtx(ctf: 5m, maxCtf: 0m);
        Assert.Equal(5m, EvalOk("CLAMP(ctf, 10, MAX_RAW(ctf))", zeroCtx));
        Assert.Equal(10m, EvalOk("CLAMP(50, 10, 0)", zeroCtx));
        Assert.Equal(0m, EvalOk("CLAMP(-5, 10, 0)", zeroCtx));
    }

    [Fact]
    public void MathAndAggregateFunctions()
    {
        Assert.Equal(3m, EvalOk("FLOOR(3.99)"));
        Assert.Equal(4m, EvalOk("CEIL(3.01)"));
        Assert.Equal(12.5m, EvalOk("ABS(-12.5)"));
        Assert.Equal(10m, EvalOk("MIN(30, 10, 20)"));
        Assert.Equal(30m, EvalOk("MAX(30, 10, 20)"));
        Assert.Equal(60m, EvalOk("SUM(10, 20, 30)"));
        Assert.Equal(20m, EvalOk("AVG(10, 20, 30)"));
        Assert.Equal(185m, EvalOk("RAW(ctf)"));
        Assert.Equal(500m, EvalOk("FULL(ctf)"));
        Assert.Equal(109.5m, EvalOk("AVG_RAW(ctf)"));
        Assert.Equal(0m, EvalOk("MIN_RAW(ctf)"));
        Assert.Equal(55m, EvalOk("SOLVED()"));
    }

    [Fact]
    public void ExcelComparisons_LogicalShortCircuit_AndNestedIf()
    {
        Assert.Equal(1m, EvalOk("IF(ctf = 185, 1, 0)"));
        Assert.Equal(1m, EvalOk("IF(ctf == 185, 1, 0)"));
        Assert.Equal(1m, EvalOk("IF(ctf <> 100, 1, 0)"));
        Assert.Equal(1m, EvalOk("IF(ctf != 100, 1, 0)"));
        Assert.Equal(1m, EvalOk("IF(AND(ctf >= 100, SOLVED() >= 30), 1, 0)"));
        Assert.Equal(1m, EvalOk("IF(OR(ctf < 0, roadshow > 80), 1, 0)"));
        Assert.Equal(1m, EvalOk("IF(NOT(ctf < 0), 1, 0)"));
        Assert.Equal(25m, EvalOk("IF(roadshow >= 90, 30, IF(roadshow >= 80, 25, 10))"));

        // Lazy IF: untaken branch with /0 does not trigger DivisionByZeroOccurred
        var parsed = ScoreFormulaEngine.Parse("IF(ctf > 0, 10, 1 / 0)", Keys);
        Assert.True(parsed.IsValid);
        var res = parsed.Formula!.Evaluate(MakeCtx());
        Assert.Equal(10m, res.Value);
        Assert.False(res.DivisionByZeroOccurred);
    }

    [Fact]
    public void ReferencedKeys_AndMetadataFlags()
    {
        var parsed = ScoreFormulaEngine.Parse("IF(SOLVED() >= 5, RAW(ctf) + MAX_RAW(roadshow), 0)", Keys);
        Assert.True(parsed.IsValid);
        Assert.True(parsed.Formula!.UsesGlobalStats);
        Assert.True(parsed.Formula.UsesSolvedCount);
        Assert.Contains("ctf", parsed.ReferencedKeys);
        Assert.Contains("roadshow", parsed.ReferencedKeys);
        Assert.DoesNotContain("zeroday", parsed.ReferencedKeys);
    }

    [Theory]
    [InlineData("", "不能为空")]
    [InlineData("=ctf + roadshow", "无需以 '=' 开头")]
    [InlineData("ctf > 100", "必须是数值")]
    [InlineData("unknown_var + 1", "未知或已归档")]
    [InlineData("0day + 1", "不能以数字开头")]
    [InlineData("MAX_RAW(1 + 2)", "单个评分项变量名")]
    [InlineData("ROUND(ctf, 5)", "0 到 4")]
    [InlineData("ROUND(ctf, 1.5)", "0 到 4")]
    [InlineData("ROUND(ctf)", "2 个数值参数")]
    [InlineData("IF(ctf + 1, 1, 0)", "布尔条件")]
    [InlineData("1 < 2 < 3", "链式比较")]
    [InlineData("10 % 3", "后缀")]
    [InlineData("FOO(1, 2)", "不支持的函数")]
    [InlineData("max + 1", "保留字")]
    [InlineData("SOLVED(1)", "不接受参数")]
    [InlineData("ctf + (roadshow", "右括号")]
    public void InvalidFormulas_AreRejectedWithClearErrors(string formula, string expectedSnippet)
    {
        var parsed = ScoreFormulaEngine.Parse(formula, Keys);
        Assert.False(parsed.IsValid);
        Assert.Contains(parsed.Errors, e => e.Message.Contains(expectedSnippet));
    }

    [Fact]
    public void ResourceLimits_RejectOverlongAndOverdeepExpressions()
    {
        var tooLong = new string('1', ScoreFormulaEngine.MaxExpressionLength + 1);
        Assert.False(ScoreFormulaEngine.Parse(tooLong, Keys).IsValid);

        var tooDeep = new string('(', 40) + "1" + new string(')', 40);
        Assert.False(ScoreFormulaEngine.Parse(tooDeep, Keys).IsValid);

        var tooManyTokens = string.Join(" + ", Enumerable.Repeat("1", 200));
        Assert.False(ScoreFormulaEngine.Parse(tooManyTokens, Keys).IsValid);
    }

    [Fact]
    public void Overflow_IsCaughtGracefullyWithoutThrowing()
    {
        var parsed = ScoreFormulaEngine.Parse("999999999999999999 * 999999999999999999", Keys);
        Assert.True(parsed.IsValid);
        var res = parsed.Formula!.Evaluate(MakeCtx());
        Assert.True(res.Overflowed);
        Assert.Equal(0m, res.Value);
    }

    [Theory]
    [InlineData("ctf", true)]
    [InlineData("roadshow", true)]
    [InlineData("item_1", true)]
    [InlineData("0day", false)]
    [InlineData("zero-day", false)]
    [InlineData("max", false)]
    [InlineData("IF", false)]
    [InlineData("true", false)]
    [InlineData("solved", false)]
    public void KeyValidation_EnforcesRegexAndReservedKeywords(string key, bool expected)
    {
        Assert.Equal(expected, ScoreFormulaEngine.IsValidFormulaKey(key));
    }
}
