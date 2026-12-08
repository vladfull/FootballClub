using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FootballClub.Ticketing.Migrations
{
    /// <inheritdoc />
    public partial class Seasons : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "sale_event_id",
                table: "orders",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "season_ticket_product_id",
                table: "orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "season_ticket_products",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    season = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    price = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    valid_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    valid_to = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_season_ticket_products", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "season_tickets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    fan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    seat_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_season_tickets", x => x.id);
                    table.ForeignKey(
                        name: "FK_season_tickets_season_ticket_products_product_id",
                        column: x => x.product_id,
                        principalTable: "season_ticket_products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_season_tickets_seats_seat_id",
                        column: x => x.seat_id,
                        principalTable: "seats",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_orders_season_ticket_product_id",
                table: "orders",
                column: "season_ticket_product_id");

            migrationBuilder.CreateIndex(
                name: "IX_season_tickets_fan_id",
                table: "season_tickets",
                column: "fan_id");

            migrationBuilder.CreateIndex(
                name: "IX_season_tickets_order_id",
                table: "season_tickets",
                column: "order_id");

            migrationBuilder.CreateIndex(
                name: "IX_season_tickets_product_id",
                table: "season_tickets",
                column: "product_id");

            migrationBuilder.CreateIndex(
                name: "IX_season_tickets_seat_id_status",
                table: "season_tickets",
                columns: new[] { "seat_id", "status" });

            migrationBuilder.AddForeignKey(
                name: "FK_orders_season_ticket_products_season_ticket_product_id",
                table: "orders",
                column: "season_ticket_product_id",
                principalTable: "season_ticket_products",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_orders_season_ticket_products_season_ticket_product_id",
                table: "orders");

            migrationBuilder.DropTable(
                name: "season_tickets");

            migrationBuilder.DropTable(
                name: "season_ticket_products");

            migrationBuilder.DropIndex(
                name: "IX_orders_season_ticket_product_id",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "season_ticket_product_id",
                table: "orders");

            migrationBuilder.AlterColumn<Guid>(
                name: "sale_event_id",
                table: "orders",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
