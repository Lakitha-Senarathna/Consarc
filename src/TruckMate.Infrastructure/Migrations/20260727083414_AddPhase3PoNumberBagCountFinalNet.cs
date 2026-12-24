using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TruckMate.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPhase3PoNumberBagCountFinalNet : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BagCount",
                table: "WeighTransactions",
                type: "int",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_WeighTransactions_BagCount",
                table: "WeighTransactions",
                sql: "[BagCount] IS NULL OR [BagCount] >= 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_WeighTransactions_BagCount",
                table: "WeighTransactions");

            migrationBuilder.DropColumn(
                name: "BagCount",
                table: "WeighTransactions");
        }
    }
}
