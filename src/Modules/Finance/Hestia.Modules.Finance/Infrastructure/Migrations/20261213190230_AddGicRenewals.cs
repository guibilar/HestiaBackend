using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hestia.Modules.Finance.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddGicRenewals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "RenewedFromId",
                schema: "finance",
                table: "Gics",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Gics_RenewedFromId",
                schema: "finance",
                table: "Gics",
                column: "RenewedFromId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Gics_Gics_RenewedFromId",
                schema: "finance",
                table: "Gics",
                column: "RenewedFromId",
                principalSchema: "finance",
                principalTable: "Gics",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Gics_Gics_RenewedFromId",
                schema: "finance",
                table: "Gics");

            migrationBuilder.DropIndex(
                name: "IX_Gics_RenewedFromId",
                schema: "finance",
                table: "Gics");

            migrationBuilder.DropColumn(
                name: "RenewedFromId",
                schema: "finance",
                table: "Gics");
        }
    }
}
