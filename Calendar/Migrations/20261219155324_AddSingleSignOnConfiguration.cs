using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Calendar.Migrations
{
    /// <inheritdoc />
    public partial class AddSingleSignOnConfiguration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "SsoDomainJoinedEnabled",
                table: "entraConfigurations",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "SsoEnabled",
                table: "entraConfigurations",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "SsoEntraJoinedEnabled",
                table: "entraConfigurations",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "SsoHybridJoinedEnabled",
                table: "entraConfigurations",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.UpdateData(
                table: "entraConfigurations",
                keyColumn: "Id",
                keyValue: 1,
                columns: new[] { "SsoDomainJoinedEnabled", "SsoEnabled", "SsoEntraJoinedEnabled", "SsoHybridJoinedEnabled" },
                values: new object[] { false, false, false, false });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SsoDomainJoinedEnabled",
                table: "entraConfigurations");

            migrationBuilder.DropColumn(
                name: "SsoEnabled",
                table: "entraConfigurations");

            migrationBuilder.DropColumn(
                name: "SsoEntraJoinedEnabled",
                table: "entraConfigurations");

            migrationBuilder.DropColumn(
                name: "SsoHybridJoinedEnabled",
                table: "entraConfigurations");
        }
    }
}
