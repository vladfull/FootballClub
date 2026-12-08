using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FootballClub.Core.Modules.Team.Migrations
{
    /// <inheritdoc />
    public partial class MatchSquads : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "match_squads",
                schema: "team",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    match_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    submitted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_match_squads", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "match_squad_players",
                schema: "team",
                columns: table => new
                {
                    squad_id = table.Column<Guid>(type: "uuid", nullable: false),
                    player_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_match_squad_players", x => new { x.squad_id, x.player_id });
                    table.ForeignKey(
                        name: "FK_match_squad_players_match_squads_squad_id",
                        column: x => x.squad_id,
                        principalSchema: "team",
                        principalTable: "match_squads",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_match_squad_players_player_id",
                schema: "team",
                table: "match_squad_players",
                column: "player_id");

            migrationBuilder.CreateIndex(
                name: "IX_match_squads_match_id",
                schema: "team",
                table: "match_squads",
                column: "match_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "match_squad_players",
                schema: "team");

            migrationBuilder.DropTable(
                name: "match_squads",
                schema: "team");
        }
    }
}
