using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogiFlow.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class PK10Financeiro : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "commission_policy",
                schema: "billing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    courier_id = table.Column<Guid>(type: "uuid", nullable: true),
                    event_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    unit = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    pct = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: true),
                    include_extras = table.Column<bool>(type: "boolean", nullable: false),
                    valid_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    valid_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_commission_policy", x => x.id);
                    table.UniqueConstraint("ak_commission_policy_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_commission_policy_event", "event_type IN ('pickup','delivery','attempt','return')");
                    table.CheckConstraint("ck_commission_policy_interval", "valid_until IS NULL OR valid_until > valid_from");
                    table.CheckConstraint("ck_commission_policy_mode", "(mode = 'fixed' AND amount IS NOT NULL AND amount >= 0 AND pct IS NULL) OR (mode = 'percentage' AND pct IS NOT NULL AND pct >= 0 AND pct <= 100 AND amount IS NULL)");
                    table.CheckConstraint("ck_commission_policy_revision", "revision > 0");
                    table.CheckConstraint("ck_commission_policy_unit", "unit IN ('shipment','volume')");
                    table.ForeignKey(
                        name: "fk_commission_policy_branch_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalSchema: "org",
                        principalTable: "branch",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_commission_policy_courier_tenant_id_courier_id",
                        columns: x => new { x.tenant_id, x.courier_id },
                        principalSchema: "org",
                        principalTable: "courier",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "invoice",
                schema: "billing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    period_from = table.Column<DateOnly>(type: "date", nullable: false),
                    period_to = table.Column<DateOnly>(type: "date", nullable: false),
                    due_date = table.Column<DateOnly>(type: "date", nullable: false),
                    issued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    issued_by = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    billed_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    balance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    last_payment_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    file_id = table.Column<Guid>(type: "uuid", nullable: true),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    document_version = table.Column<int>(type: "integer", nullable: false),
                    snapshot = table.Column<string>(type: "jsonb", nullable: true),
                    canceled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    adjustment_sequence = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_invoice", x => x.id);
                    table.UniqueConstraint("ak_invoices_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_invoice_amounts", "status = 'draft' OR (billed_total >= 0 AND balance >= 0)");
                    table.CheckConstraint("ck_invoice_issued", "status IN ('draft','canceled') OR (number IS NOT NULL AND issued_at IS NOT NULL AND snapshot IS NOT NULL)");
                    table.CheckConstraint("ck_invoice_period", "period_to > period_from");
                    table.CheckConstraint("ck_invoice_status", "status IN ('draft','issued','partially-paid','paid','canceled')");
                    table.ForeignKey(
                        name: "fk_invoice_branch_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalSchema: "org",
                        principalTable: "branch",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_invoice_client_tenant_id_client_id",
                        columns: x => new { x.tenant_id, x.client_id },
                        principalSchema: "org",
                        principalTable: "client",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_invoice_file_asset_tenant_id_file_id",
                        columns: x => new { x.tenant_id, x.file_id },
                        principalSchema: "io",
                        principalTable: "file_asset",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_invoice_membership_tenant_id_issued_by",
                        columns: x => new { x.tenant_id, x.issued_by },
                        principalSchema: "iam",
                        principalTable: "membership",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "settlement",
                schema: "billing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    courier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    period_from = table.Column<DateOnly>(type: "date", nullable: false),
                    period_to = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    closed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    closed_by_account = table.Column<Guid>(type: "uuid", nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approval_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    paid_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    payment_method = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    external_ref = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    file_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    carry_commission_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_settlement", x => x.id);
                    table.UniqueConstraint("ak_settlement_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_settlement_approved", "status NOT IN ('approved','paid','balance-carried') OR approved_by IS NOT NULL");
                    table.CheckConstraint("ck_settlement_closed", "status IN ('draft','canceled') OR (closed_by IS NOT NULL AND closed_at IS NOT NULL)");
                    table.CheckConstraint("ck_settlement_dual", "approved_by IS NULL OR approved_by <> closed_by");
                    table.CheckConstraint("ck_settlement_period", "period_to > period_from");
                    table.CheckConstraint("ck_settlement_status", "status IN ('draft','closed','approved','paid','balance-carried','canceled')");
                    table.ForeignKey(
                        name: "fk_settlement_branch_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalSchema: "org",
                        principalTable: "branch",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_settlement_courier_tenant_id_courier_id",
                        columns: x => new { x.tenant_id, x.courier_id },
                        principalSchema: "org",
                        principalTable: "courier",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_settlement_file_asset_tenant_id_file_id",
                        columns: x => new { x.tenant_id, x.file_id },
                        principalSchema: "io",
                        principalTable: "file_asset",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_settlement_membership_approved_by",
                        columns: x => new { x.tenant_id, x.approved_by },
                        principalSchema: "iam",
                        principalTable: "membership",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_settlement_membership_closed_by",
                        columns: x => new { x.tenant_id, x.closed_by },
                        principalSchema: "iam",
                        principalTable: "membership",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "commission",
                schema: "billing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: true),
                    courier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    policy_id = table.Column<Guid>(type: "uuid", nullable: true),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    source_unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shipment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    unit = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    @base = table.Column<decimal>(name: "base", type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    competence = table.Column<DateOnly>(type: "date", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    previous_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    formula = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_commission", x => x.id);
                    table.UniqueConstraint("ak_commission_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_commission_amount", "(event_type IN ('compensation','balance-carry') AND amount <= 0) OR (event_type NOT IN ('compensation','balance-carry') AND amount >= 0)");
                    table.CheckConstraint("ck_commission_compensation", "event_type <> 'compensation' OR (previous_id IS NOT NULL AND reason IS NOT NULL)");
                    table.CheckConstraint("ck_commission_event", "event_type IN ('pickup','delivery','attempt','return','compensation','balance-carry')");
                    table.CheckConstraint("ck_commission_pending", "status <> 'pending' OR amount = 0");
                    table.CheckConstraint("ck_commission_status", "status IN ('pending','eligible','committed','paid','reversed')");
                    table.CheckConstraint("ck_commission_unit", "unit IN ('shipment','volume')");
                    table.ForeignKey(
                        name: "fk_commission_branch_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalSchema: "org",
                        principalTable: "branch",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_commission_commission_policy_tenant_id_policy_id",
                        columns: x => new { x.tenant_id, x.policy_id },
                        principalSchema: "billing",
                        principalTable: "commission_policy",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_commission_commission_tenant_id_previous_id",
                        columns: x => new { x.tenant_id, x.previous_id },
                        principalSchema: "billing",
                        principalTable: "commission",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_commission_courier_tenant_id_courier_id",
                        columns: x => new { x.tenant_id, x.courier_id },
                        principalSchema: "org",
                        principalTable: "courier",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_commission_shipment_tenant_id_shipment_id",
                        columns: x => new { x.tenant_id, x.shipment_id },
                        principalSchema: "ops",
                        principalTable: "shipment",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "charge",
                schema: "billing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shipment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    pickup_id = table.Column<Guid>(type: "uuid", nullable: true),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    competence = table.Column<DateOnly>(type: "date", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    previous_id = table.Column<Guid>(type: "uuid", nullable: true),
                    description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    pending_reason = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: true),
                    outcome_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_charge", x => x.id);
                    table.UniqueConstraint("ak_charge_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_charge_amount", "kind = 'adjustment' OR amount >= 0");
                    table.CheckConstraint("ck_charge_invoiced", "status <> 'invoiced' OR invoice_id IS NOT NULL");
                    table.CheckConstraint("ck_charge_kind", "kind IN ('freight','pickup','adjustment','redelivery','return')");
                    table.CheckConstraint("ck_charge_origin", "shipment_id IS NOT NULL OR pickup_id IS NOT NULL");
                    table.CheckConstraint("ck_charge_status", "status IN ('pending','eligible','invoiced','reversed')");
                    table.ForeignKey(
                        name: "fk_charge_branch_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalSchema: "org",
                        principalTable: "branch",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_charge_charge_tenant_id_previous_id",
                        columns: x => new { x.tenant_id, x.previous_id },
                        principalSchema: "billing",
                        principalTable: "charge",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_charge_client_tenant_id_client_id",
                        columns: x => new { x.tenant_id, x.client_id },
                        principalSchema: "org",
                        principalTable: "client",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_charge_invoices_tenant_id_invoice_id",
                        columns: x => new { x.tenant_id, x.invoice_id },
                        principalSchema: "billing",
                        principalTable: "invoice",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_charge_pickup_tenant_id_pickup_id",
                        columns: x => new { x.tenant_id, x.pickup_id },
                        principalSchema: "ops",
                        principalTable: "pickup",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_charge_shipment_tenant_id_shipment_id",
                        columns: x => new { x.tenant_id, x.shipment_id },
                        principalSchema: "ops",
                        principalTable: "shipment",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "settlement_item",
                schema: "billing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    settlement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    commission_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_settlement_item", x => x.id);
                    table.ForeignKey(
                        name: "fk_settlement_item_commission_tenant_id_commission_id",
                        columns: x => new { x.tenant_id, x.commission_id },
                        principalSchema: "billing",
                        principalTable: "commission",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_settlement_item_settlement_tenant_id_settlement_id",
                        columns: x => new { x.tenant_id, x.settlement_id },
                        principalSchema: "billing",
                        principalTable: "settlement",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "invoice_item",
                schema: "billing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    charge_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_invoice_item", x => x.id);
                    table.ForeignKey(
                        name: "fk_invoice_item_charge_tenant_id_charge_id",
                        columns: x => new { x.tenant_id, x.charge_id },
                        principalSchema: "billing",
                        principalTable: "charge",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_invoice_item_invoice_tenant_id_invoice_id",
                        columns: x => new { x.tenant_id, x.invoice_id },
                        principalSchema: "billing",
                        principalTable: "invoice",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ledger",
                schema: "billing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    method = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    external_ref = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    file_id = table.Column<Guid>(type: "uuid", nullable: true),
                    previous_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    proposer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    proposer_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approver_id = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decision_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    charge_id = table.Column<Guid>(type: "uuid", nullable: true),
                    document_ref = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ledger", x => x.id);
                    table.UniqueConstraint("ak_ledger_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_ledger_amount", "amount > 0 OR (kind = 'cancel' AND amount = 0)");
                    table.CheckConstraint("ck_ledger_decided", "status = 'proposed' OR kind = 'payment' OR (approver_id IS NOT NULL AND decided_at IS NOT NULL)");
                    table.CheckConstraint("ck_ledger_kind", "kind IN ('payment','credit','debit','payment-reversal','cancel')");
                    table.CheckConstraint("ck_ledger_payment", "kind <> 'payment' OR (method IS NOT NULL AND external_ref IS NOT NULL AND status = 'approved')");
                    table.CheckConstraint("ck_ledger_reversal", "kind <> 'payment-reversal' OR previous_id IS NOT NULL");
                    table.CheckConstraint("ck_ledger_status", "status IN ('proposed','approved','rejected')");
                    table.ForeignKey(
                        name: "fk_ledger_charge_tenant_id_charge_id",
                        columns: x => new { x.tenant_id, x.charge_id },
                        principalSchema: "billing",
                        principalTable: "charge",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ledger_file_asset_tenant_id_file_id",
                        columns: x => new { x.tenant_id, x.file_id },
                        principalSchema: "io",
                        principalTable: "file_asset",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ledger_invoice_tenant_id_invoice_id",
                        columns: x => new { x.tenant_id, x.invoice_id },
                        principalSchema: "billing",
                        principalTable: "invoice",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ledger_ledger_tenant_id_previous_id",
                        columns: x => new { x.tenant_id, x.previous_id },
                        principalSchema: "billing",
                        principalTable: "ledger",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ledger_membership_approver",
                        columns: x => new { x.tenant_id, x.approver_id },
                        principalSchema: "iam",
                        principalTable: "membership",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ledger_membership_proposer",
                        columns: x => new { x.tenant_id, x.proposer_id },
                        principalSchema: "iam",
                        principalTable: "membership",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_charge_tenant_id_branch_id_client_id_status_competence",
                schema: "billing",
                table: "charge",
                columns: new[] { "tenant_id", "branch_id", "client_id", "status", "competence" });

            migrationBuilder.CreateIndex(
                name: "ix_charge_tenant_id_client_id",
                schema: "billing",
                table: "charge",
                columns: new[] { "tenant_id", "client_id" });

            migrationBuilder.CreateIndex(
                name: "ix_charge_tenant_id_invoice_id",
                schema: "billing",
                table: "charge",
                columns: new[] { "tenant_id", "invoice_id" });

            migrationBuilder.CreateIndex(
                name: "ix_charge_tenant_id_outcome_id",
                schema: "billing",
                table: "charge",
                columns: new[] { "tenant_id", "outcome_id" });

            migrationBuilder.CreateIndex(
                name: "ix_charge_tenant_id_pickup_id",
                schema: "billing",
                table: "charge",
                columns: new[] { "tenant_id", "pickup_id" });

            migrationBuilder.CreateIndex(
                name: "ix_charge_tenant_id_previous_id",
                schema: "billing",
                table: "charge",
                columns: new[] { "tenant_id", "previous_id" });

            migrationBuilder.CreateIndex(
                name: "ix_charge_tenant_id_shipment_id",
                schema: "billing",
                table: "charge",
                columns: new[] { "tenant_id", "shipment_id" });

            migrationBuilder.CreateIndex(
                name: "ux_charge_source",
                schema: "billing",
                table: "charge",
                columns: new[] { "tenant_id", "kind", "source_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_commission_tenant_id_branch_id_courier_id_status_competence",
                schema: "billing",
                table: "commission",
                columns: new[] { "tenant_id", "branch_id", "courier_id", "status", "competence" });

            migrationBuilder.CreateIndex(
                name: "ix_commission_tenant_id_courier_id",
                schema: "billing",
                table: "commission",
                columns: new[] { "tenant_id", "courier_id" });

            migrationBuilder.CreateIndex(
                name: "ix_commission_tenant_id_policy_id",
                schema: "billing",
                table: "commission",
                columns: new[] { "tenant_id", "policy_id" });

            migrationBuilder.CreateIndex(
                name: "ix_commission_tenant_id_previous_id",
                schema: "billing",
                table: "commission",
                columns: new[] { "tenant_id", "previous_id" });

            migrationBuilder.CreateIndex(
                name: "ix_commission_tenant_id_shipment_id",
                schema: "billing",
                table: "commission",
                columns: new[] { "tenant_id", "shipment_id" });

            migrationBuilder.CreateIndex(
                name: "ux_commission_source",
                schema: "billing",
                table: "commission",
                columns: new[] { "tenant_id", "source_id", "source_unit_id", "event_type" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_commission_policy_tenant_id_courier_id",
                schema: "billing",
                table: "commission_policy",
                columns: new[] { "tenant_id", "courier_id" });

            migrationBuilder.CreateIndex(
                name: "ix_commission_policy_tenant_id_event_type_from",
                schema: "billing",
                table: "commission_policy",
                columns: new[] { "tenant_id", "event_type", "valid_from" });

            migrationBuilder.CreateIndex(
                name: "ux_commission_policy_key_revision",
                schema: "billing",
                table: "commission_policy",
                columns: new[] { "tenant_id", "branch_id", "courier_id", "event_type", "revision" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_invoice_tenant_id_branch_id_client_id_status_due_date",
                schema: "billing",
                table: "invoice",
                columns: new[] { "tenant_id", "branch_id", "client_id", "status", "due_date" });

            migrationBuilder.CreateIndex(
                name: "ix_invoice_tenant_id_client_id_period_from",
                schema: "billing",
                table: "invoice",
                columns: new[] { "tenant_id", "client_id", "period_from" });

            migrationBuilder.CreateIndex(
                name: "ix_invoice_tenant_id_file_id",
                schema: "billing",
                table: "invoice",
                columns: new[] { "tenant_id", "file_id" });

            migrationBuilder.CreateIndex(
                name: "ix_invoice_tenant_id_issued_by",
                schema: "billing",
                table: "invoice",
                columns: new[] { "tenant_id", "issued_by" });

            migrationBuilder.CreateIndex(
                name: "ux_invoice_draft_scope",
                schema: "billing",
                table: "invoice",
                columns: new[] { "tenant_id", "branch_id", "client_id", "period_from", "period_to" },
                unique: true,
                filter: "status = 'draft'");

            migrationBuilder.CreateIndex(
                name: "ux_invoice_number",
                schema: "billing",
                table: "invoice",
                columns: new[] { "tenant_id", "branch_id", "number" },
                unique: true,
                filter: "number IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_invoice_item_tenant_id_invoice_id",
                schema: "billing",
                table: "invoice_item",
                columns: new[] { "tenant_id", "invoice_id" });

            migrationBuilder.CreateIndex(
                name: "ux_invoice_item_charge",
                schema: "billing",
                table: "invoice_item",
                columns: new[] { "tenant_id", "charge_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_ledger_tenant_id_approver_id",
                schema: "billing",
                table: "ledger",
                columns: new[] { "tenant_id", "approver_id" });

            migrationBuilder.CreateIndex(
                name: "ix_ledger_tenant_id_charge_id",
                schema: "billing",
                table: "ledger",
                columns: new[] { "tenant_id", "charge_id" });

            migrationBuilder.CreateIndex(
                name: "ix_ledger_tenant_id_client_id_status_occurred_at",
                schema: "billing",
                table: "ledger",
                columns: new[] { "tenant_id", "client_id", "status", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_ledger_tenant_id_file_id",
                schema: "billing",
                table: "ledger",
                columns: new[] { "tenant_id", "file_id" });

            migrationBuilder.CreateIndex(
                name: "ix_ledger_tenant_id_invoice_id_occurred_at",
                schema: "billing",
                table: "ledger",
                columns: new[] { "tenant_id", "invoice_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_ledger_tenant_id_previous_id",
                schema: "billing",
                table: "ledger",
                columns: new[] { "tenant_id", "previous_id" });

            migrationBuilder.CreateIndex(
                name: "ix_ledger_tenant_id_proposer_id",
                schema: "billing",
                table: "ledger",
                columns: new[] { "tenant_id", "proposer_id" });

            migrationBuilder.CreateIndex(
                name: "ux_ledger_payment_ref",
                schema: "billing",
                table: "ledger",
                columns: new[] { "tenant_id", "client_id", "external_ref" },
                unique: true,
                filter: "kind = 'payment' AND external_ref IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_settlement_tenant_id_approved_by",
                schema: "billing",
                table: "settlement",
                columns: new[] { "tenant_id", "approved_by" });

            migrationBuilder.CreateIndex(
                name: "ix_settlement_tenant_id_branch_id_status_period_from",
                schema: "billing",
                table: "settlement",
                columns: new[] { "tenant_id", "branch_id", "status", "period_from" });

            migrationBuilder.CreateIndex(
                name: "ix_settlement_tenant_id_closed_by",
                schema: "billing",
                table: "settlement",
                columns: new[] { "tenant_id", "closed_by" });

            migrationBuilder.CreateIndex(
                name: "ix_settlement_tenant_id_courier_id",
                schema: "billing",
                table: "settlement",
                columns: new[] { "tenant_id", "courier_id" });

            migrationBuilder.CreateIndex(
                name: "ix_settlement_tenant_id_file_id",
                schema: "billing",
                table: "settlement",
                columns: new[] { "tenant_id", "file_id" });

            migrationBuilder.CreateIndex(
                name: "ux_settlement_draft_scope",
                schema: "billing",
                table: "settlement",
                columns: new[] { "tenant_id", "branch_id", "courier_id", "period_from", "period_to" },
                unique: true,
                filter: "status = 'draft'");

            migrationBuilder.CreateIndex(
                name: "ux_settlement_payment_ref",
                schema: "billing",
                table: "settlement",
                columns: new[] { "tenant_id", "external_ref" },
                unique: true,
                filter: "external_ref IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_settlement_item_tenant_id_settlement_id",
                schema: "billing",
                table: "settlement_item",
                columns: new[] { "tenant_id", "settlement_id" });

            migrationBuilder.CreateIndex(
                name: "ux_settlement_item_commission",
                schema: "billing",
                table: "settlement_item",
                columns: new[] { "tenant_id", "commission_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "invoice_item",
                schema: "billing");

            migrationBuilder.DropTable(
                name: "ledger",
                schema: "billing");

            migrationBuilder.DropTable(
                name: "settlement_item",
                schema: "billing");

            migrationBuilder.DropTable(
                name: "charge",
                schema: "billing");

            migrationBuilder.DropTable(
                name: "commission",
                schema: "billing");

            migrationBuilder.DropTable(
                name: "settlement",
                schema: "billing");

            migrationBuilder.DropTable(
                name: "invoice",
                schema: "billing");

            migrationBuilder.DropTable(
                name: "commission_policy",
                schema: "billing");
        }
    }
}
