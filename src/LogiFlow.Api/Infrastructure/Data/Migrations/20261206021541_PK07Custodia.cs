using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogiFlow.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class PK07Custodia : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "block_reason",
                schema: "ops",
                table: "volume",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "block_source_id",
                schema: "ops",
                table: "volume",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "blocked",
                schema: "ops",
                table: "volume",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "sorting_label",
                schema: "ops",
                table: "volume",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "from_label",
                schema: "ops",
                table: "movement",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "to_label",
                schema: "ops",
                table: "movement",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "dispatch",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    manifest_id = table.Column<Guid>(type: "uuid", nullable: false),
                    manifest_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    manifest_revision = table.Column<int>(type: "integer", nullable: false),
                    route_id = table.Column<Guid>(type: "uuid", nullable: false),
                    depot_id = table.Column<Guid>(type: "uuid", nullable: false),
                    courier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vehicle_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    expected = table.Column<string>(type: "jsonb", nullable: false),
                    expected_count = table.Column<int>(type: "integer", nullable: false),
                    scanned_volume_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    damaged_volume_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    discrepancy = table.Column<string>(type: "jsonb", nullable: false),
                    checked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    released_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    canceled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dispatch", x => x.id);
                    table.UniqueConstraint("ak_dispatch_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_dispatch_canceled", "(status = 'canceled') = (canceled_at IS NOT NULL AND reason IS NOT NULL)");
                    table.CheckConstraint("ck_dispatch_released", "(status = 'released') = (released_at IS NOT NULL)");
                    table.CheckConstraint("ck_dispatch_revision", "manifest_revision > 0 AND expected_count >= 0");
                    table.CheckConstraint("ck_dispatch_status", "status IN ('open','checked','released','canceled')");
                    table.ForeignKey(
                        name: "fk_dispatch_courier_tenant_id_courier_id",
                        columns: x => new { x.tenant_id, x.courier_id },
                        principalSchema: "org",
                        principalTable: "courier",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_dispatch_depot_tenant_id_branch_id_depot_id",
                        columns: x => new { x.tenant_id, x.branch_id, x.depot_id },
                        principalSchema: "org",
                        principalTable: "depot",
                        principalColumns: new[] { "tenant_id", "branch_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_dispatch_manifest_tenant_id_manifest_id",
                        columns: x => new { x.tenant_id, x.manifest_id },
                        principalSchema: "ops",
                        principalTable: "manifest",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_dispatch_vehicle_tenant_id_vehicle_id",
                        columns: x => new { x.tenant_id, x.vehicle_id },
                        principalSchema: "org",
                        principalTable: "vehicle",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "reconciliation",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    depot_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    unknown_count = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reconciliation", x => x.id);
                    table.UniqueConstraint("ak_reconciliation_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_reconciliation_resolved", "(status = 'resolved') = (resolved_at IS NOT NULL) AND unknown_count >= 0");
                    table.CheckConstraint("ck_reconciliation_status", "status IN ('open','resolved')");
                    table.ForeignKey(
                        name: "fk_reconciliation_depot_tenant_id_branch_id_depot_id",
                        columns: x => new { x.tenant_id, x.branch_id, x.depot_id },
                        principalSchema: "org",
                        principalTable: "depot",
                        principalColumns: new[] { "tenant_id", "branch_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reconciliation_membership_tenant_id_actor_id",
                        columns: x => new { x.tenant_id, x.actor_id },
                        principalSchema: "iam",
                        principalTable: "membership",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "transfer",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_depot_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_depot_id = table.Column<Guid>(type: "uuid", nullable: false),
                    responsible_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    canceled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    file_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_transfer", x => x.id);
                    table.UniqueConstraint("ak_transfer_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_transfer_canceled", "(status = 'canceled') = (canceled_at IS NOT NULL AND reason IS NOT NULL)");
                    table.CheckConstraint("ck_transfer_depots", "from_depot_id <> to_depot_id");
                    table.CheckConstraint("ck_transfer_sent", "status IN ('prepared','canceled') OR sent_at IS NOT NULL");
                    table.CheckConstraint("ck_transfer_status", "status IN ('prepared','in-transit','partial','received','closed-with-discrepancy','canceled')");
                    table.ForeignKey(
                        name: "fk_transfer_file_asset_tenant_id_file_id",
                        columns: x => new { x.tenant_id, x.file_id },
                        principalSchema: "io",
                        principalTable: "file_asset",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_transfer_from_depot",
                        columns: x => new { x.tenant_id, x.from_branch_id, x.from_depot_id },
                        principalSchema: "org",
                        principalTable: "depot",
                        principalColumns: new[] { "tenant_id", "branch_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_transfer_membership_tenant_id_responsible_id",
                        columns: x => new { x.tenant_id, x.responsible_id },
                        principalSchema: "iam",
                        principalTable: "membership",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_transfer_to_depot",
                        columns: x => new { x.tenant_id, x.to_branch_id, x.to_depot_id },
                        principalSchema: "org",
                        principalTable: "depot",
                        principalColumns: new[] { "tenant_id", "branch_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "reconciliation_item",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reconciliation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    volume_id = table.Column<Guid>(type: "uuid", nullable: true),
                    scanned_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    result = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    decision = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    resolution = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    evidence_id = table.Column<Guid>(type: "uuid", nullable: true),
                    resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    resolved_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reconciliation_item", x => x.id);
                    table.CheckConstraint("ck_reconciliation_item_client", "(volume_id IS NULL) = (client_id IS NULL)");
                    table.CheckConstraint("ck_reconciliation_item_decision", "decision IS NULL OR decision IN ('accept-count','keep-blocked','release','resolve-loss')");
                    table.CheckConstraint("ck_reconciliation_item_result", "result IN ('ok','missing','unexpected','duplicate','damaged')");
                    table.CheckConstraint("ck_reconciliation_item_target", "volume_id IS NOT NULL OR scanned_code IS NOT NULL");
                    table.ForeignKey(
                        name: "fk_reconciliation_item_file_asset_tenant_id_evidence_id",
                        columns: x => new { x.tenant_id, x.evidence_id },
                        principalSchema: "io",
                        principalTable: "file_asset",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reconciliation_item_membership_tenant_id_resolved_by",
                        columns: x => new { x.tenant_id, x.resolved_by },
                        principalSchema: "iam",
                        principalTable: "membership",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reconciliation_item_reconciliation_tenant_id_reconciliation",
                        columns: x => new { x.tenant_id, x.reconciliation_id },
                        principalSchema: "ops",
                        principalTable: "reconciliation",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reconciliation_item_volume_tenant_id_volume_id",
                        columns: x => new { x.tenant_id, x.volume_id },
                        principalSchema: "ops",
                        principalTable: "volume",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "transfer_volume",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    transfer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    volume_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shipment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    shipped_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    resolution = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    resolved_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_transfer_volume", x => x.id);
                    table.CheckConstraint("ck_transfer_volume_active", "NOT active OR status IN ('planned','in-transit')");
                    table.CheckConstraint("ck_transfer_volume_status", "status IN ('planned','in-transit','received','resolved')");
                    table.ForeignKey(
                        name: "fk_transfer_volume_membership_tenant_id_resolved_by",
                        columns: x => new { x.tenant_id, x.resolved_by },
                        principalSchema: "iam",
                        principalTable: "membership",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_transfer_volume_transfer_tenant_id_transfer_id",
                        columns: x => new { x.tenant_id, x.transfer_id },
                        principalSchema: "ops",
                        principalTable: "transfer",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_transfer_volume_volume_tenant_id_shipment_id_volume_id",
                        columns: x => new { x.tenant_id, x.shipment_id, x.volume_id },
                        principalSchema: "ops",
                        principalTable: "volume",
                        principalColumns: new[] { "tenant_id", "shipment_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_volume_holder",
                schema: "ops",
                table: "volume",
                columns: new[] { "tenant_id", "holder_kind", "holder_id" });

            migrationBuilder.CreateIndex(
                name: "ix_volume_holder_branch_state",
                schema: "ops",
                table: "volume",
                columns: new[] { "tenant_id", "holder_branch_id", "state" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_volume_block",
                schema: "ops",
                table: "volume",
                sql: "(blocked = (block_reason IS NOT NULL)) AND (block_reason IS NULL OR block_reason IN ('damaged','unexpected','missing','transfer'))");

            migrationBuilder.CreateIndex(
                name: "ix_dispatch_tenant_id_branch_id_depot_id",
                schema: "ops",
                table: "dispatch",
                columns: new[] { "tenant_id", "branch_id", "depot_id" });

            migrationBuilder.CreateIndex(
                name: "ix_dispatch_tenant_id_branch_id_status_created_at",
                schema: "ops",
                table: "dispatch",
                columns: new[] { "tenant_id", "branch_id", "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_dispatch_tenant_id_courier_id",
                schema: "ops",
                table: "dispatch",
                columns: new[] { "tenant_id", "courier_id" });

            migrationBuilder.CreateIndex(
                name: "ix_dispatch_tenant_id_vehicle_id",
                schema: "ops",
                table: "dispatch",
                columns: new[] { "tenant_id", "vehicle_id" });

            migrationBuilder.CreateIndex(
                name: "ux_dispatch_manifest_open",
                schema: "ops",
                table: "dispatch",
                columns: new[] { "tenant_id", "manifest_id" },
                unique: true,
                filter: "status <> 'canceled'");

            migrationBuilder.CreateIndex(
                name: "ix_reconciliation_tenant_id_actor_id",
                schema: "ops",
                table: "reconciliation",
                columns: new[] { "tenant_id", "actor_id" });

            migrationBuilder.CreateIndex(
                name: "ix_reconciliation_tenant_id_branch_id_created_at_id",
                schema: "ops",
                table: "reconciliation",
                columns: new[] { "tenant_id", "branch_id", "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_reconciliation_tenant_id_branch_id_depot_id",
                schema: "ops",
                table: "reconciliation",
                columns: new[] { "tenant_id", "branch_id", "depot_id" });

            migrationBuilder.CreateIndex(
                name: "ix_reconciliation_tenant_id_depot_id_status",
                schema: "ops",
                table: "reconciliation",
                columns: new[] { "tenant_id", "depot_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_reconciliation_item_tenant_id_evidence_id",
                schema: "ops",
                table: "reconciliation_item",
                columns: new[] { "tenant_id", "evidence_id" });

            migrationBuilder.CreateIndex(
                name: "ix_reconciliation_item_tenant_id_reconciliation_id",
                schema: "ops",
                table: "reconciliation_item",
                columns: new[] { "tenant_id", "reconciliation_id" });

            migrationBuilder.CreateIndex(
                name: "ix_reconciliation_item_tenant_id_resolved_by",
                schema: "ops",
                table: "reconciliation_item",
                columns: new[] { "tenant_id", "resolved_by" });

            migrationBuilder.CreateIndex(
                name: "ix_reconciliation_item_tenant_id_volume_id",
                schema: "ops",
                table: "reconciliation_item",
                columns: new[] { "tenant_id", "volume_id" });

            migrationBuilder.CreateIndex(
                name: "ix_transfer_tenant_id_file_id",
                schema: "ops",
                table: "transfer",
                columns: new[] { "tenant_id", "file_id" });

            migrationBuilder.CreateIndex(
                name: "ix_transfer_tenant_id_from_branch_id_from_depot_id",
                schema: "ops",
                table: "transfer",
                columns: new[] { "tenant_id", "from_branch_id", "from_depot_id" });

            migrationBuilder.CreateIndex(
                name: "ix_transfer_tenant_id_from_branch_id_status_created_at",
                schema: "ops",
                table: "transfer",
                columns: new[] { "tenant_id", "from_branch_id", "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_transfer_tenant_id_number",
                schema: "ops",
                table: "transfer",
                columns: new[] { "tenant_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_transfer_tenant_id_responsible_id",
                schema: "ops",
                table: "transfer",
                columns: new[] { "tenant_id", "responsible_id" });

            migrationBuilder.CreateIndex(
                name: "ix_transfer_tenant_id_to_branch_id_status_created_at",
                schema: "ops",
                table: "transfer",
                columns: new[] { "tenant_id", "to_branch_id", "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_transfer_tenant_id_to_branch_id_to_depot_id",
                schema: "ops",
                table: "transfer",
                columns: new[] { "tenant_id", "to_branch_id", "to_depot_id" });

            migrationBuilder.CreateIndex(
                name: "ix_transfer_volume_tenant_id_resolved_by",
                schema: "ops",
                table: "transfer_volume",
                columns: new[] { "tenant_id", "resolved_by" });

            migrationBuilder.CreateIndex(
                name: "ix_transfer_volume_tenant_id_shipment_id_volume_id",
                schema: "ops",
                table: "transfer_volume",
                columns: new[] { "tenant_id", "shipment_id", "volume_id" });

            migrationBuilder.CreateIndex(
                name: "ix_transfer_volume_tenant_id_transfer_id_volume_id",
                schema: "ops",
                table: "transfer_volume",
                columns: new[] { "tenant_id", "transfer_id", "volume_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_transfer_volume_active",
                schema: "ops",
                table: "transfer_volume",
                columns: new[] { "tenant_id", "volume_id" },
                unique: true,
                filter: "active");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "dispatch",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "reconciliation_item",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "transfer_volume",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "reconciliation",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "transfer",
                schema: "ops");

            migrationBuilder.DropIndex(
                name: "ix_volume_holder",
                schema: "ops",
                table: "volume");

            migrationBuilder.DropIndex(
                name: "ix_volume_holder_branch_state",
                schema: "ops",
                table: "volume");

            migrationBuilder.DropCheckConstraint(
                name: "ck_volume_block",
                schema: "ops",
                table: "volume");

            migrationBuilder.DropColumn(
                name: "block_reason",
                schema: "ops",
                table: "volume");

            migrationBuilder.DropColumn(
                name: "block_source_id",
                schema: "ops",
                table: "volume");

            migrationBuilder.DropColumn(
                name: "blocked",
                schema: "ops",
                table: "volume");

            migrationBuilder.DropColumn(
                name: "sorting_label",
                schema: "ops",
                table: "volume");

            migrationBuilder.DropColumn(
                name: "from_label",
                schema: "ops",
                table: "movement");

            migrationBuilder.DropColumn(
                name: "to_label",
                schema: "ops",
                table: "movement");
        }
    }
}
