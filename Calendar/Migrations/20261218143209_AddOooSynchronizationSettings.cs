using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Calendar.Migrations
{
    /// <inheritdoc />
    public partial class AddOooSynchronizationSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "LastOooAttemptUtc",
                table: "entraConfigurations",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LastOooResult",
                table: "entraConfigurations",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastOooSuccessUtc",
                table: "entraConfigurations",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "OooImportNotes",
                table: "entraConfigurations",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "OooSyncEnabled",
                table: "entraConfigurations",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "OooSyncIntervalMinutes",
                table: "entraConfigurations",
                type: "int",
                nullable: false,
                defaultValue: 5);

            migrationBuilder.AddColumn<DateTime>(
                name: "OooSyncRequestedUtc",
                table: "entraConfigurations",
                type: "datetime2",
                nullable: true);

            migrationBuilder.UpdateData(
                table: "entraConfigurations",
                keyColumn: "Id",
                keyValue: 1,
                columns: new[] { "LastOooAttemptUtc", "LastOooResult", "LastOooSuccessUtc", "OooImportNotes", "OooSyncEnabled", "OooSyncIntervalMinutes", "OooSyncRequestedUtc" },
                values: new object[] { null, null, null, false, false, 5, null });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LastOooAttemptUtc",
                table: "entraConfigurations");

            migrationBuilder.DropColumn(
                name: "LastOooResult",
                table: "entraConfigurations");

            migrationBuilder.DropColumn(
                name: "LastOooSuccessUtc",
                table: "entraConfigurations");

            migrationBuilder.DropColumn(
                name: "OooImportNotes",
                table: "entraConfigurations");

            migrationBuilder.DropColumn(
                name: "OooSyncEnabled",
                table: "entraConfigurations");

            migrationBuilder.DropColumn(
                name: "OooSyncIntervalMinutes",
                table: "entraConfigurations");

            migrationBuilder.DropColumn(
                name: "OooSyncRequestedUtc",
                table: "entraConfigurations");
        }
    }
}
