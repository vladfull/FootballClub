using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FootballClub.Core.Modules.Finance.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "finance");

            migrationBuilder.CreateTable(
                name: "accruals",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    contract_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_type = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    period = table.Column<DateOnly>(type: "date", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    export_batch_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_accruals", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "export_batches",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    period = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    row_count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_export_batches", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "revenue_entries",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reference = table.Column<Guid>(type: "uuid", nullable: false),
                    match_id = table.Column<Guid>(type: "uuid", nullable: true),
                    amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    posted_on = table.Column<DateOnly>(type: "date", nullable: false),
                    export_batch_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_revenue_entries", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_accruals_contract_id_period",
                schema: "finance",
                table: "accruals",
                columns: new[] { "contract_id", "period" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_accruals_period_export_batch_id",
                schema: "finance",
                table: "accruals",
                columns: new[] { "period", "export_batch_id" });

            migrationBuilder.CreateIndex(
                name: "IX_export_batches_period",
                schema: "finance",
                table: "export_batches",
                column: "period");

            migrationBuilder.CreateIndex(
                name: "IX_revenue_entries_posted_on_export_batch_id",
                schema: "finance",
                table: "revenue_entries",
                columns: new[] { "posted_on", "export_batch_id" });

            migrationBuilder.CreateIndex(
                name: "IX_revenue_entries_source_event_id",
                schema: "finance",
                table: "revenue_entries",
                column: "source_event_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "accruals",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "export_batches",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "revenue_entries",
                schema: "finance");
        }
    }
}
