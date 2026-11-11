using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Luma.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class EuropeBrazilFoodSources : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AlternateName",
                schema: "nutrition",
                table: "foods",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DatasetVersion",
                schema: "nutrition",
                table: "food_sources",
                type: "text",
                nullable: true);

            migrationBuilder.UpdateData(
                schema: "nutrition",
                table: "food_sources",
                keyColumn: "Id",
                keyValue: new Guid("0193a000-0000-7000-8000-000000000001"),
                column: "DatasetVersion",
                value: null);

            migrationBuilder.UpdateData(
                schema: "nutrition",
                table: "food_sources",
                keyColumn: "Id",
                keyValue: new Guid("0193a000-0000-7000-8000-000000000002"),
                column: "DatasetVersion",
                value: null);

            migrationBuilder.InsertData(
                schema: "nutrition",
                table: "food_sources",
                columns: new[] { "Id", "Attribution", "Code", "CreatedAt", "DatasetVersion", "IsVerified", "Name", "UpdatedAt", "Url" },
                values: new object[,]
                {
                    { new Guid("0193a000-0000-7000-8000-000000000003"), "Anses. Table de composition nutritionnelle des aliments Ciqual 2025. doi:10.57745/RDMHWY. Licence Ouverte / Etalab 2.0.", "ciqual", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, true, "Ciqual (ANSES, France)", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "https://ciqual.anses.fr/" },
                    { new Guid("0193a000-0000-7000-8000-000000000004"), "NEPA/UNICAMP. Tabela Brasileira de Composição de Alimentos (TACO), 4ª edição revisada e ampliada. Campinas, 2011.", "taco", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, true, "TACO (NEPA/UNICAMP, Brasil)", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "https://www.nepa.unicamp.br/taco/" },
                    { new Guid("0193a000-0000-7000-8000-000000000005"), "Open Food Facts contributors, Open Database License (ODbL). Community-entered label data, not verified.", "openfoodfacts", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, false, "Open Food Facts", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "https://world.openfoodfacts.org/" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_foods_AlternateName",
                schema: "nutrition",
                table: "foods",
                column: "AlternateName");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_foods_AlternateName",
                schema: "nutrition",
                table: "foods");

            migrationBuilder.DeleteData(
                schema: "nutrition",
                table: "food_sources",
                keyColumn: "Id",
                keyValue: new Guid("0193a000-0000-7000-8000-000000000003"));

            migrationBuilder.DeleteData(
                schema: "nutrition",
                table: "food_sources",
                keyColumn: "Id",
                keyValue: new Guid("0193a000-0000-7000-8000-000000000004"));

            migrationBuilder.DeleteData(
                schema: "nutrition",
                table: "food_sources",
                keyColumn: "Id",
                keyValue: new Guid("0193a000-0000-7000-8000-000000000005"));

            migrationBuilder.DropColumn(
                name: "AlternateName",
                schema: "nutrition",
                table: "foods");

            migrationBuilder.DropColumn(
                name: "DatasetVersion",
                schema: "nutrition",
                table: "food_sources");
        }
    }
}
