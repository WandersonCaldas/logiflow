using LogiFlow.Api.Modules.Cadastros;

namespace LogiFlow.Api.Modules.Indicadores;

/// <summary>SlaStatus (tipos.md): at-risk e overdue são projeções calculadas sobre o relógio ativo.</summary>
public static class SlaStatuses
{
    public const string Active = "active";
    public const string AtRisk = "at-risk";
    public const string Overdue = "overdue";
    public const string Paused = "paused";
    public const string Completed = "completed";
    public const string Canceled = "canceled";

    public static readonly IReadOnlyList<string> All = [Active, AtRisk, Overdue, Paused, Completed, Canceled];

    /// <summary>
    /// Projeção do estado (RN-20-01/02): pausado e encerrados como gravados; ativo vira atrasado quando o instante passa
    /// do prazo efetivo (fechar exatamente no vencimento é pontual) e em risco a partir do limiar de alerta.
    /// </summary>
    public static string Project(string stored, DateTimeOffset now, DateTimeOffset effectiveDueAt, DateTimeOffset? riskAt)
    {
        if (stored != Active) return stored;
        if (now > effectiveDueAt) return Overdue;
        return (riskAt ?? effectiveDueAt) <= now ? AtRisk : Active;
    }
}

/// <summary>
/// Medição de SLA (RN-20-01/02) como funções puras: minutos elegíveis (úteis pelas janelas locais do calendário fixado,
/// feriados excluídos, ou corridos), deslocamento do prazo efetivo por tempo congelado e limiar de risco.
/// </summary>
public static class SlaMath
{
    private const int HorizonDays = 3700;

    /// <summary>Minutos elegíveis no intervalo semiaberto [from, to) (0 quando to ≤ from).</summary>
    public static double Eligible(DateTimeOffset from, DateTimeOffset to, string mode, CalendarSnapshot calendar, TimeZoneInfo zone)
    {
        if (to <= from) return 0;
        if (mode == "elapsed") return (to - from).TotalMinutes;
        var total = 0.0;
        var day = LocalDay(from, zone);
        var last = LocalDay(to, zone);
        for (var guard = 0; day <= last && guard < HorizonDays; guard++, day = day.AddDays(1))
        {
            foreach (var w in calendar.WindowsOn(day))
            {
                var opens = BusinessCalendar.ToUtc(day, w.Opens, zone);
                var closes = BusinessCalendar.ToUtc(day, w.Closes, zone);
                var a = from > opens ? from : opens;
                var b = to < closes ? to : closes;
                if (b > a) total += (b - a).TotalMinutes;
            }
        }
        return total;
    }

    /// <summary>
    /// Instante após somar <paramref name="minutes"/> elegíveis a partir de <paramref name="start"/> (mesma regra do
    /// vencimento original: atingir o fechamento de uma janela vence nesse instante).
    /// </summary>
    public static DateTimeOffset Add(DateTimeOffset start, double minutes, string mode, CalendarSnapshot calendar, TimeZoneInfo zone)
    {
        if (minutes <= 0) return start.ToUniversalTime();
        if (mode == "elapsed") return start.AddMinutes(minutes).ToUniversalTime();
        if (!calendar.HasBusinessWindow) throw new InvalidOperationException("Calendário sem janela útil para SLA em minutos úteis.");
        var remaining = minutes;
        var cursor = start.ToUniversalTime();
        var day = LocalDay(cursor, zone);
        for (var guard = 0; guard < HorizonDays; guard++, day = day.AddDays(1))
        {
            foreach (var w in calendar.WindowsOn(day))
            {
                var opens = BusinessCalendar.ToUtc(day, w.Opens, zone);
                var closes = BusinessCalendar.ToUtc(day, w.Closes, zone);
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

    /// <summary>
    /// Limiar de risco: instante em que faltam <paramref name="alertMinutes"/> elegíveis para o prazo efetivo, nunca antes
    /// do início do relógio. Sem minutos elegíveis suficientes antes do prazo, o relógio já nasce em risco.
    /// </summary>
    public static DateTimeOffset RiskAt(DateTimeOffset start, DateTimeOffset due, int alertMinutes, string mode, CalendarSnapshot calendar,
        TimeZoneInfo zone)
    {
        if (alertMinutes <= 0) return due;
        if (mode == "elapsed") return Max(start, due.AddMinutes(-alertMinutes));
        var remaining = (double)alertMinutes;
        var cursor = due.ToUniversalTime();
        var day = LocalDay(cursor, zone);
        var first = LocalDay(start, zone);
        for (var guard = 0; day >= first && guard < HorizonDays; guard++, day = day.AddDays(-1))
        {
            foreach (var w in calendar.WindowsOn(day).OrderByDescending(x => x.Opens))
            {
                var opens = BusinessCalendar.ToUtc(day, w.Opens, zone);
                var closes = BusinessCalendar.ToUtc(day, w.Closes, zone);
                var to = cursor < closes ? cursor : closes;
                if (to <= opens) continue;
                var available = (to - opens).TotalMinutes;
                if (available >= remaining) return Max(start, to.AddMinutes(-remaining));
                remaining -= available;
                cursor = opens;
            }
        }
        return start.ToUniversalTime();
    }

    /// <summary>Minutos elegíveis restantes até o prazo (negativo quando atrasado), truncados em minutos inteiros.</summary>
    public static int Remaining(DateTimeOffset at, DateTimeOffset due, string mode, CalendarSnapshot calendar, TimeZoneInfo zone) =>
        at <= due ? (int)Eligible(at, due, mode, calendar, zone) : -(int)Math.Ceiling(Eligible(due, at, mode, calendar, zone));

    /// <summary>
    /// Prazo efetivo (RN-20-02): prazo original deslocado pelos minutos elegíveis congelados nas pausas encerradas
    /// (intervalos [início, fim) sem sobreposição). O prazo original nunca muda.
    /// </summary>
    public static DateTimeOffset EffectiveDue(DateTimeOffset originalDue, IEnumerable<(DateTimeOffset Start, DateTimeOffset End)> pauses, string mode,
        CalendarSnapshot calendar, TimeZoneInfo zone, out double frozen)
    {
        frozen = pauses.Sum(p => Eligible(p.Start, p.End, mode, calendar, zone));
        return Add(originalDue, frozen, mode, calendar, zone);
    }

    public static TimeZoneInfo Zone(string id) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(id, out var z) ? z : TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    private static DateOnly LocalDay(DateTimeOffset at, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => (a > b ? a : b).ToUniversalTime();
}
