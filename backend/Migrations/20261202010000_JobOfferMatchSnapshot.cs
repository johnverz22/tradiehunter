using FixoApi.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FixoApi.Migrations
{
    /// <summary>13b R2: the ranking score and factor values saved with each offer, so staff can see why a tradie was asked.</summary>
    [DbContext(typeof(FixoDbContext))]
    [Migration("20261202010000_JobOfferMatchSnapshot")]
    public partial class JobOfferMatchSnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "MatchScore", table: "JobOffers", type: "double precision", nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "MatchFactorsJson", table: "JobOffers", type: "text", nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "MatchFactorsJson", table: "JobOffers");
            migrationBuilder.DropColumn(name: "MatchScore", table: "JobOffers");
        }
    }
}
