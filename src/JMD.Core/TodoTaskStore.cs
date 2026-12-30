using Microsoft.Data.Sqlite;

namespace JMD.Core;

public sealed record TodoTaskChecklistEntry(string Title, decimal Weight, bool IsCompleted = false);

public static class TodoTaskRecurrencePolicy
{
    public static IReadOnlyList<TodoTaskEntry> FindCompletedRecurringTasksWithoutPendingOccurrence(IEnumerable<TodoTaskEntry> source)
    {
        var tasks = source.ToArray();
        return tasks
            .Where(task => task.IsRecurring || !string.IsNullOrWhiteSpace(task.RecurrenceSeriesId))
            .GroupBy(task => !string.IsNullOrWhiteSpace(task.RecurrenceSeriesId)
                ? $"series:{task.RecurrenceSeriesId}"
                : $"legacy:{task.Title}\u001f{task.RecurrenceInterval}\u001f{task.RecurrenceUnit}\u001f{string.Join(',', task.RecurrenceWeekdays ?? [])}\u001f{task.RecurrenceEndDate?.ToLocalTime().Date:yyyy-MM-dd}",
                StringComparer.OrdinalIgnoreCase)
            .Where(group => !group.Any(task => task.CompletedAt is null))
            .Select(group => group.OrderByDescending(task => task.CreatedAt).ThenByDescending(task => task.Id, StringComparer.Ordinal).First())
            .Where(latest => latest.IsRecurring && latest.CompletedAt is not null)
            .ToArray();
    }

    public static bool IsReminderDue(DateTime localNow, string? reminderTime, IReadOnlyCollection<DayOfWeek>? weekdays,
        DateTimeOffset? lastSentAt)
    {
        if (!TimeSpan.TryParseExact(reminderTime, ["h\\:mm", "hh\\:mm"], System.Globalization.CultureInfo.InvariantCulture, out var time) ||
            time < TimeSpan.Zero || time >= TimeSpan.FromDays(1)) return false;
        if (weekdays is { Count: > 0 } && !weekdays.Contains(localNow.DayOfWeek)) return false;
        return localNow.TimeOfDay >= time && lastSentAt?.ToLocalTime().Date != localNow.Date;
    }

    public static DateTime? GetNextOccurrence(DateTime occurrenceDate, int interval, string unit,
        IReadOnlyCollection<DayOfWeek>? weekdays = null, DateTime? endDate = null)
    {
        if (interval < 1 || interval > 365 || endDate is { } limit && occurrenceDate.Date >= limit.Date) return null;
        var next = unit switch
        {
            "day" => occurrenceDate.Date.AddDays(interval),
            "week" => occurrenceDate.Date.AddDays(interval * 7),
            "month" => occurrenceDate.Date.AddMonths(interval),
            _ => (DateTime?)null
        };
        if (next is null) return null;
        if (unit == "day" && weekdays is { Count: > 0 })
        {
            var remainingSearchDays = 366;
            while (!weekdays.Contains(next.Value.DayOfWeek) && remainingSearchDays-- > 0) next = next.Value.AddDays(1);
            if (remainingSearchDays <= 0) return null;
        }
        return endDate is { } end && next.Value.Date > end.Date ? null : next.Value.Date;
    }
}

public static class TodoTaskChecklistWeightPolicy
{
    public static decimal CompletedPercent(IEnumerable<TodoTaskChecklistEntry> checklist)
        => Math.Clamp(checklist.Where(entry => entry.IsCompleted).Sum(entry => entry.Weight), 0m, 100m);

    public static bool IsComplete(IEnumerable<TodoTaskChecklistEntry> checklist)
    {
        var entries = checklist.ToList();
        return entries.Count > 0 && CompletedPercent(entries) >= 100m;
    }

    public static IReadOnlyList<decimal> RebalanceAfterEdit(IReadOnlyList<decimal> weights, int changedIndex, decimal requestedWeight)
    {
        if (changedIndex < 0 || changedIndex >= weights.Count || weights.Count == 0)
            return weights.ToArray();

        var result = weights.ToArray();
        var prefixTotal = result.Take(changedIndex).Sum();
        var maximumChangedWeight = changedIndex == result.Length - 1 ? 100m : Math.Max(0m, 100m - prefixTotal);
        var changedWeight = Math.Clamp(requestedWeight, 0m, maximumChangedWeight);
        result[changedIndex] = changedWeight;

        var affectedIndices = changedIndex == result.Length - 1
            ? Enumerable.Range(0, changedIndex).ToArray()
            : Enumerable.Range(changedIndex + 1, result.Length - changedIndex - 1).ToArray();
        if (affectedIndices.Length == 0)
        {
            result[changedIndex] = 100m;
            return result;
        }

        var fixedTotal = changedIndex == result.Length - 1
            ? changedWeight
            : result.Take(changedIndex + 1).Sum();
        var remainder = Math.Max(0m, 100m - fixedTotal);
        var share = decimal.Floor(remainder / affectedIndices.Length * 100m) / 100m;
        for (var i = 0; i < affectedIndices.Length; i++)
            result[affectedIndices[i]] = i == affectedIndices.Length - 1
                ? remainder - share * (affectedIndices.Length - 1)
                : share;

        return result;
    }
}

public sealed record TodoTaskEntry(
    string Id,
    string Title,
    string Description,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt = null,
    int TaskNumber = 0,
    int? ReminderIntervalMinutes = null,
    string CategoryColor = "Verde",
    DateTimeOffset? LastReminderAt = null,
    string Urls = "",
    string Attachments = "",
    DateTimeOffset? PausedAt = null,
    string PauseReason = "",
    string PausedBy = "",
    List<TodoTaskChecklistEntry>? Checklist = null,
    List<string>? Tags = null,
    string SolutionDescription = "",
    DateTimeOffset? ScheduledReminderAt = null,
    bool IsCriticalReminder = false,
    DateTimeOffset? ScheduledReminderSentAt = null,
    List<string>? LinkedTaskIds = null,
    bool IsRecurring = false,
    int RecurrenceInterval = 1,
    string RecurrenceUnit = "day",
    List<DayOfWeek>? RecurrenceWeekdays = null,
    DateTimeOffset? RecurrenceEndDate = null,
    string? RecurringReminderTime = null,
    List<DayOfWeek>? RecurringReminderWeekdays = null,
    string? RecurrenceSeriesId = null,
    DateTimeOffset? SkippedAt = null);

public sealed class TodoTaskStore
{
    private readonly string _connectionString;

    public TodoTaskStore(string databasePath)
    {
        var directory = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString();
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS TodoTasks (
                Id TEXT PRIMARY KEY,
                Title TEXT NOT NULL,
                Description TEXT NOT NULL,
                CreatedAtUtc TEXT NOT NULL,
                CompletedAtUtc TEXT NULL,
                CreatedLocalDate TEXT NOT NULL DEFAULT '',
                TaskNumber INTEGER NOT NULL DEFAULT 0,
                ReminderIntervalMinutes INTEGER NULL,
                CategoryColor TEXT NOT NULL DEFAULT 'Verde',
                LastReminderAtUtc TEXT NULL,
                Urls TEXT NOT NULL DEFAULT '',
                Attachments TEXT NOT NULL DEFAULT '',
                PausedAtUtc TEXT NULL,
                PauseReason TEXT NOT NULL DEFAULT '',
                PausedBy TEXT NOT NULL DEFAULT '',
                ChecklistJson TEXT NOT NULL DEFAULT '',
                TagsJson TEXT NOT NULL DEFAULT '[]',
                SolutionDescription TEXT NOT NULL DEFAULT '',
                ScheduledReminderAtUtc TEXT NULL,
                IsCriticalReminder INTEGER NOT NULL DEFAULT 0,
                ScheduledReminderSentAtUtc TEXT NULL,
                LinkedTaskIdsJson TEXT NOT NULL DEFAULT '[]',
                IsRecurring INTEGER NOT NULL DEFAULT 0,
                RecurrenceInterval INTEGER NOT NULL DEFAULT 1,
                RecurrenceUnit TEXT NOT NULL DEFAULT 'day',
                RecurrenceWeekdaysJson TEXT NOT NULL DEFAULT '[]',
                RecurrenceEndDateUtc TEXT NULL,
                RecurringReminderTime TEXT NULL,
                RecurringReminderWeekdaysJson TEXT NOT NULL DEFAULT '[]',
                RecurrenceSeriesId TEXT NULL,
                SkippedAtUtc TEXT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_TodoTasks_Status_CreatedAtUtc
                ON TodoTasks (CompletedAtUtc, CreatedAtUtc, Id);
            CREATE TABLE IF NOT EXISTS TodoTaskMigrations (Version INTEGER PRIMARY KEY);
            CREATE TABLE IF NOT EXISTS TodoTaskDailySequence (
                LocalDate TEXT PRIMARY KEY,
                LastNumber INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS TodoTaskHiddenTagSuggestions (Tag TEXT PRIMARY KEY COLLATE NOCASE);
            """;
        command.ExecuteNonQuery();
        EnsureColumn(connection, "CreatedLocalDate", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, "TaskNumber", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn(connection, "ReminderIntervalMinutes", "INTEGER NULL");
        EnsureColumn(connection, "CategoryColor", "TEXT NOT NULL DEFAULT 'Verde'");
        EnsureColumn(connection, "LastReminderAtUtc", "TEXT NULL");
        EnsureColumn(connection, "Urls", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, "Attachments", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, "PausedAtUtc", "TEXT NULL");
        EnsureColumn(connection, "PauseReason", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, "PausedBy", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, "ChecklistJson", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, "TagsJson", "TEXT NOT NULL DEFAULT '[]'");
        EnsureColumn(connection, "SolutionDescription", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, "ScheduledReminderAtUtc", "TEXT NULL");
        EnsureColumn(connection, "IsCriticalReminder", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn(connection, "ScheduledReminderSentAtUtc", "TEXT NULL");
        EnsureColumn(connection, "LinkedTaskIdsJson", "TEXT NOT NULL DEFAULT '[]'");
        EnsureColumn(connection, "IsRecurring", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn(connection, "RecurrenceInterval", "INTEGER NOT NULL DEFAULT 1");
        EnsureColumn(connection, "RecurrenceUnit", "TEXT NOT NULL DEFAULT 'day'");
        EnsureColumn(connection, "RecurrenceWeekdaysJson", "TEXT NOT NULL DEFAULT '[]'");
        EnsureColumn(connection, "RecurrenceEndDateUtc", "TEXT NULL");
        EnsureColumn(connection, "RecurringReminderTime", "TEXT NULL");
        EnsureColumn(connection, "RecurringReminderWeekdaysJson", "TEXT NOT NULL DEFAULT '[]'");
        EnsureColumn(connection, "RecurrenceSeriesId", "TEXT NULL");
        EnsureColumn(connection, "SkippedAtUtc", "TEXT NULL");
        MigrateTaskNumbers(connection);
    }

    public IReadOnlyList<TodoTaskEntry> GetAll()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, Title, Description, CreatedAtUtc, CompletedAtUtc, TaskNumber, ReminderIntervalMinutes, CategoryColor, LastReminderAtUtc, Urls, Attachments, PausedAtUtc, PauseReason, PausedBy, ChecklistJson, TagsJson, SolutionDescription, ScheduledReminderAtUtc, IsCriticalReminder, ScheduledReminderSentAtUtc, LinkedTaskIdsJson, IsRecurring, RecurrenceInterval, RecurrenceUnit, RecurrenceWeekdaysJson, RecurrenceEndDateUtc, RecurringReminderTime, RecurringReminderWeekdaysJson, RecurrenceSeriesId, SkippedAtUtc
            FROM TodoTasks
            ORDER BY CreatedAtUtc, Id;
            """;
        using var reader = command.ExecuteReader();
        var tasks = new List<TodoTaskEntry>();
        while (reader.Read())
        {
            tasks.Add(new TodoTaskEntry(
                reader.GetString(0), reader.GetString(1), reader.GetString(2),
                DateTimeOffset.Parse(reader.GetString(3), System.Globalization.CultureInfo.InvariantCulture),
                reader.IsDBNull(4) ? null : DateTimeOffset.Parse(reader.GetString(4), System.Globalization.CultureInfo.InvariantCulture),
                reader.GetInt32(5), reader.IsDBNull(6) ? null : reader.GetInt32(6), reader.GetString(7),
                reader.IsDBNull(8) ? null : DateTimeOffset.Parse(reader.GetString(8), System.Globalization.CultureInfo.InvariantCulture),
                reader.GetString(9), reader.GetString(10),
                reader.IsDBNull(11) ? null : DateTimeOffset.Parse(reader.GetString(11), System.Globalization.CultureInfo.InvariantCulture),
                reader.GetString(12), reader.GetString(13),
                string.IsNullOrWhiteSpace(reader.GetString(14)) || reader.GetString(14) == "[]" ? null : System.Text.Json.JsonSerializer.Deserialize<List<TodoTaskChecklistEntry>>(reader.GetString(14)),
                string.IsNullOrWhiteSpace(reader.GetString(15)) || reader.GetString(15) == "[]" ? null : System.Text.Json.JsonSerializer.Deserialize<List<string>>(reader.GetString(15)),
                reader.GetString(16),
                reader.IsDBNull(17) ? null : DateTimeOffset.Parse(reader.GetString(17), System.Globalization.CultureInfo.InvariantCulture),
                reader.GetInt32(18) != 0,
                reader.IsDBNull(19) ? null : DateTimeOffset.Parse(reader.GetString(19), System.Globalization.CultureInfo.InvariantCulture),
                string.IsNullOrWhiteSpace(reader.GetString(20)) || reader.GetString(20) == "[]" ? null : System.Text.Json.JsonSerializer.Deserialize<List<string>>(reader.GetString(20)),
                reader.GetInt32(21) != 0, reader.GetInt32(22), reader.GetString(23),
                string.IsNullOrWhiteSpace(reader.GetString(24)) || reader.GetString(24) == "[]" ? null : System.Text.Json.JsonSerializer.Deserialize<List<DayOfWeek>>(reader.GetString(24)),
                reader.IsDBNull(25) ? null : DateTimeOffset.Parse(reader.GetString(25), System.Globalization.CultureInfo.InvariantCulture),
                reader.IsDBNull(26) ? null : reader.GetString(26),
                string.IsNullOrWhiteSpace(reader.GetString(27)) || reader.GetString(27) == "[]" ? null : System.Text.Json.JsonSerializer.Deserialize<List<DayOfWeek>>(reader.GetString(27)),
                reader.IsDBNull(28) ? null : reader.GetString(28),
                reader.IsDBNull(29) ? null : DateTimeOffset.Parse(reader.GetString(29), System.Globalization.CultureInfo.InvariantCulture)));
        }
        return tasks;
    }

    public IReadOnlyList<string> GetSuggestedTags()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT DISTINCT value FROM TodoTasks, json_each(TodoTasks.TagsJson) WHERE value <> '' AND lower(value) NOT IN (SELECT lower(Tag) FROM TodoTaskHiddenTagSuggestions) ORDER BY value COLLATE NOCASE;";
        using var reader = command.ExecuteReader();
        var result = new List<string>();
        while (reader.Read()) result.Add(reader.GetString(0));
        return result;
    }

    public void HideTagSuggestion(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return;
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT OR IGNORE INTO TodoTaskHiddenTagSuggestions (Tag) VALUES ($tag);";
        command.Parameters.AddWithValue("$tag", tag.Trim());
        command.ExecuteNonQuery();
    }

    public void SaveAll(IEnumerable<TodoTaskEntry> tasks)
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM TodoTasks;";
            delete.ExecuteNonQuery();
        }
        foreach (var task in tasks)
        {
            var localDate = task.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            var taskNumber = task.TaskNumber > 0 ? task.TaskNumber : AllocateNumber(connection, transaction, localDate);
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO TodoTasks (Id, Title, Description, CreatedAtUtc, CompletedAtUtc, CreatedLocalDate, TaskNumber, ReminderIntervalMinutes, CategoryColor, LastReminderAtUtc, Urls, Attachments, PausedAtUtc, PauseReason, PausedBy, ChecklistJson, TagsJson, SolutionDescription, ScheduledReminderAtUtc, IsCriticalReminder, ScheduledReminderSentAtUtc, LinkedTaskIdsJson, IsRecurring, RecurrenceInterval, RecurrenceUnit, RecurrenceWeekdaysJson, RecurrenceEndDateUtc, RecurringReminderTime, RecurringReminderWeekdaysJson, RecurrenceSeriesId, SkippedAtUtc)
                VALUES ($id, $title, $description, $createdAt, $completedAt, $localDate, $taskNumber, $reminderInterval, $categoryColor, $lastReminderAt, $urls, $attachments, $pausedAt, $pauseReason, $pausedBy, $checklist, $tags, $solutionDescription, $scheduledReminderAt, $criticalReminder, $scheduledReminderSentAt, $linkedTaskIds, $isRecurring, $recurrenceInterval, $recurrenceUnit, $recurrenceWeekdays, $recurrenceEndDate, $recurringReminderTime, $recurringReminderWeekdays, $recurrenceSeriesId, $skippedAt);
                """;
            insert.Parameters.AddWithValue("$id", task.Id);
            insert.Parameters.AddWithValue("$title", task.Title);
            insert.Parameters.AddWithValue("$description", task.Description);
            insert.Parameters.AddWithValue("$createdAt", task.CreatedAt.ToUniversalTime().ToString("O"));
            insert.Parameters.AddWithValue("$completedAt", (object?)task.CompletedAt?.ToUniversalTime().ToString("O") ?? DBNull.Value);
            insert.Parameters.AddWithValue("$localDate", localDate);
            insert.Parameters.AddWithValue("$taskNumber", taskNumber);
            insert.Parameters.AddWithValue("$reminderInterval", (object?)task.ReminderIntervalMinutes ?? DBNull.Value);
            insert.Parameters.AddWithValue("$categoryColor", task.CategoryColor);
            insert.Parameters.AddWithValue("$lastReminderAt", (object?)task.LastReminderAt?.ToUniversalTime().ToString("O") ?? DBNull.Value);
            insert.Parameters.AddWithValue("$urls", task.Urls);
            insert.Parameters.AddWithValue("$attachments", task.Attachments);
            insert.Parameters.AddWithValue("$pausedAt", (object?)task.PausedAt?.ToUniversalTime().ToString("O") ?? DBNull.Value);
            insert.Parameters.AddWithValue("$pauseReason", task.PauseReason);
            insert.Parameters.AddWithValue("$pausedBy", task.PausedBy);
            insert.Parameters.AddWithValue("$checklist", System.Text.Json.JsonSerializer.Serialize(task.Checklist ?? []));
            insert.Parameters.AddWithValue("$tags", System.Text.Json.JsonSerializer.Serialize(task.Tags ?? []));
            insert.Parameters.AddWithValue("$solutionDescription", task.SolutionDescription ?? string.Empty);
            insert.Parameters.AddWithValue("$scheduledReminderAt", (object?)task.ScheduledReminderAt?.ToUniversalTime().ToString("O") ?? DBNull.Value);
            insert.Parameters.AddWithValue("$criticalReminder", task.IsCriticalReminder ? 1 : 0);
            insert.Parameters.AddWithValue("$scheduledReminderSentAt", (object?)task.ScheduledReminderSentAt?.ToUniversalTime().ToString("O") ?? DBNull.Value);
            insert.Parameters.AddWithValue("$linkedTaskIds", System.Text.Json.JsonSerializer.Serialize(task.LinkedTaskIds ?? []));
            insert.Parameters.AddWithValue("$isRecurring", task.IsRecurring ? 1 : 0);
            insert.Parameters.AddWithValue("$recurrenceInterval", Math.Clamp(task.RecurrenceInterval, 1, 365));
            insert.Parameters.AddWithValue("$recurrenceUnit", task.RecurrenceUnit is "day" or "week" or "month" ? task.RecurrenceUnit : "day");
            insert.Parameters.AddWithValue("$recurrenceWeekdays", System.Text.Json.JsonSerializer.Serialize(task.RecurrenceWeekdays ?? []));
            insert.Parameters.AddWithValue("$recurrenceEndDate", (object?)task.RecurrenceEndDate?.ToUniversalTime().ToString("O") ?? DBNull.Value);
            insert.Parameters.AddWithValue("$recurringReminderTime", (object?)task.RecurringReminderTime ?? DBNull.Value);
            insert.Parameters.AddWithValue("$recurringReminderWeekdays", System.Text.Json.JsonSerializer.Serialize(task.RecurringReminderWeekdays ?? []));
            insert.Parameters.AddWithValue("$recurrenceSeriesId", (object?)task.RecurrenceSeriesId ?? DBNull.Value);
            insert.Parameters.AddWithValue("$skippedAt", (object?)task.SkippedAt?.ToUniversalTime().ToString("O") ?? DBNull.Value);
            insert.ExecuteNonQuery();
            UpdateSequence(connection, transaction, localDate, taskNumber);
        }
        transaction.Commit();
    }

    public TodoTaskEntry Create(string title, string description, DateTimeOffset createdAt, int? reminderIntervalMinutes = null, string categoryColor = "Verde", string urls = "", string attachments = "")
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        var localDate = createdAt.ToLocalTime().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var taskNumber = AllocateNumber(connection, transaction, localDate);
        var task = new TodoTaskEntry(Guid.NewGuid().ToString("N"), title, description, createdAt,
            TaskNumber: taskNumber, ReminderIntervalMinutes: reminderIntervalMinutes, CategoryColor: categoryColor, Urls: urls, Attachments: attachments);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO TodoTasks (Id, Title, Description, CreatedAtUtc, CompletedAtUtc, CreatedLocalDate, TaskNumber, ReminderIntervalMinutes, CategoryColor, LastReminderAtUtc, Urls, Attachments)
            VALUES ($id, $title, $description, $createdAt, NULL, $localDate, $taskNumber, $reminderInterval, $categoryColor, NULL, $urls, $attachments);
            """;
        command.Parameters.AddWithValue("$id", task.Id);
        command.Parameters.AddWithValue("$title", task.Title);
        command.Parameters.AddWithValue("$description", task.Description);
        command.Parameters.AddWithValue("$createdAt", task.CreatedAt.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$localDate", localDate);
        command.Parameters.AddWithValue("$taskNumber", taskNumber);
        command.Parameters.AddWithValue("$reminderInterval", (object?)reminderIntervalMinutes ?? DBNull.Value);
        command.Parameters.AddWithValue("$categoryColor", categoryColor);
        command.Parameters.AddWithValue("$urls", urls);
        command.Parameters.AddWithValue("$attachments", attachments);
        command.ExecuteNonQuery();
        transaction.Commit();
        return task;
    }

    public bool ImportLegacyOnce(IEnumerable<TodoTaskEntry> tasks)
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        using (var check = connection.CreateCommand())
        {
            check.Transaction = transaction;
            check.CommandText = "SELECT 1 FROM TodoTaskMigrations WHERE Version = 1;";
            if (check.ExecuteScalar() is not null)
            {
                transaction.Rollback();
                return false;
            }
        }
        foreach (var task in tasks.OrderBy(task => task.CreatedAt.ToLocalTime().Date).ThenBy(task => task.CreatedAt))
        {
            var localDate = task.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            var taskNumber = task.TaskNumber > 0 ? task.TaskNumber : AllocateNumber(connection, transaction, localDate);
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT OR IGNORE INTO TodoTasks (Id, Title, Description, CreatedAtUtc, CompletedAtUtc, CreatedLocalDate, TaskNumber, ReminderIntervalMinutes, CategoryColor, LastReminderAtUtc, Urls, Attachments, PausedAtUtc, PauseReason, PausedBy, ChecklistJson)
                VALUES ($id, $title, $description, $createdAt, $completedAt, $localDate, $taskNumber, $reminderInterval, $categoryColor, $lastReminderAt, $urls, $attachments, $pausedAt, $pauseReason, $pausedBy, $checklist);
                """;
            insert.Parameters.AddWithValue("$id", task.Id);
            insert.Parameters.AddWithValue("$title", task.Title);
            insert.Parameters.AddWithValue("$description", task.Description);
            insert.Parameters.AddWithValue("$createdAt", task.CreatedAt.ToUniversalTime().ToString("O"));
            insert.Parameters.AddWithValue("$completedAt", (object?)task.CompletedAt?.ToUniversalTime().ToString("O") ?? DBNull.Value);
            insert.Parameters.AddWithValue("$localDate", localDate);
            insert.Parameters.AddWithValue("$taskNumber", taskNumber);
            insert.Parameters.AddWithValue("$reminderInterval", (object?)task.ReminderIntervalMinutes ?? DBNull.Value);
            insert.Parameters.AddWithValue("$categoryColor", task.CategoryColor);
            insert.Parameters.AddWithValue("$lastReminderAt", (object?)task.LastReminderAt?.ToUniversalTime().ToString("O") ?? DBNull.Value);
            insert.Parameters.AddWithValue("$urls", task.Urls);
            insert.Parameters.AddWithValue("$attachments", task.Attachments);
            insert.Parameters.AddWithValue("$pausedAt", (object?)task.PausedAt?.ToUniversalTime().ToString("O") ?? DBNull.Value);
            insert.Parameters.AddWithValue("$pauseReason", task.PauseReason);
            insert.Parameters.AddWithValue("$pausedBy", task.PausedBy);
            insert.Parameters.AddWithValue("$checklist", System.Text.Json.JsonSerializer.Serialize(task.Checklist ?? []));
            insert.ExecuteNonQuery();
            UpdateSequence(connection, transaction, localDate, taskNumber);
        }
        using (var mark = connection.CreateCommand())
        {
            mark.Transaction = transaction;
            mark.CommandText = "INSERT INTO TodoTaskMigrations (Version) VALUES (1);";
            mark.ExecuteNonQuery();
        }
        transaction.Commit();
        return true;
    }

    public void MarkReminderSent(string taskId, DateTimeOffset sentAt)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE TodoTasks SET LastReminderAtUtc = $sentAt WHERE Id = $id AND CompletedAtUtc IS NULL AND PausedAtUtc IS NULL;";
        command.Parameters.AddWithValue("$id", taskId);
        command.Parameters.AddWithValue("$sentAt", sentAt.ToUniversalTime().ToString("O"));
        command.ExecuteNonQuery();
    }

    public void MarkScheduledReminderSent(string taskId, DateTimeOffset sentAt)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE TodoTasks SET ScheduledReminderSentAtUtc = $sentAt WHERE Id = $id AND CompletedAtUtc IS NULL AND PausedAtUtc IS NULL;";
        command.Parameters.AddWithValue("$id", taskId);
        command.Parameters.AddWithValue("$sentAt", sentAt.ToUniversalTime().ToString("O"));
        command.ExecuteNonQuery();
    }

    private static int AllocateNumber(SqliteConnection connection, SqliteTransaction transaction, string localDate)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO TodoTaskDailySequence (LocalDate, LastNumber) VALUES ($date, 1)
            ON CONFLICT(LocalDate) DO UPDATE SET LastNumber = LastNumber + 1;
            """;
        command.Parameters.AddWithValue("$date", localDate);
        command.ExecuteNonQuery();
        using var read = connection.CreateCommand();
        read.Transaction = transaction;
        read.CommandText = "SELECT LastNumber FROM TodoTaskDailySequence WHERE LocalDate = $date;";
        read.Parameters.AddWithValue("$date", localDate);
        return Convert.ToInt32(read.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static void UpdateSequence(SqliteConnection connection, SqliteTransaction transaction, string localDate, int taskNumber)
    {
        if (taskNumber <= 0) return;
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO TodoTaskDailySequence (LocalDate, LastNumber) VALUES ($date, $number)
            ON CONFLICT(LocalDate) DO UPDATE SET LastNumber = MAX(LastNumber, excluded.LastNumber);
            """;
        command.Parameters.AddWithValue("$date", localDate);
        command.Parameters.AddWithValue("$number", taskNumber);
        command.ExecuteNonQuery();
    }

    private static void MigrateTaskNumbers(SqliteConnection connection)
    {
        using var transaction = connection.BeginTransaction();
        var rows = new List<(string Id, DateTimeOffset CreatedAt, string LocalDate, int TaskNumber)>();
        using (var select = connection.CreateCommand())
        {
            select.Transaction = transaction;
            select.CommandText = "SELECT Id, CreatedAtUtc, CreatedLocalDate, TaskNumber FROM TodoTasks ORDER BY CreatedAtUtc, Id;";
            using var reader = select.ExecuteReader();
            while (reader.Read())
                rows.Add((reader.GetString(0), DateTimeOffset.Parse(reader.GetString(1), System.Globalization.CultureInfo.InvariantCulture),
                    reader.GetString(2), reader.GetInt32(3)));
        }
        foreach (var row in rows)
        {
            var localDate = string.IsNullOrWhiteSpace(row.LocalDate)
                ? row.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
                : row.LocalDate;
            var taskNumber = row.TaskNumber > 0 ? row.TaskNumber : AllocateNumber(connection, transaction, localDate);
            UpdateSequence(connection, transaction, localDate, taskNumber);
            using var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = "UPDATE TodoTasks SET CreatedLocalDate = $date, TaskNumber = $number WHERE Id = $id;";
            update.Parameters.AddWithValue("$id", row.Id);
            update.Parameters.AddWithValue("$date", localDate);
            update.Parameters.AddWithValue("$number", taskNumber);
            update.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    private static void EnsureColumn(SqliteConnection connection, string columnName, string declaration)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA table_info(TodoTasks);";
        using var reader = command.ExecuteReader();
        while (reader.Read())
            if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase)) return;
        reader.Close();
        using var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE TodoTasks ADD COLUMN {columnName} {declaration};";
        alter.ExecuteNonQuery();
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }
}
