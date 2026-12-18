using System.Globalization;
using System.Net.Mime;
using System.Security.Claims;
using System.Text;
using GZCTF.Middlewares;
using GZCTF.Models.Data;
using GZCTF.Models.Request.Edit;
using GZCTF.Models.Response;
using GZCTF.Repositories.Interface;
using GZCTF.Services.Cache;
using GZCTF.Services.Scoring;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace GZCTF.Controllers;

/// <summary>
/// 队伍分数调整 API —— 支持按自定义评分项精确小数录入、0day 等级算分、直接编辑、软作废/恢复及不可篡改审计历史
/// </summary>
[ApiController]
[Route("api/admin/games/{gameId:int}/score-adjustments")]
[Produces(MediaTypeNames.Application.Json)]
[ProducesResponseType(typeof(RequestResponse), StatusCodes.Status400BadRequest)]
[ProducesResponseType(typeof(RequestResponse), StatusCodes.Status401Unauthorized)]
[ProducesResponseType(typeof(RequestResponse), StatusCodes.Status403Forbidden)]
public class ScoreAdjustmentController(
    AppDbContext context,
    CacheHelper cacheHelper,
    IGameNoticeRepository gameNoticeRepository,
    ChallengeScoreService challengeScoreService) : ControllerBase
{
    private const decimal MaxAbsDelta = 100_000_000m;
    private const string AuditLogRevisionConstraint = "IX_ScoreAdjustmentAuditLogs_AdjustmentId_Revision";

    private static readonly IReadOnlyDictionary<ZeroDaySeverity, decimal> ZeroDaySeverityMultipliers =
        new Dictionary<ZeroDaySeverity, decimal>
        {
            [ZeroDaySeverity.Critical] = 100m,
            [ZeroDaySeverity.High] = 60m,
            [ZeroDaySeverity.Medium] = 30m,
            [ZeroDaySeverity.Low] = 10m
        };

    /// <summary>创建调分记录（按自定义评分项直接录精确小数，或开启 0day 模板时按严重等级算分）</summary>
    [RequireAdmin]
    [HttpPost]
    [ProducesResponseType(typeof(ScoreAdjustmentDto), StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(
        [FromRoute] int gameId,
        [FromBody] ScoreAdjustmentCreateModel model,
        CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(model.Reason))
            return BadRequest(new RequestResponse("Reason is required"));

        var reason = model.Reason.Trim();
        if (reason.Length > 512)
            return BadRequest(new RequestResponse("Reason must be 512 characters or fewer"));

        var game = await context.Games.FindAsync([gameId], token);
        if (game is null)
            return NotFound(new RequestResponse("Game not found"));

        var team = await context.Teams.FindAsync([model.TeamId], token);
        if (team is null)
            return NotFound(new RequestResponse("Team not found"));

        var isParticipant = await context.Participations
            .AnyAsync(p => p.GameId == gameId && p.TeamId == model.TeamId, token);
        if (!isParticipant)
            return BadRequest(new RequestResponse("Team is not participating in this game"));

        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userId, out var operatorId))
            return Unauthorized(new RequestResponse("User not found"));
        var operatorName = User.Identity?.Name ?? "admin";

        // Resolve ComponentId
        GameScoreComponent? component;
        if (model.ComponentId is { } compId)
        {
            component = await context.GameScoreComponents
                .FirstOrDefaultAsync(c => c.GameId == gameId && c.Id == compId, token);
            if (component is null)
                return BadRequest(new RequestResponse("Score component not found in this game"));
        }
        else if (game.TotalScoreMode == TotalScoreMode.LegacySum)
        {
            component = await context.GameScoreComponents
                .FirstOrDefaultAsync(c => c.GameId == gameId && c.Key == GameScoreComponent.ZeroDayKey && !c.IsArchived, token)
                ?? await context.GameScoreComponents
                    .Where(c => c.GameId == gameId && c.Kind == ScoreComponentKind.ManualAdjustment && !c.IsArchived)
                    .OrderBy(c => c.SortOrder)
                    .FirstOrDefaultAsync(token);

            if (component is null)
                return BadRequest(new RequestResponse("No active score component available for this game"));
        }
        else
        {
            return BadRequest(new RequestResponse("ComponentId is required"));
        }

        if (component.Kind != ScoreComponentKind.ManualAdjustment)
            return BadRequest(new RequestResponse("Cannot record manual adjustments on built-in CTF component"));

        if (component.IsArchived)
            return BadRequest(new RequestResponse("Cannot record score adjustments on an archived component"));

        decimal delta;
        ZeroDaySeverity? zeroDaySeverity = null;
        var category = model.Category;

        if (category == ScoreAdjustmentCategory.ZeroDayBonus)
        {
            if (!component.EnableZeroDayPreset)
                return BadRequest(new RequestResponse("Selected component does not enable 0day severity preset"));

            if (model.ZeroDaySeverity is not { } severity)
                return BadRequest(new RequestResponse("0day severity is required"));

            zeroDaySeverity = severity;
            delta = Math.Max(1, game.ZeroDayBaseScore) * ZeroDaySeverityMultipliers[severity];
        }
        else
        {
            var deltaError = ValidateManualDelta(model.Delta);
            if (deltaError is not null)
                return BadRequest(new RequestResponse(deltaError));
            delta = model.Delta;
        }

        var relatedInfo = string.IsNullOrWhiteSpace(model.RelatedInfo) ? null : model.RelatedInfo.Trim();
        if (relatedInfo is { Length: > 256 })
            return BadRequest(new RequestResponse("RelatedInfo must be 256 characters or fewer"));

        var now = DateTimeOffset.UtcNow;
        var adjustment = new ScoreAdjustment
        {
            Id = Guid.NewGuid(),
            GameId = gameId,
            TeamId = model.TeamId,
            ComponentId = component.Id,
            Delta = delta,
            Reason = reason,
            Category = category,
            ZeroDaySeverity = zeroDaySeverity,
            RelatedInfo = relatedInfo,
            IsVoided = false,
            Revision = 1,
            OperatorId = operatorId,
            CreatedAt = now
        };

        var auditLog = new ScoreAdjustmentAuditLog
        {
            Id = Guid.NewGuid(),
            AdjustmentId = adjustment.Id,
            GameId = gameId,
            TeamId = model.TeamId,
            Revision = 1,
            Action = ScoreAdjustmentAuditAction.Created,
            NewComponentId = component.Id,
            NewDelta = delta,
            NewReason = reason,
            NewZeroDaySeverity = zeroDaySeverity,
            NewRelatedInfo = relatedInfo,
            OldIsVoided = false,
            NewIsVoided = false,
            EditComment = "创建调分记录",
            OperatorId = operatorId,
            OperatorName = operatorName,
            CreatedAt = now
        };

        await using var trans = await context.Database.BeginTransactionAsync(token);
        context.ScoreAdjustments.Add(adjustment);
        context.ScoreAdjustmentAuditLogs.Add(auditLog);
        await context.SaveChangesAsync(token);
        await trans.CommitAsync(token);

        var shouldPublishNotice = model.PublishNotice ?? component.PublishNotice;
        if (shouldPublishNotice)
        {
            var noticeReason = game.TotalScoreMode == TotalScoreMode.LegacySum
                ? reason
                : $"[{component.Name}] {reason}";
            await PublishScoreNoticeAsync(gameId, team.Name, FormatSignedDelta(delta), noticeReason, operatorName, token);
        }

        await cacheHelper.FlushScoreboardCache(gameId, token);

        return CreatedAtAction(nameof(GetById),
            new { gameId, id = adjustment.Id },
            ToDto(adjustment, team.Name, component.Name, operatorName, null));
    }

    /// <summary>直接编辑已有调分记录（乐观锁 Revision + 不可篡改审计日志）</summary>
    [RequireAdmin]
    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(ScoreAdjustmentDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(
        [FromRoute] int gameId,
        [FromRoute] Guid id,
        [FromBody] ScoreAdjustmentUpdateModel model,
        CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(model.EditComment))
            return BadRequest(new RequestResponse("EditComment is required"));
        if (string.IsNullOrWhiteSpace(model.Reason))
            return BadRequest(new RequestResponse("Reason is required"));
        if (model.ExpectedRevision < 1)
            return BadRequest(new RequestResponse("ExpectedRevision must be >= 1"));

        var editComment = model.EditComment.Trim();
        var newReason = model.Reason.Trim();
        if (editComment.Length > 512 || newReason.Length > 512)
            return BadRequest(new RequestResponse("Reason and EditComment must be 512 characters or fewer"));

        var adjustment = await context.ScoreAdjustments
            .Include(a => a.Team)
            .Include(a => a.Operator)
            .FirstOrDefaultAsync(a => a.GameId == gameId && a.Id == id, token);
        if (adjustment is null)
            return NotFound(new RequestResponse("Score adjustment not found"));

        if (adjustment.Revision != model.ExpectedRevision)
            return Conflict(new RequestResponse($"Revision mismatch: expected {model.ExpectedRevision}, current is {adjustment.Revision}"));

        var game = await context.Games.AsNoTracking().FirstOrDefaultAsync(g => g.Id == gameId, token);
        if (game is null)
            return NotFound(new RequestResponse("Game not found"));

        var targetComponent = await context.GameScoreComponents
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.GameId == gameId && c.Id == model.ComponentId, token);
        if (targetComponent is null)
            return BadRequest(new RequestResponse("Target score component not found in this game"));
        if (targetComponent.Kind != ScoreComponentKind.ManualAdjustment)
            return BadRequest(new RequestResponse("Cannot move adjustment to built-in CTF component"));
        if (targetComponent.IsArchived)
            return BadRequest(new RequestResponse("Cannot move adjustment to an archived component"));

        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userId, out var operatorId))
            return Unauthorized(new RequestResponse("User not found"));
        var operatorName = User.Identity?.Name ?? "admin";

        // Determine category, severity, and delta (sync Category on transfer; preserve historical ZeroDayBonus delta if severity unchanged)
        ScoreAdjustmentCategory newCategory;
        ZeroDaySeverity? newSeverity;
        decimal newDelta;

        if (!targetComponent.EnableZeroDayPreset)
        {
            newCategory = ScoreAdjustmentCategory.Manual;
            newSeverity = null;
            var deltaErr = ValidateManualDelta(model.Delta);
            if (deltaErr is not null)
                return BadRequest(new RequestResponse(deltaErr));
            newDelta = model.Delta;
        }
        else if (model.Category == ScoreAdjustmentCategory.ZeroDayBonus)
        {
            if (model.ZeroDaySeverity is not { } severity)
                return BadRequest(new RequestResponse("0day severity is required"));

            newCategory = ScoreAdjustmentCategory.ZeroDayBonus;
            newSeverity = severity;

            var switchedToZeroDay = adjustment.Category != ScoreAdjustmentCategory.ZeroDayBonus;
            var severityChanged = adjustment.ZeroDaySeverity != severity;
            newDelta = (switchedToZeroDay || severityChanged)
                ? Math.Max(1, game.ZeroDayBaseScore) * ZeroDaySeverityMultipliers[severity]
                : adjustment.Delta;
        }
        else
        {
            newCategory = ScoreAdjustmentCategory.Manual;
            newSeverity = null;
            var deltaErr = ValidateManualDelta(model.Delta);
            if (deltaErr is not null)
                return BadRequest(new RequestResponse(deltaErr));
            newDelta = model.Delta;
        }

        var newRelatedInfo = string.IsNullOrWhiteSpace(model.RelatedInfo) ? null : model.RelatedInfo.Trim();
        if (newRelatedInfo is { Length: > 256 })
            return BadRequest(new RequestResponse("RelatedInfo must be 256 characters or fewer"));

        var unchanged =
            adjustment.ComponentId == targetComponent.Id &&
            adjustment.Delta == newDelta &&
            adjustment.Reason == newReason &&
            adjustment.Category == newCategory &&
            adjustment.ZeroDaySeverity == newSeverity &&
            adjustment.RelatedInfo == newRelatedInfo;

        if (unchanged)
            return BadRequest(new RequestResponse("No changes detected"));

        var now = DateTimeOffset.UtcNow;
        var nextRevision = adjustment.Revision + 1;

        var auditLog = new ScoreAdjustmentAuditLog
        {
            Id = Guid.NewGuid(),
            AdjustmentId = adjustment.Id,
            GameId = gameId,
            TeamId = adjustment.TeamId,
            Revision = nextRevision,
            Action = ScoreAdjustmentAuditAction.Updated,
            OldComponentId = adjustment.ComponentId,
            NewComponentId = targetComponent.Id,
            OldDelta = adjustment.Delta,
            NewDelta = newDelta,
            OldReason = adjustment.Reason,
            NewReason = newReason,
            OldZeroDaySeverity = adjustment.ZeroDaySeverity,
            NewZeroDaySeverity = newSeverity,
            OldRelatedInfo = adjustment.RelatedInfo,
            NewRelatedInfo = newRelatedInfo,
            OldIsVoided = adjustment.IsVoided,
            NewIsVoided = adjustment.IsVoided,
            EditComment = editComment,
            OperatorId = operatorId,
            OperatorName = operatorName,
            CreatedAt = now
        };

        var oldDeltaForNotice = adjustment.Delta;

        context.Entry(adjustment).Property(a => a.Revision).OriginalValue = model.ExpectedRevision;
        adjustment.ComponentId = targetComponent.Id;
        adjustment.Delta = newDelta;
        adjustment.Reason = newReason;
        adjustment.Category = newCategory;
        adjustment.ZeroDaySeverity = newSeverity;
        adjustment.RelatedInfo = newRelatedInfo;
        adjustment.Revision = nextRevision;
        adjustment.UpdatedById = operatorId;
        adjustment.UpdatedAt = now;

        context.ScoreAdjustmentAuditLogs.Add(auditLog);

        try
        {
            await using var trans = await context.Database.BeginTransactionAsync(token);
            await context.SaveChangesAsync(token);
            await trans.CommitAsync(token);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new RequestResponse("Score adjustment was modified concurrently; please reload and retry"));
        }
        catch (DbUpdateException ex) when (IsAuditRevisionUniqueViolation(ex))
        {
            return Conflict(new RequestResponse("Score adjustment was modified concurrently; please reload and retry"));
        }

        if (model.PublishCorrectionNotice)
        {
            var diffText = $"{FormatDecimal(oldDeltaForNotice)}→{FormatDecimal(newDelta)}";
            await PublishScoreNoticeAsync(
                gameId,
                adjustment.Team.Name,
                diffText,
                $"[{targetComponent.Name}·更正] {editComment}",
                operatorName,
                token);
        }

        await cacheHelper.FlushScoreboardCache(gameId, token);

        return Ok(ToDto(adjustment, adjustment.Team.Name, targetComponent.Name, adjustment.Operator?.UserName ?? string.Empty, operatorName));
    }

    /// <summary>软作废调分记录</summary>
    [RequireAdmin]
    [HttpPost("{id:guid}/void")]
    [ProducesResponseType(typeof(ScoreAdjustmentDto), StatusCodes.Status200OK)]
    public Task<IActionResult> Void(
        [FromRoute] int gameId,
        [FromRoute] Guid id,
        [FromBody] ScoreAdjustmentVoidModel model,
        CancellationToken token) =>
        ToggleVoidAsync(gameId, id, model, targetVoided: true, token);

    /// <summary>恢复已作废调分记录</summary>
    [RequireAdmin]
    [HttpPost("{id:guid}/restore")]
    [ProducesResponseType(typeof(ScoreAdjustmentDto), StatusCodes.Status200OK)]
    public Task<IActionResult> Restore(
        [FromRoute] int gameId,
        [FromRoute] Guid id,
        [FromBody] ScoreAdjustmentVoidModel model,
        CancellationToken token) =>
        ToggleVoidAsync(gameId, id, model, targetVoided: false, token);

    private async Task<IActionResult> ToggleVoidAsync(
        int gameId,
        Guid id,
        ScoreAdjustmentVoidModel model,
        bool targetVoided,
        CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(model.EditComment))
            return BadRequest(new RequestResponse("EditComment is required"));
        if (model.ExpectedRevision < 1)
            return BadRequest(new RequestResponse("ExpectedRevision must be >= 1"));

        var editComment = model.EditComment.Trim();
        if (editComment.Length > 512)
            return BadRequest(new RequestResponse("EditComment must be 512 characters or fewer"));

        var adjustment = await context.ScoreAdjustments
            .Include(a => a.Team)
            .Include(a => a.Component)
            .Include(a => a.Operator)
            .FirstOrDefaultAsync(a => a.GameId == gameId && a.Id == id, token);
        if (adjustment is null)
            return NotFound(new RequestResponse("Score adjustment not found"));

        if (adjustment.Revision != model.ExpectedRevision)
            return Conflict(new RequestResponse($"Revision mismatch: expected {model.ExpectedRevision}, current is {adjustment.Revision}"));

        if (adjustment.IsVoided == targetVoided)
            return BadRequest(new RequestResponse(targetVoided ? "Score adjustment is already voided" : "Score adjustment is not voided"));

        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userId, out var operatorId))
            return Unauthorized(new RequestResponse("User not found"));
        var operatorName = User.Identity?.Name ?? "admin";

        var now = DateTimeOffset.UtcNow;
        var nextRevision = adjustment.Revision + 1;

        var auditLog = new ScoreAdjustmentAuditLog
        {
            Id = Guid.NewGuid(),
            AdjustmentId = adjustment.Id,
            GameId = gameId,
            TeamId = adjustment.TeamId,
            Revision = nextRevision,
            Action = targetVoided ? ScoreAdjustmentAuditAction.Voided : ScoreAdjustmentAuditAction.Restored,
            OldComponentId = adjustment.ComponentId,
            NewComponentId = adjustment.ComponentId,
            OldDelta = adjustment.Delta,
            NewDelta = adjustment.Delta,
            OldReason = adjustment.Reason,
            NewReason = adjustment.Reason,
            OldZeroDaySeverity = adjustment.ZeroDaySeverity,
            NewZeroDaySeverity = adjustment.ZeroDaySeverity,
            OldRelatedInfo = adjustment.RelatedInfo,
            NewRelatedInfo = adjustment.RelatedInfo,
            OldIsVoided = adjustment.IsVoided,
            NewIsVoided = targetVoided,
            EditComment = editComment,
            OperatorId = operatorId,
            OperatorName = operatorName,
            CreatedAt = now
        };

        context.Entry(adjustment).Property(a => a.Revision).OriginalValue = model.ExpectedRevision;
        adjustment.IsVoided = targetVoided;
        adjustment.Revision = nextRevision;
        adjustment.UpdatedById = operatorId;
        adjustment.UpdatedAt = now;

        context.ScoreAdjustmentAuditLogs.Add(auditLog);

        try
        {
            await using var trans = await context.Database.BeginTransactionAsync(token);
            await context.SaveChangesAsync(token);
            await trans.CommitAsync(token);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new RequestResponse("Score adjustment was modified concurrently; please reload and retry"));
        }
        catch (DbUpdateException ex) when (IsAuditRevisionUniqueViolation(ex))
        {
            return Conflict(new RequestResponse("Score adjustment was modified concurrently; please reload and retry"));
        }

        if (model.PublishCorrectionNotice)
        {
            var tag = targetVoided ? "撤销" : "恢复";
            var deltaText = targetVoided ? FormatSignedDelta(-adjustment.Delta) : FormatSignedDelta(adjustment.Delta);
            await PublishScoreNoticeAsync(
                gameId,
                adjustment.Team.Name,
                deltaText,
                $"[{adjustment.Component.Name}·{tag}] {editComment}",
                operatorName,
                token);
        }

        await cacheHelper.FlushScoreboardCache(gameId, token);

        return Ok(ToDto(adjustment, adjustment.Team.Name, adjustment.Component.Name, adjustment.Operator?.UserName ?? string.Empty, operatorName));
    }

    /// <summary>获取单条调分记录（Monitor 只读可读）</summary>
    [RequireMonitor]
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ScoreAdjustmentDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetById([FromRoute] int gameId, [FromRoute] Guid id, CancellationToken token)
    {
        var adjustment = await context.ScoreAdjustments
            .AsNoTracking()
            .Include(a => a.Team)
            .Include(a => a.Component)
            .Include(a => a.Operator)
            .Include(a => a.UpdatedBy)
            .FirstOrDefaultAsync(a => a.GameId == gameId && a.Id == id, token);

        if (adjustment is null)
            return NotFound(new RequestResponse("Score adjustment not found"));

        return Ok(ToDto(
            adjustment,
            adjustment.Team.Name,
            adjustment.Component.Name,
            adjustment.Operator?.UserName ?? string.Empty,
            adjustment.UpdatedBy?.UserName));
    }

    /// <summary>调分记录列表（分页，支持按评分项、类别、队伍、作废状态过滤；Monitor 只读可读）</summary>
    [RequireMonitor]
    [HttpGet]
    [ProducesResponseType(typeof(ScoreAdjustmentListResponseDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(
        [FromRoute] int gameId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] ScoreAdjustmentCategory? category = null,
        [FromQuery] Guid? componentId = null,
        [FromQuery] int? teamId = null,
        [FromQuery] bool includeVoided = true,
        [FromQuery] bool zeroDayOnly = false,
        CancellationToken token = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = context.ScoreAdjustments
            .AsNoTracking()
            .Where(a => a.GameId == gameId);

        if (!includeVoided)
            query = query.Where(a => !a.IsVoided);

        if (zeroDayOnly)
            query = query.Where(a => a.Component.EnableZeroDayPreset && !a.Component.IsArchived);

        if (componentId.HasValue)
            query = query.Where(a => a.ComponentId == componentId.Value);

        if (category.HasValue)
            query = query.Where(a => a.Category == category.Value);

        if (teamId.HasValue)
            query = query.Where(a => a.TeamId == teamId.Value);

        var total = await query.CountAsync(token);
        var items = await query
            .OrderByDescending(a => a.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(a => new ScoreAdjustmentDto
            {
                Id = a.Id,
                GameId = a.GameId,
                TeamId = a.TeamId,
                TeamName = a.Team.Name,
                ComponentId = a.ComponentId,
                ComponentName = a.Component.Name,
                Delta = a.Delta,
                Reason = a.Reason,
                Category = a.Category,
                ZeroDaySeverity = a.ZeroDaySeverity,
                RelatedInfo = a.RelatedInfo,
                IsVoided = a.IsVoided,
                Revision = a.Revision,
                OperatorId = a.OperatorId,
                OperatorName = a.Operator.UserName ?? string.Empty,
                CreatedAt = a.CreatedAt,
                UpdatedById = a.UpdatedById,
                UpdatedByName = a.UpdatedBy != null ? a.UpdatedBy.UserName : null,
                UpdatedAt = a.UpdatedAt
            })
            .ToArrayAsync(token);

        var components = await context.GameScoreComponents
            .AsNoTracking()
            .Where(c => c.GameId == gameId && c.Kind == ScoreComponentKind.ManualAdjustment)
            .OrderBy(c => c.IsArchived)
            .ThenBy(c => c.SortOrder)
            .Select(c => new ScoreComponentBriefDto
            {
                Id = c.Id,
                Key = c.Key,
                Name = c.Name,
                Kind = c.Kind,
                EnableZeroDayPreset = c.EnableZeroDayPreset,
                PublishNotice = c.PublishNotice,
                IsArchived = c.IsArchived,
                SortOrder = c.SortOrder
            })
            .ToArrayAsync(token);

        return Ok(new ScoreAdjustmentListResponseDto
        {
            Data = items,
            Length = items.Length,
            Total = total,
            Components = components
        });
    }

    /// <summary>单条调分记录的不可篡改编辑历史</summary>
    [RequireMonitor]
    [HttpGet("{id:guid}/history")]
    [ProducesResponseType(typeof(ScoreAdjustmentAuditLogDto[]), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetHistory(
        [FromRoute] int gameId,
        [FromRoute] Guid id,
        CancellationToken token)
    {
        var exists = await context.ScoreAdjustments
            .AsNoTracking()
            .AnyAsync(a => a.GameId == gameId && a.Id == id, token);
        if (!exists)
            return NotFound(new RequestResponse("Score adjustment not found"));

        var logs = await context.ScoreAdjustmentAuditLogs
            .AsNoTracking()
            .Where(l => l.GameId == gameId && l.AdjustmentId == id)
            .OrderByDescending(l => l.Revision)
            .ToListAsync(token);

        return Ok(await EnrichAuditLogsAsync(gameId, logs, token));
    }

    /// <summary>比赛级全局调分审计日志分页查询</summary>
    [RequireMonitor]
    [HttpGet("audit-logs")]
    [ProducesResponseType(typeof(ArrayResponse<ScoreAdjustmentAuditLogDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListAuditLogs(
        [FromRoute] int gameId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 30,
        [FromQuery] int? teamId = null,
        [FromQuery] Guid? componentId = null,
        [FromQuery] ScoreAdjustmentAuditAction? action = null,
        CancellationToken token = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = BuildAuditLogQuery(gameId, teamId, componentId, action);
        var total = await query.CountAsync(token);
        var logs = await query
            .OrderByDescending(l => l.CreatedAt)
            .ThenByDescending(l => l.Revision)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(token);

        var enriched = await EnrichAuditLogsAsync(gameId, logs, token);
        return Ok(new ArrayResponse<ScoreAdjustmentAuditLogDto>(enriched, total));
    }

    /// <summary>导出全局调分审计日志 CSV（UTF-8 BOM + 防 CSV 公式注入）</summary>
    [RequireMonitor]
    [HttpGet("audit-logs/export")]
    public async Task<IActionResult> ExportAuditLogs(
        [FromRoute] int gameId,
        [FromQuery] int? teamId = null,
        [FromQuery] Guid? componentId = null,
        [FromQuery] ScoreAdjustmentAuditAction? action = null,
        CancellationToken token = default)
    {
        var logs = await BuildAuditLogQuery(gameId, teamId, componentId, action)
            .OrderByDescending(l => l.CreatedAt)
            .ThenByDescending(l => l.Revision)
            .Take(50000)
            .ToListAsync(token);

        var enriched = await EnrichAuditLogsAsync(gameId, logs, token);

        var sb = new StringBuilder();
        sb.AppendLine("时间(UTC),调分ID,版本,操作,队伍ID,队伍名,原评分项,新评分项,原分值,新分值,原0day级别,新0day级别,原状态,新状态,原理由,新理由,原备注,新备注,修改说明,操作人");

        foreach (var log in enriched)
        {
            sb.AppendLine(string.Join(",",
                CsvEscape(log.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)),
                CsvEscape(log.AdjustmentId.ToString()),
                CsvEscape(log.Revision.ToString(CultureInfo.InvariantCulture)),
                CsvEscape(log.Action.ToString()),
                CsvEscape(log.TeamId.ToString(CultureInfo.InvariantCulture)),
                CsvEscape(log.TeamName),
                CsvEscape(log.OldComponentName ?? string.Empty),
                CsvEscape(log.NewComponentName ?? string.Empty),
                CsvEscape(log.OldDelta?.ToString("0.####", CultureInfo.InvariantCulture) ?? string.Empty),
                CsvEscape(log.NewDelta?.ToString("0.####", CultureInfo.InvariantCulture) ?? string.Empty),
                CsvEscape(log.OldZeroDaySeverity?.ToString() ?? string.Empty),
                CsvEscape(log.NewZeroDaySeverity?.ToString() ?? string.Empty),
                CsvEscape(log.OldIsVoided ? "已作废" : "有效"),
                CsvEscape(log.NewIsVoided ? "已作废" : "有效"),
                CsvEscape(log.OldReason ?? string.Empty),
                CsvEscape(log.NewReason ?? string.Empty),
                CsvEscape(log.OldRelatedInfo ?? string.Empty),
                CsvEscape(log.NewRelatedInfo ?? string.Empty),
                CsvEscape(log.EditComment),
                CsvEscape(log.OperatorName)
            ));
        }

        var preamble = Encoding.UTF8.GetPreamble();
        var bodyBytes = Encoding.UTF8.GetBytes(sb.ToString());
        var bytes = new byte[preamble.Length + bodyBytes.Length];
        Buffer.BlockCopy(preamble, 0, bytes, 0, preamble.Length);
        Buffer.BlockCopy(bodyBytes, 0, bytes, preamble.Length, bodyBytes.Length);

        return File(bytes, "text/csv; charset=utf-8", $"score_audit_logs_game_{gameId}_{DateTimeOffset.UtcNow:yyyyMMddHHmmss}.csv");
    }

    /// <summary>0day 加分统计（按 EnableZeroDayPreset 项且未作废统一口径）</summary>
    [RequireMonitor]
    [HttpGet("zeroday-stats")]
    [ProducesResponseType(typeof(ZeroDayBonusStatsDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetZeroDayStats([FromRoute] int gameId, CancellationToken token)
    {
        var rows = await context.ScoreAdjustments
            .AsNoTracking()
            .Where(a => a.GameId == gameId
                        && !a.IsVoided
                        && a.Component.EnableZeroDayPreset
                        && !a.Component.IsArchived)
            .GroupBy(a => a.ZeroDaySeverity)
            .Select(g => new
            {
                Severity = g.Key,
                Count = g.Count(),
                TotalScore = g.Sum(a => a.Delta)
            })
            .ToArrayAsync(token);

        var stats = new ZeroDayBonusStatsDto();

        foreach (var row in rows)
        {
            stats.TotalScore += row.TotalScore;

            switch (row.Severity)
            {
                case ZeroDaySeverity.Critical:
                    stats.Critical = row.Count;
                    break;
                case ZeroDaySeverity.High:
                    stats.High = row.Count;
                    break;
                case ZeroDaySeverity.Medium:
                    stats.Medium = row.Count;
                    break;
                case ZeroDaySeverity.Low:
                    stats.Low = row.Count;
                    break;
                default:
                    stats.ManualCount += row.Count;
                    break;
            }
        }

        return Ok(stats);
    }

    /// <summary>某队在当前比赛各自定义评分项下的累计分与记录数汇总</summary>
    [RequireMonitor]
    [HttpGet("teams/{teamId:int}/summary")]
    [ProducesResponseType(typeof(TeamComponentScoreSummaryDto[]), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetTeamSummary(
        [FromRoute] int gameId,
        [FromRoute] int teamId,
        CancellationToken token)
    {
        var components = await context.GameScoreComponents
            .AsNoTracking()
            .Where(c => c.GameId == gameId && c.Kind == ScoreComponentKind.ManualAdjustment && !c.IsArchived)
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => c.CreatedAt)
            .ToListAsync(token);

        var stats = await context.ScoreAdjustments
            .AsNoTracking()
            .Where(a => a.GameId == gameId && a.TeamId == teamId)
            .GroupBy(a => a.ComponentId)
            .Select(g => new
            {
                ComponentId = g.Key,
                TotalDelta = g.Where(x => !x.IsVoided).Sum(x => x.Delta),
                ActiveCount = g.Count(x => !x.IsVoided),
                VoidedCount = g.Count(x => x.IsVoided)
            })
            .ToDictionaryAsync(x => x.ComponentId, token);

        var result = components.Select(c =>
        {
            stats.TryGetValue(c.Id, out var s);
            return new TeamComponentScoreSummaryDto
            {
                ComponentId = c.Id,
                ComponentName = c.Name,
                EnableZeroDayPreset = c.EnableZeroDayPreset,
                TotalDelta = s?.TotalDelta ?? 0m,
                ActiveCount = s?.ActiveCount ?? 0,
                VoidedCount = s?.VoidedCount ?? 0
            };
        }).ToArray();

        return Ok(result);
    }

    /// <summary>搜索队伍（Monitor 及以上可读；非 Admin 脱敏 TeamToken）</summary>
    [RequireMonitor]
    [HttpGet("/api/admin/games/{gameId:int}/teams/search")]
    [ProducesResponseType(typeof(TeamSearchResultDto[]), StatusCodes.Status200OK)]
    public async Task<IActionResult> SearchTeams(
        [FromRoute] int gameId,
        [FromQuery] string q,
        CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(q))
            return Ok(Array.Empty<TeamSearchResultDto>());

        var keyword = q.Trim();
        var isAdmin = User.IsInRole(Role.Admin.ToString()) ||
                      string.Equals(User.FindFirstValue(ClaimTypes.Role), Role.Admin.ToString(), StringComparison.OrdinalIgnoreCase);

        var teamIds = await context.Participations
            .Where(p => p.GameId == gameId)
            .Select(p => p.TeamId)
            .Distinct()
            .ToListAsync(token);

        var teams = await context.Teams
            .AsNoTracking()
            .Where(t => teamIds.Contains(t.Id))
            .Where(t =>
                EF.Functions.ILike(t.Name, $"%{keyword}%") ||
                (isAdmin && EF.Functions.ILike(t.InviteToken, $"%{keyword}%")) ||
                t.Members!.Any(m =>
                    EF.Functions.ILike(m.UserName!, $"%{keyword}%")))
            .Select(t => new TeamSearchResultDto
            {
                TeamId = t.Id,
                TeamName = t.Name,
                TeamToken = isAdmin ? t.InviteToken : string.Empty,
                Members = t.Members!.Select(m => m.UserName!).ToArray()
            })
            .Take(20)
            .ToListAsync(token);

        var zeroDayBaseScore = await context.Games
            .Where(g => g.Id == gameId)
            .Select(g => g.ZeroDayBaseScore)
            .FirstOrDefaultAsync(token);
        zeroDayBaseScore = Math.Max(1, zeroDayBaseScore);

        foreach (var team in teams)
        {
            team.ZeroDayBaseScore = zeroDayBaseScore;

            var gate = await challengeScoreService.GetZeroDayGateStatusForTeam(gameId, team.TeamId, token);
            if (gate is null)
                continue;

            team.NdayScore = gate.Value.NdayScore;
            team.ZeroDayNdayScoreRequirement = gate.Value.RequiredScore;
            team.CanReceiveZeroDayBonus = gate.Value.CanSubmit;
        }

        return Ok(teams);
    }

    private IQueryable<ScoreAdjustmentAuditLog> BuildAuditLogQuery(
        int gameId,
        int? teamId,
        Guid? componentId,
        ScoreAdjustmentAuditAction? action)
    {
        var query = context.ScoreAdjustmentAuditLogs
            .AsNoTracking()
            .Where(l => l.GameId == gameId);

        if (teamId.HasValue)
            query = query.Where(l => l.TeamId == teamId.Value);

        if (componentId.HasValue)
            query = query.Where(l => l.NewComponentId == componentId.Value || l.OldComponentId == componentId.Value);

        if (action.HasValue)
            query = query.Where(l => l.Action == action.Value);

        return query;
    }

    private async Task<ScoreAdjustmentAuditLogDto[]> EnrichAuditLogsAsync(
        int gameId,
        List<ScoreAdjustmentAuditLog> logs,
        CancellationToken token)
    {
        if (logs.Count == 0)
            return [];

        var compMap = await context.GameScoreComponents
            .AsNoTracking()
            .Where(c => c.GameId == gameId)
            .ToDictionaryAsync(c => c.Id, c => c.Name, token);

        var teamIds = logs.Select(l => l.TeamId).Distinct().ToList();
        var teamMap = await context.Teams
            .AsNoTracking()
            .Where(t => teamIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, t => t.Name, token);

        return logs.Select(l => new ScoreAdjustmentAuditLogDto
        {
            Id = l.Id,
            AdjustmentId = l.AdjustmentId,
            GameId = l.GameId,
            TeamId = l.TeamId,
            TeamName = teamMap.GetValueOrDefault(l.TeamId, $"#{l.TeamId}"),
            Revision = l.Revision,
            Action = l.Action,
            OldComponentId = l.OldComponentId,
            OldComponentName = l.OldComponentId.HasValue ? compMap.GetValueOrDefault(l.OldComponentId.Value) : null,
            NewComponentId = l.NewComponentId,
            NewComponentName = l.NewComponentId.HasValue ? compMap.GetValueOrDefault(l.NewComponentId.Value) : null,
            OldDelta = l.OldDelta,
            NewDelta = l.NewDelta,
            OldReason = l.OldReason,
            NewReason = l.NewReason,
            OldZeroDaySeverity = l.OldZeroDaySeverity,
            NewZeroDaySeverity = l.NewZeroDaySeverity,
            OldRelatedInfo = l.OldRelatedInfo,
            NewRelatedInfo = l.NewRelatedInfo,
            OldIsVoided = l.OldIsVoided,
            NewIsVoided = l.NewIsVoided,
            EditComment = l.EditComment,
            OperatorId = l.OperatorId,
            OperatorName = l.OperatorName,
            CreatedAt = l.CreatedAt
        }).ToArray();
    }

    private async Task PublishScoreNoticeAsync(
        int gameId,
        string teamName,
        string deltaText,
        string reason,
        string operatorName,
        CancellationToken token)
    {
        var notice = new GameNotice
        {
            GameId = gameId,
            Type = NoticeType.ScoreAdjustment,
            Values =
            [
                teamName,
                deltaText,
                reason,
                operatorName
            ],
            PublishTimeUtc = DateTimeOffset.UtcNow
        };
        await gameNoticeRepository.AddNotice(notice, token);
    }

    private static string? ValidateManualDelta(decimal delta)
    {
        if (delta == 0m)
            return "Delta cannot be zero";
        if (Math.Abs(delta) > MaxAbsDelta)
            return $"Delta must be within [-{MaxAbsDelta}, {MaxAbsDelta}]";
        if (decimal.Round(delta, 4) != delta)
            return "Delta supports at most 4 decimal places";
        return null;
    }

    private static bool IsAuditRevisionUniqueViolation(DbUpdateException ex)
    {
        for (Exception? cur = ex; cur is not null; cur = cur.InnerException)
        {
            if (cur is PostgresException pg &&
                pg.SqlState == PostgresErrorCodes.UniqueViolation &&
                string.Equals(pg.ConstraintName, AuditLogRevisionConstraint, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static string FormatDecimal(decimal value) =>
        value.ToString("0.####", CultureInfo.InvariantCulture);

    private static string FormatSignedDelta(decimal value) =>
        value > 0m ? $"+{FormatDecimal(value)}" : FormatDecimal(value);

    private static string CsvEscape(string? raw)
    {
        var s = raw ?? string.Empty;
        if (s.Length > 0 && (s[0] == '=' || s[0] == '+' || s[0] == '-' || s[0] == '@' || s[0] == '\t' || s[0] == '\r'))
            s = "'" + s;

        var needsQuotes = s.Contains(',') || s.Contains('"') || s.Contains('\n') || s.Contains('\r');
        if (!needsQuotes)
            return s;
        return $"\"{s.Replace("\"", "\"\"")}\"";
    }

    private static ScoreAdjustmentDto ToDto(
        ScoreAdjustment a,
        string teamName,
        string componentName,
        string operatorName,
        string? updatedByName) => new()
    {
        Id = a.Id,
        GameId = a.GameId,
        TeamId = a.TeamId,
        TeamName = teamName,
        ComponentId = a.ComponentId,
        ComponentName = componentName,
        Delta = a.Delta,
        Reason = a.Reason,
        Category = a.Category,
        ZeroDaySeverity = a.ZeroDaySeverity,
        RelatedInfo = a.RelatedInfo,
        IsVoided = a.IsVoided,
        Revision = a.Revision,
        OperatorId = a.OperatorId,
        OperatorName = operatorName,
        CreatedAt = a.CreatedAt,
        UpdatedById = a.UpdatedById,
        UpdatedByName = updatedByName,
        UpdatedAt = a.UpdatedAt
    };
}
