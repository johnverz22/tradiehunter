using FixoApi.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FixoApi.Migrations
{
    /// <summary>
    /// Replaces the fixed trade enum with a category tree. Services move to <c>CategoryId</c>.
    /// <c>Jobs.Category</c> already holds the trade name as text, which is now the top-level
    /// category code, so job rows are left alone. Legacy labels in tradie profiles are normalised.
    /// </summary>
    [DbContext(typeof(FixoDbContext))]
    [Migration("20261208000000_ServiceCategoryTree")]
    public partial class ServiceCategoryTree : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ServiceCategories",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ParentId = table.Column<int>(type: "integer", nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ServiceCategories", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ServiceCategories_ServiceCategories_ParentId",
                        column: x => x.ParentId,
                        principalTable: "ServiceCategories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "ServiceCategories",
                columns: new[] { "Id", "Name", "Description", "Code", "ParentId", "SortOrder", "IsActive" },
                columnTypes: new[] { "integer", "character varying(100)", "character varying(500)", "character varying(100)", "integer", "integer", "boolean" },
                values: new object[,]
                {
                    { 1, "Plumber", null, "Plumber", null, 0, true },
                    { 2, "Electrician", null, "Electrician", null, 1, true },
                    { 3, "Builder", null, "Builder", null, 2, true },
                    { 4, "Painter", null, "Painter", null, 3, true },
                    { 5, "Landscaper", null, "Landscaper", null, 4, true },
                    { 6, "General", null, "General", null, 5, true },
                    { 7, "Plumbing", null, null, 1, 0, true },
                    { 8, "Gas", null, null, 1, 1, true },
                    { 9, "Wiring", null, null, 2, 0, true },
                    { 10, "Appliances", null, null, 2, 1, true },
                    { 11, "Carpentry & decks", null, null, 3, 0, true },
                    { 12, "Roofing", null, null, 3, 1, true }
                });

            migrationBuilder.AddColumn<int>(
                name: "CategoryId", table: "Services", type: "integer", nullable: true);

            // Every service goes to its trade's top-level category (unknown values to General),
            // then the seeded ones move down to their sub-category.
            migrationBuilder.Sql("""
                UPDATE "Services" SET "CategoryId" = COALESCE(
                    (SELECT c."Id" FROM "ServiceCategories" c WHERE c."Code" = "Services"."Category"), 6);
                UPDATE "Services" SET "CategoryId" = 7 WHERE "Id" = 1 AND "Category" = 'Plumber';
                UPDATE "Services" SET "CategoryId" = 8 WHERE "Id" = 2 AND "Category" = 'Plumber';
                UPDATE "Services" SET "CategoryId" = 9 WHERE "Id" = 3 AND "Category" = 'Electrician';
                UPDATE "Services" SET "CategoryId" = 10 WHERE "Id" = 4 AND "Category" = 'Electrician';
                UPDATE "Services" SET "CategoryId" = 11 WHERE "Id" = 5 AND "Category" = 'Builder';
                UPDATE "Services" SET "CategoryId" = 11 WHERE "Id" = 6 AND "Category" = 'Builder';
                UPDATE "Services" SET "CategoryId" = 12 WHERE "Id" = 7 AND "Category" = 'Builder';
                """);

            migrationBuilder.Sql("""
                UPDATE "TradieProfiles"
                SET "TradeType" = CASE LOWER(TRIM("TradeType")) WHEN 'plumbing' THEN 'Plumber' WHEN 'electrical' THEN 'Electrician' WHEN 'carpentry' THEN 'Builder' WHEN 'painting' THEN 'Painter' WHEN 'landscaping' THEN 'Landscaper' WHEN 'handyman' THEN 'General' WHEN 'cleaning' THEN 'General' WHEN 'plumber' THEN 'Plumber' WHEN 'electrician' THEN 'Electrician' WHEN 'builder' THEN 'Builder' WHEN 'painter' THEN 'Painter' WHEN 'landscaper' THEN 'Landscaper' WHEN 'general' THEN 'General' END
                WHERE LOWER(TRIM("TradeType")) IN ('plumbing', 'electrical', 'carpentry', 'painting', 'landscaping', 'handyman', 'cleaning', 'plumber', 'electrician', 'builder', 'painter', 'landscaper', 'general');
                """);

            migrationBuilder.AlterColumn<int>(
                name: "CategoryId", table: "Services", type: "integer", nullable: false,
                oldClrType: typeof(int), oldType: "integer", oldNullable: true);

            migrationBuilder.DropColumn(name: "Category", table: "Services");

            migrationBuilder.CreateIndex(
                name: "IX_ServiceCategories_Code", table: "ServiceCategories", column: "Code", unique: true);
            migrationBuilder.CreateIndex(
                name: "IX_ServiceCategories_ParentId", table: "ServiceCategories", column: "ParentId");
            migrationBuilder.CreateIndex(
                name: "IX_Services_CategoryId", table: "Services", column: "CategoryId");
            migrationBuilder.AddForeignKey(
                name: "FK_Services_ServiceCategories_CategoryId",
                table: "Services", column: "CategoryId",
                principalTable: "ServiceCategories", principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // Seed rows carry explicit ids, which do not advance the identity sequences.
            migrationBuilder.Sql("""
                SELECT setval(pg_get_serial_sequence('"ServiceCategories"', 'Id'), (SELECT MAX("Id") FROM "ServiceCategories"));
                SELECT setval(pg_get_serial_sequence('"Services"', 'Id'), (SELECT COALESCE(MAX("Id"), 1) FROM "Services"));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Category", table: "Services", type: "text", nullable: false, defaultValue: "General");

            // Custom top-level categories have no matching enum value, so their services become General.
            migrationBuilder.Sql("""
                WITH RECURSIVE roots AS (
                    SELECT "Id", "Code" FROM "ServiceCategories" WHERE "ParentId" IS NULL
                    UNION ALL
                    SELECT c."Id", r."Code" FROM "ServiceCategories" c JOIN roots r ON c."ParentId" = r."Id"
                )
                UPDATE "Services" s SET "Category" = r."Code" FROM roots r
                WHERE r."Id" = s."CategoryId"
                  AND r."Code" IN ('Plumber', 'Electrician', 'Builder', 'Painter', 'Landscaper', 'General');
                UPDATE "Jobs" SET "Category" = 'General'
                WHERE "Category" NOT IN ('Plumber', 'Electrician', 'Builder', 'Painter', 'Landscaper', 'General');
                """);

            migrationBuilder.DropForeignKey(name: "FK_Services_ServiceCategories_CategoryId", table: "Services");
            migrationBuilder.DropIndex(name: "IX_Services_CategoryId", table: "Services");
            migrationBuilder.DropColumn(name: "CategoryId", table: "Services");
            migrationBuilder.DropTable(name: "ServiceCategories");
        }
    }
}
