using Clinic.Domain.Models;
using Xunit;

namespace Clinic.Tests;

public sealed class AppointmentCalendarRangeTests
{
    [Fact]
    public void DayRangeContainsOnlyTheSelectedLocalDate()
    {
        var range = AppointmentCalendarRanges.For(new DateOnly(2026, 12, 2), AppointmentCalendarPeriod.Day);
        Assert.Equal(new DateOnly(2026, 12, 2), range.Start);
        Assert.Equal(new DateOnly(2026, 12, 3), range.EndExclusive);
    }

    [Fact]
    public void WeekRangeStartsOnMonday()
    {
        var range = AppointmentCalendarRanges.For(new DateOnly(2026, 12, 2), AppointmentCalendarPeriod.Week);
        Assert.Equal(new DateOnly(2026, 11, 30), range.Start);
        Assert.Equal(new DateOnly(2026, 12, 7), range.EndExclusive);
    }

    [Fact]
    public void SundayBelongsToTheWeekThatStartedOnThePreviousMonday()
    {
        var range = AppointmentCalendarRanges.For(new DateOnly(2026, 12, 6), AppointmentCalendarPeriod.Week);
        Assert.Equal(new DateOnly(2026, 11, 30), range.Start);
        Assert.Equal(new DateOnly(2026, 12, 7), range.EndExclusive);
    }

    [Fact]
    public void MonthRangeUsesExclusiveFirstDayOfNextMonth()
    {
        var range = AppointmentCalendarRanges.For(new DateOnly(2026, 12, 20), AppointmentCalendarPeriod.Month);
        Assert.Equal(new DateOnly(2026, 12, 1), range.Start);
        Assert.Equal(new DateOnly(2027, 1, 1), range.EndExclusive);
    }
}
