using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using MemoryPack;

namespace GZCTF.Models.Request.Game;

/// <summary>
/// Scoreboard
/// </summary>
[MemoryPackable]
public partial class ScoreboardModel
{
    private Dictionary<ChallengeCategory, IEnumerable<ChallengeInfo>> _challenges = null!;

    [Required]
    public DateTimeOffset UpdateTimeUtc { get; set; } = DateTimeOffset.UtcNow;

    [Required]
    [JsonPropertyName("bloodBonus")]
    public long BloodBonusValue { get; set; } = BloodBonus.DefaultValue;

    [Required]
    public TotalScoreMode TotalScoreMode { get; set; } = TotalScoreMode.Disabled;

    /// <summary>总分展示小数位数（非敏感元信息，供前端格式化展示，不泄露公式）</summary>
    [Required]
    public int TotalScoreRoundingDigits { get; set; } = 2;

    public Guid? PrimarySortComponentId { get; set; }

    public Guid? DefaultTimelineComponentId { get; set; }

    [Required]
    public List<ScoreComponentMeta> ScoreComponents { get; set; } = [];

    [JsonIgnore]
    public Dictionary<int, IEnumerable<TopTimeLine>> TimeLines { get; set; } = null!;

    [JsonIgnore]
    public Dictionary<string, Dictionary<int, List<TopTimeLine>>> ComponentTimeLines { get; set; } = [];

    [JsonIgnore]
    public Dictionary<string, string> ComponentTimeLineLabels { get; set; } = [];

    [JsonIgnore]
    public Dictionary<int, ScoreboardItem> Items { get; set; } = null!;

    [JsonIgnore]
    public Dictionary<int, DivisionItem> Divisions { get; set; } = null!;

    // Internal-only MemoryPack fields (NEVER serialized to public /scoreboard JSON)
    [JsonIgnore]
    public string? InternalCustomFormula { get; set; }

    [JsonIgnore]
    public int InternalCustomFormulaRoundingDigits { get; set; } = 2;

    [JsonIgnore]
    public List<InternalScoreComponentMeta> InternalAllComponents { get; set; } = [];

    [JsonIgnore]
    public Dictionary<int, Dictionary<Guid, decimal>> InternalAllTeamRawScores { get; set; } = [];

    [Required]
    [MemoryPackIgnore]
    [JsonPropertyName("timelines")]
    public IEnumerable<TimeLineItem> TimeLineList => TimeLines.Select(x => new TimeLineItem(x.Key, x.Value));

    [Required]
    [MemoryPackIgnore]
    [JsonPropertyName("componentTimelines")]
    public IEnumerable<ComponentTimeLineGroup> ComponentTimeLineList => ComponentTimeLines.Select(kv =>
        new ComponentTimeLineGroup(
            kv.Key,
            ComponentTimeLineLabels.GetValueOrDefault(kv.Key, kv.Key),
            kv.Value.Select(d => new TimeLineItem(d.Key, d.Value))));

    [Required]
    [MemoryPackIgnore]
    [JsonPropertyName("items")]
    public IEnumerable<ScoreboardItem> ItemList => Items.Values;

    [Required]
    [MemoryPackIgnore]
    [JsonPropertyName("divisions")]
    public IEnumerable<DivisionItem> DivisionList => Divisions.Values;

    [Required]
    public Dictionary<ChallengeCategory, IEnumerable<ChallengeInfo>> Challenges
    {
        get => _challenges;
        set
        {
            _challenges = value;
            ChallengeMap = value.Values.SelectMany(x => x)
                .ToDictionary(x => x.Id, x => x);
            ChallengeCount = ChallengeMap.Count;
        }
    }

    [JsonIgnore]
    [MemoryPackIgnore]
    public Dictionary<int, ChallengeInfo> ChallengeMap { get; private set; } = null!;

    [Required]
    [MemoryPackIgnore]
    public int ChallengeCount { get; private set; }
}

public record TimeLineItem([Required] int DivisionId, [Required] IEnumerable<TopTimeLine> Teams);

public record ComponentTimeLineGroup(
    [Required] string Key,
    [Required] string Label,
    [Required] IEnumerable<TimeLineItem> Divisions);

[MemoryPackable]
public partial class ScoreComponentMeta
{
    [Required]
    public Guid Id { get; set; }

    [Required]
    public string Key { get; set; } = string.Empty;

    [Required]
    public string Name { get; set; } = string.Empty;

    [Required]
    public ScoreComponentKind Kind { get; set; }

    [Required]
    public ScoreFormulaMode FormulaMode { get; set; }

    [Required]
    public decimal Weight { get; set; }

    public decimal? MaxScore { get; set; }

    public decimal? EffectiveDenominator { get; set; }

    [Required]
    public int RoundingDigits { get; set; } = 2;

    [Required]
    public bool ShowOnScoreboard { get; set; }

    [Required]
    public bool IncludedInTotal { get; set; }

    [Required]
    public bool EnableZeroDayPreset { get; set; }

    [Required]
    public int SortOrder { get; set; }

    public int? TieBreakOrder { get; set; }

    [Required]
    public TieBreakMetric TieBreakMetric { get; set; } = TieBreakMetric.Weighted;
}

[MemoryPackable]
public partial class InternalScoreComponentMeta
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
    public decimal? FullScore { get; set; }
    public int RoundingDigits { get; set; } = 2;
    public bool ShowOnScoreboard { get; set; }
    public bool IncludedInTotal { get; set; }
    public bool ReferencedByFormula { get; set; }
    public int SortOrder { get; set; }
    public int? TieBreakOrder { get; set; }
}

[MemoryPackable]
public partial class ComponentScoreDetail
{
    [Required]
    public decimal RawScore { get; set; }

    [Required]
    public decimal WeightedScore { get; set; }

    public decimal? Denominator { get; set; }

    [Required]
    public bool IncludedInTotal { get; set; }
}

[MemoryPackable]
public partial class DivisionItem
{
    [Required]
    public int Id { get; set; }

    [Required]
    public string Name { get; set; } = string.Empty;

    [Required]
    public GamePermission DefaultPermissions { get; set; } = GamePermission.All;

    [Required]
    public Dictionary<int, DivisionChallengeItem> ChallengeConfigs { get; set; } = [];
}

[MemoryPackable]
public partial class DivisionChallengeItem
{
    [Required]
    public int ChallengeId { get; set; }

    [Required]
    public GamePermission Permissions { get; set; } = GamePermission.All;
}

[MemoryPackable]
public partial class TopTimeLine
{
    [Required]
    public int Id { get; set; }

    [Required]
    public string Name { get; set; } = string.Empty;

    [Required]
    public List<TimeLine> Items { get; set; } = null!;
}

[MemoryPackable]
public partial class TimeLine
{
    [Required]
    public DateTimeOffset Time { get; set; }

    [Required]
    public decimal Score { get; set; }
}

[MemoryPackable]
public partial class ScoreboardItem
{
    [Required]
    public int Id { get; set; }

    [Required]
    public string Name { get; set; } = string.Empty;

    public string? Bio { get; set; } = string.Empty;

    public int? DivisionId { get; set; }

    public string? Avatar { get; set; } = string.Empty;

    [Required]
    public decimal Score { get; set; }

    public decimal? TotalScore { get; set; }

    [Required]
    public decimal ZeroDayScore { get; set; }

    [Required]
    public Dictionary<Guid, ComponentScoreDetail> ComponentScores { get; set; } = [];

    [Required]
    public int Rank { get; set; }

    public int? DivisionRank { get; set; }

    [Required]
    public DateTimeOffset LastSubmissionTime { get; set; }

    [Required]
    public List<ChallengeItem> SolvedChallenges { get; set; } = [];

    [Required]
    public int SolvedCount { get; set; }

    [JsonIgnore]
    [MemoryPackIgnore]
    public int ParticipantId { get; set; }

    [JsonIgnore]
    [MemoryPackIgnore]
    public Team? TeamInfo { get; set; }

    [JsonIgnore]
    [MemoryPackIgnore]
    public HashSet<UserInfo>? Participants { get; set; }
}

[MemoryPackable]
public partial class ChallengeItem
{
    [Required]
    public int Id { get; set; }

    [Required]
    public int Score { get; set; }

    [Required]
    [JsonPropertyName("type")]
    public SubmissionType Type { get; set; }

    public string? UserName { get; set; }

    [Required]
    [JsonPropertyName("time")]
    public DateTimeOffset SubmitTimeUtc { get; set; }

    [JsonIgnore]
    [MemoryPackIgnore]
    public int ParticipantId { get; set; }
}

[MemoryPackable]
public partial class ChallengeInfo
{
    [Required]
    public int Id { get; set; }

    [Required]
    public string Title { get; set; } = string.Empty;

    [Required]
    public ChallengeCategory Category { get; set; }

    [Required]
    public int Score { get; set; }

    [Required]
    [JsonPropertyName("solved")]
    public int SolvedCount { get; set; }

    [JsonPropertyName("deadline")]
    public DateTimeOffset? DeadlineUtc { get; set; }

    [Required]
    public List<Blood> Bloods { get; set; } = [];

    [Required]
    [NotMapped]
    [MemoryPackIgnore]
    public bool DisableBloodBonus { get; set; }

    public string? Repository { get; set; }
}

[MemoryPackable]
public partial class Blood
{
    [Required]
    public int Id { get; set; }

    [Required]
    public string Name { get; set; } = string.Empty;

    public string? Avatar { get; set; } = string.Empty;

    public DateTimeOffset? SubmitTimeUtc { get; set; }
}
