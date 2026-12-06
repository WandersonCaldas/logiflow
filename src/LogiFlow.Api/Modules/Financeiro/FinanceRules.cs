using System.Globalization;
using LogiFlow.Api.Infrastructure.Http;

namespace LogiFlow.Api.Modules.Financeiro;

/// <summary>Regras puras de M21 (saldo, estado derivado e validações monetárias). Testadas sem banco.</summary>
public static class FinanceRules
{
    public static decimal Money(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    public static string Text(decimal v) => Money(v).ToString("0.00", CultureInfo.InvariantCulture);

    public static string? Text(decimal? v) => v is { } d ? Text(d) : null;

    /// <summary>Valor monetário positivo (ou zero quando permitido) em string com ponto e até 2 casas.</summary>
    public static decimal ParseMoney(string field, string? raw, bool allowZero = false, decimal max = 10_000_000m)
    {
        var s = (raw ?? "").Trim();
        if (!decimal.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) || v < 0 || v > max ||
            (!allowZero && v == 0) || (s.Contains('.') && s[(s.IndexOf('.') + 1)..].Length > 2))
            throw Errors.Field(field, "invalido", allowZero ? "Informe um valor em reais com até 2 casas decimais." : "Informe um valor positivo em reais com até 2 casas decimais.");
        return v;
    }

    /// <summary>Percentual de 0 a 100 com até 4 casas (dec4).</summary>
    public static decimal ParsePct(string field, string? raw)
    {
        var s = (raw ?? "").Trim();
        if (!decimal.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) || v < 0 || v > 100 ||
            (s.Contains('.') && s[(s.IndexOf('.') + 1)..].Length > 4))
            throw Errors.Field(field, "invalido", "Informe um percentual de 0 a 100 com até 4 casas decimais.");
        return v;
    }

    public static string Pct(decimal v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>Lançamento aprovado do livro (tipo e valor absoluto) para o cálculo de saldo.</summary>
    public readonly record struct Entry(string Kind, decimal Amount);

    /// <summary>Recebimentos líquidos = recebimentos − estornos de recebimento aprovados.</summary>
    public static decimal NetPayments(IEnumerable<Entry> approved)
    {
        var list = approved as IReadOnlyCollection<Entry> ?? approved.ToList();
        return list.Where(e => e.Kind == LedgerKinds.Payment).Sum(e => e.Amount) - list.Where(e => e.Kind == LedgerKinds.PaymentReversal).Sum(e => e.Amount);
    }

    /// <summary>Valor devido antes dos recebimentos = total + débitos − créditos (o cancelamento é marcador de valor zero).</summary>
    public static decimal Due(decimal billedTotal, IEnumerable<Entry> approved)
    {
        var list = approved as IReadOnlyCollection<Entry> ?? approved.ToList();
        return billedTotal + list.Where(e => e.Kind == LedgerKinds.Debit).Sum(e => e.Amount)
               - list.Where(e => e.Kind is LedgerKinds.Credit or LedgerKinds.Cancel).Sum(e => e.Amount);
    }

    /// <summary>RN-21-03: saldo = total + débitos aprovados − créditos aprovados − recebimentos líquidos.</summary>
    public static decimal Balance(decimal billedTotal, IEnumerable<Entry> approved)
    {
        var list = approved as IReadOnlyCollection<Entry> ?? approved.ToList();
        return Due(billedTotal, list) - NetPayments(list);
    }

    /// <summary>Estado de fatura emitida derivado do saldo (cancelada é terminal e decidida por lançamento próprio).</summary>
    public static string StatusOf(string current, decimal balance, decimal netPayments)
    {
        if (current is InvoiceStates.Draft or InvoiceStates.Canceled) return current;
        if (balance == 0) return InvoiceStates.Paid;
        return netPayments > 0 ? InvoiceStates.PartiallyPaid : InvoiceStates.Issued;
    }

    /// <summary>Vencida é indicador de data/saldo, não estado (Estados e transições de M21).</summary>
    public static bool Overdue(string status, decimal balance, DateOnly dueDate, DateOnly today) =>
        InvoiceStates.Open.Contains(status) && balance > 0 && dueDate < today;

    /// <summary>
    /// Efeito de um lançamento proposto/aprovado sobre o saldo: valida saldo não negativo (RN-21-03) e devolve o saldo
    /// resultante. <paramref name="reversedSoFar"/>: estornos já aprovados do recebimento de origem.
    /// </summary>
    public static decimal Apply(decimal billedTotal, IReadOnlyCollection<Entry> approved, Entry next)
    {
        var after = Balance(billedTotal, approved.Append(next).ToList());
        if (after < 0) throw Errors.Rule("O lançamento deixaria o saldo da fatura negativo.");
        return after;
    }

    /// <summary>Data local (fuso da filial) de um instante; competência e vencimentos usam datas locais.</summary>
    public static DateOnly LocalDate(DateTimeOffset at, string timezone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, Zone(timezone)).DateTime);

    public static TimeZoneInfo Zone(string timezone) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(timezone, out var z) ? z : TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    /// <summary>Vencimento de demonstração (D03): 15 dias corridos.</summary>
    public const int DefaultDueDays = 15;
}

/// <summary>Candidata a política de comissão (RN-22-01).</summary>
public sealed record PolicyCandidate(
    Guid Id, Guid? BranchId, Guid? CourierId, string EventType, string Unit, string Mode, decimal? Amount, decimal? Pct, bool IncludeExtras,
    DateTimeOffset From, DateTimeOffset? Until, int Revision);

/// <summary>Volume para rateio (ordinal, peso faturável individual).</summary>
public readonly record struct ShareVolume(Guid Id, int Ordinal, decimal BillableKg);

/// <summary>Cálculo puro de comissões (RN-22-01/02, detalhes operacionais de M22). Testado sem banco.</summary>
public static class CommissionMath
{
    /// <summary>
    /// Política vigente no instante: entregador exato vence geral, depois filial exata. Ordem de precedência:
    /// entregador+filial, entregador, filial, geral. Sem vigente → null (pendência de configuração).
    /// </summary>
    public static PolicyCandidate? Pick(IEnumerable<PolicyCandidate> all, Guid branchId, Guid courierId, string eventType, DateTimeOffset at) =>
        all.Where(p => p.EventType == eventType && p.From <= at && (p.Until is null || p.Until > at) &&
                       (p.CourierId is null || p.CourierId == courierId) && (p.BranchId is null || p.BranchId == branchId))
            .OrderByDescending(p => p.CourierId is not null)
            .ThenByDescending(p => p.BranchId is not null)
            .ThenByDescending(p => p.From)
            .ThenByDescending(p => p.Revision)
            .FirstOrDefault();

    /// <summary>Valor de uma unidade: fixo por unidade ou percentual (0–100) da base, arredondamento M07.</summary>
    public static decimal Amount(PolicyCandidate p, decimal unitBase) => p.Mode == CommissionModes.Fixed
        ? FinanceRules.Money(p.Amount ?? 0)
        : FinanceRules.Money(unitBase * (p.Pct ?? 0) / 100m);

    /// <summary>Simulação (EP-22-05): unitCount unidades com a base total informada.</summary>
    public static decimal Quote(PolicyCandidate p, decimal totalBase, int unitCount) => p.Mode == CommissionModes.Fixed
        ? FinanceRules.Money((p.Amount ?? 0) * unitCount)
        : FinanceRules.Money(totalBase * (p.Pct ?? 0) / 100m);

    public static string Formula(PolicyCandidate p, decimal unitBase, string eventType, int revision) => p.Mode == CommissionModes.Fixed
        ? $"Fixo R$ {FinanceRules.Text(p.Amount ?? 0)} por {(p.Unit == CommissionUnits.Volume ? "volume" : "encomenda")} · evento {eventType} · política v{revision}"
        : $"{FinanceRules.Pct(p.Pct ?? 0)}% × base R$ {FinanceRules.Text(unitBase)}{(p.IncludeExtras ? " (com adicionais)" : " (frete líquido)")} · evento {eventType} · política v{revision}";

    /// <summary>
    /// Rateio do frete entre volumes proporcional ao peso faturável individual (detalhes de M22): centavos restantes
    /// por maior resto e desempate por ordinal. A soma das partes é exatamente o total.
    /// </summary>
    public static IReadOnlyDictionary<Guid, decimal> Split(decimal total, IReadOnlyList<ShareVolume> volumes)
    {
        var result = new Dictionary<Guid, decimal>();
        if (volumes.Count == 0) return result;
        var cents = (long)Math.Round(total * 100m, MidpointRounding.AwayFromZero);
        var weights = volumes.Select(v => Math.Max(v.BillableKg, 0m)).ToList();
        var sum = weights.Sum();
        if (sum == 0) weights = volumes.Select(_ => 1m).ToList();
        sum = weights.Sum();
        var exact = weights.Select(w => cents * w / sum).ToList();
        var floors = exact.Select(e => (long)Math.Floor(e)).ToList();
        var rest = cents - floors.Sum();
        var order = volumes.Select((v, i) => (i, frac: exact[i] - floors[i], v.Ordinal))
            .OrderByDescending(x => x.frac).ThenBy(x => x.Ordinal).Select(x => x.i).ToList();
        for (var k = 0; k < rest; k++) floors[order[k % order.Count]]++;
        for (var i = 0; i < volumes.Count; i++) result[volumes[i].Id] = floors[i] / 100m;
        return result;
    }

    /// <summary>Peso faturável individual: maior entre real e cubado (dimensões em cm × fator kg/m³).</summary>
    public static decimal BillableKg(decimal weightKg, decimal lengthCm, decimal widthCm, decimal heightCm, decimal factor) =>
        Math.Max(weightKg, Math.Round(lengthCm * widthCm * heightCm / 1_000_000m * factor, 3, MidpointRounding.AwayFromZero));
}
