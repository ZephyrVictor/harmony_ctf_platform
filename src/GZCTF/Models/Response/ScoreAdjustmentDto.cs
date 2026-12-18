using GZCTF.Models.Data;
using GZCTF.Services.Scoring;

namespace GZCTF.Models.Response;

public class ScoreAdjustmentDto
{
    public Guid Id { get; set; }
    public int GameId { get; set; }
    public int TeamId { get; set; }
    public string TeamName { get; set; } = string.Empty;
    public Guid ComponentId { get; set; }
    public string ComponentName { get; set; } = string.Empty;
    public decimal Delta { get; set; }
    public string Reason { get; set; } = string.Empty;
    public ScoreAdjustmentCategory Category { get; set; }
    public ZeroDaySeverity? ZeroDaySeverity { get; set; }
    public string? RelatedInfo { get; set; }
    public bool IsVoided { get; set; }
    public int Revision { get; set; }
    public Guid OperatorId { get; set; }
    public string OperatorName { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? UpdatedById { get; set; }
    public string? UpdatedByName { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}

public class ScoreComponentBriefDto
{
    public Guid Id { get; set; }
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public ScoreComponentKind Kind { get; set; }
    public bool EnableZeroDayPreset { get; set; }
    public bool PublishNotice { get; set; }
    public bool IsArchived { get; set; }
    public int SortOrder { get; set; }
}

public class ScoreAdjustmentListResponseDto
{
    public ScoreAdjustmentDto[] Data { get; set; } = [];
    public int Length { get; set; }
    public int Total { get; set; }
    public ScoreComponentBriefDto[] Components { get; set; } = [];
}

public class ScoreAdjustmentAuditLogDto
{
    public Guid Id { get; set; }
    public Guid AdjustmentId { get; set; }
    public int GameId { get; set; }
    public int TeamId { get; set; }
    public string TeamName { get; set; } = string.Empty;
    public int Revision { get; set; }
    public ScoreAdjustmentAuditAction Action { get; set; }
    public Guid? OldComponentId { get; set; }
    public string? OldComponentName { get; set; }
    public Guid? NewComponentId { get; set; }
    public string? NewComponentName { get; set; }
    public decimal? OldDelta { get; set; }
    public decimal? NewDelta { get; set; }
    public string? OldReason { get; set; }
    public string? NewReason { get; set; }
    public ZeroDaySeverity? OldZeroDaySeverity { get; set; }
    public ZeroDaySeverity? NewZeroDaySeverity { get; set; }
    public string? OldRelatedInfo { get; set; }
    public string? NewRelatedInfo { get; set; }
    public bool OldIsVoided { get; set; }
    public bool NewIsVoided { get; set; }
    public string EditComment { get; set; } = string.Empty;
    public Guid OperatorId { get; set; }
    public string OperatorName { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
}

public class ZeroDayBonusStatsDto
{
    public decimal TotalScore { get; set; }
    public int Critical { get; set; }
    public int High { get; set; }
    public int Medium { get; set; }
    public int Low { get; set; }
    public int ManualCount { get; set; }
}

public class TeamSearchResultDto
{
    public int TeamId { get; set; }
    public string TeamName { get; set; } = string.Empty;
    public string TeamToken { get; set; } = string.Empty;
    public string[] Members { get; set; } = [];
    public int NdayScore { get; set; }
    public int ZeroDayNdayScoreRequirement { get; set; }
    public int ZeroDayBaseScore { get; set; }
    public bool CanReceiveZeroDayBonus { get; set; }
}

public class TeamComponentScoreSummaryDto
{
    public Guid ComponentId { get; set; }
    public string ComponentName { get; set; } = string.Empty;
    public bool EnableZeroDayPreset { get; set; }
    public decimal TotalDelta { get; set; }
    public int ActiveCount { get; set; }
    public int VoidedCount { get; set; }
}

public class ScoreComponentDto
{
    public Guid Id { get; set; }
    public int GameId { get; set; }
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public ScoreComponentKind Kind { get; set; }
    public ScoreFormulaMode FormulaMode { get; set; }
    public decimal Weight { get; set; }
    public decimal? MaxScore { get; set; }
    public int RoundingDigits { get; set; }
    public bool ClampNegativeToZero { get; set; }
    public bool EnableZeroDayPreset { get; set; }
    public bool ShowOnScoreboard { get; set; }
    public bool PublishNotice { get; set; }
    public int SortOrder { get; set; }
    public int? TieBreakOrder { get; set; }
    public TieBreakMetric TieBreakMetric { get; set; }
    public bool IsArchived { get; set; }
    public int AdjustmentCount { get; set; }
    public decimal? CurrentMaxRawPreview { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public class BuiltinFormulaPresetDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Formula { get; set; } = string.Empty;
    public int RoundingDigits { get; set; } = 2;
}

public class FormulaErrorDto
{
    public string Message { get; set; } = string.Empty;
    public int StartPos { get; set; }
    public int Length { get; set; }
}

public class FormulaGlobalStatDto
{
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public decimal MaxRaw { get; set; }
    public decimal MinRaw { get; set; }
    public decimal AvgRaw { get; set; }
    public decimal FullScore { get; set; }
}

public class FormulaPreviewTeamRowDto
{
    public int TeamId { get; set; }
    public string TeamName { get; set; } = string.Empty;
    public int CurrentRank { get; set; }
    public int PreviewRank { get; set; }
    public decimal? CurrentTotal { get; set; }
    public decimal PreviewTotal { get; set; }
    public Dictionary<string, decimal> RawByKey { get; set; } = [];
}

public class FormulaPreviewResponseDto
{
    public bool Valid { get; set; }
    public FormulaErrorDto[] Errors { get; set; } = [];
    public string[] Warnings { get; set; } = [];
    public string[] ReferencedKeys { get; set; } = [];
    public Dictionary<string, FormulaGlobalStatDto> GlobalStats { get; set; } = [];
    public FormulaPreviewTeamRowDto[] Rows { get; set; } = [];
}

public class GameScoreConfigDto
{
    public int GameId { get; set; }
    public TotalScoreMode TotalScoreMode { get; set; }
    public Guid? PrimarySortComponentId { get; set; }
    public Guid? DefaultTimelineComponentId { get; set; }
    public string? CustomTotalFormula { get; set; }
    public int CustomFormulaRoundingDigits { get; set; } = 2;
    public decimal StaticEnabledChallengeScoreSum { get; set; }
    public ScoreComponentDto[] Components { get; set; } = [];
    public BuiltinFormulaPresetDto[] BuiltinFormulaPresets { get; set; } = [];
}

public class ScoreSnapshotSummaryDto
{
    public Guid Id { get; set; }
    public int GameId { get; set; }
    public ScoreSnapshotTrigger TriggerType { get; set; }
    public bool IsArchive { get; set; }
    public TotalScoreMode TotalScoreMode { get; set; }
    public string? FormulaExpression { get; set; }
    public string? Note { get; set; }
    public Guid? OperatorId { get; set; }
    public string? OperatorName { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public class ScoreSnapshotDetailDto : ScoreSnapshotSummaryDto
{
    public SnapshotComponentMeta[] ComponentsMeta { get; set; } = [];
    public SnapshotTeamRow[] TeamBreakdown { get; set; } = [];
}
