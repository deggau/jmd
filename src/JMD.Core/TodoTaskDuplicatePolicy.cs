namespace JMD.Core;

public static class TodoTaskDuplicatePolicy
{
    public static TodoTaskEntry CreateDuplicate(TodoTaskEntry source, string id, DateTimeOffset createdAt)
    {
        DateTimeOffset? scheduledReminderAt = source.ScheduledReminderAt is { } scheduledAt && scheduledAt > createdAt
            ? scheduledAt
            : null;

        return source with
        {
            Id = id,
            CreatedAt = createdAt,
            CompletedAt = null,
            SkippedAt = null,
            TaskNumber = 0,
            LastReminderAt = null,
            PausedAt = null,
            PauseReason = string.Empty,
            PausedBy = string.Empty,
            Checklist = (source.Checklist ?? []).Select(entry => entry with { IsCompleted = false }).ToList(),
            Tags = (source.Tags ?? []).ToList(),
            SolutionDescription = string.Empty,
            ScheduledReminderAt = scheduledReminderAt,
            IsCriticalReminder = source.IsCriticalReminder && (source.IsRecurring || scheduledReminderAt is not null),
            ScheduledReminderSentAt = null,
            LinkedTaskIds = [],
            RecurrenceWeekdays = (source.RecurrenceWeekdays ?? []).ToList(),
            RecurringReminderWeekdays = (source.RecurringReminderWeekdays ?? []).ToList(),
            RecurrenceSeriesId = source.IsRecurring ? id : null
        };
    }
}
