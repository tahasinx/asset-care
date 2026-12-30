using AssetCare.Domain;
using Xunit;

namespace AssetCare.Domain.Tests;

public class ScheduleTests
{
    private static readonly DateOnly Today = new(2027, 3, 10);
    private static readonly DateTimeOffset Now = new(2027, 3, 10, 8, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(1, Interval.Month, "2027-02-28")]
    [InlineData(2, Interval.Week, "2027-02-14")]
    [InlineData(10, Interval.Day, "2027-02-10")]
    [InlineData(1, Interval.Year, "2028-01-31")]
    public void Dates_follow_the_calendar(int every, Interval unit, string expected) =>
        Assert.Equal(DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), new Schedule(every, unit, null).NextByDate(new(2027, 1, 31))!.Value);

    [Fact]
    public void Whichever_comes_first_wins()
    {
        var plan = new Schedule(6, Interval.Month, 500);
        // 100 hours left at 20 a day: five days.
        Assert.Equal(Today.AddDays(5), plan.Due(new(2027, 1, 1), 1_000, 1_400, 20, Today)!.Value);
        // At one hour a day the calendar is earlier.
        Assert.Equal(new DateOnly(2027, 7, 1), plan.Due(new(2027, 1, 1), 1_000, 1_100, 1, Today)!.Value);
        Assert.Equal(Today, plan.Due(new(2027, 1, 1), 1_000, 1_600, 20, Today)!.Value);
    }

    [Fact]
    public void A_machine_that_stands_still_is_never_due_by_hours() =>
        Assert.Null(new Schedule(null, Interval.Day, 500).Due(Today, 0, 10, 0, Today));

    [Fact]
    public void A_plan_needs_an_interval()
    {
        Assert.Equal("plan.interval", Assert.Throws<RuleException>(() => new Schedule(null, Interval.Day, null).Check()).Code);
        Assert.Equal("plan.meter", Assert.Throws<RuleException>(() => new Schedule(null, Interval.Day, 0).Check()).Code);
    }

    [Fact]
    public void Use_per_day_comes_from_recent_readings()
    {
        Assert.Equal(12m, Meter.PerDay([new(Now.AddDays(-300), 0), new(Now.AddDays(-20), 1_000), new(Now.AddDays(-10), 1_100), new(Now, 1_240)], Now));
        Assert.Equal(0m, Meter.PerDay([new(Now, 1_240)], Now));
    }

    [Fact]
    public void A_meter_neither_runs_back_nor_faster_than_time()
    {
        Assert.Equal("meter.backwards", Assert.Throws<RuleException>(() => Meter.Check(100, 99, Now.AddDays(-1), Now, true)).Code);
        Assert.Equal("meter.tooFast", Assert.Throws<RuleException>(() => Meter.Check(100, 130, Now.AddDays(-1), Now, true)).Code);
        Meter.Check(100, 124, Now.AddDays(-1), Now, true);
        Meter.Check(100, 9_000, Now.AddDays(-1), Now, false);
    }
}

public class WorkTests
{
    [Fact]
    public void Work_moves_only_along_its_steps()
    {
        WorkRules.CheckStep(WorkStatus.Open, WorkStatus.InProgress);
        WorkRules.CheckStep(WorkStatus.Done, WorkStatus.InProgress);
        Assert.Equal("work.step", Assert.Throws<RuleException>(() => WorkRules.CheckStep(WorkStatus.Open, WorkStatus.Done)).Code);
        Assert.Equal("work.step", Assert.Throws<RuleException>(() => WorkRules.CheckStep(WorkStatus.Cancelled, WorkStatus.Done)).Code);
    }

    [Fact]
    public void Work_is_done_when_required_lines_are_answered_and_the_result_is_written()
    {
        Check[] checks = [new("Oil level"), new("Pressure", CheckKind.Number, true, "bar", 4, 6), new("Remarks", CheckKind.Text, false)];
        Assert.Equal("work.checksOpen", Assert.Throws<RuleException>(() => WorkRules.CheckDone(checks, "ok")).Code);
        checks[0] = checks[0].With("yes");
        checks[1] = checks[1].With("6.5");
        Assert.True(checks[1].OutOfRange);
        Assert.Equal("work.resolution", Assert.Throws<RuleException>(() => WorkRules.CheckDone(checks, " ")).Code);
        WorkRules.CheckDone(checks, "Adjusted");
        // "No" is an answer, but the line is not ticked off.
        Assert.Equal(false, checks[0].With("no").Answered);
        Assert.Equal("check.number", Assert.Throws<RuleException>(() => checks[1].With("high")).Code);
    }
}

public class FigureTests
{
    private static readonly DateTimeOffset Start = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static Outage Down(double from, double? to, bool planned = false) => new(Start.AddHours(from), to is { } t ? Start.AddHours(t) : null, planned);

    [Fact]
    public void Overlapping_reports_of_one_breakdown_count_once()
    {
        var f = Reliability.For([Down(10, 14), Down(12, 16), Down(50, 52), Down(60, 64, planned: true)], Start, Start.AddHours(100));
        Assert.Equal(2, f.Failures);
        Assert.Equal(8.0, f.DownHours);
        Assert.Equal(4.0, f.PlannedHours);
        Assert.Equal(0.88, f.Availability);
        Assert.Equal(44.0, f.HoursBetweenFailures!.Value);
        Assert.Equal(4.0, f.HoursToRepair!.Value);
    }

    [Fact]
    public void Stops_are_cut_to_the_period_and_an_open_one_runs_to_its_end()
    {
        var f = Reliability.For([Down(-5, 5), Down(90, null)], Start, Start.AddHours(100));
        Assert.Equal(15.0, f.DownHours);
        var quiet = Reliability.For([], Start, Start.AddHours(100));
        Assert.True(quiet.HoursBetweenFailures is null && quiet.Availability == 1);
    }

    [Fact]
    public void A_worn_out_machine_that_still_costs_money_is_flagged()
    {
        var today = new DateOnly(2027, 1, 1);
        var half = Value.Assess(1_000_00, today.AddYears(-5), 10, 50_00, today);
        Assert.True(Math.Abs(half.BookValue - 500_00) < 50 && !half.ConsiderReplacing);
        Assert.True(Value.Assess(1_000_00, today.AddYears(-12), 10, 150_00, today).ConsiderReplacing);
        Assert.True(Value.Assess(1_000_00, today.AddYears(-1), 10, 400_00, today).ConsiderReplacing);
        Assert.Equal(false, Value.Assess(0, null, null, 400_00, today).ConsiderReplacing);
    }

    [Fact]
    public void Receiving_moves_the_average_cost_and_taking_does_not()
    {
        var stock = new StockLevel(10, 100).Receive(30, 200);
        Assert.Equal(new StockLevel(40, 175), stock);
        Assert.Equal(new StockLevel(35, 175), stock.Take(5));
        Assert.Equal("stock.short", Assert.Throws<RuleException>(() => stock.Take(41)).Code);
        Assert.Equal(new StockLevel(3, 50), new StockLevel(0, 0).Receive(3, 50));
    }

    [Fact]
    public void A_trial_opens_everything_and_afterwards_the_plan_counts()
    {
        var today = new DateOnly(2027, 1, 14);
        Assert.Equal(PlanName.Business, Plans.For(PlanName.Free, today, today).Name);
        Assert.Equal(PlanName.Free, Plans.For(PlanName.Free, today.AddDays(-1), today).Name);
        Plans.CheckRoom(10, 9, "assets");
        Plans.CheckRoom(null, 9_999, "assets");
        Assert.Equal("plan.assetsLimit", Assert.Throws<RuleException>(() => Plans.CheckRoom(10, 10, "assets")).Code);
    }
}
