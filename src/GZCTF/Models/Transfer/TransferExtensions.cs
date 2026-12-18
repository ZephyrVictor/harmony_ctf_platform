namespace GZCTF.Models.Transfer;

/// <summary>
/// Extension methods for converting between domain models and transfer models
/// </summary>
public static class TransferExtensions
{
    extension(Game game)
    {
        /// <summary>
        /// Convert Game to TransferGame
        /// </summary>
        public TransferGame ToTransfer()
        {
            var transfer = new TransferGame
            {
                Title = game.Title,
                Summary = game.Summary,
                Content = game.Content,
                Hidden = game.Hidden,
                PracticeMode = game.PracticeMode,
                AcceptWithoutReview = game.AcceptWithoutReview,
                InviteCode = game.InviteCode,
                TeamMemberCountLimit = game.TeamMemberCountLimit,
                ContainerCountLimit = game.ContainerCountLimit,
                SubmissionControls = game.DailyTeamSubmissionLimit > 0 || game.CooldownMinutes > 0
                    ? new GameSubmissionControlsSection
                    {
                        DailyTeam = game.DailyTeamSubmissionLimit,
                        CooldownMinutes = game.CooldownMinutes
                    }
                    : null,
                StartTime = game.StartTimeUtc,
                EndTime = game.EndTimeUtc,
                Divisions = game.Divisions?.Select(d => d.ToTransfer()).ToList() ?? []
            };

            // Writeup configuration
            if (game.WriteupRequired || game.WriteupDeadline != DateTimeOffset.FromUnixTimeSeconds(0))
            {
                transfer.Writeup = new WriteupSection
                {
                    Required = game.WriteupRequired,
                    Deadline = game.WriteupDeadline,
                    Note = string.IsNullOrWhiteSpace(game.WriteupNote) ? null : game.WriteupNote
                };
            }

            // Blood bonus configuration
            var bloodBonus = game.BloodBonus;
            if (!bloodBonus.NoBonus)
            {
                transfer.BloodBonus = new BloodBonusSection
                {
                    First = (int)bloodBonus.FirstBlood,
                    Second = (int)bloodBonus.SecondBlood,
                    Third = (int)bloodBonus.ThirdBlood
                };
            }

            // Poster hash
            if (!string.IsNullOrWhiteSpace(game.PosterHash))
                transfer.PosterHash = game.PosterHash;

            // Multi-component scoring configuration (active components mapped by Key)
            var activeComponents = game.ScoreComponents?
                .Where(c => !c.IsArchived)
                .OrderBy(c => c.SortOrder)
                .ToList() ?? [];

            if (activeComponents.Count > 0 || game.TotalScoreMode != TotalScoreMode.Disabled)
            {
                var keyById = activeComponents.ToDictionary(c => c.Id, c => c.Key);
                transfer.Scoring = new GameScoringSection
                {
                    TotalScoreMode = game.TotalScoreMode,
                    CustomTotalFormula = game.CustomTotalFormula,
                    CustomFormulaRoundingDigits = game.CustomFormulaRoundingDigits,
                    PrimarySortComponentKey = game.PrimarySortComponentId is { } psId && keyById.TryGetValue(psId, out var psKey) ? psKey : null,
                    DefaultTimelineComponentKey = game.DefaultTimelineComponentId is { } dtId && keyById.TryGetValue(dtId, out var dtKey) ? dtKey : null,
                    Components = activeComponents.Select(c => new TransferScoreComponent
                    {
                        Key = c.Key,
                        Name = c.Name,
                        Kind = c.Kind,
                        FormulaMode = c.FormulaMode,
                        Weight = c.Weight,
                        MaxScore = c.MaxScore,
                        RoundingDigits = c.RoundingDigits,
                        ClampNegativeToZero = c.ClampNegativeToZero,
                        EnableZeroDayPreset = c.EnableZeroDayPreset,
                        ShowOnScoreboard = c.ShowOnScoreboard,
                        PublishNotice = c.PublishNotice,
                        SortOrder = c.SortOrder,
                        TieBreakOrder = c.TieBreakOrder,
                        TieBreakMetric = c.TieBreakMetric
                    }).ToList()
                };
            }

            return transfer;
        }
    }

    extension(GameChallenge challenge)
    {
        /// <summary>
        /// Convert GameChallenge to TransferChallenge
        /// </summary>
        public TransferChallenge ToTransfer()
        {
            // 检测是否有多级结构：Tracks 非空 或 LevelConfigs 包含 Level > 1
            var hasMultiLevel = (challenge.Tracks?.Count ?? 0) > 0
                || (challenge.LevelConfigs?.Any(c => c.Level > 1) ?? false);

            FlagsSection flagsSection;
            if (hasMultiLevel)
            {
                // 多级 → 写 MultiLevel，不写 Static
                flagsSection = new FlagsSection
                {
                    Template = challenge.FlagTemplate,
                    DisableBloodBonus = challenge.DisableBloodBonus,
                    EnableTrafficCapture = challenge.EnableTrafficCapture,
                    MultiLevel = new MultiLevelFlagsSection
                    {
                        Tracks = (challenge.Tracks ?? [])
                            .Select(t => new TransferTrack
                            {
                                Id = t.Id,
                                Title = t.Title,
                                FlawNo = t.FlawNo,
                                Repository = t.Repository,
                                Module = t.Module,
                                FilePath = t.FilePath,
                                Category = t.Category,
                                ReferenceUrl = t.ReferenceUrl,
                                IsEnabled = t.IsEnabled,
                                SortOrder = t.SortOrder
                            }).ToList(),
                        LevelConfigs = (challenge.LevelConfigs ?? [])
                            .Select(c => new TransferLevelConfig
                            {
                                Level = c.Level,
                                Title = c.Title,
                                Score = c.Score,
                                PenaltyScore = c.PenaltyScore,
                                // D4: 完整包含 trap/ban 答案
                                LockOnAnswers = c.LockOnAnswers ?? [],
                                BanOnAnswers = c.BanOnAnswers ?? [],
                                IsEnabled = c.IsEnabled,
                                SortOrder = c.SortOrder
                            }).ToList(),
                        Flags = challenge.Flags
                            .Where(f => string.IsNullOrWhiteSpace(challenge.FlagTemplate) ||
                                        f.FlagValue != challenge.FlagTemplate)
                            .Select(f => new TransferFlag
                            {
                                Id = f.Id,
                                FlagValue = f.FlagValue,
                                AnswerType = f.AnswerType,
                                RawAnswer = f.RawAnswer,
                                Level = f.Level,
                                TrackId = f.TrackId,
                                IsEnabled = f.IsEnabled,
                                IsVisible = f.IsVisible,
                                IsOccupied = f.IsOccupied,
                                SortOrder = f.SortOrder,
                                Attachment = f.Attachment?.ToTransfer()
                            }).ToList()
                    }
                };
            }
            else
            {
                // 单级（传统） → 写 Static，不写 MultiLevel（向后兼容）
                flagsSection = new FlagsSection
                {
                    Template = challenge.FlagTemplate,
                    DisableBloodBonus = challenge.DisableBloodBonus,
                    EnableTrafficCapture = challenge.EnableTrafficCapture,
                    // For dynamic challenges with FlagTemplate, don't export the template flag to Static list
                    // to avoid duplication during import
                    Static = challenge.Flags
                        .Where(f => string.IsNullOrWhiteSpace(challenge.FlagTemplate) ||
                                    f.FlagValue != challenge.FlagTemplate)
                        .Select(f => new StaticFlagSection { Value = f.FlagValue, Attachment = f.Attachment?.ToTransfer() })
                        .ToList()
                };
            }

            var transfer = new TransferChallenge
            {
                Id = challenge.Id,
                Title = challenge.Title,
                Content = challenge.Content,
                Category = challenge.Category,
                Type = challenge.Type,
                Enabled = challenge.IsEnabled,
                Scoring = new ScoringSection
                {
                    Original = challenge.OriginalScore,
                    MinRate = challenge.MinScoreRate,
                    Difficulty = challenge.Difficulty
                },
                Limits = new LimitsSection
                {
                    Submission = 0,
                    Deadline = challenge.DeadlineUtc,
                    DailyTeamSubmission = challenge.DailyTeamSubmissionLimit,
                    TotalTeamSubmission = challenge.TotalTeamSubmissionLimit,
                    CooldownWrongAnswerLimitOverride = challenge.CooldownWrongAnswerLimitOverride
                },
                Flags = flagsSection
            };

            // Hints
            if (challenge.Hints?.Count > 0)
            {
                transfer.Hints = challenge.Hints;
            }

            // Attachment
            if (challenge.Attachment != null)
            {
                transfer.Attachment = challenge.Attachment.ToTransfer();
            }

            // Container configuration (only for container challenges)
            if (challenge.Type.IsContainer())
            {
                transfer.Container = new ContainerSection
                {
                    Image = challenge.ContainerImage ?? string.Empty,
                    MemoryLimit = challenge.MemoryLimit ?? 64,
                    CpuCount = challenge.CPUCount ?? 1,
                    StorageLimit = challenge.StorageLimit ?? 256,
                    ExposePort = challenge.ExposePort ?? 80,
                    FileName = challenge.FileName,
                    NetworkMode = challenge.NetworkMode ?? NetworkMode.Open
                };
            }

            return transfer;
        }
    }

    extension(Attachment attachment)
    {
        /// <summary>
        /// Convert Attachment to TransferChallenge.AttachmentSection
        /// </summary>
        public AttachmentSection? ToTransfer()
        {
            if (attachment.Type == FileType.None)
                return null;

            var transfer = new AttachmentSection { Type = attachment.Type };

            switch (attachment.Type)
            {
                case FileType.Local when attachment.LocalFile != null:
                    transfer.Hash = attachment.LocalFile.Hash;
                    transfer.FileName = attachment.LocalFile.Name;
                    transfer.FileSize = attachment.LocalFile.FileSize;
                    break;
                case FileType.Remote:
                    transfer.RemoteUrl = attachment.RemoteUrl;
                    break;
                case FileType.None:
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(attachment.Type));
            }

            return transfer;
        }
    }

    extension(Division division)
    {
        /// <summary>
        /// Convert Division to TransferDivision
        /// </summary>
        public TransferDivision ToTransfer() =>
            new()
            {
                Name = division.Name,
                InviteCode = division.InviteCode,
                DefaultPermissions = PermissionsToStrings(division.DefaultPermissions),
                ChallengeConfig = division.ChallengeConfigs
                    .Select(cc => new ChallengeConfigSection
                    {
                        ChallengeId = cc.ChallengeId,
                        Permissions = PermissionsToStrings(cc.Permissions)
                    })
                    .ToList()
            };
    }

    extension(TransferGame transfer)
    {
        /// <summary>
        /// Convert TransferGame to Game
        /// </summary>
        public Game ToGame(byte[]? xorKey = null)
        {
            var game = new Game
            {
                Title = transfer.Title,
                Summary = transfer.Summary,
                Content = transfer.Content,
                Hidden = transfer.Hidden,
                PracticeMode = transfer.PracticeMode,
                AcceptWithoutReview = transfer.AcceptWithoutReview,
                InviteCode = transfer.InviteCode,
                TeamMemberCountLimit = transfer.TeamMemberCountLimit,
                ContainerCountLimit = transfer.ContainerCountLimit,
                StartTimeUtc = transfer.StartTime,
                EndTimeUtc = transfer.EndTime,
                PosterHash = transfer.PosterHash
            };

            // Generate new key pair (always generate new keys on import)
            game.GenerateKeyPair(xorKey);

            // Writeup configuration
            if (transfer.Writeup != null)
            {
                game.WriteupRequired = transfer.Writeup.Required;
                game.WriteupDeadline = transfer.Writeup.Deadline;
                game.WriteupNote = transfer.Writeup.Note ?? string.Empty;
            }
            else
            {
                game.WriteupRequired = false;
                game.WriteupDeadline = DateTimeOffset.FromUnixTimeSeconds(0);
                game.WriteupNote = string.Empty;
            }

            // Blood bonus configuration
            if (transfer.BloodBonus != null)
            {
                var bloodBonusValue = ((long)transfer.BloodBonus.First << 20)
                                      + ((long)transfer.BloodBonus.Second << 10)
                                      + transfer.BloodBonus.Third;
                game.BloodBonusValue = bloodBonusValue;
            }
            else
            {
                game.BloodBonusValue = 0; // No bonus
            }

            return game;
        }
    }

    extension(TransferChallenge transfer)
    {
        /// <summary>
        /// Convert TransferChallenge to GameChallenge
        /// </summary>
        /// <remarks>
        /// Note: This does NOT set the GameId or create the attachment/flag entities.
        /// Those should be handled separately during the import process.
        /// </remarks>
        public GameChallenge ToChallenge()
        {
            var challenge = new GameChallenge
            {
                Title = transfer.Title,
                Content = transfer.Content,
                Category = transfer.Category,
                Type = transfer.Type,
                IsEnabled = transfer.Enabled,
                OriginalScore = transfer.Scoring.Original,
                MinScoreRate = transfer.Scoring.MinRate,
                Difficulty = transfer.Scoring.Difficulty,
                DeadlineUtc = transfer.Limits.Deadline,
                DailyTeamSubmissionLimit = transfer.Limits.DailyTeamSubmission,
                TotalTeamSubmissionLimit = transfer.Limits.TotalTeamSubmission,
                CooldownWrongAnswerLimitOverride = transfer.Limits.CooldownWrongAnswerLimitOverride,
                DailyTeamSubmissionLimitMode = transfer.Limits.DailyTeamSubmission > 0
                    ? SubmissionControlLimitMode.Custom
                    : SubmissionControlLimitMode.Unlimited,
                TotalTeamSubmissionLimitMode = transfer.Limits.TotalTeamSubmission > 0
                    ? SubmissionControlLimitMode.Custom
                    : SubmissionControlLimitMode.Unlimited,
                CooldownWrongAnswerLimitMode = transfer.Limits.CooldownWrongAnswerLimitOverride > 0
                    ? SubmissionControlLimitMode.Custom
                    : SubmissionControlLimitMode.InheritDefault,
                FlagTemplate = transfer.Flags.Template,
                DisableBloodBonus = transfer.Flags.DisableBloodBonus,
                EnableTrafficCapture = transfer.Flags.EnableTrafficCapture,
                Hints = transfer.Hints
            };

            // Container configuration
            if (transfer.Container == null)
                return challenge;

            challenge.ContainerImage = transfer.Container.Image;
            challenge.MemoryLimit = transfer.Container.MemoryLimit;
            challenge.CPUCount = transfer.Container.CpuCount;
            challenge.StorageLimit = transfer.Container.StorageLimit;
            challenge.ExposePort = transfer.Container.ExposePort;
            challenge.FileName = transfer.Container.FileName;
            challenge.NetworkMode = transfer.Container.NetworkMode;

            return challenge;
        }
    }

    extension(StaticFlagSection transfer)
    {
        /// <summary>
        /// Create ChallengeFlag from static flag transfer
        /// </summary>
        public ChallengeFlag ToChallengeFlag() =>
            new() { FlagValue = transfer.Value, IsOccupied = false };
    }

    /// <summary>
    /// Convert GamePermission enum to string array
    /// </summary>
    public static List<string> PermissionsToStrings(GamePermission permissions)
    {
        switch (permissions)
        {
            // Special cases
            case GamePermission.All:
                return ["All"];
            case 0:
                return ["None"];
        }

        // Extract individual flags
        var result = from value in Enum.GetValues<GamePermission>()
                     where value is not (0 or GamePermission.All)
                     where permissions.HasFlag(value)
                     select value.ToString();

        return result.ToList();
    }

    /// <summary>
    /// Convert string array to GamePermission enum
    /// </summary>
    public static GamePermission StringsToPermissions(List<string>? permissionStrings)
    {
        if (permissionStrings == null || permissionStrings.Count == 0)
            return 0;

        // Special cases
        if (permissionStrings.Contains("All"))
            return GamePermission.All;

        if (permissionStrings.Contains("None"))
            return 0;

        // Combine individual flags
        var validPermissions = permissionStrings
            .Select(str => Enum.TryParse<GamePermission>(str, out var value) ? value : (GamePermission?)null)
            .Where(value => value.HasValue)
            .Select(value => value!.Value);

        return validPermissions.Aggregate<GamePermission, GamePermission>(0,
            (current, value) => current | value);
    }
}
