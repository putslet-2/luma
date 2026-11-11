using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Luma.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class QuickLogging : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "favourite_meals",
                schema: "health",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_favourite_meals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_favourite_meals_accounts_UserId",
                        column: x => x.UserId,
                        principalSchema: "account",
                        principalTable: "accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "favourite_meal_items",
                schema: "health",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FavouriteMealId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    FoodId = table.Column<Guid>(type: "uuid", nullable: true),
                    FoodName = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    Source = table.Column<string>(type: "text", nullable: false),
                    IsVerifiedSource = table.Column<bool>(type: "boolean", nullable: false),
                    Quantity = table.Column<double>(type: "double precision", nullable: false),
                    QuantityUnit = table.Column<string>(type: "text", nullable: false),
                    PortionDescription = table.Column<string>(type: "text", nullable: true),
                    Grams = table.Column<double>(type: "double precision", nullable: false),
                    BaseUnit = table.Column<string>(type: "text", nullable: false),
                    CookingMethod = table.Column<string>(type: "text", nullable: false),
                    PortionIsEstimate = table.Column<bool>(type: "boolean", nullable: false),
                    Calories = table.Column<double>(type: "double precision", nullable: false),
                    ProteinGrams = table.Column<double>(type: "double precision", nullable: false),
                    CarbohydrateGrams = table.Column<double>(type: "double precision", nullable: false),
                    FatGrams = table.Column<double>(type: "double precision", nullable: false),
                    FibreGrams = table.Column<double>(type: "double precision", nullable: false),
                    IsUserCorrected = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_favourite_meal_items", x => x.Id);
                    table.ForeignKey(
                        name: "FK_favourite_meal_items_favourite_meals_FavouriteMealId",
                        column: x => x.FavouriteMealId,
                        principalSchema: "health",
                        principalTable: "favourite_meals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_favourite_meal_items_foods_FoodId",
                        column: x => x.FoodId,
                        principalSchema: "nutrition",
                        principalTable: "foods",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_favourite_meal_items_FavouriteMealId",
                schema: "health",
                table: "favourite_meal_items",
                column: "FavouriteMealId");

            migrationBuilder.CreateIndex(
                name: "IX_favourite_meal_items_FoodId",
                schema: "health",
                table: "favourite_meal_items",
                column: "FoodId");

            migrationBuilder.CreateIndex(
                name: "IX_favourite_meals_UserId",
                schema: "health",
                table: "favourite_meals",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "favourite_meal_items",
                schema: "health");

            migrationBuilder.DropTable(
                name: "favourite_meals",
                schema: "health");
        }
    }
}
