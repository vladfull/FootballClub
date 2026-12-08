using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace FootballClub.Core.Modules.Contracts.Migrations
{
    /// <inheritdoc />
    public partial class Transfers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "required_documents",
                schema: "contracts",
                columns: table => new
                {
                    stage = table.Column<string>(type: "text", nullable: false),
                    doc_type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    mandatory = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_required_documents", x => new { x.stage, x.doc_type });
                });

            migrationBuilder.CreateTable(
                name: "transfer_windows",
                schema: "contracts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    opens_at = table.Column<DateOnly>(type: "date", nullable: false),
                    closes_at = table.Column<DateOnly>(type: "date", nullable: false),
                    registration_deadline = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_transfer_windows", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "transfers",
                schema: "contracts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    direction = table.Column<string>(type: "text", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    player_id = table.Column<Guid>(type: "uuid", nullable: true),
                    candidate_id = table.Column<Guid>(type: "uuid", nullable: true),
                    counterparty_club = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    fee = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    window_id = table.Column<Guid>(type: "uuid", nullable: false),
                    responsible_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cancel_reason = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_transfers", x => x.id);
                    table.ForeignKey(
                        name: "FK_transfers_transfer_windows_window_id",
                        column: x => x.window_id,
                        principalSchema: "contracts",
                        principalTable: "transfer_windows",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "transfer_documents",
                schema: "contracts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    transfer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    doc_type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    file_name = table.Column<string>(type: "text", nullable: false),
                    content_type = table.Column<string>(type: "text", nullable: false),
                    size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    object_key = table.Column<string>(type: "text", nullable: false),
                    uploaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    uploaded_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_transfer_documents", x => x.id);
                    table.ForeignKey(
                        name: "FK_transfer_documents_transfers_transfer_id",
                        column: x => x.transfer_id,
                        principalSchema: "contracts",
                        principalTable: "transfers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                schema: "contracts",
                table: "required_documents",
                columns: new[] { "doc_type", "stage", "mandatory" },
                values: new object[,]
                {
                    { "FederationConfirmation", "Registered", true },
                    { "MedicalCertificate", "Signed", true },
                    { "SignedContract", "Signed", true },
                    { "TransferAgreement", "Signed", true },
                    { "PassportCopy", "SubmittedForRegistration", true },
                    { "RegistrationForm", "SubmittedForRegistration", true },
                    { "AgentAgreement", "TermsAgreed", false },
                    { "TermSheet", "TermsAgreed", true }
                });

            migrationBuilder.CreateIndex(
                name: "IX_transfer_documents_transfer_id",
                schema: "contracts",
                table: "transfer_documents",
                column: "transfer_id");

            migrationBuilder.CreateIndex(
                name: "IX_transfers_status",
                schema: "contracts",
                table: "transfers",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "IX_transfers_window_id",
                schema: "contracts",
                table: "transfers",
                column: "window_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "required_documents",
                schema: "contracts");

            migrationBuilder.DropTable(
                name: "transfer_documents",
                schema: "contracts");

            migrationBuilder.DropTable(
                name: "transfers",
                schema: "contracts");

            migrationBuilder.DropTable(
                name: "transfer_windows",
                schema: "contracts");
        }
    }
}
