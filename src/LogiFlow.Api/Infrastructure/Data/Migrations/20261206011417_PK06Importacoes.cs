using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogiFlow.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class PK06Importacoes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "import_batch",
                schema: "io",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    file_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    format = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    channel = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    template_version = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    total = table.Column<int>(type: "integer", nullable: false),
                    valid = table.Column<int>(type: "integer", nullable: false),
                    applied = table.Column<int>(type: "integer", nullable: false),
                    failed = table.Column<int>(type: "integer", nullable: false),
                    failure_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    job_id = table.Column<Guid>(type: "uuid", nullable: true),
                    validated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    purged_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_import_batch", x => x.id);
                    table.UniqueConstraint("ak_import_batch_tenant_id_branch_id_client_id_id", x => new { x.tenant_id, x.branch_id, x.client_id, x.id });
                    table.UniqueConstraint("ak_import_batch_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_import_batch_channel", "channel IN ('admin','client')");
                    table.CheckConstraint("ck_import_batch_counts", "total >= 0 AND valid >= 0 AND applied >= 0 AND failed >= 0 AND valid <= total AND applied <= total");
                    table.CheckConstraint("ck_import_batch_format", "format IN ('csv','xlsx')");
                    table.CheckConstraint("ck_import_batch_kind", "kind IN ('shipments','pickups')");
                    table.CheckConstraint("ck_import_batch_mode", "mode IS NULL OR mode IN ('all-valid','only-valid')");
                    table.CheckConstraint("ck_import_batch_status", "status IN ('received','validating','ready','invalid','applying','completed','partial','failed')");
                    table.ForeignKey(
                        name: "fk_import_batch_branch_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalSchema: "org",
                        principalTable: "branch",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_import_batch_client_tenant_id_client_id",
                        columns: x => new { x.tenant_id, x.client_id },
                        principalSchema: "org",
                        principalTable: "client",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_import_batch_file_asset_tenant_id_file_id",
                        columns: x => new { x.tenant_id, x.file_id },
                        principalSchema: "io",
                        principalTable: "file_asset",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_import_batch_membership_tenant_id_actor_id",
                        columns: x => new { x.tenant_id, x.actor_id },
                        principalSchema: "iam",
                        principalTable: "membership",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "import_row",
                schema: "io",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    batch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line = table.Column<int>(type: "integer", nullable: false),
                    group_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    volume_index = table.Column<int>(type: "integer", nullable: true),
                    normalized = table.Column<string>(type: "jsonb", nullable: true),
                    errors = table.Column<string>(type: "jsonb", nullable: false),
                    result = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    failure_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    created_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_import_row", x => x.id);
                    table.UniqueConstraint("ak_import_row_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_import_row_applied", "result <> 'applied' OR created_id IS NOT NULL");
                    table.CheckConstraint("ck_import_row_line", "line >= 1");
                    table.CheckConstraint("ck_import_row_result", "result IN ('valid','invalid','applied','skipped','failed')");
                    table.ForeignKey(
                        name: "fk_import_row_import_batch_tenant_id_branch_id_client_id_batch",
                        columns: x => new { x.tenant_id, x.branch_id, x.client_id, x.batch_id },
                        principalSchema: "io",
                        principalTable: "import_batch",
                        principalColumns: new[] { "tenant_id", "branch_id", "client_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_import_batch_tenant_id_actor_id",
                schema: "io",
                table: "import_batch",
                columns: new[] { "tenant_id", "actor_id" });

            migrationBuilder.CreateIndex(
                name: "ix_import_batch_tenant_id_branch_id_created_at_id",
                schema: "io",
                table: "import_batch",
                columns: new[] { "tenant_id", "branch_id", "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_import_batch_tenant_id_client_id_created_at_id",
                schema: "io",
                table: "import_batch",
                columns: new[] { "tenant_id", "client_id", "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_import_batch_tenant_id_file_id",
                schema: "io",
                table: "import_batch",
                columns: new[] { "tenant_id", "file_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_import_row_tenant_id_batch_id_group_key",
                schema: "io",
                table: "import_row",
                columns: new[] { "tenant_id", "batch_id", "group_key" });

            migrationBuilder.CreateIndex(
                name: "ix_import_row_tenant_id_batch_id_line",
                schema: "io",
                table: "import_row",
                columns: new[] { "tenant_id", "batch_id", "line" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_import_row_tenant_id_batch_id_result",
                schema: "io",
                table: "import_row",
                columns: new[] { "tenant_id", "batch_id", "result" });

            migrationBuilder.CreateIndex(
                name: "ix_import_row_tenant_id_branch_id_client_id_batch_id",
                schema: "io",
                table: "import_row",
                columns: new[] { "tenant_id", "branch_id", "client_id", "batch_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "import_row",
                schema: "io");

            migrationBuilder.DropTable(
                name: "import_batch",
                schema: "io");
        }
    }
}
