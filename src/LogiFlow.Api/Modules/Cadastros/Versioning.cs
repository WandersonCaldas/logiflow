using LogiFlow.Api.Infrastructure.Http;

namespace LogiFlow.Api.Modules.Cadastros;

/// <summary>Linha mínima de uma entidade versionada por código.</summary>
public sealed record VersionRow(Guid Id, string Code, int Revision, DateTimeOffset EffectiveAt, bool Active = true);

/// <summary>
/// Publicação por vigência (serviço, calendário, política de SLA, política da empresa): nova versão recebe o próximo
/// número, vigência não retroativa e posterior à última (ordenada e sem empate). Somente a última versão ainda prevista
/// pode ser ajustada; vigente e substituída são imutáveis, de modo que revisões nunca alteram o histórico.
/// </summary>
public static class Versioning
{
    public static int NextRevision(IReadOnlyCollection<VersionRow> rows, DateTimeOffset effectiveAt, DateTimeOffset now,
        string field = "/effectiveAt")
    {
        if (effectiveAt < now - VersionStatus.Skew)
            throw Errors.Field(field, "retroativa", "A vigência não pode ser retroativa: informe agora ou uma data futura.");
        if (rows.Count > 0 && effectiveAt <= rows.Max(r => r.EffectiveAt))
            throw Errors.Field(field, "ordem", "A vigência deve ser posterior à da última versão publicada.");
        return rows.Count == 0 ? 1 : rows.Max(r => r.Revision) + 1;
    }

    /// <summary>Ajuste (If-Match) de versão: só a última e ainda prevista; nova vigência mantém a ordem.</summary>
    public static void RequireEditable(IReadOnlyCollection<VersionRow> rows, Guid id, DateTimeOffset newEffectiveAt, DateTimeOffset now,
        string field = "/effectiveAt")
    {
        var row = rows.Single(r => r.Id == id);
        if (row.EffectiveAt <= now)
            throw Errors.State("Versão vigente ou substituída é imutável. Publique uma nova versão.");
        if (rows.Any(r => r.EffectiveAt > row.EffectiveAt))
            throw Errors.State("Somente a última versão prevista pode ser ajustada.");
        if (newEffectiveAt < now - VersionStatus.Skew)
            throw Errors.Field(field, "retroativa", "A vigência não pode ser retroativa: informe agora ou uma data futura.");
        var previous = rows.Where(r => r.Id != id).Select(r => (DateTimeOffset?)r.EffectiveAt).Max();
        if (previous is { } p && newEffectiveAt <= p)
            throw Errors.Field(field, "ordem", "A vigência deve ser posterior à da versão anterior.");
    }

    /// <summary>Vigência corrente por código (última com effectiveAt ≤ agora).</summary>
    public static Dictionary<string, DateTimeOffset> CurrentByCode(IEnumerable<VersionRow> rows, DateTimeOffset now) =>
        rows.Where(r => r.EffectiveAt <= now).GroupBy(r => r.Code, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Max(r => r.EffectiveAt), StringComparer.Ordinal);

    public static string StatusOf(VersionRow row, IReadOnlyDictionary<string, DateTimeOffset> current, DateTimeOffset now) =>
        VersionStatus.Of(row.EffectiveAt, current.TryGetValue(row.Code, out var c) ? c : null, now, row.Active);

    /// <summary>Versão vigente no instante (ou null se nenhuma ainda vigente).</summary>
    public static VersionRow? At(IEnumerable<VersionRow> rows, DateTimeOffset at) =>
        rows.Where(r => r.EffectiveAt <= at).OrderByDescending(r => r.EffectiveAt).FirstOrDefault();
}
