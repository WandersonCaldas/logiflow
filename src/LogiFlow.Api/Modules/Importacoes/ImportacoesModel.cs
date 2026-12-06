using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Acesso.Data;
using LogiFlow.Api.Modules.Organizacao.Data;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Importacoes;

/// <summary>Mapeamento EF do PK-06 (schema io). Chamado por AppDbContext.OnModelCreating (bloco PK-06).</summary>
public static class ImportacoesModel
{
    public static void Configure(ModelBuilder b)
    {
        b.Entity<ImportBatch>(e =>
        {
            e.ToTable("import_batch", "io");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasAlternateKey(x => new { x.TenantId, x.BranchId, x.ClientId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.ClientId, x.CreatedAt, x.Id });
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.CreatedAt, x.Id });
            e.HasIndex(x => new { x.TenantId, x.FileId }).IsUnique();
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.Format).HasMaxLength(10);
            e.Property(x => x.Channel).HasMaxLength(10);
            e.Property(x => x.TemplateVersion).HasMaxLength(10);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.Mode).HasMaxLength(20);
            e.Property(x => x.FailureCode).HasMaxLength(40);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_import_batch_kind", "kind IN ('shipments','pickups')");
                t.HasCheckConstraint("ck_import_batch_format", "format IN ('csv','xlsx')");
                t.HasCheckConstraint("ck_import_batch_channel", "channel IN ('admin','client')");
                t.HasCheckConstraint("ck_import_batch_status",
                    "status IN ('received','validating','ready','invalid','applying','completed','partial','failed')");
                t.HasCheckConstraint("ck_import_batch_mode", "mode IS NULL OR mode IN ('all-valid','only-valid')");
                t.HasCheckConstraint("ck_import_batch_counts",
                    "total >= 0 AND valid >= 0 AND applied >= 0 AND failed >= 0 AND valid <= total AND applied <= total");
            });
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Client>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FileAsset>().WithMany().HasForeignKey(x => new { x.TenantId, x.FileId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ImportRow>(e =>
        {
            e.ToTable("import_row", "io");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.BatchId, x.Line }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.BatchId, x.GroupKey });
            e.HasIndex(x => new { x.TenantId, x.BatchId, x.Result });
            e.Property(x => x.GroupKey).HasMaxLength(100);
            e.Property(x => x.Reference).HasMaxLength(100);
            e.Property(x => x.NormalizedJson).HasColumnType("jsonb").HasColumnName("normalized");
            e.Property(x => x.ErrorsJson).HasColumnType("jsonb").HasColumnName("errors");
            e.Property(x => x.Result).HasMaxLength(10);
            e.Property(x => x.FailureCode).HasMaxLength(40);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_import_row_result", "result IN ('valid','invalid','applied','skipped','failed')");
                t.HasCheckConstraint("ck_import_row_line", "line >= 1");
                t.HasCheckConstraint("ck_import_row_applied", "result <> 'applied' OR created_id IS NOT NULL");
            });
            // Escopo materializado: filial e cliente iguais aos do lote (FK composta).
            e.HasOne<ImportBatch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId, x.ClientId, x.BatchId })
                .HasPrincipalKey(p => new { p.TenantId, p.BranchId, p.ClientId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
