using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Liveforge.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TuneEndlessRunForNewPlayers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                schema: "liveforge",
                table: "leaderboards",
                keyColumn: "id",
                keyValue: new Guid("019ad7a0-0000-7000-8000-000000000001"),
                columns: new[] { "reset_schedule", "rules_min_match_duration" },
                values: new object[] { "Monthly", new TimeSpan(0, 0, 0, 5, 0) });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                schema: "liveforge",
                table: "leaderboards",
                keyColumn: "id",
                keyValue: new Guid("019ad7a0-0000-7000-8000-000000000001"),
                columns: new[] { "reset_schedule", "rules_min_match_duration" },
                values: new object[] { "Weekly", new TimeSpan(0, 0, 0, 15, 0) });
        }
    }
}
