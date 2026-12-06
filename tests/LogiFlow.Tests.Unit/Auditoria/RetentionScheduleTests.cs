using LogiFlow.Api.Modules.Auditoria.Retention;

namespace LogiFlow.Tests.Unit.Auditoria;

/// <summary>PK-12 · agenda diária da retenção (hora local, fuso America/Sao_Paulo) e janela da idempotência diária.</summary>
public sealed class RetentionScheduleTests
{
    private static readonly TimeZoneInfo Sp = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    [Fact]
    public void Next_run_is_today_at_local_hour_when_still_ahead()
    {
        var now = new DateTimeOffset(2026, 12, 6, 4, 0, 0, TimeSpan.Zero); // 01:00 em São Paulo (UTC-3)
        Assert.Equal(new DateTimeOffset(2026, 12, 6, 6, 0, 0, TimeSpan.Zero), ScheduledRetention.NextRun(now, 3, Sp));
    }

    [Fact]
    public void Next_run_moves_to_tomorrow_when_hour_already_passed_or_exact()
    {
        var exact = new DateTimeOffset(2026, 12, 6, 6, 0, 0, TimeSpan.Zero); // 03:00 local
        Assert.Equal(new DateTimeOffset(2026, 12, 7, 6, 0, 0, TimeSpan.Zero), ScheduledRetention.NextRun(exact, 3, Sp));
        var late = new DateTimeOffset(2026, 12, 7, 2, 30, 0, TimeSpan.Zero); // 23:30 local do dia 6
        Assert.Equal(new DateTimeOffset(2026, 12, 7, 6, 0, 0, TimeSpan.Zero), ScheduledRetention.NextRun(late, 3, Sp));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(24)]
    public void Invalid_hour_is_rejected(int hour) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ScheduledRetention.NextRun(DateTimeOffset.UtcNow, hour, Sp));

    [Fact]
    public void Day_start_is_local_midnight_in_utc()
    {
        var at = new DateTimeOffset(2026, 12, 7, 1, 0, 0, TimeSpan.Zero); // 22:00 local do dia 6
        Assert.Equal(new DateTimeOffset(2026, 12, 6, 3, 0, 0, TimeSpan.Zero), ScheduledRetention.DayStart(at, Sp));
    }

    [Fact]
    public async Task Audit_trail_policy_is_disabled_and_never_has_candidates()
    {
        var p = new AuditTrailRetention();
        Assert.Equal(-1, new RetentionOptions().DaysFor(p));
        Assert.Empty(await p.DueAsync(null!, Guid.NewGuid(), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 10, default));
        await Assert.ThrowsAsync<NotSupportedException>(() => p.PurgeAsync(null!, Guid.NewGuid(), new RetentionCandidate(Guid.NewGuid(), null, null), default));
    }
}
