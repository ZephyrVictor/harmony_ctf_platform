using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using GZCTF.Integration.Test.Base;
using GZCTF.Models;
using GZCTF.Models.Data;
using GZCTF.Models.Request.Account;
using GZCTF.Models.Request.Edit;
using GZCTF.Models.Request.Game;
using GZCTF.Models.Response;
using GZCTF.Repositories.Interface;
using GZCTF.Services.Cache;
using GZCTF.Utils;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NPOI.XSSF.UserModel;
using Xunit;

namespace GZCTF.Integration.Test.Tests.Api;

[Collection(nameof(IntegrationTestCollection))]
public class CustomScoringComponentsTests(GZCTFApplicationFactory factory)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new GZCTF.Utils.DateTimeOffsetJsonConverter() }
    };

    [Fact]
    public async Task EndToEnd_CustomComponents_DecimalPrecision_EditHistory_MonitorRbac_Snapshots_AndDeleteGame()
    {
        var adminPass = "Admin@Custom123";
        var admin = await TestDataSeeder.CreateUserAsync(factory.Services, TestDataSeeder.RandomName(), adminPass, role: Role.Admin);
        var monitorPass = "Monitor@Custom123";
        var monitor = await TestDataSeeder.CreateUserAsync(factory.Services, TestDataSeeder.RandomName(), monitorPass, role: Role.Monitor);

        var u1Pass = "Team1@Pass123";
        var u1 = await TestDataSeeder.CreateUserAsync(factory.Services, TestDataSeeder.RandomName(), u1Pass);
        var u2Pass = "Team2@Pass123";
        var u2 = await TestDataSeeder.CreateUserAsync(factory.Services, TestDataSeeder.RandomName(), u2Pass);

        var t1 = await TestDataSeeder.CreateTeamAsync(factory.Services, u1.Id, $"FinalsAlpha_{Guid.NewGuid():N}"[..16]);
        var t2 = await TestDataSeeder.CreateTeamAsync(factory.Services, u2.Id, $"FinalsBeta_{Guid.NewGuid():N}"[..16]);

        var game = await TestDataSeeder.CreateGameAsync(factory.Services, "OpenHarmony Finals Scoring Test");
        var challenge = await TestDataSeeder.CreateStaticChallengeAsync(factory.Services, game.Id, "OH-Vuln-1", "flag{oh_final_1}", originalScore: 100);

        using var adminClient = factory.CreateClient();
        (await adminClient.PostAsJsonAsync("/api/Account/LogIn", new LoginModel { UserName = admin.UserName, Password = adminPass })).EnsureSuccessStatusCode();

        using var monitorClient = factory.CreateClient();
        (await monitorClient.PostAsJsonAsync("/api/Account/LogIn", new LoginModel { UserName = monitor.UserName, Password = monitorPass })).EnsureSuccessStatusCode();

        using var c1 = factory.CreateClient();
        (await c1.PostAsJsonAsync("/api/Account/LogIn", new LoginModel { UserName = u1.UserName, Password = u1Pass })).EnsureSuccessStatusCode();
        (await c1.PostAsJsonAsync($"/api/Game/{game.Id}", new GameJoinModel { TeamId = t1.Id, CommitmentAccepted = true })).EnsureSuccessStatusCode();

        using var c2 = factory.CreateClient();
        (await c2.PostAsJsonAsync("/api/Account/LogIn", new LoginModel { UserName = u2.UserName, Password = u2Pass })).EnsureSuccessStatusCode();
        (await c2.PostAsJsonAsync($"/api/Game/{game.Id}", new GameJoinModel { TeamId = t2.Id, CommitmentAccepted = true })).EnsureSuccessStatusCode();

        using (var scope = factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var p1 = await ctx.Participations.SingleAsync(p => p.GameId == game.Id && p.TeamId == t1.Id);
            var p2 = await ctx.Participations.SingleAsync(p => p.GameId == game.Id && p.TeamId == t2.Id);
            var sub1 = new Submission { Answer = "flag{oh_final_1}", Status = AnswerResult.Accepted, UserId = u1.Id, TeamId = t1.Id, ParticipationId = p1.Id, GameId = game.Id, ChallengeId = challenge.Id, SubmitTimeUtc = DateTimeOffset.UtcNow };
            var sub2 = new Submission { Answer = "flag{oh_final_1}", Status = AnswerResult.Accepted, UserId = u2.Id, TeamId = t2.Id, ParticipationId = p2.Id, GameId = game.Id, ChallengeId = challenge.Id, SubmitTimeUtc = DateTimeOffset.UtcNow.AddSeconds(1) };
            ctx.Submissions.AddRange(sub1, sub2);
            await ctx.SaveChangesAsync();
            ctx.SubmissionRecords.AddRange(
                new SubmissionRecord { SubmissionId = sub1.Id, ScoreChange = 100, GameId = game.Id, ChallengeId = challenge.Id, ParticipationId = p1.Id, SubmissionType = "Correct" },
                new SubmissionRecord { SubmissionId = sub2.Id, ScoreChange = 50, GameId = game.Id, ChallengeId = challenge.Id, ParticipationId = p2.Id, SubmissionType = "Correct" }
            );
            await ctx.SaveChangesAsync();
        }

        var initCfgResp = await adminClient.GetAsync($"/api/admin/games/{game.Id}/score-config");
        initCfgResp.EnsureSuccessStatusCode();
        var initCfg = await initCfgResp.Content.ReadFromJsonAsync<GameScoreConfigDto>(JsonOpts);
        Assert.NotNull(initCfg);
        Assert.Equal(TotalScoreMode.Disabled, initCfg!.TotalScoreMode);
        var ctfComp = Assert.Single(initCfg.Components);
        Assert.Equal(ScoreComponentKind.CtfChallenges, ctfComp.Kind);

        Assert.Equal(HttpStatusCode.Forbidden, (await monitorClient.GetAsync($"/api/admin/games/{game.Id}/score-config")).StatusCode);

        var roadshowResp = await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-config/components", new ScoreComponentUpsertModel
        {
            Name = "答辩路演",
            FormulaMode = ScoreFormulaMode.Excluded,
            Weight = 30m,
            ShowOnScoreboard = true,
            SortOrder = 1
        });
        Assert.Equal(HttpStatusCode.Created, roadshowResp.StatusCode);
        var roadshowComp = (await roadshowResp.Content.ReadFromJsonAsync<ScoreComponentDto>(JsonOpts))!;

        var dupResp = await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-config/components", new ScoreComponentUpsertModel
        {
            Name = " 答辩路演 ",
            FormulaMode = ScoreFormulaMode.Excluded
        });
        Assert.Equal(HttpStatusCode.BadRequest, dupResp.StatusCode);

        var zdResp = await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-config/components", new ScoreComponentUpsertModel
        {
            Name = "0day漏洞",
            FormulaMode = ScoreFormulaMode.Excluded,
            Weight = 50m,
            EnableZeroDayPreset = true,
            ShowOnScoreboard = true,
            SortOrder = 2
        });
        Assert.Equal(HttpStatusCode.Created, zdResp.StatusCode);
        var zdComp = (await zdResp.Content.ReadFromJsonAsync<ScoreComponentDto>(JsonOpts))!;

        var draftResp = await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-config/components", new ScoreComponentUpsertModel
        {
            Name = "内部草稿",
            FormulaMode = ScoreFormulaMode.Excluded,
            ShowOnScoreboard = false,
            SortOrder = 3
        });
        Assert.Equal(HttpStatusCode.Created, draftResp.StatusCode);
        var draftComp = (await draftResp.Content.ReadFromJsonAsync<ScoreComponentDto>(JsonOpts))!;

        var adj1Resp = await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-adjustments", new ScoreAdjustmentCreateModel
        {
            ComponentId = roadshowComp.Id,
            TeamId = t1.Id,
            Delta = 85.0m,
            Reason = "路演初录",
            Category = ScoreAdjustmentCategory.Manual
        });
        Assert.Equal(HttpStatusCode.Created, adj1Resp.StatusCode);
        var adj1 = (await adj1Resp.Content.ReadFromJsonAsync<ScoreAdjustmentDto>(JsonOpts))!;
        Assert.Equal(1, adj1.Revision);
        Assert.Equal(85.0m, adj1.Delta);

        var editResp = await adminClient.PutAsJsonAsync($"/api/admin/games/{game.Id}/score-adjustments/{adj1.Id}", new ScoreAdjustmentUpdateModel
        {
            ExpectedRevision = 1,
            ComponentId = roadshowComp.Id,
            Delta = 86.75m,
            Reason = "路演最终均分",
            Category = ScoreAdjustmentCategory.Manual,
            EditComment = "修正评委均分小数"
        });
        editResp.EnsureSuccessStatusCode();
        var editedAdj1 = (await editResp.Content.ReadFromJsonAsync<ScoreAdjustmentDto>(JsonOpts))!;
        Assert.Equal(2, editedAdj1.Revision);
        Assert.Equal(86.75m, editedAdj1.Delta);

        var staleResp = await adminClient.PutAsJsonAsync($"/api/admin/games/{game.Id}/score-adjustments/{adj1.Id}", new ScoreAdjustmentUpdateModel
        {
            ExpectedRevision = 1,
            ComponentId = roadshowComp.Id,
            Delta = 90m,
            Reason = "stale",
            Category = ScoreAdjustmentCategory.Manual,
            EditComment = "should conflict"
        });
        Assert.Equal(HttpStatusCode.Conflict, staleResp.StatusCode);

        (await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-adjustments", new ScoreAdjustmentCreateModel
        {
            ComponentId = roadshowComp.Id,
            TeamId = t2.Id,
            Delta = 95.50m,
            Reason = "路演得分",
            Category = ScoreAdjustmentCategory.Manual
        })).EnsureSuccessStatusCode();

        var zdAdjResp = await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-adjustments", new ScoreAdjustmentCreateModel
        {
            ComponentId = zdComp.Id,
            TeamId = t1.Id,
            Reason = "OHSA-2026-001",
            Category = ScoreAdjustmentCategory.ZeroDayBonus,
            ZeroDaySeverity = ZeroDaySeverity.Critical,
            RelatedInfo = "CVE-2026-0001"
        });
        Assert.Equal(HttpStatusCode.Created, zdAdjResp.StatusCode);
        var zdAdj = (await zdAdjResp.Content.ReadFromJsonAsync<ScoreAdjustmentDto>(JsonOpts))!;
        Assert.Equal(100m, zdAdj.Delta);

        using (var scope = factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var g = await ctx.Games.FindAsync(game.Id);
            g!.ZeroDayBaseScore = 3;
            await ctx.SaveChangesAsync();
        }

        var zdReasonEdit = await adminClient.PutAsJsonAsync($"/api/admin/games/{game.Id}/score-adjustments/{zdAdj.Id}", new ScoreAdjustmentUpdateModel
        {
            ExpectedRevision = 1,
            ComponentId = zdComp.Id,
            Reason = "OHSA-2026-001 (补充说明)",
            Category = ScoreAdjustmentCategory.ZeroDayBonus,
            ZeroDaySeverity = ZeroDaySeverity.Critical,
            RelatedInfo = "CVE-2026-0001",
            EditComment = "仅补全说明"
        });
        zdReasonEdit.EnsureSuccessStatusCode();
        var zdAdjAfter = (await zdReasonEdit.Content.ReadFromJsonAsync<ScoreAdjustmentDto>(JsonOpts))!;
        Assert.Equal(100m, zdAdjAfter.Delta);

        var zdT2Resp = await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-adjustments", new ScoreAdjustmentCreateModel
        {
            ComponentId = zdComp.Id,
            TeamId = t2.Id,
            Delta = 30.5m,
            Reason = "=SUM(A1:A2) 手动折半0day",
            Category = ScoreAdjustmentCategory.Manual
        });
        var zdT2 = (await zdT2Resp.Content.ReadFromJsonAsync<ScoreAdjustmentDto>(JsonOpts))!;
        (await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-adjustments/{zdT2.Id}/void", new ScoreAdjustmentVoidModel
        {
            ExpectedRevision = 1,
            EditComment = "误录暂作废"
        })).EnsureSuccessStatusCode();

        var zdStatsWhileVoided = await (await monitorClient.GetAsync($"/api/admin/games/{game.Id}/score-adjustments/zeroday-stats"))
            .Content.ReadFromJsonAsync<ZeroDayBonusStatsDto>(JsonOpts);
        Assert.Equal(100m, zdStatsWhileVoided!.TotalScore);

        (await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-adjustments/{zdT2.Id}/restore", new ScoreAdjustmentVoidModel
        {
            ExpectedRevision = 2,
            EditComment = "复核有效恢复"
        })).EnsureSuccessStatusCode();

        var zdStatsRestored = await (await monitorClient.GetAsync($"/api/admin/games/{game.Id}/score-adjustments/zeroday-stats"))
            .Content.ReadFromJsonAsync<ZeroDayBonusStatsDto>(JsonOpts);
        Assert.Equal(130.5m, zdStatsRestored!.TotalScore);
        Assert.Equal(1, zdStatsRestored.Critical);
        Assert.Equal(1, zdStatsRestored.ManualCount);

        (await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-adjustments", new ScoreAdjustmentCreateModel
        {
            ComponentId = draftComp.Id,
            TeamId = t1.Id,
            Delta = 777m,
            Reason = "秘密草稿",
            Category = ScoreAdjustmentCategory.Manual
        })).EnsureSuccessStatusCode();

        var monList = await monitorClient.GetAsync($"/api/admin/games/{game.Id}/score-adjustments");
        monList.EnsureSuccessStatusCode();
        var monHist = await monitorClient.GetAsync($"/api/admin/games/{game.Id}/score-adjustments/{adj1.Id}/history");
        monHist.EnsureSuccessStatusCode();
        var histRows = await monHist.Content.ReadFromJsonAsync<ScoreAdjustmentAuditLogDto[]>(JsonOpts);
        Assert.Equal(2, histRows!.Length);
        Assert.Equal(ScoreAdjustmentAuditAction.Updated, histRows[0].Action);
        Assert.Equal(85.0m, histRows[0].OldDelta);
        Assert.Equal(86.75m, histRows[0].NewDelta);

        var csvResp = await monitorClient.GetAsync($"/api/admin/games/{game.Id}/score-adjustments/audit-logs/export");
        csvResp.EnsureSuccessStatusCode();
        var csvBytes = await csvResp.Content.ReadAsByteArrayAsync();
        Assert.True(csvBytes.Length > 3 && csvBytes[0] == 0xEF && csvBytes[1] == 0xBB && csvBytes[2] == 0xBF);
        var csvText = Encoding.UTF8.GetString(csvBytes, 3, csvBytes.Length - 3);
        Assert.Contains("'=SUM(A1:A2)", csvText);

        var monSearch = await (await monitorClient.GetAsync($"/api/admin/games/{game.Id}/teams/search?q=Finals"))
            .Content.ReadFromJsonAsync<TeamSearchResultDto[]>(JsonOpts);
        Assert.NotEmpty(monSearch!);
        Assert.All(monSearch!, t => Assert.Equal(string.Empty, t.TeamToken));

        Assert.Equal(HttpStatusCode.Forbidden, (await monitorClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-adjustments", new ScoreAdjustmentCreateModel
        {
            ComponentId = roadshowComp.Id, TeamId = t1.Id, Delta = 1m, Reason = "no"
        })).StatusCode);

        (await adminClient.PutAsJsonAsync($"/api/admin/games/{game.Id}/score-config/components/{ctfComp.Id}", new ScoreComponentUpsertModel
        {
            Name = "现场测评",
            FormulaMode = ScoreFormulaMode.MaxNormalized,
            Weight = 20m,
            ShowOnScoreboard = true,
            SortOrder = 0,
            TieBreakOrder = 3,
            TieBreakMetric = TieBreakMetric.Raw
        })).EnsureSuccessStatusCode();

        (await adminClient.PutAsJsonAsync($"/api/admin/games/{game.Id}/score-config/components/{roadshowComp.Id}", new ScoreComponentUpsertModel
        {
            Name = "答辩路演",
            FormulaMode = ScoreFormulaMode.MaxNormalized,
            Weight = 30m,
            ShowOnScoreboard = true,
            SortOrder = 1,
            TieBreakOrder = 2,
            TieBreakMetric = TieBreakMetric.Weighted
        })).EnsureSuccessStatusCode();

        (await adminClient.PutAsJsonAsync($"/api/admin/games/{game.Id}/score-config/components/{zdComp.Id}", new ScoreComponentUpsertModel
        {
            Name = "0day漏洞",
            FormulaMode = ScoreFormulaMode.MaxNormalized,
            Weight = 50m,
            EnableZeroDayPreset = true,
            ShowOnScoreboard = true,
            SortOrder = 2,
            TieBreakOrder = 1,
            TieBreakMetric = TieBreakMetric.Weighted
        })).EnsureSuccessStatusCode();

        (await adminClient.PutAsJsonAsync($"/api/admin/games/{game.Id}/score-config", new GameScoreConfigUpdateModel
        {
            TotalScoreMode = TotalScoreMode.Composite
        })).EnsureSuccessStatusCode();

        using (var scope = factory.Services.CreateScope())
        {
            var ch = scope.ServiceProvider.GetRequiredService<CacheHelper>();
            await ch.RemoveAsync(CacheKey.ScoreBoard(game.Id), CancellationToken.None);
        }

        var sbResp = await c1.GetAsync($"/api/Game/{game.Id}/Scoreboard");
        sbResp.EnsureSuccessStatusCode();
        var sbJson = await sbResp.Content.ReadFromJsonAsync<JsonElement>();

        var pubComps = sbJson.GetProperty("scoreComponents").EnumerateArray().Select(c => c.GetProperty("id").GetGuid()).ToList();
        Assert.DoesNotContain(draftComp.Id, pubComps);

        var sbItems = sbJson.GetProperty("items").EnumerateArray().ToDictionary(x => x.GetProperty("id").GetInt32());
        Assert.Equal(97.25m, sbItems[t1.Id].GetProperty("totalScore").GetDecimal());
        Assert.Equal(55.25m, sbItems[t2.Id].GetProperty("totalScore").GetDecimal());
        Assert.Equal(1, sbItems[t1.Id].GetProperty("rank").GetInt32());
        Assert.Equal(2, sbItems[t2.Id].GetProperty("rank").GetInt32());

        var manualSnapResp = await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-snapshots", new ScoreSnapshotCreateModel { Note = "决赛定稿" });
        Assert.Equal(HttpStatusCode.Created, manualSnapResp.StatusCode);

        var excelResp = await monitorClient.GetAsync($"/api/Game/{game.Id}/ScoreboardSheet");
        excelResp.EnsureSuccessStatusCode();
        await using (var s = await excelResp.Content.ReadAsStreamAsync())
        {
            using var wb = new XSSFWorkbook(s);
            Assert.Equal(2, wb.NumberOfSheets);
        }

        (await adminClient.PutAsJsonAsync($"/api/admin/games/{game.Id}/score-config", new GameScoreConfigUpdateModel
        {
            TotalScoreMode = TotalScoreMode.Disabled
        })).EnsureSuccessStatusCode();

        var snaps = await (await monitorClient.GetAsync($"/api/admin/games/{game.Id}/score-snapshots"))
            .Content.ReadFromJsonAsync<ScoreSnapshotSummaryDto[]>(JsonOpts);
        Assert.DoesNotContain(snaps!, s => !s.IsArchive);
        Assert.Contains(snaps!, s => s.TriggerType == ScoreSnapshotTrigger.ConfigChanged);
        Assert.Contains(snaps!, s => s.TriggerType == ScoreSnapshotTrigger.ManualArchive && s.Note == "决赛定稿");

        Assert.Equal(HttpStatusCode.Conflict, (await adminClient.DeleteAsync($"/api/admin/games/{game.Id}/score-config/components/{draftComp.Id}")).StatusCode);
        (await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-config/components/{draftComp.Id}/archive", new ScoreComponentArchiveModel { IsArchived = true })).EnsureSuccessStatusCode();
        (await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-config/components", new ScoreComponentUpsertModel { Name = "内部草稿" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-config/components/{draftComp.Id}/archive", new ScoreComponentArchiveModel { IsArchived = false })).StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var gameRepo = scope.ServiceProvider.GetRequiredService<IGameRepository>();
            var g = await gameRepo.GetGameById(game.Id);
            Assert.NotNull(g);
            var status = await gameRepo.DeleteGame(g!);
            Assert.Equal(GZCTF.Utils.TaskStatus.Success, status);
        }
    }

    [Fact]
    public async Task CustomFormula_DryRun_ZeroLeak_HiddenInternalComponent_RefGuards_Snapshot_Excel_AndOpenApi()
    {
        var adminPass = "Admin@Formula123";
        var admin = await TestDataSeeder.CreateUserAsync(factory.Services, TestDataSeeder.RandomName(), adminPass, role: Role.Admin);
        var monitorPass = "Monitor@Formula123";
        var monitor = await TestDataSeeder.CreateUserAsync(factory.Services, TestDataSeeder.RandomName(), monitorPass, role: Role.Monitor);
        var u1Pass = "TeamF1@Pass123";
        var u1 = await TestDataSeeder.CreateUserAsync(factory.Services, TestDataSeeder.RandomName(), u1Pass);
        var u2Pass = "TeamF2@Pass123";
        var u2 = await TestDataSeeder.CreateUserAsync(factory.Services, TestDataSeeder.RandomName(), u2Pass);

        var t1 = await TestDataSeeder.CreateTeamAsync(factory.Services, u1.Id, $"FormulaA_{Guid.NewGuid():N}"[..16]);
        var t2 = await TestDataSeeder.CreateTeamAsync(factory.Services, u2.Id, $"FormulaB_{Guid.NewGuid():N}"[..16]);
        var game = await TestDataSeeder.CreateGameAsync(factory.Services, "OpenHarmony Custom Formula Test");
        var challenge = await TestDataSeeder.CreateStaticChallengeAsync(factory.Services, game.Id, "OH-Track-1", "flag{oh_formula_1}", originalScore: 100);

        using var adminClient = factory.CreateClient();
        (await adminClient.PostAsJsonAsync("/api/Account/LogIn", new LoginModel { UserName = admin.UserName, Password = adminPass })).EnsureSuccessStatusCode();
        using var monitorClient = factory.CreateClient();
        (await monitorClient.PostAsJsonAsync("/api/Account/LogIn", new LoginModel { UserName = monitor.UserName, Password = monitorPass })).EnsureSuccessStatusCode();
        using var c1 = factory.CreateClient();
        (await c1.PostAsJsonAsync("/api/Account/LogIn", new LoginModel { UserName = u1.UserName, Password = u1Pass })).EnsureSuccessStatusCode();
        (await c1.PostAsJsonAsync($"/api/Game/{game.Id}", new GameJoinModel { TeamId = t1.Id, CommitmentAccepted = true })).EnsureSuccessStatusCode();
        using var c2 = factory.CreateClient();
        (await c2.PostAsJsonAsync("/api/Account/LogIn", new LoginModel { UserName = u2.UserName, Password = u2Pass })).EnsureSuccessStatusCode();
        (await c2.PostAsJsonAsync($"/api/Game/{game.Id}", new GameJoinModel { TeamId = t2.Id, CommitmentAccepted = true })).EnsureSuccessStatusCode();

        // Seed 1 solved Track/Level for Team 1 (100 pts) and 0 for Team 2
        using (var scope = factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var p1 = await ctx.Participations.SingleAsync(p => p.GameId == game.Id && p.TeamId == t1.Id);
            var flag = await ctx.ChallengeFlags.FirstAsync(f => f.ChallengeId == challenge.Id);
            var trackId = flag.TrackId;
            var sub1 = new Submission { Answer = "flag{oh_formula_1}", Status = AnswerResult.Accepted, UserId = u1.Id, TeamId = t1.Id, ParticipationId = p1.Id, GameId = game.Id, ChallengeId = challenge.Id, SubmitTimeUtc = DateTimeOffset.UtcNow };
            ctx.Submissions.Add(sub1);
            await ctx.SaveChangesAsync();
            ctx.SubmissionRecords.Add(new SubmissionRecord
            {
                SubmissionId = sub1.Id,
                ScoreChange = 100,
                GameId = game.Id,
                ChallengeId = challenge.Id,
                ParticipationId = p1.Id,
                MatchedFlagId = flag.Id,
                TrackId = trackId,
                Level = 1,
                SubmissionType = "Correct"
            });
            await ctx.SaveChangesAsync();
        }

        // 1. Key regex & reserved keyword rejection
        Assert.Equal(HttpStatusCode.BadRequest, (await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-config/components", new ScoreComponentUpsertModel { Key = "0day", Name = "BadKey1" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-config/components", new ScoreComponentUpsertModel { Key = "zero-day", Name = "BadKey2" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-config/components", new ScoreComponentUpsertModel { Key = "max", Name = "ReservedKey" })).StatusCode);

        // Create visible component (auto-key => item_1) and hidden internal component (key => secret_bonus)
        var roadResp = await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-config/components", new ScoreComponentUpsertModel
        {
            Name = "答辩路演",
            ShowOnScoreboard = true
        });
        Assert.Equal(HttpStatusCode.Created, roadResp.StatusCode);
        var roadComp = (await roadResp.Content.ReadFromJsonAsync<ScoreComponentDto>(JsonOpts))!;
        Assert.Equal("item_1", roadComp.Key);

        var secretResp = await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-config/components", new ScoreComponentUpsertModel
        {
            Key = "secret_bonus",
            Name = "内部评委加分",
            ShowOnScoreboard = false
        });
        Assert.Equal(HttpStatusCode.Created, secretResp.StatusCode);
        var secretComp = (await secretResp.Content.ReadFromJsonAsync<ScoreComponentDto>(JsonOpts))!;

        // Record decimal scores
        (await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-adjustments", new ScoreAdjustmentCreateModel { ComponentId = roadComp.Id, TeamId = t1.Id, Delta = 80m, Reason = "roadshow1" })).EnsureSuccessStatusCode();
        (await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-adjustments", new ScoreAdjustmentCreateModel { ComponentId = roadComp.Id, TeamId = t2.Id, Delta = 95m, Reason = "roadshow2" })).EnsureSuccessStatusCode();
        (await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-adjustments", new ScoreAdjustmentCreateModel { ComponentId = secretComp.Id, TeamId = t1.Id, Delta = 5.125m, Reason = "internal1" })).EnsureSuccessStatusCode();
        (await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-adjustments", new ScoreAdjustmentCreateModel { ComponentId = secretComp.Id, TeamId = t2.Id, Delta = 2.5m, Reason = "internal2" })).EnsureSuccessStatusCode();

        // 2. Dry-Run preview: invalid formula returns 200 with Valid=false
        var badPreviewResp = await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-config/formula/preview", new FormulaPreviewRequestModel
        {
            Formula = "ctf + unknown_col",
            RoundingDigits = 3
        });
        badPreviewResp.EnsureSuccessStatusCode();
        var badPreview = (await badPreviewResp.Content.ReadFromJsonAsync<FormulaPreviewResponseDto>(JsonOpts))!;
        Assert.False(badPreview.Valid);
        Assert.NotEmpty(badPreview.Errors);

        // 3. Dry-Run preview: valid Excel formula with SOLVED(), %, secret_bonus, 3 decimals
        const string formula = "IF(SOLVED() >= 1, ROUND(DIV(MAX(ctf, 0) * 20, MAX_RAW(ctf)), 2) + item_1 * 30% + secret_bonus, item_1 * 30% + secret_bonus)";
        var okPreviewResp = await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-config/formula/preview", new FormulaPreviewRequestModel
        {
            Formula = formula,
            RoundingDigits = 3
        });
        okPreviewResp.EnsureSuccessStatusCode();
        var okPreview = (await okPreviewResp.Content.ReadFromJsonAsync<FormulaPreviewResponseDto>(JsonOpts))!;
        Assert.True(okPreview.Valid);
        Assert.Contains("secret_bonus", okPreview.ReferencedKeys);
        var pRow1 = okPreview.Rows.Single(r => r.TeamId == t1.Id);
        var pRow2 = okPreview.Rows.Single(r => r.TeamId == t2.Id);
        // Team 1: 20 + 24 + 5.125 = 49.125; Team 2: 28.5 + 2.5 = 31.000
        Assert.Equal(49.125m, pRow1.PreviewTotal);
        Assert.Equal(31m, pRow2.PreviewTotal);

        // 4. Save CustomFormula mode (3 decimals)
        var saveResp = await adminClient.PutAsJsonAsync($"/api/admin/games/{game.Id}/score-config", new GameScoreConfigUpdateModel
        {
            TotalScoreMode = TotalScoreMode.CustomFormula,
            CustomTotalFormula = formula,
            CustomFormulaRoundingDigits = 3
        });
        saveResp.EnsureSuccessStatusCode();
        var savedCfg = (await saveResp.Content.ReadFromJsonAsync<GameScoreConfigDto>(JsonOpts))!;
        Assert.Equal(TotalScoreMode.CustomFormula, savedCfg.TotalScoreMode);
        Assert.Equal(3, savedCfg.CustomFormulaRoundingDigits);
        Assert.NotEmpty(savedCfg.BuiltinFormulaPresets);

        // 5. HARD ZERO-LEAK CHECK on public /api/game/{id}/scoreboard raw JSON!
        var sbRawResp = await c1.GetAsync($"/api/game/{game.Id}/scoreboard");
        sbRawResp.EnsureSuccessStatusCode();
        var sbRawText = await sbRawResp.Content.ReadAsStringAsync();
        Assert.DoesNotContain("SOLVED()", sbRawText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret_bonus", sbRawText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("内部评委加分", sbRawText);
        Assert.DoesNotContain("internalCustomFormula", sbRawText, StringComparison.OrdinalIgnoreCase);

        using (var sbDoc = JsonDocument.Parse(sbRawText))
        {
            var rootEl = sbDoc.RootElement;
            Assert.Equal("CustomFormula", rootEl.GetProperty("totalScoreMode").GetString());
            Assert.Equal(3, rootEl.GetProperty("totalScoreRoundingDigits").GetInt32());
            var sbItems = rootEl.GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(49.125m, sbItems.Single(i => i.GetProperty("id").GetInt32() == t1.Id).GetProperty("totalScore").GetDecimal());
            Assert.Equal(31m, sbItems.Single(i => i.GetProperty("id").GetInt32() == t2.Id).GetProperty("totalScore").GetDecimal());
        }

        // Contestant /details exposes non-sensitive TotalScoreRoundingDigits = 3
        var detResp = await c1.GetAsync($"/api/game/{game.Id}/details");
        detResp.EnsureSuccessStatusCode();
        var det = (await detResp.Content.ReadFromJsonAsync<GameDetailModel>(JsonOpts))!;
        Assert.Equal(TotalScoreMode.CustomFormula, det.TotalScoreMode);
        Assert.Equal(3, det.TotalScoreRoundingDigits);

        // 6. Delete / Archive guard while referenced by CustomTotalFormula
        Assert.Equal(HttpStatusCode.BadRequest, (await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-config/components/{secretComp.Id}/archive", new ScoreComponentArchiveModel { IsArchived = true })).StatusCode);

        // 7. Manual Snapshot + Monitor read-only verification (contains FormulaExpression AND hidden secret_bonus!)
        var snapCreate = await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-snapshots", new ScoreSnapshotCreateModel { Note = "公式验收快照" });
        Assert.Equal(HttpStatusCode.Created, snapCreate.StatusCode);
        var snapSummary = (await snapCreate.Content.ReadFromJsonAsync<ScoreSnapshotSummaryDto>(JsonOpts))!;
        Assert.Equal(formula, snapSummary.FormulaExpression);

        var snapDetResp = await monitorClient.GetAsync($"/api/admin/games/{game.Id}/score-snapshots/{snapSummary.Id}");
        snapDetResp.EnsureSuccessStatusCode();
        var snapDet = (await snapDetResp.Content.ReadFromJsonAsync<ScoreSnapshotDetailDto>(JsonOpts))!;
        Assert.Equal(formula, snapDet.FormulaExpression);
        Assert.Contains(snapDet.ComponentsMeta, c => c.Key == "secret_bonus" && c.ReferencedByFormula);
        Assert.Equal(5.125m, snapDet.TeamBreakdown.Single(r => r.TeamId == t1.Id).Components[secretComp.Id].RawScore);

        // 8. Monitor Excel export includes Sheet 2 with formula text (no leading '=') and secret_bonus row
        var xlsxResp = await monitorClient.GetAsync($"/api/game/{game.Id}/scoreboardsheet");
        xlsxResp.EnsureSuccessStatusCode();
        await using (var ms = new MemoryStream(await xlsxResp.Content.ReadAsByteArrayAsync()))
        using (var wb = new XSSFWorkbook(ms))
        {
            Assert.Equal(2, wb.NumberOfSheets);
            var metaSheet = wb.GetSheetAt(1);
            Assert.Equal("计分参数与归一化基准", metaSheet.SheetName);
            var formulaCell = metaSheet.GetRow(1).GetCell(1).StringCellValue;
            Assert.Equal(formula, formulaCell);
            Assert.False(formulaCell.StartsWith('='));
        }

        // 9. Switch CustomFormula -> Disabled -> Archive secret_bonus -> Re-entering CustomFormula MUST fail with 400!
        (await adminClient.PutAsJsonAsync($"/api/admin/games/{game.Id}/score-config", new GameScoreConfigUpdateModel { TotalScoreMode = TotalScoreMode.Disabled })).EnsureSuccessStatusCode();
        (await adminClient.PostAsJsonAsync($"/api/admin/games/{game.Id}/score-config/components/{secretComp.Id}/archive", new ScoreComponentArchiveModel { IsArchived = true })).EnsureSuccessStatusCode();
        var reenterResp = await adminClient.PutAsJsonAsync($"/api/admin/games/{game.Id}/score-config", new GameScoreConfigUpdateModel { TotalScoreMode = TotalScoreMode.CustomFormula });
        Assert.Equal(HttpStatusCode.BadRequest, reenterResp.StatusCode);

        // 10. OpenAPI schema check: ScoreboardModel has totalScoreRoundingDigits and ZERO internal* properties
        var openApiText = await adminClient.GetStringAsync("/openapi/v1.json");
        using var openApiDoc = JsonDocument.Parse(openApiText);
        var sbSchemaProps = openApiDoc.RootElement
            .GetProperty("components")
            .GetProperty("schemas")
            .GetProperty("ScoreboardModel")
            .GetProperty("properties");
        Assert.True(sbSchemaProps.TryGetProperty("totalScoreRoundingDigits", out _));
        foreach (var prop in sbSchemaProps.EnumerateObject())
            Assert.False(prop.Name.StartsWith("internal", StringComparison.OrdinalIgnoreCase), $"Leaked internal OpenAPI property: {prop.Name}");
    }
}
