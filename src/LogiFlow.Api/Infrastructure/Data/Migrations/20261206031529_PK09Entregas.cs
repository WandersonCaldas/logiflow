using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogiFlow.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class PK09Entregas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "address_correction",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shipment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    incident_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    requester_id = table.Column<Guid>(type: "uuid", nullable: false),
                    channel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    approver_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    decision_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reprice_acknowledged = table.Column<bool>(type: "boolean", nullable: false),
                    contact_keys = table.Column<List<string>>(type: "text[]", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    old_address = table.Column<string>(type: "jsonb", nullable: false),
                    proposed_address = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_address_correction", x => x.id);
                    table.UniqueConstraint("ak_address_correction_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_address_correction_channel", "channel IN ('admin','client')");
                    table.CheckConstraint("ck_address_correction_decision", "(status = 'pending') = (decided_at IS NULL) AND (status = 'pending' OR (approver_id IS NOT NULL AND decision_reason IS NOT NULL))");
                    table.CheckConstraint("ck_address_correction_status", "status IN ('pending','approved','rejected')");
                    table.ForeignKey(
                        name: "fk_address_correction_membership_tenant_id_approver_id",
                        columns: x => new { x.tenant_id, x.approver_id },
                        principalSchema: "iam",
                        principalTable: "membership",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_address_correction_membership_tenant_id_requester_id",
                        columns: x => new { x.tenant_id, x.requester_id },
                        principalSchema: "iam",
                        principalTable: "membership",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_address_correction_shipment_tenant_id_client_id_shipment_id",
                        columns: x => new { x.tenant_id, x.client_id, x.shipment_id },
                        principalSchema: "ops",
                        principalTable: "shipment",
                        principalColumns: new[] { "tenant_id", "client_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "attempt_volume",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    attempt_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shipment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    volume_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stop_id = table.Column<Guid>(type: "uuid", nullable: true),
                    outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    movement_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reverses_attempt_volume_id = table.Column<Guid>(type: "uuid", nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_attempt_volume", x => x.id);
                    table.ForeignKey(
                        name: "fk_attempt_volume_attempt_volume_reverses_attempt_volume_id",
                        column: x => x.reverses_attempt_volume_id,
                        principalSchema: "ops",
                        principalTable: "attempt_volume",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_attempt_volume_movement_tenant_id_volume_id_movement_id",
                        columns: x => new { x.tenant_id, x.volume_id, x.movement_id },
                        principalSchema: "ops",
                        principalTable: "movement",
                        principalColumns: new[] { "tenant_id", "volume_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_attempt_volume_volume_tenant_id_shipment_id_volume_id",
                        columns: x => new { x.tenant_id, x.shipment_id, x.volume_id },
                        principalSchema: "ops",
                        principalTable: "volume",
                        principalColumns: new[] { "tenant_id", "shipment_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "delivery_attempt",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shipment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stop_id = table.Column<Guid>(type: "uuid", nullable: true),
                    manifest_id = table.Column<Guid>(type: "uuid", nullable: true),
                    courier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    attempt_no = table.Column<int>(type: "integer", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reason_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    reason_revision = table.Column<int>(type: "integer", nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    proof_id = table.Column<Guid>(type: "uuid", nullable: true),
                    evidence_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    reverses_id = table.Column<Guid>(type: "uuid", nullable: true),
                    direct = table.Column<bool>(type: "boolean", nullable: false),
                    direct_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    direct_depot_id = table.Column<Guid>(type: "uuid", nullable: true),
                    incident_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reverse_case_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_delivery_attempt", x => x.id);
                    table.UniqueConstraint("ak_delivery_attempt_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.UniqueConstraint("ak_delivery_attempt_tenant_id_shipment_id_id", x => new { x.tenant_id, x.shipment_id, x.id });
                    table.CheckConstraint("ck_delivery_attempt_direct", "NOT direct OR (direct_reason IS NOT NULL AND stop_id IS NULL)");
                    table.CheckConstraint("ck_delivery_attempt_outcome", "outcome IN ('success','failure','reversal')");
                    table.CheckConstraint("ck_delivery_attempt_proof", "outcome <> 'success' OR proof_id IS NOT NULL");
                    table.CheckConstraint("ck_delivery_attempt_reason", "outcome <> 'failure' OR reason_code IS NOT NULL");
                    table.CheckConstraint("ck_delivery_attempt_reversal", "(outcome = 'reversal') = (reverses_id IS NOT NULL)");
                    table.CheckConstraint("ck_delivery_attempt_values", "attempt_no > 0");
                    table.ForeignKey(
                        name: "fk_delivery_attempt_branch_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalSchema: "org",
                        principalTable: "branch",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_delivery_attempt_courier_tenant_id_courier_id",
                        columns: x => new { x.tenant_id, x.courier_id },
                        principalSchema: "org",
                        principalTable: "courier",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_delivery_attempt_depot_tenant_id_direct_depot_id",
                        columns: x => new { x.tenant_id, x.direct_depot_id },
                        principalSchema: "org",
                        principalTable: "depot",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_delivery_attempt_reverses",
                        columns: x => new { x.tenant_id, x.shipment_id, x.reverses_id },
                        principalSchema: "ops",
                        principalTable: "delivery_attempt",
                        principalColumns: new[] { "tenant_id", "shipment_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_delivery_attempt_shipment_tenant_id_client_id_shipment_id",
                        columns: x => new { x.tenant_id, x.client_id, x.shipment_id },
                        principalSchema: "ops",
                        principalTable: "shipment",
                        principalColumns: new[] { "tenant_id", "client_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_delivery_attempt_stop_tenant_id_stop_id",
                        columns: x => new { x.tenant_id, x.stop_id },
                        principalSchema: "ops",
                        principalTable: "stop",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "incident",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shipment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    reason_revision = table.Column<int>(type: "integer", nullable: false),
                    category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    public_label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    volume_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    volume_key = table.Column<string>(type: "text", nullable: false),
                    assignee_id = table.Column<Guid>(type: "uuid", nullable: true),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    severity = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    public_message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    evidence_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    resolution = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    source_attempt_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_incident", x => x.id);
                    table.UniqueConstraint("ak_incident_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.UniqueConstraint("ak_incident_tenant_id_shipment_id_id", x => new { x.tenant_id, x.shipment_id, x.id });
                    table.CheckConstraint("ck_incident_published", "(published_at IS NULL) = (public_message IS NULL)");
                    table.CheckConstraint("ck_incident_resolution", "status <> 'resolved' OR (resolution IS NOT NULL AND resolved_at IS NOT NULL)");
                    table.CheckConstraint("ck_incident_status", "status IN ('open','in-analysis','awaiting-client','resolved','reopened')");
                    table.CheckConstraint("ck_incident_volumes", "cardinality(volume_ids) > 0 AND severity >= 0");
                    table.ForeignKey(
                        name: "fk_incident_branch_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalSchema: "org",
                        principalTable: "branch",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_incident_delivery_attempt_tenant_id_shipment_id_source_atte",
                        columns: x => new { x.tenant_id, x.shipment_id, x.source_attempt_id },
                        principalSchema: "ops",
                        principalTable: "delivery_attempt",
                        principalColumns: new[] { "tenant_id", "shipment_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_incident_membership_tenant_id_assignee_id",
                        columns: x => new { x.tenant_id, x.assignee_id },
                        principalSchema: "iam",
                        principalTable: "membership",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_incident_shipment_tenant_id_client_id_shipment_id",
                        columns: x => new { x.tenant_id, x.client_id, x.shipment_id },
                        principalSchema: "ops",
                        principalTable: "shipment",
                        principalColumns: new[] { "tenant_id", "client_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "reverse_case",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shipment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    window_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    window_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    destination_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    destination_phone = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    destination_email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    channel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    requested_by = table.Column<Guid>(type: "uuid", nullable: false),
                    source_attempt_id = table.Column<Guid>(type: "uuid", nullable: true),
                    decision_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    decision_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    extra_charge = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    charge_id = table.Column<Guid>(type: "uuid", nullable: true),
                    attempts_granted = table.Column<int>(type: "integer", nullable: true),
                    loss_proposed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    loss_proposed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    loss_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    loss_volume_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    evidence_id = table.Column<Guid>(type: "uuid", nullable: true),
                    loss_approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    canceled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    destination_address = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reverse_case", x => x.id);
                    table.UniqueConstraint("ak_reverse_case_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.UniqueConstraint("ak_reverse_cases_tenant_id_shipment_id_id", x => new { x.tenant_id, x.shipment_id, x.id });
                    table.CheckConstraint("ck_reverse_case_kind", "kind IN ('redelivery','return','loss')");
                    table.CheckConstraint("ck_reverse_case_loss", "loss_approved_by IS NULL OR (loss_proposed_by IS NOT NULL AND evidence_id IS NOT NULL)");
                    table.CheckConstraint("ck_reverse_case_return", "kind <> 'return' OR destination_name IS NOT NULL");
                    table.CheckConstraint("ck_reverse_case_status", "status IN ('requested','approved','rejected','scheduled','executing','partial','completed','canceled')");
                    table.CheckConstraint("ck_reverse_case_values", "(extra_charge IS NULL OR extra_charge >= 0) AND (attempts_granted IS NULL OR attempts_granted >= 0)");
                    table.CheckConstraint("ck_reverse_case_window", "(window_start IS NULL) = (window_end IS NULL) AND (window_end IS NULL OR window_end > window_start)");
                    table.ForeignKey(
                        name: "fk_reverse_case_branch_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalSchema: "org",
                        principalTable: "branch",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reverse_case_delivery_attempt_tenant_id_shipment_id_source_",
                        columns: x => new { x.tenant_id, x.shipment_id, x.source_attempt_id },
                        principalSchema: "ops",
                        principalTable: "delivery_attempt",
                        principalColumns: new[] { "tenant_id", "shipment_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reverse_case_file_asset_tenant_id_evidence_id",
                        columns: x => new { x.tenant_id, x.evidence_id },
                        principalSchema: "io",
                        principalTable: "file_asset",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reverse_case_membership_tenant_id_decision_by",
                        columns: x => new { x.tenant_id, x.decision_by },
                        principalSchema: "iam",
                        principalTable: "membership",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reverse_case_membership_tenant_id_loss_approved_by",
                        columns: x => new { x.tenant_id, x.loss_approved_by },
                        principalSchema: "iam",
                        principalTable: "membership",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reverse_case_membership_tenant_id_loss_proposed_by",
                        columns: x => new { x.tenant_id, x.loss_proposed_by },
                        principalSchema: "iam",
                        principalTable: "membership",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reverse_case_membership_tenant_id_requested_by",
                        columns: x => new { x.tenant_id, x.requested_by },
                        principalSchema: "iam",
                        principalTable: "membership",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reverse_case_shipment_tenant_id_client_id_shipment_id",
                        columns: x => new { x.tenant_id, x.client_id, x.shipment_id },
                        principalSchema: "ops",
                        principalTable: "shipment",
                        principalColumns: new[] { "tenant_id", "client_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "proof",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shipment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    receiver_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    relation = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    method = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    internal_notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    validated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    validated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    linked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    attempt_id = table.Column<Guid>(type: "uuid", nullable: true),
                    case_id = table.Column<Guid>(type: "uuid", nullable: true),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    invalidated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    invalidation_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    supersedes_id = table.Column<Guid>(type: "uuid", nullable: true),
                    superseded_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    files_removed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    contact_keys = table.Column<List<string>>(type: "text[]", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_proof", x => x.id);
                    table.UniqueConstraint("ak_proof_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.UniqueConstraint("ak_proofs_tenant_id_shipment_id_id", x => new { x.tenant_id, x.shipment_id, x.id });
                    table.CheckConstraint("ck_proof_invalidated", "(status = 'invalidated') = (invalidated_at IS NOT NULL) AND (status <> 'invalidated' OR invalidation_reason IS NOT NULL)");
                    table.CheckConstraint("ck_proof_kind", "kind IN ('delivery','return') AND method IN ('manual','photo','signature','document') AND revision > 0");
                    table.CheckConstraint("ck_proof_link", "status NOT IN ('linked','published') OR (linked_at IS NOT NULL AND (attempt_id IS NOT NULL OR case_id IS NOT NULL))");
                    table.CheckConstraint("ck_proof_published", "status <> 'published' OR published_at IS NOT NULL");
                    table.CheckConstraint("ck_proof_status", "status IN ('draft','validated','linked','published','invalidated')");
                    table.ForeignKey(
                        name: "fk_proof_attempt",
                        columns: x => new { x.tenant_id, x.shipment_id, x.attempt_id },
                        principalSchema: "ops",
                        principalTable: "delivery_attempt",
                        principalColumns: new[] { "tenant_id", "shipment_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_proof_branch_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalSchema: "org",
                        principalTable: "branch",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_proof_reverse_cases_tenant_id_shipment_id_case_id",
                        columns: x => new { x.tenant_id, x.shipment_id, x.case_id },
                        principalSchema: "ops",
                        principalTable: "reverse_case",
                        principalColumns: new[] { "tenant_id", "shipment_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_proof_shipment_tenant_id_client_id_shipment_id",
                        columns: x => new { x.tenant_id, x.client_id, x.shipment_id },
                        principalSchema: "ops",
                        principalTable: "shipment",
                        principalColumns: new[] { "tenant_id", "client_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_proof_supersedes",
                        columns: x => new { x.tenant_id, x.shipment_id, x.supersedes_id },
                        principalSchema: "ops",
                        principalTable: "proof",
                        principalColumns: new[] { "tenant_id", "shipment_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "proof_file",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    proof_id = table.Column<Guid>(type: "uuid", nullable: false),
                    file_id = table.Column<Guid>(type: "uuid", nullable: false),
                    attachment_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    mime = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    file_created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_proof_file", x => x.id);
                    table.ForeignKey(
                        name: "fk_proof_file_file_asset_tenant_id_file_id",
                        columns: x => new { x.tenant_id, x.file_id },
                        principalSchema: "io",
                        principalTable: "file_asset",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_proof_file_proof_tenant_id_proof_id",
                        columns: x => new { x.tenant_id, x.proof_id },
                        principalSchema: "ops",
                        principalTable: "proof",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "reverse_volume",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shipment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    volume_id = table.Column<Guid>(type: "uuid", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    proof_id = table.Column<Guid>(type: "uuid", nullable: true),
                    movement_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reverse_volume", x => x.id);
                    table.CheckConstraint("ck_reverse_volume_state", "state IN ('pending','scheduled','delivered','returned','lost','released')");
                    table.ForeignKey(
                        name: "fk_reverse_volume_movement_tenant_id_volume_id_movement_id",
                        columns: x => new { x.tenant_id, x.volume_id, x.movement_id },
                        principalSchema: "ops",
                        principalTable: "movement",
                        principalColumns: new[] { "tenant_id", "volume_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reverse_volume_proof_tenant_id_shipment_id_proof_id",
                        columns: x => new { x.tenant_id, x.shipment_id, x.proof_id },
                        principalSchema: "ops",
                        principalTable: "proof",
                        principalColumns: new[] { "tenant_id", "shipment_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reverse_volume_reverse_case_tenant_id_shipment_id_case_id",
                        columns: x => new { x.tenant_id, x.shipment_id, x.case_id },
                        principalSchema: "ops",
                        principalTable: "reverse_case",
                        principalColumns: new[] { "tenant_id", "shipment_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reverse_volume_volume_tenant_id_shipment_id_volume_id",
                        columns: x => new { x.tenant_id, x.shipment_id, x.volume_id },
                        principalSchema: "ops",
                        principalTable: "volume",
                        principalColumns: new[] { "tenant_id", "shipment_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_address_correction_tenant_id_approver_id",
                schema: "ops",
                table: "address_correction",
                columns: new[] { "tenant_id", "approver_id" });

            migrationBuilder.CreateIndex(
                name: "ix_address_correction_tenant_id_client_id_shipment_id",
                schema: "ops",
                table: "address_correction",
                columns: new[] { "tenant_id", "client_id", "shipment_id" });

            migrationBuilder.CreateIndex(
                name: "ix_address_correction_tenant_id_requester_id",
                schema: "ops",
                table: "address_correction",
                columns: new[] { "tenant_id", "requester_id" });

            migrationBuilder.CreateIndex(
                name: "ix_address_correction_tenant_id_shipment_id_created_at",
                schema: "ops",
                table: "address_correction",
                columns: new[] { "tenant_id", "shipment_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_address_correction_tenant_id_shipment_id_incident_id",
                schema: "ops",
                table: "address_correction",
                columns: new[] { "tenant_id", "shipment_id", "incident_id" });

            migrationBuilder.CreateIndex(
                name: "ux_address_correction_pending",
                schema: "ops",
                table: "address_correction",
                columns: new[] { "tenant_id", "shipment_id" },
                unique: true,
                filter: "status = 'pending'");

            migrationBuilder.CreateIndex(
                name: "ix_attempt_volume_reverses_attempt_volume_id",
                schema: "ops",
                table: "attempt_volume",
                column: "reverses_attempt_volume_id");

            migrationBuilder.CreateIndex(
                name: "ix_attempt_volume_tenant_id_attempt_id_volume_id",
                schema: "ops",
                table: "attempt_volume",
                columns: new[] { "tenant_id", "attempt_id", "volume_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_attempt_volume_tenant_id_shipment_id",
                schema: "ops",
                table: "attempt_volume",
                columns: new[] { "tenant_id", "shipment_id" });

            migrationBuilder.CreateIndex(
                name: "ix_attempt_volume_tenant_id_shipment_id_attempt_id",
                schema: "ops",
                table: "attempt_volume",
                columns: new[] { "tenant_id", "shipment_id", "attempt_id" });

            migrationBuilder.CreateIndex(
                name: "ix_attempt_volume_tenant_id_shipment_id_volume_id",
                schema: "ops",
                table: "attempt_volume",
                columns: new[] { "tenant_id", "shipment_id", "volume_id" });

            migrationBuilder.CreateIndex(
                name: "ix_attempt_volume_tenant_id_volume_id_movement_id",
                schema: "ops",
                table: "attempt_volume",
                columns: new[] { "tenant_id", "volume_id", "movement_id" });

            migrationBuilder.CreateIndex(
                name: "ux_attempt_volume_reverses",
                schema: "ops",
                table: "attempt_volume",
                columns: new[] { "tenant_id", "reverses_attempt_volume_id" },
                unique: true,
                filter: "reverses_attempt_volume_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_attempt_volume_stop",
                schema: "ops",
                table: "attempt_volume",
                columns: new[] { "tenant_id", "volume_id", "stop_id" },
                unique: true,
                filter: "stop_id IS NOT NULL AND active AND reverses_attempt_volume_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_delivery_attempt_tenant_id_branch_id_occurred_at",
                schema: "ops",
                table: "delivery_attempt",
                columns: new[] { "tenant_id", "branch_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_delivery_attempt_tenant_id_client_id_shipment_id",
                schema: "ops",
                table: "delivery_attempt",
                columns: new[] { "tenant_id", "client_id", "shipment_id" });

            migrationBuilder.CreateIndex(
                name: "ix_delivery_attempt_tenant_id_courier_id_occurred_at",
                schema: "ops",
                table: "delivery_attempt",
                columns: new[] { "tenant_id", "courier_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_delivery_attempt_tenant_id_direct_depot_id",
                schema: "ops",
                table: "delivery_attempt",
                columns: new[] { "tenant_id", "direct_depot_id" });

            migrationBuilder.CreateIndex(
                name: "ix_delivery_attempt_tenant_id_shipment_id_proof_id",
                schema: "ops",
                table: "delivery_attempt",
                columns: new[] { "tenant_id", "shipment_id", "proof_id" });

            migrationBuilder.CreateIndex(
                name: "ix_delivery_attempt_tenant_id_shipment_id_reverses_id",
                schema: "ops",
                table: "delivery_attempt",
                columns: new[] { "tenant_id", "shipment_id", "reverses_id" });

            migrationBuilder.CreateIndex(
                name: "ix_delivery_attempt_tenant_id_stop_id",
                schema: "ops",
                table: "delivery_attempt",
                columns: new[] { "tenant_id", "stop_id" });

            migrationBuilder.CreateIndex(
                name: "ux_delivery_attempt_no",
                schema: "ops",
                table: "delivery_attempt",
                columns: new[] { "tenant_id", "shipment_id", "attempt_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_incident_tenant_id_assignee_id",
                schema: "ops",
                table: "incident",
                columns: new[] { "tenant_id", "assignee_id" });

            migrationBuilder.CreateIndex(
                name: "ix_incident_tenant_id_branch_id_status",
                schema: "ops",
                table: "incident",
                columns: new[] { "tenant_id", "branch_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_incident_tenant_id_client_id_published_at",
                schema: "ops",
                table: "incident",
                columns: new[] { "tenant_id", "client_id", "published_at" });

            migrationBuilder.CreateIndex(
                name: "ix_incident_tenant_id_client_id_shipment_id",
                schema: "ops",
                table: "incident",
                columns: new[] { "tenant_id", "client_id", "shipment_id" });

            migrationBuilder.CreateIndex(
                name: "ix_incident_tenant_id_shipment_id_source_attempt_id",
                schema: "ops",
                table: "incident",
                columns: new[] { "tenant_id", "shipment_id", "source_attempt_id" });

            migrationBuilder.CreateIndex(
                name: "ux_incident_active",
                schema: "ops",
                table: "incident",
                columns: new[] { "tenant_id", "shipment_id", "reason_code", "volume_key" },
                unique: true,
                filter: "status <> 'resolved'");

            migrationBuilder.CreateIndex(
                name: "ix_proof_tenant_id_branch_id",
                schema: "ops",
                table: "proof",
                columns: new[] { "tenant_id", "branch_id" });

            migrationBuilder.CreateIndex(
                name: "ix_proof_tenant_id_case_id",
                schema: "ops",
                table: "proof",
                columns: new[] { "tenant_id", "case_id" });

            migrationBuilder.CreateIndex(
                name: "ix_proof_tenant_id_client_id_published_at",
                schema: "ops",
                table: "proof",
                columns: new[] { "tenant_id", "client_id", "published_at" });

            migrationBuilder.CreateIndex(
                name: "ix_proof_tenant_id_client_id_shipment_id",
                schema: "ops",
                table: "proof",
                columns: new[] { "tenant_id", "client_id", "shipment_id" });

            migrationBuilder.CreateIndex(
                name: "ix_proof_tenant_id_shipment_id_attempt_id",
                schema: "ops",
                table: "proof",
                columns: new[] { "tenant_id", "shipment_id", "attempt_id" });

            migrationBuilder.CreateIndex(
                name: "ix_proof_tenant_id_shipment_id_case_id",
                schema: "ops",
                table: "proof",
                columns: new[] { "tenant_id", "shipment_id", "case_id" });

            migrationBuilder.CreateIndex(
                name: "ix_proof_tenant_id_shipment_id_supersedes_id",
                schema: "ops",
                table: "proof",
                columns: new[] { "tenant_id", "shipment_id", "supersedes_id" });

            migrationBuilder.CreateIndex(
                name: "ux_proof_attempt_active",
                schema: "ops",
                table: "proof",
                columns: new[] { "tenant_id", "attempt_id" },
                unique: true,
                filter: "attempt_id IS NOT NULL AND status IN ('linked','published')");

            migrationBuilder.CreateIndex(
                name: "ux_proof_revision",
                schema: "ops",
                table: "proof",
                columns: new[] { "tenant_id", "shipment_id", "kind", "revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_proof_file_tenant_id_proof_id_file_id",
                schema: "ops",
                table: "proof_file",
                columns: new[] { "tenant_id", "proof_id", "file_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_proof_file_file",
                schema: "ops",
                table: "proof_file",
                columns: new[] { "tenant_id", "file_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_reverse_case_tenant_id_branch_id_status",
                schema: "ops",
                table: "reverse_case",
                columns: new[] { "tenant_id", "branch_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_reverse_case_tenant_id_client_id_shipment_id",
                schema: "ops",
                table: "reverse_case",
                columns: new[] { "tenant_id", "client_id", "shipment_id" });

            migrationBuilder.CreateIndex(
                name: "ix_reverse_case_tenant_id_decision_by",
                schema: "ops",
                table: "reverse_case",
                columns: new[] { "tenant_id", "decision_by" });

            migrationBuilder.CreateIndex(
                name: "ix_reverse_case_tenant_id_evidence_id",
                schema: "ops",
                table: "reverse_case",
                columns: new[] { "tenant_id", "evidence_id" });

            migrationBuilder.CreateIndex(
                name: "ix_reverse_case_tenant_id_loss_approved_by",
                schema: "ops",
                table: "reverse_case",
                columns: new[] { "tenant_id", "loss_approved_by" });

            migrationBuilder.CreateIndex(
                name: "ix_reverse_case_tenant_id_loss_proposed_by",
                schema: "ops",
                table: "reverse_case",
                columns: new[] { "tenant_id", "loss_proposed_by" });

            migrationBuilder.CreateIndex(
                name: "ix_reverse_case_tenant_id_requested_by",
                schema: "ops",
                table: "reverse_case",
                columns: new[] { "tenant_id", "requested_by" });

            migrationBuilder.CreateIndex(
                name: "ix_reverse_case_tenant_id_shipment_id",
                schema: "ops",
                table: "reverse_case",
                columns: new[] { "tenant_id", "shipment_id" });

            migrationBuilder.CreateIndex(
                name: "ix_reverse_case_tenant_id_shipment_id_source_attempt_id",
                schema: "ops",
                table: "reverse_case",
                columns: new[] { "tenant_id", "shipment_id", "source_attempt_id" });

            migrationBuilder.CreateIndex(
                name: "ix_reverse_volume_tenant_id_case_id_volume_id",
                schema: "ops",
                table: "reverse_volume",
                columns: new[] { "tenant_id", "case_id", "volume_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_reverse_volume_tenant_id_shipment_id_case_id",
                schema: "ops",
                table: "reverse_volume",
                columns: new[] { "tenant_id", "shipment_id", "case_id" });

            migrationBuilder.CreateIndex(
                name: "ix_reverse_volume_tenant_id_shipment_id_proof_id",
                schema: "ops",
                table: "reverse_volume",
                columns: new[] { "tenant_id", "shipment_id", "proof_id" });

            migrationBuilder.CreateIndex(
                name: "ix_reverse_volume_tenant_id_shipment_id_volume_id",
                schema: "ops",
                table: "reverse_volume",
                columns: new[] { "tenant_id", "shipment_id", "volume_id" });

            migrationBuilder.CreateIndex(
                name: "ix_reverse_volume_tenant_id_volume_id_movement_id",
                schema: "ops",
                table: "reverse_volume",
                columns: new[] { "tenant_id", "volume_id", "movement_id" });

            migrationBuilder.CreateIndex(
                name: "ux_reverse_volume_active",
                schema: "ops",
                table: "reverse_volume",
                columns: new[] { "tenant_id", "volume_id" },
                unique: true,
                filter: "active");

            migrationBuilder.AddForeignKey(
                name: "fk_address_correction_incident_tenant_id_shipment_id_incident_",
                schema: "ops",
                table: "address_correction",
                columns: new[] { "tenant_id", "shipment_id", "incident_id" },
                principalSchema: "ops",
                principalTable: "incident",
                principalColumns: new[] { "tenant_id", "shipment_id", "id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_attempt_volume_delivery_attempt_tenant_id_shipment_id_attem",
                schema: "ops",
                table: "attempt_volume",
                columns: new[] { "tenant_id", "shipment_id", "attempt_id" },
                principalSchema: "ops",
                principalTable: "delivery_attempt",
                principalColumns: new[] { "tenant_id", "shipment_id", "id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_delivery_attempt_proof",
                schema: "ops",
                table: "delivery_attempt",
                columns: new[] { "tenant_id", "shipment_id", "proof_id" },
                principalSchema: "ops",
                principalTable: "proof",
                principalColumns: new[] { "tenant_id", "shipment_id", "id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_proof_attempt",
                schema: "ops",
                table: "proof");

            migrationBuilder.DropForeignKey(
                name: "fk_reverse_case_delivery_attempt_tenant_id_shipment_id_source_",
                schema: "ops",
                table: "reverse_case");

            migrationBuilder.DropTable(
                name: "address_correction",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "attempt_volume",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "proof_file",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "reverse_volume",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "incident",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "delivery_attempt",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "proof",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "reverse_case",
                schema: "ops");
        }
    }
}
