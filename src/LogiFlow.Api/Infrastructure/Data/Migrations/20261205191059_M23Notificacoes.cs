using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogiFlow.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class M23Notificacoes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_file_asset_tenant_id_uploader_id",
                schema: "io",
                table: "file_asset");

            migrationBuilder.AddColumn<string>(
                name: "correlation_id",
                schema: "io",
                table: "file_asset",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "scan_after",
                schema: "io",
                table: "file_asset",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "scan_attempts",
                schema: "io",
                table: "file_asset",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "ix_job_tenant_id_result_file_id",
                schema: "sys",
                table: "job",
                columns: new[] { "tenant_id", "result_file_id" });

            migrationBuilder.CreateIndex(
                name: "ix_file_asset_state_scan_after",
                schema: "io",
                table: "file_asset",
                columns: new[] { "state", "scan_after" });

            migrationBuilder.CreateIndex(
                name: "ix_file_asset_tenant_id_uploader_id_created_at",
                schema: "io",
                table: "file_asset",
                columns: new[] { "tenant_id", "uploader_id", "created_at" });

            migrationBuilder.AddForeignKey(
                name: "fk_job_file_asset_tenant_id_result_file_id",
                schema: "sys",
                table: "job",
                columns: new[] { "tenant_id", "result_file_id" },
                principalSchema: "io",
                principalTable: "file_asset",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_job_file_asset_tenant_id_result_file_id",
                schema: "sys",
                table: "job");

            migrationBuilder.DropIndex(
                name: "ix_job_tenant_id_result_file_id",
                schema: "sys",
                table: "job");

            migrationBuilder.DropIndex(
                name: "ix_file_asset_state_scan_after",
                schema: "io",
                table: "file_asset");

            migrationBuilder.DropIndex(
                name: "ix_file_asset_tenant_id_uploader_id_created_at",
                schema: "io",
                table: "file_asset");

            migrationBuilder.DropColumn(
                name: "correlation_id",
                schema: "io",
                table: "file_asset");

            migrationBuilder.DropColumn(
                name: "scan_after",
                schema: "io",
                table: "file_asset");

            migrationBuilder.DropColumn(
                name: "scan_attempts",
                schema: "io",
                table: "file_asset");

            migrationBuilder.CreateIndex(
                name: "ix_file_asset_tenant_id_uploader_id",
                schema: "io",
                table: "file_asset",
                columns: new[] { "tenant_id", "uploader_id" });
        }
    }
}
