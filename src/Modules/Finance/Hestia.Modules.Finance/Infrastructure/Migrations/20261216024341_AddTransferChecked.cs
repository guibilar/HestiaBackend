using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hestia.Modules.Finance.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddTransferChecked : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "TransferChecked",
                schema: "finance",
                table: "Transactions",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TransferChecked",
                schema: "finance",
                table: "Transactions");
        }
    }
}
