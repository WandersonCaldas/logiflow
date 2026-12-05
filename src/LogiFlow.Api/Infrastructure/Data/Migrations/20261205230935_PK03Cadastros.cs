using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogiFlow.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class PK03Cadastros : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "sla");

            migrationBuilder.AddColumn<int>(
                name: "revision",
                schema: "cfg",
                table: "settings_version",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<string>(
                name: "billing_address",
                schema: "org",
                table: "client",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "billing_email",
                schema: "org",
                table: "client",
                type: "character varying(254)",
                maxLength: 254,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "billing_trigger",
                schema: "org",
                table: "client",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "contact_restricted",
                schema: "org",
                table: "client",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "revision",
                schema: "cfg",
                table: "calendar",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateTable(
                name: "area",
                schema: "org",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    uf = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    municipality = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    first_cep = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    last_cep = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_area", x => x.id);
                    table.UniqueConstraint("ak_area_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_area_cep", "first_cep ~ '^[0-9]{8}$' AND last_cep ~ '^[0-9]{8}$'");
                    table.CheckConstraint("ck_area_range", "first_cep <= last_cep");
                    table.ForeignKey(
                        name: "fk_area_branch_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalSchema: "org",
                        principalTable: "branch",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "courier",
                schema: "org",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    phone = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_courier", x => x.id);
                    table.UniqueConstraint("ak_courier_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_courier_tenant_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "org",
                        principalTable: "tenant",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "policy",
                schema: "sla",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    calendar_id = table.Column<Guid>(type: "uuid", nullable: false),
                    minutes = table.Column<int>(type: "integer", nullable: false),
                    mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    alert_minutes = table.Column<int>(type: "integer", nullable: false),
                    pause_codes = table.Column<List<string>>(type: "text[]", nullable: false),
                    effective_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_policy", x => x.id);
                    table.UniqueConstraint("ak_sla_policies_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_policy_minutes", "minutes > 0 AND alert_minutes >= 0 AND alert_minutes < minutes AND revision > 0");
                    table.CheckConstraint("ck_policy_mode", "mode IN ('business','elapsed')");
                    table.ForeignKey(
                        name: "fk_policy_calendar_tenant_id_calendar_id",
                        columns: x => new { x.tenant_id, x.calendar_id },
                        principalSchema: "cfg",
                        principalTable: "calendar",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "reason",
                schema: "cfg",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    severity = table.Column<int>(type: "integer", nullable: false),
                    label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    public_label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    requires_evidence = table.Column<bool>(type: "boolean", nullable: false),
                    blocks_progress = table.Column<bool>(type: "boolean", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reason", x => x.id);
                    table.UniqueConstraint("ak_reason_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_reason_category", "category IN ('delivery','pickup','return','sla','custody')");
                    table.CheckConstraint("ck_reason_severity", "severity BETWEEN 1 AND 5");
                    table.ForeignKey(
                        name: "fk_reason_tenant_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "org",
                        principalTable: "tenant",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "recipient",
                schema: "org",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    external_ref = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    phone = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    default_address_id = table.Column<Guid>(type: "uuid", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    contact_restricted = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_recipient", x => x.id);
                    table.UniqueConstraint("ak_recipient_tenant_id_client_id_id", x => new { x.tenant_id, x.client_id, x.id });
                    table.ForeignKey(
                        name: "fk_recipient_client_tenant_id_client_id",
                        columns: x => new { x.tenant_id, x.client_id },
                        principalSchema: "org",
                        principalTable: "client",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vehicle",
                schema: "org",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    plate = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: true),
                    kg = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    cubic_m = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    packages = table.Column<int>(type: "integer", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vehicle", x => x.id);
                    table.UniqueConstraint("ak_vehicle_tenant_id_branch_id_id", x => new { x.tenant_id, x.branch_id, x.id });
                    table.UniqueConstraint("ak_vehicle_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_vehicle_capacity", "kg > 0 AND cubic_m > 0 AND packages > 0");
                    table.CheckConstraint("ck_vehicle_kind", "kind IN ('walking','bicycle','motorcycle','car','van','truck')");
                    table.ForeignKey(
                        name: "fk_vehicle_branch_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalSchema: "org",
                        principalTable: "branch",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "courier_branch",
                schema: "org",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    courier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_courier_branch", x => new { x.tenant_id, x.courier_id, x.branch_id });
                    table.ForeignKey(
                        name: "fk_courier_branch_branch_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalSchema: "org",
                        principalTable: "branch",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_courier_branch_courier_tenant_id_courier_id",
                        columns: x => new { x.tenant_id, x.courier_id },
                        principalSchema: "org",
                        principalTable: "courier",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "service_version",
                schema: "org",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    max_volume_kg = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    max_shipment_kg = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    max_cubic_m = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    max_volumes = table.Column<int>(type: "integer", nullable: false),
                    contact_required = table.Column<bool>(type: "boolean", nullable: false),
                    proof_kinds = table.Column<List<string>>(type: "text[]", nullable: false),
                    max_attempts = table.Column<int>(type: "integer", nullable: false),
                    sla_policy_id = table.Column<Guid>(type: "uuid", nullable: false),
                    effective_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_service_version", x => x.id);
                    table.UniqueConstraint("ak_service_version_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_service_version_kind", "kind IN ('pickup','delivery','both')");
                    table.CheckConstraint("ck_service_version_limits", "max_volume_kg > 0 AND max_shipment_kg >= max_volume_kg AND max_cubic_m > 0 AND max_volumes > 0 AND max_attempts > 0 AND revision > 0");
                    table.ForeignKey(
                        name: "fk_service_version_sla_policies_tenant_id_sla_policy_id",
                        columns: x => new { x.tenant_id, x.sla_policy_id },
                        principalSchema: "sla",
                        principalTable: "policy",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "reason_history",
                schema: "cfg",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    severity = table.Column<int>(type: "integer", nullable: false),
                    label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    public_label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    requires_evidence = table.Column<bool>(type: "boolean", nullable: false),
                    blocks_progress = table.Column<bool>(type: "boolean", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    change_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reason_history", x => x.id);
                    table.ForeignKey(
                        name: "fk_reason_history_reason_tenant_id_reason_id",
                        columns: x => new { x.tenant_id, x.reason_id },
                        principalSchema: "cfg",
                        principalTable: "reason",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "recipient_address",
                schema: "org",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    recipient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    address = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_recipient_address", x => x.id);
                    table.UniqueConstraint("ak_recipient_address_tenant_id_client_id_recipient_id_id", x => new { x.tenant_id, x.client_id, x.recipient_id, x.id });
                    table.ForeignKey(
                        name: "fk_recipient_address_recipient_tenant_id_client_id_recipient_id",
                        columns: x => new { x.tenant_id, x.client_id, x.recipient_id },
                        principalSchema: "org",
                        principalTable: "recipient",
                        principalColumns: new[] { "tenant_id", "client_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "availability",
                schema: "org",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    courier_id = table.Column<Guid>(type: "uuid", nullable: true),
                    vehicle_id = table.Column<Guid>(type: "uuid", nullable: true),
                    start_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    end_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_availability", x => x.id);
                    table.CheckConstraint("ck_availability_interval", "end_at > start_at");
                    table.CheckConstraint("ck_availability_kind", "kind IN ('available','blocked')");
                    table.CheckConstraint("ck_availability_one_resource", "(courier_id IS NULL) <> (vehicle_id IS NULL)");
                    table.ForeignKey(
                        name: "fk_availability_branch_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalSchema: "org",
                        principalTable: "branch",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_availability_courier_tenant_id_courier_id",
                        columns: x => new { x.tenant_id, x.courier_id },
                        principalSchema: "org",
                        principalTable: "courier",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_availability_vehicle_tenant_id_branch_id_vehicle_id",
                        columns: x => new { x.tenant_id, x.branch_id, x.vehicle_id },
                        principalSchema: "org",
                        principalTable: "vehicle",
                        principalColumns: new[] { "tenant_id", "branch_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_settings_version_tenant_id_revision",
                schema: "cfg",
                table: "settings_version",
                columns: new[] { "tenant_id", "revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_client_tenant_id_active_code",
                schema: "org",
                table: "client",
                columns: new[] { "tenant_id", "active", "code" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_client_billing_trigger",
                schema: "org",
                table: "client",
                sql: "billing_trigger IS NULL OR billing_trigger IN ('accept','completion')");

            migrationBuilder.CreateIndex(
                name: "ix_calendar_tenant_id_code_revision",
                schema: "cfg",
                table: "calendar",
                columns: new[] { "tenant_id", "code", "revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_area_tenant_id_branch_id_first_cep_last_cep",
                schema: "org",
                table: "area",
                columns: new[] { "tenant_id", "branch_id", "first_cep", "last_cep" });

            migrationBuilder.CreateIndex(
                name: "ix_availability_tenant_id_branch_id_start_at",
                schema: "org",
                table: "availability",
                columns: new[] { "tenant_id", "branch_id", "start_at" });

            migrationBuilder.CreateIndex(
                name: "ix_availability_tenant_id_branch_id_vehicle_id",
                schema: "org",
                table: "availability",
                columns: new[] { "tenant_id", "branch_id", "vehicle_id" });

            migrationBuilder.CreateIndex(
                name: "ix_availability_tenant_id_courier_id_start_at",
                schema: "org",
                table: "availability",
                columns: new[] { "tenant_id", "courier_id", "start_at" });

            migrationBuilder.CreateIndex(
                name: "ix_availability_tenant_id_vehicle_id_start_at",
                schema: "org",
                table: "availability",
                columns: new[] { "tenant_id", "vehicle_id", "start_at" });

            migrationBuilder.CreateIndex(
                name: "ix_courier_tenant_id_code",
                schema: "org",
                table: "courier",
                columns: new[] { "tenant_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_courier_branch_tenant_id_branch_id",
                schema: "org",
                table: "courier_branch",
                columns: new[] { "tenant_id", "branch_id" });

            migrationBuilder.CreateIndex(
                name: "ix_policy_tenant_id_calendar_id",
                schema: "sla",
                table: "policy",
                columns: new[] { "tenant_id", "calendar_id" });

            migrationBuilder.CreateIndex(
                name: "ix_policy_tenant_id_code_effective_at",
                schema: "sla",
                table: "policy",
                columns: new[] { "tenant_id", "code", "effective_at" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_policy_tenant_id_code_revision",
                schema: "sla",
                table: "policy",
                columns: new[] { "tenant_id", "code", "revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_reason_tenant_id_code",
                schema: "cfg",
                table: "reason",
                columns: new[] { "tenant_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_reason_history_tenant_id_code_revision",
                schema: "cfg",
                table: "reason_history",
                columns: new[] { "tenant_id", "code", "revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_reason_history_tenant_id_reason_id_revision",
                schema: "cfg",
                table: "reason_history",
                columns: new[] { "tenant_id", "reason_id", "revision" });

            migrationBuilder.CreateIndex(
                name: "ix_recipient_tenant_id_client_id_created_at_id",
                schema: "org",
                table: "recipient",
                columns: new[] { "tenant_id", "client_id", "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_recipient_tenant_id_client_id_external_ref",
                schema: "org",
                table: "recipient",
                columns: new[] { "tenant_id", "client_id", "external_ref" },
                unique: true,
                filter: "external_ref IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_service_version_tenant_id_code_effective_at",
                schema: "org",
                table: "service_version",
                columns: new[] { "tenant_id", "code", "effective_at" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_service_version_tenant_id_code_revision",
                schema: "org",
                table: "service_version",
                columns: new[] { "tenant_id", "code", "revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_service_version_tenant_id_sla_policy_id",
                schema: "org",
                table: "service_version",
                columns: new[] { "tenant_id", "sla_policy_id" });

            migrationBuilder.CreateIndex(
                name: "ix_vehicle_tenant_id_branch_id_active",
                schema: "org",
                table: "vehicle",
                columns: new[] { "tenant_id", "branch_id", "active" });

            migrationBuilder.CreateIndex(
                name: "ix_vehicle_tenant_id_code",
                schema: "org",
                table: "vehicle",
                columns: new[] { "tenant_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_vehicle_tenant_id_plate",
                schema: "org",
                table: "vehicle",
                columns: new[] { "tenant_id", "plate" },
                unique: true,
                filter: "plate IS NOT NULL");

            // Filial padrão do cliente precisa estar entre as associadas; endereço padrão precisa ser do destinatário.
            // FKs compostas diferíveis (gravação de cabeçalho e vínculos na mesma transação).
            migrationBuilder.Sql("""
                ALTER TABLE org.client ADD CONSTRAINT fk_client_default_branch_link
                  FOREIGN KEY (tenant_id, id, default_branch_id)
                  REFERENCES org.client_branch (tenant_id, client_id, branch_id)
                  DEFERRABLE INITIALLY DEFERRED;
                ALTER TABLE org.recipient ADD CONSTRAINT fk_recipient_default_address
                  FOREIGN KEY (tenant_id, client_id, id, default_address_id)
                  REFERENCES org.recipient_address (tenant_id, client_id, recipient_id, id)
                  DEFERRABLE INITIALLY DEFERRED;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE org.recipient DROP CONSTRAINT IF EXISTS fk_recipient_default_address;
                ALTER TABLE org.client DROP CONSTRAINT IF EXISTS fk_client_default_branch_link;
                """);

            migrationBuilder.DropTable(
                name: "area",
                schema: "org");

            migrationBuilder.DropTable(
                name: "availability",
                schema: "org");

            migrationBuilder.DropTable(
                name: "courier_branch",
                schema: "org");

            migrationBuilder.DropTable(
                name: "reason_history",
                schema: "cfg");

            migrationBuilder.DropTable(
                name: "recipient_address",
                schema: "org");

            migrationBuilder.DropTable(
                name: "service_version",
                schema: "org");

            migrationBuilder.DropTable(
                name: "vehicle",
                schema: "org");

            migrationBuilder.DropTable(
                name: "courier",
                schema: "org");

            migrationBuilder.DropTable(
                name: "reason",
                schema: "cfg");

            migrationBuilder.DropTable(
                name: "recipient",
                schema: "org");

            migrationBuilder.DropTable(
                name: "policy",
                schema: "sla");

            migrationBuilder.DropIndex(
                name: "ix_settings_version_tenant_id_revision",
                schema: "cfg",
                table: "settings_version");

            migrationBuilder.DropIndex(
                name: "ix_client_tenant_id_active_code",
                schema: "org",
                table: "client");

            migrationBuilder.DropCheckConstraint(
                name: "ck_client_billing_trigger",
                schema: "org",
                table: "client");

            migrationBuilder.DropIndex(
                name: "ix_calendar_tenant_id_code_revision",
                schema: "cfg",
                table: "calendar");

            migrationBuilder.DropColumn(
                name: "revision",
                schema: "cfg",
                table: "settings_version");

            migrationBuilder.DropColumn(
                name: "billing_address",
                schema: "org",
                table: "client");

            migrationBuilder.DropColumn(
                name: "billing_email",
                schema: "org",
                table: "client");

            migrationBuilder.DropColumn(
                name: "billing_trigger",
                schema: "org",
                table: "client");

            migrationBuilder.DropColumn(
                name: "contact_restricted",
                schema: "org",
                table: "client");

            migrationBuilder.DropColumn(
                name: "revision",
                schema: "cfg",
                table: "calendar");
        }
    }
}
