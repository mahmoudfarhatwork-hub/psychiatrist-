namespace Clinic.Domain.Models;

public enum AppointmentCalendarPeriod { Day, Week, Month }

public sealed record AppointmentCalendarRange(DateOnly Start, DateOnly EndExclusive);

public static class AppointmentCalendarRanges
{
    /// <summary>Returns a local-date range with an exclusive end; weeks begin on Monday.</summary>
    public static AppointmentCalendarRange For(DateOnly selectedDate, AppointmentCalendarPeriod period)
    {
        return period switch
        {
            AppointmentCalendarPeriod.Day => new AppointmentCalendarRange(selectedDate, selectedDate.AddDays(1)),
            AppointmentCalendarPeriod.Week => Week(selectedDate),
            AppointmentCalendarPeriod.Month => Month(selectedDate),
            _ => throw new ArgumentOutOfRangeException(nameof(period))
        };
    }

    private static AppointmentCalendarRange Week(DateOnly date)
    {
        var daysSinceMonday = ((int)date.DayOfWeek + 6) % 7;
        var start = date.AddDays(-daysSinceMonday);
        return new AppointmentCalendarRange(start, start.AddDays(7));
    }

    private static AppointmentCalendarRange Month(DateOnly date)
    {
        var start = new DateOnly(date.Year, date.Month, 1);
        return new AppointmentCalendarRange(start, start.AddMonths(1));
    }
}
