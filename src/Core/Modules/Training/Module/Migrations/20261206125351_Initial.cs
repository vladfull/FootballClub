using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FootballClub.Core.Modules.Training.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "training");

            migrationBuilder.CreateTable(
                name: "import_batches",
                schema: "training",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    source = table.Column<string>(type: "text", nullable: false),
                    file_object_key = table.Column<string>(type: "text", nullable: true),
                    imported_by = table.Column<Guid>(type: "uuid", nullable: false),
                    imported_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    rows_total = table.Column<int>(type: "integer", nullable: false),
                    rows_ok = table.Column<int>(type: "integer", nullable: false),
                    rows_failed = table.Column<int>(type: "integer", nullable: false),
                    errors = table.Column<string>(type: "jsonb", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_import_batches", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "load_flags",
                schema: "training",
                columns: table => new
                {
                    player_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    acute_load = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    chronic_load = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    acwr = table.Column<decimal>(type: "numeric(8,3)", precision: 8, scale: 3, nullable: true),
                    flag = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_load_flags", x => new { x.player_id, x.date });
                });

            migrationBuilder.CreateTable(
                name: "load_metrics",
                schema: "training",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    player_id = table.Column<Guid>(type: "uuid", nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: true),
                    match_id = table.Column<Guid>(type: "uuid", nullable: true),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    session_type = table.Column<string>(type: "text", nullable: false),
                    duration_min = table.Column<int>(type: "integer", nullable: false),
                    total_distance_m = table.Column<int>(type: "integer", nullable: false),
                    hsr_distance_m = table.Column<int>(type: "integer", nullable: false),
                    sprint_count = table.Column<int>(type: "integer", nullable: false),
                    accelerations = table.Column<int>(type: "integer", nullable: false),
                    player_load = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    rpe = table.Column<decimal>(type: "numeric(4,1)", precision: 4, scale: 1, nullable: true),
                    session_load = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    source = table.Column<string>(type: "text", nullable: false),
                    import_batch_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_load_metrics", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "microcycles",
                schema: "training",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    team_id = table.Column<Guid>(type: "uuid", nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: false),
                    goal = table.Column<string>(type: "text", nullable: true),
                    template_of = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_microcycles", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "sessions",
                schema: "training",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    microcycle_id = table.Column<Guid>(type: "uuid", nullable: true),
                    team_id = table.Column<Guid>(type: "uuid", nullable: false),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    duration_min = table.Column<int>(type: "integer", nullable: false),
                    type = table.Column<string>(type: "text", nullable: false),
                    planned_load = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    cancel_reason = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sessions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "settings",
                schema: "training",
                columns: table => new
                {
                    key = table.Column<string>(type: "text", nullable: false),
                    value = table.Column<string>(type: "text", nullable: false),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_settings", x => x.key);
                });

            migrationBuilder.CreateTable(
                name: "exercises",
                schema: "training",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    duration_min = table.Column<int>(type: "integer", nullable: false),
                    intensity = table.Column<int>(type: "integer", nullable: false),
                    planned_load = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_exercises", x => x.id);
                    table.ForeignKey(
                        name: "FK_exercises_sessions_session_id",
                        column: x => x.session_id,
                        principalSchema: "training",
                        principalTable: "sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "session_participants",
                schema: "training",
                columns: table => new
                {
                    session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    player_id = table.Column<Guid>(type: "uuid", nullable: false),
                    participation = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_session_participants", x => new { x.session_id, x.player_id });
                    table.ForeignKey(
                        name: "FK_session_participants_sessions_session_id",
                        column: x => x.session_id,
                        principalSchema: "training",
                        principalTable: "sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_exercises_session_id",
                schema: "training",
                table: "exercises",
                column: "session_id");

            migrationBuilder.CreateIndex(
                name: "IX_import_batches_imported_at",
                schema: "training",
                table: "import_batches",
                column: "imported_at");

            migrationBuilder.CreateIndex(
                name: "IX_load_flags_date",
                schema: "training",
                table: "load_flags",
                column: "date");

            migrationBuilder.CreateIndex(
                name: "IX_load_metrics_player_id_date_session_type_source",
                schema: "training",
                table: "load_metrics",
                columns: new[] { "player_id", "date", "session_type", "source" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_load_metrics_session_id",
                schema: "training",
                table: "load_metrics",
                column: "session_id");

            migrationBuilder.CreateIndex(
                name: "IX_microcycles_team_id_start_date",
                schema: "training",
                table: "microcycles",
                columns: new[] { "team_id", "start_date" });

            migrationBuilder.CreateIndex(
                name: "IX_session_participants_player_id",
                schema: "training",
                table: "session_participants",
                column: "player_id");

            migrationBuilder.CreateIndex(
                name: "IX_sessions_microcycle_id",
                schema: "training",
                table: "sessions",
                column: "microcycle_id");

            migrationBuilder.CreateIndex(
                name: "IX_sessions_team_id_starts_at",
                schema: "training",
                table: "sessions",
                columns: new[] { "team_id", "starts_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "exercises",
                schema: "training");

            migrationBuilder.DropTable(
                name: "import_batches",
                schema: "training");

            migrationBuilder.DropTable(
                name: "load_flags",
                schema: "training");

            migrationBuilder.DropTable(
                name: "load_metrics",
                schema: "training");

            migrationBuilder.DropTable(
                name: "microcycles",
                schema: "training");

            migrationBuilder.DropTable(
                name: "session_participants",
                schema: "training");

            migrationBuilder.DropTable(
                name: "settings",
                schema: "training");

            migrationBuilder.DropTable(
                name: "sessions",
                schema: "training");
        }
    }
}
