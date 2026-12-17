using System;
using FixoApi.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FixoApi.Migrations
{
    /// <summary>P13 (L4.1): one fee ledger row per completed Direct-mode job.</summary>
    [DbContext(typeof(FixoDbContext))]
    [Migration("20261219000000_P13FeeLedger")]
    public partial class P13FeeLedger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "fee_ledger_entries",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    JobId = table.Column<int>(type: "integer", nullable: false),
                    TradieId = table.Column<string>(type: "text", nullable: false),
                    LabourBase = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    HomeownerFee = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    TradieFee = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Waived = table.Column<bool>(type: "boolean", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    StatementId = table.Column<int>(type: "integer", nullable: true),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_fee_ledger_entries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_fee_ledger_entries_Jobs_JobId",
                        column: x => x.JobId,
                        principalTable: "Jobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_fee_ledger_entries_JobId",
                table: "fee_ledger_entries",
                column: "JobId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_fee_ledger_entries_TradieId_StatementId",
                table: "fee_ledger_entries",
                columns: new[] { "TradieId", "StatementId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "fee_ledger_entries");
        }
    }
}
