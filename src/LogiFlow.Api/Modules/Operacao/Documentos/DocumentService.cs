using System.Globalization;
using System.Security.Cryptography;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Notificacoes.Files;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Api.Modules.Organizacao;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Operacao.Documentos;

/// <summary>
/// M11 · minutas e etiquetas (EP-11-01 a EP-11-05). A emissão reserva o número (sequência por filial/ano) e cria a
/// revisão pendente na requisição; o job do M23 renderiza o PDF imutável (hash em io.file_asset), ativa a revisão e
/// marca a anterior como substituída. Reimpressão sem motivo devolve a mesma revisão ativa (mesmo número e conteúdo).
/// </summary>
public sealed class DocumentService(OpsKit kit, ObjectStorage storage)
{
    public const string FilePurpose = "operational-document";
    private AppDbContext Db => kit.Db;

    public static readonly IReadOnlyDictionary<string, System.Linq.Expressions.Expression<Func<OperationalDocument, object>>> Sort =
        new Dictionary<string, System.Linq.Expressions.Expression<Func<OperationalDocument, object>>>
        {
            ["createdAt"] = d => d.CreatedAt, ["number"] = d => d.Number, ["revision"] = d => d.Revision, ["status"] = d => d.Status,
        };

    private static readonly string[] Statuses = ["pending", "active", "superseded", "canceled", "failed"];

    public static DocumentView ToView(OperationalDocument d) => new(d.Id, d.Version, d.CreatedAt, d.UpdatedAt, d.ShipmentId, d.VolumeId, d.Kind,
        d.Format, d.Number, d.Revision, d.Status, d.TemplateVersion, d.FileId is not null, d.IssuedAt, d.Reason, d.CreatedBy);

    /// <summary>EP-11-01.</summary>
    public async Task<Page<DocumentView>> ListAsync(PageQuery page, Guid? shipmentId, string? kind, string? status, CancellationToken ct)
    {
        var q = page.Validate(Sort.Keys.ToList());
        var tenant = kit.Tenant;
        var query = Db.Set<OperationalDocument>().AsNoTracking().Where(d => d.TenantId == tenant);
        if (!kit.Global)
        {
            var scope = kit.Branches.ToList();
            query = query.Where(d => scope.Contains(d.BranchId));
        }
        if (shipmentId is { } s) query = query.Where(d => d.ShipmentId == s);
        if (kind is not null)
        {
            if (kind is not ("waybill" or "label")) throw Errors.Field("/kind", "invalido", "Use waybill ou label.");
            query = query.Where(d => d.Kind == kind);
        }
        if (status is not null)
        {
            if (!Statuses.Contains(status)) throw Errors.Field("/status", "invalido", "Status desconhecido.");
            query = query.Where(d => d.Status == status);
        }
        if (q is not null)
        {
            var upper = q.Trim().ToUpperInvariant();
            query = query.Where(d => d.Number.Contains(upper));
        }
        return await query.ToPageAsync(page, Sort, d => d.Id, d => ToView(d), ct: ct);
    }

    // ================================================================== preparação (requisição ou item de lote)

    public sealed record Prepared(Guid ShipmentId, Guid BranchId, IReadOnlyList<Guid> Render, IReadOnlyList<Guid> Reprint);

    /// <summary>
    /// Valida e cria revisões pendentes. Encomenda aceita e não cancelada (RN-10-02 habilita documentos no aceite).
    /// Sem motivo: documento ativo existente é reimpresso. Com motivo: nova revisão (mesmo número) substituirá a ativa.
    /// </summary>
    public async Task<Prepared> PrepareAsync(Guid shipmentId, long? expectedVersion, DocumentIssueInput input, CancellationToken ct)
    {
        var kind = (input.Kind ?? "").Trim();
        var format = (input.Format ?? "").Trim();
        if (kind is not ("waybill" or "label")) throw Errors.Field("/kind", "invalido", "Use waybill ou label.");
        if (format is not ("a4" or "label100x150")) throw Errors.Field("/format", "invalido", "Use a4 ou label100x150.");
        if ((kind == "waybill") != (format == "a4"))
            throw Errors.Field("/format", "incompativel", "Minuta usa A4 e etiqueta usa 100×150 mm.");
        if (kind == "waybill" && input.VolumeIds is { Count: > 0 })
            throw Errors.Field("/volumeIds", "invalido", "A minuta representa todos os volumes; não informe volumes.");
        var reason = OrgValidation.OptionalText("/reason", input.Reason, 1000);

        var tenant = kit.Tenant;
        var s = await Db.Set<Shipment>().AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == shipmentId, ct);
        if (s is null || !kit.InScope(s.BranchId)) throw Errors.NotFound();
        if (expectedVersion is { } v) OpsKit.RequireVersion(s.Version, v);
        if (s.CanceledAt is not null) throw Errors.State("O pedido está cancelado; os documentos foram invalidados.");
        if (s.AcceptedAt is null) throw Errors.State("Aceite o pedido antes de emitir minuta ou etiqueta.");
        await kit.LockAsync($"documents:{s.Id}:{kind}", ct);

        var volumes = await Db.Set<Volume>().AsNoTracking().Where(x => x.TenantId == tenant && x.ShipmentId == s.Id).OrderBy(x => x.Ordinal)
            .ToListAsync(ct);
        List<Guid?> targets;
        if (kind == "waybill")
        {
            targets = [null];
        }
        else
        {
            var ids = input.VolumeIds is { Count: > 0 } ? input.VolumeIds.Distinct().ToList() : volumes.Select(x => x.Id).ToList();
            if (ids.Any(id => volumes.All(x => x.Id != id))) throw Errors.Field("/volumeIds", "inexistente", "Volume inexistente nesta encomenda.");
            targets = ids.Select(id => (Guid?)id).ToList();
        }

        var existing = await Db.Set<OperationalDocument>().AsNoTracking()
            .Where(d => d.TenantId == tenant && d.ShipmentId == s.Id && d.Kind == kind && d.Format == format).ToListAsync(ct);
        var render = new List<Guid>();
        var reprint = new List<Guid>();
        var now = kit.Now;
        string? waybillNumber = null;
        foreach (var target in targets)
        {
            var mine = existing.Where(d => d.VolumeId == target).ToList();
            var active = mine.SingleOrDefault(d => d.Status == "active");
            var pending = mine.FirstOrDefault(d => d.Status == "pending");
            if (pending is not null)
            {
                render.Add(pending.Id); // emissão em andamento: o mesmo job conclui (idempotente)
                continue;
            }
            if (active is not null && reason is null)
            {
                reprint.Add(active.Id);
                continue;
            }
            var number = mine.Select(d => d.Number).FirstOrDefault()
                         ?? (kind == "label" ? volumes.Single(x => x.Id == target).Code : waybillNumber ??= await NextWaybillNumberAsync(s.BranchId, now, ct));
            var doc = new OperationalDocument
            {
                Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = s.BranchId, ClientId = s.ClientId, ShipmentId = s.Id, VolumeId = target,
                Kind = kind, Format = format, Number = number, Revision = mine.Count == 0 ? 1 : mine.Max(d => d.Revision) + 1, Status = "pending",
                TemplateVersion = DocumentRenderer.TemplateVersion, Reason = reason,
            };
            Db.Add(doc);
            render.Add(doc.Id);
            kit.Audit.Record("minutas-etiquetas.issue", "operational_document", doc.Id,
            [
                new FieldChange("kind", null, kind), new FieldChange("number", null, number),
                new FieldChange("revision", null, doc.Revision.ToString(CultureInfo.InvariantCulture)),
            ], reason, branchId: s.BranchId, clientId: s.ClientId);
        }
        await kit.SaveAsync(ct, "Outra emissão concorrente criou esta revisão. Recarregue os documentos.");
        return new Prepared(s.Id, s.BranchId, render, reprint);
    }

    /// <summary>Número sequencial por filial/ano local (RN-11-01): MIN-{filial}-{ano}-{seq}.</summary>
    private async Task<string> NextWaybillNumberAsync(Guid branchId, DateTimeOffset now, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var branch = await Db.Branches.AsNoTracking().Where(b => b.TenantId == tenant && b.Id == branchId).Select(b => new { b.Code, b.Timezone })
            .SingleAsync(ct);
        var year = TimeZoneInfo.ConvertTime(now, Zone(branch.Timezone)).Year;
        var seq = await Db.Database.SqlQuery<long>($"""
            INSERT INTO sys.business_sequence (tenant_id, branch_id, document_kind, year, last_value)
            VALUES ({tenant}, {branchId}, 'waybill', {year}, 1)
            ON CONFLICT (tenant_id, branch_id, document_kind, year)
            DO UPDATE SET last_value = sys.business_sequence.last_value + 1
            RETURNING last_value AS "Value"
            """).ToListAsync(ct);
        return $"MIN-{branch.Code}-{year}-{seq.Single():D6}";
    }

    private static TimeZoneInfo Zone(string id) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(id, out var z) ? z : TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    // ================================================================== renderização (item de job)

    /// <summary>Renderiza a revisão pendente, grava o PDF imutável e ativa (substituindo a revisão ativa anterior).</summary>
    public async Task<Guid> RenderAsync(Guid documentId, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var doc = await Db.Set<OperationalDocument>().SingleOrDefaultAsync(d => d.TenantId == tenant && d.Id == documentId, ct)
                  ?? throw Errors.NotFound();
        if (doc.Status == "active") return doc.Id;
        if (doc.Status != "pending") throw new ProblemException(409, "DOCUMENTO_INDISPONIVEL", "A revisão não está mais pendente.");
        var s = await Db.Set<Shipment>().AsNoTracking().SingleAsync(x => x.TenantId == tenant && x.Id == doc.ShipmentId, ct);
        if (s.CanceledAt is not null)
        {
            doc.Status = "canceled";
            await kit.SaveAsync(ct);
            return doc.Id;
        }
        var branch = await Db.Branches.AsNoTracking().Where(b => b.TenantId == tenant && b.Id == s.BranchId)
            .Select(b => new { b.Code, b.Name, b.Timezone }).SingleAsync(ct);
        var volumes = await Db.Set<Volume>().AsNoTracking().Where(x => x.TenantId == tenant && x.ShipmentId == s.Id).OrderBy(x => x.Ordinal)
            .ToListAsync(ct);
        var now = kit.Now;
        var local = OpsKit.Local(now, branch.Timezone);
        var previous = await Db.Set<OperationalDocument>().Where(d => d.TenantId == tenant && d.ShipmentId == doc.ShipmentId && d.Kind == doc.Kind &&
                                                                       d.Format == doc.Format && d.VolumeId == doc.VolumeId && d.Status == "active")
            .SingleOrDefaultAsync(ct);

        byte[] pdf;
        string name;
        if (doc.Kind == "waybill")
        {
            var client = await Db.Clients.AsNoTracking().Where(c => c.TenantId == tenant && c.Id == s.ClientId).Select(c => c.Name).SingleAsync(ct);
            var service = await Db.ServiceVersions.AsNoTracking().Where(v => v.TenantId == tenant && v.Id == s.ServiceId).Select(v => v.Name).SingleAsync(ct);
            var window = s.WindowStart is { } ws && s.WindowEnd is { } we ? OpsKit.Local(ws, branch.Timezone) + " a " + OpsKit.Local(we, branch.Timezone) : null;
            pdf = DocumentRenderer.Waybill(new WaybillData(doc.Number, doc.Revision, previous?.Revision, local, branch.Code, branch.Name, client, s.Ref,
                s.TrackingCode, service, window, s.OriginName, OrgValidation.Flatten(s.OriginAddress), s.DestinationName,
                OrgValidation.Flatten(s.DestinationAddress),
                volumes.Select(v => new WaybillVolume(v.Ordinal, v.Code, OpsKit.Dec(v.WeightKg),
                    $"{OpsKit.Dec(v.LengthCm)} × {OpsKit.Dec(v.WidthCm)} × {OpsKit.Dec(v.HeightCm)}")).ToList(),
                OpsKit.Dec(volumes.Sum(v => v.WeightKg)), s.Notes, doc.Reason));
            name = $"minuta-{doc.Number}-r{doc.Revision}.pdf";
        }
        else
        {
            var v = volumes.Single(x => x.Id == doc.VolumeId);
            var a = s.DestinationAddress;
            var cep = a.Cep.Length == 8 ? a.Cep[..5] + "-" + a.Cep[5..] : a.Cep;
            pdf = DocumentRenderer.Label(new LabelData(v.Code, v.Ordinal, volumes.Count, branch.Code, $"{a.Municipality}/{a.Uf} · CEP {cep}",
                s.DestinationName, $"{a.Street}, {a.Number}{(a.Complement is null ? "" : " " + a.Complement)} · {a.District}", s.Ref, s.TrackingCode,
                OpsKit.Dec(v.WeightKg), doc.Revision, local));
            name = $"etiqueta-{v.Code}-r{doc.Revision}.pdf";
        }

        var fileId = Guid.CreateVersion7();
        var key = storage.KeyFor(tenant, fileId, now);
        using (var content = new MemoryStream(pdf, writable: false))
            await storage.PutAsync(storage.Files, key, content, "application/pdf", ct);
        Db.Files.Add(new FileAsset
        {
            Id = fileId, TenantId = tenant, BranchId = s.BranchId, ClientId = s.ClientId, UploaderId = kit.Rc.RequireMembership(), Purpose = FilePurpose,
            OwnerType = "operational_document", OwnerId = doc.Id, ObjectKey = key, Sha256 = Convert.ToHexString(SHA256.HashData(pdf)).ToLowerInvariant(),
            SizeBytes = pdf.Length, Mime = "application/pdf", SafeName = name, State = "clean",
        });
        if (previous is not null)
        {
            previous.Status = "superseded";
            await kit.SaveAsync(ct);
        }
        doc.FileId = fileId;
        doc.Sha256 = Convert.ToHexString(SHA256.HashData(pdf)).ToLowerInvariant();
        doc.Status = "active";
        doc.IssuedAt = now;
        var tracked = await Db.Set<Shipment>().SingleAsync(x => x.TenantId == tenant && x.Id == s.Id, ct);
        var what = doc.Kind == "waybill" ? $"Minuta {doc.Number}" : $"Etiqueta do volume {doc.Number}";
        kit.AppendShipmentEvent(tracked, "document.issued", now,
            $"{what} emitida (revisão {doc.Revision})" + (previous is null ? "." : $", substituindo a revisão {previous.Revision}."),
            [new FieldChangeView("revision", previous?.Revision.ToString(CultureInfo.InvariantCulture), doc.Revision.ToString(CultureInfo.InvariantCulture))],
            sourceId: doc.Id);
        kit.Audit.Record("minutas-etiquetas.generate", "operational_document", doc.Id,
            [new FieldChange("status", "pending", "active"), new FieldChange("sha256", null, doc.Sha256)], doc.Reason,
            branchId: s.BranchId, clientId: s.ClientId);
        await kit.SaveAsync(ct);
        return doc.Id;
    }

    // ================================================================== download e leitura por código

    /// <summary>EP-11-03: PDF histórico também é servido (o estado aparece na tela, o binário não muda).</summary>
    public async Task<(OperationalDocument Doc, FileAsset File)> AuthorizeDownloadAsync(Guid id, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var doc = await Db.Set<OperationalDocument>().AsNoTracking().SingleOrDefaultAsync(d => d.TenantId == tenant && d.Id == id, ct);
        if (doc is null || !kit.InScope(doc.BranchId)) throw Errors.NotFound();
        if (doc.FileId is not { } fileId)
            throw doc.Status == "pending"
                ? new ProblemException(409, "ARQUIVO_PENDENTE", "O documento ainda está sendo gerado.")
                : Errors.State("O documento não tem arquivo disponível. Emita uma nova revisão.");
        var file = await Db.Files.AsNoTracking().SingleOrDefaultAsync(f => f.TenantId == tenant && f.Id == fileId, ct) ?? throw Errors.NotFound();
        FileService.EnsureServable(file);
        kit.Audit.Record("minutas-etiquetas.download", "operational_document", doc.Id,
            [new FieldChange("revision", null, doc.Revision.ToString(CultureInfo.InvariantCulture)), new FieldChange("status", null, doc.Status)],
            branchId: doc.BranchId, clientId: doc.ClientId);
        await Db.SaveChangesAsync(ct);
        return (doc, file);
    }

    public async Task<Stream> OpenAsync(FileAsset file, HttpResponse res, CancellationToken ct)
    {
        var obj = await storage.OpenAsync(storage.Files, file.ObjectKey, ct);
        res.RegisterForDispose(obj);
        return obj.ResponseStream;
    }

    /// <summary>EP-11-05: teclado e QR levam ao mesmo volume autorizado; fora do escopo → 404.</summary>
    public async Task<VolumeView> ScanAsync(string code, CancellationToken ct)
    {
        var normalized = OperacaoRules.NormalizeScan(code) ?? throw Errors.NotFound();
        var tenant = kit.Tenant;
        var v = await Db.Set<Volume>().AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Code == normalized, ct) ?? throw Errors.NotFound();
        var s = await Db.Set<Shipment>().AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == v.ShipmentId, ct) ?? throw Errors.NotFound();
        var commercial = kit.InScope(s.BranchId);
        if (!commercial)
        {
            var handled = await Db.Set<VolumeBranchAccess>().AsNoTracking()
                .Where(a => a.TenantId == tenant && a.VolumeId == v.Id && a.ActiveHandling).Select(a => a.BranchId).ToListAsync(ct);
            if (!handled.Any(kit.InScope)) throw Errors.NotFound();
        }
        var total = await Db.Set<Volume>().CountAsync(x => x.TenantId == tenant && x.ShipmentId == s.Id, ct);
        return ShipmentService.ToVolumeView(v, null, s, total);
    }
}

/// <summary>Payload do job de emissão (EP-11-02): revisões a renderizar e ativas a reimprimir.</summary>
public sealed record DocumentJobPayload(Guid ShipmentId, IReadOnlyList<Guid> Render, IReadOnlyList<Guid> Reprint);

/// <summary>Job "documentos.emissao": um item por documento lógico (efeito e recibo no mesmo commit).</summary>
public sealed class DocumentIssueJob : IJobHandler
{
    public const string KindName = "documentos.emissao";
    public string Kind => KindName;
    public string Label => "Emissão de minuta/etiqueta";
    public string? AdminCapability => "minutas-etiquetas.issue";
    public string? ClientCapability => null;
    public TimeSpan ResultTtl => TimeSpan.FromDays(7);

    public async Task ExecuteAsync(JobContext ctx, CancellationToken ct)
    {
        var p = System.Text.Json.JsonSerializer.Deserialize<DocumentJobPayload>(ctx.PayloadJson, JsonDefaults.Web)
                ?? throw new InvalidOperationException("payload inválido");
        foreach (var id in p.Reprint)
            await ctx.RunItemAsync(id.ToString(), (_, _) => Task.FromResult(ItemResult.Done(id)), ct);
        foreach (var id in p.Render)
        {
            if (await ctx.IsCanceledAsync(ct)) return;
            await ctx.RunItemAsync(id.ToString(), async (_, sp) =>
                ItemResult.Done(await sp.GetRequiredService<DocumentService>().RenderAsync(id, ct)), ct);
        }
        ctx.ResultResourceId = p.ShipmentId;
    }
}
