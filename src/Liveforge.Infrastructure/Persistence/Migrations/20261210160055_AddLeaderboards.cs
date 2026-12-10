using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Liveforge.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLeaderboards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "leaderboards",
                schema: "liveforge",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    sort_order = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    reset_schedule = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_leaderboards", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "seasons",
                schema: "liveforge",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    leaderboard_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_seasons", x => x.id);
                    table.ForeignKey(
                        name: "fk_seasons_leaderboards_leaderboard_id",
                        column: x => x.leaderboard_id,
                        principalSchema: "liveforge",
                        principalTable: "leaderboards",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "score_entries",
                schema: "liveforge",
                columns: table => new
                {
                    season_id = table.Column<Guid>(type: "uuid", nullable: false),
                    player_id = table.Column<Guid>(type: "uuid", nullable: false),
                    score = table.Column<long>(type: "bigint", nullable: false),
                    achieved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    final_rank = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_score_entries", x => new { x.season_id, x.player_id });
                    table.ForeignKey(
                        name: "fk_score_entries_players_player_id",
                        column: x => x.player_id,
                        principalSchema: "liveforge",
                        principalTable: "players",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_score_entries_seasons_season_id",
                        column: x => x.season_id,
                        principalSchema: "liveforge",
                        principalTable: "seasons",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                schema: "liveforge",
                table: "leaderboards",
                columns: new[] { "id", "created_at", "key", "name", "reset_schedule", "sort_order" },
                values: new object[,]
                {
                    { new Guid("019ad7a0-0000-7000-8000-000000000001"), new DateTimeOffset(new DateTime(2026, 12, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "endless-run", "Endless Run", "Weekly", "HigherIsBetter" },
                    { new Guid("019ad7a0-0000-7000-8000-000000000002"), new DateTimeOffset(new DateTime(2026, 12, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "time-trial", "Time Trial", "Monthly", "LowerIsBetter" }
                });

            migrationBuilder.CreateIndex(
                name: "ix_leaderboards_key",
                schema: "liveforge",
                table: "leaderboards",
                column: "key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_score_entries_player_id",
                schema: "liveforge",
                table: "score_entries",
                column: "player_id");

            migrationBuilder.CreateIndex(
                name: "ix_score_entries_season_id_score",
                schema: "liveforge",
                table: "score_entries",
                columns: new[] { "season_id", "score" });

            migrationBuilder.CreateIndex(
                name: "ix_seasons_leaderboard_id_number",
                schema: "liveforge",
                table: "seasons",
                columns: new[] { "leaderboard_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_seasons_leaderboard_id_starts_at",
                schema: "liveforge",
                table: "seasons",
                columns: new[] { "leaderboard_id", "starts_at" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_seasons_status_ends_at",
                schema: "liveforge",
                table: "seasons",
                columns: new[] { "status", "ends_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "score_entries",
                schema: "liveforge");

            migrationBuilder.DropTable(
                name: "seasons",
                schema: "liveforge");

            migrationBuilder.DropTable(
                name: "leaderboards",
                schema: "liveforge");
        }
    }
}
