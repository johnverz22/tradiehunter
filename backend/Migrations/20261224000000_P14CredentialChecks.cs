using System;
using FixoApi.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FixoApi.Migrations
{
    /// <summary>P14 (C3.1, R4.1): homeowner credential checks and tradie reports.</summary>
    [DbContext(typeof(FixoDbContext))]
    [Migration("20261224000000_P14CredentialChecks")]
    public partial class P14CredentialChecks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "job_credential_checks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    JobId = table.Column<int>(type: "integer", nullable: false),
                    HomeownerId = table.Column<string>(type: "text", nullable: false),
                    TradieId = table.Column<string>(type: "text", nullable: false),
                    Result = table.Column<string>(type: "text", nullable: true),
                    CheckedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TradieName = table.Column<string>(type: "text", nullable: true),
                    LicenceBoard = table.Column<string>(type: "text", nullable: true),
                    LicenceClass = table.Column<string>(type: "text", nullable: true),
                    LicenceNumber = table.Column<string>(type: "text", nullable: true),
                    LicenceExpiresUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LicenceSelfDeclared = table.Column<bool>(type: "boolean", nullable: false),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RemindedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    InsuranceAnswer = table.Column<string>(type: "text", nullable: true),
                    AnsweredAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_job_credential_checks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_job_credential_checks_Jobs_JobId",
                        column: x => x.JobId, principalTable: "Jobs", principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "tradie_reports",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    JobId = table.Column<int>(type: "integer", nullable: false),
                    TradieId = table.Column<string>(type: "text", nullable: false),
                    HomeownerId = table.Column<string>(type: "text", nullable: false),
                    Type = table.Column<string>(type: "text", nullable: false),
                    Text = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReviewedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReviewedById = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tradie_reports", x => x.Id);
                    table.ForeignKey(
                        name: "FK_tradie_reports_Jobs_JobId",
                        column: x => x.JobId, principalTable: "Jobs", principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_job_credential_checks_JobId", table: "job_credential_checks",
                column: "JobId", unique: true);
            migrationBuilder.CreateIndex(
                name: "IX_tradie_reports_JobId", table: "tradie_reports", column: "JobId", unique: true);
            migrationBuilder.CreateIndex(
                name: "IX_tradie_reports_TradieId", table: "tradie_reports", column: "TradieId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "job_credential_checks");
            migrationBuilder.DropTable(name: "tradie_reports");
        }
    }
}
