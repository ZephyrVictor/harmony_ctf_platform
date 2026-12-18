using System.Text.Json;
using GZCTF.Models.Request.Game;
using Microsoft.EntityFrameworkCore;

namespace GZCTF.Services.Scoring;

public class ScoreboardSnapshotService(
    AppDbContext context,
    ILogger<ScoreboardSnapshotService> logger)
{
    private static readonly JsonSerializerOptions SnapshotJsonOptions = new(JsonSerializerDefaults.Web);

    public static (string ComponentsMetaJson, string TeamBreakdownJson) BuildPayloads(ScoreboardModel scoreboard)
    {
        SnapshotComponentMeta[] componentsMeta;
        if (scoreboard.InternalAllComponents.Count > 0)
        {
            componentsMeta = scoreboard.InternalAllComponents
                .OrderBy(c => c.SortOrder)
                .Select(c => new SnapshotComponentMeta
                {
                    Id = c.Id,
                    Key = c.Key,
                    Name = c.Name,
                    Kind = c.Kind,
                    FormulaMode = c.FormulaMode,
                    Weight = c.Weight,
                    MaxScore = c.MaxScore,
                    EffectiveDenominator = c.EffectiveDenominator,
                    MinRaw = c.MinRaw,
                    AvgRaw = c.AvgRaw,
                    FixedFullScore = c.FullScore,
                    RoundingDigits = c.RoundingDigits,
                    ShowOnScoreboard = c.ShowOnScoreboard,
                    IncludedInTotal = c.IncludedInTotal,
                    ReferencedByFormula = c.ReferencedByFormula
                })
                .ToArray();
        }
        else
        {
            componentsMeta = scoreboard.ScoreComponents
                .OrderBy(c => c.SortOrder)
                .Select(c => new SnapshotComponentMeta
                {
                    Id = c.Id,
                    Key = c.Key,
                    Name = c.Name,
                    Kind = c.Kind,
                    FormulaMode = c.FormulaMode,
                    Weight = c.Weight,
                    MaxScore = c.MaxScore,
                    EffectiveDenominator = c.EffectiveDenominator,
                    RoundingDigits = c.RoundingDigits,
                    ShowOnScoreboard = c.ShowOnScoreboard,
                    IncludedInTotal = c.IncludedInTotal
                })
                .ToArray();
        }

        var metaById = componentsMeta.ToDictionary(c => c.Id);

        var teamRows = scoreboard.Items.Values
            .Select(item =>
            {
                var compDict = new Dictionary<Guid, SnapshotTeamComponentBreakdown>();
                if (scoreboard.InternalAllTeamRawScores.TryGetValue(item.Id, out var fullRawMap))
                {
                    foreach (var (compId, rawVal) in fullRawMap)
                    {
                        var pubDetail = item.ComponentScores.GetValueOrDefault(compId);
                        var meta = metaById.GetValueOrDefault(compId);
                        compDict[compId] = new SnapshotTeamComponentBreakdown
                        {
                            RawScore = rawVal,
                            Denominator = pubDetail?.Denominator ?? meta?.EffectiveDenominator,
                            WeightedScore = pubDetail?.WeightedScore ?? 0m,
                            IncludedInTotal = pubDetail?.IncludedInTotal ?? (meta?.IncludedInTotal ?? false)
                        };
                    }
                }
                else
                {
                    foreach (var (compId, d) in item.ComponentScores)
                    {
                        compDict[compId] = new SnapshotTeamComponentBreakdown
                        {
                            RawScore = d.RawScore,
                            Denominator = d.Denominator,
                            WeightedScore = d.WeightedScore,
                            IncludedInTotal = d.IncludedInTotal
                        };
                    }
                }

                return new SnapshotTeamRow
                {
                    TeamId = item.Id,
                    TeamName = item.Name,
                    DivisionId = item.DivisionId,
                    Rank = item.Rank,
                    DivisionRank = item.DivisionRank,
                    Score = item.Score,
                    TotalScore = item.TotalScore,
                    ZeroDayScore = item.ZeroDayScore,
                    SolvedCount = item.SolvedCount,
                    LastSubmissionTime = item.LastSubmissionTime,
                    Components = compDict
                };
            })
            .ToArray();

        return (
            JsonSerializer.Serialize(componentsMeta, SnapshotJsonOptions),
            JsonSerializer.Serialize(teamRows, SnapshotJsonOptions)
        );
    }

    public static GameScoreCalculationSnapshot CreateArchiveEntity(
        int gameId,
        ScoreboardModel scoreboard,
        ScoreSnapshotTrigger triggerType,
        string? note,
        Guid? operatorId,
        string? operatorName)
    {
        var (metaJson, teamJson) = BuildPayloads(scoreboard);
        var formula = scoreboard.TotalScoreMode == TotalScoreMode.CustomFormula
            ? scoreboard.InternalCustomFormula
            : null;
        return new GameScoreCalculationSnapshot
        {
            Id = Guid.NewGuid(),
            GameId = gameId,
            TriggerType = triggerType,
            IsArchive = true,
            TotalScoreMode = scoreboard.TotalScoreMode,
            FormulaExpression = formula,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            OperatorId = operatorId,
            OperatorName = operatorName,
            ComponentsMetaJson = metaJson,
            TeamBreakdownJson = teamJson,
            CreatedAt = DateTimeOffset.UtcNow
        };
    }

    public async Task SyncLiveLatestAsync(int gameId, ScoreboardModel scoreboard, CancellationToken token = default)
    {
        if (scoreboard.TotalScoreMode is not (TotalScoreMode.Composite or TotalScoreMode.CustomFormula))
        {
            await DeleteLiveLatestAsync(gameId, token);
            return;
        }

        var (metaJson, teamJson) = BuildPayloads(scoreboard);
        var now = DateTimeOffset.UtcNow;
        var formula = scoreboard.TotalScoreMode == TotalScoreMode.CustomFormula
            ? scoreboard.InternalCustomFormula
            : null;

        if (context.Database.IsNpgsql())
        {
            var id = Guid.NewGuid();
            var trigger = ScoreSnapshotTrigger.LiveLatest.ToString();
            var mode = scoreboard.TotalScoreMode.ToString();
            await context.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "GameScoreCalculationSnapshots"
                    ("Id", "GameId", "TriggerType", "IsArchive", "TotalScoreMode", "FormulaExpression", "Note", "OperatorId", "OperatorName", "ComponentsMetaJson", "TeamBreakdownJson", "CreatedAt")
                VALUES
                    ({id}, {gameId}, {trigger}, false, {mode}, {formula}, NULL, NULL, NULL, CAST({metaJson} AS jsonb), CAST({teamJson} AS jsonb), {now})
                ON CONFLICT ("GameId") WHERE "IsArchive" = false
                DO UPDATE SET
                    "TriggerType" = EXCLUDED."TriggerType",
                    "TotalScoreMode" = EXCLUDED."TotalScoreMode",
                    "FormulaExpression" = EXCLUDED."FormulaExpression",
                    "ComponentsMetaJson" = EXCLUDED."ComponentsMetaJson",
                    "TeamBreakdownJson" = EXCLUDED."TeamBreakdownJson",
                    "CreatedAt" = EXCLUDED."CreatedAt";
                """, token);
        }
        else
        {
            var existing = await context.GameScoreCalculationSnapshots
                .FirstOrDefaultAsync(s => s.GameId == gameId && !s.IsArchive, token);
            if (existing is null)
            {
                context.GameScoreCalculationSnapshots.Add(new GameScoreCalculationSnapshot
                {
                    Id = Guid.NewGuid(),
                    GameId = gameId,
                    TriggerType = ScoreSnapshotTrigger.LiveLatest,
                    IsArchive = false,
                    TotalScoreMode = scoreboard.TotalScoreMode,
                    FormulaExpression = formula,
                    ComponentsMetaJson = metaJson,
                    TeamBreakdownJson = teamJson,
                    CreatedAt = now
                });
            }
            else
            {
                existing.TriggerType = ScoreSnapshotTrigger.LiveLatest;
                existing.TotalScoreMode = scoreboard.TotalScoreMode;
                existing.FormulaExpression = formula;
                existing.ComponentsMetaJson = metaJson;
                existing.TeamBreakdownJson = teamJson;
                existing.CreatedAt = now;
            }

            await context.SaveChangesAsync(token);
        }

        var topSummary = string.Join(", ", scoreboard.Items.Values.Take(5)
            .Select(t => $"#{t.Rank}:{t.Name}={t.TotalScore:0.####}"));
        logger.LogInformation(
            "{Mode} scoreboard calculated for Game {GameId}: Top=[{Top}]",
            scoreboard.TotalScoreMode, gameId, topSummary);
    }

    public async Task DeleteLiveLatestAsync(int gameId, CancellationToken token = default)
    {
        if (context.Database.IsNpgsql())
        {
            await context.Database.ExecuteSqlInterpolatedAsync($"""
                DELETE FROM "GameScoreCalculationSnapshots"
                WHERE "GameId" = {gameId} AND "IsArchive" = false;
                """, token);
        }
        else
        {
            var rows = await context.GameScoreCalculationSnapshots
                .Where(s => s.GameId == gameId && !s.IsArchive)
                .ToListAsync(token);
            if (rows.Count > 0)
            {
                context.GameScoreCalculationSnapshots.RemoveRange(rows);
                await context.SaveChangesAsync(token);
            }
        }
    }
}

public class SnapshotComponentMeta
{
    public Guid Id { get; set; }
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public ScoreComponentKind Kind { get; set; }
    public ScoreFormulaMode FormulaMode { get; set; }
    public decimal Weight { get; set; }
    public decimal? MaxScore { get; set; }
    public decimal? EffectiveDenominator { get; set; }
    public decimal? MinRaw { get; set; }
    public decimal? AvgRaw { get; set; }
    public decimal? FixedFullScore { get; set; }
    public int RoundingDigits { get; set; }
    public bool ShowOnScoreboard { get; set; }
    public bool IncludedInTotal { get; set; }
    public bool ReferencedByFormula { get; set; }
}

public class SnapshotTeamRow
{
    public int TeamId { get; set; }
    public string TeamName { get; set; } = string.Empty;
    public int? DivisionId { get; set; }
    public int Rank { get; set; }
    public int? DivisionRank { get; set; }
    public decimal Score { get; set; }
    public decimal? TotalScore { get; set; }
    public decimal ZeroDayScore { get; set; }
    public int SolvedCount { get; set; }
    public DateTimeOffset LastSubmissionTime { get; set; }
    public Dictionary<Guid, SnapshotTeamComponentBreakdown> Components { get; set; } = [];
}

public class SnapshotTeamComponentBreakdown
{
    public decimal RawScore { get; set; }
    public decimal? Denominator { get; set; }
    public decimal WeightedScore { get; set; }
    public bool IncludedInTotal { get; set; }
}
