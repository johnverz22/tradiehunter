using FixoApi.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FixoApi.Migrations
{
    /// <summary>
    /// Flattens the service catalogue to two levels (category, then service). Services filed under a
    /// sub-category move to that sub-category's top-level category, then every non-root category is
    /// removed. <c>ParentId</c> stays on the table for compatibility but is constrained to null.
    /// </summary>
    [DbContext(typeof(FixoDbContext))]
    [Migration("20261209000000_FlatServiceCategories")]
    public partial class FlatServiceCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                WITH RECURSIVE roots AS (
                    SELECT "Id" AS "RootId", "Id" FROM "ServiceCategories" WHERE "ParentId" IS NULL
                    UNION ALL
                    SELECT r."RootId", c."Id"
                    FROM "ServiceCategories" c
                    JOIN roots r ON c."ParentId" = r."Id"
                )
                UPDATE "Services" s
                SET "CategoryId" = r."RootId"
                FROM roots r
                WHERE r."Id" = s."CategoryId";
                """);

            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    LOOP
                        DELETE FROM "ServiceCategories" c
                        WHERE c."ParentId" IS NOT NULL
                          AND NOT EXISTS (
                              SELECT 1 FROM "ServiceCategories" child WHERE child."ParentId" = c."Id"
                          );
                        EXIT WHEN NOT FOUND;
                    END LOOP;
                END $$;
                """);

            migrationBuilder.AddCheckConstraint(
                name: "CK_ServiceCategories_TopLevelOnly",
                table: "ServiceCategories",
                sql: "\"ParentId\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ServiceCategories_TopLevelOnly",
                table: "ServiceCategories");
            // The flattened categories and their ids cannot be restored.
        }
    }
}
