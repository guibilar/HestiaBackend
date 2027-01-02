using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hestia.Modules.Finance.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSavingsGoals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "GoalId",
                schema: "finance",
                table: "Gics",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SavingsGoals",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    TargetAmount = table.Column<decimal>(type: "numeric", nullable: false),
                    PurchaseDate = table.Column<DateOnly>(type: "date", nullable: false),
                    MonthlyDeposit = table.Column<decimal>(type: "numeric", nullable: false),
                    FirstDepositDate = table.Column<DateOnly>(type: "date", nullable: false),
                    StartAmount = table.Column<decimal>(type: "numeric", nullable: false),
                    Issuer = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    BufferDays = table.Column<int>(type: "integer", nullable: false),
                    FirstHome = table.Column<bool>(type: "boolean", nullable: false),
                    Archived = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SavingsGoals", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SavingsLimits",
                schema: "finance",
                columns: table => new
                {
                    Year = table.Column<int>(type: "integer", nullable: false),
                    Fhsa = table.Column<decimal>(type: "numeric", nullable: false),
                    Tfsa = table.Column<decimal>(type: "numeric", nullable: false),
                    DepositInsurance = table.Column<decimal>(type: "numeric", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SavingsLimits", x => x.Year);
                });

            migrationBuilder.CreateTable(
                name: "SavingsProfiles",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MarginalTaxRate = table.Column<decimal>(type: "numeric", nullable: true),
                    FhsaDeposits = table.Column<decimal>(type: "numeric", nullable: true),
                    FhsaDepositsYear = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SavingsProfiles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SavingsRates",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Issuer = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    IssuerKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    TermMonths = table.Column<int>(type: "integer", nullable: false),
                    Rate = table.Column<decimal>(type: "numeric", nullable: false),
                    EffectiveDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Source = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SavingsRates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "GoalPlanVersions",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    GoalId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CalculationId = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Plan = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GoalPlanVersions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GoalPlanVersions_SavingsGoals_GoalId",
                        column: x => x.GoalId,
                        principalSchema: "finance",
                        principalTable: "SavingsGoals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                schema: "finance",
                table: "SavingsLimits",
                columns: new[] { "Year", "DepositInsurance", "Fhsa", "Tfsa" },
                values: new object[] { 2026, 100000m, 8000m, 7000m });

            migrationBuilder.CreateIndex(
                name: "IX_Gics_GoalId",
                schema: "finance",
                table: "Gics",
                column: "GoalId");

            migrationBuilder.CreateIndex(
                name: "IX_GoalPlanVersions_GoalId_CreatedAt",
                schema: "finance",
                table: "GoalPlanVersions",
                columns: new[] { "GoalId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SavingsRates_IssuerKey_TermMonths_EffectiveDate",
                schema: "finance",
                table: "SavingsRates",
                columns: new[] { "IssuerKey", "TermMonths", "EffectiveDate" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Gics_SavingsGoals_GoalId",
                schema: "finance",
                table: "Gics",
                column: "GoalId",
                principalSchema: "finance",
                principalTable: "SavingsGoals",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Gics_SavingsGoals_GoalId",
                schema: "finance",
                table: "Gics");

            migrationBuilder.DropTable(
                name: "GoalPlanVersions",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "SavingsLimits",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "SavingsProfiles",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "SavingsRates",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "SavingsGoals",
                schema: "finance");

            migrationBuilder.DropIndex(
                name: "IX_Gics_GoalId",
                schema: "finance",
                table: "Gics");

            migrationBuilder.DropColumn(
                name: "GoalId",
                schema: "finance",
                table: "Gics");
        }
    }
}
