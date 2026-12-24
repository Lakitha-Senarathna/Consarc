using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TruckMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddErpConfigurationFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "MaterialGetEnabled",
                table: "ErpIntegrationProfiles",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "MaterialQueryParametersJson",
                table: "ErpIntegrationProfiles",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OutboundDateTimeFormat",
                table: "ErpIntegrationProfiles",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "yyyy-MM-dd HH:mm:ss");

            migrationBuilder.AddColumn<bool>(
                name: "SupplierGetEnabled",
                table: "ErpIntegrationProfiles",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "SupplierQueryParametersJson",
                table: "ErpIntegrationProfiles",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "TransactionPostEnabled",
                table: "ErpIntegrationProfiles",
                type: "bit",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MaterialGetEnabled",
                table: "ErpIntegrationProfiles");

            migrationBuilder.DropColumn(
                name: "MaterialQueryParametersJson",
                table: "ErpIntegrationProfiles");

            migrationBuilder.DropColumn(
                name: "OutboundDateTimeFormat",
                table: "ErpIntegrationProfiles");

            migrationBuilder.DropColumn(
                name: "SupplierGetEnabled",
                table: "ErpIntegrationProfiles");

            migrationBuilder.DropColumn(
                name: "SupplierQueryParametersJson",
                table: "ErpIntegrationProfiles");

            migrationBuilder.DropColumn(
                name: "TransactionPostEnabled",
                table: "ErpIntegrationProfiles");
        }
    }
}
