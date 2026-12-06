using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Auditoria.Privacy;
using LogiFlow.Api.Modules.Cadastros;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Operacao;

/// <summary>Regras comuns das fontes M24 do PK-04 (snapshots de contato dos pedidos).</summary>
internal static class OpsPrivacy
{
    /// <summary>E-mail (minúsculo) ou telefone E.164 ("+" + dígitos) a partir da referência normalizada do caso.</summary>
    public static (string? Email, string? Phone) Keys(PrivacySubject s)
    {
        var key = s.Normalized;
        if (key.Length == 0) return (null, null);
        if (s.Reference.Contains('@')) return (key, null);
        return key.All(char.IsAsciiDigit) ? (null, "+" + key) : (null, null);
    }

    public static string Line(Address a) =>
        $"{a.Street}, {a.Number}{(a.Complement is null ? "" : " " + a.Complement)} · {a.District} · {a.Municipality}/{a.Uf} · {a.Cep}";

    /// <summary>Mantém CEP/UF/município (granularidade regional para indicadores e faturamento) e retira o restante.</summary>
    public static Address Regional(Address a) => new()
    {
        Cep = a.Cep, Uf = a.Uf, Municipality = a.Municipality, IbgeCode = a.IbgeCode, Street = "Anonimizado", Number = "s/n", District = "Anonimizado",
    };
}

/// <summary>
/// M24 × M10 · remetente e destinatário das encomendas (snapshots de ops.shipment). Localizado no tenant/cliente do
/// caso pelo e-mail ou telefone de origem/destino. Sem restrição própria (o snapshot é dado do pedido já emitido; a
/// restrição de comunicação usa ContactRestricted do cliente/destinatário). A anonimização substitui nome, telefone,
/// e-mail e logradouro nas duas pontas e preserva chaves, códigos, eventos e CEP/UF/município.
/// </summary>
public sealed class ShipmentContactSource : IPersonalDataSource
{
    public string Category => "operacao.encomenda-contato";
    public string Label => "Remetente e destinatário das encomendas";
    public string Module => "M10";
    public PersonalDataSupport Supports => PersonalDataSupport.Extract | PersonalDataSupport.Anonymize;

    private static async Task<List<Shipment>> FindAsync(AppDbContext db, PrivacySubject s, CancellationToken ct)
    {
        var (email, phone) = OpsPrivacy.Keys(s);
        if (email is null && phone is null) return [];
        var q = db.Set<Shipment>().Where(x => x.TenantId == s.TenantId);
        if (s.ClientId is { } c) q = q.Where(x => x.ClientId == c);
        return email is not null
            ? await q.Where(x => (x.OriginEmail != null && x.OriginEmail.ToLower() == email) || (x.DestinationEmail != null && x.DestinationEmail.ToLower() == email))
                .OrderBy(x => x.CreatedAt).Take(5000).ToListAsync(ct)
            : await q.Where(x => x.OriginPhone == phone || x.DestinationPhone == phone).OrderBy(x => x.CreatedAt).Take(5000).ToListAsync(ct);
    }

    private static bool Origin(Shipment x, PrivacySubject s) =>
        string.Equals(x.OriginEmail, s.Normalized, StringComparison.OrdinalIgnoreCase) || x.OriginPhone == "+" + s.Normalized;

    private static bool Destination(Shipment x, PrivacySubject s) =>
        string.Equals(x.DestinationEmail, s.Normalized, StringComparison.OrdinalIgnoreCase) || x.DestinationPhone == "+" + s.Normalized;

    public async Task<IReadOnlyList<PersonalDataItem>> ExtractAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct)
    {
        var items = new List<PersonalDataItem>();
        foreach (var x in await FindAsync(db, subject, ct))
        {
            items.Add(new("encomenda", $"{x.Ref} · {x.TrackingCode}"));
            if (Origin(x, subject))
            {
                items.Add(new("remetente", x.OriginName));
                items.Add(new("remetenteContato", string.Join(" · ", new[] { x.OriginPhone, x.OriginEmail }.Where(v => v is not null))));
                items.Add(new("remetenteEndereco", OpsPrivacy.Line(x.OriginAddress)));
            }
            if (Destination(x, subject))
            {
                items.Add(new("destinatario", x.DestinationName));
                items.Add(new("destinatarioContato", string.Join(" · ", new[] { x.DestinationPhone, x.DestinationEmail }.Where(v => v is not null))));
                items.Add(new("destinatarioEndereco", OpsPrivacy.Line(x.DestinationAddress)));
            }
        }
        return items;
    }

    public Task<int> RestrictAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct) => Task.FromResult(0);

    public async Task<int> AnonymizeAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct)
    {
        var found = await FindAsync(db, subject, ct);
        foreach (var x in found)
        {
            if (Origin(x, subject))
            {
                x.OriginName = "Remetente anonimizado";
                x.OriginEmail = null;
                x.OriginPhone = null;
                x.OriginAddress = OpsPrivacy.Regional(x.OriginAddress);
            }
            if (Destination(x, subject))
            {
                x.DestinationName = "Destinatário anonimizado";
                x.DestinationEmail = null;
                x.DestinationPhone = null;
                x.DestinationAddress = OpsPrivacy.Regional(x.DestinationAddress);
            }
        }
        await db.SaveChangesAsync(ct);
        return found.Count;
    }
}

/// <summary>M24 × M09 · contato de origem das coletas (snapshot de ops.pickup). Mesmas regras da fonte de encomendas.</summary>
public sealed class PickupContactSource : IPersonalDataSource
{
    public string Category => "operacao.coleta-contato";
    public string Label => "Contato de origem das coletas";
    public string Module => "M09";
    public PersonalDataSupport Supports => PersonalDataSupport.Extract | PersonalDataSupport.Anonymize;

    private static async Task<List<Pickup>> FindAsync(AppDbContext db, PrivacySubject s, CancellationToken ct)
    {
        var (email, phone) = OpsPrivacy.Keys(s);
        if (email is null && phone is null) return [];
        var q = db.Set<Pickup>().Where(x => x.TenantId == s.TenantId);
        if (s.ClientId is { } c) q = q.Where(x => x.ClientId == c);
        return email is not null
            ? await q.Where(x => x.OriginEmail != null && x.OriginEmail.ToLower() == email).OrderBy(x => x.CreatedAt).Take(5000).ToListAsync(ct)
            : await q.Where(x => x.OriginPhone == phone).OrderBy(x => x.CreatedAt).Take(5000).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<PersonalDataItem>> ExtractAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct)
    {
        var items = new List<PersonalDataItem>();
        foreach (var x in await FindAsync(db, subject, ct))
        {
            items.Add(new("coleta", x.Ref));
            items.Add(new("contato", x.OriginName));
            items.Add(new("contatoMeios", string.Join(" · ", new[] { x.OriginPhone, x.OriginEmail }.Where(v => v is not null))));
            items.Add(new("endereco", OpsPrivacy.Line(x.OriginAddress)));
        }
        return items;
    }

    public Task<int> RestrictAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct) => Task.FromResult(0);

    public async Task<int> AnonymizeAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct)
    {
        var found = await FindAsync(db, subject, ct);
        foreach (var x in found)
        {
            x.OriginName = "Contato anonimizado";
            x.OriginEmail = null;
            x.OriginPhone = null;
            x.OriginAddress = OpsPrivacy.Regional(x.OriginAddress);
        }
        await db.SaveChangesAsync(ct);
        return found.Count;
    }
}

/// <summary>IClientDependencyProbe (PK-03): coletas e encomendas abertas do cliente na filial impedem retirar o vínculo.</summary>
public sealed class OpenOperationsProbe(AppDbContext db, Infrastructure.Security.RequestContext rc) : IClientDependencyProbe
{
    private static readonly string[] OpenPickup = [PickupStates.Requested, PickupStates.Scheduled, PickupStates.Assigned, PickupStates.Failed];
    private static readonly string[] OpenShipment = [ShipmentStates.Requested, ShipmentStates.Accepted, ShipmentStates.InOperation];

    public async Task<IReadOnlyList<CadastroDependency>> ForClientBranchAsync(Guid clientId, Guid branchId, CancellationToken ct)
    {
        var tenant = rc.RequireTenant();
        var pickups = await db.Set<Pickup>().CountAsync(p => p.TenantId == tenant && p.ClientId == clientId && p.BranchId == branchId &&
                                                             OpenPickup.Contains(p.Status), ct);
        var shipments = await db.Set<Shipment>().CountAsync(s => s.TenantId == tenant && s.ClientId == clientId && s.BranchId == branchId &&
                                                                 OpenShipment.Contains(s.TrackingState), ct);
        var deps = new List<CadastroDependency>();
        if (pickups > 0) deps.Add(new CadastroDependency("pickup", null, "Coletas abertas", pickups));
        if (shipments > 0) deps.Add(new CadastroDependency("shipment", null, "Encomendas abertas", shipments));
        return deps;
    }
}

/// <summary>IShipmentPricingProbe (PK-05): encomenda visível no escopo. Invoiced: frete faturado numa fatura emitida (PK-10).</summary>
public sealed class ShipmentPricingProbe(AppDbContext db, Infrastructure.Security.RequestContext rc) : Tarifas.IShipmentPricingProbe
{
    public async Task<Tarifas.PricedShipment?> FindAsync(Guid shipmentId, CancellationToken ct)
    {
        var tenant = rc.RequireTenant();
        return await db.Set<Shipment>().AsNoTracking().Where(s => s.TenantId == tenant && s.Id == shipmentId)
            .Select(s => new Tarifas.PricedShipment(s.Id, s.Version, s.BranchId, s.ClientId,
                db.Set<Financeiro.Charge>().Any(c => c.TenantId == s.TenantId && c.ShipmentId == s.Id && c.Kind == Financeiro.ChargeKinds.Freight &&
                                                    c.Status == Financeiro.ChargeStates.Invoiced))).SingleOrDefaultAsync(ct);
    }
}
