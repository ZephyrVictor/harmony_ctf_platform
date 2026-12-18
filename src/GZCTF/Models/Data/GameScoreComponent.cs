using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;

namespace GZCTF.Models.Data;

[JsonConverter(typeof(JsonStringEnumConverter<TotalScoreMode>))]
public enum TotalScoreMode
{
    /// <summary>默认不计算总分，各评分项独立展示与排序</summary>
    Disabled,

    /// <summary>启用多维综合加权总分计算</summary>
    Composite,

    /// <summary>启用类 Excel 自定义总分公式计算</summary>
    CustomFormula,

    /// <summary>历史初赛兼容模式：CTF + 0day/手动调分 1:1 累加</summary>
    LegacySum
}

[JsonConverter(typeof(JsonStringEnumConverter<ScoreComponentKind>))]
public enum ScoreComponentKind
{
    /// <summary>内置唯一系统项：汇总 CTF 有效题目得分</summary>
    CtfChallenges,

    /// <summary>管理员自定义评分/调分项</summary>
    ManualAdjustment
}

[JsonConverter(typeof(JsonStringEnumConverter<ScoreFormulaMode>))]
public enum ScoreFormulaMode
{
    /// <summary>不计入总分（默认）</summary>
    Excluded,

    /// <summary>按全场最高分归一化：raw / R_max * Weight</summary>
    MaxNormalized,

    /// <summary>按固定满分归一化：raw / MaxScore * Weight</summary>
    FixedMaxNormalized,

    /// <summary>直接线性加权：raw * Weight</summary>
    LinearWeight
}

[JsonConverter(typeof(JsonStringEnumConverter<TieBreakMetric>))]
public enum TieBreakMetric
{
    Weighted,
    Raw
}

[JsonConverter(typeof(JsonStringEnumConverter<ScoreAdjustmentAuditAction>))]
public enum ScoreAdjustmentAuditAction
{
    Created,
    Updated,
    Voided,
    Restored
}

[JsonConverter(typeof(JsonStringEnumConverter<ScoreSnapshotTrigger>))]
public enum ScoreSnapshotTrigger
{
    LiveLatest,
    ConfigChanged,
    ManualArchive
}

[Index(nameof(GameId))]
public class GameScoreComponent
{
    public const string CtfKey = "ctf";
    public const string ZeroDayKey = "zeroday";
    public const string DefaultCtfName = "现场测评";

    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    public int GameId { get; set; }

    [JsonIgnore]
    public Game Game { get; set; } = null!;

    [Required]
    [MaxLength(64)]
    public string Key { get; set; } = string.Empty;

    [Required]
    [MaxLength(64)]
    public string Name { get; set; } = string.Empty;

    [Required]
    public ScoreComponentKind Kind { get; set; } = ScoreComponentKind.ManualAdjustment;

    [Required]
    public ScoreFormulaMode FormulaMode { get; set; } = ScoreFormulaMode.Excluded;

    [Required]
    [Column(TypeName = "numeric(18,4)")]
    public decimal Weight { get; set; }

    [Column(TypeName = "numeric(18,4)")]
    public decimal? MaxScore { get; set; }

    [Required]
    public int RoundingDigits { get; set; } = 2;

    [Required]
    public bool ClampNegativeToZero { get; set; } = true;

    [Required]
    public bool EnableZeroDayPreset { get; set; }

    [Required]
    public bool ShowOnScoreboard { get; set; } = true;

    [Required]
    public bool PublishNotice { get; set; }

    [Required]
    public int SortOrder { get; set; }

    public int? TieBreakOrder { get; set; }

    [Required]
    public TieBreakMetric TieBreakMetric { get; set; } = TieBreakMetric.Weighted;

    [Required]
    public bool IsArchived { get; set; }

    [Required]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Required]
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public static GameScoreComponent CreateDefaultCtf(int gameId)
    {
        var now = DateTimeOffset.UtcNow;
        return new GameScoreComponent
        {
            Id = Guid.NewGuid(),
            GameId = gameId,
            Key = CtfKey,
            Name = DefaultCtfName,
            Kind = ScoreComponentKind.CtfChallenges,
            FormulaMode = ScoreFormulaMode.Excluded,
            Weight = 0m,
            RoundingDigits = 2,
            ClampNegativeToZero = true,
            EnableZeroDayPreset = false,
            ShowOnScoreboard = true,
            PublishNotice = false,
            SortOrder = 0,
            TieBreakOrder = null,
            TieBreakMetric = TieBreakMetric.Raw,
            IsArchived = false,
            CreatedAt = now,
            UpdatedAt = now
        };
    }
}

public class ScoreAdjustmentAuditLog
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    public Guid AdjustmentId { get; set; }

    [JsonIgnore]
    public ScoreAdjustment Adjustment { get; set; } = null!;

    [Required]
    public int GameId { get; set; }

    [Required]
    public int TeamId { get; set; }

    [Required]
    public int Revision { get; set; }

    [Required]
    public ScoreAdjustmentAuditAction Action { get; set; }

    public Guid? OldComponentId { get; set; }

    public Guid? NewComponentId { get; set; }

    [Column(TypeName = "numeric(18,4)")]
    public decimal? OldDelta { get; set; }

    [Column(TypeName = "numeric(18,4)")]
    public decimal? NewDelta { get; set; }

    [MaxLength(512)]
    public string? OldReason { get; set; }

    [MaxLength(512)]
    public string? NewReason { get; set; }

    public ZeroDaySeverity? OldZeroDaySeverity { get; set; }

    public ZeroDaySeverity? NewZeroDaySeverity { get; set; }

    [MaxLength(256)]
    public string? OldRelatedInfo { get; set; }

    [MaxLength(256)]
    public string? NewRelatedInfo { get; set; }

    [Required]
    public bool OldIsVoided { get; set; }

    [Required]
    public bool NewIsVoided { get; set; }

    [Required]
    [MaxLength(512)]
    public string EditComment { get; set; } = string.Empty;

    [Required]
    public Guid OperatorId { get; set; }

    [JsonIgnore]
    public UserInfo Operator { get; set; } = null!;

    [Required]
    [MaxLength(64)]
    public string OperatorName { get; set; } = string.Empty;

    [Required]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class GameScoreCalculationSnapshot
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    public int GameId { get; set; }

    [JsonIgnore]
    public Game Game { get; set; } = null!;

    [Required]
    public ScoreSnapshotTrigger TriggerType { get; set; }

    [Required]
    public bool IsArchive { get; set; }

    [Required]
    public TotalScoreMode TotalScoreMode { get; set; }

    [MaxLength(2000)]
    public string? FormulaExpression { get; set; }

    [MaxLength(512)]
    public string? Note { get; set; }

    public Guid? OperatorId { get; set; }

    [JsonIgnore]
    public UserInfo? Operator { get; set; }

    [MaxLength(64)]
    public string? OperatorName { get; set; }

    [Required]
    [Column(TypeName = "jsonb")]
    public string ComponentsMetaJson { get; set; } = "[]";

    [Required]
    [Column(TypeName = "jsonb")]
    public string TeamBreakdownJson { get; set; } = "[]";

    [Required]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
