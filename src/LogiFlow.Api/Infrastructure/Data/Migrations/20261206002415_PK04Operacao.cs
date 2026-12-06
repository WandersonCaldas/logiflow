using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogiFlow.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class PK04Operacao : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "ops");

            migrationBuilder.CreateTable(
                name: "pickup",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    @ref = table.Column<string>(name: "ref", type: "character varying(100)", maxLength: 100, nullable: false),
                    ref_norm = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    service_id = table.Column<Guid>(type: "uuid", nullable: false),
                    origin_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    origin_phone = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    origin_email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    window_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    window_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expected_volumes = table.Column<int>(type: "integer", nullable: false),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    courier_id = table.Column<Guid>(type: "uuid", nullable: true),
                    vehicle_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    channel = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    accepted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    collected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    collected_volumes = table.Column<int>(type: "integer", nullable: true),
                    discrepancy_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    failure_reason_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    failed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    canceled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    exception_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    exception_due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    exception_approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    charge_snapshot = table.Column<string>(type: "jsonb", nullable: true),
                    price_source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    tariff_id = table.Column<Guid>(type: "uuid", nullable: true),
                    tariff_revision = table.Column<int>(type: "integer", nullable: true),
                    event_sequence = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    origin_address = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pickup", x => x.id);
                    table.UniqueConstraint("ak_pickup_tenant_id_client_id_id", x => new { x.tenant_id, x.client_id, x.id });
                    table.UniqueConstraint("ak_pickup_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_pickup_assigned", "status <> 'assigned' OR (courier_id IS NOT NULL AND vehicle_id IS NOT NULL)");
                    table.CheckConstraint("ck_pickup_channel", "channel IN ('admin','client','import')");
                    table.CheckConstraint("ck_pickup_exception", "(exception_reason IS NULL) = (exception_due_at IS NULL)");
                    table.CheckConstraint("ck_pickup_expected", "expected_volumes > 0");
                    table.CheckConstraint("ck_pickup_price_source", "price_source IS NULL OR price_source IN ('included','tariff','explicit')");
                    table.CheckConstraint("ck_pickup_status", "status IN ('requested','scheduled','assigned','collected','failed','canceled')");
                    table.CheckConstraint("ck_pickup_window", "window_end > window_start");
                    table.ForeignKey(
                        name: "fk_pickup_branch_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalSchema: "org",
                        principalTable: "branch",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pickup_client_tenant_id_client_id",
                        columns: x => new { x.tenant_id, x.client_id },
                        principalSchema: "org",
                        principalTable: "client",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pickup_courier_tenant_id_courier_id",
                        columns: x => new { x.tenant_id, x.courier_id },
                        principalSchema: "org",
                        principalTable: "courier",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pickup_service_version_tenant_id_service_id",
                        columns: x => new { x.tenant_id, x.service_id },
                        principalSchema: "org",
                        principalTable: "service_version",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pickup_tariff_tenant_id_tariff_id",
                        columns: x => new { x.tenant_id, x.tariff_id },
                        principalSchema: "billing",
                        principalTable: "tariff",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pickup_vehicle_tenant_id_branch_id_vehicle_id",
                        columns: x => new { x.tenant_id, x.branch_id, x.vehicle_id },
                        principalSchema: "org",
                        principalTable: "vehicle",
                        principalColumns: new[] { "tenant_id", "branch_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "shipment",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    @ref = table.Column<string>(name: "ref", type: "character varying(100)", maxLength: 100, nullable: false),
                    ref_norm = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    tracking_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    service_id = table.Column<Guid>(type: "uuid", nullable: false),
                    origin_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    origin_phone = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    origin_email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    destination_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    destination_phone = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    destination_email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    recipient_id = table.Column<Guid>(type: "uuid", nullable: true),
                    window_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    window_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    extra_codes = table.Column<List<string>>(type: "text[]", nullable: false),
                    area_id = table.Column<Guid>(type: "uuid", nullable: true),
                    accepted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    tracking_state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    event_sequence = table.Column<long>(type: "bigint", nullable: false),
                    channel = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    canceled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    price_snapshot_id = table.Column<Guid>(type: "uuid", nullable: true),
                    exception_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    exception_due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    exception_approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    input_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    destination_address = table.Column<string>(type: "jsonb", nullable: false),
                    origin_address = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_shipment", x => x.id);
                    table.UniqueConstraint("ak_shipment_tenant_id_client_id_id", x => new { x.tenant_id, x.client_id, x.id });
                    table.UniqueConstraint("ak_shipment_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_shipment_accept", "tracking_state IN ('requested','canceled') OR (accepted_at IS NOT NULL AND price_snapshot_id IS NOT NULL)");
                    table.CheckConstraint("ck_shipment_channel", "channel IN ('admin','client','import')");
                    table.CheckConstraint("ck_shipment_exception", "(exception_reason IS NULL) = (exception_due_at IS NULL)");
                    table.CheckConstraint("ck_shipment_sequence", "event_sequence >= 0");
                    table.CheckConstraint("ck_shipment_state", "tracking_state IN ('requested','accepted','in-operation','delivered','closed-partially','returned','canceled')");
                    table.CheckConstraint("ck_shipment_window", "(window_start IS NULL) = (window_end IS NULL) AND (window_end IS NULL OR window_end > window_start)");
                    table.ForeignKey(
                        name: "fk_shipment_area_tenant_id_area_id",
                        columns: x => new { x.tenant_id, x.area_id },
                        principalSchema: "org",
                        principalTable: "area",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_shipment_branch_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalSchema: "org",
                        principalTable: "branch",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_shipment_client_tenant_id_client_id",
                        columns: x => new { x.tenant_id, x.client_id },
                        principalSchema: "org",
                        principalTable: "client",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_shipment_quote_snapshot_tenant_id_price_snapshot_id",
                        columns: x => new { x.tenant_id, x.price_snapshot_id },
                        principalSchema: "billing",
                        principalTable: "quote_snapshot",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_shipment_recipient_tenant_id_client_id_recipient_id",
                        columns: x => new { x.tenant_id, x.client_id, x.recipient_id },
                        principalSchema: "org",
                        principalTable: "recipient",
                        principalColumns: new[] { "tenant_id", "client_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_shipment_service_version_tenant_id_service_id",
                        columns: x => new { x.tenant_id, x.service_id },
                        principalSchema: "org",
                        principalTable: "service_version",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pickup_event",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pickup_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false),
                    event_type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    public_payload = table.Column<string>(type: "jsonb", nullable: true),
                    source_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pickup_event", x => x.id);
                    table.CheckConstraint("ck_pickup_event_sequence", "sequence > 0");
                    table.ForeignKey(
                        name: "fk_pickup_event_membership_tenant_id_actor_id",
                        columns: x => new { x.tenant_id, x.actor_id },
                        principalSchema: "iam",
                        principalTable: "membership",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pickup_event_pickup_tenant_id_client_id_pickup_id",
                        columns: x => new { x.tenant_id, x.client_id, x.pickup_id },
                        principalSchema: "ops",
                        principalTable: "pickup",
                        principalColumns: new[] { "tenant_id", "client_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "route_reservation",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: true),
                    route_id = table.Column<Guid>(type: "uuid", nullable: true),
                    pickup_id = table.Column<Guid>(type: "uuid", nullable: true),
                    resource_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    resource_id = table.Column<Guid>(type: "uuid", nullable: false),
                    range_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    range_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    released_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    release_reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_route_reservation", x => x.id);
                    table.CheckConstraint("ck_route_reservation_kind", "resource_kind IN ('courier','vehicle','volume','pickup')");
                    table.CheckConstraint("ck_route_reservation_origin", "(route_id IS NULL) <> (pickup_id IS NULL)");
                    table.CheckConstraint("ck_route_reservation_range", "range_end > range_start");
                    table.ForeignKey(
                        name: "fk_route_reservation_branch_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalSchema: "org",
                        principalTable: "branch",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_route_reservation_pickup_tenant_id_pickup_id",
                        columns: x => new { x.tenant_id, x.pickup_id },
                        principalSchema: "ops",
                        principalTable: "pickup",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "clock",
                schema: "sla",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shipment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    pickup_id = table.Column<Guid>(type: "uuid", nullable: true),
                    policy_id = table.Column<Guid>(type: "uuid", nullable: false),
                    policy_revision = table.Column<int>(type: "integer", nullable: false),
                    calendar_id = table.Column<Guid>(type: "uuid", nullable: false),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    original_due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    effective_due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    canceled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    timezone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    due_source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_clock", x => x.id);
                    table.CheckConstraint("ck_clock_due", "original_due_at >= starts_at AND effective_due_at >= starts_at");
                    table.CheckConstraint("ck_clock_due_source", "due_source IN ('policy','window','exception')");
                    table.CheckConstraint("ck_clock_status", "status IN ('active','paused','completed','canceled')");
                    table.CheckConstraint("ck_clock_target", "(shipment_id IS NULL) <> (pickup_id IS NULL)");
                    table.ForeignKey(
                        name: "fk_clock_pickup_tenant_id_client_id_pickup_id",
                        columns: x => new { x.tenant_id, x.client_id, x.pickup_id },
                        principalSchema: "ops",
                        principalTable: "pickup",
                        principalColumns: new[] { "tenant_id", "client_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_clock_policy_tenant_id_policy_id",
                        columns: x => new { x.tenant_id, x.policy_id },
                        principalSchema: "sla",
                        principalTable: "policy",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_clock_shipment_tenant_id_client_id_shipment_id",
                        columns: x => new { x.tenant_id, x.client_id, x.shipment_id },
                        principalSchema: "ops",
                        principalTable: "shipment",
                        principalColumns: new[] { "tenant_id", "client_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pickup_shipment",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pickup_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shipment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pickup_shipment", x => x.id);
                    table.ForeignKey(
                        name: "fk_pickup_shipment_pickup_tenant_id_client_id_pickup_id",
                        columns: x => new { x.tenant_id, x.client_id, x.pickup_id },
                        principalSchema: "ops",
                        principalTable: "pickup",
                        principalColumns: new[] { "tenant_id", "client_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pickup_shipment_shipment_tenant_id_client_id_shipment_id",
                        columns: x => new { x.tenant_id, x.client_id, x.shipment_id },
                        principalSchema: "ops",
                        principalTable: "shipment",
                        principalColumns: new[] { "tenant_id", "client_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "shipment_event",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shipment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false),
                    event_type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    public_payload = table.Column<string>(type: "jsonb", nullable: true),
                    source_id = table.Column<Guid>(type: "uuid", nullable: true),
                    corrects_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_shipment_event", x => x.id);
                    table.CheckConstraint("ck_shipment_event_sequence", "sequence > 0");
                    table.ForeignKey(
                        name: "fk_shipment_event_membership_tenant_id_actor_id",
                        columns: x => new { x.tenant_id, x.actor_id },
                        principalSchema: "iam",
                        principalTable: "membership",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_shipment_event_shipment_tenant_id_client_id_shipment_id",
                        columns: x => new { x.tenant_id, x.client_id, x.shipment_id },
                        principalSchema: "ops",
                        principalTable: "shipment",
                        principalColumns: new[] { "tenant_id", "client_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "movement",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    volume_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shipment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false),
                    from_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    from_id = table.Column<Guid>(type: "uuid", nullable: true),
                    from_branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    to_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    to_id = table.Column<Guid>(type: "uuid", nullable: true),
                    to_branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    action = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    source_type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reverses_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    evidence_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_movement", x => x.id);
                    table.UniqueConstraint("ak_movements_tenant_id_volume_id_id", x => new { x.tenant_id, x.volume_id, x.id });
                    table.CheckConstraint("ck_movement_holder_ids", "(to_kind IN ('none','recipient','returned','lost') OR to_id IS NOT NULL) AND sequence > 0");
                    table.CheckConstraint("ck_movement_holders", "from_kind IN ('none','depot','courier','transfer','recipient','returned','lost') AND to_kind IN ('none','depot','courier','transfer','recipient','returned','lost')");
                    table.ForeignKey(
                        name: "fk_movement_file_asset_tenant_id_evidence_id",
                        columns: x => new { x.tenant_id, x.evidence_id },
                        principalSchema: "io",
                        principalTable: "file_asset",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_movement_membership_tenant_id_actor_id",
                        columns: x => new { x.tenant_id, x.actor_id },
                        principalSchema: "iam",
                        principalTable: "membership",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_movement_reverses",
                        columns: x => new { x.tenant_id, x.volume_id, x.reverses_id },
                        principalSchema: "ops",
                        principalTable: "movement",
                        principalColumns: new[] { "tenant_id", "volume_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "volume",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shipment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ordinal = table.Column<int>(type: "integer", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    weight_kg = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    length_cm = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    width_cm = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    height_cm = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    current_movement_id = table.Column<Guid>(type: "uuid", nullable: true),
                    holder_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    holder_id = table.Column<Guid>(type: "uuid", nullable: true),
                    holder_branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    last_movement_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_volume", x => x.id);
                    table.UniqueConstraint("ak_volume_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.UniqueConstraint("ak_volume_tenant_id_shipment_id_id", x => new { x.tenant_id, x.shipment_id, x.id });
                    table.CheckConstraint("ck_volume_holder", "holder_kind IN ('none','depot','courier','transfer','recipient','returned','lost')");
                    table.CheckConstraint("ck_volume_measures", "ordinal > 0 AND weight_kg > 0 AND length_cm > 0 AND width_cm > 0 AND height_cm > 0");
                    table.CheckConstraint("ck_volume_state", "state IN ('no-custody','at-depot','with-courier','in-transfer','delivered','returned','lost')");
                    table.ForeignKey(
                        name: "fk_volume_branch_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalSchema: "org",
                        principalTable: "branch",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_volume_current_movement",
                        columns: x => new { x.tenant_id, x.id, x.current_movement_id },
                        principalSchema: "ops",
                        principalTable: "movement",
                        principalColumns: new[] { "tenant_id", "volume_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_volume_shipment_tenant_id_client_id_shipment_id",
                        columns: x => new { x.tenant_id, x.client_id, x.shipment_id },
                        principalSchema: "ops",
                        principalTable: "shipment",
                        principalColumns: new[] { "tenant_id", "client_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "operational_document",
                schema: "io",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shipment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    volume_id = table.Column<Guid>(type: "uuid", nullable: true),
                    file_id = table.Column<Guid>(type: "uuid", nullable: true),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    format = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    template_version = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    job_id = table.Column<Guid>(type: "uuid", nullable: true),
                    issued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_operational_document", x => x.id);
                    table.CheckConstraint("ck_operational_document_file", "status <> 'active' OR file_id IS NOT NULL");
                    table.CheckConstraint("ck_operational_document_kind", "kind IN ('waybill','label') AND format IN ('a4','label100x150')");
                    table.CheckConstraint("ck_operational_document_status", "status IN ('pending','active','superseded','canceled','failed')");
                    table.CheckConstraint("ck_operational_document_volume", "(kind = 'label') = (volume_id IS NOT NULL) AND revision > 0");
                    table.ForeignKey(
                        name: "fk_operational_document_file_asset_tenant_id_file_id",
                        columns: x => new { x.tenant_id, x.file_id },
                        principalSchema: "io",
                        principalTable: "file_asset",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_operational_document_shipment_tenant_id_client_id_shipment_",
                        columns: x => new { x.tenant_id, x.client_id, x.shipment_id },
                        principalSchema: "ops",
                        principalTable: "shipment",
                        principalColumns: new[] { "tenant_id", "client_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_operational_document_volume_tenant_id_shipment_id_volume_id",
                        columns: x => new { x.tenant_id, x.shipment_id, x.volume_id },
                        principalSchema: "ops",
                        principalTable: "volume",
                        principalColumns: new[] { "tenant_id", "shipment_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "volume_branch_access",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    volume_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shipment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    active_handling = table.Column<bool>(type: "boolean", nullable: false),
                    first_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_volume_branch_access", x => x.id);
                    table.ForeignKey(
                        name: "fk_volume_branch_access_branch_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalSchema: "org",
                        principalTable: "branch",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_volume_branch_access_volume_tenant_id_shipment_id_volume_id",
                        columns: x => new { x.tenant_id, x.shipment_id, x.volume_id },
                        principalSchema: "ops",
                        principalTable: "volume",
                        principalColumns: new[] { "tenant_id", "shipment_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_clock_tenant_id_client_id_pickup_id",
                schema: "sla",
                table: "clock",
                columns: new[] { "tenant_id", "client_id", "pickup_id" });

            migrationBuilder.CreateIndex(
                name: "ix_clock_tenant_id_client_id_shipment_id",
                schema: "sla",
                table: "clock",
                columns: new[] { "tenant_id", "client_id", "shipment_id" });

            migrationBuilder.CreateIndex(
                name: "ix_clock_tenant_id_pickup_id",
                schema: "sla",
                table: "clock",
                columns: new[] { "tenant_id", "pickup_id" },
                unique: true,
                filter: "pickup_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_clock_tenant_id_policy_id",
                schema: "sla",
                table: "clock",
                columns: new[] { "tenant_id", "policy_id" });

            migrationBuilder.CreateIndex(
                name: "ix_clock_tenant_id_shipment_id",
                schema: "sla",
                table: "clock",
                columns: new[] { "tenant_id", "shipment_id" },
                unique: true,
                filter: "shipment_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_clock_tenant_id_status_effective_due_at",
                schema: "sla",
                table: "clock",
                columns: new[] { "tenant_id", "status", "effective_due_at" });

            migrationBuilder.CreateIndex(
                name: "ix_movement_tenant_id_actor_id",
                schema: "ops",
                table: "movement",
                columns: new[] { "tenant_id", "actor_id" });

            migrationBuilder.CreateIndex(
                name: "ix_movement_tenant_id_evidence_id",
                schema: "ops",
                table: "movement",
                columns: new[] { "tenant_id", "evidence_id" });

            migrationBuilder.CreateIndex(
                name: "ix_movement_tenant_id_reverses_id",
                schema: "ops",
                table: "movement",
                columns: new[] { "tenant_id", "reverses_id" },
                unique: true,
                filter: "reverses_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_movement_tenant_id_shipment_id_occurred_at",
                schema: "ops",
                table: "movement",
                columns: new[] { "tenant_id", "shipment_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_movement_tenant_id_shipment_id_volume_id",
                schema: "ops",
                table: "movement",
                columns: new[] { "tenant_id", "shipment_id", "volume_id" });

            migrationBuilder.CreateIndex(
                name: "ix_movement_tenant_id_volume_id_reverses_id",
                schema: "ops",
                table: "movement",
                columns: new[] { "tenant_id", "volume_id", "reverses_id" });

            migrationBuilder.CreateIndex(
                name: "ix_movement_tenant_id_volume_id_sequence",
                schema: "ops",
                table: "movement",
                columns: new[] { "tenant_id", "volume_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_movement_source",
                schema: "ops",
                table: "movement",
                columns: new[] { "tenant_id", "volume_id", "source_type", "source_id", "action" },
                unique: true,
                filter: "source_id IS NOT NULL AND reverses_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_operational_document_tenant_id_branch_id_status_created_at",
                schema: "io",
                table: "operational_document",
                columns: new[] { "tenant_id", "branch_id", "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_operational_document_tenant_id_client_id_shipment_id",
                schema: "io",
                table: "operational_document",
                columns: new[] { "tenant_id", "client_id", "shipment_id" });

            migrationBuilder.CreateIndex(
                name: "ix_operational_document_tenant_id_file_id",
                schema: "io",
                table: "operational_document",
                columns: new[] { "tenant_id", "file_id" });

            migrationBuilder.CreateIndex(
                name: "ix_operational_document_tenant_id_shipment_id_volume_id",
                schema: "io",
                table: "operational_document",
                columns: new[] { "tenant_id", "shipment_id", "volume_id" });

            migrationBuilder.CreateIndex(
                name: "ux_operational_document_active",
                schema: "io",
                table: "operational_document",
                columns: new[] { "tenant_id", "shipment_id", "kind", "volume_id", "format" },
                unique: true,
                filter: "status = 'active'")
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ux_operational_document_revision",
                schema: "io",
                table: "operational_document",
                columns: new[] { "tenant_id", "shipment_id", "kind", "volume_id", "format", "revision" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_pickup_tenant_id_branch_id_status_window_start",
                schema: "ops",
                table: "pickup",
                columns: new[] { "tenant_id", "branch_id", "status", "window_start" });

            migrationBuilder.CreateIndex(
                name: "ix_pickup_tenant_id_branch_id_vehicle_id",
                schema: "ops",
                table: "pickup",
                columns: new[] { "tenant_id", "branch_id", "vehicle_id" });

            migrationBuilder.CreateIndex(
                name: "ix_pickup_tenant_id_client_id_created_at_id",
                schema: "ops",
                table: "pickup",
                columns: new[] { "tenant_id", "client_id", "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_pickup_tenant_id_client_id_ref_norm",
                schema: "ops",
                table: "pickup",
                columns: new[] { "tenant_id", "client_id", "ref_norm" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pickup_tenant_id_courier_id",
                schema: "ops",
                table: "pickup",
                columns: new[] { "tenant_id", "courier_id" });

            migrationBuilder.CreateIndex(
                name: "ix_pickup_tenant_id_service_id",
                schema: "ops",
                table: "pickup",
                columns: new[] { "tenant_id", "service_id" });

            migrationBuilder.CreateIndex(
                name: "ix_pickup_tenant_id_tariff_id",
                schema: "ops",
                table: "pickup",
                columns: new[] { "tenant_id", "tariff_id" });

            migrationBuilder.CreateIndex(
                name: "ix_pickup_event_tenant_id_actor_id",
                schema: "ops",
                table: "pickup_event",
                columns: new[] { "tenant_id", "actor_id" });

            migrationBuilder.CreateIndex(
                name: "ix_pickup_event_tenant_id_client_id_pickup_id",
                schema: "ops",
                table: "pickup_event",
                columns: new[] { "tenant_id", "client_id", "pickup_id" });

            migrationBuilder.CreateIndex(
                name: "ix_pickup_event_tenant_id_pickup_id_sequence",
                schema: "ops",
                table: "pickup_event",
                columns: new[] { "tenant_id", "pickup_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pickup_shipment_tenant_id_client_id_pickup_id",
                schema: "ops",
                table: "pickup_shipment",
                columns: new[] { "tenant_id", "client_id", "pickup_id" });

            migrationBuilder.CreateIndex(
                name: "ix_pickup_shipment_tenant_id_client_id_shipment_id",
                schema: "ops",
                table: "pickup_shipment",
                columns: new[] { "tenant_id", "client_id", "shipment_id" });

            migrationBuilder.CreateIndex(
                name: "ix_pickup_shipment_tenant_id_pickup_id",
                schema: "ops",
                table: "pickup_shipment",
                columns: new[] { "tenant_id", "pickup_id" });

            migrationBuilder.CreateIndex(
                name: "ux_pickup_shipment_active",
                schema: "ops",
                table: "pickup_shipment",
                columns: new[] { "tenant_id", "shipment_id" },
                unique: true,
                filter: "active");

            migrationBuilder.CreateIndex(
                name: "ix_route_reservation_tenant_id_branch_id",
                schema: "ops",
                table: "route_reservation",
                columns: new[] { "tenant_id", "branch_id" });

            migrationBuilder.CreateIndex(
                name: "ix_route_reservation_tenant_id_pickup_id",
                schema: "ops",
                table: "route_reservation",
                columns: new[] { "tenant_id", "pickup_id" });

            migrationBuilder.CreateIndex(
                name: "ix_route_reservation_tenant_id_route_id",
                schema: "ops",
                table: "route_reservation",
                columns: new[] { "tenant_id", "route_id" });

            migrationBuilder.CreateIndex(
                name: "ux_route_reservation_item_active",
                schema: "ops",
                table: "route_reservation",
                columns: new[] { "tenant_id", "resource_kind", "resource_id" },
                unique: true,
                filter: "active AND resource_kind IN ('volume','pickup')");

            migrationBuilder.CreateIndex(
                name: "ix_shipment_tenant_id_area_id",
                schema: "ops",
                table: "shipment",
                columns: new[] { "tenant_id", "area_id" });

            migrationBuilder.CreateIndex(
                name: "ix_shipment_tenant_id_branch_id_tracking_state_created_at_id",
                schema: "ops",
                table: "shipment",
                columns: new[] { "tenant_id", "branch_id", "tracking_state", "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_shipment_tenant_id_client_id_created_at_id",
                schema: "ops",
                table: "shipment",
                columns: new[] { "tenant_id", "client_id", "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_shipment_tenant_id_client_id_recipient_id",
                schema: "ops",
                table: "shipment",
                columns: new[] { "tenant_id", "client_id", "recipient_id" });

            migrationBuilder.CreateIndex(
                name: "ix_shipment_tenant_id_client_id_ref_norm",
                schema: "ops",
                table: "shipment",
                columns: new[] { "tenant_id", "client_id", "ref_norm" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_shipment_tenant_id_price_snapshot_id",
                schema: "ops",
                table: "shipment",
                columns: new[] { "tenant_id", "price_snapshot_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_shipment_tenant_id_service_id",
                schema: "ops",
                table: "shipment",
                columns: new[] { "tenant_id", "service_id" });

            migrationBuilder.CreateIndex(
                name: "ix_shipment_tracking_code",
                schema: "ops",
                table: "shipment",
                column: "tracking_code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_shipment_event_tenant_id_actor_id",
                schema: "ops",
                table: "shipment_event",
                columns: new[] { "tenant_id", "actor_id" });

            migrationBuilder.CreateIndex(
                name: "ix_shipment_event_tenant_id_client_id_shipment_id",
                schema: "ops",
                table: "shipment_event",
                columns: new[] { "tenant_id", "client_id", "shipment_id" });

            migrationBuilder.CreateIndex(
                name: "ix_shipment_event_tenant_id_shipment_id_occurred_at",
                schema: "ops",
                table: "shipment_event",
                columns: new[] { "tenant_id", "shipment_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_shipment_event_tenant_id_shipment_id_sequence",
                schema: "ops",
                table: "shipment_event",
                columns: new[] { "tenant_id", "shipment_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_volume_code",
                schema: "ops",
                table: "volume",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_volume_tenant_id_branch_id",
                schema: "ops",
                table: "volume",
                columns: new[] { "tenant_id", "branch_id" });

            migrationBuilder.CreateIndex(
                name: "ix_volume_tenant_id_client_id_shipment_id",
                schema: "ops",
                table: "volume",
                columns: new[] { "tenant_id", "client_id", "shipment_id" });

            migrationBuilder.CreateIndex(
                name: "ix_volume_tenant_id_id_current_movement_id",
                schema: "ops",
                table: "volume",
                columns: new[] { "tenant_id", "id", "current_movement_id" });

            migrationBuilder.CreateIndex(
                name: "ix_volume_tenant_id_shipment_id_ordinal",
                schema: "ops",
                table: "volume",
                columns: new[] { "tenant_id", "shipment_id", "ordinal" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_volume_branch_access_tenant_id_branch_id_shipment_id",
                schema: "ops",
                table: "volume_branch_access",
                columns: new[] { "tenant_id", "branch_id", "shipment_id" });

            migrationBuilder.CreateIndex(
                name: "ix_volume_branch_access_tenant_id_shipment_id_volume_id",
                schema: "ops",
                table: "volume_branch_access",
                columns: new[] { "tenant_id", "shipment_id", "volume_id" });

            migrationBuilder.CreateIndex(
                name: "ix_volume_branch_access_tenant_id_volume_id_branch_id",
                schema: "ops",
                table: "volume_branch_access",
                columns: new[] { "tenant_id", "volume_id", "branch_id" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_movement_volume_tenant_id_shipment_id_volume_id",
                schema: "ops",
                table: "movement",
                columns: new[] { "tenant_id", "shipment_id", "volume_id" },
                principalSchema: "ops",
                principalTable: "volume",
                principalColumns: new[] { "tenant_id", "shipment_id", "id" },
                onDelete: ReferentialAction.Restrict);

            // M14 · índice comum de reserva de frota: o mesmo entregador/veículo não tem duas reservas ativas sobrepostas
            // (intervalo semiaberto). Conflito → 23P01 → 409 RECURSO_RESERVADO.
            migrationBuilder.Sql("""
                ALTER TABLE ops.route_reservation ADD CONSTRAINT ex_route_reservation_fleet
                EXCLUDE USING gist (tenant_id WITH =, resource_kind WITH =, resource_id WITH =, tstzrange(range_start, range_end, '[)') WITH &&)
                WHERE (active AND resource_kind IN ('courier', 'vehicle'));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE ops.route_reservation DROP CONSTRAINT IF EXISTS ex_route_reservation_fleet;");

            migrationBuilder.DropForeignKey(
                name: "fk_volume_shipment_tenant_id_client_id_shipment_id",
                schema: "ops",
                table: "volume");

            migrationBuilder.DropForeignKey(
                name: "fk_movement_volume_tenant_id_shipment_id_volume_id",
                schema: "ops",
                table: "movement");

            migrationBuilder.DropTable(
                name: "clock",
                schema: "sla");

            migrationBuilder.DropTable(
                name: "operational_document",
                schema: "io");

            migrationBuilder.DropTable(
                name: "pickup_event",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "pickup_shipment",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "route_reservation",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "shipment_event",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "volume_branch_access",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "pickup",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "shipment",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "volume",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "movement",
                schema: "ops");
        }
    }
}
