namespace JMD.Core;

public sealed record TodoTaskApiTaskInput(
    string Title,
    string Description = "",
    int? ReminderIntervalMinutes = null,
    string CategoryColor = "Verde",
    string Urls = "",
    string Attachments = "",
    IReadOnlyList<TodoTaskChecklistEntry>? Checklist = null,
    DateTimeOffset? CreatedAt = null,
    DateTimeOffset? CompletedAt = null,
    DateTimeOffset? LastReminderAt = null,
    DateTimeOffset? PausedAt = null,
    string PauseReason = "",
    string PausedBy = "",
    IReadOnlyList<string>? Tags = null,
    string? SolutionDescription = null,
    DateTimeOffset? ScheduledReminderAt = null,
    bool IsCriticalReminder = false,
    DateTimeOffset? ScheduledReminderSentAt = null,
    bool ScheduledReminderSpecified = false,
    IReadOnlyList<string>? LinkedTaskIds = null,
    bool IsRecurring = false,
    int RecurrenceInterval = 1,
    string RecurrenceUnit = "day",
    IReadOnlyList<DayOfWeek>? RecurrenceWeekdays = null,
    DateTimeOffset? RecurrenceEndDate = null,
    string? RecurringReminderTime = null,
    IReadOnlyList<DayOfWeek>? RecurringReminderWeekdays = null,
    string? RecurrenceSeriesId = null);

public sealed record TodoTaskApiChecklistCompletion(bool IsCompleted, string? SolutionDescription = null);
public sealed record TodoTaskApiTaskCompletion(string? SolutionDescription = null);
public sealed record TodoTaskApiPauseInput(string Reason = "", string Responsible = "");
public sealed record TodoTaskApiPage<T>(IReadOnlyList<T> Items, int TotalCount, int Page, int PageSize);

public sealed class TodoTaskApiService
{
    private readonly TodoTaskStore _tasks;
    private readonly ConversionHistoryStore _history;
    private readonly Func<DateTimeOffset> _now;
    private readonly object _sync = new();

    public event Action? TasksChanged;

    public TodoTaskApiService(TodoTaskStore tasks, ConversionHistoryStore history, Func<DateTimeOffset>? now = null)
    {
        _tasks = tasks;
        _history = history;
        _now = now ?? (() => DateTimeOffset.Now);
    }

    public IReadOnlyList<TodoTaskEntry> GetTasks(string status = "open")
    {
        var tasks = _tasks.GetAll();
        return status.ToLowerInvariant() switch
        {
            "open" => tasks.Where(task => task.CompletedAt is null).OrderBy(task => task.CreatedAt).ToArray(),
            "completed" => tasks.Where(task => task.CompletedAt is not null).OrderByDescending(task => task.CompletedAt).ToArray(),
            "all" => tasks.OrderBy(task => task.CreatedAt).ToArray(),
            _ => throw new ArgumentException("Status deve ser open, completed ou all.", nameof(status))
        };
    }

    public TodoTaskEntry? GetTask(string taskId) => _tasks.GetAll().FirstOrDefault(task => task.Id == taskId);

    public TodoTaskEntry Create(TodoTaskApiTaskInput input, string source = "APP", string? deviceName = null)
    {
        Validate(input);
        lock (_sync)
        {
            var created = _tasks.Create(input.Title.Trim(), input.Description, input.CreatedAt ?? _now(), input.ReminderIntervalMinutes,
                input.CategoryColor, input.Urls, input.Attachments);
            var task = created with
            {
                Checklist = input.Checklist?.ToList() ?? [],
                CompletedAt = input.CompletedAt,
                LastReminderAt = input.LastReminderAt,
                PausedAt = input.PausedAt,
                PauseReason = input.PauseReason,
                PausedBy = input.PausedBy,
                Tags = NormalizeTags(input.Tags),
                SolutionDescription = input.SolutionDescription ?? string.Empty,
                ScheduledReminderAt = input.ScheduledReminderAt,
                IsCriticalReminder = input.IsCriticalReminder,
                ScheduledReminderSentAt = input.ScheduledReminderSentAt,
                LinkedTaskIds = input.LinkedTaskIds?.Distinct(StringComparer.Ordinal).ToList(),
                IsRecurring = input.IsRecurring, RecurrenceInterval = input.RecurrenceInterval,
                RecurrenceUnit = input.RecurrenceUnit, RecurrenceWeekdays = input.RecurrenceWeekdays?.Distinct().ToList(),
                RecurrenceEndDate = input.RecurrenceEndDate,
                RecurringReminderTime = input.RecurringReminderTime,
                RecurringReminderWeekdays = input.RecurringReminderWeekdays?.Distinct().ToList(),
                RecurrenceSeriesId = input.IsRecurring ? input.RecurrenceSeriesId ?? created.Id : input.RecurrenceSeriesId
            };
            _tasks.SaveAll(_tasks.GetAll().Select(existing => existing.Id == task.Id ? task : existing));
            Record("criada", task, string.Empty, TaskSummary("Tarefa criada", task), source, deviceName);
            TasksChanged?.Invoke();
            return task;
        }
    }

    public TodoTaskEntry Import(TodoTaskEntry input, string source = "APP", string? deviceName = null)
    {
        if (string.IsNullOrWhiteSpace(input.Id) || input.Id.Length > 80)
            throw new ArgumentException("O identificador da tarefa transferida é inválido.", nameof(input));
        Validate(new TodoTaskApiTaskInput(input.Title, input.Description, input.ReminderIntervalMinutes, input.CategoryColor,
            input.Urls, input.Attachments, input.Checklist, Tags: input.Tags));
        lock (_sync)
        {
            var tasks = _tasks.GetAll().ToList();
            var existing = tasks.FirstOrDefault(task => task.Id == input.Id);
            if (existing is not null)
            {
                if (existing.Title != input.Title || existing.CreatedAt != input.CreatedAt)
                    throw new ArgumentException("Já existe uma tarefa com esse identificador e conteúdo diferente.", nameof(input));
                return existing;
            }

            var allocated = _tasks.Create(input.Title.Trim(), input.Description, input.CreatedAt, input.ReminderIntervalMinutes,
                input.CategoryColor, input.Urls, input.Attachments);
            var imported = allocated with
            {
                Id = input.Id,
                CompletedAt = input.CompletedAt,
                SkippedAt = input.SkippedAt,
                LastReminderAt = input.LastReminderAt,
                PausedAt = input.PausedAt,
                PauseReason = input.PauseReason,
                PausedBy = input.PausedBy,
                Checklist = input.Checklist?.ToList() ?? [], Tags = NormalizeTags(input.Tags),
                SolutionDescription = input.SolutionDescription ?? string.Empty,
                ScheduledReminderAt = input.ScheduledReminderAt,
                IsCriticalReminder = input.IsCriticalReminder,
                ScheduledReminderSentAt = input.ScheduledReminderSentAt,
                LinkedTaskIds = input.LinkedTaskIds?.Distinct(StringComparer.Ordinal).ToList(),
                IsRecurring = input.IsRecurring, RecurrenceInterval = input.RecurrenceInterval,
                RecurrenceUnit = input.RecurrenceUnit, RecurrenceWeekdays = input.RecurrenceWeekdays?.Distinct().ToList(),
                RecurrenceEndDate = input.RecurrenceEndDate,
                RecurringReminderTime = input.RecurringReminderTime,
                RecurringReminderWeekdays = input.RecurringReminderWeekdays?.Distinct().ToList(),
                RecurrenceSeriesId = input.RecurrenceSeriesId ?? (input.IsRecurring ? input.Id : null)
            };
            tasks.Add(imported);
            _tasks.SaveAll(tasks.Where(task => task.Id != allocated.Id));
            Record("importada", imported, string.Empty, TaskSummary("Tarefa importada", imported), source, deviceName);
            TasksChanged?.Invoke();
            return imported;
        }
    }

    public TodoTaskEntry? Update(string taskId, TodoTaskApiTaskInput input, string source = "APP", string? deviceName = null)
    {
        Validate(input);
        lock (_sync)
        {
            var tasks = _tasks.GetAll().ToList();
            var index = tasks.FindIndex(task => task.Id == taskId);
            if (index < 0) return null;
            var previous = tasks[index];
            var updated = previous with
            {
                Title = input.Title.Trim(), Description = input.Description,
                ReminderIntervalMinutes = input.ReminderIntervalMinutes,
                LastReminderAt = input.ReminderIntervalMinutes is null ? null
                    : previous.ReminderIntervalMinutes != input.ReminderIntervalMinutes ? _now() : previous.LastReminderAt,
                ScheduledReminderAt = input.ScheduledReminderSpecified ? input.ScheduledReminderAt : previous.ScheduledReminderAt,
                IsCriticalReminder = input.ScheduledReminderSpecified ? input.IsCriticalReminder : previous.IsCriticalReminder,
                ScheduledReminderSentAt = !input.ScheduledReminderSpecified || previous.ScheduledReminderAt == input.ScheduledReminderAt &&
                    previous.RecurringReminderTime == input.RecurringReminderTime &&
                    (previous.RecurringReminderWeekdays ?? []).SequenceEqual(input.RecurringReminderWeekdays ?? [])
                    ? previous.ScheduledReminderSentAt : null,
                LinkedTaskIds = input.LinkedTaskIds?.Distinct(StringComparer.Ordinal).ToList() ?? previous.LinkedTaskIds,
                CategoryColor = input.CategoryColor, Urls = input.Urls, Attachments = input.Attachments,
                Checklist = input.Checklist?.ToList() ?? [], Tags = input.Tags is null ? previous.Tags : NormalizeTags(input.Tags),
                SolutionDescription = input.SolutionDescription ?? previous.SolutionDescription,
                IsRecurring = input.IsRecurring, RecurrenceInterval = input.RecurrenceInterval,
                RecurrenceUnit = input.RecurrenceUnit, RecurrenceWeekdays = input.RecurrenceWeekdays?.Distinct().ToList(),
                RecurrenceEndDate = input.RecurrenceEndDate,
                RecurringReminderTime = input.RecurringReminderTime,
                RecurringReminderWeekdays = input.RecurringReminderWeekdays?.Distinct().ToList(),
                RecurrenceSeriesId = previous.RecurrenceSeriesId ?? (input.IsRecurring ? previous.Id : null)
            };
            if (EditableFieldsEqual(previous, updated)) return previous;
            tasks[index] = updated;
            var propagated = new List<(TodoTaskEntry Before, TodoTaskEntry After)>();
            if (!string.IsNullOrWhiteSpace(updated.RecurrenceSeriesId))
            {
                for (var futureIndex = 0; futureIndex < tasks.Count; futureIndex++)
                {
                    var future = tasks[futureIndex];
                    if (future.Id == updated.Id || future.CompletedAt is not null ||
                        !string.Equals(future.RecurrenceSeriesId, updated.RecurrenceSeriesId, StringComparison.Ordinal)) continue;
                    var next = future with
                    {
                        Title = updated.Title, Description = updated.Description,
                        ReminderIntervalMinutes = updated.ReminderIntervalMinutes, LastReminderAt = null,
                        CategoryColor = updated.CategoryColor, Urls = updated.Urls, Attachments = updated.Attachments,
                        Checklist = (updated.Checklist ?? []).Select(item => item with { IsCompleted = false }).ToList(),
                        Tags = (updated.Tags ?? []).ToList(), SolutionDescription = string.Empty,
                        ScheduledReminderAt = updated.ScheduledReminderAt, IsCriticalReminder = updated.IsCriticalReminder,
                        ScheduledReminderSentAt = null, IsRecurring = updated.IsRecurring,
                        RecurrenceInterval = updated.RecurrenceInterval, RecurrenceUnit = updated.RecurrenceUnit,
                        RecurrenceWeekdays = (updated.RecurrenceWeekdays ?? []).ToList(), RecurrenceEndDate = updated.RecurrenceEndDate,
                        RecurringReminderTime = updated.RecurringReminderTime,
                        RecurringReminderWeekdays = (updated.RecurringReminderWeekdays ?? []).ToList()
                    };
                    if (EditableFieldsEqual(future, next)) continue;
                    tasks[futureIndex] = next;
                    propagated.Add((future, next));
                }
            }
            _tasks.SaveAll(tasks);
            Record("editada", updated, TaskSummary("Antes", previous), DescribeTaskChanges(previous, updated), source, deviceName);
            foreach (var change in propagated)
                Record("atualizada pela recorrência", change.After, TaskSummary("Antes", change.Before),
                    DescribeTaskChanges(change.Before, change.After), source, deviceName);
            TasksChanged?.Invoke();
            return updated;
        }
    }

    public TodoTaskEntry? AddAttachments(string taskId, IReadOnlyList<string> attachments, string source = "APP", string? deviceName = null)
    {
        if (attachments is null || attachments.Count == 0 || attachments.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Informe ao menos um anexo válido.", nameof(attachments));

        lock (_sync)
        {
            var tasks = _tasks.GetAll().ToList();
            var index = tasks.FindIndex(task => task.Id == taskId);
            if (index < 0) return null;
            var previous = tasks[index];
            var existing = previous.Attachments.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var known = existing.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var added = attachments.Select(path => path.Trim()).Where(path => known.Add(path)).ToArray();
            if (added.Length == 0) return previous;

            var updated = previous with { Attachments = string.Join(Environment.NewLine, existing.Concat(added)) };
            tasks[index] = updated;
            _tasks.SaveAll(tasks);
            Record("anexos adicionados", updated, previous.Attachments, string.Join(Environment.NewLine, added), source, deviceName);
            TasksChanged?.Invoke();
            return updated;
        }
    }

    public TodoTaskEntry? SetChecklistStep(string taskId, int index, bool isCompleted, string source = "APP", string? deviceName = null, string? solutionDescription = null)
    {
        lock (_sync)
        {
            var tasks = _tasks.GetAll().ToList();
            var taskIndex = tasks.FindIndex(task => task.Id == taskId);
            if (taskIndex < 0) return null;
            var task = tasks[taskIndex];
            var checklist = task.Checklist?.ToList() ?? [];
            if (index < 0 || index >= checklist.Count) throw new ArgumentOutOfRangeException(nameof(index));
            if (checklist[index].IsCompleted == isCompleted) return task;
            checklist[index] = checklist[index] with { IsCompleted = isCompleted };
            var updated = task with { Checklist = checklist };
            tasks[taskIndex] = updated;
            var percent = TodoTaskChecklistWeightPolicy.CompletedPercent(checklist);
            var historyEvents = new List<(string Action, TodoTaskEntry Task, string After)>
            {
                ("checklist", updated, $"Etapa \"{checklist[index].Title}\" {(isCompleted ? "concluída" : "reaberta")} na tarefa {task.Title} — {percent:0.#}% concluído")
            };
            if (updated.CompletedAt is null && TodoTaskChecklistWeightPolicy.IsComplete(checklist))
            {
                if (updated.PausedAt is not null)
                {
                    historyEvents.Add(("destravada", updated, $"Tarefa destravada: {updated.Title}"));
                    updated = updated with { PausedAt = null, PauseReason = string.Empty, PausedBy = string.Empty };
                    tasks[taskIndex] = updated;
                }
                updated = updated with { CompletedAt = _now(), SolutionDescription = solutionDescription ?? string.Empty };
                tasks[taskIndex] = updated;
                historyEvents.Add(("concluída", updated, TaskSummary("Tarefa concluída", updated)));
            }
            _tasks.SaveAll(tasks);
            foreach (var entry in historyEvents) Record(entry.Action, entry.Task, string.Empty, entry.After, source, deviceName);
            if (updated.CompletedAt is not null && task.CompletedAt is null) CreateNextRecurringOccurrence(updated, source, deviceName);
            TasksChanged?.Invoke();
            return updated;
        }
    }

    public TodoTaskEntry? SetCompleted(string taskId, bool completed, string source = "APP", string? deviceName = null, string? solutionDescription = null)
    {
        lock (_sync)
        {
            var tasks = _tasks.GetAll().ToList();
            var index = tasks.FindIndex(task => task.Id == taskId);
            if (index < 0) return null;
            var task = tasks[index];
            if ((task.CompletedAt is not null) == completed) return task;
            if (completed && task.PausedAt is not null)
            {
                Record("destravada", task, string.Empty, $"Tarefa destravada: {task.Title}", source, deviceName);
                task = task with { PausedAt = null, PauseReason = string.Empty, PausedBy = string.Empty };
            }
            task = task with { CompletedAt = completed ? _now() : null, SkippedAt = null, SolutionDescription = completed ? solutionDescription ?? string.Empty : task.SolutionDescription };
            tasks[index] = task;
            _tasks.SaveAll(tasks);
            Record(completed ? "concluída" : "reaberta", task, string.Empty,
                TaskSummary(completed ? "Tarefa concluída" : "Tarefa reaberta", task), source, deviceName);
            if (completed) CreateNextRecurringOccurrence(task, source, deviceName);
            TasksChanged?.Invoke();
            return task;
        }
    }

    public TodoTaskEntry? SetSkipped(string taskId, string source = "APP", string? deviceName = null)
    {
        lock (_sync)
        {
            var tasks = _tasks.GetAll().ToList();
            var index = tasks.FindIndex(task => task.Id == taskId);
            if (index < 0) return null;
            var task = tasks[index];
            if (!task.IsRecurring) throw new InvalidOperationException("Somente ocorrências de tarefas recorrentes podem ser puladas.");
            if (task.CompletedAt is not null) return task;
            var skippedAt = _now();
            task = task with { CompletedAt = skippedAt, SkippedAt = skippedAt, PausedAt = null, PauseReason = string.Empty, PausedBy = string.Empty };
            tasks[index] = task;
            _tasks.SaveAll(tasks);
            Record("pulada", task, string.Empty, $"Ocorrência recorrente pulada: {task.Title}", source, deviceName);
            CreateNextRecurringOccurrence(task, source, deviceName);
            TasksChanged?.Invoke();
            return task;
        }
    }

    public TodoTaskEntry? Pause(string taskId, string reason, string responsible, string source = "APP", string? deviceName = null)
    {
        if (reason is null || responsible is null || reason.Length > 1000 || responsible.Length > 200)
            throw new ArgumentException("Motivo ou responsável excede o tamanho permitido.");
        lock (_sync)
        {
            var tasks = _tasks.GetAll().ToList();
            var index = tasks.FindIndex(task => task.Id == taskId);
            if (index < 0) return null;
            var task = tasks[index];
            if (task.CompletedAt is not null) throw new InvalidOperationException("Uma tarefa concluída não pode ser pausada.");
            if (task.PausedAt is not null) return task;
            task = task with { PausedAt = _now(), PauseReason = reason.Trim(), PausedBy = responsible.Trim() };
            tasks[index] = task;
            _tasks.SaveAll(tasks);
            var details = string.Join(" - ", new[]
            {
                string.IsNullOrWhiteSpace(task.PausedBy) ? null : $"Responsável: {task.PausedBy}",
                string.IsNullOrWhiteSpace(task.PauseReason) ? null : $"Motivo: {task.PauseReason}"
            }.Where(value => value is not null));
            Record("pausada", task, string.Empty, TaskSummary("Tarefa pausada", task) + (details.Length == 0 ? string.Empty : $" - {details}"), source, deviceName);
            TasksChanged?.Invoke();
            return task;
        }
    }

    public TodoTaskEntry? Unpause(string taskId, string source = "APP", string? deviceName = null)
    {
        lock (_sync)
        {
            var tasks = _tasks.GetAll().ToList();
            var index = tasks.FindIndex(task => task.Id == taskId);
            if (index < 0) return null;
            var task = tasks[index];
            if (task.PausedAt is null) return task;
            var pausedBy = task.PausedBy;
            task = task with { PausedAt = null, PauseReason = string.Empty, PausedBy = string.Empty, LastReminderAt = _now() };
            tasks[index] = task;
            _tasks.SaveAll(tasks);
            Record("destravada", task, string.Empty, $"Tarefa destravada por {pausedBy}: {task.Title}", source, deviceName);
            TasksChanged?.Invoke();
            return task;
        }
    }

    public TodoTaskEntry? Delete(string taskId, string source = "APP", string? deviceName = null)
    {
        lock (_sync)
        {
            var tasks = _tasks.GetAll().ToList();
            var index = tasks.FindIndex(task => task.Id == taskId);
            if (index < 0) return null;
            var task = tasks[index];
            tasks.RemoveAt(index);
            tasks = tasks.Select(candidate => candidate.LinkedTaskIds?.Contains(taskId, StringComparer.Ordinal) == true
                ? candidate with { LinkedTaskIds = candidate.LinkedTaskIds.Where(id => id != taskId).ToList() }
                : candidate).ToList();
            _tasks.SaveAll(tasks);
            Record("excluída", task, TaskSummary("Antes da exclusão", task), string.Empty, source, deviceName);
            TasksChanged?.Invoke();
            return task;
        }
    }

    public TodoTaskApiPage<ConversionHistoryEntry> GetTaskHistory(string query, int page, int pageSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(page);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageSize);
        var total = _history.CountTaskSearch(query);
        return new TodoTaskApiPage<ConversionHistoryEntry>(_history.SearchTaskPage(query, pageSize, page), total, page, pageSize);
    }

    public TodoTaskApiPage<ConversionHistoryEntry>? GetTaskHistoryForTask(string taskId, int page, int pageSize, bool includeRecurrence = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(page);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageSize);
        var task = GetTask(taskId);
        if (task is null) return null;
        if (includeRecurrence && (task.IsRecurring || !string.IsNullOrWhiteSpace(task.RecurrenceSeriesId)))
        {
            var seriesId = task.RecurrenceSeriesId ?? task.Id;
            var ids = _tasks.GetAll().Where(candidate => candidate.Id == task.Id ||
                string.Equals(candidate.RecurrenceSeriesId, seriesId, StringComparison.Ordinal)).Select(candidate => candidate.Id);
            var seriesEntries = _history.GetTaskHistoryForTasks(ids);
            return new TodoTaskApiPage<ConversionHistoryEntry>(seriesEntries.Skip(checked(page * pageSize)).Take(pageSize).ToArray(), seriesEntries.Count, page, pageSize);
        }
        var total = _history.CountTaskHistory(task.Id, task.Title, null);
        return new TodoTaskApiPage<ConversionHistoryEntry>(_history.GetTaskHistory(task.Id, task.Title, null, pageSize, page), total, page, pageSize);
    }

    private void Record(string action, TodoTaskEntry task, string before, string after, string source, string? deviceName)
    {
        var normalizedSource = string.Equals(source, "JMDroid", StringComparison.OrdinalIgnoreCase) ? "JMDroid" : "APP";
        _history.Add($"Tarefa {action} — {task.Title}", before, after, origin: normalizedSource,
            sourceDeviceName: normalizedSource == "JMDroid" ? deviceName : null, taskId: task.Id);
    }

    private void CreateNextRecurringOccurrence(TodoTaskEntry completedTask, string source, string? deviceName)
    {
        if (!completedTask.IsRecurring) return;
        var nextDate = TodoTaskRecurrencePolicy.GetNextOccurrence(completedTask.CreatedAt.ToLocalTime().Date,
            completedTask.RecurrenceInterval, completedTask.RecurrenceUnit, completedTask.RecurrenceWeekdays,
            completedTask.RecurrenceEndDate?.ToLocalTime().Date);
        if (nextDate is not { } date) return;
        var nextAt = new DateTimeOffset(date, TimeZoneInfo.Local.GetUtcOffset(date));
        var next = _tasks.Create(completedTask.Title, completedTask.Description, nextAt,
            completedTask.ReminderIntervalMinutes, completedTask.CategoryColor, completedTask.Urls, completedTask.Attachments) with
        {
            Checklist = (completedTask.Checklist ?? []).Select(item => item with { IsCompleted = false }).ToList(),
            Tags = (completedTask.Tags ?? []).ToList(), IsRecurring = true,
            IsCriticalReminder = completedTask.IsCriticalReminder,
            RecurrenceInterval = completedTask.RecurrenceInterval, RecurrenceUnit = completedTask.RecurrenceUnit,
            RecurrenceWeekdays = (completedTask.RecurrenceWeekdays ?? []).ToList(), RecurrenceEndDate = completedTask.RecurrenceEndDate,
            RecurringReminderTime = completedTask.RecurringReminderTime,
            RecurringReminderWeekdays = (completedTask.RecurringReminderWeekdays ?? []).ToList(),
            RecurrenceSeriesId = completedTask.RecurrenceSeriesId ?? completedTask.Id,
            LinkedTaskIds = []
        };
        _tasks.SaveAll(_tasks.GetAll().Where(task => task.Id != next.Id).Append(next));
        Record("criada", next, string.Empty, $"Próxima ocorrência recorrente agendada para {date:dd/MM/yyyy}: {next.Title}", source, deviceName);
    }

    private static string TaskSummary(string prefix, TodoTaskEntry task)
        => $"{prefix}: {task.Title}" + (string.IsNullOrWhiteSpace(task.Description) ? string.Empty : $" — {task.Description}")
            + (string.IsNullOrWhiteSpace(task.SolutionDescription) ? string.Empty : $" · Solução: {task.SolutionDescription}");

    private static bool EditableFieldsEqual(TodoTaskEntry left, TodoTaskEntry right)
        => left.Title == right.Title && left.Description == right.Description &&
           left.ReminderIntervalMinutes == right.ReminderIntervalMinutes && left.CategoryColor == right.CategoryColor &&
           left.ScheduledReminderAt == right.ScheduledReminderAt && left.IsCriticalReminder == right.IsCriticalReminder &&
           left.Urls == right.Urls && left.Attachments == right.Attachments &&
           (left.Tags ?? []).SequenceEqual(right.Tags ?? [], StringComparer.OrdinalIgnoreCase) &&
           (left.LinkedTaskIds ?? []).SequenceEqual(right.LinkedTaskIds ?? [], StringComparer.Ordinal) &&
           (left.Checklist ?? []).SequenceEqual(right.Checklist ?? []) && left.IsRecurring == right.IsRecurring &&
           left.RecurrenceInterval == right.RecurrenceInterval && left.RecurrenceUnit == right.RecurrenceUnit &&
           (left.RecurrenceWeekdays ?? []).SequenceEqual(right.RecurrenceWeekdays ?? []) && left.RecurrenceEndDate?.Date == right.RecurrenceEndDate?.Date &&
           left.RecurringReminderTime == right.RecurringReminderTime && (left.RecurringReminderWeekdays ?? []).SequenceEqual(right.RecurringReminderWeekdays ?? []);

    private static string DescribeTaskChanges(TodoTaskEntry before, TodoTaskEntry after)
    {
        var changes = new List<string>();
        if (before.Title != after.Title) changes.Add($"Título alterado para: {after.Title}");
        if (before.Description != after.Description) changes.Add("Descrição alterada");
        if (before.CategoryColor != after.CategoryColor) changes.Add($"Prioridade alterada para {after.CategoryColor}");
        if (before.ReminderIntervalMinutes != after.ReminderIntervalMinutes)
            changes.Add(after.ReminderIntervalMinutes is { } interval ? $"Lembrete alterado para cada {interval} minutos" : "Lembrete desativado");
        if (before.ScheduledReminderAt != after.ScheduledReminderAt)
            changes.Add(after.ScheduledReminderAt is { } scheduled ? $"Lembrete agendado para {scheduled.LocalDateTime:g}" : "Lembrete agendado removido");
        if (before.IsCriticalReminder != after.IsCriticalReminder)
            changes.Add(after.IsCriticalReminder ? "Lembrete máximo ativado" : "Lembrete máximo desativado");
        if (before.RecurringReminderTime != after.RecurringReminderTime || !(before.RecurringReminderWeekdays ?? []).SequenceEqual(after.RecurringReminderWeekdays ?? []))
            changes.Add(after.RecurringReminderTime is { } reminderTime ? $"Lembrete recorrente às {reminderTime}" : "Horário do lembrete recorrente removido");
        if (before.IsRecurring != after.IsRecurring || before.RecurrenceInterval != after.RecurrenceInterval || before.RecurrenceUnit != after.RecurrenceUnit ||
            !(before.RecurrenceWeekdays ?? []).SequenceEqual(after.RecurrenceWeekdays ?? []) || before.RecurrenceEndDate?.Date != after.RecurrenceEndDate?.Date)
            changes.Add(after.IsRecurring
                ? $"Recorrência configurada a cada {after.RecurrenceInterval} {after.RecurrenceUnit}(s)" + (after.RecurrenceEndDate is { } end ? $", até {end:dd/MM/yyyy}" : string.Empty)
                : "Recorrência desativada");
        changes.AddRange(DescribeLineChanges(before.Attachments, after.Attachments, "anexo"));
        changes.AddRange(DescribeLineChanges(before.Urls, after.Urls, "URL"));

        var beforeByTitle = (before.Checklist ?? []).GroupBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last(), StringComparer.CurrentCultureIgnoreCase);
        var afterByTitle = (after.Checklist ?? []).GroupBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last(), StringComparer.CurrentCultureIgnoreCase);
        changes.AddRange((after.Checklist ?? []).Where(item => !beforeByTitle.ContainsKey(item.Title)).Select(item => $"Etapa adicionada: {item.Title}"));
        changes.AddRange((before.Checklist ?? []).Where(item => !afterByTitle.ContainsKey(item.Title)).Select(item => $"Etapa removida: {item.Title}"));
        foreach (var item in after.Checklist ?? [])
        {
            if (!beforeByTitle.TryGetValue(item.Title, out var previous)) continue;
            if (previous.Weight != item.Weight) changes.Add($"Peso da etapa \"{item.Title}\" alterado para {item.Weight:0.#}%");
            if (previous.IsCompleted != item.IsCompleted) changes.Add($"Etapa \"{item.Title}\" {(item.IsCompleted ? "concluída" : "reaberta")}");
        }
        return changes.Count == 0 ? "Nenhuma alteração registrada" : string.Join(Environment.NewLine, changes);
    }

    private static IEnumerable<string> DescribeLineChanges(string before, string after, string itemType)
    {
        var oldItems = before.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Select(item => item.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var newItems = after.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Select(item => item.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return newItems.Except(oldItems).Select(item => $"Adicionado {itemType} {item}")
            .Concat(oldItems.Except(newItems).Select(item => $"Removido {itemType} {item}"));
    }

    private static void Validate(TodoTaskApiTaskInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Title) || input.Title.Trim().Length > 300)
            throw new ArgumentException("O título é obrigatório e deve ter até 300 caracteres.", nameof(input));
        if (input.Description is null || input.CategoryColor is null || input.Urls is null || input.Attachments is null ||
            input.Description.Length > 100_000 || input.Urls.Length > 20_000 || input.Attachments.Length > 20_000)
            throw new ArgumentException("Um dos campos excede o tamanho permitido.", nameof(input));
        if (string.IsNullOrWhiteSpace(input.CategoryColor) || input.CategoryColor.Length > 40)
            throw new ArgumentException("Informe uma prioridade válida.", nameof(input));
        if (input.ReminderIntervalMinutes is <= 0 or > 10080)
            throw new ArgumentException("O intervalo do lembrete deve estar entre 1 e 10080 minutos.", nameof(input));
        if (input.IsCriticalReminder && input.ScheduledReminderAt is null && !input.IsRecurring)
            throw new ArgumentException("A notificação máxima exige data e horário agendados, exceto em tarefas recorrentes.", nameof(input));
        if (input.IsCriticalReminder && input.IsRecurring)
        {
            if (!TimeSpan.TryParseExact(input.RecurringReminderTime, ["h\\:mm", "hh\\:mm"], System.Globalization.CultureInfo.InvariantCulture, out var recurringTime) ||
                recurringTime < TimeSpan.Zero || recurringTime >= TimeSpan.FromDays(1))
                throw new ArgumentException("A notificação máxima recorrente exige um horário válido entre 00:00 e 23:59.", nameof(input));
        }
        if (input.IsRecurring && (input.RecurrenceInterval is < 1 or > 365 || input.RecurrenceUnit is not ("day" or "week" or "month")))
            throw new ArgumentException("A recorrência deve usar um intervalo de 1 a 365 dias, semanas ou meses.", nameof(input));
        var tags = input.Tags ?? [];
        if (tags.Count > 20 || tags.Any(tag => string.IsNullOrWhiteSpace(tag) || tag.Trim().Length > 40))
            throw new ArgumentException("Informe até 20 tags com no máximo 40 caracteres cada.", nameof(input));
        var checklist = input.Checklist ?? [];
        if (checklist.Count > 100 || checklist.Any(item => item is null || string.IsNullOrWhiteSpace(item.Title) || item.Title.Length > 300 || item.Weight is < 0 or > 100) || checklist.Sum(item => item.Weight) > 100)
            throw new ArgumentException("A lista de etapas deve conter até 100 itens, com título e pesos cuja soma não ultrapasse 100%.", nameof(input));
    }

    private static List<string> NormalizeTags(IEnumerable<string>? tags) => (tags ?? [])
        .Where(tag => !string.IsNullOrWhiteSpace(tag)).Select(tag => tag.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToList();
}
