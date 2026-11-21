using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatchFixer.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAutoPromoStopThreshold : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "StopAtBetCount",
                table: "AutoPromoRules",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "StopAtTotalStake",
                table: "AutoPromoRules",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "StoppedAtUtc",
                table: "AutoPromoActivations",
                type: "datetime2",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "StopAtBetCount",
                table: "AutoPromoRules");

            migrationBuilder.DropColumn(
                name: "StopAtTotalStake",
                table: "AutoPromoRules");

            migrationBuilder.DropColumn(
                name: "StoppedAtUtc",
                table: "AutoPromoActivations");
        }
    }
}
