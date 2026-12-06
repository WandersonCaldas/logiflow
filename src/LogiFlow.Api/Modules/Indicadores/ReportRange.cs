using System.Linq.Expressions;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Cadastros;

namespace LogiFlow.Api.Modules.Indicadores;

/// <summary>
/// Recorte de datas (RN-20-03, relatorios.md): datas locais da filial, início incluído e fim excluído, padrão de 30 dias
/// terminando hoje, máximo 366 dias e ao menos um dia. Em múltiplas filiais cada uma usa o próprio fuso.
/// </summary>
public static class ReportRange
{
    public const int DefaultDays = 30;
    public const int MaxDays = 366;

    /// <summary>"Hoje" de referência para o padrão (fuso operacional padrão).</summary>
    public static DateOnly Today(DateTimeOffset now) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, SlaMath.Zone("America/Sao_Paulo")).DateTime);

    public static (DateOnly From, DateOnly To) Resolve(DateOnly? from, DateOnly? to, DateOnly today)
    {
        var t = to ?? (from is { } f0 ? f0.AddDays(DefaultDays) : today.AddDays(1));
        var f = from ?? t.AddDays(-DefaultDays);
        if (f >= t) throw Errors.Field("/to", "invalido", "O fim do período deve ser posterior ao início (fim excluído).");
        if (t.DayNumber - f.DayNumber > MaxDays) throw Errors.Field("/to", "invalido", "O período máximo é de 366 dias.");
        return (f, t);
    }

    public static DateTimeOffset Start(DateOnly day, TimeZoneInfo zone) => BusinessCalendar.ToUtc(day, 0, zone);

    /// <summary>group(x) ∧ from ≤ at(x) &lt; to, com as datas locais convertidas no fuso do grupo.</summary>
    public static Expression<Func<T, bool>> Between<T>(Expression<Func<T, bool>> group, Expression<Func<T, DateTimeOffset>> at, DateOnly from,
        DateOnly to, TimeZoneInfo zone)
    {
        var p = group.Parameters[0];
        var a = new Rebind(at.Parameters[0], p).Visit(at.Body);
        var body = Expression.AndAlso(group.Body, Expression.AndAlso(
            Expression.GreaterThanOrEqual(a, Expression.Constant(Start(from, zone))),
            Expression.LessThan(a, Expression.Constant(Start(to, zone)))));
        return Expression.Lambda<Func<T, bool>>(body, p);
    }

    /// <summary>Versão para instante anulável (ex.: completedAt): nulo fica fora do recorte.</summary>
    public static Expression<Func<T, bool>> Between<T>(Expression<Func<T, bool>> group, Expression<Func<T, DateTimeOffset?>> at, DateOnly from,
        DateOnly to, TimeZoneInfo zone)
    {
        var p = group.Parameters[0];
        var a = new Rebind(at.Parameters[0], p).Visit(at.Body);
        var body = Expression.AndAlso(group.Body, Expression.AndAlso(
            Expression.GreaterThanOrEqual(a, Expression.Constant(Start(from, zone), typeof(DateTimeOffset?))),
            Expression.LessThan(a, Expression.Constant(Start(to, zone), typeof(DateTimeOffset?)))));
        return Expression.Lambda<Func<T, bool>>(body, p);
    }

    /// <summary>
    /// Recorte por filial: as filiais do alcance são agrupadas por fuso e cada grupo compara com o próprio início/fim.
    /// Sem filiais visíveis o predicado é falso (nada fora do escopo).
    /// </summary>
    public static Expression<Func<T, bool>> ByBranch<T>(IEnumerable<(Guid Id, string Timezone)> branches, Expression<Func<T, Guid>> branch,
        Expression<Func<T, DateTimeOffset>> at, DateOnly from, DateOnly to) =>
        branches.GroupBy(b => b.Timezone).Select(g =>
        {
            var ids = g.Select(b => b.Id).ToList();
            return Between(In(branch, ids), at, from, to, SlaMath.Zone(g.Key));
        }).OrElse();

    public static Expression<Func<T, bool>> ByBranch<T>(IEnumerable<(Guid Id, string Timezone)> branches, Expression<Func<T, Guid>> branch,
        Expression<Func<T, DateTimeOffset?>> at, DateOnly from, DateOnly to) =>
        branches.GroupBy(b => b.Timezone).Select(g =>
        {
            var ids = g.Select(b => b.Id).ToList();
            return Between(In(branch, ids), at, from, to, SlaMath.Zone(g.Key));
        }).OrElse();

    /// <summary>branch(x) ∈ ids.</summary>
    public static Expression<Func<T, bool>> In<T>(Expression<Func<T, Guid>> branch, List<Guid> ids)
    {
        var contains = typeof(List<Guid>).GetMethod(nameof(List<Guid>.Contains))!;
        return Expression.Lambda<Func<T, bool>>(Expression.Call(Expression.Constant(ids), contains, branch.Body), branch.Parameters);
    }

    private sealed class Rebind(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }
}
