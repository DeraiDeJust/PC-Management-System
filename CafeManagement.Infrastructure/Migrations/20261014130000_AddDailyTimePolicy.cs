using CafeManagement.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CafeManagement.Infrastructure.Migrations
{
    [DbContext(typeof(CafeManagementDbContext))]
    [Migration("20261014130000_AddDailyTimePolicy")]
    public partial class AddDailyTimePolicy : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DailyTimePolicies",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false),
                    DailyLimitMinutes = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 120),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table => table.PrimaryKey("PK_DailyTimePolicies", x => x.Id));

            migrationBuilder.CreateTable(
                name: "TimeAdjustmentLogs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UserId = table.Column<int>(type: "INTEGER", nullable: true),
                    Username = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    PreviousMinutes = table.Column<int>(type: "INTEGER", nullable: false),
                    AdjustmentMinutes = table.Column<int>(type: "INTEGER", nullable: false),
                    NewMinutes = table.Column<int>(type: "INTEGER", nullable: false),
                    Source = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Timestamp = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table => table.PrimaryKey("PK_TimeAdjustmentLogs", x => x.Id));

            migrationBuilder.CreateIndex(
                name: "IX_TimeAdjustmentLogs_Timestamp",
                table: "TimeAdjustmentLogs",
                column: "Timestamp");
            migrationBuilder.CreateIndex(
                name: "IX_TimeAdjustmentLogs_UserId",
                table: "TimeAdjustmentLogs",
                column: "UserId");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "DailyTimePolicies");
            migrationBuilder.DropTable(name: "TimeAdjustmentLogs");
        }
    }
}