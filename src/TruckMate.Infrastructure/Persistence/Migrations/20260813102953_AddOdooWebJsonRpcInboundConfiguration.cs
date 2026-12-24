using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TruckMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOdooWebJsonRpcInboundConfiguration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EncryptedOdooCredential",
                table: "ErpIntegrationProfiles",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MaterialActiveField",
                table: "ErpIntegrationProfiles",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "active");

            migrationBuilder.AddColumn<string>(
                name: "MaterialCodeField",
                table: "ErpIntegrationProfiles",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "default_code");

            migrationBuilder.AddColumn<string>(
                name: "MaterialDomainJson",
                table: "ErpIntegrationProfiles",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "MaterialExternalIdField",
                table: "ErpIntegrationProfiles",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "id");

            migrationBuilder.AddColumn<int>(
                name: "MaterialInboundProtocol",
                table: "ErpIntegrationProfiles",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<bool>(
                name: "MaterialIncludeInactive",
                table: "ErpIntegrationProfiles",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "MaterialModel",
                table: "ErpIntegrationProfiles",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "product.product");

            migrationBuilder.AddColumn<string>(
                name: "MaterialNameField",
                table: "ErpIntegrationProfiles",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "name");

            migrationBuilder.AddColumn<string>(
                name: "OdooBaseUrl",
                table: "ErpIntegrationProfiles",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OdooDatabase",
                table: "ErpIntegrationProfiles",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OdooUsername",
                table: "ErpIntegrationProfiles",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SupplierActiveField",
                table: "ErpIntegrationProfiles",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "active");

            migrationBuilder.AddColumn<string>(
                name: "SupplierCodeField",
                table: "ErpIntegrationProfiles",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "x_studio_reference");

            migrationBuilder.AddColumn<string>(
                name: "SupplierDomainJson",
                table: "ErpIntegrationProfiles",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "[[\"supplier_rank\",\">\",0]]");

            migrationBuilder.AddColumn<string>(
                name: "SupplierExternalIdField",
                table: "ErpIntegrationProfiles",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "id");

            migrationBuilder.AddColumn<int>(
                name: "SupplierInboundProtocol",
                table: "ErpIntegrationProfiles",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<bool>(
                name: "SupplierIncludeInactive",
                table: "ErpIntegrationProfiles",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "SupplierModel",
                table: "ErpIntegrationProfiles",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "res.partner");

            migrationBuilder.AddColumn<string>(
                name: "SupplierNameField",
                table: "ErpIntegrationProfiles",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "name");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EncryptedOdooCredential",
                table: "ErpIntegrationProfiles");

            migrationBuilder.DropColumn(
                name: "MaterialActiveField",
                table: "ErpIntegrationProfiles");

            migrationBuilder.DropColumn(
                name: "MaterialCodeField",
                table: "ErpIntegrationProfiles");

            migrationBuilder.DropColumn(
                name: "MaterialDomainJson",
                table: "ErpIntegrationProfiles");

            migrationBuilder.DropColumn(
                name: "MaterialExternalIdField",
                table: "ErpIntegrationProfiles");

            migrationBuilder.DropColumn(
                name: "MaterialInboundProtocol",
                table: "ErpIntegrationProfiles");

            migrationBuilder.DropColumn(
                name: "MaterialIncludeInactive",
                table: "ErpIntegrationProfiles");

            migrationBuilder.DropColumn(
                name: "MaterialModel",
                table: "ErpIntegrationProfiles");

            migrationBuilder.DropColumn(
                name: "MaterialNameField",
                table: "ErpIntegrationProfiles");

            migrationBuilder.DropColumn(
                name: "OdooBaseUrl",
                table: "ErpIntegrationProfiles");

            migrationBuilder.DropColumn(
                name: "OdooDatabase",
                table: "ErpIntegrationProfiles");

            migrationBuilder.DropColumn(
                name: "OdooUsername",
                table: "ErpIntegrationProfiles");

            migrationBuilder.DropColumn(
                name: "SupplierActiveField",
                table: "ErpIntegrationProfiles");

            migrationBuilder.DropColumn(
                name: "SupplierCodeField",
                table: "ErpIntegrationProfiles");

            migrationBuilder.DropColumn(
                name: "SupplierDomainJson",
                table: "ErpIntegrationProfiles");

            migrationBuilder.DropColumn(
                name: "SupplierExternalIdField",
                table: "ErpIntegrationProfiles");

            migrationBuilder.DropColumn(
                name: "SupplierInboundProtocol",
                table: "ErpIntegrationProfiles");

            migrationBuilder.DropColumn(
                name: "SupplierIncludeInactive",
                table: "ErpIntegrationProfiles");

            migrationBuilder.DropColumn(
                name: "SupplierModel",
                table: "ErpIntegrationProfiles");

            migrationBuilder.DropColumn(
                name: "SupplierNameField",
                table: "ErpIntegrationProfiles");
        }
    }
}
