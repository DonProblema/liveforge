using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Liveforge.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDuelForfeit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "forfeited_at",
                schema: "liveforge",
                table: "duel_players",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "forfeited_at",
                schema: "liveforge",
                table: "duel_players");
        }
    }
}
