using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Organizacao.Data;

namespace LogiFlow.Tests.Unit.Cadastros;

/// <summary>Regras puras do PK-03: calendário/SLA (TE-20-01), cobertura (TE-06-01), frota (TE-05-02) e versões.</summary>
public sealed class CadastrosRulesTests
{
    private static readonly TimeZoneInfo Sp = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    private static CalendarSnapshot BusinessDays(params DateOnly[] holidays)
    {
        var week = Enumerable.Range(1, 5).ToDictionary(d => d, _ => (IReadOnlyList<LocalWindow>)[new LocalWindow(8 * 60, 18 * 60)]);
        return new CalendarSnapshot(Guid.NewGuid(), "UTIL", 1, week, holidays.ToHashSet());
    }

    private static DateTimeOffset Local(int y, int m, int d, int h, int min = 0) => new(y, m, d, h, min, 0, TimeSpan.FromHours(-3));

    // ---------------------------------------------------------------- TE-20-01

    [Fact]
    public void TE_20_01_friday_17h_plus_120_business_minutes_with_monday_holiday_is_tuesday_9h()
    {
        // 2026-12-04 é sexta-feira; 2026-12-07 (segunda) é feriado.
        var cal = BusinessDays(new DateOnly(2026, 12, 7));
        var due = BusinessCalendar.DueAt(Local(2026, 12, 4, 17), 120, "business", cal, Sp);
        Assert.Equal(Local(2026, 12, 8, 9), due);
    }

    [Fact]
    public void Elapsed_mode_ignores_calendar()
    {
        var due = BusinessCalendar.DueAt(Local(2026, 12, 4, 17), 120, "elapsed", BusinessDays(), Sp);
        Assert.Equal(Local(2026, 12, 4, 19), due);
    }

    [Fact]
    public void Start_before_opening_counts_from_opening_and_exact_close_is_due()
    {
        var cal = BusinessDays();
        Assert.Equal(Local(2026, 12, 3, 9), BusinessCalendar.DueAt(Local(2026, 12, 3, 6), 60, "business", cal, Sp));
        Assert.Equal(Local(2026, 12, 3, 18), BusinessCalendar.DueAt(Local(2026, 12, 3, 8), 600, "business", cal, Sp));
    }

    [Fact]
    public void Business_mode_requires_a_window()
    {
        var empty = new CalendarSnapshot(Guid.NewGuid(), "VAZIO", 1, new Dictionary<int, IReadOnlyList<LocalWindow>>(), new HashSet<DateOnly>());
        Assert.Throws<InvalidOperationException>(() => BusinessCalendar.DueAt(Local(2026, 12, 3, 8), 10, "business", empty, Sp));
    }

    [Fact]
    public void Window_intersection_respects_holidays()
    {
        var cal = BusinessDays(new DateOnly(2026, 12, 7));
        Assert.False(BusinessCalendar.Intersects(Local(2026, 12, 7, 9), Local(2026, 12, 7, 12), cal, Sp));
        Assert.True(BusinessCalendar.Intersects(Local(2026, 12, 8, 17), Local(2026, 12, 8, 20), cal, Sp));
        Assert.False(BusinessCalendar.Intersects(Local(2026, 12, 8, 18), Local(2026, 12, 8, 20), cal, Sp));
    }

    // ---------------------------------------------------------------- RN-25-01 · validação da semana

    [Fact]
    public void Week_validation_rejects_overlap_inverted_and_duplicate_days()
    {
        var overlap = Assert.Throws<ProblemException>(() => BusinessCalendar.ValidateWeek(
            [new DayWindowsDto(1, [new TimeWindowDto("08:00", "12:00"), new TimeWindowDto("11:00", "14:00")])]));
        Assert.Equal("/weekdays/0/windows/1/opensAt", overlap.Errors![0].Field);

        var inverted = Assert.Throws<ProblemException>(() => BusinessCalendar.ValidateWeek(
            [new DayWindowsDto(1, [new TimeWindowDto("22:00", "02:00")])]));
        Assert.Equal("/weekdays/0/windows/0/closesAt", inverted.Errors![0].Field);

        var duplicate = Assert.Throws<ProblemException>(() => BusinessCalendar.ValidateWeek(
            [new DayWindowsDto(2, []), new DayWindowsDto(2, [])]));
        Assert.Equal("/weekdays/1/weekday", duplicate.Errors![0].Field);

        Assert.Throws<ProblemException>(() => BusinessCalendar.ValidateWeek([new DayWindowsDto(1, [new TimeWindowDto("24:00", "24:00")])]));
    }

    [Fact]
    public void Week_validation_normalizes_order_and_accepts_closing_at_midnight()
    {
        var week = BusinessCalendar.ValidateWeek(
        [
            new DayWindowsDto(5, [new TimeWindowDto("13:00", "24:00"), new TimeWindowDto("08:00", "12:00")]),
            new DayWindowsDto(1, []),
        ]);
        Assert.Equal([1, 5], week.Select(d => d.Weekday));
        Assert.Equal("08:00", week[1].Windows[0].OpensAt);
        Assert.Equal("24:00", week[1].Windows[1].ClosesAt);
    }

    // ---------------------------------------------------------------- TE-06-01

    [Fact]
    public void TE_06_01_shortest_applicable_range_wins()
    {
        var branch = Guid.NewGuid();
        var general = new CepRange(Guid.NewGuid(), branch, "01000000", "05999999");
        var specific = new CepRange(Guid.NewGuid(), branch, "01310000", "01319999");
        Assert.Equal(specific.Id, CoverageRules.Select([general, specific], "01310100")!.Id);
        Assert.Equal(general.Id, CoverageRules.Select([general, specific], "04000000")!.Id);
        Assert.Null(CoverageRules.Select([general, specific], "20000000"));
    }

    [Fact]
    public void TE_06_01_same_length_overlap_is_a_tie_but_nested_or_disjoint_is_not()
    {
        var branch = Guid.NewGuid();
        var a = new CepRange(Guid.NewGuid(), branch, "01000000", "01099999");
        var tie = new CepRange(Guid.NewGuid(), branch, "01050000", "01149999");
        var nested = new CepRange(Guid.NewGuid(), branch, "01010000", "01019999");
        var otherBranch = new CepRange(Guid.NewGuid(), Guid.NewGuid(), "01050000", "01149999");
        Assert.Single(CoverageRules.Ties([a], tie));
        Assert.Empty(CoverageRules.Ties([a], nested));
        Assert.Empty(CoverageRules.Ties([a], otherBranch));
        Assert.Empty(CoverageRules.Ties([a], a));
    }

    // ---------------------------------------------------------------- TE-05-02 e disponibilidade

    [Fact]
    public void TE_05_02_capacity_checks_weight_volume_and_count_independently()
    {
        var van = new Load(500m, 3m, 40);
        Assert.Empty(FleetRules.CapacityViolations(van, new Load(500m, 3m, 40)));
        Assert.Equal(["kg"], FleetRules.CapacityViolations(van, new Load(500.001m, 1m, 1)));
        Assert.Equal(["cubicM"], FleetRules.CapacityViolations(van, new Load(10m, 3.5m, 1)));
        Assert.Equal(["packages"], FleetRules.CapacityViolations(van, new Load(10m, 1m, 41)));
        Assert.Equal(["kg", "cubicM", "packages"], FleetRules.CapacityViolations(van, new Load(600m, 4m, 50)));
    }

    [Fact]
    public void Availability_block_prevails_and_interval_must_be_covered()
    {
        var s = Local(2026, 12, 8, 8);
        FleetRules.Slot Avail(int from, int to) => new(s.AddHours(from), s.AddHours(to), false);
        FleetRules.Slot Block(int from, int to) => new(s.AddHours(from), s.AddHours(to), true);

        Assert.Equal("inactive", FleetRules.Unavailability(false, [Avail(0, 10)], s.AddHours(1), s.AddHours(2)));
        Assert.Equal("no-window", FleetRules.Unavailability(true, [], s.AddHours(1), s.AddHours(2)));
        Assert.Null(FleetRules.Unavailability(true, [Avail(0, 4), Avail(4, 10)], s.AddHours(1), s.AddHours(6)));
        Assert.Equal("outside-window", FleetRules.Unavailability(true, [Avail(0, 4), Avail(5, 10)], s.AddHours(1), s.AddHours(6)));
        Assert.Equal("blocked", FleetRules.Unavailability(true, [Avail(0, 10), Block(2, 3)], s.AddHours(1), s.AddHours(6)));
        Assert.Null(FleetRules.Unavailability(true, [Avail(0, 10), Block(6, 7)], s.AddHours(1), s.AddHours(6)));
    }

    [Fact]
    public void Plate_is_normalized_and_optional_only_for_non_motorized()
    {
        Assert.Equal("ABC1D23", FleetRules.Plate("/plate", "abc-1d23", "van"));
        Assert.Equal("ABC1234", FleetRules.Plate("/plate", "ABC 1234", "car"));
        Assert.Null(FleetRules.Plate("/plate", "", "bicycle"));
        Assert.Throws<ProblemException>(() => FleetRules.Plate("/plate", "", "motorcycle"));
        Assert.Throws<ProblemException>(() => FleetRules.Plate("/plate", "AB12345", "car"));
    }

    // ---------------------------------------------------------------- RN-06-03 / RN-25-01 · versões por vigência

    [Fact]
    public void Versioning_rejects_retroactive_and_out_of_order_and_numbers_sequentially()
    {
        var now = Local(2026, 12, 5, 12);
        var rows = new List<VersionRow> { new(Guid.NewGuid(), "EXP", 1, now.AddDays(-10)) };
        Assert.Equal(2, Versioning.NextRevision(rows, now, now));
        Assert.Equal(1, Versioning.NextRevision([], now.AddDays(1), now));
        Assert.Equal("retroativa", Assert.Throws<ProblemException>(() => Versioning.NextRevision(rows, now.AddHours(-1), now)).Errors![0].Code);
        rows.Add(new VersionRow(Guid.NewGuid(), "EXP", 2, now.AddDays(5)));
        Assert.Equal("ordem", Assert.Throws<ProblemException>(() => Versioning.NextRevision(rows, now.AddDays(2), now)).Errors![0].Code);
    }

    [Fact]
    public void Only_latest_scheduled_version_is_editable()
    {
        var now = Local(2026, 12, 5, 12);
        var current = new VersionRow(Guid.NewGuid(), "EXP", 1, now.AddDays(-1));
        var scheduled = new VersionRow(Guid.NewGuid(), "EXP", 2, now.AddDays(3));
        List<VersionRow> rows = [current, scheduled];
        Assert.Equal(409, Assert.Throws<ProblemException>(() => Versioning.RequireEditable(rows, current.Id, now.AddDays(1), now)).Status);
        Versioning.RequireEditable(rows, scheduled.Id, now.AddDays(2), now);
        Assert.Equal("ordem", Assert.Throws<ProblemException>(() =>
            Versioning.RequireEditable(rows, scheduled.Id, now.AddDays(-2), now.AddDays(-3))).Errors![0].Code);

        var statuses = Versioning.CurrentByCode(rows, now);
        Assert.Equal(VersionStatus.Current, Versioning.StatusOf(current, statuses, now));
        Assert.Equal(VersionStatus.Scheduled, Versioning.StatusOf(scheduled, statuses, now));
        Assert.Equal(VersionStatus.Superseded, Versioning.StatusOf(current, Versioning.CurrentByCode(rows, now.AddDays(4)), now.AddDays(4)));
        Assert.Equal(VersionStatus.Ended, VersionStatus.Of(now.AddDays(-1), now.AddDays(-1), now, active: false));
    }

    [Fact]
    public void Calendar_snapshot_from_entity_reads_windows_and_holidays()
    {
        var cal = new Calendar
        {
            Code = "SP", Revision = 2, Holidays = [new DateOnly(2026, 12, 25)],
            Weekdays = [new DayWindows { Weekday = 5, Windows = [new TimeWindow { OpensAt = "08:00", ClosesAt = "18:00" }] }],
        };
        var snap = CalendarSnapshot.From(cal);
        Assert.Empty(snap.WindowsOn(new DateOnly(2026, 12, 25)));
        Assert.Equal(new LocalWindow(480, 1080), snap.WindowsOn(new DateOnly(2026, 12, 4)).Single());
        Assert.Empty(snap.WindowsOn(new DateOnly(2026, 12, 5)));
    }
}
