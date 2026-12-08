using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FootballClub.Core.Modules.Medical.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "medical");

            migrationBuilder.CreateTable(
                name: "clearance_statuses",
                schema: "medical",
                columns: table => new
                {
                    player_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    reason_public = table.Column<string>(type: "text", nullable: true),
                    restrictions = table.Column<string>(type: "text", nullable: true),
                    expected_return_date = table.Column<DateOnly>(type: "date", nullable: true),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    changed_by = table.Column<Guid>(type: "uuid", nullable: false),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    case_id = table.Column<Guid>(type: "uuid", nullable: true),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_clearance_statuses", x => x.player_id);
                });

            migrationBuilder.CreateTable(
                name: "medical_cards",
                schema: "medical",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    player_id = table.Column<Guid>(type: "uuid", nullable: false),
                    blood_type = table.Column<string>(type: "text", nullable: true),
                    allergies = table.Column<string>(type: "text", nullable: true),
                    chronic_conditions = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_medical_cards", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "medical_cases",
                schema: "medical",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    player_id = table.Column<Guid>(type: "uuid", nullable: false),
                    opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    case_type = table.Column<string>(type: "text", nullable: false),
                    body_area = table.Column<string>(type: "text", nullable: true),
                    severity = table.Column<string>(type: "text", nullable: false),
                    diagnosis = table.Column<string>(type: "text", nullable: false),
                    mechanism = table.Column<string>(type: "text", nullable: true),
                    expected_return_date = table.Column<DateOnly>(type: "date", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_medical_cases", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "medical_records",
                schema: "medical",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    player_id = table.Column<Guid>(type: "uuid", nullable: false),
                    case_id = table.Column<Guid>(type: "uuid", nullable: true),
                    record_type = table.Column<string>(type: "text", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    author_id = table.Column<Guid>(type: "uuid", nullable: false),
                    clinical_notes = table.Column<string>(type: "text", nullable: false),
                    attachment_keys = table.Column<string[]>(type: "text[]", nullable: false),
                    voided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    voided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    void_reason = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_medical_records", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "scheduled_checkups",
                schema: "medical",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    player_id = table.Column<Guid>(type: "uuid", nullable: false),
                    case_id = table.Column<Guid>(type: "uuid", nullable: true),
                    due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    done_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_scheduled_checkups", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_medical_cards_player_id",
                schema: "medical",
                table: "medical_cards",
                column: "player_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_medical_cases_player_id_status",
                schema: "medical",
                table: "medical_cases",
                columns: new[] { "player_id", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_medical_records_case_id",
                schema: "medical",
                table: "medical_records",
                column: "case_id");

            migrationBuilder.CreateIndex(
                name: "IX_medical_records_player_id_recorded_at",
                schema: "medical",
                table: "medical_records",
                columns: new[] { "player_id", "recorded_at" });

            migrationBuilder.CreateIndex(
                name: "IX_scheduled_checkups_due_at",
                schema: "medical",
                table: "scheduled_checkups",
                column: "due_at");

            migrationBuilder.CreateIndex(
                name: "IX_scheduled_checkups_player_id",
                schema: "medical",
                table: "scheduled_checkups",
                column: "player_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "clearance_statuses",
                schema: "medical");

            migrationBuilder.DropTable(
                name: "medical_cards",
                schema: "medical");

            migrationBuilder.DropTable(
                name: "medical_cases",
                schema: "medical");

            migrationBuilder.DropTable(
                name: "medical_records",
                schema: "medical");

            migrationBuilder.DropTable(
                name: "scheduled_checkups",
                schema: "medical");
        }
    }
}
