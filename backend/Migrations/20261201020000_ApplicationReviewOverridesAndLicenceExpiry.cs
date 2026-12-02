using System;
using FixoApi.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FixoApi.Migrations
{
    /// <summary>
    /// 13b A3/A4/A6/A7: review claim, verified override and bank check on tradie profiles;
    /// rejection reason code and expiry-reminder state on credentials.
    /// </summary>
    [DbContext(typeof(FixoDbContext))]
    [Migration("20261201020000_ApplicationReviewOverridesAndLicenceExpiry")]
    public partial class ApplicationReviewOverridesAndLicenceExpiry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RejectReasonCode", table: "TradieCredentials", type: "text", nullable: true);
            migrationBuilder.AddColumn<int>(
                name: "ExpiryReminderStage", table: "TradieCredentials",
                type: "integer", nullable: false, defaultValue: 0);
            migrationBuilder.AddColumn<DateTime>(
                name: "ExpiredNoticeSentUtc", table: "TradieCredentials",
                type: "timestamp with time zone", nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VerifiedOverrideById", table: "TradieProfiles", type: "text", nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "VerifiedOverrideReason", table: "TradieProfiles", type: "text", nullable: true);
            migrationBuilder.AddColumn<DateTime>(
                name: "VerifiedOverrideAtUtc", table: "TradieProfiles",
                type: "timestamp with time zone", nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "ReviewClaimedById", table: "TradieProfiles", type: "text", nullable: true);
            migrationBuilder.AddColumn<DateTime>(
                name: "ReviewClaimedAtUtc", table: "TradieProfiles",
                type: "timestamp with time zone", nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "BankVerifiedById", table: "TradieProfiles", type: "text", nullable: true);
            migrationBuilder.AddColumn<DateTime>(
                name: "BankVerifiedAtUtc", table: "TradieProfiles",
                type: "timestamp with time zone", nullable: true);

            // Tradies verified by hand before this migration have no recorded override. Mark them
            // so a later Identity rejection cannot silently un-verify them (D4: access changes only
            // on an explicit decision). Reason makes the origin visible in the review view.
            migrationBuilder.Sql(
                "UPDATE \"TradieProfiles\" tp SET \"VerifiedOverrideReason\" = 'Verified before identity checks existed', " +
                "\"VerifiedOverrideAtUtc\" = now() " +
                "WHERE tp.\"IsVerified\" = TRUE AND NOT EXISTS (" +
                "SELECT 1 FROM \"TradieCredentials\" c WHERE c.\"TradieProfileId\" = tp.\"Id\" " +
                "AND c.\"Type\" = 'Identity' AND c.\"Status\" = 'Approved');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "BankVerifiedAtUtc", table: "TradieProfiles");
            migrationBuilder.DropColumn(name: "BankVerifiedById", table: "TradieProfiles");
            migrationBuilder.DropColumn(name: "ReviewClaimedAtUtc", table: "TradieProfiles");
            migrationBuilder.DropColumn(name: "ReviewClaimedById", table: "TradieProfiles");
            migrationBuilder.DropColumn(name: "VerifiedOverrideAtUtc", table: "TradieProfiles");
            migrationBuilder.DropColumn(name: "VerifiedOverrideReason", table: "TradieProfiles");
            migrationBuilder.DropColumn(name: "VerifiedOverrideById", table: "TradieProfiles");
            migrationBuilder.DropColumn(name: "ExpiredNoticeSentUtc", table: "TradieCredentials");
            migrationBuilder.DropColumn(name: "ExpiryReminderStage", table: "TradieCredentials");
            migrationBuilder.DropColumn(name: "RejectReasonCode", table: "TradieCredentials");
        }
    }
}
