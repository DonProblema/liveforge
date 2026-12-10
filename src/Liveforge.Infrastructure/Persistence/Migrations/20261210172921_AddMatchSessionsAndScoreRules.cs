using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Liveforge.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMatchSessionsAndScoreRules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Hand-edited defaults: leaderboards that already exist get ScoreRules.Default instead of zeros
            // (a zero max score or max duration would make them unplayable). The seeded ones are updated below.
            migrationBuilder.AddColumn<TimeSpan>(
                name: "rules_max_match_duration",
                schema: "liveforge",
                table: "leaderboards",
                type: "interval",
                nullable: false,
                defaultValue: new TimeSpan(0, 1, 0, 0, 0));

            migrationBuilder.AddColumn<long>(
                name: "rules_max_score",
                schema: "liveforge",
                table: "leaderboards",
                type: "bigint",
                nullable: false,
                defaultValue: (long)int.MaxValue);

            migrationBuilder.AddColumn<double>(
                name: "rules_max_score_per_second",
                schema: "liveforge",
                table: "leaderboards",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<TimeSpan>(
                name: "rules_min_match_duration",
                schema: "liveforge",
                table: "leaderboards",
                type: "interval",
                nullable: false,
                defaultValue: new TimeSpan(0, 0, 0, 5, 0));

            migrationBuilder.AddColumn<long>(
                name: "rules_min_score",
                schema: "liveforge",
                table: "leaderboards",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<bool>(
                name: "rules_score_is_run_time_milliseconds",
                schema: "liveforge",
                table: "leaderboards",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "match_sessions",
                schema: "liveforge",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    player_id = table.Column<Guid>(type: "uuid", nullable: false),
                    leaderboard_id = table.Column<Guid>(type: "uuid", nullable: false),
                    signing_key = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    score = table.Column<long>(type: "bigint", nullable: true),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    rejection_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    season_number = table.Column<int>(type: "integer", nullable: true),
                    is_personal_best = table.Column<bool>(type: "boolean", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_match_sessions", x => x.id);
                    table.ForeignKey(
                        name: "fk_match_sessions_leaderboards_leaderboard_id",
                        column: x => x.leaderboard_id,
                        principalSchema: "liveforge",
                        principalTable: "leaderboards",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_match_sessions_players_player_id",
                        column: x => x.player_id,
                        principalSchema: "liveforge",
                        principalTable: "players",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.UpdateData(
                schema: "liveforge",
                table: "leaderboards",
                keyColumn: "id",
                keyValue: new Guid("019ad7a0-0000-7000-8000-000000000001"),
                columns: new[] { "rules_max_match_duration", "rules_max_score", "rules_max_score_per_second", "rules_min_match_duration", "rules_min_score", "rules_score_is_run_time_milliseconds" },
                values: new object[] { new TimeSpan(0, 1, 0, 0, 0), 10000000L, 2000.0, new TimeSpan(0, 0, 0, 15, 0), 0L, false });

            migrationBuilder.UpdateData(
                schema: "liveforge",
                table: "leaderboards",
                keyColumn: "id",
                keyValue: new Guid("019ad7a0-0000-7000-8000-000000000002"),
                columns: new[] { "rules_max_match_duration", "rules_max_score", "rules_max_score_per_second", "rules_min_match_duration", "rules_min_score", "rules_score_is_run_time_milliseconds" },
                values: new object[] { new TimeSpan(0, 1, 0, 0, 0), 3600000L, null, new TimeSpan(0, 0, 0, 20, 0), 20000L, true });

            migrationBuilder.CreateIndex(
                name: "ix_match_sessions_leaderboard_id",
                schema: "liveforge",
                table: "match_sessions",
                column: "leaderboard_id");

            migrationBuilder.CreateIndex(
                name: "ix_match_sessions_player_id_started_at",
                schema: "liveforge",
                table: "match_sessions",
                columns: new[] { "player_id", "started_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "match_sessions",
                schema: "liveforge");

            migrationBuilder.DropColumn(
                name: "rules_max_match_duration",
                schema: "liveforge",
                table: "leaderboards");

            migrationBuilder.DropColumn(
                name: "rules_max_score",
                schema: "liveforge",
                table: "leaderboards");

            migrationBuilder.DropColumn(
                name: "rules_max_score_per_second",
                schema: "liveforge",
                table: "leaderboards");

            migrationBuilder.DropColumn(
                name: "rules_min_match_duration",
                schema: "liveforge",
                table: "leaderboards");

            migrationBuilder.DropColumn(
                name: "rules_min_score",
                schema: "liveforge",
                table: "leaderboards");

            migrationBuilder.DropColumn(
                name: "rules_score_is_run_time_milliseconds",
                schema: "liveforge",
                table: "leaderboards");
        }
    }
}
