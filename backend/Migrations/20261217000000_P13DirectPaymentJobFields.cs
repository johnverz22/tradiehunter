using FixoApi.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FixoApi.Migrations
{
    /// <summary>P13 (J2.1): payment mode and fee fields on jobs. Existing rows become Platform.</summary>
    [DbContext(typeof(FixoDbContext))]
    [Migration("20261217000000_P13DirectPaymentJobFields")]
    public partial class P13DirectPaymentJobFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PaymentMode", table: "Jobs", type: "text", nullable: false, defaultValue: "Platform");
            migrationBuilder.AddColumn<decimal>(
                name: "FeeHomeownerPercent", table: "Jobs", type: "decimal(18,2)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "FeeTradiePercent", table: "Jobs", type: "decimal(18,2)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<bool>(
                name: "FeeWaived", table: "Jobs", type: "boolean", nullable: false, defaultValue: false);
            migrationBuilder.AddColumn<decimal>(
                name: "FeeHomeownerAmount", table: "Jobs", type: "decimal(18,2)", nullable: true);
            migrationBuilder.AddColumn<decimal>(
                name: "FeeTradieAmount", table: "Jobs", type: "decimal(18,2)", nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "PaymentMode", table: "Jobs");
            migrationBuilder.DropColumn(name: "FeeHomeownerPercent", table: "Jobs");
            migrationBuilder.DropColumn(name: "FeeTradiePercent", table: "Jobs");
            migrationBuilder.DropColumn(name: "FeeWaived", table: "Jobs");
            migrationBuilder.DropColumn(name: "FeeHomeownerAmount", table: "Jobs");
            migrationBuilder.DropColumn(name: "FeeTradieAmount", table: "Jobs");
        }
    }
}
