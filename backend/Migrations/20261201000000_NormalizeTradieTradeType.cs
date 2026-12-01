using FixoApi.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FixoApi.Migrations
{
    /// <summary>
    /// Data only: rewrites app labels stored in TradieProfiles.TradeType to
    /// TradeCategory names so matching can find those tradies.
    /// </summary>
    [DbContext(typeof(FixoDbContext))]
    [Migration("20261201000000_NormalizeTradieTradeType")]
    public partial class NormalizeTradieTradeType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            Normalize(migrationBuilder, "Plumber", "'plumbing', 'plumber'");
            Normalize(migrationBuilder, "Electrician", "'electrical', 'electrician'");
            Normalize(migrationBuilder, "Builder", "'carpentry', 'builder'");
            Normalize(migrationBuilder, "Painter", "'painting', 'painter'");
            Normalize(migrationBuilder, "Landscaper", "'landscaping', 'landscaper'");
            Normalize(migrationBuilder, "General", "'handyman', 'cleaning', 'general'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The original labels are not kept, so there is nothing to restore.
        }

        private static void Normalize(MigrationBuilder migrationBuilder, string category, string labels) =>
            migrationBuilder.Sql(
                $"""UPDATE "TradieProfiles" SET "TradeType" = '{category}' WHERE lower(trim("TradeType")) IN ({labels});""");
    }
}
