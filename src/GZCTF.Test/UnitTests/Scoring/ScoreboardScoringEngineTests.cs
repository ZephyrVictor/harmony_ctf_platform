using System;
using System.Collections.Generic;
using System.Linq;
using GZCTF.Utils;
using GZCTF.Models.Data;
using GZCTF.Models.Request.Game;
using GZCTF.Services.Scoring;
using Xunit;

namespace GZCTF.Test.UnitTests.Scoring;

public class ScoreboardScoringEngineTests
{
    [Fact]
    public void RoundScore_UsesAwayFromZero_NotBankersRounding()
    {
        Assert.Equal(12.35m, ScoreboardScoringEngine.RoundScore(12.345m, 2));
        Assert.Equal(12.36m, ScoreboardScoringEngine.RoundScore(12.355m, 2));
        Assert.Equal(1.01m, ScoreboardScoringEngine.RoundScore(1.005m, 2));
        Assert.Equal(-12.35m, ScoreboardScoringEngine.RoundScore(-12.345m, 2));
        Assert.Equal(0.3m, ScoreboardScoringEngine.RoundScore(0.1m + 0.2m, 2));
    }

    [Fact]
    public void CalculateWeightedScore_HandlesZeroDenominatorAndNegativeClamp()
    {
        Assert.Equal(0m, ScoreboardScoringEngine.CalculateWeightedScore(50m, ScoreFormulaMode.MaxNormalized, 50m, 0m));
        Assert.Equal(0m, ScoreboardScoringEngine.CalculateWeightedScore(50m, ScoreFormulaMode.FixedMaxNormalized, 30m, 0m));
        Assert.Equal(0m, ScoreboardScoringEngine.CalculateWeightedScore(-10m, ScoreFormulaMode.MaxNormalized, 50m, 100m, clampNegativeToZero: true));
        Assert.Equal(-5m, ScoreboardScoringEngine.CalculateWeightedScore(-10m, ScoreFormulaMode.MaxNormalized, 50m, 100m, clampNegativeToZero: false));
        // Non-ranked cap to Weight
        Assert.Equal(50m, ScoreboardScoringEngine.CalculateWeightedScore(500m, ScoreFormulaMode.MaxNormalized, 50m, 400m, capToWeight: true));
        Assert.Equal(62.5m, ScoreboardScoringEngine.CalculateWeightedScore(500m, ScoreFormulaMode.MaxNormalized, 50m, 400m, capToWeight: false));
    }

    [Fact]
    public void Compute_CompositeFinals50_30_20_ExactDecimalAndTieBreakChain()
    {
        var gameStart = new DateTimeOffset(2026, 12, 20, 1, 0, 0, TimeSpan.Zero);
        var ctfComp = GameScoreComponent.CreateDefaultCtf(1);
        ctfComp.Name = "现场测评";
        ctfComp.FormulaMode = ScoreFormulaMode.MaxNormalized;
        ctfComp.Weight = 20m;
        ctfComp.SortOrder = 3;
        ctfComp.TieBreakOrder = 3;
        ctfComp.TieBreakMetric = TieBreakMetric.Raw;

        var zeroDayComp = new GameScoreComponent
        {
            Id = Guid.NewGuid(),
            GameId = 1,
            Key = "zeroday",
            Name = "0day漏洞",
            Kind = ScoreComponentKind.ManualAdjustment,
            FormulaMode = ScoreFormulaMode.MaxNormalized,
            Weight = 50m,
            EnableZeroDayPreset = true,
            ShowOnScoreboard = true,
            SortOrder = 1,
            TieBreakOrder = 1,
            TieBreakMetric = TieBreakMetric.Weighted
        };

        var roadshowComp = new GameScoreComponent
        {
            Id = Guid.NewGuid(),
            GameId = 1,
            Key = "roadshow",
            Name = "答辩路演",
            Kind = ScoreComponentKind.ManualAdjustment,
            FormulaMode = ScoreFormulaMode.MaxNormalized,
            Weight = 30m,
            ShowOnScoreboard = true,
            SortOrder = 2,
            TieBreakOrder = 2,
            TieBreakMetric = TieBreakMetric.Weighted
        };

        // Hidden draft component (ShowOnScoreboard=false, Excluded) MUST NOT leak to public output
        var hiddenDraft = new GameScoreComponent
        {
            Id = Guid.NewGuid(),
            GameId = 1,
            Key = "draft",
            Name = "内部草稿分",
            Kind = ScoreComponentKind.ManualAdjustment,
            FormulaMode = ScoreFormulaMode.Excluded,
            Weight = 0m,
            ShowOnScoreboard = false,
            SortOrder = 99
        };

        var guestDiv = new DivisionItem
        {
            Id = 2,
            Name = "打星队",
            DefaultPermissions = GamePermission.All & ~GamePermission.RankOverall
        };

        // Team 1 & Team 2: formal teams (division == null => RankOverall == true)
        // Team 3: guest team (no RankOverall) with higher 0day raw score than formal max (should NOT pollute R_max and caps at 50)
        // Team 4: formal team with 0 CTF solves (MinValue LastSubmissionTime) tied in score with Team 5 who solved earlier
        var items = new Dictionary<int, ScoreboardItem>
        {
            [1] = new() { Id = 1, ParticipantId = 1, Name = "TeamA", LastSubmissionTime = gameStart.AddMinutes(30) },
            [2] = new() { Id = 2, ParticipantId = 2, Name = "TeamB", LastSubmissionTime = gameStart.AddMinutes(20) },
            [3] = new() { Id = 3, ParticipantId = 3, Name = "GuestTeam", DivisionId = 2, LastSubmissionTime = gameStart.AddMinutes(10) },
            [4] = new() { Id = 4, ParticipantId = 4, Name = "ZeroSolver", LastSubmissionTime = DateTimeOffset.MinValue },
            [5] = new() { Id = 5, ParticipantId = 5, Name = "EarlySolver", LastSubmissionTime = gameStart.AddMinutes(5) },
        };

        // Formal R_max: 0day=300, roadshow=90.50, ctf=150
        // TeamA: 0day=200 -> 200*50/300 = 33.33; roadshow=90.5 -> 30.00; ctf=100 -> 100*20/150 = 13.33 => total = 76.66
        // TeamB: 0day=300 -> 50.00; roadshow=60.33 -> 60.33*30/90.5 = 19.99889... -> 20.00; ctf=150 -> 20.00 => total = 90.00
        // GuestTeam: 0day=600 (> 300 R_max => capped at 50.00!), roadshow=0, ctf=0 => total = 50.00, Rank = 0
        // ZeroSolver vs EarlySolver: both 0 total, EarlySolver must beat ZeroSolver because MinValue maps to MaxValue!
        var output = ScoreboardScoringEngine.Compute(new ScoreboardComputationInput
        {
            GameId = 1,
            TotalScoreMode = TotalScoreMode.Composite,
            GameStartTimeUtc = gameStart,
            StaticEnabledChallengeScoreSum = 500m,
            Components = [ctfComp, zeroDayComp, roadshowComp, hiddenDraft],
            Items = items,
            Divisions = new Dictionary<int, DivisionItem> { [2] = guestDiv },
            CtfRawScoreByParticipantId = new Dictionary<int, decimal> { [1] = 100m, [2] = 150m },
            Adjustments =
            [
                new(1, zeroDayComp.Id, 200m, gameStart.AddHours(-2)), // pre-start 0day
                new(2, zeroDayComp.Id, 300m, gameStart.AddHours(-1)),
                new(3, zeroDayComp.Id, 600m, gameStart.AddMinutes(1)),
                new(1, roadshowComp.Id, 90.5m, gameStart.AddHours(4)), // post-end roadshow
                new(2, roadshowComp.Id, 60.33m, gameStart.AddHours(4)),
                new(1, hiddenDraft.Id, 999m, gameStart.AddMinutes(5)),
            ],
            CtfTimelineEvents =
            [
                new(1, gameStart.AddMinutes(30), 100m),
                new(2, gameStart.AddMinutes(20), 150m)
            ],
            HasRankOverallPermission = div => div is null || div.DefaultPermissions.HasFlag(GamePermission.RankOverall),
            Downsample = l => l
        });

        // Hidden draft strictly absent
        Assert.DoesNotContain(output.PublicComponents, c => c.Id == hiddenDraft.Id);
        Assert.DoesNotContain(output.ComponentTimeLines.Keys, k => k.Contains(hiddenDraft.Id.ToString()));
        Assert.False(output.OrderedItems[1].ComponentScores.ContainsKey(hiddenDraft.Id));

        // Exact R_max (excludes GuestTeam)
        var zeroDayMeta = output.PublicComponents.Single(c => c.Id == zeroDayComp.Id);
        Assert.Equal(300m, zeroDayMeta.EffectiveDenominator);

        // Exact rounded totals & raw score preservation
        var teamB = output.OrderedItems[2];
        var teamA = output.OrderedItems[1];
        var guest = output.OrderedItems[3];
        var early = output.OrderedItems[5];
        var zero = output.OrderedItems[4];

        Assert.Equal(1, teamB.Rank);
        Assert.Equal(90.00m, teamB.TotalScore);
        Assert.Equal(300m, teamB.ZeroDayScore);
        Assert.Equal(60.33m, teamB.ComponentScores[roadshowComp.Id].RawScore);
        Assert.Equal(20.00m, teamB.ComponentScores[roadshowComp.Id].WeightedScore);

        Assert.Equal(2, teamA.Rank);
        Assert.Equal(76.66m, teamA.TotalScore); // 33.33 + 30.00 + 13.33
        Assert.Equal(33.33m, teamA.ComponentScores[zeroDayComp.Id].WeightedScore);
        Assert.Equal(13.33m, teamA.ComponentScores[ctfComp.Id].WeightedScore);

        Assert.Equal(0, guest.Rank); // unranked
        Assert.Equal(50.00m, guest.TotalScore); // capped at Weight=50
        Assert.Equal(600m, guest.ComponentScores[zeroDayComp.Id].RawScore);

        // EarlySolver (has LastSubmissionTime) beats ZeroSolver (MinValue)
        Assert.True(early.Rank < zero.Rank);

        // Total timeline endpoint strictly equals displayed TotalScore (zero drift) & folds pre-start into gameStart
        var totalOverall = output.ComponentTimeLines[ScoreboardScoringEngine.TotalTimelineKey][0];
        var teamATotalLine = totalOverall.Single(t => t.Id == 1).Items;
        Assert.Equal(gameStart, teamATotalLine[0].Time);
        Assert.Equal(33.33m, teamATotalLine[0].Score);
        Assert.Equal(76.66m, teamATotalLine[^1].Score);
    }

    [Fact]
    public void Compute_DisabledMode_LeavesTotalNullAndSortsByPrimaryColumn()
    {
        var gameStart = DateTimeOffset.UtcNow.AddHours(-1);
        var ctfComp = GameScoreComponent.CreateDefaultCtf(1);
        var roadshow = new GameScoreComponent
        {
            Id = Guid.NewGuid(),
            GameId = 1,
            Key = "roadshow",
            Name = "路演",
            Kind = ScoreComponentKind.ManualAdjustment,
            FormulaMode = ScoreFormulaMode.Excluded,
            ShowOnScoreboard = true,
            SortOrder = 1
        };

        var items = new Dictionary<int, ScoreboardItem>
        {
            [1] = new() { Id = 1, ParticipantId = 1, Name = "CtfLeader", LastSubmissionTime = gameStart.AddMinutes(10) },
            [2] = new() { Id = 2, ParticipantId = 2, Name = "RoadshowLeader", LastSubmissionTime = DateTimeOffset.MinValue },
        };

        var output = ScoreboardScoringEngine.Compute(new ScoreboardComputationInput
        {
            GameId = 1,
            TotalScoreMode = TotalScoreMode.Disabled,
            GameStartTimeUtc = gameStart,
            StaticEnabledChallengeScoreSum = 100m,
            Components = [ctfComp, roadshow],
            Items = items,
            Divisions = [],
            CtfRawScoreByParticipantId = new Dictionary<int, decimal> { [1] = 80m, [2] = 0m },
            Adjustments = [new(2, roadshow.Id, 95.5m, gameStart.AddMinutes(20))],
            CtfTimelineEvents = [new(1, gameStart.AddMinutes(10), 80m)],
            HasRankOverallPermission = _ => true,
            Downsample = l => l
        });

        Assert.Null(output.OrderedItems[1].TotalScore);
        Assert.Null(output.OrderedItems[2].TotalScore);
        Assert.Equal(1, output.OrderedItems[1].Rank); // sorted by default CTF
        Assert.Equal(80m, output.OrderedItems[1].Score);
        Assert.Equal(95.5m, output.OrderedItems[2].ComponentScores[roadshow.Id].RawScore);
        Assert.False(output.ComponentTimeLines.ContainsKey(ScoreboardScoringEngine.TotalTimelineKey));

        // Roadshow column timeline independently includes RoadshowLeader as #1
        var roadshowTimeline = output.ComponentTimeLines[ScoreboardScoringEngine.ComponentTimelineKey(roadshow.Id)][0];
        Assert.Equal(2, roadshowTimeline[0].Id);
        Assert.Equal(95.5m, roadshowTimeline[0].Items[^1].Score);
    }

    [Fact]
    public void CustomFormula_SolvedTimeline_ConstantStart_AndNegativeMaxRawClamp()
    {
        var start = new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);
        var ctfComp = GameScoreComponent.CreateDefaultCtf(1);
        var bonusComp = new GameScoreComponent
        {
            Id = Guid.NewGuid(),
            GameId = 1,
            Key = "bonus",
            Name = "内部加分",
            Kind = ScoreComponentKind.ManualAdjustment,
            ShowOnScoreboard = false,
            SortOrder = 1
        };

        var items = new Dictionary<int, ScoreboardItem>
        {
            [1] = new() { Id = 1, ParticipantId = 1, Name = "TeamA", SolvedCount = 2 },
            [2] = new() { Id = 2, ParticipantId = 2, Name = "TeamB", SolvedCount = 0 }
        };

        // Test 1: Constant floor (10 + ctf) + SOLVED() threshold + hidden bonus
        var res = ScoreboardScoringEngine.Compute(new ScoreboardComputationInput
        {
            GameId = 1,
            TotalScoreMode = TotalScoreMode.CustomFormula,
            CustomTotalFormula = "10 + IF(SOLVED() >= 2, ctf + bonus, ctf * 50%)",
            CustomFormulaRoundingDigits = 3,
            GameStartTimeUtc = start,
            StaticEnabledChallengeScoreSum = 500m,
            Components = [ctfComp, bonusComp],
            Items = items,
            Divisions = [],
            CtfRawScoreByParticipantId = new() { [1] = 100m, [2] = 0m },
            Adjustments = [new AdjustmentScoreRecord(1, bonusComp.Id, 12.345m, start.AddMinutes(30))],
            CtfTimelineEvents =
            [
                new CtfTimelineRecord(1, start.AddMinutes(10), 40m, IsFirstSolvedPair: true),
                new CtfTimelineRecord(1, start.AddMinutes(20), 60m, IsFirstSolvedPair: true)
            ],
            HasRankOverallPermission = _ => true,
            Downsample = l => l
        });

        // Public components must strictly exclude hidden bonusComp!
        Assert.Single(res.PublicComponents);
        Assert.Equal("ctf", res.PublicComponents[0].Key);
        Assert.Equal(2, res.InternalAllComponents.Count);
        Assert.Equal(3, res.TotalScoreRoundingDigits);

        // TeamA: 10 + 100 + 12.345 = 122.345; TeamB: 10 + 0 = 10.000
        Assert.Equal(122.345m, res.OrderedItems[1].TotalScore);
        Assert.Equal(10m, res.OrderedItems[2].TotalScore);

        // Timeline replay for TeamA: starts at [start, 10] (constant floor!), then min10 (solved=1 -> 10+20=30), min20 (solved=2 -> 10+100=110), min30 (+bonus -> 122.345)
        var totalLines = res.ComponentTimeLines[ScoreboardScoringEngine.TotalTimelineKey][0];
        var teamALine = totalLines.Single(x => x.Id == 1).Items;
        Assert.Equal(4, teamALine.Count);
        Assert.Equal(start, teamALine[0].Time);
        Assert.Equal(10m, teamALine[0].Score);
        Assert.Equal(30m, teamALine[1].Score);
        Assert.Equal(110m, teamALine[2].Score);
        Assert.Equal(122.345m, teamALine[3].Score);

        // TeamB has 0 events, still gets [start, 10] matching TotalScore = 10!
        var teamBLine = totalLines.Single(x => x.Id == 2).Items;
        Assert.Single(teamBLine);
        Assert.Equal(start, teamBLine[0].Time);
        Assert.Equal(10m, teamBLine[0].Score);

        // Test 2: All-negative raw scores must clamp MAX_RAW to 0m (NOT -10 -> DIV(-10*20, -10) = +20!)
        var negItems = new Dictionary<int, ScoreboardItem>
        {
            [1] = new() { Id = 1, ParticipantId = 1, Name = "NegTeam", SolvedCount = 0 }
        };
        var negRes = ScoreboardScoringEngine.Compute(new ScoreboardComputationInput
        {
            GameId = 1,
            TotalScoreMode = TotalScoreMode.CustomFormula,
            CustomTotalFormula = "DIV(bonus * 20, MAX_RAW(bonus))",
            CustomFormulaRoundingDigits = 2,
            GameStartTimeUtc = start,
            StaticEnabledChallengeScoreSum = 100m,
            Components = [ctfComp, bonusComp],
            Items = negItems,
            Divisions = [],
            CtfRawScoreByParticipantId = new() { [1] = 0m },
            Adjustments = [new AdjustmentScoreRecord(1, bonusComp.Id, -10m, start.AddMinutes(5))],
            CtfTimelineEvents = [],
            HasRankOverallPermission = _ => true,
            Downsample = l => l
        });
        Assert.Equal(0m, negRes.ComponentStatsByKey["bonus"].MaxRaw);
        Assert.Equal(-10m, negRes.ComponentStatsByKey["bonus"].MinRaw);
        Assert.Equal(0m, negRes.OrderedItems[1].TotalScore);
    }
}
