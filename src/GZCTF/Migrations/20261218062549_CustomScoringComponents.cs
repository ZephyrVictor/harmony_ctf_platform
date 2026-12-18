using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GZCTF.Migrations
{
    /// <inheritdoc />
    public partial class CustomScoringComponents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<decimal>(
                name: "Delta",
                table: "ScoreAdjustments",
                type: "numeric(18,4)",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<Guid>(
                name: "ComponentId",
                table: "ScoreAdjustments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsVoided",
                table: "ScoreAdjustments",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "Revision",
                table: "ScoreAdjustments",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "UpdatedAt",
                table: "ScoreAdjustments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UpdatedById",
                table: "ScoreAdjustments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DefaultTimelineComponentId",
                table: "Games",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PrimarySortComponentId",
                table: "Games",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TotalScoreMode",
                table: "Games",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Disabled");

            migrationBuilder.CreateTable(
                name: "GameScoreCalculationSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    GameId = table.Column<int>(type: "integer", nullable: false),
                    TriggerType = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    IsArchive = table.Column<bool>(type: "boolean", nullable: false),
                    TotalScoreMode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Note = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    OperatorId = table.Column<Guid>(type: "uuid", nullable: true),
                    OperatorName = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ComponentsMetaJson = table.Column<string>(type: "jsonb", nullable: false),
                    TeamBreakdownJson = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GameScoreCalculationSnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GameScoreCalculationSnapshots_AspNetUsers_OperatorId",
                        column: x => x.OperatorId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_GameScoreCalculationSnapshots_Games_GameId",
                        column: x => x.GameId,
                        principalTable: "Games",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "GameScoreComponents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    GameId = table.Column<int>(type: "integer", nullable: false),
                    Key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    FormulaMode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Weight = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MaxScore = table.Column<decimal>(type: "numeric(18,4)", nullable: true),
                    RoundingDigits = table.Column<int>(type: "integer", nullable: false),
                    ClampNegativeToZero = table.Column<bool>(type: "boolean", nullable: false),
                    EnableZeroDayPreset = table.Column<bool>(type: "boolean", nullable: false),
                    ShowOnScoreboard = table.Column<bool>(type: "boolean", nullable: false),
                    PublishNotice = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    TieBreakOrder = table.Column<int>(type: "integer", nullable: true),
                    TieBreakMetric = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    IsArchived = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GameScoreComponents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GameScoreComponents_Games_GameId",
                        column: x => x.GameId,
                        principalTable: "Games",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ScoreAdjustmentAuditLogs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AdjustmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    GameId = table.Column<int>(type: "integer", nullable: false),
                    TeamId = table.Column<int>(type: "integer", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false),
                    Action = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    OldComponentId = table.Column<Guid>(type: "uuid", nullable: true),
                    NewComponentId = table.Column<Guid>(type: "uuid", nullable: true),
                    OldDelta = table.Column<decimal>(type: "numeric(18,4)", nullable: true),
                    NewDelta = table.Column<decimal>(type: "numeric(18,4)", nullable: true),
                    OldReason = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    NewReason = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    OldZeroDaySeverity = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    NewZeroDaySeverity = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    OldRelatedInfo = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    NewRelatedInfo = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    OldIsVoided = table.Column<bool>(type: "boolean", nullable: false),
                    NewIsVoided = table.Column<bool>(type: "boolean", nullable: false),
                    EditComment = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    OperatorId = table.Column<Guid>(type: "uuid", nullable: false),
                    OperatorName = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScoreAdjustmentAuditLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ScoreAdjustmentAuditLogs_AspNetUsers_OperatorId",
                        column: x => x.OperatorId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ScoreAdjustmentAuditLogs_ScoreAdjustments_AdjustmentId",
                        column: x => x.AdjustmentId,
                        principalTable: "ScoreAdjustments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ScoreAdjustments_ComponentId",
                table: "ScoreAdjustments",
                column: "ComponentId");

            migrationBuilder.CreateIndex(
                name: "IX_ScoreAdjustments_GameId_ComponentId_IsVoided",
                table: "ScoreAdjustments",
                columns: new[] { "GameId", "ComponentId", "IsVoided" });

            migrationBuilder.CreateIndex(
                name: "IX_ScoreAdjustments_UpdatedById",
                table: "ScoreAdjustments",
                column: "UpdatedById");

            migrationBuilder.CreateIndex(
                name: "IX_GameScoreCalculationSnapshots_GameId_IsArchive_CreatedAt",
                table: "GameScoreCalculationSnapshots",
                columns: new[] { "GameId", "IsArchive", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_GameScoreCalculationSnapshots_GameId_LiveLatest",
                table: "GameScoreCalculationSnapshots",
                column: "GameId",
                unique: true,
                filter: "\"IsArchive\" = false");

            migrationBuilder.CreateIndex(
                name: "IX_GameScoreCalculationSnapshots_OperatorId",
                table: "GameScoreCalculationSnapshots",
                column: "OperatorId");

            migrationBuilder.CreateIndex(
                name: "IX_GameScoreComponents_GameId_CtfUnique",
                table: "GameScoreComponents",
                column: "GameId",
                unique: true,
                filter: "\"Kind\" = 'CtfChallenges'");

            migrationBuilder.CreateIndex(
                name: "IX_GameScoreComponents_GameId_Key",
                table: "GameScoreComponents",
                columns: new[] { "GameId", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GameScoreComponents_GameId_SortOrder",
                table: "GameScoreComponents",
                columns: new[] { "GameId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_ScoreAdjustmentAuditLogs_AdjustmentId_Revision",
                table: "ScoreAdjustmentAuditLogs",
                columns: new[] { "AdjustmentId", "Revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ScoreAdjustmentAuditLogs_GameId_CreatedAt",
                table: "ScoreAdjustmentAuditLogs",
                columns: new[] { "GameId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ScoreAdjustmentAuditLogs_OperatorId",
                table: "ScoreAdjustmentAuditLogs",
                column: "OperatorId");

            // Backfill legacy games and existing ScoreAdjustments seamlessly before enforcing NOT NULL & FK
            migrationBuilder.Sql("""
                -- 1. Mark existing games that already have ScoreAdjustments as LegacySum
                UPDATE "Games"
                SET "TotalScoreMode" = 'LegacySum'
                WHERE EXISTS (
                    SELECT 1 FROM "ScoreAdjustments" a WHERE a."GameId" = "Games"."Id"
                );

                -- 2. Seed built-in CtfChallenges component for LegacySum games (hidden column to preserve exact 6-col layout)
                INSERT INTO "GameScoreComponents"
                    ("Id", "GameId", "Key", "Name", "Kind", "FormulaMode", "Weight", "MaxScore", "RoundingDigits",
                     "ClampNegativeToZero", "EnableZeroDayPreset", "ShowOnScoreboard", "PublishNotice", "SortOrder",
                     "TieBreakOrder", "TieBreakMetric", "IsArchived", "CreatedAt", "UpdatedAt")
                SELECT
                    gen_random_uuid(), g."Id", 'ctf', 'CTF得分', 'CtfChallenges', 'LinearWeight', 1.0000, NULL, 2,
                    true, false, false, false, 0,
                    NULL, 'Raw', false, NOW(), NOW()
                FROM "Games" g
                WHERE g."TotalScoreMode" = 'LegacySum'
                  AND NOT EXISTS (
                      SELECT 1 FROM "GameScoreComponents" c
                      WHERE c."GameId" = g."Id" AND c."Kind" = 'CtfChallenges'
                  );

                -- 3. Seed compatible ZeroDay component for LegacySum games (covers all historical adjustments including Manual)
                INSERT INTO "GameScoreComponents"
                    ("Id", "GameId", "Key", "Name", "Kind", "FormulaMode", "Weight", "MaxScore", "RoundingDigits",
                     "ClampNegativeToZero", "EnableZeroDayPreset", "ShowOnScoreboard", "PublishNotice", "SortOrder",
                     "TieBreakOrder", "TieBreakMetric", "IsArchived", "CreatedAt", "UpdatedAt")
                SELECT
                    gen_random_uuid(), g."Id", 'zeroday', '0day得分', 'ManualAdjustment', 'LinearWeight', 1.0000, NULL, 2,
                    true, true, true, true, 1,
                    NULL, 'Weighted', false, NOW(), NOW()
                FROM "Games" g
                WHERE g."TotalScoreMode" = 'LegacySum'
                  AND NOT EXISTS (
                      SELECT 1 FROM "GameScoreComponents" c
                      WHERE c."GameId" = g."Id" AND c."Key" = 'zeroday'
                  );

                -- 4. Seed built-in CtfChallenges component for all remaining games (TotalScoreMode = Disabled)
                INSERT INTO "GameScoreComponents"
                    ("Id", "GameId", "Key", "Name", "Kind", "FormulaMode", "Weight", "MaxScore", "RoundingDigits",
                     "ClampNegativeToZero", "EnableZeroDayPreset", "ShowOnScoreboard", "PublishNotice", "SortOrder",
                     "TieBreakOrder", "TieBreakMetric", "IsArchived", "CreatedAt", "UpdatedAt")
                SELECT
                    gen_random_uuid(), g."Id", 'ctf', '现场测评', 'CtfChallenges', 'Excluded', 0.0000, NULL, 2,
                    true, false, true, false, 0,
                    NULL, 'Raw', false, NOW(), NOW()
                FROM "Games" g
                WHERE NOT EXISTS (
                    SELECT 1 FROM "GameScoreComponents" c
                    WHERE c."GameId" = g."Id" AND c."Kind" = 'CtfChallenges'
                );

                -- 5. Backfill ComponentId & Revision = 1 on all existing ScoreAdjustments
                UPDATE "ScoreAdjustments" a
                SET "ComponentId" = c."Id",
                    "Revision" = 1
                FROM "GameScoreComponents" c
                WHERE c."GameId" = a."GameId"
                  AND c."Key" = 'zeroday'
                  AND a."ComponentId" IS NULL;

                -- 6. Backfill initial Created audit log (Revision = 1) for all existing ScoreAdjustments
                INSERT INTO "ScoreAdjustmentAuditLogs"
                    ("Id", "AdjustmentId", "GameId", "TeamId", "Revision", "Action",
                     "OldComponentId", "NewComponentId", "OldDelta", "NewDelta",
                     "OldReason", "NewReason", "OldZeroDaySeverity", "NewZeroDaySeverity",
                     "OldRelatedInfo", "NewRelatedInfo", "OldIsVoided", "NewIsVoided",
                     "EditComment", "OperatorId", "OperatorName", "CreatedAt")
                SELECT
                    gen_random_uuid(), a."Id", a."GameId", a."TeamId", 1, 'Created',
                    NULL, a."ComponentId", NULL, a."Delta",
                    NULL, a."Reason", NULL, a."ZeroDaySeverity",
                    NULL, a."RelatedInfo", false, false,
                    '历史调分记录迁移初始化', a."OperatorId", COALESCE(u."UserName", 'unknown'), a."CreatedAt"
                FROM "ScoreAdjustments" a
                LEFT JOIN "AspNetUsers" u ON u."Id" = a."OperatorId"
                WHERE NOT EXISTS (
                    SELECT 1 FROM "ScoreAdjustmentAuditLogs" l
                    WHERE l."AdjustmentId" = a."Id" AND l."Revision" = 1
                );
                """);

            migrationBuilder.AlterColumn<Guid>(
                name: "ComponentId",
                table: "ScoreAdjustments",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_ScoreAdjustments_AspNetUsers_UpdatedById",
                table: "ScoreAdjustments",
                column: "UpdatedById",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_ScoreAdjustments_GameScoreComponents_ComponentId",
                table: "ScoreAdjustments",
                column: "ComponentId",
                principalTable: "GameScoreComponents",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ScoreAdjustments_AspNetUsers_UpdatedById",
                table: "ScoreAdjustments");

            migrationBuilder.DropForeignKey(
                name: "FK_ScoreAdjustments_GameScoreComponents_ComponentId",
                table: "ScoreAdjustments");

            migrationBuilder.DropTable(
                name: "GameScoreCalculationSnapshots");

            migrationBuilder.DropTable(
                name: "GameScoreComponents");

            migrationBuilder.DropTable(
                name: "ScoreAdjustmentAuditLogs");

            migrationBuilder.DropIndex(
                name: "IX_ScoreAdjustments_ComponentId",
                table: "ScoreAdjustments");

            migrationBuilder.DropIndex(
                name: "IX_ScoreAdjustments_GameId_ComponentId_IsVoided",
                table: "ScoreAdjustments");

            migrationBuilder.DropIndex(
                name: "IX_ScoreAdjustments_UpdatedById",
                table: "ScoreAdjustments");

            migrationBuilder.DropColumn(
                name: "ComponentId",
                table: "ScoreAdjustments");

            migrationBuilder.DropColumn(
                name: "IsVoided",
                table: "ScoreAdjustments");

            migrationBuilder.DropColumn(
                name: "Revision",
                table: "ScoreAdjustments");

            migrationBuilder.DropColumn(
                name: "UpdatedAt",
                table: "ScoreAdjustments");

            migrationBuilder.DropColumn(
                name: "UpdatedById",
                table: "ScoreAdjustments");

            migrationBuilder.DropColumn(
                name: "DefaultTimelineComponentId",
                table: "Games");

            migrationBuilder.DropColumn(
                name: "PrimarySortComponentId",
                table: "Games");

            migrationBuilder.DropColumn(
                name: "TotalScoreMode",
                table: "Games");

            migrationBuilder.AlterColumn<int>(
                name: "Delta",
                table: "ScoreAdjustments",
                type: "integer",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,4)");

        }
    }
}
