using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FootballClub.Ticketing.Migrations
{
    /// <inheritdoc />
    public partial class EntryScans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "entry_scans",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    ticket_id = table.Column<Guid>(type: "uuid", nullable: true),
                    sale_event_id = table.Column<Guid>(type: "uuid", nullable: true),
                    gate = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    result = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reason = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    scanned_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_entry_scans", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_entry_scans_sale_event_id_result",
                table: "entry_scans",
                columns: new[] { "sale_event_id", "result" });

            migrationBuilder.CreateIndex(
                name: "IX_entry_scans_ticket_id",
                table: "entry_scans",
                column: "ticket_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "entry_scans");
        }
    }
}
