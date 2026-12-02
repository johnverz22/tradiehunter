using System;
using FixoApi.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FixoApi.Migrations
{
    /// <summary>13b R1: when the tradie answered an offer, so ranking can reward a quick reply.</summary>
    [DbContext(typeof(FixoDbContext))]
    [Migration("20261202000000_JobOfferRespondedAt")]
    public partial class JobOfferRespondedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "RespondedAtUtc", table: "JobOffers", type: "timestamp with time zone", nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "RespondedAtUtc", table: "JobOffers");
        }
    }
}
