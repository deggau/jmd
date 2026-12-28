using JMD.Core;
using Xunit;

namespace JMD.Tests;

public sealed class TodoTaskReminderPolicyTests
{
    [Fact]
    public void FindCompletedRecurringTasksWithoutPendingOccurrence_ReturnsOnlyLatestCompletedSeriesOccurrence()
    {
        var first = new TodoTaskEntry("first", "Backup", "", DateTimeOffset.Parse("2026-12-01T09:00:00-03:00"),
            DateTimeOffset.Parse("2026-12-01T10:00:00-03:00"), IsRecurring: true, RecurrenceSeriesId: "backup-series");
        var second = first with { Id = "second", CreatedAt = DateTimeOffset.Parse("2026-12-02T00:00:00-03:00"),
            CompletedAt = DateTimeOffset.Parse("2026-12-02T10:00:00-03:00") };

        var repair = Assert.Single(TodoTaskRecurrencePolicy.FindCompletedRecurringTasksWithoutPendingOccurrence([first, second]));

        Assert.Equal("second", repair.Id);
        Assert.Empty(TodoTaskRecurrencePolicy.FindCompletedRecurringTasksWithoutPendingOccurrence(
            [first, second, second with { Id = "future", CreatedAt = DateTimeOffset.Parse("2026-12-03T00:00:00-03:00"), CompletedAt = null }]));
    }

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
