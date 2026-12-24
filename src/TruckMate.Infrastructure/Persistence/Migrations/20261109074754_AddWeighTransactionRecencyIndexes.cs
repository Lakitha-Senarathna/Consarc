using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TruckMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddWeighTransactionRecencyIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_WeighTransactions_FirstWeightDateTimeUtc",
                table: "WeighTransactions",
                column: "FirstWeightDateTimeUtc",
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "IX_WeighTransactions_Status_FirstWeightDateTimeUtc",
                table: "WeighTransactions",
                columns: new[] { "Status", "FirstWeightDateTimeUtc" },
                descending: new[] { false, true });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WeighTransactions_FirstWeightDateTimeUtc",
                table: "WeighTransactions");

            migrationBuilder.DropIndex(
                name: "IX_WeighTransactions_Status_FirstWeightDateTimeUtc",
                table: "WeighTransactions");
        }
    }
}
