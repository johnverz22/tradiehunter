using FixoApi.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FixoApi.Migrations
{
    /// <summary>
    /// Ties a credential to the service it covers (nullable; existing rows stay null and keep matching by
    /// licence board while Matching:LegacyLicenceFallback is on) and lets staff require extra credential
    /// types per service.
    /// </summary>
    [DbContext(typeof(FixoDbContext))]
    [Migration("20261203000000_CredentialServiceLink")]
    public partial class CredentialServiceLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ServiceId", table: "TradieCredentials", type: "integer", nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "RequiredCredentialTypes", table: "Services", type: "text", nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TradieCredentials_ServiceId", table: "TradieCredentials", column: "ServiceId");
            migrationBuilder.AddForeignKey(
                name: "FK_TradieCredentials_Services_ServiceId",
                table: "TradieCredentials", column: "ServiceId",
                principalTable: "Services", principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TradieCredentials_Services_ServiceId", table: "TradieCredentials");
            migrationBuilder.DropIndex(
                name: "IX_TradieCredentials_ServiceId", table: "TradieCredentials");
            migrationBuilder.DropColumn(name: "RequiredCredentialTypes", table: "Services");
            migrationBuilder.DropColumn(name: "ServiceId", table: "TradieCredentials");
        }
    }
}
