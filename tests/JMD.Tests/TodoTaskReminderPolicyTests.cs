using JMD.Core;
using Xunit;

namespace JMD.Tests;

public sealed class TodoTaskReminderPolicyTests
{
    [Fact]
    public void IsReminderDue_TriggersOnlyAtConfiguredWeekdayAndTimeOncePerLocalDay()
    {
        var monday = new DateTime(2026, 12, 21, 11, 0, 0);
        var selectedDays = new[] { DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday };

        Assert.False(TodoTaskRecurrencePolicy.IsReminderDue(monday.AddMinutes(-1), "11:00", selectedDays, null));
        Assert.True(TodoTaskRecurrencePolicy.IsReminderDue(monday, "11:00", selectedDays, null));
        Assert.False(TodoTaskRecurrencePolicy.IsReminderDue(monday.AddHours(2), "11:00", selectedDays, new DateTimeOffset(monday, TimeSpan.Zero)));
        Assert.False(TodoTaskRecurrencePolicy.IsReminderDue(monday.AddDays(1), "11:00", selectedDays, null));
        Assert.True(TodoTaskRecurrencePolicy.IsReminderDue(monday.AddDays(2), "11:00", selectedDays, null));
    }
}
