using System;
using FixoApi.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FixoApi.Migrations
{
    /// <summary>P13 (Z6.1): when each fee statement reminder was last sent.</summary>
    [DbContext(typeof(FixoDbContext))]
    [Migration("20261221000000_P13FeeReminders")]
    public partial class P13FeeReminders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "DueSoonRemindedAtUtc", table: "fee_statements",
                type: "timestamp with time zone", nullable: true);
            migrationBuilder.AddColumn<DateTime>(
                name: "OverdueRemindedAtUtc", table: "fee_statements",
                type: "timestamp with time zone", nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "DueSoonRemindedAtUtc", table: "fee_statements");
            migrationBuilder.DropColumn(name: "OverdueRemindedAtUtc", table: "fee_statements");
        }
    }
}
