using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogiFlow.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class PK08Roteirizacao : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "optimization",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    service_date = table.Column<DateOnly>(type: "date", nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    input_json = table.Column<string>(type: "jsonb", nullable: false),
                    fingerprint_json = table.Column<string>(type: "jsonb", nullable: false),
                    policy_version = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    engine_version = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    proposal_json = table.Column<string>(type: "jsonb", nullable: true),
                    duration_ms = table.Column<int>(type: "integer", nullable: true),
                    applied_route_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_optimization", x => x.id);
                    table.UniqueConstraint("ak_optimizations_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_optimization_state", "state IN ('queued','running','completed','partial','failed','canceled','expired')");
                    table.ForeignKey(
                        name: "fk_optimization_branch_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalSchema: "org",
                        principalTable: "branch",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "route",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    service_date = table.Column<DateOnly>(type: "date", nullable: false),
                    start_depot_id = table.Column<Guid>(type: "uuid", nullable: false),
                    end_depot_id = table.Column<Guid>(type: "uuid", nullable: false),
                    courier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vehicle_id = table.Column<Guid>(type: "uuid", nullable: false),
                    window_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    window_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    manual_return_minutes = table.Column<int>(type: "integer", nullable: true),
                    return_travel_minutes = table.Column<int>(type: "integer", nullable: false),
                    return_km_estimate = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    total_minutes = table.Column<int>(type: "integer", nullable: false),
                    stops_count = table.Column<int>(type: "integer", nullable: false),
                    volume_count = table.Column<int>(type: "integer", nullable: false),
                    peak_kg = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    peak_cubic_m = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    peak_volumes = table.Column<int>(type: "integer", nullable: false),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    engine_version = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    optimization_id = table.Column<Guid>(type: "uuid", nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    canceled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    status_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    breaks = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_route", x => x.id);
                    table.UniqueConstraint("ak_route_tenant_id_branch_id_id", x => new { x.tenant_id, x.branch_id, x.id });
                    table.UniqueConstraint("ak_route_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_route_minutes", "return_travel_minutes >= 0 AND total_minutes >= 0 AND (manual_return_minutes IS NULL OR manual_return_minutes >= 0)");
                    table.CheckConstraint("ck_route_published", "status IN ('draft','canceled') OR published_at IS NOT NULL");
                    table.CheckConstraint("ck_route_status", "status IN ('draft','published','executing','completed','canceled')");
                    table.CheckConstraint("ck_route_window", "window_end > window_start");
                    table.ForeignKey(
                        name: "fk_route_branch_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalSchema: "org",
                        principalTable: "branch",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_route_courier_tenant_id_courier_id",
                        columns: x => new { x.tenant_id, x.courier_id },
                        principalSchema: "org",
                        principalTable: "courier",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_route_depot_tenant_id_branch_id_end_depot_id",
                        columns: x => new { x.tenant_id, x.branch_id, x.end_depot_id },
                        principalSchema: "org",
                        principalTable: "depot",
                        principalColumns: new[] { "tenant_id", "branch_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_route_depot_tenant_id_branch_id_start_depot_id",
                        columns: x => new { x.tenant_id, x.branch_id, x.start_depot_id },
                        principalSchema: "org",
                        principalTable: "depot",
                        principalColumns: new[] { "tenant_id", "branch_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_route_optimizations_tenant_id_optimization_id",
                        columns: x => new { x.tenant_id, x.optimization_id },
                        principalSchema: "ops",
                        principalTable: "optimization",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_route_vehicle_tenant_id_branch_id_vehicle_id",
                        columns: x => new { x.tenant_id, x.branch_id, x.vehicle_id },
                        principalSchema: "org",
                        principalTable: "vehicle",
                        principalColumns: new[] { "tenant_id", "branch_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "manifest",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    route_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    current_revision = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    released_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    dispatch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    canceled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    finish_notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    totals_json = table.Column<string>(type: "jsonb", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_manifest", x => x.id);
                    table.UniqueConstraint("ak_manifest_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_manifest_closed", "status NOT IN ('closed','executing','finished') OR closed_at IS NOT NULL");
                    table.CheckConstraint("ck_manifest_finished", "(status = 'finished') = (finished_at IS NOT NULL)");
                    table.CheckConstraint("ck_manifest_revision", "current_revision > 0");
                    table.CheckConstraint("ck_manifest_status", "status IN ('draft','closed','executing','finished','canceled')");
                    table.ForeignKey(
                        name: "fk_manifest_route_tenant_id_branch_id_route_id",
                        columns: x => new { x.tenant_id, x.branch_id, x.route_id },
                        principalSchema: "ops",
                        principalTable: "route",
                        principalColumns: new[] { "tenant_id", "branch_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stop",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: true),
                    route_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ordinal = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    pickup_id = table.Column<Guid>(type: "uuid", nullable: true),
                    shipment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    depot_id = table.Column<Guid>(type: "uuid", nullable: true),
                    window_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    window_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    lat = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: true),
                    lng = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: true),
                    manual_travel_minutes = table.Column<int>(type: "integer", nullable: true),
                    travel_minutes = table.Column<int>(type: "integer", nullable: false),
                    km_estimate = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    service_minutes = table.Column<int>(type: "integer", nullable: false),
                    eta = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    outcome_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stop", x => x.id);
                    table.UniqueConstraint("ak_stop_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.UniqueConstraint("ak_stop_tenant_id_route_id_id", x => new { x.tenant_id, x.route_id, x.id });
                    table.CheckConstraint("ck_stop_coordinates", "(lat IS NULL) = (lng IS NULL) AND (lat IS NULL OR (lat BETWEEN -90 AND 90 AND lng BETWEEN -180 AND 180))");
                    table.CheckConstraint("ck_stop_kind", "kind IN ('pickup','delivery','return')");
                    table.CheckConstraint("ck_stop_status", "status IN ('planned','executed','failed')");
                    table.CheckConstraint("ck_stop_target", "(kind = 'pickup') = (pickup_id IS NOT NULL) AND (kind = 'delivery') = (shipment_id IS NOT NULL) AND (kind = 'return') = (depot_id IS NOT NULL) AND (kind = 'return') = (client_id IS NULL)");
                    table.CheckConstraint("ck_stop_values", "ordinal > 0 AND window_end > window_start AND travel_minutes >= 0 AND service_minutes >= 0 AND (manual_travel_minutes IS NULL OR manual_travel_minutes >= 0)");
                    table.ForeignKey(
                        name: "fk_stop_depot_tenant_id_branch_id_depot_id",
                        columns: x => new { x.tenant_id, x.branch_id, x.depot_id },
                        principalSchema: "org",
                        principalTable: "depot",
                        principalColumns: new[] { "tenant_id", "branch_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stop_pickup_tenant_id_client_id_pickup_id",
                        columns: x => new { x.tenant_id, x.client_id, x.pickup_id },
                        principalSchema: "ops",
                        principalTable: "pickup",
                        principalColumns: new[] { "tenant_id", "client_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stop_route_tenant_id_branch_id_route_id",
                        columns: x => new { x.tenant_id, x.branch_id, x.route_id },
                        principalSchema: "ops",
                        principalTable: "route",
                        principalColumns: new[] { "tenant_id", "branch_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stop_shipment_tenant_id_client_id_shipment_id",
                        columns: x => new { x.tenant_id, x.client_id, x.shipment_id },
                        principalSchema: "ops",
                        principalTable: "shipment",
                        principalColumns: new[] { "tenant_id", "client_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "manifest_revision",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    manifest_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    snapshot_json = table.Column<string>(type: "jsonb", nullable: false),
                    file_id = table.Column<Guid>(type: "uuid", nullable: true),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    closed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    superseded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_manifest_revision", x => x.id);
                    table.CheckConstraint("ck_manifest_revision_values", "revision > 0 AND (superseded_at IS NULL OR superseded_at >= closed_at)");
                    table.ForeignKey(
                        name: "fk_manifest_revision_file_asset_tenant_id_file_id",
                        columns: x => new { x.tenant_id, x.file_id },
                        principalSchema: "io",
                        principalTable: "file_asset",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_manifest_revision_manifest_tenant_id_manifest_id",
                        columns: x => new { x.tenant_id, x.manifest_id },
                        principalSchema: "ops",
                        principalTable: "manifest",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stop_volume",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    route_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stop_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shipment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    volume_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stop_volume", x => x.id);
                    table.ForeignKey(
                        name: "fk_stop_volume_shipment_tenant_id_client_id_shipment_id",
                        columns: x => new { x.tenant_id, x.client_id, x.shipment_id },
                        principalSchema: "ops",
                        principalTable: "shipment",
                        principalColumns: new[] { "tenant_id", "client_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stop_volume_stop_tenant_id_route_id_stop_id",
                        columns: x => new { x.tenant_id, x.route_id, x.stop_id },
                        principalSchema: "ops",
                        principalTable: "stop",
                        principalColumns: new[] { "tenant_id", "route_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_stop_volume_volume_tenant_id_shipment_id_volume_id",
                        columns: x => new { x.tenant_id, x.shipment_id, x.volume_id },
                        principalSchema: "ops",
                        principalTable: "volume",
                        principalColumns: new[] { "tenant_id", "shipment_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_manifest_tenant_id_branch_id_route_id",
                schema: "ops",
                table: "manifest",
                columns: new[] { "tenant_id", "branch_id", "route_id" });

            migrationBuilder.CreateIndex(
                name: "ix_manifest_tenant_id_branch_id_status_created_at",
                schema: "ops",
                table: "manifest",
                columns: new[] { "tenant_id", "branch_id", "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ux_manifest_number",
                schema: "ops",
                table: "manifest",
                columns: new[] { "tenant_id", "branch_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_manifest_route_active",
                schema: "ops",
                table: "manifest",
                columns: new[] { "tenant_id", "route_id" },
                unique: true,
                filter: "status IN ('draft','closed','executing')");

            migrationBuilder.CreateIndex(
                name: "ix_manifest_revision_tenant_id_file_id",
                schema: "ops",
                table: "manifest_revision",
                columns: new[] { "tenant_id", "file_id" });

            migrationBuilder.CreateIndex(
                name: "ux_manifest_revision",
                schema: "ops",
                table: "manifest_revision",
                columns: new[] { "tenant_id", "manifest_id", "revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_optimization_tenant_id_branch_id_requested_at",
                schema: "ops",
                table: "optimization",
                columns: new[] { "tenant_id", "branch_id", "requested_at" });

            migrationBuilder.CreateIndex(
                name: "ix_route_tenant_id_branch_id_end_depot_id",
                schema: "ops",
                table: "route",
                columns: new[] { "tenant_id", "branch_id", "end_depot_id" });

            migrationBuilder.CreateIndex(
                name: "ix_route_tenant_id_branch_id_service_date_status",
                schema: "ops",
                table: "route",
                columns: new[] { "tenant_id", "branch_id", "service_date", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_route_tenant_id_branch_id_start_depot_id",
                schema: "ops",
                table: "route",
                columns: new[] { "tenant_id", "branch_id", "start_depot_id" });

            migrationBuilder.CreateIndex(
                name: "ix_route_tenant_id_branch_id_vehicle_id",
                schema: "ops",
                table: "route",
                columns: new[] { "tenant_id", "branch_id", "vehicle_id" });

            migrationBuilder.CreateIndex(
                name: "ix_route_tenant_id_courier_id_window_start",
                schema: "ops",
                table: "route",
                columns: new[] { "tenant_id", "courier_id", "window_start" });

            migrationBuilder.CreateIndex(
                name: "ix_route_tenant_id_optimization_id",
                schema: "ops",
                table: "route",
                columns: new[] { "tenant_id", "optimization_id" });

            migrationBuilder.CreateIndex(
                name: "ix_route_tenant_id_vehicle_id_window_start",
                schema: "ops",
                table: "route",
                columns: new[] { "tenant_id", "vehicle_id", "window_start" });

            migrationBuilder.CreateIndex(
                name: "ix_stop_tenant_id_branch_id_depot_id",
                schema: "ops",
                table: "stop",
                columns: new[] { "tenant_id", "branch_id", "depot_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stop_tenant_id_branch_id_route_id",
                schema: "ops",
                table: "stop",
                columns: new[] { "tenant_id", "branch_id", "route_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stop_tenant_id_client_id_pickup_id",
                schema: "ops",
                table: "stop",
                columns: new[] { "tenant_id", "client_id", "pickup_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stop_tenant_id_client_id_shipment_id",
                schema: "ops",
                table: "stop",
                columns: new[] { "tenant_id", "client_id", "shipment_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stop_tenant_id_pickup_id",
                schema: "ops",
                table: "stop",
                columns: new[] { "tenant_id", "pickup_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stop_tenant_id_shipment_id",
                schema: "ops",
                table: "stop",
                columns: new[] { "tenant_id", "shipment_id" });

            migrationBuilder.CreateIndex(
                name: "ux_stop_route_ordinal",
                schema: "ops",
                table: "stop",
                columns: new[] { "tenant_id", "route_id", "ordinal" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stop_volume_tenant_id_client_id_shipment_id",
                schema: "ops",
                table: "stop_volume",
                columns: new[] { "tenant_id", "client_id", "shipment_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stop_volume_tenant_id_route_id_stop_id",
                schema: "ops",
                table: "stop_volume",
                columns: new[] { "tenant_id", "route_id", "stop_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stop_volume_tenant_id_route_id_volume_id",
                schema: "ops",
                table: "stop_volume",
                columns: new[] { "tenant_id", "route_id", "volume_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stop_volume_tenant_id_shipment_id_volume_id",
                schema: "ops",
                table: "stop_volume",
                columns: new[] { "tenant_id", "shipment_id", "volume_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stop_volume_tenant_id_stop_id",
                schema: "ops",
                table: "stop_volume",
                columns: new[] { "tenant_id", "stop_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stop_volume_tenant_id_volume_id",
                schema: "ops",
                table: "stop_volume",
                columns: new[] { "tenant_id", "volume_id" });

            migrationBuilder.AddForeignKey(
                name: "fk_route_reservation_route_tenant_id_route_id",
                schema: "ops",
                table: "route_reservation",
                columns: new[] { "tenant_id", "route_id" },
                principalSchema: "ops",
                principalTable: "route",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_route_reservation_route_tenant_id_route_id",
                schema: "ops",
                table: "route_reservation");

            migrationBuilder.DropTable(
                name: "manifest_revision",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "stop_volume",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "manifest",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "stop",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "route",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "optimization",
                schema: "ops");
        }
    }
}
