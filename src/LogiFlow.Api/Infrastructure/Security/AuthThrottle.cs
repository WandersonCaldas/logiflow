using System.Collections.Concurrent;
using LogiFlow.Api.Infrastructure.Http;

namespace LogiFlow.Api.Infrastructure.Security;

/// <summary>
/// Limites combinados de autenticação/convite/redefinição (instância única): 5 falhas em 15 min por conta+IP
/// e 30 em 15 min por IP, com espera progressiva. Chave de conta pseudonimizada; não revela existência de contas.
/// </summary>
public sealed class AuthThrottle(TimeProvider clock)
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
    private readonly ConcurrentDictionary<string, ConcurrentQueue<DateTimeOffset>> _failures = new();

    public void EnsureAllowed(string ip, string? accountKey)
    {
        var now = clock.GetUtcNow();
        var ipCount = Count($"ip:{ip}", now);
        if (ipCount >= 30) throw Errors.TooMany(TimeSpan.FromMinutes(15));
        if (accountKey is null) return;
        var c = Count($"acc:{accountKey}:{ip}", now);
        if (c >= 5)
        {
            // espera crescente a partir da quinta falha
            var wait = TimeSpan.FromSeconds(Math.Min(900, 30 * Math.Pow(2, c - 5)));
            throw Errors.TooMany(wait);
        }
    }

    public void Fail(string ip, string? accountKey)
    {
        var now = clock.GetUtcNow();
        Add($"ip:{ip}", now);
        if (accountKey is not null) Add($"acc:{accountKey}:{ip}", now);
    }

    public void Success(string ip, string? accountKey)
    {
        if (accountKey is not null) _failures.TryRemove($"acc:{accountKey}:{ip}", out _);
    }

    private void Add(string key, DateTimeOffset now) => _failures.GetOrAdd(key, _ => new()).Enqueue(now);

    private int Count(string key, DateTimeOffset now)
    {
        if (!_failures.TryGetValue(key, out var q)) return 0;
        while (q.TryPeek(out var t) && now - t > Window) q.TryDequeue(out _);
        return q.Count;
    }
}
