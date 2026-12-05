using System.Linq.Expressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Infrastructure.Http;

/// <summary>Resposta paginada (Page&lt;T&gt;).</summary>
public sealed record Page<T>(IReadOnlyList<T> Items, [property: System.Text.Json.Serialization.JsonPropertyName("page")] int PageNumber, int PageSize, long Total);

/// <summary>Parâmetros Q: page, pageSize (25/50/100), sort (campo ou -campo), q (2–120).</summary>
public sealed class PageQuery
{
    [FromQuery(Name = "page")] public int? PageNumber { get; set; }
    [FromQuery(Name = "pageSize")] public int? PageSize { get; set; }
    [FromQuery(Name = "sort")] public string? Sort { get; set; }
    [FromQuery(Name = "q")] public string? Q { get; set; }

    public int EffectivePage => PageNumber ?? 1;
    public int EffectiveSize => PageSize ?? 25;

    /// <summary>Valida e devolve o termo de busca normalizado (ou null).</summary>
    public string? Validate(IReadOnlyCollection<string> sortable)
    {
        if (EffectivePage < 1) throw Errors.Field("/page", "invalido", "Página deve ser 1 ou maior.");
        if (EffectiveSize is not (25 or 50 or 100)) throw Errors.Field("/pageSize", "invalido", "Use 25, 50 ou 100 itens por página.");
        if (Sort is not null && !sortable.Contains(Sort.TrimStart('-')))
            throw Errors.Field("/sort", "invalido", "Ordenação não suportada.");
        if (Q is null) return null;
        var q = Q.Trim();
        if (q.Length is < 2 or > 120) throw Errors.Field("/q", "invalido", "A busca deve ter de 2 a 120 caracteres.");
        return q;
    }
}

public static class PagingExtensions
{
    /// <summary>Aplica ordenação permitida (padrão -createdAt, desempate por id) e pagina no banco.</summary>
    public static async Task<Page<TOut>> ToPageAsync<TIn, TOut>(
        this IQueryable<TIn> query, PageQuery q,
        IReadOnlyDictionary<string, Expression<Func<TIn, object>>> sortMap,
        Expression<Func<TIn, Guid>> idSelector,
        Expression<Func<TIn, TOut>> projection,
        string defaultSort = "-createdAt",
        CancellationToken ct = default)
    {
        var total = await query.LongCountAsync(ct);
        var sort = q.Sort ?? defaultSort;
        var desc = sort.StartsWith('-');
        var key = sortMap[sort.TrimStart('-')];
        var ordered = desc ? query.OrderByDescending(key) : query.OrderBy(key);
        ordered = ordered.ThenBy(idSelector);
        var items = await ordered.Skip((q.EffectivePage - 1) * q.EffectiveSize).Take(q.EffectiveSize)
            .Select(projection).ToListAsync(ct);
        return new Page<TOut>(items, q.EffectivePage, q.EffectiveSize, total);
    }
}

/// <summary>Rejeita parâmetros de consulta desconhecidos (400), conforme contrato.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AllowedQueryAttribute(params string[] names) : Attribute
{
    public static readonly string[] Common = ["page", "pageSize", "sort", "q"];
    public IReadOnlySet<string> Names { get; } = new HashSet<string>(names.Concat(Common), StringComparer.Ordinal);
}

/// <summary>
/// Liga <see cref="PageQuery"/> sem prefixo. Sem isso, o model binding usa o nome do parâmetro como prefixo quando a
/// query contém chave homônima (ex.: parâmetro "page" com ?page=1, ou "q" com ?q=...) e ignora q/sort/pageSize.
/// </summary>
public sealed class PageQueryBindingConvention : Microsoft.AspNetCore.Mvc.ApplicationModels.IParameterModelConvention
{
    public void Apply(Microsoft.AspNetCore.Mvc.ApplicationModels.ParameterModel parameter)
    {
        if (parameter.ParameterType != typeof(PageQuery)) return;
        parameter.BindingInfo ??= new Microsoft.AspNetCore.Mvc.ModelBinding.BindingInfo();
        parameter.BindingInfo.BindingSource = Microsoft.AspNetCore.Mvc.ModelBinding.BindingSource.Query;
        parameter.BindingInfo.BinderModelName = "";
    }
}
