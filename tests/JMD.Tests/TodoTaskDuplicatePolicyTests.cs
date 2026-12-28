using JMD.Core;
using Xunit;

namespace JMD.Tests;

public sealed class TodoTaskDuplicatePolicyTests
{
    [Fact]
    public void CreateDuplicate_CopiesRecurringSettingsIntoIndependentOpenSeries()
    {
        var created = DateTimeOffset.Parse("2026-12-28T09:00:00-03:00");
        var source = new TodoTaskEntry("source", "Revisar backups", "Validar os arquivos", created.AddDays(-1),
            CompletedAt: created, TaskNumber: 42, ReminderIntervalMinutes: 45, CategoryColor: "Laranja",
            LastReminderAt: created.AddMinutes(-10), Urls: "https://example.test", Attachments: "D:\\backup.txt",
            PausedAt: created.AddHours(-1), PauseReason: "Aguardando", PausedBy: "Ana",
            Checklist: [new TodoTaskChecklistEntry("Conferir banco", 60, true), new TodoTaskChecklistEntry("Conferir log", 40)],
            Tags: ["infra", "diário"], SolutionDescription: "Feito ontem", IsCriticalReminder: true,
            LinkedTaskIds: ["linked-task"], IsRecurring: true, RecurrenceInterval: 2, RecurrenceUnit: "week",
            RecurrenceWeekdays: [DayOfWeek.Monday, DayOfWeek.Friday],
            RecurrenceEndDate: DateTimeOffset.Parse("2027-03-31T00:00:00-03:00"),
            RecurringReminderTime: "11:00", RecurringReminderWeekdays: [DayOfWeek.Monday, DayOfWeek.Wednesday],
            RecurrenceSeriesId: "original-series");

        var duplicate = TodoTaskDuplicatePolicy.CreateDuplicate(source, "copy", created);

        Assert.Equal("copy", duplicate.Id);
        Assert.Equal(created, duplicate.CreatedAt);
        Assert.Null(duplicate.CompletedAt);
        Assert.Equal(0, duplicate.TaskNumber);
        Assert.Equal(source.Title, duplicate.Title);
        Assert.Equal(source.Description, duplicate.Description);
        Assert.Equal(source.ReminderIntervalMinutes, duplicate.ReminderIntervalMinutes);
        Assert.Equal(source.CategoryColor, duplicate.CategoryColor);
        Assert.Equal(source.Urls, duplicate.Urls);
        Assert.Equal(source.Attachments, duplicate.Attachments);
        Assert.Equal([new TodoTaskChecklistEntry("Conferir banco", 60), new TodoTaskChecklistEntry("Conferir log", 40)], duplicate.Checklist);
        Assert.Equal(source.Tags, duplicate.Tags);
        Assert.Null(duplicate.LastReminderAt);
        Assert.Null(duplicate.PausedAt);
        Assert.Empty(duplicate.PauseReason);
        Assert.Empty(duplicate.PausedBy);
        Assert.Empty(duplicate.SolutionDescription);
        Assert.Empty(duplicate.LinkedTaskIds!);
        Assert.True(duplicate.IsRecurring);
        Assert.Equal(2, duplicate.RecurrenceInterval);
        Assert.Equal("week", duplicate.RecurrenceUnit);
        Assert.Equal(source.RecurrenceWeekdays, duplicate.RecurrenceWeekdays);
        Assert.Equal(source.RecurrenceEndDate, duplicate.RecurrenceEndDate);
        Assert.Equal("11:00", duplicate.RecurringReminderTime);
        Assert.Equal(source.RecurringReminderWeekdays, duplicate.RecurringReminderWeekdays);
        Assert.True(duplicate.IsCriticalReminder);
        Assert.Equal("copy", duplicate.RecurrenceSeriesId);
    }

    [Fact]
    public void CreateDuplicate_DoesNotCopyExpiredOneTimeReminderOrRecurringSeriesIdentity()
    {
        var now = DateTimeOffset.Parse("2026-12-28T09:00:00-03:00");
        var source = new TodoTaskEntry("source", "Ligar para cliente", "", now.AddDays(-2),
            ScheduledReminderAt: now.AddMinutes(-1), IsCriticalReminder: true, ScheduledReminderSentAt: now,
            RecurrenceSeriesId: "old-series");

        var duplicate = TodoTaskDuplicatePolicy.CreateDuplicate(source, "copy", now);

        Assert.Null(duplicate.ScheduledReminderAt);
        Assert.False(duplicate.IsCriticalReminder);
        Assert.Null(duplicate.ScheduledReminderSentAt);
        Assert.Null(duplicate.RecurrenceSeriesId);
        Assert.False(duplicate.IsRecurring);
    }
}
