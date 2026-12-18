using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;

namespace GZCTF.Models.Data;

[Index(nameof(GameId))]
[Index(nameof(TeamId))]
[Index(nameof(Category))]
[Index(nameof(CreatedAt))]
public class ScoreAdjustment
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    public int GameId { get; set; }

    [JsonIgnore]
    public Game Game { get; set; } = null!;

    [Required]
    public int TeamId { get; set; }

    [JsonIgnore]
    public Team Team { get; set; } = null!;

    [Required]
    public Guid ComponentId { get; set; }

    [JsonIgnore]
    public GameScoreComponent Component { get; set; } = null!;

    /// <summary>
    /// 分值变化：正数=加分，负数=扣分（支持精确小数，最多 4 位）
    /// </summary>
    [Required]
    [Column(TypeName = "numeric(18,4)")]
    public decimal Delta { get; set; }

    [Required]
    [MaxLength(512)]
    public string Reason { get; set; } = string.Empty;

    [Required]
    public ScoreAdjustmentCategory Category { get; set; } = ScoreAdjustmentCategory.Manual;

    /// <summary>
    /// 0day 加分级别，非 0day 记录为空
    /// </summary>
    public ZeroDaySeverity? ZeroDaySeverity { get; set; }

    /// <summary>
    /// 0day 加分用：CVE 编号等附加信息
    /// </summary>
    [MaxLength(256)]
    public string? RelatedInfo { get; set; }

    /// <summary>
    /// 软作废标记；作废后不参与计分与统计，仍保留于审计历史中
    /// </summary>
    [Required]
    public bool IsVoided { get; set; }

    /// <summary>
    /// 乐观锁版本号：创建时为 1，每次编辑/作废/恢复递增 +1，与最新一条审计日志 Revision 严格一致
    /// </summary>
    [Required]
    public int Revision { get; set; } = 1;

    [Required]
    public Guid OperatorId { get; set; }

    [JsonIgnore]
    public UserInfo Operator { get; set; } = null!;

    [Required]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Guid? UpdatedById { get; set; }

    [JsonIgnore]
    public UserInfo? UpdatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    [JsonIgnore]
    public List<ScoreAdjustmentAuditLog> AuditLogs { get; set; } = [];
}

[JsonConverter(typeof(JsonStringEnumConverter<ScoreAdjustmentCategory>))]
public enum ScoreAdjustmentCategory
{
    Manual,
    ZeroDayBonus
}

[JsonConverter(typeof(JsonStringEnumConverter<ZeroDaySeverity>))]
public enum ZeroDaySeverity
{
    Critical,
    High,
    Medium,
    Low
}
