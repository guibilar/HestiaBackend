using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hestia.Modules.Finance.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddGicCashAccount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "GicEvent",
                schema: "finance",
                table: "Transactions",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "GicId",
                schema: "finance",
                table: "Transactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CashAccountId",
                schema: "finance",
                table: "Gics",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_GicId",
                schema: "finance",
                table: "Transactions",
                column: "GicId");

            migrationBuilder.CreateIndex(
                name: "IX_Gics_CashAccountId",
                schema: "finance",
                table: "Gics",
                column: "CashAccountId");

            migrationBuilder.AddForeignKey(
                name: "FK_Gics_Accounts_CashAccountId",
                schema: "finance",
                table: "Gics",
                column: "CashAccountId",
                principalSchema: "finance",
                principalTable: "Accounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Transactions_Gics_GicId",
                schema: "finance",
                table: "Transactions",
                column: "GicId",
                principalSchema: "finance",
                principalTable: "Gics",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Without the columns, the rows that Finance added for the GICs are not known any more: they go, and the
            // statement rows that they matched come back.
            migrationBuilder.Sql("""DELETE FROM finance."Transactions" WHERE "Hash" LIKE 'gic:%';""");
            migrationBuilder.Sql("""UPDATE finance."Transactions" SET "Hidden" = false WHERE "GicId" IS NOT NULL AND "Hidden";""");

            migrationBuilder.DropForeignKey(
                name: "FK_Gics_Accounts_CashAccountId",
                schema: "finance",
                table: "Gics");

            migrationBuilder.DropForeignKey(
                name: "FK_Transactions_Gics_GicId",
                schema: "finance",
                table: "Transactions");

            migrationBuilder.DropIndex(
                name: "IX_Transactions_GicId",
                schema: "finance",
                table: "Transactions");

            migrationBuilder.DropIndex(
                name: "IX_Gics_CashAccountId",
                schema: "finance",
                table: "Gics");

            migrationBuilder.DropColumn(
                name: "GicEvent",
                schema: "finance",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "GicId",
                schema: "finance",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "CashAccountId",
                schema: "finance",
                table: "Gics");
        }
    }
}
