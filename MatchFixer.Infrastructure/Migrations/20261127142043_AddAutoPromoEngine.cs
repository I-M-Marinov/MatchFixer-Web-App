using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatchFixer.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAutoPromoEngine : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Application",
                table: "OddsBoosts",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "AutoPromoRuleId",
                table: "OddsBoosts",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Market",
                table: "OddsBoosts",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Pick",
                table: "OddsBoosts",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Selection",
                table: "OddsBoosts",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AutoPromoRules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                    LeagueName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CompetitionName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    TeamId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    MinTotalStake = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    MinBetCount = table.Column<int>(type: "int", nullable: true),
                    LowActionMaxBets = table.Column<int>(type: "int", nullable: true),
                    LowActionMaxStake = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    LowActionWindowMinutes = table.Column<int>(type: "int", nullable: true),
                    KickoffWithinMinutes = table.Column<int>(type: "int", nullable: true),
                    KickoffNotBeforeMinutes = table.Column<int>(type: "int", nullable: true),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    BoostValue = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: true),
                    Market = table.Column<int>(type: "int", nullable: false),
                    Selection = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    Pick = table.Column<int>(type: "int", nullable: true),
                    Application = table.Column<int>(type: "int", nullable: false),
                    BoostDurationMinutes = table.Column<int>(type: "int", nullable: true),
                    MaxStakePerBet = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    MaxUsesPerUser = table.Column<int>(type: "int", nullable: true),
                    RewardType = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    RewardAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    RewardPerUserCap = table.Column<int>(type: "int", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AutoPromoRules", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AutoPromoActivations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RuleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MatchEventId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActivatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedOddsBoostId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Note = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AutoPromoActivations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AutoPromoActivations_AutoPromoRules_RuleId",
                        column: x => x.RuleId,
                        principalTable: "AutoPromoRules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AutoPromoActivations_MatchEvents_MatchEventId",
                        column: x => x.MatchEventId,
                        principalTable: "MatchEvents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AutoPromoActivations_MatchEventId",
                table: "AutoPromoActivations",
                column: "MatchEventId");

            migrationBuilder.CreateIndex(
                name: "IX_AutoPromoActivations_RuleId_MatchEventId",
                table: "AutoPromoActivations",
                columns: new[] { "RuleId", "MatchEventId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AutoPromoActivations");

            migrationBuilder.DropTable(
                name: "AutoPromoRules");

            migrationBuilder.DropColumn(
                name: "Application",
                table: "OddsBoosts");

            migrationBuilder.DropColumn(
                name: "AutoPromoRuleId",
                table: "OddsBoosts");

            migrationBuilder.DropColumn(
                name: "Market",
                table: "OddsBoosts");

            migrationBuilder.DropColumn(
                name: "Pick",
                table: "OddsBoosts");

            migrationBuilder.DropColumn(
                name: "Selection",
                table: "OddsBoosts");
        }
    }
}
