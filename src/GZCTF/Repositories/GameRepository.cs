using System.Diagnostics;
using GZCTF.Models.Request.Game;
using GZCTF.Repositories.Interface;
using GZCTF.Services.Cache;
using GZCTF.Services.Config;
using GZCTF.Services.Scoring;
using Microsoft.EntityFrameworkCore;

namespace GZCTF.Repositories;

public class GameRepository(
    ILogger<GameRepository> logger,
    CacheHelper cacheHelper,
    IDivisionRepository divisionRepository,
    IGameChallengeRepository challengeRepository,
    IParticipationRepository participationRepository,
    IConfigService configService,
    AppDbContext context) : RepositoryBase(context), IGameRepository
{
    internal const int MaxTimelinePointsPerTeam = 2000;

    private readonly byte[] _xorKey = configService.GetXorKey();

    public override Task<int> CountAsync(CancellationToken token = default) => Context.Games.CountAsync(token);

    public Task<bool> HasGameAsync(int id, CancellationToken token = default)
        => Context.Games.AnyAsync(g => g.Id == id, token);

    public async Task<Game?> CreateGame(Game game, CancellationToken token = default)
    {
        game.GenerateKeyPair(_xorKey);

        if (_xorKey.Length == 0)
            logger.SystemLog(StaticLocalizer[nameof(Resources.Program.GameRepository_XorKeyNotConfigured)],
                TaskStatus.Pending,
                LogLevel.Warning);

        await Context.AddAsync(game, token);
        await SaveAsync(token);

        var hasCtfComponent = await Context.GameScoreComponents
            .AnyAsync(c => c.GameId == game.Id && c.Kind == ScoreComponentKind.CtfChallenges, token);
        if (!hasCtfComponent)
        {
            await Context.GameScoreComponents.AddAsync(GameScoreComponent.CreateDefaultCtf(game.Id), token);
            await SaveAsync(token);
        }

        await cacheHelper.FlushGameListCache(token);
        await cacheHelper.FlushRecentGamesCache(token);

        return game;
    }

    public async Task UpdateGame(Game game, CancellationToken token = default)
    {
        await SaveAsync(token);

        await cacheHelper.RemoveAsync(CacheKey.GameCache(game.Id), token);
        await cacheHelper.FlushScoreboardCache(game.Id, token);
        await cacheHelper.FlushRecentGamesCache(token);
        await cacheHelper.FlushGameListCache(token);
    }

    public string GetToken(Game game, Team team) => $"{team.Id}:{game.Sign($"GZCTF_TEAM_{team.Id}", _xorKey)}";

    public Task<Game?> GetGameById(int id, CancellationToken token = default)
        => Context.Games.FirstOrDefaultAsync(x => x.Id == id, token);

    public async Task<GameJoinCheckInfoModel>
        GetCheckInfo(Game game, UserInfo user, CancellationToken token = default) =>
        new()
        {
            JoinedTeams = await participationRepository.GetJoinedTeams(game, user, token),
            JoinableDivisions = await divisionRepository.GetJoinableDivisionIds(game.Id, token),
        };

    public Task LoadDivisions(Game game, CancellationToken token = default)
        => Context.Entry(game).Collection(g => g.Divisions!).LoadAsync(token);

    public Task<int[]> GetUpcomingGames(CancellationToken token = default) =>
        Context.Games.Where(g => g.StartTimeUtc > DateTime.UtcNow
                                 && g.StartTimeUtc - DateTime.UtcNow < TimeSpan.FromMinutes(15))
            .OrderBy(g => g.StartTimeUtc).Select(g => g.Id).ToArrayAsync(token);

    public Task<BasicGameInfoModel[]> FetchGameList(int count, int skip, CancellationToken token) =>
        Context.Games.Where(g => !g.Hidden)
            .OrderByDescending(g => g.StartTimeUtc).Skip(skip).Take(count)
            .Select(game => new BasicGameInfoModel
            {
                Id = game.Id,
                Title = game.Title,
                Summary = game.Summary,
                PosterHash = game.PosterHash,
                StartTimeUtc = game.StartTimeUtc,
                EndTimeUtc = game.EndTimeUtc,
                TeamMemberCountLimit = game.TeamMemberCountLimit
            }).ToArrayAsync(token);

    public async Task<DetailedGameInfoModel?> GetDetailedGameInfo(int gameId, CancellationToken token = default)
    {
        var game = await cacheHelper.GetOrCreateAsync(logger, CacheKey.GameCache(gameId),
            entry =>
            {
                entry.SlidingExpiration = TimeSpan.FromDays(2);
                return Context.Games.AsNoTracking()
                    .Include(g => g.Divisions)
                    .FirstOrDefaultAsync(x => x.Id == gameId, token);
            }, token: token);

        return game is null ? null : DetailedGameInfoModel.FromGame(game);
    }

    public async Task<ArrayResponse<BasicGameInfoModel>> GetGameInfo(int count = 20, int skip = 0,
        CancellationToken token = default)
    {
        var total = await Context.Games.CountAsync(game => !game.Hidden, token);
        if (skip >= total)
            return new([], total);

        if (skip + count > 100)
            return new(await FetchGameList(count, skip, token), total);

        var games = await cacheHelper.GetOrCreateAsync(logger, CacheKey.GameList,
            entry =>
            {
                entry.SlidingExpiration = TimeSpan.FromDays(2);
                return FetchGameList(100, 0, token);
            }, token: token);

        return new(games.Skip(skip).Take(count).ToArray(), total);
    }

    public Task<DataWithModifiedTime<BasicGameInfoModel[]>> GetRecentGames(CancellationToken token = default)
        => cacheHelper.GetOrCreateAsync(logger, CacheKey.RecentGames,
            async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
                var games = await GenRecentGames(token);
                return new DataWithModifiedTime<BasicGameInfoModel[]>(games, DateTimeOffset.UtcNow);
            }, token: token);

    public Task<BasicGameInfoModel[]> GenRecentGames(CancellationToken token = default) =>
        // sort by following rules:
        // 1. ongoing games > upcoming games > ended games
        // 2. ongoing games: by end time, ascending
        // 3. upcoming games: by start time, ascending
        // 4. ended games: by end time, descending
        Context.Games
            .AsNoTracking()
            .Where(g => !g.Hidden)
            .OrderBy(g =>
                g.EndTimeUtc <= DateTimeOffset.UtcNow
                    ? DateTimeOffset.UtcNow - g.EndTimeUtc // ended games
                    : g.StartTimeUtc >= DateTimeOffset.UtcNow
                        ? g.StartTimeUtc - DateTimeOffset.UtcNow // upcoming games
                        : DateTimeOffset.UtcNow - g.StartTimeUtc < g.EndTimeUtc - DateTimeOffset.UtcNow
                            ? DateTimeOffset.UtcNow - g.StartTimeUtc
                            : g.EndTimeUtc - DateTimeOffset.UtcNow)
            .Take(50) // limit to 50 games
            .Select(game => new BasicGameInfoModel
            {
                Id = game.Id,
                Title = game.Title,
                Summary = game.Summary,
                PosterHash = game.PosterHash,
                StartTimeUtc = game.StartTimeUtc,
                EndTimeUtc = game.EndTimeUtc,
                TeamMemberCountLimit = game.TeamMemberCountLimit
            })
            .ToArrayAsync(token);

    public Task<ScoreboardModel> GetScoreboard(Game game, CancellationToken token = default)
        => cacheHelper.GetOrCreateAsync(logger, CacheKey.ScoreBoard(game.Id),
            entry =>
            {
                entry.SlidingExpiration = TimeSpan.FromDays(7);
                return GenScoreboard(game, token);
            }, token: token);

    public Task<ScoreboardModel?> TryGetScoreboard(int gameId, CancellationToken token = default)
        => cacheHelper.GetAsync<ScoreboardModel>(CacheKey.ScoreBoard(gameId), token);

    public Task<bool> IsGameClosed(int gameId, CancellationToken token = default)
        => Context.Games.AnyAsync(game =>
            game.Id == gameId && game.EndTimeUtc < DateTimeOffset.UtcNow && !game.PracticeMode, token);

    public async Task<ScoreboardModel> GetScoreboardWithMembers(Game game, CancellationToken token = default)
    {
        // In most cases, we can get the scoreboard from the cache
        var scoreboard = await GetScoreboard(game, token);

        // load team info & participants
        var ids = scoreboard.Items.Values.Select(i => i.Id).ToArray();
        var teams = await Context.Teams
            .IgnoreAutoIncludes().Include(t => t.Captain)
            .Where(t => ids.Contains(t.Id))
            .Include(t => t.Members).ToHashSetAsync(token);

        // load participants with team id and game id, select all UserInfos
        var participants = await Context.UserParticipations
            .Where(p => ids.Contains(p.TeamId) && p.GameId == game.Id)
            .Include(p => p.User)
            .Select(p => new { p.TeamId, p.User })
            .GroupBy(p => p.TeamId)
            .ToDictionaryAsync(g => g.Key,
                g => g.Select(p => p.User).ToHashSet(), token);

        // update scoreboard items
        foreach (var item in scoreboard.Items.Values)
        {
            if (teams.FirstOrDefault(t => t.Id == item.Id) is { } team)
                item.TeamInfo = team;

            if (participants.TryGetValue(item.Id, out var users))
                item.Participants = users;
        }

        return scoreboard;
    }

    public async Task<TaskStatus> DeleteGame(Game game, CancellationToken token = default)
    {
        var trans = await BeginTransactionAsync(token);

        try
        {
            var count = await Context.GameChallenges.Where(i => i.Game == game).CountAsync(token);
            logger.SystemLog(
                StaticLocalizer[nameof(Resources.Program.GameRepository_GameDeletionChallenges), game.Title,
                    count], TaskStatus.Pending,
                LogLevel.Debug
            );

            foreach (var chal in await Context.GameChallenges.Where(c => c.Game == game)
                         .ToArrayAsync(token))
                await challengeRepository.RemoveChallenge(chal, false, token);

            count = await Context.Participations.Where(i => i.Game == game).CountAsync(token);

            logger.SystemLog(
                StaticLocalizer[nameof(Resources.Program.GameRepository_GameDeletionTeams), game.Title, count],
                TaskStatus.Pending, LogLevel.Debug
            );

            foreach (var part in await Context.Participations.Where(p => p.Game == game).ToArrayAsync(token))
                await participationRepository.RemoveParticipation(part, false, token);

            // Explicitly remove adjustments (and their cascade audit logs) + snapshots before removing the game,
            // avoiding PostgreSQL cascade diamond conflict with GameScoreComponents -> ScoreAdjustments (Restrict).
            var gameAdjustments = await Context.ScoreAdjustments
                .Where(a => a.GameId == game.Id)
                .ToListAsync(token);
            if (gameAdjustments.Count > 0)
                Context.ScoreAdjustments.RemoveRange(gameAdjustments);

            var gameSnapshots = await Context.GameScoreCalculationSnapshots
                .Where(s => s.GameId == game.Id)
                .ToListAsync(token);
            if (gameSnapshots.Count > 0)
                Context.GameScoreCalculationSnapshots.RemoveRange(gameSnapshots);

            if (gameAdjustments.Count > 0 || gameSnapshots.Count > 0)
                await SaveAsync(token);

            Context.Remove(game);

            await SaveAsync(token);
            await trans.CommitAsync(token);

            await cacheHelper.FlushGameListCache(token);
            await cacheHelper.FlushRecentGamesCache(token);

            await cacheHelper.RemoveAsync(CacheKey.ScoreBoard(game.Id), token);

            return TaskStatus.Success;
        }
        catch (Exception e)
        {
            logger.SystemLog(StaticLocalizer[nameof(Resources.Program.Game_DeletionFailed)], TaskStatus.Pending,
                LogLevel.Debug);
            logger.SystemLog(e.Message, TaskStatus.Failed, LogLevel.Warning);
            await trans.RollbackAsync(token);

            return TaskStatus.Failed;
        }
    }

    public async Task DeleteAllWriteUps(Game game, CancellationToken token = default)
    {
        await Context.Entry(game).Collection(g => g.Participations).LoadAsync(token);

        logger.SystemLog(
            StaticLocalizer[nameof(Resources.Program.GameRepository_GameDeletionTeams), game.Title,
                game.Participations.Count],
            TaskStatus.Pending,
            LogLevel.Debug);

        foreach (var part in game.Participations)
            await participationRepository.DeleteParticipationWriteUp(part, token);
    }

    public Task<Game[]> GetGames(int count, int skip, CancellationToken token) =>
        Context.Games.OrderByDescending(g => g.Id).Skip(skip).Take(count).ToArrayAsync(token);

    // By xfoxfu & GZTimeWalker @ 2022/04/03
    // Refactored by GZTimeWalker @ 2024/08/31
    public async Task<ScoreboardModel> GenScoreboard(Game game, CancellationToken token = default)
    {
        Dictionary<int, ScoreboardItem> items;
        Dictionary<int, ChallengeInfo> challenges;
        Dictionary<int, DivisionItem> divisions;
        Dictionary<int, ChallengeScoreMeta> challengeMetas;
        Dictionary<int, ChallengeRecord> challengeRecords;
        List<SolveSnapshot> solveSnapshots;

        // 0. Begin transaction
        await using (var trans = await Context.Database.BeginTransactionAsync(token))
        {
            // 1. Fetch all divisions for this game
            var divisionsQuery = await Context.Divisions.AsNoTracking().IgnoreAutoIncludes()
                .Where(d => d.GameId == game.Id)
                .Include(d => d.ChallengeConfigs)
                .Select(d => new
                {
                    d.Id,
                    d.Name,
                    d.DefaultPermissions,
                    ChallengeConfigs = d.ChallengeConfigs.Select(c => new DivisionChallengeItem
                    {
                        ChallengeId = c.ChallengeId,
                        Permissions = c.Permissions
                    }).ToList()
                })
                .ToListAsync(token);

            divisions = divisionsQuery.ToDictionary(
                d => d.Id,
                d => new DivisionItem
                {
                    Id = d.Id,
                    Name = d.Name,
                    DefaultPermissions = d.DefaultPermissions,
                    ChallengeConfigs = d.ChallengeConfigs.ToDictionary(c => c.ChallengeId)
                });

            // 2. Fetch all teams with their members from Participations, into ScoreboardItem
            items = await Context.Participations
                .AsNoTracking()
                .IgnoreAutoIncludes()
                .Where(p => p.GameId == game.Id && p.Status == ParticipationStatus.Accepted)
                .Include(p => p.Team)
                .Select(p => new ScoreboardItem
                {
                    Id = p.Team.Id,
                    Bio = p.Team.Bio,
                    Name = p.Team.Name,
                    Avatar = p.Team.AvatarUrl,
                    DivisionId = p.DivisionId,
                    ParticipantId = p.Id,
                    TeamInfo = p.Team,
                    // pending fields: SolvedChallenges
                    Rank = 0,
                    LastSubmissionTime = DateTimeOffset.MinValue
                    // update: only store accepted challenges
                }).ToDictionaryAsync(i => i.ParticipantId, token);

            // 3. Fetch all challenges from GameChallenges, capture scoring metadata
            challengeRecords = await Context.GameChallenges
                .AsNoTracking()
                .IgnoreAutoIncludes()
                .Where(c => c.GameId == game.Id && c.IsEnabled)
                .OrderBy(c => c.Category)
                .ThenBy(c => c.Title)
                .Select(c => new
                {
                    c.Id,
                    c.OriginalScore,
                    c.MinScoreRate,
                    c.Difficulty,
                    c.Title,
                    c.Category,
                    c.DeadlineUtc,
                    c.DisableBloodBonus,
                    c.Repository,
                    EnabledLevelCount = c.LevelConfigs.Count(l => l.IsEnabled),
                    EnabledTrackCount = c.Tracks.Count(t => t.IsEnabled),
                    LevelScoreSum = c.LevelConfigs
                        .Where(l => l.IsEnabled)
                        .Sum(l => l.Score)
                })
                .Select(c => new ChallengeRecord
                (
                    c.Id,
                    new ChallengeScoreMeta(
                        c.OriginalScore,
                        c.MinScoreRate,
                        c.Difficulty,
                        ChallengeScoreService.CalculateConfiguredScore(
                            c.EnabledLevelCount > 0 ? c.LevelScoreSum : null,
                            c.EnabledTrackCount)),
                    new ChallengeInfo
                    {
                        Id = c.Id,
                        Title = c.Title,
                        Category = c.Category,
                        Score = c.OriginalScore,
                        SolvedCount = 0,
                        DeadlineUtc = c.DeadlineUtc,
                        DisableBloodBonus = c.DisableBloodBonus,
                        Repository = c.Repository
                    }
                ))
                .ToDictionaryAsync(c => c.Id, c => c, token);

            challenges = challengeRecords.ToDictionary(c => c.Key, c => c.Value.Info);
            challengeMetas = challengeRecords.ToDictionary(c => c.Key, c => c.Value.Meta);

            var challengeIds = challengeRecords.Keys.ToArray();

            // 4. fetch all recorded first solves for this game
            solveSnapshots = await Context.FirstSolves
                .AsNoTracking()
                .Join(Context.Participations.AsNoTracking(),
                    fs => fs.ParticipationId,
                    participation => participation.Id,
                    (fs, participation) => new { fs, participation })
                .Where(x => x.participation.GameId == game.Id &&
                            x.participation.Status == ParticipationStatus.Accepted &&
                            challengeIds.Contains(x.fs.ChallengeId))
                .Join(Context.Submissions.AsNoTracking().IgnoreAutoIncludes().Include(s => s.User),
                    x => x.fs.SubmissionId,
                    submission => submission.Id,
                    (x, submission) => new SolveSnapshot(
                        x.fs.ChallengeId,
                        x.fs.ParticipationId,
                        submission.SubmitTimeUtc,
                        submission.UserName))
                .ToListAsync(token);

            await trans.CommitAsync(token);
        }

        // Prepare solve metadata for scoring and statistics.
        // Note: solveSnapshots are sourced from FirstSolves, which (per D7) are created
        // when ANY single track's all levels have been correctly solved
        // (see ScoringService.CreateFirstSolve). Therefore:
        //   - solvedChallenges reflects challenges where at least one track is fully solved.
        //   - Per-team SolvedCount is computed separately (D8) as distinct (TrackId, Level)
        //     pairs from SubmissionRecords — see solvedTrackLevelCounts below.
        //   - A team with partial solves (some but not all levels) will receive partial
        //     Score from SubmissionRecords, and SolvedCount reflects partial progress.
        Dictionary<int, int> challengeAcceptedCounts = [];
        List<ScoreboardSolve> solves = [];

        foreach (var snapshot in solveSnapshots)
        {
            if (!items.TryGetValue(snapshot.ParticipantId, out var scoreboardItem))
                continue;

            var division = scoreboardItem.DivisionId is { } div ? divisions.GetValueOrDefault(div) : null;

            // Check if submission is within game time window
            var withinGameWindow = snapshot.SubmitTimeUtc >= game.StartTimeUtc &&
                                   snapshot.SubmitTimeUtc < game.EndTimeUtc;

            // Check if submission is within challenge deadline (if deadline is set)
            var challengeDeadline = challenges[snapshot.ChallengeId].DeadlineUtc;
            var withinDeadline = !challengeDeadline.HasValue ||
                                 snapshot.SubmitTimeUtc <= challengeDeadline.Value;

            // Submission is only eligible for scoring if within both game window and deadline
            var withinValidSubmissionWindow = withinGameWindow && withinDeadline;

            var scoreEligible = withinValidSubmissionWindow &&
                                CheckDivisionPermission(division, GamePermission.GetScore, snapshot.ChallengeId);

            var affectDynamicScore = withinValidSubmissionWindow &&
                                     CheckDivisionPermission(division, GamePermission.AffectDynamicScore,
                                         snapshot.ChallengeId);

            if (affectDynamicScore)
                challengeAcceptedCounts[snapshot.ChallengeId] =
                    challengeAcceptedCounts.GetValueOrDefault(snapshot.ChallengeId) + 1;

            var bloodEligible = withinValidSubmissionWindow &&
                                CheckDivisionPermission(division, GamePermission.GetBlood, snapshot.ChallengeId);

            solves.Add(new ScoreboardSolve(
                snapshot.ChallengeId,
                snapshot.ParticipantId,
                snapshot.SubmitTimeUtc,
                snapshot.UserName,
                scoreEligible,
                bloodEligible));
        }

        foreach ((int challengeId, ChallengeInfo info) in challenges)
        {
            var meta = challengeMetas[challengeId];
            var solvedCount = challengeAcceptedCounts.GetValueOrDefault(challengeId);
            info.SolvedCount = solvedCount;
            info.Score = ChallengeScoreService.CalculateDisplayScore(
                meta.OriginalScore, meta.MinScoreRate, meta.Difficulty, solvedCount, meta.ConfiguredScore);
        }

        // 5. Sort challenge-level solve markers by submit time.
        // OpenHarmony CTF scoring is level-based: challenge-level solves/bloods are display-only
        // and must not add score on top of SubmissionRecord.ScoreChange.
        foreach (var solve in solves.OrderBy(s => s.SubmitTimeUtc))
        {
            // skip if the team is not in the scoreboard
            if (!items.TryGetValue(solve.ParticipantId, out var scoreboardItem))
                continue;

            if (!challenges.TryGetValue(solve.ChallengeId, out var challenge))
                continue;

            // Practice mode may accept submissions after the game ends. Those
            // should remain visible in submission history, but not in the
            // official ranked scoreboard solve columns.
            if (!solve.ScoreEligible && !solve.BloodEligible)
                continue;

            var item = new ChallengeItem
            {
                Id = solve.ChallengeId,
                ParticipantId = solve.ParticipantId,
                SubmitTimeUtc = solve.SubmitTimeUtc,
                UserName = solve.UserName,
                Type = SubmissionType.Normal,
                Score = 0
            };

            // 5.1. generate bloods
            if (solve.BloodEligible && challenge is { DisableBloodBonus: false, Bloods.Count: < 3 })
            {
                item.Type = challenge.Bloods.Count switch
                {
                    0 => SubmissionType.FirstBlood,
                    1 => SubmissionType.SecondBlood,
                    2 => SubmissionType.ThirdBlood,
                    _ => throw new UnreachableException()
                };

                challenge.Bloods.Add(new Blood
                {
                    Id = scoreboardItem.Id,
                    Avatar = scoreboardItem.Avatar,
                    Name = scoreboardItem.Name,
                    SubmitTimeUtc = item.SubmitTimeUtc
                });
            }

            // 5.2. Challenge-level score is disabled for this rule set.
            item.Score = 0;

            // 5.3. update scoreboard item
            scoreboardItem.SolvedChallenges.Add(item);
        }

        var submissionRecordsDetail = await Context.SubmissionRecords
            .AsNoTracking()
            .Where(r => r.ScoreChange != 0
                        && r.Submission != null
                        && items.Keys.Contains(r.Submission.ParticipationId))
            .Select(r => new ScoreRecordSnapshot(
                r.Submission!.ParticipationId,
                r.Submission!.ChallengeId,
                r.ScoreChange,
                r.MatchedFlagId,
                r.Submission!.SubmitTimeUtc,
                r.TrackId,
                r.Level))
            .ToListAsync(token);

        // D8: SolvedCount = distinct (TrackId, Level) pairs with positive ScoreChange
        var solvedTrackLevelCounts = submissionRecordsDetail
            .Where(r => r.MatchedFlagId is not null
                && r.ScoreChange > 0
                && r.TrackId is not null
                && r.Level is not null)
            .Where(r =>
            {
                if (!items.TryGetValue(r.ParticipationId, out var item))
                    return false;

                if (!challenges.TryGetValue(r.ChallengeId, out var challenge))
                    return false;

                var division = item.DivisionId is { } div ? divisions.GetValueOrDefault(div) : null;
                var withinGameWindow = r.SubmitTimeUtc >= game.StartTimeUtc &&
                                       r.SubmitTimeUtc < game.EndTimeUtc;
                var withinDeadline = !challenge.DeadlineUtc.HasValue ||
                                     r.SubmitTimeUtc <= challenge.DeadlineUtc.Value;

                return withinGameWindow
                    && withinDeadline
                    && CheckDivisionPermission(division, GamePermission.GetScore, r.ChallengeId);
            })
            .Select(r => (r.ParticipationId, TrackId: r.TrackId!.Value, Level: r.Level!.Value))
            .Distinct()
            .GroupBy(x => x.ParticipationId)
            .ToDictionary(g => g.Key, g => g.Count());

        foreach (var item in items.Values)
        {
            item.SolvedCount = solvedTrackLevelCounts.GetValueOrDefault(item.ParticipantId);
        }

        // 5.5. incorporate SubmissionRecords scores (level flag hits, penalties, refunds, and bonuses)
        var ctfRawByParticipant = new Dictionary<int, decimal>(items.Count);
        var ctfTimelineEvents = new List<CtfTimelineRecord>(submissionRecordsDetail.Count);
        var seenSolvedPairs = new HashSet<(int ParticipationId, Guid TrackId, int Level)>();

        foreach (var rec in submissionRecordsDetail.OrderBy(r => r.SubmitTimeUtc))
        {
            if (!items.TryGetValue(rec.ParticipationId, out var item))
                continue;

            var isPositiveFlagScore = rec.MatchedFlagId is not null && rec.ScoreChange > 0;

            if (rec.MatchedFlagId is null)
            {
                ctfRawByParticipant[rec.ParticipationId] =
                    ctfRawByParticipant.GetValueOrDefault(rec.ParticipationId) + rec.ScoreChange;
                ctfTimelineEvents.Add(new CtfTimelineRecord(
                    rec.ParticipationId,
                    rec.SubmitTimeUtc,
                    rec.ScoreChange,
                    false));
                continue;
            }

            if (!isPositiveFlagScore)
                continue;

            if (!challenges.TryGetValue(rec.ChallengeId, out var recChallenge))
                continue;

            var division = item.DivisionId is { } div ? divisions.GetValueOrDefault(div) : null;
            var withinGameWindow = rec.SubmitTimeUtc >= game.StartTimeUtc &&
                                   rec.SubmitTimeUtc < game.EndTimeUtc;
            var challengeDeadline = recChallenge.DeadlineUtc;
            var withinDeadline = !challengeDeadline.HasValue ||
                                 rec.SubmitTimeUtc <= challengeDeadline.Value;

            if (!withinGameWindow
                || !withinDeadline
                || !CheckDivisionPermission(division, GamePermission.GetScore, rec.ChallengeId))
                continue;

            var isFirstSolvedPair = rec.TrackId is { } tid && rec.Level is { } lvl &&
                                    seenSolvedPairs.Add((rec.ParticipationId, tid, lvl));

            ctfRawByParticipant[rec.ParticipationId] =
                ctfRawByParticipant.GetValueOrDefault(rec.ParticipationId) + rec.ScoreChange;
            ctfTimelineEvents.Add(new CtfTimelineRecord(
                rec.ParticipationId,
                rec.SubmitTimeUtc,
                rec.ScoreChange,
                isFirstSolvedPair));

            if (rec.SubmitTimeUtc > item.LastSubmissionTime)
                item.LastSubmissionTime = rec.SubmitTimeUtc;
        }

        // 5.6. In LegacySum, preserve exact historical LastSubmissionTime behavior for zero-diff compatibility
        if (game.TotalScoreMode == TotalScoreMode.LegacySum)
        {
            foreach (var rec in submissionRecordsDetail)
            {
                if (!items.TryGetValue(rec.ParticipationId, out var item))
                    continue;

                if (rec.MatchedFlagId is not null
                    && rec.ScoreChange > 0
                    && rec.SubmitTimeUtc > item.LastSubmissionTime)
                    item.LastSubmissionTime = rec.SubmitTimeUtc;
            }
        }

        // 5.7. Load scoring components & non-voided ScoreAdjustments and delegate to ScoreboardScoringEngine
        var scoreComponents = await Context.GameScoreComponents
            .AsNoTracking()
            .Where(c => c.GameId == game.Id)
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => c.CreatedAt)
            .ToListAsync(token);

        var adjustments = await Context.ScoreAdjustments
            .AsNoTracking()
            .Where(a => a.GameId == game.Id && !a.IsVoided)
            .Select(a => new AdjustmentScoreRecord(
                a.TeamId,
                a.ComponentId,
                a.Delta,
                a.CreatedAt))
            .ToListAsync(token);

        var staticEnabledChallengeScoreSum = challengeMetas.Values
            .Sum(m => (decimal)(m.ConfiguredScore ?? m.OriginalScore));

        var computation = ScoreboardScoringEngine.Compute(new ScoreboardComputationInput
        {
            GameId = game.Id,
            TotalScoreMode = game.TotalScoreMode,
            PrimarySortComponentId = game.PrimarySortComponentId,
            DefaultTimelineComponentId = game.DefaultTimelineComponentId,
            CustomTotalFormula = game.CustomTotalFormula,
            CustomFormulaRoundingDigits = game.CustomFormulaRoundingDigits,
            GameStartTimeUtc = game.StartTimeUtc,
            StaticEnabledChallengeScoreSum = staticEnabledChallengeScoreSum,
            Components = scoreComponents,
            Items = items,
            Divisions = divisions,
            CtfRawScoreByParticipantId = ctfRawByParticipant,
            Adjustments = adjustments,
            CtfTimelineEvents = ctfTimelineEvents,
            HasRankOverallPermission = div => CheckDivisionPermission(div, GamePermission.RankOverall),
            Downsample = list => DownsampleTimeline(list)
        });

        // 8. construct the final scoreboard model
        var challengesDict = challenges
            .Values
            .GroupBy(c => c.Category)
            .ToDictionary(c => c.Key, c => c.AsEnumerable());

        return new()
        {
            Challenges = challengesDict,
            Items = computation.OrderedItems,
            Divisions = divisions,
            TimeLines = computation.LegacyTimelines,
            ComponentTimeLines = computation.ComponentTimeLines,
            ComponentTimeLineLabels = computation.ComponentTimeLineLabels,
            TotalScoreMode = game.TotalScoreMode,
            TotalScoreRoundingDigits = computation.TotalScoreRoundingDigits,
            PrimarySortComponentId = computation.PrimarySortComponentId,
            DefaultTimelineComponentId = computation.DefaultTimelineComponentId,
            ScoreComponents = computation.PublicComponents,
            InternalCustomFormula = game.TotalScoreMode == TotalScoreMode.CustomFormula ? game.CustomTotalFormula : null,
            InternalCustomFormulaRoundingDigits = computation.TotalScoreRoundingDigits,
            InternalAllComponents = computation.InternalAllComponents,
            InternalAllTeamRawScores = computation.InternalAllTeamRawScores,
            BloodBonusValue = game.BloodBonus.Val
        };
    }

    private readonly record struct ChallengeRecord(
        int Id,
        ChallengeScoreMeta Meta,
        ChallengeInfo Info);

    private readonly record struct ChallengeScoreMeta(
        int OriginalScore,
        double MinScoreRate,
        double Difficulty,
        int? ConfiguredScore);

    private readonly record struct SolveSnapshot(
        int ChallengeId,
        int ParticipantId,
        DateTimeOffset SubmitTimeUtc,
        string? UserName);

    private readonly record struct ScoreboardSolve(
        int ChallengeId,
        int ParticipantId,
        DateTimeOffset SubmitTimeUtc,
        string? UserName,
        bool ScoreEligible,
        bool BloodEligible);

    private readonly record struct ScoreRecordSnapshot(
        int ParticipationId,
        int ChallengeId,
        int ScoreChange,
        Guid? MatchedFlagId,
        DateTimeOffset SubmitTimeUtc,
        Guid? TrackId,
        int? Level);

    internal static List<TimeLine> DownsampleTimeline(List<TimeLine> items,
        int maxPoints = MaxTimelinePointsPerTeam)
    {
        if (items.Count <= maxPoints)
            return items;

        ArgumentOutOfRangeException.ThrowIfLessThan(maxPoints, 4);

        var sampled = new List<TimeLine>(maxPoints) { items[0] };
        var interiorCount = items.Count - 2;
        var bucketCount = (maxPoints - 2) / 2;

        for (var bucket = 0; bucket < bucketCount; bucket++)
        {
            var start = 1 + (int)((long)bucket * interiorCount / bucketCount);
            var end = 1 + (int)((long)(bucket + 1) * interiorCount / bucketCount);
            var minIndex = start;
            var maxIndex = start;

            for (var index = start + 1; index < end; index++)
            {
                if (items[index].Score < items[minIndex].Score)
                    minIndex = index;
                if (items[index].Score > items[maxIndex].Score)
                    maxIndex = index;
            }

            if (minIndex == maxIndex)
            {
                sampled.Add(items[minIndex]);
            }
            else if (minIndex < maxIndex)
            {
                sampled.Add(items[minIndex]);
                sampled.Add(items[maxIndex]);
            }
            else
            {
                sampled.Add(items[maxIndex]);
                sampled.Add(items[minIndex]);
            }
        }

        sampled.Add(items[^1]);
        return sampled;
    }

    private static bool CheckDivisionPermission(DivisionItem? division, GamePermission permission,
        int? challengeId = null)
    {
        if (division is null)
            return true;

        return challengeId is { } id && division.ChallengeConfigs.TryGetValue(id, out var config)
            ? config.Permissions.HasFlag(permission)
            : division.DefaultPermissions.HasFlag(permission);
    }
}
