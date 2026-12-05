using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Organizacao.Data;

namespace LogiFlow.Api.Modules.Cadastros;

/// <summary>Janela local de atendimento em minutos desde 00:00 (fechamento até 1440).</summary>
public readonly record struct LocalWindow(int Opens, int Closes);

/// <summary>Fotografia de calendário usada em cálculos (versão resolvida e imutável).</summary>
public sealed record CalendarSnapshot(
    Guid Id, string Code, int Revision, IReadOnlyDictionary<int, IReadOnlyList<LocalWindow>> Weekdays,
    IReadOnlySet<DateOnly> Holidays)
{
    public bool HasBusinessWindow => Weekdays.Values.Any(w => w.Count > 0);

    public static CalendarSnapshot From(Calendar c) => new(
        c.Id, c.Code, c.Revision,
        c.Weekdays.ToDictionary(d => d.Weekday, d => (IReadOnlyList<LocalWindow>)d.Windows
            .Select(w => new LocalWindow(ParseMinutes(w.OpensAt), ParseMinutes(w.ClosesAt))).OrderBy(w => w.Opens).ToList()),
        c.Holidays.ToHashSet());

    private static int ParseMinutes(string hhmm) => int.Parse(hhmm[..2]) * 60 + int.Parse(hhmm[3..]);

    /// <summary>Janelas do dia local (vazio em feriado ou dia sem atendimento). 1 = segunda … 7 = domingo.</summary>
    public IReadOnlyList<LocalWindow> WindowsOn(DateOnly day)
    {
        if (Holidays.Contains(day)) return [];
        var weekday = day.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)day.DayOfWeek;
        return Weekdays.TryGetValue(weekday, out var w) ? w : [];
    }
}

/// <summary>
/// Regras de calendário (RN-25-01) e cálculo de prazo (RN-20-01): minutos úteis somados pelas janelas locais no fuso
/// da filial, ou minutos corridos. Funções puras com relógio externo.
/// </summary>
public static class BusinessCalendar
{
    /// <summary>Valida e normaliza a semana: dia 1–7 único, janelas HH:mm sem sobreposição e abertura antes do fechamento.</summary>
    public static List<DayWindows> ValidateWeek(IReadOnlyList<DayWindowsDto>? input)
    {
        if (input is null) throw Errors.Field("/weekdays", "obrigatorio", "Informe os dias da semana.");
        var result = new List<DayWindows>();
        var seen = new HashSet<int>();
        for (var i = 0; i < input.Count; i++)
        {
            var d = input[i];
            var weekday = d.Weekday ?? 0;
            if (weekday is < 1 or > 7) throw Errors.Field($"/weekdays/{i}/weekday", "invalido", "Use 1 (segunda) a 7 (domingo).");
            if (!seen.Add(weekday)) throw Errors.Field($"/weekdays/{i}/weekday", "duplicado", "Dia da semana repetido.");
            var windows = d.Windows ?? [];
            if (windows.Count > 6) throw Errors.Field($"/weekdays/{i}/windows", "limite", "Use até seis janelas por dia.");
            var parsed = new List<(int Opens, int Closes, int Index)>();
            for (var j = 0; j < windows.Count; j++)
            {
                var opens = CadastroValidation.Minutes($"/weekdays/{i}/windows/{j}/opensAt", windows[j].OpensAt, closing: false);
                var closes = CadastroValidation.Minutes($"/weekdays/{i}/windows/{j}/closesAt", windows[j].ClosesAt, closing: true);
                if (closes <= opens)
                    throw Errors.Field($"/weekdays/{i}/windows/{j}/closesAt", "invalido",
                        "O fechamento deve ser posterior à abertura; períodos após a meia-noite são cadastrados no dia seguinte.");
                parsed.Add((opens, closes, j));
            }
            var ordered = parsed.OrderBy(p => p.Opens).ToList();
            for (var k = 1; k < ordered.Count; k++)
            {
                if (ordered[k].Opens < ordered[k - 1].Closes)
                    throw Errors.Field($"/weekdays/{i}/windows/{ordered[k].Index}/opensAt", "sobreposicao", "As janelas do dia não podem se sobrepor.");
            }
            result.Add(new DayWindows
            {
                Weekday = weekday,
                Windows = ordered.Select(p => new TimeWindow { OpensAt = Hhmm(p.Opens), ClosesAt = Hhmm(p.Closes) }).ToList(),
            });
        }
        return result.OrderBy(d => d.Weekday).ToList();
    }

    public static string Hhmm(int minutes) => $"{minutes / 60:00}:{minutes % 60:00}";

    /// <summary>
    /// Vencimento a partir do início (RN-20-01). business: soma minutos dentro das janelas locais (feriados excluídos);
    /// elapsed: minutos corridos. Atingir exatamente o fechamento de uma janela vence nesse instante.
    /// </summary>
    public static DateTimeOffset DueAt(DateTimeOffset start, int minutes, string mode, CalendarSnapshot calendar, TimeZoneInfo zone)
    {
        if (minutes < 0) throw new ArgumentOutOfRangeException(nameof(minutes));
        if (mode == "elapsed") return start.AddMinutes(minutes).ToUniversalTime();
        if (minutes == 0) return start.ToUniversalTime();
        if (!calendar.HasBusinessWindow) throw new InvalidOperationException("Calendário sem janela útil para SLA em minutos úteis.");

        var remaining = (double)minutes;
        var cursor = start.ToUniversalTime();
        var localDay = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(cursor, zone).DateTime);
        for (var guard = 0; guard < 3700; guard++, localDay = localDay.AddDays(1))
        {
            foreach (var w in calendar.WindowsOn(localDay))
            {
                var opens = ToUtc(localDay, w.Opens, zone);
                var closes = ToUtc(localDay, w.Closes, zone);
                var from = cursor > opens ? cursor : opens;
                if (from >= closes) continue;
                var available = (closes - from).TotalMinutes;
                if (available >= remaining) return from.AddMinutes(remaining);
                remaining -= available;
                cursor = closes;
            }
        }
        throw new InvalidOperationException("Prazo além do horizonte de cálculo do calendário.");
    }

    /// <summary>A janela [start, end) intercepta alguma janela útil do calendário (horário de atendimento).</summary>
    public static bool Intersects(DateTimeOffset start, DateTimeOffset end, CalendarSnapshot calendar, TimeZoneInfo zone)
    {
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(start, zone).DateTime);
        var last = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(end, zone).DateTime);
        for (var guard = 0; day <= last && guard < 400; guard++, day = day.AddDays(1))
        {
            foreach (var w in calendar.WindowsOn(day))
            {
                if (ToUtc(day, w.Opens, zone) < end && ToUtc(day, w.Closes, zone) > start) return true;
            }
        }
        return false;
    }

    /// <summary>Instante UTC do horário local (minutos desde 00:00, 1440 = fim do dia) no fuso informado.</summary>
    public static DateTimeOffset ToUtc(DateOnly day, int minutes, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(TimeOnly.MinValue).AddMinutes(minutes);
        var offset = zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }
}

/// <summary>Faixa de CEP candidata (área ativa da filial).</summary>
public sealed record CepRange(Guid Id, Guid BranchId, string FirstCep, string LastCep)
{
    public long Length => long.Parse(LastCep) - long.Parse(FirstCep);
    public bool Contains(string cep) => string.CompareOrdinal(FirstCep, cep) <= 0 && string.CompareOrdinal(cep, LastCep) <= 0;
    public bool Overlaps(CepRange o) => string.CompareOrdinal(FirstCep, o.LastCep) <= 0 && string.CompareOrdinal(o.FirstCep, LastCep) <= 0;
}

/// <summary>Seleção determinística de área (RN-06-01).</summary>
public static class CoverageRules
{
    /// <summary>Para CEP válido vence o intervalo mais curto dentre os ativos da filial; ausência → null.</summary>
    public static CepRange? Select(IEnumerable<CepRange> activeInBranch, string cep) =>
        activeInBranch.Where(r => r.Contains(cep)).OrderBy(r => r.Length).ThenBy(r => r.FirstCep, StringComparer.Ordinal).FirstOrDefault();

    /// <summary>
    /// Faixas ativas concorrentes na mesma filial: sobreposição com o mesmo comprimento (empate, sem vencedor
    /// determinístico). Faixas aninhadas ou de comprimentos distintos são permitidas: a menor vence.
    /// </summary>
    public static IReadOnlyList<CepRange> Ties(IEnumerable<CepRange> activeInBranch, CepRange candidate) =>
        activeInBranch.Where(r => r.Id != candidate.Id && r.BranchId == candidate.BranchId && r.Overlaps(candidate) &&
                                  r.Length == candidate.Length).ToList();
}

/// <summary>Carga a transportar (volumes conhecidos).</summary>
public sealed record Load(decimal Kg, decimal CubicM, int Packages);

/// <summary>Regras de frota (RN-05-02, RN-05-03).</summary>
public static class FleetRules
{
    public static readonly IReadOnlySet<string> Kinds = new HashSet<string> { "walking", "bicycle", "motorcycle", "car", "van", "truck" };
    public static readonly IReadOnlySet<string> PlateOptional = new HashSet<string> { "walking", "bicycle" };

    /// <summary>Placa normalizada (maiúsculas, sem separadores) no padrão antigo ABC1234 ou Mercosul ABC1D23.</summary>
    public static string? Plate(string field, string? raw, string kind)
    {
        var v = new string((raw ?? "").Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
        if (v.Length == 0)
        {
            if (PlateOptional.Contains(kind)) return null;
            throw Errors.Field(field, "obrigatorio", "Informe a placa do veículo motorizado.");
        }
        var ok = v.Length == 7 && v[..3].All(char.IsAsciiLetterUpper) && char.IsAsciiDigit(v[3]) && char.IsAsciiLetterOrDigit(v[4]) &&
                 v[5..].All(char.IsAsciiDigit);
        if (!ok) throw Errors.Field(field, "invalido", "Use placa no formato ABC1234 ou ABC1D23.");
        return v;
    }

    /// <summary>
    /// TE-05-02: carga cabe no veículo somente se peso, cubagem e quantidade couberem; cada limite é verificado.
    /// Retorna os campos violados (kg, cubicM, packages).
    /// </summary>
    public static IReadOnlyList<string> CapacityViolations(Load capacity, Load load)
    {
        var v = new List<string>();
        if (load.Kg > capacity.Kg) v.Add("kg");
        if (load.CubicM > capacity.CubicM) v.Add("cubicM");
        if (load.Packages > capacity.Packages) v.Add("packages");
        return v;
    }

    /// <summary>Intervalo de disponibilidade ou bloqueio já filtrado por recurso e ativo.</summary>
    public sealed record Slot(DateTimeOffset StartAt, DateTimeOffset EndAt, bool Blocked);

    /// <summary>
    /// RN-05-01/02: recurso ativo sem janela está indisponível; bloqueio prevalece sobre disponibilidade; o intervalo
    /// pedido precisa estar inteiramente coberto pela união das janelas disponíveis.
    /// </summary>
    public static string? Unavailability(bool active, IEnumerable<Slot> slots, DateTimeOffset start, DateTimeOffset end)
    {
        if (!active) return "inactive";
        var list = slots.ToList();
        if (list.Any(s => s.Blocked && s.StartAt < end && s.EndAt > start)) return "blocked";
        var cursor = start;
        foreach (var s in list.Where(s => !s.Blocked && s.EndAt > start && s.StartAt < end).OrderBy(s => s.StartAt))
        {
            if (s.StartAt > cursor) break;
            if (s.EndAt > cursor) cursor = s.EndAt;
            if (cursor >= end) return null;
        }
        return list.Any(s => !s.Blocked) ? "outside-window" : "no-window";
    }
}
