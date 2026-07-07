using System;
using System.Threading;
using System.Threading.Tasks;
namespace EventSourcingKit.Tests.TestDomain;

public class WeekendAndHolidayCalendarService
{
    /// <summary>
    ///     We simulate getting the next work day from an external service,
    ///     which might be used in a projection to calculate due dates for borrowed books.
    /// </summary>
    public async Task<DateTime> GetNextWorkDay(
        DateTime date,
        CancellationToken cancellationToken
    )
    {
        await Task.Delay(3000, cancellationToken);

        return date.AddDays(1);
    }
}
