using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace TruckMate.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Add_DirectionOptions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DirectionOptionId",
                table: "WeighTransactions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DirectionOptionName",
                table: "WeighTransactions",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DirectionOptions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DirectionType = table.Column<int>(type: "int", nullable: false),
                    DisplayDirection = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DirectionOptions", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "DirectionOptions",
                columns: new[] { "Id", "DirectionType", "DisplayDirection", "IsActive", "Name" },
                values: new object[,]
                {
                    { 1, 1, "IN", true, "Supplier" },
                    { 2, 1, "IN", true, "Production Return" },
                    { 3, 2, "OUT", true, "Sub Factories" },
                    { 4, 2, "OUT", true, "Out Side Factories Return" },
                    { 5, 2, "OUT", true, "Supplier Return" },
                    { 6, 2, "OUT", true, "Rework Return" },
                    { 7, 2, "OUT", true, "Production" }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DirectionOptions");

            migrationBuilder.DropColumn(
                name: "DirectionOptionId",
                table: "WeighTransactions");

            migrationBuilder.DropColumn(
                name: "DirectionOptionName",
                table: "WeighTransactions");
        }
    }
}
