using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Luma.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AiUsageLedger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ai_interactions",
                schema: "account",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Feature = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    RequestId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Plan = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    NetworkHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    FailureCode = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    ResponseJson = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ReservedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ai_interactions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ai_interactions_accounts_UserId",
                        column: x => x.UserId,
                        principalSchema: "account",
                        principalTable: "accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ai_interactions_NetworkHash_CreatedAt",
                schema: "account",
                table: "ai_interactions",
                columns: new[] { "NetworkHash", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ai_interactions_UserId_RequestId",
                schema: "account",
                table: "ai_interactions",
                columns: new[] { "UserId", "RequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ai_interactions_UserId_Status_Plan",
                schema: "account",
                table: "ai_interactions",
                columns: new[] { "UserId", "Status", "Plan" });

            // Keep past usage: every weekly counter becomes that many completed legacy interactions. Accounts that never had
            // Premium are charged to Free (their lifetime pool); accounts that ever had Premium are not, since the old
            // counters don't say which plan each use happened on.
            migrationBuilder.Sql("""
                INSERT INTO account.ai_interactions
                    ("Id", "UserId", "Feature", "RequestId", "Fingerprint", "Status", "Plan", "Attempts", "CreatedAt", "ReservedAt", "CompletedAt")
                SELECT gen_random_uuid(), u."UserId",
                       CASE u."Feature" WHEN 'PhotoAnalysis' THEN 'MealPhotoRecognition' ELSE 'CoachMessage' END,
                       'legacy-' || substr(md5(u."UserId"::text || u."Feature" || u."WeekStart"::text || n::text), 1, 40),
                       'legacy', 'Completed',
                       CASE WHEN EXISTS (SELECT 1 FROM account.memberships m WHERE m."UserId" = u."UserId") THEN 'Premium' ELSE 'Free' END,
                       1, u."WeekStart"::timestamptz, u."WeekStart"::timestamptz, u."WeekStart"::timestamptz
                FROM account.ai_usage u
                CROSS JOIN LATERAL generate_series(1, u."Count") AS n;
                """);

            migrationBuilder.DropTable(
                name: "ai_usage",
                schema: "account");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ai_usage",
                schema: "account",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Feature = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    WeekStart = table.Column<DateOnly>(type: "date", nullable: false),
                    Count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ai_usage", x => new { x.UserId, x.Feature, x.WeekStart });
                    table.ForeignKey(
                        name: "FK_ai_usage_accounts_UserId",
                        column: x => x.UserId,
                        principalSchema: "account",
                        principalTable: "accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Weekly counters from completed coach and photo interactions (text parsing was not metered before).
            migrationBuilder.Sql("""
                INSERT INTO account.ai_usage ("UserId", "Feature", "WeekStart", "Count")
                SELECT "UserId", CASE "Feature" WHEN 'MealPhotoRecognition' THEN 'PhotoAnalysis' ELSE 'CoachMessage' END,
                       date_trunc('week', "CreatedAt" AT TIME ZONE 'UTC')::date, count(*)
                FROM account.ai_interactions
                WHERE "Status" = 'Completed' AND "Feature" IN ('MealPhotoRecognition', 'CoachMessage')
                GROUP BY 1, 2, 3;
                """);

            migrationBuilder.DropTable(
                name: "ai_interactions",
                schema: "account");
        }
    }
}
