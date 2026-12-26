using FixoApi.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FixoApi.Migrations;

/// <summary>
/// BE-14: records the concurrency tokens in the model. They map to PostgreSQL's <c>xmin</c> system
/// column, which every table already has, so there is no schema change.
/// </summary>
[DbContext(typeof(FixoDbContext))]
[Migration("20261226000000_XminConcurrencyTokens")]
public partial class XminConcurrencyTokens : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
    }
}
