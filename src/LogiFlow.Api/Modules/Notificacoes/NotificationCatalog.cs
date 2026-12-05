using LogiFlow.Api.Modules.Notificacoes.Jobs;

namespace LogiFlow.Api.Modules.Notificacoes;

/// <summary>Tipos de arquivo aceitos (assinatura verificada por conteúdo).</summary>
public enum FileKind { Jpeg, Png, Pdf, Csv, Xlsx }

/// <summary>Evento notificável: categoria (RN-23-01), capacidade exigida por portal e textos sem dados pessoais.</summary>
public sealed record NotifiableEvent(
    string EventType, string Category, string? AdminCapability, string? ClientCapability, string Title, string BodyTemplate);

/// <summary>
/// Catálogo de eventos, categorias e finalidades do M23. Destinos e links são resolvidos por tipo conhecido,
/// nunca fornecidos pelo usuário.
/// </summary>
public static class NotificationCatalog
{
    /// <summary>Categorias do canal interno (RN-23-01). Também são as chaves de opt-in de e-mail (emailEvents).</summary>
    public static readonly IReadOnlyList<string> Categories = ["incident", "pickup", "delivery", "return", "sla", "invoice", "job"];

    /// <summary>Eventos publicados pelos módulos donos (RN-23-01). `{ref}` é código de negócio, sem PII.</summary>
    public static readonly IReadOnlyDictionary<string, NotifiableEvent> Events = new[]
    {
        new NotifiableEvent("ocorrencia.publicada", "incident", "ocorrencias.read", "ocorrencias.read-client",
            "Ocorrência publicada", "A ocorrência {ref} foi publicada."),
        new NotifiableEvent("coleta.aceita", "pickup", "coletas.read", "coletas.read-client",
            "Coleta aceita", "A coleta {ref} foi aceita."),
        new NotifiableEvent("entrega.evento", "delivery", "entregas.read", "encomendas.read-client",
            "Atualização de entrega", "A encomenda {ref} teve um novo evento de entrega."),
        new NotifiableEvent("devolucao.evento", "return", "reversa.read", "reversa.read-client",
            "Atualização de devolução", "A devolução {ref} teve um novo evento."),
        new NotifiableEvent("sla.risco", "sla", "indicadores.read-sla", null,
            "Prazo em risco", "A encomenda {ref} está com prazo em risco."),
        new NotifiableEvent("fatura.emitida", "invoice", "faturamento.read", "faturamento.read-client",
            "Fatura emitida", "A fatura {ref} foi emitida."),
        new NotifiableEvent(JobEvents.Finished, "job", "notificacoes.read-jobs", "notificacoes.read-client-jobs",
            "Processamento finalizado", "O processamento {ref} terminou com a situação {status}."),
    }.ToDictionary(e => e.EventType, StringComparer.Ordinal);

    /// <summary>Capacidade de leitura do recurso apontado pela notificação (link só quando continua autorizado).</summary>
    public static readonly IReadOnlyDictionary<string, (string? Admin, string? Client)> ResourceCapabilities =
        new Dictionary<string, (string?, string?)>(StringComparer.Ordinal)
        {
            ["incident"] = ("ocorrencias.read", "ocorrencias.read-client"),
            ["pickup"] = ("coletas.read", "coletas.read-client"),
            ["shipment"] = ("encomendas.read", "encomendas.read-client"),
            ["reverse"] = ("reversa.read", "reversa.read-client"),
            ["invoice"] = ("faturamento.read", "faturamento.read-client"),
            ["job"] = ("notificacoes.read-jobs", "notificacoes.read-client-jobs"),
        };

    public static string? ResourceCapability(string? resourceType, string portal) =>
        resourceType is not null && ResourceCapabilities.TryGetValue(resourceType, out var c)
            ? portal == "client" ? c.Client : c.Admin
            : null;

    /// <summary>Categorias disponíveis para o portal (opt-in de e-mail só onde há aviso para o portal).</summary>
    public static IReadOnlyList<string> CategoriesFor(string portal) =>
        Events.Values.Where(e => (portal == "client" ? e.ClientCapability : e.AdminCapability) is not null)
            .Select(e => e.Category).Distinct().OrderBy(c => Categories.ToList().IndexOf(c)).ToList();
}

/// <summary>Finalidades de upload administrativo, tipos aceitos e capacidade de leitura de arquivo vinculado.</summary>
public static class FilePurposes
{
    public sealed record Purpose(string Key, IReadOnlySet<FileKind> Kinds, string ReadCapability);

    private static readonly HashSet<FileKind> Images = [FileKind.Jpeg, FileKind.Png];

    public static readonly IReadOnlyDictionary<string, Purpose> Admin = new[]
    {
        new Purpose("proof", new HashSet<FileKind>(Images) { FileKind.Pdf }, "comprovantes.download"),
        new Purpose("incident", new HashSet<FileKind>(Images) { FileKind.Pdf }, "ocorrencias.read"),
        new Purpose("custody", new HashSet<FileKind>(Images) { FileKind.Pdf }, "custodia.read"),
        new Purpose("privacy", new HashSet<FileKind>(Images) { FileKind.Pdf }, "auditoria.read-privacy"),
        new Purpose("finance", new HashSet<FileKind>(Images) { FileKind.Pdf, FileKind.Csv, FileKind.Xlsx }, "faturamento.read"),
    }.ToDictionary(p => p.Key, StringComparer.Ordinal);

    /// <summary>Resultado de job (bucket de artefatos), lido somente pelo solicitante via EP-23-09/12.</summary>
    public const string JobResult = "job-result";
}
