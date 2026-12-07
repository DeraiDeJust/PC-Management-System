using System;
using CafeManagement.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CafeManagement.Infrastructure.Migrations
{
    [DbContext(typeof(CafeManagementDbContext))]
    [Migration("20261019120000_AddQuotesAndSettings")]
    public partial class AddQuotesAndSettings : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Quotes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Text = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    Author = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Category = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table => table.PrimaryKey("PK_Quotes", x => x.Id));

            migrationBuilder.CreateTable(
                name: "QuoteSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    IsEnabled = table.Column<bool>(type: "INTEGER", nullable: false, defaultValue: true),
                    IntervalMinutes = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 5),
                    DisplayDurationSeconds = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 15),
                    DisplayMode = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false, defaultValue: "Random"),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table => table.PrimaryKey("PK_QuoteSettings", x => x.Id));

            migrationBuilder.CreateIndex(
                name: "IX_Quotes_IsActive",
                table: "Quotes",
                column: "IsActive");

            migrationBuilder.Sql("INSERT OR IGNORE INTO QuoteSettings (Id, IsEnabled, IntervalMinutes, DisplayDurationSeconds, DisplayMode, CreatedAt, UpdatedAt) VALUES (1, 1, 5, 15, 'Random', '2026-01-01 00:00:00', '2026-01-01 00:00:00');");

            migrationBuilder.Sql("INSERT OR IGNORE INTO Quotes (Id, Text, Author, Category, IsActive, CreatedAt, UpdatedAt) VALUES (1, 'Pendidikan adalah senjata paling mematikan di dunia, karena dengan pendidikan Anda dapat mengubah dunia.', 'Nelson Mandela', 'Pendidikan', 1, '2026-01-01 00:00:00', '2026-01-01 00:00:00');");
            migrationBuilder.Sql("INSERT OR IGNORE INTO Quotes (Id, Text, Author, Category, IsActive, CreatedAt, UpdatedAt) VALUES (2, 'Hiduplah seolah-olah kamu akan mati besok. Belajarlah seolah-olah kamu akan hidup selamanya.', 'Mahatma Gandhi', 'Motivasi', 1, '2026-01-01 00:00:00', '2026-01-01 00:00:00');");
            migrationBuilder.Sql("INSERT OR IGNORE INTO Quotes (Id, Text, Author, Category, IsActive, CreatedAt, UpdatedAt) VALUES (3, 'Satu-satunya cara untuk melakukan pekerjaan hebat adalah dengan mencintai apa yang Anda lakukan.', 'Steve Jobs', 'Inspirasi', 1, '2026-01-01 00:00:00', '2026-01-01 00:00:00');");
            migrationBuilder.Sql("INSERT OR IGNORE INTO Quotes (Id, Text, Author, Category, IsActive, CreatedAt, UpdatedAt) VALUES (4, 'Keberhasilan bukanlah akhir, kegagalan bukanlah hal yang fatal: yang terpenting adalah keberanian untuk terus melangkah.', 'Winston Churchill', 'Ketekunan', 1, '2026-01-01 00:00:00', '2026-01-01 00:00:00');");
            migrationBuilder.Sql("INSERT OR IGNORE INTO Quotes (Id, Text, Author, Category, IsActive, CreatedAt, UpdatedAt) VALUES (5, 'Masa depan adalah milik mereka yang percaya pada keindahan mimpi-mimpi mereka.', 'Eleanor Roosevelt', 'Mimpi', 1, '2026-01-01 00:00:00', '2026-01-01 00:00:00');");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "Quotes");
            migrationBuilder.DropTable(name: "QuoteSettings");
        }
    }
}

