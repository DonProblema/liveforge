using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Liveforge.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRewards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "prizes_granted_at",
                schema: "liveforge",
                table: "seasons",
                type: "timestamp with time zone",
                nullable: true);

            // Seasons closed before rewards existed are not paid retroactively: deploying this must not mint coins.
            migrationBuilder.Sql("UPDATE liveforge.seasons SET prizes_granted_at = closed_at WHERE status = 'Closed';");

            migrationBuilder.CreateTable(
                name: "daily_streaks",
                schema: "liveforge",
                columns: table => new
                {
                    player_id = table.Column<Guid>(type: "uuid", nullable: false),
                    current = table.Column<int>(type: "integer", nullable: false),
                    longest = table.Column<int>(type: "integer", nullable: false),
                    last_claimed_on = table.Column<DateOnly>(type: "date", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_daily_streaks", x => x.player_id);
                    table.CheckConstraint("ck_daily_streaks_current_within_longest", "current >= 0 AND longest >= current");
                    table.ForeignKey(
                        name: "fk_daily_streaks_players_player_id",
                        column: x => x.player_id,
                        principalSchema: "liveforge",
                        principalTable: "players",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "rewards",
                schema: "liveforge",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    player_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    source_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    currency = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    amount = table.Column<long>(type: "bigint", nullable: false),
                    description = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    claimed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    balance_after = table.Column<long>(type: "bigint", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rewards", x => x.id);
                    table.CheckConstraint("ck_rewards_amount_positive", "amount > 0");
                    table.CheckConstraint("ck_rewards_claim_complete", "(claimed_at IS NULL) = (balance_after IS NULL)");
                    table.ForeignKey(
                        name: "fk_rewards_players_player_id",
                        column: x => x.player_id,
                        principalSchema: "liveforge",
                        principalTable: "players",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_seasons_awaiting_prizes",
                schema: "liveforge",
                table: "seasons",
                column: "status",
                filter: "status = 'Closed' AND prizes_granted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_rewards_pending",
                schema: "liveforge",
                table: "rewards",
                columns: new[] { "player_id", "created_at" },
                filter: "claimed_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_rewards_player_id_source_key",
                schema: "liveforge",
                table: "rewards",
                columns: new[] { "player_id", "source_key" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "daily_streaks",
                schema: "liveforge");

            migrationBuilder.DropTable(
                name: "rewards",
                schema: "liveforge");

            migrationBuilder.DropIndex(
                name: "ix_seasons_awaiting_prizes",
                schema: "liveforge",
                table: "seasons");

            migrationBuilder.DropColumn(
                name: "prizes_granted_at",
                schema: "liveforge",
                table: "seasons");
        }
    }
}
