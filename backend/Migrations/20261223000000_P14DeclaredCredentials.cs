using FixoApi.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FixoApi.Migrations
{
    /// <summary>P14 (E2.1): who decided verification, and credentials without a file.</summary>
    [DbContext(typeof(FixoDbContext))]
    [Migration("20261223000000_P14DeclaredCredentials")]
    public partial class P14DeclaredCredentials : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "VerificationSource", table: "TradieProfiles", type: "text", nullable: true);
            migrationBuilder.AlterColumn<string>(
                name: "FileKey", table: "TradieCredentials", type: "text", nullable: true,
                oldClrType: typeof(string), oldType: "text");
            migrationBuilder.Sql(
                "UPDATE \"TradieProfiles\" SET \"VerificationSource\" = 'Staff' WHERE \"IsVerified\";");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Declared rows are unknown to the older code, so they go back to Pending.
            migrationBuilder.Sql(
                "UPDATE \"TradieCredentials\" SET \"Status\" = 'Pending' WHERE \"Status\" = 'Declared';");
            migrationBuilder.Sql(
                "UPDATE \"TradieCredentials\" SET \"FileKey\" = '' WHERE \"FileKey\" IS NULL;");
            migrationBuilder.AlterColumn<string>(
                name: "FileKey", table: "TradieCredentials", type: "text", nullable: false,
                oldClrType: typeof(string), oldType: "text", oldNullable: true);
            migrationBuilder.DropColumn(name: "VerificationSource", table: "TradieProfiles");
        }
    }
}
