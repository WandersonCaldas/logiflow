using System.Linq.Expressions;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Acesso;
using LogiFlow.Api.Modules.Organizacao;
using LogiFlow.Api.Modules.Organizacao.Data;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Cadastros;

/// <summary>
/// M04 · clientes (RF-04-01) e agenda de destinatários (RF-04-02) nos dois portais. Alcance administrativo por filial
/// vinculada ao cliente (filtro validado além da RLS T/C); no portal do cliente, sempre o cliente do vínculo.
/// </summary>
public sealed class ClientesService(CadastroKit kit, AuditWriter audit, IEnumerable<IClientDependencyProbe> probes,
    IOperationalSettings settings) : IClientCatalog
{
    private readonly AppDbContext db = kit.Db;

    // ================================================================== clientes

    /// <summary>Clientes visíveis: global vê o tenant; restrito vê clientes associados a alguma filial do alcance.</summary>
    public IQueryable<Client> VisibleClients()
    {
        var tenant = kit.Tenant;
        var q = db.Clients.Where(c => c.TenantId == tenant);
        if (!kit.Global)
        {
            var ids = kit.Branches.ToList();
            q = q.Where(c => db.ClientBranches.Any(cb => cb.TenantId == c.TenantId && cb.ClientId == c.Id && ids.Contains(cb.BranchId)));
        }
        return q;
    }

    private static readonly Dictionary<string, Expression<Func<Client, object>>> ClientSort = new()
    {
        ["createdAt"] = c => c.CreatedAt, ["code"] = c => c.Code, ["name"] = c => c.Name, ["active"] = c => c.Active,
    };

    public async Task<Page<ClientView>> ListClientsAsync(PageQuery page, Guid? branchId, bool? active, CancellationToken ct)
    {
        var q = page.Validate(ClientSort.Keys);
        var query = VisibleClients().AsNoTracking();
        if (branchId is { } b)
            query = query.Where(c => db.ClientBranches.Any(cb => cb.TenantId == c.TenantId && cb.ClientId == c.Id && cb.BranchId == b));
        if (active is not null) query = query.Where(c => c.Active == active);
        if (q is not null)
        {
            var p = CadastroKit.Like(q);
            query = query.Where(c => EF.Functions.ILike(EF.Functions.Unaccent(c.Code), EF.Functions.Unaccent(p)) ||
                                     EF.Functions.ILike(EF.Functions.Unaccent(c.Name), EF.Functions.Unaccent(p)));
        }
        var result = await query.ToPageAsync(page, ClientSort, c => c.Id, c => c, ct: ct);
        var links = await BranchLinksAsync(result.Items.Select(c => c.Id).ToList(), ct);
        return new Page<ClientView>(result.Items.Select(c => ToView(c, links.GetValueOrDefault(c.Id, []))).ToList(),
            result.PageNumber, result.PageSize, result.Total);
    }

    private async Task<Dictionary<Guid, List<Guid>>> BranchLinksAsync(List<Guid> clientIds, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var rows = await db.ClientBranches.AsNoTracking()
            .Where(cb => cb.TenantId == tenant && clientIds.Contains(cb.ClientId)).Select(cb => new { cb.ClientId, cb.BranchId })
            .ToListAsync(ct);
        return rows.GroupBy(r => r.ClientId).ToDictionary(g => g.Key, g => g.Select(r => r.BranchId).Order().ToList());
    }

    public async Task<ClientView> GetClientAsync(Guid id, CancellationToken ct)
    {
        var c = await VisibleClients().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw Errors.NotFound();
        var links = await BranchLinksAsync([id], ct);
        return ToView(c, links.GetValueOrDefault(id, []));
    }

    public static ClientView ToView(Client c, IReadOnlyList<Guid> branchIds) => new(
        c.Id, c.Version, c.CreatedAt, c.UpdatedAt, c.Code, c.Name, c.TaxId, c.BillingEmail,
        c.BillingAddress is null ? null : OrgValidation.ToView(c.BillingAddress), c.DefaultBranchId, c.BillingTrigger,
        c.PortalEnabled, c.Active, branchIds);

    public Task<Saved<ClientView>> PutClientAsync(Guid id, ClientInput input, CancellationToken ct) =>
        kit.WithOptionalKeyAsync("clientes.client.put", id, input, () => PutClientCoreAsync(id, input, ct),
            () => GetClientAsync(id, ct), ct);

    private async Task<Saved<ClientView>> PutClientCoreAsync(Guid id, ClientInput input, CancellationToken ct)
    {
        var code = OrgValidation.Code("/code", input.Code);
        var name = OrgValidation.Text("/name", input.Name);
        var taxId = string.IsNullOrWhiteSpace(input.TaxId) ? null : OrgValidation.TaxId("/taxId", input.TaxId);
        var billingEmail = CadastroValidation.OptionalEmail("/billingEmail", input.BillingEmail);
        var billingAddress = CadastroValidation.Address("/billingAddress", input.BillingAddress);
        var trigger = string.IsNullOrWhiteSpace(input.BillingTrigger) ? null
            : input.BillingTrigger.Trim() is "accept" or "completion" ? input.BillingTrigger.Trim()
            : throw Errors.Field("/billingTrigger", "invalido", "Use accept ou completion.");
        var branchIds = input.BranchIds ?? [];
        if (branchIds.Count == 0) throw Errors.Field("/branchIds", "obrigatorio", "Informe ao menos uma filial.");
        if (branchIds.Count > 100) throw Errors.Field("/branchIds", "limite", "Use até 100 filiais.");
        if (branchIds.Distinct().Count() != branchIds.Count) throw Errors.Field("/branchIds", "duplicado", "Filial repetida.");
        var defaultBranch = input.DefaultBranchId!.Value;
        if (!branchIds.Contains(defaultBranch))
            throw Errors.Field("/defaultBranchId", "fora_das_filiais", "A filial padrão precisa estar entre as filiais do cliente.");
        var active = input.Active!.Value;
        var portal = input.PortalEnabled!.Value;
        var reason = OrgValidation.OptionalText("/reason", input.Reason, 1000);
        var tenant = kit.Tenant;

        // Filiais visíveis ao ator (RLS de org.branch restringe ao alcance); inexistente e fora do escopo dão o mesmo erro.
        var branches = await db.Branches.AsNoTracking().Where(b => b.TenantId == tenant && branchIds.Contains(b.Id))
            .Select(b => new { b.Id, b.Active, b.Code }).ToListAsync(ct);
        for (var i = 0; i < branchIds.Count; i++)
        {
            if (!branches.Any(b => b.Id == branchIds[i]) || !kit.InScope(branchIds[i]))
                throw Errors.Field($"/branchIds/{i}", "fora_do_alcance", "Filial inexistente ou fora do seu alcance.");
        }

        if (kit.CreateOnly)
        {
            kit.RequireCreateHeaders();
            await kit.EnsureNewIdAsync(db.Clients, id, ct);
            for (var i = 0; i < branchIds.Count; i++)
            {
                if (!branches.Single(b => b.Id == branchIds[i]).Active)
                    throw Errors.Field($"/branchIds/{i}", "inativa", "Filial inativa não recebe novos clientes.");
            }
            await EnsureUniqueClientCodeAsync(code, null, ct);
            var c = new Client
            {
                Id = id, TenantId = tenant, Code = code, Name = name, TaxId = taxId, BillingEmail = billingEmail,
                BillingAddress = billingAddress, BillingTrigger = trigger, DefaultBranchId = defaultBranch, PortalEnabled = portal,
                Active = active,
            };
            db.Clients.Add(c);
            foreach (var b in branchIds)
                db.ClientBranches.Add(new ClientBranch { TenantId = tenant, ClientId = id, BranchId = b, CreatedAt = kit.Now });
            await kit.SaveAsync(ct, "Já existe cliente com este código.");
            audit.Record("clientes.client.create", "client", id, Snapshot(c, branchIds).Select(kv => new FieldChange(kv.Key, null, kv.Value)),
                reason, clientId: id);
            await db.SaveChangesAsync(ct);
            return new Saved<ClientView>(ToView(c, branchIds.Order().ToList()), true);
        }

        var client = await VisibleClients().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw Errors.NotFound();
        kit.RequireMatch(client.Version);
        var current = await db.ClientBranches.Where(cb => cb.TenantId == tenant && cb.ClientId == id).ToListAsync(ct);
        var currentIds = current.Select(cb => cb.BranchId).ToList();
        // Gestão de cliente multi-filial exige alcance sobre todas as filiais envolvidas.
        if (!kit.Covers(currentIds.Union(branchIds)))
            throw Errors.Forbidden("O cliente atende filiais fora do seu alcance.");
        var before = Snapshot(client, currentIds);

        var added = branchIds.Except(currentIds).ToList();
        var removed = currentIds.Except(branchIds).ToList();
        foreach (var b in added)
        {
            if (!branches.Single(x => x.Id == b).Active)
                throw Errors.Field($"/branchIds/{branchIds.IndexOf(b)}", "inativa", "Filial inativa não recebe novos clientes.");
        }
        if (active && !branches.Single(b => b.Id == defaultBranch).Active)
            throw Errors.Field("/defaultBranchId", "inativa", "A filial padrão de cliente ativo precisa estar ativa.");
        if (removed.Count > 0)
        {
            var deps = new List<CadastroDependency>();
            foreach (var b in removed)
                foreach (var p in probes) deps.AddRange(await p.ForClientBranchAsync(id, b, ct));
            if (deps.Count > 0)
                throw Errors.ActiveDependency("A filial possui operações abertas deste cliente. Trate-as antes de retirar a associação.", deps);
        }
        if (!string.Equals(client.Code, code, StringComparison.Ordinal)) await EnsureUniqueClientCodeAsync(code, id, ct);

        var wasPortal = client.PortalEnabled && client.Active;
        client.Code = code;
        client.Name = name;
        client.TaxId = taxId;
        client.BillingEmail = billingEmail;
        if (client.BillingAddress is null || OrgValidation.Flatten(client.BillingAddress) != OrgValidation.Flatten(billingAddress) ||
            client.BillingAddress.IbgeCode != billingAddress.IbgeCode || client.BillingAddress.Lat != billingAddress.Lat ||
            client.BillingAddress.Lng != billingAddress.Lng)
            client.BillingAddress = billingAddress;
        client.BillingTrigger = trigger;
        client.DefaultBranchId = defaultBranch;
        client.PortalEnabled = portal;
        client.Active = active;

        var changes = AuditWriter.Diff(before, Snapshot(client, branchIds)).ToList();
        if (changes.Count == 0) return new Saved<ClientView>(ToView(client, currentIds.Order().ToList()), false);

        db.ClientBranches.RemoveRange(current.Where(cb => removed.Contains(cb.BranchId)));
        foreach (var b in added)
            db.ClientBranches.Add(new ClientBranch { TenantId = tenant, ClientId = id, BranchId = b, CreatedAt = kit.Now });
        db.Entry(client).Property(x => x.UpdatedAt).IsModified = true;

        // Desabilitar portal ou inativar cliente revoga as sessões do portal cliente (próximo acesso) e suspende a escrita.
        var nowPortal = portal && active;
        if (wasPortal && !nowPortal)
        {
            var members = await db.Memberships.Where(m => m.TenantId == tenant && m.ClientId == id && m.Active).ToListAsync(ct);
            foreach (var m in members) AccessPolicy.BumpRevision(m);
        }
        await kit.SaveAsync(ct, "Já existe cliente com este código.");

        var action = before["active"] == "true" && !active ? "clientes.client.deactivate"
            : before["active"] == "false" && active ? "clientes.client.activate"
            : before["portalEnabled"] == "true" && !portal ? "clientes.client.portal-disable"
            : before["portalEnabled"] == "false" && portal ? "clientes.client.portal-enable"
            : "clientes.client.update";
        audit.Record(action, "client", id, changes, reason, clientId: id);
        await db.SaveChangesAsync(ct);
        return new Saved<ClientView>(ToView(client, branchIds.Order().ToList()), false);
    }

    private async Task EnsureUniqueClientCodeAsync(string code, Guid? except, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        if (await db.Clients.AsNoTracking().AnyAsync(c => c.TenantId == tenant && c.Code == code && c.Id != except, ct))
            throw Errors.Duplicate("Já existe cliente com este código.");
    }

    private static Dictionary<string, string?> Snapshot(Client c, IEnumerable<Guid> branchIds) => new()
    {
        ["code"] = c.Code, ["name"] = c.Name, ["taxId"] = CadastroValidation.Mask(c.TaxId),
        ["billingEmail"] = CadastroValidation.Mask(c.BillingEmail),
        ["billingAddress"] = c.BillingAddress is null ? null : OrgValidation.Flatten(c.BillingAddress),
        ["branchIds"] = string.Join(',', branchIds.Order()), ["defaultBranchId"] = c.DefaultBranchId?.ToString(),
        ["billingTrigger"] = c.BillingTrigger, ["portalEnabled"] = c.PortalEnabled ? "true" : "false",
        ["active"] = c.Active ? "true" : "false",
    };

    // ------------------------------------------------------------------ IClientCatalog

    public async Task<ClientSnapshot?> FindAsync(Guid clientId, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var c = await db.Clients.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == clientId, ct);
        if (c is null) return null;
        var links = await BranchLinksAsync([clientId], ct);
        var trigger = c.BillingTrigger ?? (await settings.ResolveAsync(kit.Now, ct)).BillingTrigger;
        return new ClientSnapshot(c.Id, c.Code, c.Name, c.Active, c.PortalEnabled, c.DefaultBranchId,
            links.GetValueOrDefault(clientId, []), trigger, c.ContactRestricted);
    }

    public async Task<bool> CanOrderAsync(Guid clientId, Guid branchId, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        return await db.Clients.AsNoTracking().AnyAsync(c => c.TenantId == tenant && c.Id == clientId && c.Active &&
            db.ClientBranches.Any(cb => cb.TenantId == tenant && cb.ClientId == clientId && cb.BranchId == branchId) &&
            db.Branches.Any(b => b.TenantId == tenant && b.Id == branchId && b.Active), ct);
    }

    // ================================================================== destinatários

    private static readonly Dictionary<string, Expression<Func<Recipient, object>>> RecipientSort = new()
    {
        ["createdAt"] = r => r.CreatedAt, ["name"] = r => r.Name, ["active"] = r => r.Active,
    };

    /// <summary>Destinatários de clientes visíveis (administrativo) ou do cliente do vínculo (portal cliente).</summary>
    private IQueryable<Recipient> VisibleRecipients(bool clientPortal)
    {
        var tenant = kit.Tenant;
        var q = db.Recipients.Where(r => r.TenantId == tenant);
        if (clientPortal)
        {
            var own = kit.Rc.RequireClient();
            return q.Where(r => r.ClientId == own);
        }
        var clients = VisibleClients().Select(c => c.Id);
        return q.Where(r => clients.Contains(r.ClientId));
    }

    public async Task<Page<RecipientView>> ListRecipientsAsync(PageQuery page, Guid? clientId, bool? active, bool clientPortal,
        CancellationToken ct)
    {
        var q = page.Validate(RecipientSort.Keys);
        if (!clientPortal && clientId is null)
            throw Errors.Field("/query/clientId", "obrigatorio", "Selecione o cliente antes de pesquisar.");
        var query = VisibleRecipients(clientPortal).AsNoTracking();
        if (clientId is { } cid) query = query.Where(r => r.ClientId == cid);
        if (active is not null) query = query.Where(r => r.Active == active);
        if (q is not null)
        {
            var p = CadastroKit.Like(q);
            query = query.Where(r => EF.Functions.ILike(EF.Functions.Unaccent(r.Name), EF.Functions.Unaccent(p)) ||
                                     (r.ExternalRef != null && EF.Functions.ILike(r.ExternalRef, p)));
        }
        var result = await query.ToPageAsync(page, RecipientSort, r => r.Id, r => r, ct: ct);
        var addresses = await AddressesAsync(result.Items.Select(r => r.Id).ToList(), ct);
        return new Page<RecipientView>(
            result.Items.Select(r => ToView(r, addresses.GetValueOrDefault(r.Id, []), clientPortal)).ToList(),
            result.PageNumber, result.PageSize, result.Total);
    }

    private async Task<Dictionary<Guid, List<RecipientAddress>>> AddressesAsync(List<Guid> recipientIds, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var rows = await db.RecipientAddresses.AsNoTracking()
            .Where(a => a.TenantId == tenant && recipientIds.Contains(a.RecipientId)).OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            .ToListAsync(ct);
        return rows.GroupBy(a => a.RecipientId).ToDictionary(g => g.Key, g => g.ToList());
    }

    public async Task<RecipientView> GetRecipientAsync(Guid id, bool clientPortal, CancellationToken ct)
    {
        var r = await VisibleRecipients(clientPortal).AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw Errors.NotFound();
        var addresses = await AddressesAsync([id], ct);
        return ToView(r, addresses.GetValueOrDefault(id, []), clientPortal);
    }

    public static RecipientView ToView(Recipient r, IReadOnlyList<RecipientAddress> addresses, bool clientPortal) => new(
        r.Id, r.Version, r.CreatedAt, r.UpdatedAt, clientPortal ? null : r.ClientId, r.Name, r.ExternalRef, r.Phone, r.Email,
        r.DefaultAddressId, r.Active,
        addresses.Select(a => new AddressEntryView(a.Id, a.Label, OrgValidation.ToView(a.Address), a.Active)).ToList());

    /// <summary>EP-04-06 (administrativo).</summary>
    public Task<Saved<RecipientView>> PutRecipientAsync(Guid id, RecipientInput input, CancellationToken ct) =>
        kit.WithOptionalKeyAsync("clientes.recipient.put", id, input,
            () => PutRecipientCoreAsync(id, input.ClientId!.Value, input.Name, input.ExternalRef, input.Phone, input.Email,
                input.Addresses, input.DefaultAddressId, input.Active, clientPortal: false, ct),
            () => GetRecipientAsync(id, false, ct), ct);

    /// <summary>EP-04-09 (agenda do cliente).</summary>
    public Task<Saved<RecipientView>> PutBookRecipientAsync(Guid id, BookRecipientInput input, CancellationToken ct) =>
        kit.WithOptionalKeyAsync("clientes.book.put", id, input,
            () => PutRecipientCoreAsync(id, kit.Rc.RequireClient(), input.Name, input.ExternalRef, input.Phone, input.Email,
                input.Addresses, input.DefaultAddressId, input.Active, clientPortal: true, ct),
            () => GetRecipientAsync(id, true, ct), ct);

    private async Task<Saved<RecipientView>> PutRecipientCoreAsync(Guid id, Guid clientId, string nameRaw, string? refRaw,
        string? phoneRaw, string? emailRaw, List<AddressEntryInput>? entries, Guid? defaultAddressId, bool? activeRaw,
        bool clientPortal, CancellationToken ct)
    {
        var name = OrgValidation.Text("/name", nameRaw);
        var externalRef = OrgValidation.OptionalText("/externalRef", refRaw, 40);
        var phone = CadastroValidation.OptionalPhone("/phone", phoneRaw);
        var email = CadastroValidation.OptionalEmail("/email", emailRaw);
        var active = activeRaw!.Value;
        var parsed = ParseEntries(entries, defaultAddressId!.Value);
        var tenant = kit.Tenant;

        // Cliente visível ao ator: inexistente, de outro tenant ou fora do alcance → mesmo erro de campo.
        if (!clientPortal && !await VisibleClients().AnyAsync(c => c.Id == clientId, ct))
            throw Errors.Field("/clientId", "inexistente", "Cliente inexistente ou fora do seu alcance.");

        var recipientAction = clientPortal ? "clientes.book" : "clientes.recipient";
        if (kit.CreateOnly)
        {
            kit.RequireCreateHeaders();
            await kit.EnsureNewIdAsync(db.Recipients, id, ct);
            var ids = parsed.Select(p => p.Id).ToList();
            if (await db.RecipientAddresses.AsNoTracking().AnyAsync(a => ids.Contains(a.Id), ct))
                throw Errors.Field("/addresses", "duplicado", "Identificador de endereço já utilizado.");
            if (externalRef is not null) await EnsureUniqueRefAsync(clientId, externalRef, null, ct);
            var r = new Recipient
            {
                Id = id, TenantId = tenant, ClientId = clientId, Name = name, ExternalRef = externalRef, Phone = phone,
                Email = email, DefaultAddressId = defaultAddressId.Value, Active = active,
            };
            db.Recipients.Add(r);
            var created = parsed.Select(p => new RecipientAddress
            {
                Id = p.Id, TenantId = tenant, ClientId = clientId, RecipientId = id, Label = p.Label, Address = p.Address, Active = p.Active,
            }).ToList();
            db.RecipientAddresses.AddRange(created);
            await kit.SaveAsync(ct, "Já existe destinatário com esta referência para o cliente.");
            audit.Record(recipientAction + ".create", "recipient", id,
                RecipientSnapshot(r, created).Select(kv => new FieldChange(kv.Key, null, kv.Value)), clientId: clientId);
            await db.SaveChangesAsync(ct);
            return new Saved<RecipientView>(ToView(r, created, clientPortal), true);
        }

        var recipient = await VisibleRecipients(clientPortal).SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw Errors.NotFound();
        kit.RequireMatch(recipient.Version);
        if (recipient.ClientId != clientId)
            throw Errors.Field("/clientId", "imutavel", "O cliente do destinatário não pode ser alterado.");
        var existing = await db.RecipientAddresses.Where(a => a.TenantId == tenant && a.RecipientId == id).OrderBy(a => a.CreatedAt)
            .ToListAsync(ct);
        var before = RecipientSnapshot(recipient, existing);
        var newIds = parsed.Select(p => p.Id).Except(existing.Select(a => a.Id)).ToList();
        if (newIds.Count > 0 && await db.RecipientAddresses.AsNoTracking().AnyAsync(a => newIds.Contains(a.Id), ct))
            throw Errors.Field("/addresses", "duplicado", "Identificador de endereço já utilizado.");
        if (externalRef is not null && externalRef != recipient.ExternalRef) await EnsureUniqueRefAsync(clientId, externalRef, id, ct);

        if (recipient.ContactRestricted && active && !recipient.Active)
            throw Errors.State("Destinatário com uso restrito por solicitação do titular; reative somente após a revisão do caso.");
        recipient.Name = name;
        recipient.ExternalRef = externalRef;
        recipient.Phone = phone;
        recipient.Email = email;
        recipient.DefaultAddressId = defaultAddressId.Value;
        recipient.Active = active;
        foreach (var p in parsed)
        {
            var row = existing.SingleOrDefault(a => a.Id == p.Id);
            if (row is null)
            {
                row = new RecipientAddress
                {
                    Id = p.Id, TenantId = tenant, ClientId = clientId, RecipientId = id, Label = p.Label, Address = p.Address, Active = p.Active,
                };
                db.RecipientAddresses.Add(row);
                existing.Add(row);
                continue;
            }
            if (row.Label != p.Label || row.Active != p.Active || OrgValidation.Flatten(row.Address) != OrgValidation.Flatten(p.Address) ||
                row.Address.IbgeCode != p.Address.IbgeCode || row.Address.Lat != p.Address.Lat || row.Address.Lng != p.Address.Lng)
            {
                row.Label = p.Label;
                row.Active = p.Active;
                row.Address = p.Address;
            }
        }
        // Endereço omitido é inativado (histórico e snapshots preservados; nunca excluído).
        foreach (var row in existing.Where(a => a.Active && parsed.All(p => p.Id != a.Id))) row.Active = false;

        var changes = AuditWriter.Diff(before, RecipientSnapshot(recipient, existing)).ToList();
        if (changes.Count == 0) return new Saved<RecipientView>(ToView(recipient, existing, clientPortal), false);
        // Versão do agregado sobe também quando só os endereços mudam (ETag do destinatário cobre a agenda).
        db.Entry(recipient).Property(x => x.UpdatedAt).IsModified = true;
        await kit.SaveAsync(ct, "Já existe destinatário com esta referência para o cliente.");
        var action = before["active"] == "true" && !active ? ".deactivate" : before["active"] == "false" && active ? ".activate" : ".update";
        audit.Record(recipientAction + action, "recipient", id, changes, clientId: clientId);
        await db.SaveChangesAsync(ct);
        return new Saved<RecipientView>(ToView(recipient, existing, clientPortal), false);
    }

    private sealed record ParsedEntry(Guid Id, string Label, Address Address, bool Active);

    private static List<ParsedEntry> ParseEntries(List<AddressEntryInput>? entries, Guid defaultId)
    {
        if (entries is null || entries.Count == 0) throw Errors.Field("/addresses", "obrigatorio", "Informe ao menos um endereço.");
        if (entries.Count > 20) throw Errors.Field("/addresses", "limite", "Use até 20 endereços por destinatário.");
        var list = new List<ParsedEntry>();
        for (var i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            var id = e.Id!.Value;
            if (id == Guid.Empty) throw Errors.Field($"/addresses/{i}/id", "invalido", "Identificador inválido.");
            if (list.Any(x => x.Id == id)) throw Errors.Field($"/addresses/{i}/id", "duplicado", "Endereço repetido.");
            list.Add(new ParsedEntry(id, OrgValidation.Text($"/addresses/{i}/label", e.Label),
                CadastroValidation.Address($"/addresses/{i}/address", e.Address), e.Active!.Value));
        }
        var def = list.FirstOrDefault(x => x.Id == defaultId);
        if (def is null) throw Errors.Field("/defaultAddressId", "inexistente", "Marque um dos endereços como padrão.");
        if (!def.Active) throw Errors.Field("/defaultAddressId", "inativo", "O endereço padrão precisa estar ativo.");
        return list;
    }

    private async Task EnsureUniqueRefAsync(Guid clientId, string externalRef, Guid? except, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        if (await db.Recipients.AsNoTracking().AnyAsync(r => r.TenantId == tenant && r.ClientId == clientId &&
                                                            r.ExternalRef == externalRef && r.Id != except, ct))
            throw Errors.Duplicate("Já existe destinatário com esta referência para o cliente.");
    }

    /// <summary>Impressão curta do endereço completo (detecta mudança de logradouro/número sem gravá-los na trilha).</summary>
    private static string Fingerprint(Address a) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes($"{OrgValidation.Flatten(a)}|{a.IbgeCode}|{a.Lat}|{a.Lng}")))[..10];

    private static Dictionary<string, string?> RecipientSnapshot(Recipient r, IEnumerable<RecipientAddress> addresses) => new()
    {
        ["name"] = r.Name, ["externalRef"] = r.ExternalRef, ["phone"] = CadastroValidation.Mask(r.Phone),
        ["email"] = CadastroValidation.Mask(r.Email), ["defaultAddressId"] = r.DefaultAddressId.ToString(),
        ["active"] = r.Active ? "true" : "false",
        // Endereço de pessoa: trilha registra identificação, rótulo, CEP/município e estado, sem logradouro e número.
        ["addresses"] = string.Join("; ", addresses.OrderBy(a => a.Id).Select(a =>
            $"{a.Id}:{a.Label}:{a.Address.Cep}:{a.Address.Municipality}/{a.Address.Uf}:{(a.Active ? "ativo" : "inativo")}:{Fingerprint(a.Address)}")),
    };
}
