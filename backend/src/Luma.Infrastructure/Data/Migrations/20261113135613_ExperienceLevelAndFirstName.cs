using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Luma.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class ExperienceLevelAndFirstName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ExperienceLevel",
                schema: "health",
                table: "profiles",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Intermediate"); // existing users keep today's level of detail

            migrationBuilder.AddColumn<string>(
                name: "FirstName",
                schema: "health",
                table: "profiles",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ExperienceLevel",
                schema: "health",
                table: "profiles");

            migrationBuilder.DropColumn(
                name: "FirstName",
                schema: "health",
                table: "profiles");
        }
    }
}
