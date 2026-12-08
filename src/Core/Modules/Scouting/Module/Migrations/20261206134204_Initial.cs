using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace FootballClub.Core.Modules.Scouting.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "scouting");

            migrationBuilder.CreateTable(
                name: "candidates",
                schema: "scouting",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    first_name = table.Column<string>(type: "text", nullable: false),
                    last_name = table.Column<string>(type: "text", nullable: false),
                    birth_date = table.Column<DateOnly>(type: "date", nullable: false),
                    nationalities = table.Column<string[]>(type: "text[]", nullable: false),
                    current_club = table.Column<string>(type: "text", nullable: true),
                    positions = table.Column<string[]>(type: "text[]", nullable: false),
                    agent_contact = table.Column<string>(type: "text", nullable: true),
                    market_value_estimate = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: true),
                    converted_player_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_candidates", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "rating_criteria",
                schema: "scouting",
                columns: table => new
                {
                    key = table.Column<string>(type: "text", nullable: false),
                    name_uk = table.Column<string>(type: "text", nullable: false),
                    name_en = table.Column<string>(type: "text", nullable: false),
                    position_group = table.Column<string>(type: "text", nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rating_criteria", x => x.key);
                });

            migrationBuilder.CreateTable(
                name: "scout_reports",
                schema: "scouting",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    candidate_id = table.Column<Guid>(type: "uuid", nullable: false),
                    scout_id = table.Column<Guid>(type: "uuid", nullable: false),
                    match_observed = table.Column<string>(type: "text", nullable: false),
                    observed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ratings = table.Column<string>(type: "jsonb", nullable: false),
                    overall_rating = table.Column<int>(type: "integer", nullable: false),
                    potential_rating = table.Column<int>(type: "integer", nullable: false),
                    recommendation = table.Column<string>(type: "text", nullable: false),
                    comment = table.Column<string>(type: "text", nullable: true),
                    video_links = table.Column<string[]>(type: "text[]", nullable: false),
                    client_generated_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_offline = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_scout_reports", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "shortlists",
                schema: "scouting",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    position = table.Column<string>(type: "text", nullable: false),
                    season = table.Column<string>(type: "text", nullable: false),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shortlists", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "shortlist_items",
                schema: "scouting",
                columns: table => new
                {
                    shortlist_id = table.Column<Guid>(type: "uuid", nullable: false),
                    candidate_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rank = table.Column<int>(type: "integer", nullable: false),
                    note = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shortlist_items", x => new { x.shortlist_id, x.candidate_id });
                    table.ForeignKey(
                        name: "FK_shortlist_items_shortlists_shortlist_id",
                        column: x => x.shortlist_id,
                        principalSchema: "scouting",
                        principalTable: "shortlists",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                schema: "scouting",
                table: "rating_criteria",
                columns: new[] { "key", "active", "name_en", "name_uk", "position_group" },
                values: new object[,]
                {
                    { "aerial", true, "Aerial ability", "Гра головою", "DEF" },
                    { "ball_control", true, "Ball control", "Контроль м'яча", "MID" },
                    { "decision_making", true, "Decision making", "Прийняття рішень", null },
                    { "distribution", true, "Distribution", "Розіграш від воріт", "GK" },
                    { "finishing", true, "Finishing", "Завершення атак", "FWD" },
                    { "handling", true, "Handling", "Робота з м'ячем руками", "GK" },
                    { "marking", true, "Marking", "Опіка", "DEF" },
                    { "mentality", true, "Mentality", "Менталітет", null },
                    { "movement", true, "Off-the-ball movement", "Рух без м'яча", "FWD" },
                    { "pace", true, "Pace", "Швидкість", null },
                    { "passing", true, "Passing", "Передачі", null },
                    { "physical", true, "Physical", "Фізичні дані", null },
                    { "reflexes", true, "Reflexes", "Реакція", "GK" },
                    { "stamina", true, "Stamina", "Витривалість", "MID" },
                    { "tackling", true, "Tackling", "Відбір м'яча", "DEF" },
                    { "technique", true, "Technique", "Техніка", null },
                    { "vision", true, "Vision", "Бачення поля", null }
                });

            migrationBuilder.CreateIndex(
                name: "IX_candidates_last_name_birth_date",
                schema: "scouting",
                table: "candidates",
                columns: new[] { "last_name", "birth_date" });

            migrationBuilder.CreateIndex(
                name: "IX_scout_reports_candidate_id",
                schema: "scouting",
                table: "scout_reports",
                column: "candidate_id");

            migrationBuilder.CreateIndex(
                name: "IX_scout_reports_client_generated_id",
                schema: "scouting",
                table: "scout_reports",
                column: "client_generated_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_shortlist_items_candidate_id",
                schema: "scouting",
                table: "shortlist_items",
                column: "candidate_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "candidates",
                schema: "scouting");

            migrationBuilder.DropTable(
                name: "rating_criteria",
                schema: "scouting");

            migrationBuilder.DropTable(
                name: "scout_reports",
                schema: "scouting");

            migrationBuilder.DropTable(
                name: "shortlist_items",
                schema: "scouting");

            migrationBuilder.DropTable(
                name: "shortlists",
                schema: "scouting");
        }
    }
}
