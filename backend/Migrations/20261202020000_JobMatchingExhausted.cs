using FixoApi.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FixoApi.Migrations
{
    /// <summary>13b R3: when quick match ran out of tradies and the job was held open instead of cancelled.</summary>
    [DbContext(typeof(FixoDbContext))]
    [Migration("20261202020000_JobMatchingExhausted")]
    public partial class JobMatchingExhausted : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<System.DateTime>(
                name: "MatchingExhaustedAtUtc", table: "Jobs", type: "timestamp with time zone", nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "MatchingExhaustedAtUtc", table: "Jobs");
        }
    }
}
