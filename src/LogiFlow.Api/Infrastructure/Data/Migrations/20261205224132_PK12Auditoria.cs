using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogiFlow.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class PK12Auditoria : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "privacy_case",
                schema: "audit",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: true),
                    protocol = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    case_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    subject_ref = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    subject_hint = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    channel = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    due_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    legal_hold = table.Column<bool>(type: "boolean", nullable: false),
                    reviewer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    proposer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    proposer_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    proposal = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    approver_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approver_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    protected_notes = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_privacy_case", x => x.id);
                    table.UniqueConstraint("ak_privacy_case_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_privacy_case_status", "status IN ('received','verified','in-analysis','approved','denied','executed','responded','closed')");
                    table.CheckConstraint("ck_privacy_case_type", "case_type IN ('access','correction','portability','block','elimination')");
                    table.ForeignKey(
                        name: "fk_privacy_case_client_tenant_id_client_id",
                        columns: x => new { x.tenant_id, x.client_id },
                        principalSchema: "org",
                        principalTable: "client",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_privacy_case_membership_approver",
                        columns: x => new { x.tenant_id, x.approver_id },
                        principalSchema: "iam",
                        principalTable: "membership",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_privacy_case_membership_proposer",
                        columns: x => new { x.tenant_id, x.proposer_id },
                        principalSchema: "iam",
                        principalTable: "membership",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_privacy_case_membership_reviewer",
                        columns: x => new { x.tenant_id, x.reviewer_id },
                        principalSchema: "iam",
                        principalTable: "membership",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_privacy_case_tenant_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "org",
                        principalTable: "tenant",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "legal_hold",
                schema: "audit",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: true),
                    case_id = table.Column<Guid>(type: "uuid", nullable: true),
                    category = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    placed_by = table.Column<Guid>(type: "uuid", nullable: false),
                    placed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    released_by = table.Column<Guid>(type: "uuid", nullable: true),
                    released_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    release_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_legal_hold", x => x.id);
                    table.ForeignKey(
                        name: "fk_legal_hold_client_tenant_id_client_id",
                        columns: x => new { x.tenant_id, x.client_id },
                        principalSchema: "org",
                        principalTable: "client",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_legal_hold_privacy_case_tenant_id_case_id",
                        columns: x => new { x.tenant_id, x.case_id },
                        principalSchema: "audit",
                        principalTable: "privacy_case",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_legal_hold_tenant_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "org",
                        principalTable: "tenant",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "privacy_action",
                schema: "audit",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: true),
                    case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    action = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    from_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    to_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    evidence_ref = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    evidence_hint = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    resolution = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_privacy_action", x => x.id);
                    table.ForeignKey(
                        name: "fk_privacy_action_membership_tenant_id_actor_id",
                        columns: x => new { x.tenant_id, x.actor_id },
                        principalSchema: "iam",
                        principalTable: "membership",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_privacy_action_privacy_case_tenant_id_case_id",
                        columns: x => new { x.tenant_id, x.case_id },
                        principalSchema: "audit",
                        principalTable: "privacy_case",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_entry_tenant_id_action_occurred_at",
                schema: "audit",
                table: "entry",
                columns: new[] { "tenant_id", "action", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_entry_tenant_id_branch_id_occurred_at",
                schema: "audit",
                table: "entry",
                columns: new[] { "tenant_id", "branch_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_entry_tenant_id_correlation_id",
                schema: "audit",
                table: "entry",
                columns: new[] { "tenant_id", "correlation_id" });

            migrationBuilder.CreateIndex(
                name: "ix_legal_hold_tenant_id_active_client_id",
                schema: "audit",
                table: "legal_hold",
                columns: new[] { "tenant_id", "active", "client_id" });

            migrationBuilder.CreateIndex(
                name: "ix_legal_hold_tenant_id_case_id",
                schema: "audit",
                table: "legal_hold",
                columns: new[] { "tenant_id", "case_id" });

            migrationBuilder.CreateIndex(
                name: "ix_legal_hold_tenant_id_client_id",
                schema: "audit",
                table: "legal_hold",
                columns: new[] { "tenant_id", "client_id" });

            migrationBuilder.CreateIndex(
                name: "ix_privacy_action_tenant_id_actor_id",
                schema: "audit",
                table: "privacy_action",
                columns: new[] { "tenant_id", "actor_id" });

            migrationBuilder.CreateIndex(
                name: "ix_privacy_action_tenant_id_case_id_occurred_at",
                schema: "audit",
                table: "privacy_action",
                columns: new[] { "tenant_id", "case_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_privacy_case_tenant_id_approver_id",
                schema: "audit",
                table: "privacy_case",
                columns: new[] { "tenant_id", "approver_id" });

            migrationBuilder.CreateIndex(
                name: "ix_privacy_case_tenant_id_client_id_received_at",
                schema: "audit",
                table: "privacy_case",
                columns: new[] { "tenant_id", "client_id", "received_at" });

            migrationBuilder.CreateIndex(
                name: "ix_privacy_case_tenant_id_proposer_id",
                schema: "audit",
                table: "privacy_case",
                columns: new[] { "tenant_id", "proposer_id" });

            migrationBuilder.CreateIndex(
                name: "ix_privacy_case_tenant_id_protocol",
                schema: "audit",
                table: "privacy_case",
                columns: new[] { "tenant_id", "protocol" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_privacy_case_tenant_id_reviewer_id",
                schema: "audit",
                table: "privacy_case",
                columns: new[] { "tenant_id", "reviewer_id" });

            migrationBuilder.CreateIndex(
                name: "ix_privacy_case_tenant_id_status_due_date",
                schema: "audit",
                table: "privacy_case",
                columns: new[] { "tenant_id", "status", "due_date" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "legal_hold",
                schema: "audit");

            migrationBuilder.DropTable(
                name: "privacy_action",
                schema: "audit");

            migrationBuilder.DropTable(
                name: "privacy_case",
                schema: "audit");

            migrationBuilder.DropIndex(
                name: "ix_entry_tenant_id_action_occurred_at",
                schema: "audit",
                table: "entry");

            migrationBuilder.DropIndex(
                name: "ix_entry_tenant_id_branch_id_occurred_at",
                schema: "audit",
                table: "entry");

            migrationBuilder.DropIndex(
                name: "ix_entry_tenant_id_correlation_id",
                schema: "audit",
                table: "entry");
        }
    }
}
