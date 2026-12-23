using System;
using FixoApi.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FixoApi.Migrations
{
    /// <summary>P14 (W5.1): staff warnings and the tradie's dispute.</summary>
    [DbContext(typeof(FixoDbContext))]
    [Migration("20261225000000_P14UserWarnings")]
    public partial class P14UserWarnings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "user_warnings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<string>(type: "text", nullable: false),
                    ReportId = table.Column<int>(type: "integer", nullable: true),
                    FlagId = table.Column<int>(type: "integer", nullable: true),
                    Reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    IssuedById = table.Column<string>(type: "text", nullable: true),
                    IssuedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DisputeDeadlineUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DisputeText = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    DisputeFileKeys = table.Column<string>(type: "text", nullable: true),
                    DisputedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Outcome = table.Column<string>(type: "text", nullable: true),
                    DecidedById = table.Column<string>(type: "text", nullable: true),
                    DecidedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DecisionNote = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table => table.PrimaryKey("PK_user_warnings", x => x.Id));

            migrationBuilder.CreateIndex(
                name: "IX_user_warnings_UserId", table: "user_warnings", column: "UserId");
            migrationBuilder.CreateIndex(
                name: "IX_user_warnings_ReportId", table: "user_warnings", column: "ReportId", unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            migrationBuilder.DropTable(name: "user_warnings");
    }
}
