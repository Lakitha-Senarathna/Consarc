using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TruckMate.Infrastructure.Migrations
{
    [Migration("20260604120000_AddJobNoToWeighTransactions")]
    public partial class AddJobNoToWeighTransactions : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "JobNo",
                table: "WeighTransactions",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "JobNo",
                table: "WeighTransactions");
        }
    }
}
