using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Luma.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class SmartFoodLogging : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_foods_Source_SourceFoodId",
                schema: "nutrition",
                table: "foods");

            migrationBuilder.AddColumn<string>(
                name: "BaseUnit",
                schema: "nutrition",
                table: "foods",
                type: "text",
                nullable: false,
                defaultValue: "Gram");

            migrationBuilder.AddColumn<string>(
                name: "BaseUnit",
                schema: "health",
                table: "meal_items",
                type: "text",
                nullable: false,
                defaultValue: "Gram");

            migrationBuilder.AddColumn<string>(
                name: "CookingMethod",
                schema: "health",
                table: "meal_items",
                type: "text",
                nullable: false,
                defaultValue: "Unknown");

            migrationBuilder.AddColumn<string>(
                name: "EntryMethod",
                schema: "health",
                table: "meal_items",
                type: "text",
                nullable: false,
                defaultValue: "Search");

            migrationBuilder.AddColumn<bool>(
                name: "IsVerifiedSource",
                schema: "health",
                table: "meal_items",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "PortionDescription",
                schema: "health",
                table: "meal_items",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "PortionIsEstimate",
                schema: "health",
                table: "meal_items",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<double>(
                name: "Quantity",
                schema: "health",
                table: "meal_items",
                type: "double precision",
                nullable: false,
                defaultValue: 0.0);

            migrationBuilder.AddColumn<string>(
                name: "QuantityUnit",
                schema: "health",
                table: "meal_items",
                type: "text",
                nullable: false,
                defaultValue: "Gram");

            migrationBuilder.AlterColumn<string>(
                name: "Brand",
                schema: "nutrition",
                table: "foods",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Barcode",
                schema: "nutrition",
                table: "foods",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FoodSourceId",
                schema: "nutrition",
                table: "foods",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PortionsRetrievedAt",
                schema: "nutrition",
                table: "foods",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "food_portions",
                schema: "nutrition",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FoodId = table.Column<Guid>(type: "uuid", nullable: false),
                    Description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    AmountInBaseUnit = table.Column<double>(type: "double precision", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_food_portions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_food_portions_foods_FoodId",
                        column: x => x.FoodId,
                        principalSchema: "nutrition",
                        principalTable: "foods",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "food_sources",
                schema: "nutrition",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Url = table.Column<string>(type: "text", nullable: true),
                    IsVerified = table.Column<bool>(type: "boolean", nullable: false),
                    Attribution = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_food_sources", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "meal_photos",
                schema: "health",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    MealId = table.Column<Guid>(type: "uuid", nullable: true),
                    ContentType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    StorageKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ImageDeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AnalysisJson = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_meal_photos", x => x.Id);
                    table.ForeignKey(
                        name: "FK_meal_photos_accounts_UserId",
                        column: x => x.UserId,
                        principalSchema: "account",
                        principalTable: "accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_meal_photos_meals_MealId",
                        column: x => x.MealId,
                        principalSchema: "health",
                        principalTable: "meals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "meal_submissions",
                schema: "health",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    IdempotencyKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    MealId = table.Column<Guid>(type: "uuid", nullable: false),
                    ResponseJson = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_meal_submissions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_meal_submissions_accounts_UserId",
                        column: x => x.UserId,
                        principalSchema: "account",
                        principalTable: "accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_meal_submissions_meals_MealId",
                        column: x => x.MealId,
                        principalSchema: "health",
                        principalTable: "meals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                schema: "nutrition",
                table: "food_sources",
                columns: new[] { "Id", "Attribution", "Code", "CreatedAt", "IsVerified", "Name", "UpdatedAt", "Url" },
                values: new object[,]
                {
                    { new Guid("0193a000-0000-7000-8000-000000000001"), "U.S. Department of Agriculture, Agricultural Research Service. FoodData Central.", "usda-fdc", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "USDA FoodData Central", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "https://fdc.nal.usda.gov/" },
                    { new Guid("0193a000-0000-7000-8000-000000000002"), null, "user", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "User-entered", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null }
                });

            migrationBuilder.CreateIndex(
                name: "IX_foods_Barcode",
                schema: "nutrition",
                table: "foods",
                column: "Barcode");

            migrationBuilder.CreateIndex(
                name: "IX_foods_Brand",
                schema: "nutrition",
                table: "foods",
                column: "Brand");

            migrationBuilder.CreateIndex(
                name: "IX_foods_FoodSourceId_SourceFoodId",
                schema: "nutrition",
                table: "foods",
                columns: new[] { "FoodSourceId", "SourceFoodId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_food_portions_FoodId",
                schema: "nutrition",
                table: "food_portions",
                column: "FoodId");

            migrationBuilder.CreateIndex(
                name: "IX_food_sources_Code",
                schema: "nutrition",
                table: "food_sources",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_meal_photos_ExpiresAt",
                schema: "health",
                table: "meal_photos",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_meal_photos_MealId",
                schema: "health",
                table: "meal_photos",
                column: "MealId");

            migrationBuilder.CreateIndex(
                name: "IX_meal_photos_UserId",
                schema: "health",
                table: "meal_photos",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_meal_submissions_MealId",
                schema: "health",
                table: "meal_submissions",
                column: "MealId");

            migrationBuilder.CreateIndex(
                name: "IX_meal_submissions_UserId_IdempotencyKey",
                schema: "health",
                table: "meal_submissions",
                columns: new[] { "UserId", "IdempotencyKey" },
                unique: true);

            // Data: carry existing foods' source text over to the new FoodSource rows, then drop the text column.
            migrationBuilder.Sql("""
                UPDATE nutrition.foods SET "FoodSourceId" = CASE WHEN "Source" = 'User-entered'
                    THEN '0193a000-0000-7000-8000-000000000002'::uuid ELSE '0193a000-0000-7000-8000-000000000001'::uuid END;
                UPDATE health.meal_items SET "Quantity" = "Grams",
                    "IsVerifiedSource" = ("Source" = 'USDA FoodData Central');
                """);
            migrationBuilder.DropColumn(name: "Source", schema: "nutrition", table: "foods");

            migrationBuilder.AddForeignKey(
                name: "FK_foods_food_sources_FoodSourceId",
                schema: "nutrition",
                table: "foods",
                column: "FoodSourceId",
                principalSchema: "nutrition",
                principalTable: "food_sources",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_foods_food_sources_FoodSourceId",
                schema: "nutrition",
                table: "foods");

            migrationBuilder.DropTable(
                name: "food_portions",
                schema: "nutrition");

            migrationBuilder.DropTable(
                name: "food_sources",
                schema: "nutrition");

            migrationBuilder.DropTable(
                name: "meal_photos",
                schema: "health");

            migrationBuilder.DropTable(
                name: "meal_submissions",
                schema: "health");

            migrationBuilder.DropIndex(
                name: "IX_foods_Barcode",
                schema: "nutrition",
                table: "foods");

            migrationBuilder.DropIndex(
                name: "IX_foods_Brand",
                schema: "nutrition",
                table: "foods");

            migrationBuilder.DropIndex(
                name: "IX_foods_FoodSourceId_SourceFoodId",
                schema: "nutrition",
                table: "foods");

            migrationBuilder.DropColumn(
                name: "BaseUnit",
                schema: "health",
                table: "meal_items");

            migrationBuilder.DropColumn(
                name: "CookingMethod",
                schema: "health",
                table: "meal_items");

            migrationBuilder.DropColumn(
                name: "EntryMethod",
                schema: "health",
                table: "meal_items");

            migrationBuilder.DropColumn(
                name: "IsVerifiedSource",
                schema: "health",
                table: "meal_items");

            migrationBuilder.DropColumn(
                name: "PortionDescription",
                schema: "health",
                table: "meal_items");

            migrationBuilder.DropColumn(
                name: "PortionIsEstimate",
                schema: "health",
                table: "meal_items");

            migrationBuilder.DropColumn(
                name: "Quantity",
                schema: "health",
                table: "meal_items");

            migrationBuilder.DropColumn(
                name: "QuantityUnit",
                schema: "health",
                table: "meal_items");

            migrationBuilder.DropColumn(
                name: "Barcode",
                schema: "nutrition",
                table: "foods");

            migrationBuilder.DropColumn(
                name: "FoodSourceId",
                schema: "nutrition",
                table: "foods");

            migrationBuilder.DropColumn(
                name: "PortionsRetrievedAt",
                schema: "nutrition",
                table: "foods");

            migrationBuilder.RenameColumn(
                name: "BaseUnit",
                schema: "nutrition",
                table: "foods",
                newName: "Source");

            migrationBuilder.AlterColumn<string>(
                name: "Brand",
                schema: "nutrition",
                table: "foods",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_foods_Source_SourceFoodId",
                schema: "nutrition",
                table: "foods",
                columns: new[] { "Source", "SourceFoodId" },
                unique: true);
        }
    }
}
