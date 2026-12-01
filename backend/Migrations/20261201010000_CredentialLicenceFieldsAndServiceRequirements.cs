using System;
using FixoApi.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FixoApi.Migrations
{
    /// <summary>
    /// 13b A1/A2/D1/D2: licence details and a submitted date on credentials, a "requires insurance"
    /// flag on services, and carpentry/roofing no longer licence-gated by default.
    /// </summary>
    [DbContext(typeof(FixoDbContext))]
    [Migration("20261201010000_CredentialLicenceFieldsAndServiceRequirements")]
    public partial class CredentialLicenceFieldsAndServiceRequirements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LicenceBoard", table: "TradieCredentials", type: "text", nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "LicenceClass", table: "TradieCredentials", type: "text", nullable: true);
            migrationBuilder.AddColumn<DateTime>(
                name: "LicenceExpiresUtc", table: "TradieCredentials",
                type: "timestamp with time zone", nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "LicenceNumber", table: "TradieCredentials", type: "text", nullable: true);

            // Existing rows get the migration time as their submitted date.
            migrationBuilder.AddColumn<DateTime>(
                name: "SubmittedAtUtc", table: "TradieCredentials",
                type: "timestamp with time zone", nullable: false, defaultValueSql: "now()");

            migrationBuilder.AddColumn<bool>(
                name: "RequiresInsurance", table: "Services",
                type: "boolean", nullable: false, defaultValue: false);

            // D1: carpentry and roofing are off by default. Only touch rows still on the old
            // seeded value, so a setting staff already changed is left alone.
            migrationBuilder.Sql(
                "UPDATE \"Services\" SET \"RequiresLicence\" = FALSE, \"LicenceBoard\" = NULL " +
                "WHERE \"Id\" IN (5, 7) AND \"LicenceBoard\" = 'LBP';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "UPDATE \"Services\" SET \"RequiresLicence\" = TRUE, \"LicenceBoard\" = 'LBP' " +
                "WHERE \"Id\" IN (5, 7) AND \"RequiresLicence\" = FALSE AND \"LicenceBoard\" IS NULL;");
            migrationBuilder.DropColumn(name: "RequiresInsurance", table: "Services");
            migrationBuilder.DropColumn(name: "SubmittedAtUtc", table: "TradieCredentials");
            migrationBuilder.DropColumn(name: "LicenceNumber", table: "TradieCredentials");
            migrationBuilder.DropColumn(name: "LicenceExpiresUtc", table: "TradieCredentials");
            migrationBuilder.DropColumn(name: "LicenceClass", table: "TradieCredentials");
            migrationBuilder.DropColumn(name: "LicenceBoard", table: "TradieCredentials");
        }
    }
}
