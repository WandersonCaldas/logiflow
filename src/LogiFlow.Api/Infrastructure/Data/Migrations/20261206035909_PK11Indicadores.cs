using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogiFlow.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class PK11Indicadores : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "alerted_at",
                schema: "sla",
                table: "clock",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "paused_minutes",
                schema: "sla",
                table: "clock",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "risk_at",
                schema: "sla",
                table: "clock",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "ak_clock_tenant_id_id",
                schema: "sla",
                table: "clock",
                columns: new[] { "tenant_id", "id" });

            migrationBuilder.CreateTable(
                name: "pause",
                schema: "sla",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    clock_id = table.Column<Guid>(type: "uuid", nullable: false),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reason_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    reason_label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    resumed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    resume_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    frozen_minutes = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pause", x => x.id);
                    table.CheckConstraint("ck_pause_frozen", "frozen_minutes IS NULL OR frozen_minutes >= 0");
                    table.CheckConstraint("ck_pause_interval", "ends_at IS NULL OR ends_at >= starts_at");
                    table.ForeignKey(
                        name: "fk_pause_clock_tenant_id_clock_id",
                        columns: x => new { x.tenant_id, x.clock_id },
                        principalSchema: "sla",
                        principalTable: "clock",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_volume_tenant_client_state",
                schema: "ops",
                table: "volume",
                columns: new[] { "tenant_id", "client_id", "state" });

            migrationBuilder.CreateIndex(
                name: "ix_volume_tenant_state_holder_branch",
                schema: "ops",
                table: "volume",
                columns: new[] { "tenant_id", "state", "holder_branch_id" });

            migrationBuilder.CreateIndex(
                name: "ix_shipment_event_tenant_recorded",
                schema: "ops",
                table: "shipment_event",
                columns: new[] { "tenant_id", "recorded_at" });

            migrationBuilder.CreateIndex(
                name: "ix_shipment_tenant_created",
                schema: "ops",
                table: "shipment",
                columns: new[] { "tenant_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_pickup_tenant_client_window",
                schema: "ops",
                table: "pickup",
                columns: new[] { "tenant_id", "client_id", "window_start" });

            migrationBuilder.CreateIndex(
                name: "ix_pickup_tenant_window",
                schema: "ops",
                table: "pickup",
                columns: new[] { "tenant_id", "window_start", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_incident_tenant_client_occurred",
                schema: "ops",
                table: "incident",
                columns: new[] { "tenant_id", "client_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_incident_tenant_occurred",
                schema: "ops",
                table: "incident",
                columns: new[] { "tenant_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_dispatch_tenant_status",
                schema: "ops",
                table: "dispatch",
                columns: new[] { "tenant_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_delivery_attempt_shipment_occurred",
                schema: "ops",
                table: "delivery_attempt",
                columns: new[] { "tenant_id", "shipment_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_delivery_attempt_tenant_occurred",
                schema: "ops",
                table: "delivery_attempt",
                columns: new[] { "tenant_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_clock_tenant_client_starts",
                schema: "sla",
                table: "clock",
                columns: new[] { "tenant_id", "client_id", "starts_at" });

            migrationBuilder.CreateIndex(
                name: "ix_clock_tenant_completed",
                schema: "sla",
                table: "clock",
                columns: new[] { "tenant_id", "completed_at" },
                filter: "completed_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_clock_tenant_starts",
                schema: "sla",
                table: "clock",
                columns: new[] { "tenant_id", "starts_at" });

            migrationBuilder.CreateIndex(
                name: "ix_clock_tenant_status_risk",
                schema: "sla",
                table: "clock",
                columns: new[] { "tenant_id", "status", "risk_at" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_clock_paused_minutes",
                schema: "sla",
                table: "clock",
                sql: "paused_minutes >= 0");

            migrationBuilder.CreateIndex(
                name: "ix_pause_tenant_id_clock_id_starts_at",
                schema: "sla",
                table: "pause",
                columns: new[] { "tenant_id", "clock_id", "starts_at" });

            migrationBuilder.CreateIndex(
                name: "ux_pause_open",
                schema: "sla",
                table: "pause",
                columns: new[] { "tenant_id", "clock_id" },
                unique: true,
                filter: "ends_at IS NULL");

            // PK-11 · SQL próprio (exclusion constraint das pausas e backfill do limiar de risco); reaplicar ao regenerar.
            migrationBuilder.Sql(Modules.Indicadores.IndicadoresModel.UpSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(Modules.Indicadores.IndicadoresModel.DownSql);
            migrationBuilder.DropTable(
                name: "pause",
                schema: "sla");

            migrationBuilder.DropIndex(
                name: "ix_volume_tenant_client_state",
                schema: "ops",
                table: "volume");

            migrationBuilder.DropIndex(
                name: "ix_volume_tenant_state_holder_branch",
                schema: "ops",
                table: "volume");

            migrationBuilder.DropIndex(
                name: "ix_shipment_event_tenant_recorded",
                schema: "ops",
                table: "shipment_event");

            migrationBuilder.DropIndex(
                name: "ix_shipment_tenant_created",
                schema: "ops",
                table: "shipment");

            migrationBuilder.DropIndex(
                name: "ix_pickup_tenant_client_window",
                schema: "ops",
                table: "pickup");

            migrationBuilder.DropIndex(
                name: "ix_pickup_tenant_window",
                schema: "ops",
                table: "pickup");

            migrationBuilder.DropIndex(
                name: "ix_incident_tenant_client_occurred",
                schema: "ops",
                table: "incident");

            migrationBuilder.DropIndex(
                name: "ix_incident_tenant_occurred",
                schema: "ops",
                table: "incident");

            migrationBuilder.DropIndex(
                name: "ix_dispatch_tenant_status",
                schema: "ops",
                table: "dispatch");

            migrationBuilder.DropIndex(
                name: "ix_delivery_attempt_shipment_occurred",
                schema: "ops",
                table: "delivery_attempt");

            migrationBuilder.DropIndex(
                name: "ix_delivery_attempt_tenant_occurred",
                schema: "ops",
                table: "delivery_attempt");

            migrationBuilder.DropUniqueConstraint(
                name: "ak_clock_tenant_id_id",
                schema: "sla",
                table: "clock");

            migrationBuilder.DropIndex(
                name: "ix_clock_tenant_client_starts",
                schema: "sla",
                table: "clock");

            migrationBuilder.DropIndex(
                name: "ix_clock_tenant_completed",
                schema: "sla",
                table: "clock");

            migrationBuilder.DropIndex(
                name: "ix_clock_tenant_starts",
                schema: "sla",
                table: "clock");

            migrationBuilder.DropIndex(
                name: "ix_clock_tenant_status_risk",
                schema: "sla",
                table: "clock");

            migrationBuilder.DropCheckConstraint(
                name: "ck_clock_paused_minutes",
                schema: "sla",
                table: "clock");

            migrationBuilder.DropColumn(
                name: "alerted_at",
                schema: "sla",
                table: "clock");

            migrationBuilder.DropColumn(
                name: "paused_minutes",
                schema: "sla",
                table: "clock");

            migrationBuilder.DropColumn(
                name: "risk_at",
                schema: "sla",
                table: "clock");
        }
    }
}
