using System.ComponentModel.DataAnnotations;
using GZCTF.Models.Data;

namespace GZCTF.Models.Request.Edit;

/// <summary>创建调分记录请求</summary>
public class ScoreAdjustmentCreateModel
{
    /// <summary>所属评分项 ID（LegacySum 老调用方省略时自动回落至 zeroday 项）</summary>
    public Guid? ComponentId { get; set; }

    /// <summary>队伍 ID</summary>
    public int TeamId { get; set; }

    /// <summary>分值变化：正=加分，负=扣分（支持精确小数，最多 4 位）</summary>
    public decimal Delta { get; set; }

    /// <summary>理由</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>类别：Manual 直接录入精确分值 / ZeroDayBonus 按 0day 严重等级算分</summary>
    public ScoreAdjustmentCategory Category { get; set; } = ScoreAdjustmentCategory.Manual;

    /// <summary>0day 加分级别。Category=ZeroDayBonus 时必填</summary>
    public ZeroDaySeverity? ZeroDaySeverity { get; set; }

    /// <summary>附加信息（如 CVE 编号、评委备注等）</summary>
    public string? RelatedInfo { get; set; }

    /// <summary>是否发送全员公告；null 时沿用所属评分项默认配置</summary>
    public bool? PublishNotice { get; set; }
}

/// <summary>直接编辑已有调分记录请求</summary>
public class ScoreAdjustmentUpdateModel
{
    /// <summary>乐观锁版本号（必须等于当前记录 Revision）</summary>
    public int ExpectedRevision { get; set; }

    /// <summary>目标评分项 ID</summary>
    public Guid ComponentId { get; set; }

    /// <summary>分值变化（Category=Manual 时生效）</summary>
    public decimal Delta { get; set; }

    /// <summary>理由</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>类别</summary>
    public ScoreAdjustmentCategory Category { get; set; } = ScoreAdjustmentCategory.Manual;

    /// <summary>0day 级别</summary>
    public ZeroDaySeverity? ZeroDaySeverity { get; set; }

    /// <summary>附加信息</summary>
    public string? RelatedInfo { get; set; }

    /// <summary>本次修改说明（必填，写入不可篡改审计日志）</summary>
    [Required]
    public string EditComment { get; set; } = string.Empty;

    /// <summary>是否补发一条更正公告（默认 false，原公告保持不动）</summary>
    public bool PublishCorrectionNotice { get; set; }
}

/// <summary>软作废 / 恢复请求</summary>
public class ScoreAdjustmentVoidModel
{
    public int ExpectedRevision { get; set; }

    [Required]
    public string EditComment { get; set; } = string.Empty;

    public bool PublishCorrectionNotice { get; set; }
}

/// <summary>比赛级总分模式与默认列配置</summary>
public class GameScoreConfigUpdateModel
{
    public TotalScoreMode TotalScoreMode { get; set; } = TotalScoreMode.Disabled;
    public Guid? PrimarySortComponentId { get; set; }
    public Guid? DefaultTimelineComponentId { get; set; }
    public string? CustomTotalFormula { get; set; }
    public int CustomFormulaRoundingDigits { get; set; } = 2;
}

public class FormulaPreviewRequestModel
{
    public string Formula { get; set; } = string.Empty;
    public int RoundingDigits { get; set; } = 2;
}

/// <summary>新增/更新评分项请求</summary>
public class ScoreComponentUpsertModel
{
    public string? Key { get; set; }
    public string Name { get; set; } = string.Empty;
    public ScoreFormulaMode FormulaMode { get; set; } = ScoreFormulaMode.Excluded;
    public decimal Weight { get; set; }
    public decimal? MaxScore { get; set; }
    public int RoundingDigits { get; set; } = 2;
    public bool ClampNegativeToZero { get; set; } = true;
    public bool EnableZeroDayPreset { get; set; }
    public bool ShowOnScoreboard { get; set; } = true;
    public bool PublishNotice { get; set; }
    public int? SortOrder { get; set; }
    public int? TieBreakOrder { get; set; }
    public TieBreakMetric TieBreakMetric { get; set; } = TieBreakMetric.Weighted;
}

public class ScoreComponentReorderItem
{
    public Guid Id { get; set; }
    public int SortOrder { get; set; }
    public int? TieBreakOrder { get; set; }
    public TieBreakMetric? TieBreakMetric { get; set; }
}

public class ScoreComponentReorderModel
{
    public List<ScoreComponentReorderItem> Items { get; set; } = [];
}

public class ScoreComponentArchiveModel
{
    public bool IsArchived { get; set; }
}

public class ScoreSnapshotCreateModel
{
    public string? Note { get; set; }
}
