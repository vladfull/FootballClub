using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FootballClub.Core.Modules.Team.Migrations
{
    /// <inheritdoc />
    public partial class ExternalIds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "player_external_ids",
                schema: "team",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    player_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    external_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_player_external_ids", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_player_external_ids_player_id_provider",
                schema: "team",
                table: "player_external_ids",
                columns: new[] { "player_id", "provider" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_player_external_ids_provider_external_id",
                schema: "team",
                table: "player_external_ids",
                columns: new[] { "provider", "external_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "player_external_ids",
                schema: "team");
        }
    }
}
