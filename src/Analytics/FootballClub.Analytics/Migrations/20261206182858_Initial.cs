using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FootballClub.Analytics.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "messaging");

            migrationBuilder.CreateTable(
                name: "attendance_by_match",
                columns: table => new
                {
                    MatchId = table.Column<Guid>(type: "uuid", nullable: false),
                    SectorCode = table.Column<string>(type: "text", nullable: false),
                    Scanned = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_attendance_by_match", x => new { x.MatchId, x.SectorCode });
                });

            migrationBuilder.CreateTable(
                name: "clearance_history",
                columns: table => new
                {
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    PlayerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_clearance_history", x => x.EventId);
                });

            migrationBuilder.CreateTable(
                name: "contract_accruals",
                columns: table => new
                {
                    ContractId = table.Column<Guid>(type: "uuid", nullable: false),
                    Period = table.Column<DateOnly>(type: "date", nullable: false),
                    PartyType = table.Column<string>(type: "text", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_contract_accruals", x => new { x.ContractId, x.Period });
                });

            migrationBuilder.CreateTable(
                name: "contract_costs_monthly",
                columns: table => new
                {
                    Period = table.Column<DateOnly>(type: "date", nullable: false),
                    PartyType = table.Column<string>(type: "text", nullable: false),
                    Currency = table.Column<string>(type: "text", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Contracts = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_contract_costs_monthly", x => new { x.Period, x.PartyType, x.Currency });
                });

            migrationBuilder.CreateTable(
                name: "entry_scans",
                columns: table => new
                {
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    MatchId = table.Column<Guid>(type: "uuid", nullable: false),
                    SectorCode = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_entry_scans", x => x.EventId);
                });

            migrationBuilder.CreateTable(
                name: "inbox_messages",
                schema: "messaging",
                columns: table => new
                {
                    message_id = table.Column<Guid>(type: "uuid", nullable: false),
                    consumer = table.Column<string>(type: "text", nullable: false),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inbox_messages", x => new { x.message_id, x.consumer });
                });

            migrationBuilder.CreateTable(
                name: "injury_days_by_player_season",
                columns: table => new
                {
                    PlayerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Season = table.Column<string>(type: "text", nullable: false),
                    Days = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_injury_days_by_player_season", x => new { x.PlayerId, x.Season });
                });

            migrationBuilder.CreateTable(
                name: "matches",
                columns: table => new
                {
                    MatchId = table.Column<Guid>(type: "uuid", nullable: false),
                    Competition = table.Column<string>(type: "text", nullable: false),
                    Opponent = table.Column<string>(type: "text", nullable: false),
                    KickoffAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Venue = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_matches", x => x.MatchId);
                });

            migrationBuilder.CreateTable(
                name: "membership_stats",
                columns: table => new
                {
                    FanId = table.Column<Guid>(type: "uuid", nullable: false),
                    Tier = table.Column<string>(type: "text", nullable: false),
                    Active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_membership_stats", x => x.FanId);
                });

            migrationBuilder.CreateTable(
                name: "outbox_messages",
                schema: "messaging",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "text", nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    last_error = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_outbox_messages", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "player_state",
                columns: table => new
                {
                    PlayerId = table.Column<Guid>(type: "uuid", nullable: false),
                    TeamId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    Active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_player_state", x => x.PlayerId);
                });

            migrationBuilder.CreateTable(
                name: "received_pings",
                columns: table => new
                {
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    Message = table.Column<string>(type: "text", nullable: false),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_received_pings", x => x.EventId);
                });

            migrationBuilder.CreateTable(
                name: "sold_tickets",
                columns: table => new
                {
                    TicketId = table.Column<Guid>(type: "uuid", nullable: false),
                    MatchId = table.Column<Guid>(type: "uuid", nullable: false),
                    SectorCode = table.Column<string>(type: "text", nullable: false),
                    Price = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Refunded = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sold_tickets", x => x.TicketId);
                });

            migrationBuilder.CreateTable(
                name: "squad_readiness_daily",
                columns: table => new
                {
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    TeamId = table.Column<Guid>(type: "uuid", nullable: false),
                    Cleared = table.Column<int>(type: "integer", nullable: false),
                    Limited = table.Column<int>(type: "integer", nullable: false),
                    Individual = table.Column<int>(type: "integer", nullable: false),
                    NotCleared = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_squad_readiness_daily", x => new { x.Date, x.TeamId });
                });

            migrationBuilder.CreateTable(
                name: "ticket_sales_by_match_sector",
                columns: table => new
                {
                    MatchId = table.Column<Guid>(type: "uuid", nullable: false),
                    SectorCode = table.Column<string>(type: "text", nullable: false),
                    Tickets = table.Column<int>(type: "integer", nullable: false),
                    Revenue = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ticket_sales_by_match_sector", x => new { x.MatchId, x.SectorCode });
                });

            migrationBuilder.CreateIndex(
                name: "IX_clearance_history_PlayerId_At",
                table: "clearance_history",
                columns: new[] { "PlayerId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_entry_scans_MatchId",
                table: "entry_scans",
                column: "MatchId");

            migrationBuilder.CreateIndex(
                name: "IX_matches_KickoffAt",
                table: "matches",
                column: "KickoffAt");

            migrationBuilder.CreateIndex(
                name: "IX_outbox_messages_occurred_at",
                schema: "messaging",
                table: "outbox_messages",
                column: "occurred_at",
                filter: "processed_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_player_state_TeamId",
                table: "player_state",
                column: "TeamId");

            migrationBuilder.CreateIndex(
                name: "IX_sold_tickets_MatchId",
                table: "sold_tickets",
                column: "MatchId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "attendance_by_match");

            migrationBuilder.DropTable(
                name: "clearance_history");

            migrationBuilder.DropTable(
                name: "contract_accruals");

            migrationBuilder.DropTable(
                name: "contract_costs_monthly");

            migrationBuilder.DropTable(
                name: "entry_scans");

            migrationBuilder.DropTable(
                name: "inbox_messages",
                schema: "messaging");

            migrationBuilder.DropTable(
                name: "injury_days_by_player_season");

            migrationBuilder.DropTable(
                name: "matches");

            migrationBuilder.DropTable(
                name: "membership_stats");

            migrationBuilder.DropTable(
                name: "outbox_messages",
                schema: "messaging");

            migrationBuilder.DropTable(
                name: "player_state");

            migrationBuilder.DropTable(
                name: "received_pings");

            migrationBuilder.DropTable(
                name: "sold_tickets");

            migrationBuilder.DropTable(
                name: "squad_readiness_daily");

            migrationBuilder.DropTable(
                name: "ticket_sales_by_match_sector");
        }
    }
}
