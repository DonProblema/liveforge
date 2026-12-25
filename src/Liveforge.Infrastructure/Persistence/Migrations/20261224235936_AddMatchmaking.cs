using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Liveforge.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMatchmaking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "duels",
                schema: "liveforge",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    leaderboard_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    start_by = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    settled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_duels", x => x.id);
                    table.ForeignKey(
                        name: "fk_duels_leaderboards_leaderboard_id",
                        column: x => x.leaderboard_id,
                        principalSchema: "liveforge",
                        principalTable: "leaderboards",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "player_ratings",
                schema: "liveforge",
                columns: table => new
                {
                    player_id = table.Column<Guid>(type: "uuid", nullable: false),
                    leaderboard_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rating = table.Column<int>(type: "integer", nullable: false),
                    wins = table.Column<int>(type: "integer", nullable: false),
                    losses = table.Column<int>(type: "integer", nullable: false),
                    draws = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_player_ratings", x => new { x.player_id, x.leaderboard_id });
                    table.CheckConstraint("ck_player_ratings_rating_non_negative", "rating >= 0");
                    table.ForeignKey(
                        name: "fk_player_ratings_leaderboards_leaderboard_id",
                        column: x => x.leaderboard_id,
                        principalSchema: "liveforge",
                        principalTable: "leaderboards",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_player_ratings_players_player_id",
                        column: x => x.player_id,
                        principalSchema: "liveforge",
                        principalTable: "players",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "duel_players",
                schema: "liveforge",
                columns: table => new
                {
                    duel_id = table.Column<Guid>(type: "uuid", nullable: false),
                    player_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rating = table.Column<int>(type: "integer", nullable: false),
                    match_id = table.Column<Guid>(type: "uuid", nullable: true),
                    score = table.Column<long>(type: "bigint", nullable: true),
                    result = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    rating_change = table.Column<int>(type: "integer", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_duel_players", x => new { x.duel_id, x.player_id });
                    table.ForeignKey(
                        name: "fk_duel_players_duels_duel_id",
                        column: x => x.duel_id,
                        principalSchema: "liveforge",
                        principalTable: "duels",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_duel_players_match_sessions_match_id",
                        column: x => x.match_id,
                        principalSchema: "liveforge",
                        principalTable: "match_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_duel_players_players_player_id",
                        column: x => x.player_id,
                        principalSchema: "liveforge",
                        principalTable: "players",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_duel_players_match_id",
                schema: "liveforge",
                table: "duel_players",
                column: "match_id");

            migrationBuilder.CreateIndex(
                name: "ix_duel_players_player_id",
                schema: "liveforge",
                table: "duel_players",
                column: "player_id");

            migrationBuilder.CreateIndex(
                name: "ix_duels_leaderboard_id",
                schema: "liveforge",
                table: "duels",
                column: "leaderboard_id");

            migrationBuilder.CreateIndex(
                name: "ix_duels_open",
                schema: "liveforge",
                table: "duels",
                column: "created_at",
                filter: "status = 'Open'");

            migrationBuilder.CreateIndex(
                name: "ix_player_ratings_leaderboard_id",
                schema: "liveforge",
                table: "player_ratings",
                column: "leaderboard_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "duel_players",
                schema: "liveforge");

            migrationBuilder.DropTable(
                name: "player_ratings",
                schema: "liveforge");

            migrationBuilder.DropTable(
                name: "duels",
                schema: "liveforge");
        }
    }
}
