using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Luma.Infrastructure.Data.Migrations
{
    /// <summary>
    /// Accent-free, typo-tolerant food search: <c>nutrition.food_search_text</c> folds name, alternate name and
    /// brand to lower case without accents, with a trigram index for LIKE and similarity queries.
    /// Both extensions are "trusted", so the database owner can create them (also on Neon).
    /// </summary>
    [DbContext(typeof(LumaDbContext))]
    [Migration("20261201120000_AccentFreeFoodSearch")]
    public partial class AccentFreeFoodSearch : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS unaccent WITH SCHEMA public;");
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS pg_trgm WITH SCHEMA public;");
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION nutrition.food_search_text(name text, alternate_name text, brand text)
                RETURNS text LANGUAGE sql IMMUTABLE PARALLEL SAFE AS
                $$ SELECT lower(public.unaccent('public.unaccent'::regdictionary,
                       coalesce(name, '') || ' ' || coalesce(alternate_name, '') || ' ' || coalesce(brand, ''))) $$;
                """);
            migrationBuilder.Sql("""
                CREATE INDEX IF NOT EXISTS ix_foods_search_text_trgm ON nutrition.foods
                USING gin (nutrition.food_search_text("Name", "AlternateName", "Brand") public.gin_trgm_ops);
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS nutrition.ix_foods_search_text_trgm;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS nutrition.food_search_text(text, text, text);");
        }
    }
}
