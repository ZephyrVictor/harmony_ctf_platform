using System.Globalization;
using System.Net.Mime;
using System.Security.Claims;
using System.Text.Json;
using GZCTF.Middlewares;
using GZCTF.Models.Request.Edit;
using GZCTF.Models.Request.Game;
using GZCTF.Models.Response;
using GZCTF.Repositories.Interface;
using GZCTF.Services.Cache;
using GZCTF.Services.Scoring;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GZCTF.Controllers;

[ApiController]
[Route("api/admin/games/{gameId:int}")]
[Produces(MediaTypeNames.Application.Json)]
[ProducesResponseType(typeof(RequestResponse), StatusCodes.Status400BadRequest)]
[ProducesResponseType(typeof(RequestResponse), StatusCodes.Status401Unauthorized)]
[ProducesResponseType(typeof(RequestResponse), StatusCodes.Status403Forbidden)]
public class ScoreComponentController(
    AppDbContext context,
    IGameRepository gameRepository,
    CacheHelper cacheHelper,
    ScoreboardSnapshotService snapshotService) : ControllerBase
{
    private static readonly JsonSerializerOptions SnapshotJsonOptions = new(JsonSerializerDefaults.Web);

    [RequireAdmin]
    [HttpGet("score-config")]
    [ProducesResponseType(typeof(GameScoreConfigDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetScoreConfig([FromRoute] int gameId, CancellationToken token)
    {
        var game = await context.Games.FindAsync([gameId], token);
        if (game is null)
            return NotFound(new RequestResponse("Game not found"));

        var components = await EnsureAndLoadComponentsAsync(gameId, token);

        var adjCounts = await context.ScoreAdjustments
            .AsNoTracking()
            .Where(a => a.GameId == gameId)
            .GroupBy(a => a.ComponentId)
            .Select(g => new { ComponentId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ComponentId, x => x.Count, token);

        var staticEnabledChallengeScoreSum = await GetStaticEnabledChallengeScoreSumAsync(gameId, token);

        var previewBoard = await gameRepository.TryGetScoreboard(gameId, token);
        var maxRawByComp = new Dictionary<Guid, decimal>();
        if (previewBoard is not null)
        {
            if (previewBoard.InternalAllComponents.Count > 0)
            {
                foreach (var compMeta in previewBoard.InternalAllComponents)
                {
                    if (compMeta.EffectiveDenominator.HasValue &&
                        (previewBoard.TotalScoreMode == TotalScoreMode.CustomFormula ||
                         compMeta.FormulaMode == ScoreFormulaMode.MaxNormalized))
                    {
                        maxRawByComp[compMeta.Id] = compMeta.EffectiveDenominator.Value;
                    }
                    else
                    {
                        decimal maxRaw = 0m;
                        foreach (var item in previewBoard.Items.Values)
                        {
                            if (item.Rank > 0 &&
                                previewBoard.InternalAllTeamRawScores.TryGetValue(item.Id, out var rm) &&
                                rm.TryGetValue(compMeta.Id, out var rawVal) &&
                                rawVal > maxRaw)
                            {
                                maxRaw = rawVal;
                            }
                        }
                        maxRawByComp[compMeta.Id] = maxRaw;
                    }
                }
            }
            else
            {
                foreach (var compMeta in previewBoard.ScoreComponents)
                {
                    if (compMeta.EffectiveDenominator.HasValue && compMeta.FormulaMode == ScoreFormulaMode.MaxNormalized)
                    {
                        maxRawByComp[compMeta.Id] = compMeta.EffectiveDenominator.Value;
                    }
                    else
                    {
                        decimal maxRaw = 0m;
                        foreach (var item in previewBoard.Items.Values)
                        {
                            if (item.Rank > 0 &&
                                item.ComponentScores.TryGetValue(compMeta.Id, out var d) &&
                                d.RawScore > maxRaw)
                            {
                                maxRaw = d.RawScore;
                            }
                        }
                        maxRawByComp[compMeta.Id] = maxRaw;
                    }
                }
            }
        }

        var activeComponents = components.Where(c => !c.IsArchived).OrderBy(c => c.SortOrder).ToList();

        return Ok(new GameScoreConfigDto
        {
            GameId = game.Id,
            TotalScoreMode = game.TotalScoreMode,
            PrimarySortComponentId = game.PrimarySortComponentId,
            DefaultTimelineComponentId = game.DefaultTimelineComponentId,
            CustomTotalFormula = game.CustomTotalFormula,
            CustomFormulaRoundingDigits = Math.Clamp(game.CustomFormulaRoundingDigits, 0, 4),
            StaticEnabledChallengeScoreSum = staticEnabledChallengeScoreSum,
            Components = components.Select(c => ToDto(
                c,
                adjCounts.GetValueOrDefault(c.Id),
                maxRawByComp.TryGetValue(c.Id, out var m) ? m : null)).ToArray(),
            BuiltinFormulaPresets = BuildDynamicPresets(activeComponents)
        });
    }

    [RequireAdmin]
    [HttpPut("score-config")]
    [ProducesResponseType(typeof(GameScoreConfigDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateScoreConfig(
        [FromRoute] int gameId,
        [FromBody] GameScoreConfigUpdateModel model,
        CancellationToken token)
    {
        var game = await context.Games.FindAsync([gameId], token);
        if (game is null)
            return NotFound(new RequestResponse("Game not found"));

        var components = await EnsureAndLoadComponentsAsync(gameId, token);
        var activeComponents = components.Where(c => !c.IsArchived).ToList();
        var activeIds = activeComponents.Select(c => c.Id).ToHashSet();

        if (model.PrimarySortComponentId is { } psId && !activeIds.Contains(psId))
            return BadRequest(new RequestResponse("PrimarySortComponentId must reference an active component of this game"));

        if (model.DefaultTimelineComponentId is { } dtId && !activeIds.Contains(dtId))
            return BadRequest(new RequestResponse("DefaultTimelineComponentId must reference an active component of this game"));

        if (model.CustomFormulaRoundingDigits < 0 || model.CustomFormulaRoundingDigits > 4)
            return BadRequest(new RequestResponse("CustomFormulaRoundingDigits must be between 0 and 4"));

        // Determine effective custom formula (re-validate ALWAYS when entering or staying in CustomFormula!)
        var incomingFormula = model.CustomTotalFormula is not null
            ? (string.IsNullOrWhiteSpace(model.CustomTotalFormula) ? null : model.CustomTotalFormula.Trim())
            : game.CustomTotalFormula;

        if (model.TotalScoreMode == TotalScoreMode.CustomFormula)
        {
            var validKeySet = activeComponents
                .Where(c => ScoreFormulaEngine.IsValidFormulaKey(c.Key))
                .Select(c => c.Key)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var parseRes = ScoreFormulaEngine.Parse(incomingFormula, validKeySet);
            if (!parseRes.IsValid)
            {
                var errMsg = string.Join("；", parseRes.Errors.Select(e => $"位置 {e.StartPos + 1}：{e.Message}"));
                return BadRequest(new RequestResponse($"总分公式校验失败：{errMsg}"));
            }
        }

        var oldMode = game.TotalScoreMode;
        var modeChanged = oldMode != model.TotalScoreMode;
        var formulaChanged = !string.Equals(game.CustomTotalFormula, incomingFormula, StringComparison.Ordinal) ||
                             game.CustomFormulaRoundingDigits != model.CustomFormulaRoundingDigits;

        var shouldArchiveBeforeChange =
            (oldMode == TotalScoreMode.Composite && modeChanged) ||
            (oldMode == TotalScoreMode.CustomFormula && (modeChanged || formulaChanged));

        GameScoreCalculationSnapshot? archiveSnapshot = null;
        if (shouldArchiveBeforeChange)
        {
            // Generate snapshot OUTSIDE any write transaction (GenScoreboard starts its own transaction)
            var currentBoard = await gameRepository.GenScoreboard(game, token);
            var note = modeChanged
                ? $"总分模式切换：{oldMode} -> {model.TotalScoreMode}"
                : "更新自定义总分公式配置";
            archiveSnapshot = ScoreboardSnapshotService.CreateArchiveEntity(
                gameId,
                currentBoard,
                ScoreSnapshotTrigger.ConfigChanged,
                note,
                GetCurrentUserId(),
                User.Identity?.Name ?? "admin");
        }

        await using var trans = await context.Database.BeginTransactionAsync(token);

        if (archiveSnapshot is not null)
            context.GameScoreCalculationSnapshots.Add(archiveSnapshot);

        game.TotalScoreMode = model.TotalScoreMode;
        game.PrimarySortComponentId = model.PrimarySortComponentId;
        game.DefaultTimelineComponentId = model.DefaultTimelineComponentId;
        if (model.CustomTotalFormula is not null || model.TotalScoreMode == TotalScoreMode.CustomFormula)
            game.CustomTotalFormula = incomingFormula;
        game.CustomFormulaRoundingDigits = model.CustomFormulaRoundingDigits;

        await context.SaveChangesAsync(token);

        if (game.TotalScoreMode is not (TotalScoreMode.Composite or TotalScoreMode.CustomFormula))
            await snapshotService.DeleteLiveLatestAsync(gameId, token);

        await trans.CommitAsync(token);

        await InvalidateGameAndScoreboardAsync(gameId, token);
        return await GetScoreConfig(gameId, token);
    }

    [RequireAdmin]
    [HttpPost("score-config/formula/preview")]
    [ProducesResponseType(typeof(FormulaPreviewResponseDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> PreviewFormula(
        [FromRoute] int gameId,
        [FromBody] FormulaPreviewRequestModel model,
        CancellationToken token)
    {
        var game = await context.Games.AsNoTracking().FirstOrDefaultAsync(g => g.Id == gameId, token);
        if (game is null)
            return NotFound(new RequestResponse("Game not found"));

        var digits = Math.Clamp(model.RoundingDigits, 0, 4);
        var components = await EnsureAndLoadComponentsAsync(gameId, token);
        var activeComponents = components.Where(c => !c.IsArchived).OrderBy(c => c.SortOrder).ToList();
        var validKeySet = activeComponents
            .Where(c => ScoreFormulaEngine.IsValidFormulaKey(c.Key))
            .Select(c => c.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var parseRes = ScoreFormulaEngine.Parse(model.Formula, validKeySet);
        if (!parseRes.IsValid || parseRes.Formula is null)
        {
            return Ok(new FormulaPreviewResponseDto
            {
                Valid = false,
                Errors = parseRes.Errors.Select(e => new FormulaErrorDto
                {
                    Message = e.Message,
                    StartPos = e.StartPos,
                    Length = e.Length
                }).ToArray(),
                ReferencedKeys = parseRes.ReferencedKeys.ToArray()
            });
        }

        // Compute current scoreboard & dry-run preview scoreboard (both read-only, zero DB writes)
        var currentBoard = await gameRepository.GenScoreboard(game, token);
        var currentById = currentBoard.Items.Values.ToDictionary(i => i.Id);

        var previewGame = new Game
        {
            Id = game.Id,
            Title = game.Title,
            StartTimeUtc = game.StartTimeUtc,
            EndTimeUtc = game.EndTimeUtc,
            BloodBonusValue = game.BloodBonusValue,
            TotalScoreMode = TotalScoreMode.CustomFormula,
            PrimarySortComponentId = game.PrimarySortComponentId,
            DefaultTimelineComponentId = game.DefaultTimelineComponentId,
            CustomTotalFormula = model.Formula.Trim(),
            CustomFormulaRoundingDigits = digits
        };
        var previewBoard = await gameRepository.GenScoreboard(previewGame, token);

        var globalStats = new Dictionary<string, FormulaGlobalStatDto>(StringComparer.OrdinalIgnoreCase);
        var statsCtxMap = new Dictionary<string, FormulaComponentStats>(StringComparer.OrdinalIgnoreCase);
        var compKeyById = new Dictionary<Guid, string>();
        var zeroMaxReferenced = new List<string>();

        foreach (var comp in previewBoard.InternalAllComponents)
        {
            compKeyById[comp.Id] = comp.Key;
            var maxRaw = comp.EffectiveDenominator ?? 0m;
            var minRaw = comp.MinRaw ?? 0m;
            var avgRaw = comp.AvgRaw ?? 0m;
            var fullScore = comp.FullScore ?? 0m;

            globalStats[comp.Key] = new FormulaGlobalStatDto
            {
                Key = comp.Key,
                Name = comp.Name,
                MaxRaw = maxRaw,
                MinRaw = minRaw,
                AvgRaw = avgRaw,
                FullScore = fullScore
            };
            statsCtxMap[comp.Key] = new FormulaComponentStats(comp.Key, comp.Name, maxRaw, minRaw, avgRaw, fullScore);

            if (comp.ReferencedByFormula && maxRaw == 0m)
                zeroMaxReferenced.Add($"{comp.Name}({comp.Key})");
        }

        var warnings = new List<string>();
        var anyDivByZero = false;
        var overflowTeams = new List<string>();
        var rows = new List<FormulaPreviewTeamRowDto>(previewBoard.Items.Count);

        foreach (var item in previewBoard.Items.Values)
        {
            var rawByKey = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            if (previewBoard.InternalAllTeamRawScores.TryGetValue(item.Id, out var rawMap))
            {
                foreach (var (cid, val) in rawMap)
                {
                    if (compKeyById.TryGetValue(cid, out var k))
                        rawByKey[k] = val;
                }
            }

            var eval = parseRes.Formula.Evaluate(new FormulaEvalContext(rawByKey, statsCtxMap, item.SolvedCount));
            if (eval.DivisionByZeroOccurred) anyDivByZero = true;
            if (eval.Overflowed) overflowTeams.Add(item.Name);

            currentById.TryGetValue(item.Id, out var cur);
            rows.Add(new FormulaPreviewTeamRowDto
            {
                TeamId = item.Id,
                TeamName = item.Name,
                CurrentRank = cur?.Rank ?? 0,
                PreviewRank = item.Rank,
                CurrentTotal = cur?.TotalScore ?? cur?.Score,
                PreviewTotal = item.TotalScore ?? item.Score,
                RawByKey = rawByKey
            });
        }

        if (anyDivByZero)
            warnings.Add("试算过程中存在分母为 0 的情况，已按安全除法自动归零。");
        if (zeroMaxReferenced.Count > 0 && parseRes.Formula.UsesGlobalStats)
            warnings.Add($"当前全场最高分为 0 的引用项：{string.Join("、", zeroMaxReferenced)}。");
        if (overflowTeams.Count > 0)
            warnings.Add($"以下队伍计算发生数值溢出（已兜底为 0）：{string.Join("、", overflowTeams.Take(5))}。");

        return Ok(new FormulaPreviewResponseDto
        {
            Valid = true,
            Warnings = warnings.ToArray(),
            ReferencedKeys = parseRes.ReferencedKeys.ToArray(),
            GlobalStats = globalStats,
            Rows = rows.ToArray()
        });
    }

    [RequireAdmin]
    [HttpPost("score-config/components")]
    [ProducesResponseType(typeof(ScoreComponentDto), StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateComponent(
        [FromRoute] int gameId,
        [FromBody] ScoreComponentUpsertModel model,
        CancellationToken token)
    {
        var game = await context.Games.FindAsync([gameId], token);
        if (game is null)
            return NotFound(new RequestResponse("Game not found"));

        var components = await EnsureAndLoadComponentsAsync(gameId, token);

        var validationError = ValidateComponentModel(model, ScoreComponentKind.ManualAdjustment, components, null);
        if (validationError is not null)
            return BadRequest(new RequestResponse(validationError));

        var (key, keyError) = await GenerateUniqueKeyAsync(gameId, model.Key, token);
        if (key is null)
            return BadRequest(new RequestResponse(keyError ?? "Invalid component key"));

        var nextSortOrder = model.SortOrder ?? (components.Count > 0 ? components.Max(c => c.SortOrder) + 1 : 1);
        var now = DateTimeOffset.UtcNow;

        var entity = new GameScoreComponent
        {
            Id = Guid.NewGuid(),
            GameId = gameId,
            Key = key,
            Name = model.Name.Trim(),
            Kind = ScoreComponentKind.ManualAdjustment,
            FormulaMode = model.FormulaMode,
            Weight = model.Weight,
            MaxScore = model.MaxScore,
            RoundingDigits = model.RoundingDigits,
            ClampNegativeToZero = model.ClampNegativeToZero,
            EnableZeroDayPreset = model.EnableZeroDayPreset,
            ShowOnScoreboard = model.ShowOnScoreboard,
            PublishNotice = model.PublishNotice,
            SortOrder = nextSortOrder,
            TieBreakOrder = model.TieBreakOrder,
            TieBreakMetric = model.TieBreakMetric,
            IsArchived = false,
            CreatedAt = now,
            UpdatedAt = now
        };

        GameScoreCalculationSnapshot? archiveSnapshot = null;
        if (game.TotalScoreMode == TotalScoreMode.Composite && entity.FormulaMode != ScoreFormulaMode.Excluded)
        {
            var currentBoard = await gameRepository.GenScoreboard(game, token);
            archiveSnapshot = ScoreboardSnapshotService.CreateArchiveEntity(
                gameId,
                currentBoard,
                ScoreSnapshotTrigger.ConfigChanged,
                $"新增参与计分项：{entity.Name}",
                GetCurrentUserId(),
                User.Identity?.Name ?? "admin");
        }

        await using var trans = await context.Database.BeginTransactionAsync(token);
        if (archiveSnapshot is not null)
            context.GameScoreCalculationSnapshots.Add(archiveSnapshot);
        context.GameScoreComponents.Add(entity);
        await context.SaveChangesAsync(token);
        await trans.CommitAsync(token);

        await InvalidateGameAndScoreboardAsync(gameId, token);
        return StatusCode(StatusCodes.Status201Created, ToDto(entity, 0, null));
    }

    [RequireAdmin]
    [HttpPut("score-config/components/{componentId:guid}")]
    [ProducesResponseType(typeof(ScoreComponentDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateComponent(
        [FromRoute] int gameId,
        [FromRoute] Guid componentId,
        [FromBody] ScoreComponentUpsertModel model,
        CancellationToken token)
    {
        var game = await context.Games.FindAsync([gameId], token);
        if (game is null)
            return NotFound(new RequestResponse("Game not found"));

        var components = await EnsureAndLoadComponentsAsync(gameId, token);
        var entity = components.FirstOrDefault(c => c.Id == componentId);
        if (entity is null)
            return NotFound(new RequestResponse("Score component not found"));

        if (entity.IsArchived)
            return BadRequest(new RequestResponse("Cannot edit an archived component; unarchive it first"));

        var validationError = ValidateComponentModel(model, entity.Kind, components, entity.Id);
        if (validationError is not null)
            return BadRequest(new RequestResponse(validationError));

        var scoringRuleChanged =
            entity.FormulaMode != model.FormulaMode ||
            entity.Weight != model.Weight ||
            entity.MaxScore != model.MaxScore ||
            entity.RoundingDigits != model.RoundingDigits ||
            entity.ClampNegativeToZero != model.ClampNegativeToZero ||
            entity.TieBreakOrder != model.TieBreakOrder ||
            entity.TieBreakMetric != model.TieBreakMetric;

        var customFormulaRuleChanged =
            entity.MaxScore != model.MaxScore ||
            entity.TieBreakOrder != model.TieBreakOrder;

        GameScoreCalculationSnapshot? archiveSnapshot = null;
        if ((game.TotalScoreMode == TotalScoreMode.Composite && scoringRuleChanged) ||
            (game.TotalScoreMode == TotalScoreMode.CustomFormula && customFormulaRuleChanged))
        {
            var currentBoard = await gameRepository.GenScoreboard(game, token);
            archiveSnapshot = ScoreboardSnapshotService.CreateArchiveEntity(
                gameId,
                currentBoard,
                ScoreSnapshotTrigger.ConfigChanged,
                $"更新评分项计分规则：{entity.Name}",
                GetCurrentUserId(),
                User.Identity?.Name ?? "admin");
        }

        await using var trans = await context.Database.BeginTransactionAsync(token);
        if (archiveSnapshot is not null)
            context.GameScoreCalculationSnapshots.Add(archiveSnapshot);

        entity.Name = model.Name.Trim();
        entity.FormulaMode = model.FormulaMode;
        entity.Weight = model.Weight;
        entity.MaxScore = model.MaxScore;
        entity.RoundingDigits = model.RoundingDigits;
        entity.ClampNegativeToZero = model.ClampNegativeToZero;
        entity.EnableZeroDayPreset = entity.Kind == ScoreComponentKind.ManualAdjustment && model.EnableZeroDayPreset;
        entity.ShowOnScoreboard = model.ShowOnScoreboard;
        entity.PublishNotice = entity.Kind == ScoreComponentKind.ManualAdjustment && model.PublishNotice;
        if (model.SortOrder.HasValue)
            entity.SortOrder = model.SortOrder.Value;
        entity.TieBreakOrder = model.TieBreakOrder;
        entity.TieBreakMetric = model.TieBreakMetric;
        entity.UpdatedAt = DateTimeOffset.UtcNow;

        await context.SaveChangesAsync(token);
        await trans.CommitAsync(token);

        await InvalidateGameAndScoreboardAsync(gameId, token);

        var adjCount = await context.ScoreAdjustments.CountAsync(a => a.GameId == gameId && a.ComponentId == componentId, token);
        return Ok(ToDto(entity, adjCount, null));
    }

    [RequireAdmin]
    [HttpPut("score-config/components/reorder")]
    [ProducesResponseType(typeof(GameScoreConfigDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> ReorderComponents(
        [FromRoute] int gameId,
        [FromBody] ScoreComponentReorderModel model,
        CancellationToken token)
    {
        var game = await context.Games.FindAsync([gameId], token);
        if (game is null)
            return NotFound(new RequestResponse("Game not found"));

        var components = await EnsureAndLoadComponentsAsync(gameId, token);
        var byId = components.ToDictionary(c => c.Id);

        var tieBreakChanged = false;
        foreach (var item in model.Items)
        {
            if (!byId.TryGetValue(item.Id, out var comp))
                return BadRequest(new RequestResponse($"Component {item.Id} does not belong to this game"));

            if (comp.TieBreakOrder != item.TieBreakOrder ||
                (item.TieBreakMetric.HasValue && comp.TieBreakMetric != item.TieBreakMetric.Value))
            {
                tieBreakChanged = true;
            }
        }

        GameScoreCalculationSnapshot? archiveSnapshot = null;
        if (game.TotalScoreMode is (TotalScoreMode.Composite or TotalScoreMode.CustomFormula) && tieBreakChanged)
        {
            var currentBoard = await gameRepository.GenScoreboard(game, token);
            archiveSnapshot = ScoreboardSnapshotService.CreateArchiveEntity(
                gameId,
                currentBoard,
                ScoreSnapshotTrigger.ConfigChanged,
                "调整评分项排序与同分优先级",
                GetCurrentUserId(),
                User.Identity?.Name ?? "admin");
        }

        await using var trans = await context.Database.BeginTransactionAsync(token);
        if (archiveSnapshot is not null)
            context.GameScoreCalculationSnapshots.Add(archiveSnapshot);

        var now = DateTimeOffset.UtcNow;
        foreach (var item in model.Items)
        {
            var comp = byId[item.Id];
            comp.SortOrder = item.SortOrder;
            if (!comp.IsArchived)
            {
                comp.TieBreakOrder = item.TieBreakOrder;
                if (item.TieBreakMetric.HasValue)
                    comp.TieBreakMetric = item.TieBreakMetric.Value;
            }
            comp.UpdatedAt = now;
        }

        await context.SaveChangesAsync(token);
        await trans.CommitAsync(token);

        await InvalidateGameAndScoreboardAsync(gameId, token);
        return await GetScoreConfig(gameId, token);
    }

    [RequireAdmin]
    [HttpDelete("score-config/components/{componentId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteComponent(
        [FromRoute] int gameId,
        [FromRoute] Guid componentId,
        CancellationToken token)
    {
        var game = await context.Games.FindAsync([gameId], token);
        if (game is null)
            return NotFound(new RequestResponse("Game not found"));

        var entity = await context.GameScoreComponents
            .FirstOrDefaultAsync(c => c.GameId == gameId && c.Id == componentId, token);
        if (entity is null)
            return NotFound(new RequestResponse("Score component not found"));

        if (entity.Kind == ScoreComponentKind.CtfChallenges)
            return BadRequest(new RequestResponse("Built-in CTF component cannot be deleted"));

        if (IsReferencedByActiveCustomFormula(game, entity.Key))
            return BadRequest(new RequestResponse($"评分项「{entity.Name}」({entity.Key}) 正在被当前总分公式引用，请先修改公式移除该变量后再删除"));

        var hasAdjustments = await context.ScoreAdjustments
            .AnyAsync(a => a.GameId == gameId && a.ComponentId == componentId, token);
        if (hasAdjustments)
            return Conflict(new RequestResponse("Component has existing score adjustments and cannot be deleted; archive it instead"));

        await using var trans = await context.Database.BeginTransactionAsync(token);
        if (game.PrimarySortComponentId == componentId)
            game.PrimarySortComponentId = null;
        if (game.DefaultTimelineComponentId == componentId)
            game.DefaultTimelineComponentId = null;

        context.GameScoreComponents.Remove(entity);
        await context.SaveChangesAsync(token);
        await trans.CommitAsync(token);

        await InvalidateGameAndScoreboardAsync(gameId, token);
        return NoContent();
    }

    [RequireAdmin]
    [HttpPost("score-config/components/{componentId:guid}/archive")]
    [ProducesResponseType(typeof(ScoreComponentDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetArchiveStatus(
        [FromRoute] int gameId,
        [FromRoute] Guid componentId,
        [FromBody] ScoreComponentArchiveModel model,
        CancellationToken token)
    {
        var game = await context.Games.FindAsync([gameId], token);
        if (game is null)
            return NotFound(new RequestResponse("Game not found"));

        var components = await EnsureAndLoadComponentsAsync(gameId, token);
        var entity = components.FirstOrDefault(c => c.Id == componentId);
        if (entity is null)
            return NotFound(new RequestResponse("Score component not found"));

        if (entity.Kind == ScoreComponentKind.CtfChallenges && model.IsArchived)
            return BadRequest(new RequestResponse("Built-in CTF component cannot be archived"));

        if (entity.IsArchived == model.IsArchived)
        {
            var cnt = await context.ScoreAdjustments.CountAsync(a => a.GameId == gameId && a.ComponentId == componentId, token);
            return Ok(ToDto(entity, cnt, null));
        }

        if (model.IsArchived && IsReferencedByActiveCustomFormula(game, entity.Key))
            return BadRequest(new RequestResponse($"评分项「{entity.Name}」({entity.Key}) 正在被当前总分公式引用，请先修改公式移除该变量后再归档"));

        // Unarchiving (true -> false): enforce same !IsArchived per-game trimmed name uniqueness
        if (!model.IsArchived)
        {
            var trimmedName = entity.Name.Trim();
            var duplicate = components.Any(c =>
                c.Id != entity.Id &&
                !c.IsArchived &&
                string.Equals(c.Name.Trim(), trimmedName, StringComparison.OrdinalIgnoreCase));
            if (duplicate)
                return Conflict(new RequestResponse($"Cannot unarchive: an active component named '{trimmedName}' already exists in this game"));
        }

        GameScoreCalculationSnapshot? archiveSnapshot = null;
        if (model.IsArchived &&
            ((game.TotalScoreMode == TotalScoreMode.Composite && entity.FormulaMode != ScoreFormulaMode.Excluded) ||
             (game.TotalScoreMode == TotalScoreMode.CustomFormula && entity.TieBreakOrder.HasValue)))
        {
            var currentBoard = await gameRepository.GenScoreboard(game, token);
            archiveSnapshot = ScoreboardSnapshotService.CreateArchiveEntity(
                gameId,
                currentBoard,
                ScoreSnapshotTrigger.ConfigChanged,
                $"归档参与计分项：{entity.Name}",
                GetCurrentUserId(),
                User.Identity?.Name ?? "admin");
        }

        await using var trans = await context.Database.BeginTransactionAsync(token);
        if (archiveSnapshot is not null)
            context.GameScoreCalculationSnapshots.Add(archiveSnapshot);

        entity.IsArchived = model.IsArchived;
        if (model.IsArchived)
        {
            entity.FormulaMode = ScoreFormulaMode.Excluded;
            entity.ShowOnScoreboard = false;
            entity.TieBreakOrder = null;

            if (game.PrimarySortComponentId == componentId)
                game.PrimarySortComponentId = null;
            if (game.DefaultTimelineComponentId == componentId)
                game.DefaultTimelineComponentId = null;
        }
        entity.UpdatedAt = DateTimeOffset.UtcNow;

        await context.SaveChangesAsync(token);
        await trans.CommitAsync(token);

        await InvalidateGameAndScoreboardAsync(gameId, token);

        var adjCount = await context.ScoreAdjustments.CountAsync(a => a.GameId == gameId && a.ComponentId == componentId, token);
        return Ok(ToDto(entity, adjCount, null));
    }

    [RequireMonitor]
    [HttpGet("score-snapshots")]
    [ProducesResponseType(typeof(ScoreSnapshotSummaryDto[]), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListSnapshots([FromRoute] int gameId, CancellationToken token)
    {
        var gameExists = await context.Games.AnyAsync(g => g.Id == gameId, token);
        if (!gameExists)
            return NotFound(new RequestResponse("Game not found"));

        var items = await context.GameScoreCalculationSnapshots
            .AsNoTracking()
            .Where(s => s.GameId == gameId)
            .OrderBy(s => s.IsArchive) // LiveLatest (false) first
            .ThenByDescending(s => s.CreatedAt)
            .Take(50)
            .Select(s => new ScoreSnapshotSummaryDto
            {
                Id = s.Id,
                GameId = s.GameId,
                TriggerType = s.TriggerType,
                IsArchive = s.IsArchive,
                TotalScoreMode = s.TotalScoreMode,
                FormulaExpression = s.FormulaExpression,
                Note = s.Note,
                OperatorId = s.OperatorId,
                OperatorName = s.OperatorName,
                CreatedAt = s.CreatedAt
            })
            .ToArrayAsync(token);

        return Ok(items);
    }

    [RequireMonitor]
    [HttpGet("score-snapshots/{snapshotId:guid}")]
    [ProducesResponseType(typeof(ScoreSnapshotDetailDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSnapshotDetail(
        [FromRoute] int gameId,
        [FromRoute] Guid snapshotId,
        CancellationToken token)
    {
        var snap = await context.GameScoreCalculationSnapshots
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.GameId == gameId && s.Id == snapshotId, token);

        if (snap is null)
            return NotFound(new RequestResponse("Snapshot not found"));

        var meta = JsonSerializer.Deserialize<SnapshotComponentMeta[]>(snap.ComponentsMetaJson, SnapshotJsonOptions) ?? [];
        var teams = JsonSerializer.Deserialize<SnapshotTeamRow[]>(snap.TeamBreakdownJson, SnapshotJsonOptions) ?? [];

        return Ok(new ScoreSnapshotDetailDto
        {
            Id = snap.Id,
            GameId = snap.GameId,
            TriggerType = snap.TriggerType,
            IsArchive = snap.IsArchive,
            TotalScoreMode = snap.TotalScoreMode,
            FormulaExpression = snap.FormulaExpression,
            Note = snap.Note,
            OperatorId = snap.OperatorId,
            OperatorName = snap.OperatorName,
            CreatedAt = snap.CreatedAt,
            ComponentsMeta = meta,
            TeamBreakdown = teams
        });
    }

    [RequireAdmin]
    [HttpPost("score-snapshots")]
    [ProducesResponseType(typeof(ScoreSnapshotSummaryDto), StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateManualSnapshot(
        [FromRoute] int gameId,
        [FromBody] ScoreSnapshotCreateModel? model,
        CancellationToken token)
    {
        var game = await context.Games.AsNoTracking().FirstOrDefaultAsync(g => g.Id == gameId, token);
        if (game is null)
            return NotFound(new RequestResponse("Game not found"));

        var scoreboard = await gameRepository.GenScoreboard(game, token);
        var entity = ScoreboardSnapshotService.CreateArchiveEntity(
            gameId,
            scoreboard,
            ScoreSnapshotTrigger.ManualArchive,
            string.IsNullOrWhiteSpace(model?.Note) ? "管理员手动归档" : model!.Note,
            GetCurrentUserId(),
            User.Identity?.Name ?? "admin");

        context.GameScoreCalculationSnapshots.Add(entity);
        await context.SaveChangesAsync(token);

        return StatusCode(StatusCodes.Status201Created, new ScoreSnapshotSummaryDto
        {
            Id = entity.Id,
            GameId = entity.GameId,
            TriggerType = entity.TriggerType,
            IsArchive = entity.IsArchive,
            TotalScoreMode = entity.TotalScoreMode,
            FormulaExpression = entity.FormulaExpression,
            Note = entity.Note,
            OperatorId = entity.OperatorId,
            OperatorName = entity.OperatorName,
            CreatedAt = entity.CreatedAt
        });
    }

    private static bool IsReferencedByActiveCustomFormula(Game game, string componentKey)
    {
        if (game.TotalScoreMode != TotalScoreMode.CustomFormula || string.IsNullOrWhiteSpace(game.CustomTotalFormula))
            return false;

        var parsed = ScoreFormulaEngine.Parse(game.CustomTotalFormula, null);
        return parsed.ReferencedKeys.Contains(componentKey);
    }

    private static string FmtDec(decimal value) =>
        value.ToString("0.####", CultureInfo.InvariantCulture);

    private static BuiltinFormulaPresetDto[] BuildDynamicPresets(List<GameScoreComponent> activeComponents)
    {
        var valid = activeComponents.Where(c => ScoreFormulaEngine.IsValidFormulaKey(c.Key)).ToList();
        if (valid.Count == 0)
            return [];

        var presets = new List<BuiltinFormulaPresetDto>();

        // 1. Equivalent expansion of current Composite component configs (exact mirror including MAX(k,0) & CLAMP)
        var included = valid.Where(c => c.FormulaMode != ScoreFormulaMode.Excluded).ToList();
        if (included.Count > 0)
        {
            var terms = included.Select(c =>
            {
                var rawExpr = c.ClampNegativeToZero ? $"MAX({c.Key}, 0)" : c.Key;
                var w = FmtDec(c.Weight);
                var d = Math.Clamp(c.RoundingDigits, 0, 4);
                return c.FormulaMode switch
                {
                    ScoreFormulaMode.MaxNormalized =>
                        $"ROUND(CLAMP(DIV({rawExpr} * {w}, MAX_RAW({c.Key})), 0, {w}), {d})",
                    ScoreFormulaMode.FixedMaxNormalized =>
                        $"ROUND(DIV({rawExpr} * {w}, FULL({c.Key})), {d})",
                    ScoreFormulaMode.LinearWeight =>
                        $"ROUND({c.Key} * {w}, {d})",
                    _ => "0"
                };
            });
            presets.Add(new BuiltinFormulaPresetDto
            {
                Id = "from_current_composite",
                Name = "按当前分项配置生成等价公式",
                Description = "将当前参与总分的各评分项公式与权重无损展开为可编辑表达式（先乘后除）",
                Formula = string.Join(" + ", terms),
                RoundingDigits = 2
            });
        }

        // 2. OHCTF Finals 20 / 30 / 50 (strictly multiply-before-divide + negative clamped to 0)
        if (valid.Count >= 3)
        {
            var k1 = valid[0].Key;
            var k2 = valid[1].Key;
            var k3 = valid[2].Key;
            presets.Add(new BuiltinFormulaPresetDto
            {
                Id = "ohctf_20_30_50",
                Name = "决赛三段式（20 / 30 / 50 最高分归一化）",
                Description = $"按 {valid[0].Name}(20) + {valid[1].Name}(30) + {valid[2].Name}(50) 全场最高分归一化，先乘后除再四舍五入",
                Formula =
                    $"ROUND(DIV(MAX({k1}, 0) * 20, MAX_RAW({k1})), 2) + " +
                    $"ROUND(DIV(MAX({k2}, 0) * 30, MAX_RAW({k2})), 2) + " +
                    $"ROUND(DIV(MAX({k3}, 0) * 50, MAX_RAW({k3})), 2)",
                RoundingDigits = 2
            });
        }

        // 3. Equal weight MaxNormalized across visible components (sum = 100)
        var visible = valid.Where(c => c.ShowOnScoreboard).ToList();
        var equalTarget = visible.Count > 0 ? visible : valid;
        var eqWeights = new decimal[equalTarget.Count];
        var baseW = ScoreboardScoringEngine.RoundScore(100m / equalTarget.Count, 2);
        decimal accW = 0m;
        for (var i = 0; i < equalTarget.Count; i++)
        {
            eqWeights[i] = i == equalTarget.Count - 1 ? 100m - accW : baseW;
            accW += eqWeights[i];
        }
        presets.Add(new BuiltinFormulaPresetDto
        {
            Id = "max_norm_equal",
            Name = "全场最高分归一化（均分 100 分）",
            Description = "全部公开评分项按全场最高分归一化均分 100 分（先乘后除）",
            Formula = string.Join(" + ", equalTarget.Select((c, idx) =>
                $"ROUND(DIV(MAX({c.Key}, 0) * {FmtDec(eqWeights[idx])}, MAX_RAW({c.Key})), 2)")),
            RoundingDigits = 2
        });

        // 4. Fixed full score normalization (FULL(k) or 100 placeholder)
        presets.Add(new BuiltinFormulaPresetDto
        {
            Id = "fixed_max_norm",
            Name = "固定满分制归一化",
            Description = "按启用题静态满分和或固定满分折算（未设满分的手动项以 100 占位）",
            Formula = string.Join(" + ", equalTarget.Select((c, idx) =>
            {
                var denom = (c.Kind == ScoreComponentKind.CtfChallenges || c.MaxScore is > 0m)
                    ? $"FULL({c.Key})"
                    : "100";
                return $"ROUND(DIV(MAX({c.Key}, 0) * {FmtDec(eqWeights[idx])}, {denom}), 2)";
            })),
            RoundingDigits = 2
        });

        // 5. Direct sum 1:1
        presets.Add(new BuiltinFormulaPresetDto
        {
            Id = "direct_sum",
            Name = "原始分 1:1 直接累加",
            Description = "各公开评分项直接相加，不做归一化折算",
            Formula = string.Join(" + ", equalTarget.Select(c => c.Key)),
            RoundingDigits = 2
        });

        // 6. Threshold + Cap demo (IF + CLAMP + postfix %)
        if (valid.Count >= 2)
        {
            var k1 = valid[0].Key;
            var k2 = valid[1].Key;
            var formulaDemo = valid.Count >= 3
                ? $"ROUND(DIV(MAX({k1}, 0) * 40, MAX_RAW({k1})), 2) + ROUND(MAX({k2}, 0) * 30%, 2) + IF({k1} >= 100, CLAMP({valid[2].Key}, 0, 30), 0)"
                : $"ROUND(DIV(MAX({k1}, 0) * 60, MAX_RAW({k1})), 2) + IF({k1} >= 100, CLAMP({k2}, 0, 40), 0)";
            presets.Add(new BuiltinFormulaPresetDto
            {
                Id = "threshold_and_cap",
                Name = "达标门槛 + 上限封顶示例",
                Description = "演示 IF 条件门槛、后缀百分比（30%）与 CLAMP 上限封顶跨项组合写法",
                Formula = formulaDemo,
                RoundingDigits = 2
            });
        }

        return presets.ToArray();
    }

    private async Task<List<GameScoreComponent>> EnsureAndLoadComponentsAsync(int gameId, CancellationToken token)
    {
        var components = await context.GameScoreComponents
            .Where(c => c.GameId == gameId)
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => c.CreatedAt)
            .ToListAsync(token);

        if (components.All(c => c.Kind != ScoreComponentKind.CtfChallenges))
        {
            var ctf = GameScoreComponent.CreateDefaultCtf(gameId);
            context.GameScoreComponents.Add(ctf);
            await context.SaveChangesAsync(token);
            components.Insert(0, ctf);
        }

        return components;
    }

    private async Task<decimal> GetStaticEnabledChallengeScoreSumAsync(int gameId, CancellationToken token)
    {
        var rows = await context.GameChallenges
            .AsNoTracking()
            .Where(c => c.GameId == gameId && c.IsEnabled)
            .Select(c => new
            {
                c.OriginalScore,
                EnabledLevelCount = c.LevelConfigs.Count(l => l.IsEnabled),
                EnabledTrackCount = c.Tracks.Count(t => t.IsEnabled),
                LevelScoreSum = c.LevelConfigs.Where(l => l.IsEnabled).Sum(l => l.Score)
            })
            .ToListAsync(token);

        return rows.Sum(c =>
        {
            int? configured = c.EnabledLevelCount > 0
                ? c.LevelScoreSum * Math.Max(1, c.EnabledTrackCount)
                : null;
            return (decimal)(configured ?? c.OriginalScore);
        });
    }

    private static string? ValidateComponentModel(
        ScoreComponentUpsertModel model,
        ScoreComponentKind kind,
        List<GameScoreComponent> existingComponents,
        Guid? selfId)
    {
        if (string.IsNullOrWhiteSpace(model.Name))
            return "Component name is required";

        var trimmed = model.Name.Trim();
        if (trimmed.Length > 64)
            return "Component name must be 64 characters or fewer";

        var duplicate = existingComponents.Any(c =>
            c.Id != selfId &&
            !c.IsArchived &&
            string.Equals(c.Name.Trim(), trimmed, StringComparison.OrdinalIgnoreCase));
        if (duplicate)
            return $"An active component named '{trimmed}' already exists in this game";

        if (model.Weight < 0m || model.Weight > 10000m)
            return "Weight must be between 0 and 10000";

        if (decimal.Round(model.Weight, 4) != model.Weight)
            return "Weight supports at most 4 decimal places";

        if (model.RoundingDigits < 0 || model.RoundingDigits > 4)
            return "RoundingDigits must be between 0 and 4";

        if (model.MaxScore.HasValue)
        {
            if (model.MaxScore.Value <= 0m || model.MaxScore.Value > 100000000m)
                return "MaxScore must be greater than 0 and at most 100000000";
            if (decimal.Round(model.MaxScore.Value, 4) != model.MaxScore.Value)
                return "MaxScore supports at most 4 decimal places";
        }

        if (model.FormulaMode == ScoreFormulaMode.FixedMaxNormalized &&
            kind == ScoreComponentKind.ManualAdjustment &&
            (!model.MaxScore.HasValue || model.MaxScore.Value <= 0m))
        {
            return "MaxScore (> 0) is required for manual components using FixedMaxNormalized";
        }

        if (model.TieBreakOrder.HasValue && model.TieBreakOrder.Value < 1)
            return "TieBreakOrder must be a positive integer";

        return null;
    }

    private async Task<(string? Key, string? Error)> GenerateUniqueKeyAsync(int gameId, string? requestedKey, CancellationToken token)
    {
        var existingKeys = (await context.GameScoreComponents
            .AsNoTracking()
            .Where(c => c.GameId == gameId)
            .Select(c => c.Key)
            .ToListAsync(token)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(requestedKey))
        {
            var normalized = requestedKey.Trim().ToLowerInvariant();
            if (!ScoreFormulaEngine.ValidKeyRegex().IsMatch(normalized))
                return (null, "变量名（Key）须以小写字母开头，仅含小写字母、数字和下划线（最长 32 位）");
            if (ScoreFormulaEngine.ReservedKeywords.Contains(normalized))
                return (null, $"变量名 '{normalized}' 为公式保留关键字，请更换其他名称");
            if (existingKeys.Contains(normalized))
                return (null, $"变量名 '{normalized}' 在当前比赛中已存在");
            return (normalized, null);
        }

        var idx = 1;
        while (true)
        {
            var candidate = $"item_{idx++}";
            if (!existingKeys.Contains(candidate))
                return (candidate, null);
        }
    }

    private async Task InvalidateGameAndScoreboardAsync(int gameId, CancellationToken token)
    {
        await cacheHelper.RemoveAsync(CacheKey.GameCache(gameId), token);
        await cacheHelper.FlushScoreboardCache(gameId, token);
    }

    private Guid? GetCurrentUserId()
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(raw, out var id) ? id : null;
    }

    private static ScoreComponentDto ToDto(GameScoreComponent c, int adjCount, decimal? maxRawPreview) => new()
    {
        Id = c.Id,
        GameId = c.GameId,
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
        TieBreakMetric = c.TieBreakMetric,
        IsArchived = c.IsArchived,
        AdjustmentCount = adjCount,
        CurrentMaxRawPreview = maxRawPreview,
        CreatedAt = c.CreatedAt,
        UpdatedAt = c.UpdatedAt
    };
}
