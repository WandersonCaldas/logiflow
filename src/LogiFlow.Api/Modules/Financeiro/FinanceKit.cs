using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Operacao;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LogiFlow.Api.Modules.Financeiro;

/// <summary>Apoio comum dos serviços do PK-10 (sem HttpContext: os mesmos comandos rodam em itens de job).</summary>
public sealed class FinanceKit(OpsKit ops, SecurityEventWriter security)
{
    public OpsKit Ops => ops;
    public AppDbContext Db => ops.Db;
    public RequestContext Rc => ops.Rc;
    public AuditWriter Audit => ops.Audit;
    public DateTimeOffset Now => ops.Now;
    public Guid Tenant => ops.Tenant;
    public bool InScope(Guid branchId) => ops.InScope(branchId);

    public Task LockAsync(string key, CancellationToken ct) => ops.LockAsync(key, ct);

    /// <summary>Data local de hoje na filial.</summary>
    public async Task<DateOnly> TodayAsync(Guid branchId, CancellationToken ct) =>
        FinanceRules.LocalDate(Now, await TimezoneAsync(branchId, ct));

    public async Task<string> TimezoneAsync(Guid branchId, CancellationToken ct)
    {
        var tenant = Tenant;
        return await Db.Branches.AsNoTracking().Where(b => b.TenantId == tenant && b.Id == branchId).Select(b => b.Timezone).SingleOrDefaultAsync(ct)
               ?? "America/Sao_Paulo";
    }

    /// <summary>Fusos das filiais do tenant (indicador de vencida por filial).</summary>
    public async Task<Dictionary<Guid, string>> TimezonesAsync(CancellationToken ct)
    {
        var tenant = Tenant;
        return await Db.Branches.AsNoTracking().Where(b => b.TenantId == tenant).ToDictionaryAsync(b => b.Id, b => b.Timezone, ct);
    }

    public DateOnly Today(Dictionary<Guid, string> zones, Guid branchId) =>
        FinanceRules.LocalDate(Now, zones.GetValueOrDefault(branchId, "America/Sao_Paulo"));

    /// <summary>Hoje no fuso padrão da operação (filtros de lista; o indicador por linha usa o fuso da filial).</summary>
    public DateOnly OperationToday => FinanceRules.LocalDate(Now, "America/Sao_Paulo");

    /// <summary>Ator corrente (vínculo e conta) para a separação de funções.</summary>
    public (Guid Membership, Guid Account) Actor => (Rc.RequireMembership(), Rc.RequireAccount());

    /// <summary>
    /// Recusa por separação de funções: evento de segurança em transação própria (persiste mesmo com o comando
    /// revertido), como na dupla decisão do M24.
    /// </summary>
    public Task DeniedAsync(string eventType, CancellationToken ct) => security.WriteAsync(eventType, "denied", null, Rc.CorrelationId);

    public async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await Db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg)
        {
            throw Translate(pg) ?? (Exception)ex;
        }
    }

    public static ProblemException? Translate(PostgresException pg) => pg.SqlState switch
    {
        PostgresErrorCodes.UniqueViolation => pg.ConstraintName switch
        {
            "ux_invoice_draft_scope" => Errors.Duplicate("Já existe um rascunho de fatura para esta filial, cliente e período."),
            "ux_invoice_item_charge" => Errors.State("Um dos encargos já está em outra fatura. Atualize a lista e revise a seleção."),
            "ux_invoice_number" => Errors.State("Emissão concorrente da mesma numeração. Tente novamente."),
            "ux_ledger_payment_ref" => Errors.Duplicate("Já existe recebimento com esta referência externa para o cliente."),
            "ux_settlement_draft_scope" => Errors.Duplicate("Já existe um rascunho de acerto para este entregador, filial e período."),
            "ux_settlement_item_commission" => Errors.State("Uma das comissões já está em outro acerto. Atualize a lista e revise a seleção."),
            "ux_settlement_payment_ref" => Errors.Duplicate("Já existe pagamento de acerto com esta referência."),
            "ux_commission_policy_key_revision" => Errors.State("Outra versão da política foi criada ao mesmo tempo. Recarregue."),
            "ux_charge_source" or "ux_commission_source" => Errors.State("O lançamento já foi registrado por outra operação concorrente."),
            var n when n?.StartsWith("pk_", StringComparison.Ordinal) == true => Errors.NotFound(),
            _ => Errors.Duplicate("Registro duplicado."),
        },
        PostgresErrorCodes.CheckViolation => Errors.Rule("A operação viola uma regra financeira (valores, estados ou separação de funções)."),
        PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected =>
            Errors.State("Operação concorrente sobre o mesmo registro. Recarregue e tente novamente."),
        _ => null,
    };

    /// <summary>Período DateRange (tipos.md): início &lt; fim, até 366 dias.</summary>
    public static (DateOnly From, DateOnly To) Period(string field, DateRangeInput? p)
    {
        if (p?.From is not { } from) throw Errors.Field(field + "/from", "obrigatorio", "Informe o início do período.");
        if (p.To is not { } to) throw Errors.Field(field + "/to", "obrigatorio", "Informe o fim do período (excluído).");
        if (to <= from) throw Errors.Field(field + "/to", "invalido", "O fim do período deve ser posterior ao início.");
        if (to.DayNumber - from.DayNumber > 366) throw Errors.Field(field + "/to", "invalido", "O período máximo é de 366 dias.");
        return (from, to);
    }

    /// <summary>Filtro opcional from/to (datas locais); fim posterior ao início e até 366 dias.</summary>
    public static void CheckRange(DateOnly? from, DateOnly? to)
    {
        if (from is { } f && to is { } t && (t <= f || t.DayNumber - f.DayNumber > 366))
            throw Errors.Field("/query/to", "invalido", "Informe um período com fim posterior ao início e até 366 dias.");
    }

    /// <summary>Texto obrigatório com motivo mínimo (separação de funções e trilha).</summary>
    public static string Reason(string field, string? raw, int min = 5)
    {
        var v = Organizacao.OrgValidation.Text(field, raw, 1000);
        if (v.Length < min) throw Errors.Field(field, "curto", $"Descreva o motivo com ao menos {min} caracteres.");
        return v;
    }

    /// <summary>
    /// Vincula o comprovante (finalidade financeira, limpo, enviado pelo próprio ator e ainda sem dono) ao registro.
    /// Filial e cliente do arquivo, quando informados, devem ser os do registro.
    /// </summary>
    public async Task LinkFileAsync(Guid fileId, string ownerType, Guid ownerId, Guid branchId, Guid? clientId, CancellationToken ct)
    {
        var tenant = Tenant;
        var me = Rc.RequireMembership();
        var f = await Db.Files.SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == fileId && x.UploaderId == me, ct)
                ?? throw Errors.Field("/fileId", "inexistente", "Comprovante inexistente ou enviado por outra pessoa.");
        if (f.Purpose != "finance") throw Errors.Field("/fileId", "finalidade", "Envie o comprovante com a finalidade financeira.");
        if (f.OwnerId is not null && (f.OwnerType != ownerType || f.OwnerId != ownerId)) throw Errors.State("O comprovante já está vinculado a outro registro.");
        if ((f.BranchId is { } b && b != branchId) || (f.ClientId is { } c && c != clientId))
            throw Errors.Field("/fileId", "escopo", "O comprovante pertence a outra filial ou cliente.");
        Notificacoes.Files.FileService.EnsureServable(f);
        f.OwnerType = ownerType;
        f.OwnerId = ownerId;
        f.BranchId = branchId;
        f.ClientId ??= clientId;
        Audit.Record("file.link", "file_asset", f.Id, [new FieldChange("owner", null, $"{ownerType}:{ownerId}")], branchId: branchId, clientId: clientId);
    }
}
