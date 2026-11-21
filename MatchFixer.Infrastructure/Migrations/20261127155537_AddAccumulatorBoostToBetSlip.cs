using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatchFixer.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAccumulatorBoostToBetSlip : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "AccumulatorBoostValue",
                table: "BetSlips",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: true,
                comment: "Boost added to the slip's combined odds at settlement when an accumulator boost applied");

            migrationBuilder.AddColumn<Guid>(
                name: "AccumulatorOddsBoostId",
                table: "BetSlips",
                type: "uniqueidentifier",
                nullable: true,
                comment: "If an accumulator odds-boost applied to this multi, its id (for audit)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AccumulatorBoostValue",
                table: "BetSlips");

            migrationBuilder.DropColumn(
                name: "AccumulatorOddsBoostId",
                table: "BetSlips");
        }
    }
}
