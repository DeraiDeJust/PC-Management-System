using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CafeManagement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FixPendingModelChanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // This migration was generated during a model drift investigation.
            // The target table is created later in the migration chain, so applying
            // an ALTER COLUMN here can fail on a database that has not reached that
            // stage yet. Keep it as a no-op to preserve migration ordering while
            // allowing the actual DailyTimePolicies migration to run successfully.
            migrationBuilder.Sql("SELECT 1;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // No-op for compatibility with the same migration history.
            migrationBuilder.Sql("SELECT 1;");
        }
    }
}
