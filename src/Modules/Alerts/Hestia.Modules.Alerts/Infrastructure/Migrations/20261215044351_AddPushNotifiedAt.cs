using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hestia.Modules.Alerts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPushNotifiedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "NotifiedAt",
                schema: "alerts",
                table: "Alerts",
                type: "timestamp with time zone",
                nullable: true);

            // The alerts that are open now were raised before push existed: none of them is sent.
            migrationBuilder.Sql("UPDATE alerts.\"Alerts\" SET \"NotifiedAt\" = \"RaisedAt\";");

            migrationBuilder.CreateIndex(
                name: "IX_Alerts_NotifiedAt_ResolvedAt",
                schema: "alerts",
                table: "Alerts",
                columns: new[] { "NotifiedAt", "ResolvedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Alerts_NotifiedAt_ResolvedAt",
                schema: "alerts",
                table: "Alerts");

            migrationBuilder.DropColumn(
                name: "NotifiedAt",
                schema: "alerts",
                table: "Alerts");
        }
    }
}
