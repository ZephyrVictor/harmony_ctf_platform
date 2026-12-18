using System.Text.Json;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace GZCTF.Models;

public class AppDbContext(DbContextOptions<AppDbContext> options) :
    IdentityDbContext<UserInfo, IdentityRole<Guid>, Guid>(options), IDataProtectionKeyContext
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        TypeInfoResolver = new AppJsonSerializerContext()
    };

    public DbSet<Post> Posts { get; set; } = null!;
    public DbSet<Game> Games { get; set; } = null!;
    public DbSet<Team> Teams { get; set; } = null!;
    public DbSet<Config> Configs { get; set; } = null!;
    public DbSet<LogModel> Logs { get; set; } = null!;
    public DbSet<Division> Divisions { get; set; } = null!;
    public DbSet<LocalFile> Files { get; set; } = null!;
    public DbSet<CheatInfo> CheatInfo { get; set; } = null!;
    public DbSet<Container> Containers { get; set; } = null!;
    public DbSet<GameEvent> GameEvents { get; set; } = null!;
    public DbSet<Submission> Submissions { get; set; } = null!;
    public DbSet<Attachment> Attachments { get; set; } = null!;
    public DbSet<GameNotice> GameNotices { get; set; } = null!;
    public DbSet<Participation> Participations { get; set; } = null!;
    public DbSet<GameInstance> GameInstances { get; set; } = null!;
    public DbSet<GameChallenge> GameChallenges { get; set; } = null!;
    public DbSet<FirstSolve> FirstSolves { get; set; } = null!;
    public DbSet<ExerciseInstance> ExerciseInstances { get; set; } = null!;
    public DbSet<ExerciseChallenge> ExerciseChallenges { get; set; } = null!;
    public DbSet<UserParticipation> UserParticipations { get; set; } = null!;
    public DbSet<ExerciseDependency> ExerciseDependencies { get; set; } = null!;
    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; } = null!;
    public DbSet<ApiToken> ApiTokens { get; set; } = null!;
    public DbSet<ChallengeFlag> ChallengeFlags { get; set; } = null!;
    public DbSet<ChallengePenalty> ChallengePenalties { get; set; } = null!;
    public DbSet<SubmissionRecord> SubmissionRecords { get; set; } = null!;
    public DbSet<Ticket> Tickets { get; set; } = null!;
    public DbSet<TicketAttachment> TicketAttachments { get; set; } = null!;
    public DbSet<BigScreenEvent> BigScreenEvents { get; set; } = null!;
    public DbSet<CompetitionSetting> CompetitionSettings { get; set; } = null!;
    public DbSet<ScoreAdjustment> ScoreAdjustments { get; set; } = null!;
    public DbSet<GameScoreComponent> GameScoreComponents { get; set; } = null!;
    public DbSet<ScoreAdjustmentAuditLog> ScoreAdjustmentAuditLogs { get; set; } = null!;
    public DbSet<GameScoreCalculationSnapshot> GameScoreCalculationSnapshots { get; set; } = null!;
    public DbSet<ChallengeTrack> ChallengeTracks { get; set; } = null!;
    public DbSet<ChallengeLevelConfig> ChallengeLevelConfigs { get; set; } = null!;
    public DbSet<ChallengeLockState> ChallengeLockStates { get; set; } = null!;
    public DbSet<ChallengeTrackLevelBanState> ChallengeTrackLevelBanStates { get; set; } = null!;
    public DbSet<ChallengeCooldownState> ChallengeCooldownStates { get; set; } = null!;

    private static ValueConverter<T?, string> GetJsonConverter<T>() where T : class, new() =>
        new(
            v => JsonSerializer.Serialize(v ?? new(), JsonOptions),
            v => JsonSerializer.Deserialize<T>(v, JsonOptions)
        );

    private static ValueComparer<TList> GetEnumerableComparer<TList, T>()
        where T : notnull
        where TList : IEnumerable<T>, new() =>
        new(
            (c1, c2) => (c1 == null && c2 == null) || (c2 != null && c1 != null && c1.SequenceEqual(c2)),
            c => c.Aggregate(0, (a, v) => HashCode.Combine(a, v.GetHashCode())));

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // var setConverter = GetJsonConverter<HashSet<string>>();
        // var setComparer = GetEnumerableComparer<HashSet<string>, string>();
        var listConverter = GetJsonConverter<List<string>>();
        var listComparer = GetEnumerableComparer<List<string>, string>();

        builder.Entity<UserInfo>(entity =>
        {
            entity.Property(e => e.Role)
                .HasConversion<int>();

            entity.Property(e => e.UserName)
                .HasMaxLength(16);

            entity.Property(e => e.ExerciseVisible)
                .HasDefaultValue(true);

            entity.HasMany(e => e.Submissions)
                .WithOne(e => e.User)
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<Game>(entity =>
        {
            entity.Property(e => e.ZeroDayBaseScore)
                .HasDefaultValue(1);

            entity.Property(e => e.DailyTeamSubmissionLimit)
                .HasDefaultValue(0);
            entity.Property(e => e.ChallengeCooldownWrongAnswerLimitFactor)
                .HasDefaultValue(5);
            entity.Property(e => e.ChallengeDailyTeamSubmissionLimitFactor)
                .HasDefaultValue(20);
            entity.Property(e => e.ChallengeTotalTeamSubmissionLimitFactor)
                .HasDefaultValue(200);

            entity.Property(e => e.TotalScoreMode)
                .HasConversion<string>()
                .HasMaxLength(20)
                .HasDefaultValue(TotalScoreMode.Disabled);
            entity.Property(e => e.CustomTotalFormula)
                .HasMaxLength(2000);
            entity.Property(e => e.CustomFormulaRoundingDigits)
                .HasDefaultValue(2);

            entity.HasMany(e => e.GameEvents)
                .WithOne(e => e.Game)
                .HasForeignKey(e => e.GameId);

            entity.HasMany(e => e.GameNotices)
                .WithOne(e => e.Game)
                .HasForeignKey(e => e.GameId);

            entity.HasMany(e => e.Challenges)
                .WithOne(e => e.Game)
                .HasForeignKey(e => e.GameId);

            entity.HasMany(e => e.Submissions)
                .WithOne(e => e.Game)
                .HasForeignKey(e => e.GameId);

            entity.HasMany(e => e.Divisions)
                .WithOne(e => e.Game)
                .HasForeignKey(e => e.GameId);

            entity.HasMany(e => e.Teams)
                .WithMany(e => e.Games)
                .UsingEntity<Participation>(
                    e => e.HasOne(p => p.Team)
                        .WithMany(t => t.Participations)
                        .HasForeignKey(p => p.TeamId),
                    e => e.HasOne(p => p.Game)
                        .WithMany(g => g.Participations)
                        .HasForeignKey(p => p.GameId)
                );
        });

        builder.Entity<Post>(entity =>
        {
            entity.HasOne(e => e.Author)
                .WithMany()
                .HasForeignKey(e => e.AuthorId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.Property(e => e.Tags)
                .HasConversion(listConverter)
                .Metadata
                .SetValueComparer(listComparer);

            entity.Navigation(e => e.Author).AutoInclude();
        });

        builder.Entity<Team>(entity =>
        {
            entity.HasMany(e => e.Members)
                .WithMany(e => e.Teams);

            entity.HasOne(e => e.Captain)
                .WithMany()
                .HasForeignKey(e => e.CaptainId);

            entity.HasOne(e => e.Captain)
                .WithMany()
                .HasForeignKey(e => e.CaptainId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Participation>(entity =>
        {
            entity.Property(e => e.Status)
                .HasConversion<int>();

            entity.HasMany(e => e.Instances).WithOne();

            entity.HasMany(e => e.Submissions)
                .WithOne(e => e.Participation)
                .HasForeignKey(e => e.ParticipationId);

            entity.HasMany(e => e.FirstSolves)
                .WithOne(e => e.Participation)
                .HasForeignKey(e => e.ParticipationId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasMany(e => e.Members)
                .WithOne(e => e.Participation)
                .HasForeignKey(e => e.ParticipationId);

            entity.HasOne(e => e.Writeup)
                .WithMany();

            entity.HasOne(e => e.Division)
                .WithMany()
                .HasForeignKey(e => e.DivisionId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.Navigation(e => e.Game).AutoInclude();
            entity.Navigation(e => e.Team).AutoInclude();
            entity.Navigation(e => e.Members).AutoInclude();
            entity.Navigation(e => e.Writeup).AutoInclude();

            entity.HasMany(e => e.Challenges)
                .WithMany(e => e.Teams)
                .UsingEntity<GameInstance>(
                    e => e.HasOne(i => i.Challenge)
                        .WithMany(c => c.Instances)
                        .HasForeignKey(i => i.ChallengeId),
                    e => e.HasOne(i => i.Participation)
                        .WithMany(p => p.Instances)
                        .HasForeignKey(i => i.ParticipationId)
                        .OnDelete(DeleteBehavior.Cascade),
                    e => e.HasKey(i => new { i.ChallengeId, i.ParticipationId })
                );
        });

        builder.Entity<GameInstance>(entity =>
        {
            entity.HasOne(e => e.FlagContext)
                .WithMany()
                .HasForeignKey(e => e.FlagId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(e => e.Container)
                .WithOne(e => e.GameInstance)
                .HasForeignKey<Container>(e => e.GameInstanceId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.Navigation(e => e.Container).AutoInclude();
            entity.Navigation(e => e.Challenge).AutoInclude();
        });

        builder.Entity<ExerciseInstance>(entity =>
        {
            entity.HasOne(e => e.Container)
                .WithOne(e => e.ExerciseInstance)
                .HasForeignKey<Container>(e => e.ExerciseInstanceId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasOne(e => e.FlagContext)
                .WithMany()
                .HasForeignKey(e => e.FlagId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.Navigation(e => e.Container).AutoInclude();
            entity.Navigation(e => e.Exercise).AutoInclude();
        });

        builder.Entity<Container>(entity =>
        {
            entity.HasOne(e => e.GameInstance)
                .WithOne(e => e.Container)
                .HasForeignKey<GameInstance>(e => e.ContainerId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(e => e.ExerciseInstance)
                .WithOne(e => e.Container)
                .HasForeignKey<ExerciseInstance>(e => e.ContainerId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<GameChallenge>(entity =>
        {
            entity.Property(e => e.Hints)
                .HasConversion(listConverter)
                .Metadata
                .SetValueComparer(listComparer);

            entity.Property(e => e.NetworkMode)
                .HasConversion<byte>()
                .HasDefaultValue(NetworkMode.Open);

            entity.HasMany(e => e.Flags)
                .WithOne(e => e.Challenge)
                .HasForeignKey(e => e.ChallengeId);

            entity.HasMany(e => e.Submissions)
                .WithOne(e => e.GameChallenge)
                .HasForeignKey(e => e.ChallengeId);

            entity.HasMany(e => e.FirstSolves)
                .WithOne(e => e.Challenge)
                .HasForeignKey(e => e.ChallengeId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Attachment)
                .WithMany()
                .HasForeignKey(e => e.AttachmentId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(e => e.TestContainer)
                .WithMany()
                .HasForeignKey(e => e.TestContainerId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.Navigation(e => e.Attachment).AutoInclude();
            entity.Navigation(e => e.TestContainer).AutoInclude();

            entity.Property(e => e.DailyTeamSubmissionLimit)
                .HasDefaultValue(0);
            entity.Property(e => e.TotalTeamSubmissionLimit)
                .HasDefaultValue(0);
            entity.Property(e => e.CooldownWrongAnswerLimitOverride)
                .HasDefaultValue(0);
            entity.Property(e => e.DailyTeamSubmissionLimitMode)
                .HasConversion<int>()
                .HasDefaultValue(SubmissionControlLimitMode.InheritDefault);
            entity.Property(e => e.TotalTeamSubmissionLimitMode)
                .HasConversion<int>()
                .HasDefaultValue(SubmissionControlLimitMode.InheritDefault);
            entity.Property(e => e.CooldownWrongAnswerLimitMode)
                .HasConversion<int>()
                .HasDefaultValue(SubmissionControlLimitMode.InheritDefault);

            entity.HasIndex(e => e.GameId);

            entity.HasMany(e => e.DivisionConfigs)
                .WithOne(e => e.Challenge)
                .HasForeignKey(e => e.ChallengeId);
        });

        builder.Entity<Division>(entity =>
        {
            entity.HasMany(e => e.ChallengeConfigs)
                .WithOne(e => e.Division)
                .HasForeignKey(e => e.DivisionId);
        });

        builder.Entity<ExerciseChallenge>(entity =>
        {
            entity.Property(e => e.Hints)
                .HasConversion(listConverter)
                .Metadata
                .SetValueComparer(listComparer);

            entity.Property(e => e.NetworkMode)
                .HasConversion<byte>()
                .HasDefaultValue(NetworkMode.Open);

            entity.HasOne(e => e.Attachment)
                .WithMany()
                .HasForeignKey(e => e.AttachmentId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.Property(e => e.Tags)
                .HasConversion(listConverter)
                .Metadata
                .SetValueComparer(listComparer);

            entity.HasMany(e => e.Flags)
                .WithOne(e => e.Exercise)
                .HasForeignKey(e => e.ExerciseId);

            entity.HasOne(e => e.TestContainer)
                .WithMany()
                .HasForeignKey(e => e.TestContainerId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasMany(e => e.Dependencies)
                .WithMany()
                .UsingEntity<ExerciseDependency>(
                    l => l.HasOne(e => e.Target).WithMany().HasForeignKey(e => e.TargetId),
                    r => r.HasOne(e => e.Source).WithMany().HasForeignKey(e => e.SourceId)
                );

            entity.Navigation(e => e.Attachment).AutoInclude();
            entity.Navigation(e => e.TestContainer).AutoInclude();
        });

        builder.Entity<Submission>(entity =>
        {
            entity.Property(e => e.Status).HasConversion<string>();

            entity.HasIndex(e => new { e.GameId, e.ParticipationId, e.SubmitTimeUtc });
            entity.HasIndex(e => new { e.GameId, e.ParticipationId, e.ChallengeId, e.SubmitTimeUtc });

            entity.Navigation(e => e.Team).AutoInclude();
            entity.Navigation(e => e.User).AutoInclude();
            entity.Navigation(e => e.GameChallenge).AutoInclude();
        });

        builder.Entity<Attachment>(entity =>
        {
            entity.HasOne(e => e.LocalFile)
                .WithMany()
                .HasForeignKey(e => e.LocalFileId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.Navigation(e => e.LocalFile).AutoInclude();
        });

        builder.Entity<TicketAttachment>(entity =>
        {
            entity.HasOne(e => e.Ticket)
                .WithMany(e => e.Attachments)
                .HasForeignKey(e => e.TicketId);

            entity.HasOne(e => e.LocalFile)
                .WithMany()
                .HasForeignKey(e => e.LocalFileId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(e => e.Uploader)
                .WithMany()
                .HasForeignKey(e => e.UploaderId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.Navigation(e => e.LocalFile).AutoInclude();
        });

        builder.Entity<GameNotice>(entity =>
        {
            entity.Property(e => e.Values)
                .HasConversion(listConverter)
                .Metadata
                .SetValueComparer(listComparer);
        });

        builder.Entity<GameEvent>(entity =>
        {
            entity.Property(e => e.Values)
                .HasConversion(listConverter)
                .Metadata
                .SetValueComparer(listComparer);

            entity.HasOne(e => e.Team)
                .WithMany()
                .HasForeignKey(e => e.TeamId);

            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId);

            entity.Navigation(e => e.Team).AutoInclude();
            entity.Navigation(e => e.User).AutoInclude();
        });

        builder.Entity<CheatInfo>(entity =>
        {
            entity.HasOne(e => e.Game)
                .WithMany()
                .HasForeignKey(e => e.GameId);

            entity.HasOne(e => e.SourceTeam)
                .WithMany()
                .HasForeignKey(e => e.SourceTeamId);

            entity.HasOne(e => e.SubmitTeam)
                .WithMany()
                .HasForeignKey(e => e.SubmitTeamId);

            entity.HasOne(e => e.Submission)
                .WithMany()
                .HasForeignKey(e => e.SubmissionId);

            entity.HasKey(e => e.SubmissionId);
        });

        builder.Entity<FirstSolve>(entity =>
        {
            entity.HasKey(e => new { e.ParticipationId, e.ChallengeId });

            entity.HasOne(e => e.Submission)
                .WithMany()
                .HasForeignKey(e => e.SubmissionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<UserParticipation>(entity =>
        {
            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId);

            entity.HasOne(e => e.Team)
                .WithMany()
                .HasForeignKey(e => e.TeamId);

            entity.HasOne(e => e.Game)
                .WithMany()
                .HasForeignKey(e => e.GameId);

            entity.HasKey(e => new { e.GameId, e.TeamId, e.UserId });
        });

        builder.Entity<ApiToken>(entity =>
        {
            entity.HasOne(e => e.Creator)
                .WithMany()
                .HasForeignKey(e => e.CreatorId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<LogModel>(entity =>
        {
            entity.Property(e => e.Status)
                .HasConversion<string>()
                .HasMaxLength(Limits.MaxLogStatusLength);
        });

        builder.Entity<ChallengeFlag>(entity =>
        {
            entity.Property(e => e.AnswerType)
                .HasConversion<byte>()
                .HasDefaultValue(ChallengeFlagAnswerType.Exact);

            entity.Property(e => e.RawAnswer)
                .HasDefaultValue(string.Empty);

            entity.Property(e => e.NormalizedAnswerKey)
                .HasDefaultValue(string.Empty);

            entity.Property(e => e.IsVisible)
                .HasDefaultValue(true);

            entity.Property(e => e.IsEnabled)
                .HasDefaultValue(true);

            entity.HasIndex(e => new { e.ChallengeId, e.FlagValue });
            entity.HasIndex(e => new { e.ChallengeId, e.NormalizedAnswerKey });

            entity.HasOne(e => e.Challenge)
                .WithMany(c => c.Flags)
                .HasForeignKey(e => e.ChallengeId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Exercise)
                .WithMany(c => c.Flags)
                .HasForeignKey(e => e.ExerciseId);

            entity.HasOne(e => e.Attachment)
                .WithMany()
                .HasForeignKey(e => e.AttachmentId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.Navigation(e => e.Attachment).AutoInclude();

            entity.HasMany(e => e.SubmissionRecords)
                .WithOne(e => e.MatchedFlag)
                .HasForeignKey(e => e.MatchedFlagId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<ChallengePenalty>(entity =>
        {
            entity.HasOne(e => e.Challenge)
                .WithMany()
                .HasForeignKey(e => e.ChallengeId);
        });

        builder.Entity<SubmissionRecord>(entity =>
        {
            entity.HasOne(e => e.Submission)
                .WithOne(s => s.SubmissionRecord)
                .HasForeignKey<SubmissionRecord>(e => e.SubmissionId);

            entity.HasIndex(e => e.IsPenalty)
                .HasFilter("\"IsPenalty\" = true");

            entity.HasIndex(e => e.GameId);

            entity.HasIndex(e => new { e.ChallengeId, e.ParticipationId });

            entity.HasIndex(e => new { e.ParticipationId, e.ChallengeId, e.TrackId, e.Level })
                .HasFilter("\"ParticipationId\" IS NOT NULL AND \"TrackId\" IS NOT NULL AND \"ScoreChange\" > 0");

            entity.ToTable(t => t.HasCheckConstraint(
                "CK_SubmissionRecord_Penalty_NullFlag",
                "\"IsPenalty\" = false OR \"MatchedFlagId\" IS NULL"));

            entity.ToTable(t => t.HasCheckConstraint(
                "CK_SubmissionRecord_NonPenalty_RequiresFlag",
                "\"IsPenalty\" = true OR (\"ScoreChange\" >= 0)"));
        });

        builder.Entity<Ticket>(entity =>
        {
            entity.HasIndex(e => e.SubmissionId).IsUnique();

            entity.HasOne(e => e.Submission)
                .WithMany()
                .HasForeignKey(e => e.SubmissionId);

            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.Reviewer)
                .WithMany()
                .HasForeignKey(e => e.ReviewerId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.Property(e => e.Status)
                .HasConversion<string>()
                .HasMaxLength(20);

            entity.ToTable(t => t.HasCheckConstraint(
                "CK_Ticket_Pending_Nulls",
                "\"Status\" <> 'Pending' OR (\"ReviewerId\" IS NULL AND \"ReviewComment\" IS NULL AND \"RefundScore\" = 0 AND \"BonusScore\" = 0 AND \"ReviewedAt\" IS NULL)"));

            entity.ToTable(t => t.HasCheckConstraint(
                "CK_Ticket_Resolved_Reviewer",
                "\"Status\" IN ('Pending') OR (\"ReviewerId\" IS NOT NULL AND \"ReviewedAt\" IS NOT NULL)"));

            entity.ToTable(t => t.HasCheckConstraint(
                "CK_Ticket_Rejected_Comment",
                "\"Status\" <> 'Rejected' OR \"ReviewComment\" IS NOT NULL"));

            entity.ToTable(t => t.HasCheckConstraint(
                "CK_Ticket_Approved_Scores",
                "\"Status\" <> 'Approved' OR (\"RefundScore\" >= 0 AND \"BonusScore\" >= 0)"));
        });

        builder.Entity<BigScreenEvent>(entity =>
        {
            entity.Property(e => e.EventType)
                .HasConversion<string>()
                .HasMaxLength(30);

            entity.HasOne(e => e.Challenge)
                .WithMany()
                .HasForeignKey(e => e.ChallengeId);

            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<CompetitionSetting>(entity =>
        {
            entity.Property(e => e.Key).HasMaxLength(100);
        });

        builder.Entity<GameScoreComponent>(entity =>
        {
            entity.HasOne(e => e.Game)
                .WithMany(g => g.ScoreComponents)
                .HasForeignKey(e => e.GameId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => new { e.GameId, e.Key })
                .IsUnique()
                .HasDatabaseName("IX_GameScoreComponents_GameId_Key");

            entity.HasIndex(e => e.GameId)
                .IsUnique()
                .HasFilter("\"Kind\" = 'CtfChallenges'")
                .HasDatabaseName("IX_GameScoreComponents_GameId_CtfUnique");

            entity.HasIndex(e => new { e.GameId, e.SortOrder });

            entity.Property(e => e.Kind)
                .HasConversion<string>()
                .HasMaxLength(32);

            entity.Property(e => e.FormulaMode)
                .HasConversion<string>()
                .HasMaxLength(32);

            entity.Property(e => e.TieBreakMetric)
                .HasConversion<string>()
                .HasMaxLength(16);

            entity.Property(e => e.Weight)
                .HasColumnType("numeric(18,4)");

            entity.Property(e => e.MaxScore)
                .HasColumnType("numeric(18,4)");
        });

        builder.Entity<ScoreAdjustment>(entity =>
        {
            entity.HasOne(e => e.Game)
                .WithMany()
                .HasForeignKey(e => e.GameId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Team)
                .WithMany()
                .HasForeignKey(e => e.TeamId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Component)
                .WithMany()
                .HasForeignKey(e => e.ComponentId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.Operator)
                .WithMany()
                .HasForeignKey(e => e.OperatorId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.UpdatedBy)
                .WithMany()
                .HasForeignKey(e => e.UpdatedById)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(e => new { e.GameId, e.TeamId });
            entity.HasIndex(e => new { e.GameId, e.Category });
            entity.HasIndex(e => new { e.GameId, e.ComponentId, e.IsVoided });

            entity.Property(e => e.Delta)
                .HasColumnType("numeric(18,4)");

            entity.Property(e => e.IsVoided)
                .HasDefaultValue(false);

            entity.Property(e => e.Revision)
                .HasDefaultValue(1)
                .IsConcurrencyToken();

            entity.Property(e => e.Category)
                .HasConversion<string>()
                .HasMaxLength(20);

            entity.Property(e => e.ZeroDaySeverity)
                .HasConversion<string>()
                .HasMaxLength(20);
        });

        builder.Entity<ScoreAdjustmentAuditLog>(entity =>
        {
            entity.HasOne(e => e.Adjustment)
                .WithMany(a => a.AuditLogs)
                .HasForeignKey(e => e.AdjustmentId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Operator)
                .WithMany()
                .HasForeignKey(e => e.OperatorId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(e => new { e.AdjustmentId, e.Revision })
                .IsUnique()
                .HasDatabaseName("IX_ScoreAdjustmentAuditLogs_AdjustmentId_Revision");

            entity.HasIndex(e => new { e.GameId, e.CreatedAt });

            entity.Property(e => e.Action)
                .HasConversion<string>()
                .HasMaxLength(20);

            entity.Property(e => e.OldZeroDaySeverity)
                .HasConversion<string>()
                .HasMaxLength(20);

            entity.Property(e => e.NewZeroDaySeverity)
                .HasConversion<string>()
                .HasMaxLength(20);

            entity.Property(e => e.OldDelta)
                .HasColumnType("numeric(18,4)");

            entity.Property(e => e.NewDelta)
                .HasColumnType("numeric(18,4)");
        });

        builder.Entity<GameScoreCalculationSnapshot>(entity =>
        {
            entity.HasOne(e => e.Game)
                .WithMany()
                .HasForeignKey(e => e.GameId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Operator)
                .WithMany()
                .HasForeignKey(e => e.OperatorId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(e => e.GameId)
                .IsUnique()
                .HasFilter("\"IsArchive\" = false")
                .HasDatabaseName("IX_GameScoreCalculationSnapshots_GameId_LiveLatest");

            entity.HasIndex(e => new { e.GameId, e.IsArchive, e.CreatedAt });

            entity.Property(e => e.TriggerType)
                .HasConversion<string>()
                .HasMaxLength(24);

            entity.Property(e => e.TotalScoreMode)
                .HasConversion<string>()
                .HasMaxLength(20);
            entity.Property(e => e.FormulaExpression)
                .HasMaxLength(2000);

            entity.Property(e => e.ComponentsMetaJson)
                .HasColumnType("jsonb");

            entity.Property(e => e.TeamBreakdownJson)
                .HasColumnType("jsonb");
        });

        builder.Entity<ChallengeTrack>(entity =>
        {
            entity.HasIndex(e => new { e.ChallengeId, e.SortOrder });

            entity.HasOne(e => e.Challenge)
                .WithMany(e => e.Tracks)
                .HasForeignKey(e => e.ChallengeId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ChallengeLevelConfig>(entity =>
        {
            entity.HasIndex(e => new { e.ChallengeId, e.Level }).IsUnique();

            entity.Property(e => e.LockOnAnswers)
                .HasConversion(listConverter)
                .Metadata.SetValueComparer(listComparer);

            entity.Property(e => e.BanOnAnswers)
                .HasConversion(listConverter)
                .Metadata.SetValueComparer(listComparer);

            entity.Property(e => e.CaseSensitive)
                .HasDefaultValue(true);

            entity.Property(e => e.PathCaseSensitive)
                .HasDefaultValue(true);

            entity.Property(e => e.OrSeparators)
                .HasDefaultValue("、,;")
                .HasMaxLength(32);

            entity.Property(e => e.RangeSeparator)
                .HasDefaultValue("-")
                .HasMaxLength(8);

            entity.Property(e => e.StripLinePrefix)
                .HasDefaultValue(true);

            entity.HasOne(e => e.Challenge)
                .WithMany(e => e.LevelConfigs)
                .HasForeignKey(e => e.ChallengeId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ChallengeLockState>(entity =>
        {
            entity.HasIndex(e => new { e.ParticipationId, e.ChallengeId, e.UnlocksAt });

            entity.HasOne(e => e.Participation)
                .WithMany()
                .HasForeignKey(e => e.ParticipationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ChallengeTrackLevelBanState>(entity =>
        {
            entity.HasIndex(e => new { e.ParticipationId, e.ChallengeId, e.TrackId, e.Level }).IsUnique();
        });

        builder.Entity<ChallengeCooldownState>(entity =>
        {
            entity.HasIndex(e => new { e.ParticipationId, e.ChallengeId }).IsUnique();
        });
    }
}
