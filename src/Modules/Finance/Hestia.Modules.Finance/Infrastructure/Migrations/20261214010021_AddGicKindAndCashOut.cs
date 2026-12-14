using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hestia.Modules.Finance.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddGicKindAndCashOut : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "CashedOn",
                schema: "finance",
                table: "Gics",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Kind",
                schema: "finance",
                table: "Gics",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Gic");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CashedOn",
                schema: "finance",
                table: "Gics");

            migrationBuilder.DropColumn(
                name: "Kind",
                schema: "finance",
                table: "Gics");
        }
    }
}
