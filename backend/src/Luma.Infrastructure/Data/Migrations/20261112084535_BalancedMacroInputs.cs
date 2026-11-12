using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Luma.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class BalancedMacroInputs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ExerciseSessionsPerWeek",
                schema: "health",
                table: "profiles",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExerciseType",
                schema: "health",
                table: "profiles",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "ReferenceWeightKg",
                schema: "health",
                table: "profiles",
                type: "double precision",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ExerciseSessionsPerWeek",
                schema: "health",
                table: "profiles");

            migrationBuilder.DropColumn(
                name: "ExerciseType",
                schema: "health",
                table: "profiles");

            migrationBuilder.DropColumn(
                name: "ReferenceWeightKg",
                schema: "health",
                table: "profiles");
        }
    }
}
