using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace GZCTF.Models.Request.Game;

public class GameDetailModel
{
    /// <summary>
    /// Challenge information
    /// </summary>
    public Dictionary<ChallengeCategory, IEnumerable<ChallengeInfo>> Challenges { get; set; } = new();

    /// <summary>
    /// Number of challenges
    /// </summary>
    public int ChallengeCount { get; set; }

    /// <summary>
    /// Scoreboard information
    /// </summary>
    [JsonPropertyName("rank")]
    public ScoreboardItem? ScoreboardItem { get; set; }

    /// <summary>
    /// Team token
    /// </summary>
    [Required]
    public string TeamToken { get; set; } = string.Empty;

    /// <summary>
    /// Whether writeup submission is required
    /// </summary>
    [Required]
    public bool WriteupRequired { get; set; } = false;

    /// <summary>
    /// Writeup submission deadline
    /// </summary>
    [Required]
    public DateTimeOffset WriteupDeadline { get; set; } = DateTimeOffset.FromUnixTimeSeconds(0);

    /// <summary>
    /// 0day 提交说明 markdown 文案（ZeroDayInfo tab 渲染用）
    /// </summary>
    public string ZeroDayInfoMarkdown { get; set; } = string.Empty;

    /// <summary>
    /// 0day 加分基础倍数
    /// </summary>
    public int ZeroDayBaseScore { get; set; } = 1;

    /// <summary>
    /// 0day 提交所需 Nday Level 分数门槛。0 = 不限制
    /// </summary>
    public int ZeroDayNdayScoreRequirement { get; set; } = 200;

    /// <summary>
    /// 当前队伍 Nday Level 正分
    /// </summary>
    public int NdayScore { get; set; }

    /// <summary>
    /// 当前队伍是否达到 0day 提交门槛
    /// </summary>
    public bool CanSubmitZeroDay { get; set; }

    /// <summary>
    /// 题目冷却分钟数。0 = 不限流
    /// </summary>
    public int CooldownMinutes { get; set; } = 5;

    /// <summary>
    /// 比赛总分计算模式
    /// </summary>
    public TotalScoreMode TotalScoreMode { get; set; } = TotalScoreMode.Disabled;

    /// <summary>
    /// 主分值展示标签（Disabled 时为主排序列名称，如“现场测评”；其余模式为“总分”）
    /// </summary>
    public string? PrimaryScoreLabel { get; set; }

    /// <summary>总分展示小数位数（非敏感元信息，默认 2）</summary>
    public int TotalScoreRoundingDigits { get; set; } = 2;
}
