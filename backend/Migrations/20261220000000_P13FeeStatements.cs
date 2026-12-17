using System;
using FixoApi.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FixoApi.Migrations
{
    /// <summary>P13 (F5.1): weekly fee statements, their receipts, and the ledger link to a statement.</summary>
    [DbContext(typeof(FixoDbContext))]
    [Migration("20261220000000_P13FeeStatements")]
    public partial class P13FeeStatements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "fee_statements",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TradieId = table.Column<string>(type: "text", nullable: false),
                    PeriodStartUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PeriodEndUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    TotalDue = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    CreditApplied = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    AmountVerified = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    DueAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    SettledAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_fee_statements", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_fee_statements_TradieId_PeriodEndUtc",
                table: "fee_statements",
                columns: new[] { "TradieId", "PeriodEndUtc" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_fee_statements_Status_DueAtUtc",
                table: "fee_statements",
                columns: new[] { "Status", "DueAtUtc" });

            migrationBuilder.CreateTable(
                name: "fee_statement_receipts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    StatementId = table.Column<int>(type: "integer", nullable: false),
                    TradieId = table.Column<string>(type: "text", nullable: false),
                    DeclaredAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    ReceiptFileKey = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    ReceiptHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    VerifiedAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    RejectReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    SubmittedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReviewedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReviewedByUserId = table.Column<string>(type: "text", nullable: true),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_fee_statement_receipts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_fee_statement_receipts_fee_statements_StatementId",
                        column: x => x.StatementId,
                        principalTable: "fee_statements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_fee_statement_receipts_ReceiptHash",
                table: "fee_statement_receipts",
                column: "ReceiptHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_fee_statement_receipts_StatementId_Status",
                table: "fee_statement_receipts",
                columns: new[] { "StatementId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_fee_statement_receipts_Status_SubmittedAtUtc",
                table: "fee_statement_receipts",
                columns: new[] { "Status", "SubmittedAtUtc" });

            // The ledger column already exists (P13FeeLedger); it now points at a statement.
            migrationBuilder.CreateIndex(
                name: "IX_fee_ledger_entries_StatementId",
                table: "fee_ledger_entries",
                column: "StatementId");

            migrationBuilder.AddForeignKey(
                name: "FK_fee_ledger_entries_fee_statements_StatementId",
                table: "fee_ledger_entries",
                column: "StatementId",
                principalTable: "fee_statements",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_fee_ledger_entries_fee_statements_StatementId",
                table: "fee_ledger_entries");

            migrationBuilder.DropIndex(
                name: "IX_fee_ledger_entries_StatementId",
                table: "fee_ledger_entries");

            migrationBuilder.DropTable(name: "fee_statement_receipts");
            migrationBuilder.DropTable(name: "fee_statements");
        }
    }
}
