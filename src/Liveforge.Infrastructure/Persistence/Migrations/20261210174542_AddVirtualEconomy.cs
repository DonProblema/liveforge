using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Liveforge.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddVirtualEconomy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "inventory_items",
                schema: "liveforge",
                columns: table => new
                {
                    player_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    acquired_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_inventory_items", x => new { x.player_id, x.item_key });
                    table.CheckConstraint("ck_inventory_items_quantity_non_negative", "quantity >= 0");
                    table.ForeignKey(
                        name: "fk_inventory_items_players_player_id",
                        column: x => x.player_id,
                        principalSchema: "liveforge",
                        principalTable: "players",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ledger_entries",
                schema: "liveforge",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    player_id = table.Column<Guid>(type: "uuid", nullable: false),
                    currency = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    amount = table.Column<long>(type: "bigint", nullable: false),
                    balance_after = table.Column<long>(type: "bigint", nullable: false),
                    reason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    reference_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ledger_entries", x => x.id);
                    table.ForeignKey(
                        name: "fk_ledger_entries_players_player_id",
                        column: x => x.player_id,
                        principalSchema: "liveforge",
                        principalTable: "players",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "purchases",
                schema: "liveforge",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    player_id = table.Column<Guid>(type: "uuid", nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    sku = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    item_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    price_currency = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    price_amount = table.Column<long>(type: "bigint", nullable: false),
                    balance_after = table.Column<long>(type: "bigint", nullable: false),
                    quantity_owned_after = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_purchases", x => x.id);
                    table.ForeignKey(
                        name: "fk_purchases_players_player_id",
                        column: x => x.player_id,
                        principalSchema: "liveforge",
                        principalTable: "players",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "store_offers",
                schema: "liveforge",
                columns: table => new
                {
                    sku = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    item_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    price_currency = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    price_amount = table.Column<long>(type: "bigint", nullable: false),
                    max_owned = table.Column<int>(type: "integer", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_store_offers", x => x.sku);
                    table.CheckConstraint("ck_store_offers_price_positive", "price_amount > 0");
                    table.CheckConstraint("ck_store_offers_quantity_positive", "quantity > 0");
                });

            migrationBuilder.CreateTable(
                name: "wallets",
                schema: "liveforge",
                columns: table => new
                {
                    player_id = table.Column<Guid>(type: "uuid", nullable: false),
                    currency = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    balance = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_wallets", x => new { x.player_id, x.currency });
                    table.CheckConstraint("ck_wallets_balance_non_negative", "balance >= 0");
                    table.ForeignKey(
                        name: "fk_wallets_players_player_id",
                        column: x => x.player_id,
                        principalSchema: "liveforge",
                        principalTable: "players",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                schema: "liveforge",
                table: "store_offers",
                columns: new[] { "sku", "is_active", "item_key", "max_owned", "name", "price_amount", "price_currency", "quantity" },
                values: new object[,]
                {
                    { "revive-pack-3", true, "revive-token", null, "3 revive tokens", 150L, "Coins", 3 },
                    { "skin-neon-runner", true, "skin-neon-runner", 1, "Neon Runner skin", 800L, "Coins", 1 },
                    { "xp-booster-1h", true, "xp-booster-1h", null, "XP booster (1 hour)", 300L, "Coins", 1 }
                });

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_player_id_sequence",
                schema: "liveforge",
                table: "ledger_entries",
                columns: new[] { "player_id", "sequence" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_reference_id",
                schema: "liveforge",
                table: "ledger_entries",
                column: "reference_id");

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_sequence",
                schema: "liveforge",
                table: "ledger_entries",
                column: "sequence",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_purchases_player_id_idempotency_key",
                schema: "liveforge",
                table: "purchases",
                columns: new[] { "player_id", "idempotency_key" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "inventory_items",
                schema: "liveforge");

            migrationBuilder.DropTable(
                name: "ledger_entries",
                schema: "liveforge");

            migrationBuilder.DropTable(
                name: "purchases",
                schema: "liveforge");

            migrationBuilder.DropTable(
                name: "store_offers",
                schema: "liveforge");

            migrationBuilder.DropTable(
                name: "wallets",
                schema: "liveforge");
        }
    }
}
