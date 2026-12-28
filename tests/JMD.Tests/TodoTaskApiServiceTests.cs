using JMD.Core;
using Xunit;

namespace JMD.Tests;

public sealed class TodoTaskApiServiceTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"jmd-todo-api-{Guid.NewGuid():N}");
    private readonly TodoTaskStore _tasks;
    private readonly ConversionHistoryStore _history;
    private readonly TodoTaskApiService _service;

    public TodoTaskApiServiceTests()
    {
        Directory.CreateDirectory(_directory);
        _tasks = new TodoTaskStore(Path.Combine(_directory, "tasks.db"));
        _history = new ConversionHistoryStore(Path.Combine(_directory, "history.db"));
        _service = new TodoTaskApiService(_tasks, _history, () => DateTimeOffset.Parse("2026-11-16T12:00:00Z"));
    }

    [Fact]
    public void Create_and_list_tasks_preserve_panel_fields_and_filter_by_status()
    {
        var created = _service.Create(new TodoTaskApiTaskInput(
            "Preparar release", "Revisar build", 30, "Laranja", "https://example.com", "C:\\arquivo.txt",
            [new TodoTaskChecklistEntry("Compilar", 100)]), "JMDroid", "Celular da sala");

        Assert.Equal("Preparar release", created.Title);
        Assert.Equal(created.Id, Assert.Single(_service.GetTasks("open")).Id);
        Assert.Empty(_service.GetTasks("completed"));
        var history = Assert.Single(_service.GetTaskHistory("", 0, 20).Items);
        Assert.Equal("JMDroid", history.Source);
        Assert.Equal("Celular da sala", history.SourceDeviceName);
        Assert.Contains("criada", history.CommandName);
    }

    [Fact]
    public void Remote_api_preserves_recurring_critical_reminder_and_creates_next_occurrence()
    {
        var input = new TodoTaskApiTaskInput("Revisar backup", Checklist:
            [new TodoTaskChecklistEntry("Conferir logs", 100)], CreatedAt: DateTimeOffset.Parse("2026-11-16T12:00:00Z"),
            IsCriticalReminder: true, ScheduledReminderSpecified: true, IsRecurring: true, RecurrenceInterval: 1,
            RecurrenceUnit: "day", RecurrenceWeekdays: [DayOfWeek.Tuesday, DayOfWeek.Thursday],
            RecurrenceEndDate: DateTimeOffset.Parse("2026-11-30T00:00:00Z"), RecurringReminderTime: "11:00",
            RecurringReminderWeekdays: [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday]);
        var jsonOptions = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
        var receivedByOtherJmd = System.Text.Json.JsonSerializer.Deserialize<TodoTaskApiTaskInput>(
            System.Text.Json.JsonSerializer.Serialize(input, jsonOptions), jsonOptions)!;

        var created = _service.Create(receivedByOtherJmd, "JMD Desktop", "Outro JMD");
        Assert.True(created.IsRecurring);
        Assert.True(created.IsCriticalReminder);
        Assert.Null(created.ScheduledReminderAt);
        Assert.Equal([DayOfWeek.Tuesday, DayOfWeek.Thursday], created.RecurrenceWeekdays);
        Assert.Equal(created.Id, created.RecurrenceSeriesId);
        Assert.Equal("11:00", created.RecurringReminderTime);
        Assert.Equal([DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday], created.RecurringReminderWeekdays);

        _service.SetCompleted(created.Id, true, "JMD Desktop", "Outro JMD");

        var next = Assert.Single(_service.GetTasks("open"));
        Assert.NotEqual(created.Id, next.Id);
        Assert.True(next.IsRecurring);
        Assert.True(next.IsCriticalReminder);
        Assert.Null(next.ScheduledReminderAt);
        Assert.Equal("11:00", next.RecurringReminderTime);
        Assert.Equal([DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday], next.RecurringReminderWeekdays);
        Assert.Equal(created.RecurrenceSeriesId, next.RecurrenceSeriesId);
        Assert.All(next.Checklist!, item => Assert.False(item.IsCompleted));
    }

    [Fact]
    public void Editing_recurring_occurrence_updates_only_pending_future_occurrences()
    {
        var created = _service.Create(new TodoTaskApiTaskInput("Revisar backup", CreatedAt: DateTimeOffset.Parse("2026-11-16T12:00:00Z"),
            IsRecurring: true, RecurrenceInterval: 1, RecurrenceUnit: "day"));
        _service.SetCompleted(created.Id, true);
        var current = Assert.Single(_service.GetTasks("open"));
        var later = current with { Id = "later-occurrence", CreatedAt = current.CreatedAt.AddDays(1), TaskNumber = current.TaskNumber + 1 };
        _tasks.SaveAll(_tasks.GetAll().Append(later));

        _service.Update(current.Id, new TodoTaskApiTaskInput("Revisar backup atualizado", "Novo procedimento",
            IsRecurring: true, RecurrenceInterval: 2, RecurrenceUnit: "day",
            RecurrenceEndDate: DateTimeOffset.Parse("2026-12-31T00:00:00Z")));

        var completedHistory = _service.GetTask(created.Id)!;
        var updatedFuture = _service.GetTask(later.Id)!;
        Assert.Equal("Revisar backup", completedHistory.Title);
        Assert.NotNull(completedHistory.CompletedAt);
        Assert.Equal("Revisar backup atualizado", updatedFuture.Title);
        Assert.Equal("Novo procedimento", updatedFuture.Description);
        Assert.Equal(2, updatedFuture.RecurrenceInterval);
        Assert.Equal(DateTimeOffset.Parse("2026-12-31T00:00:00Z"), updatedFuture.RecurrenceEndDate);
        Assert.Null(updatedFuture.CompletedAt);
    }

    [Fact]
    public void Solution_description_is_optional_and_returned_by_task_queries()
    {
        var task = _service.Create(new TodoTaskApiTaskInput("Resolver", Description: "Falha no cadastro"));
        _service.SetCompleted(task.Id, true, solutionDescription: "Corrigi a validação do cadastro.");

        Assert.Equal(string.Empty, task.SolutionDescription);
        var listed = Assert.Single(_service.GetTasks("completed"));
        Assert.Equal("Corrigi a validação do cadastro.", listed.SolutionDescription);
        Assert.Equal(listed.SolutionDescription, _service.GetTask(task.Id)!.SolutionDescription);

        var json = System.Text.Json.JsonSerializer.Serialize(listed, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        using var document = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal("Corrigi a validação do cadastro.", document.RootElement.GetProperty("solutionDescription").GetString());
    }

    [Fact]
    public void Task_history_query_uses_task_id_to_keep_duplicate_titles_separate_and_is_chronological()
    {
        var first = _service.Create(new TodoTaskApiTaskInput("Revisar cadastro"));
        var second = _service.Create(new TodoTaskApiTaskInput("Revisar cadastro"));
        _service.SetCompleted(first.Id, true);

        var firstHistory = _service.GetTaskHistoryForTask(first.Id, 0, 100)!;
        var secondHistory = _service.GetTaskHistoryForTask(second.Id, 0, 100)!;

        Assert.Equal(2, firstHistory.TotalCount);
        Assert.Equal(["criada", "concluída"], firstHistory.Items.Select(entry => entry.CommandName.Split(' ')[1]).ToArray());
        Assert.All(firstHistory.Items, entry => Assert.Equal(first.Id, entry.TaskId));
        Assert.All(secondHistory.Items, entry => Assert.Equal(second.Id, entry.TaskId));
        Assert.Single(secondHistory.Items);
    }

    [Fact]
    public void Update_task_and_checklist_step_are_persisted_and_record_device_origin()
    {
        var task = _service.Create(new TodoTaskApiTaskInput("Título", Checklist:
            [new TodoTaskChecklistEntry("Etapa 1", 40), new TodoTaskChecklistEntry("Etapa 2", 60)]));
        var updated = _service.Update(task.Id, new TodoTaskApiTaskInput("Novo título", "Descrição", 15, "Vermelho", Checklist:
            [new TodoTaskChecklistEntry("Etapa 1", 40), new TodoTaskChecklistEntry("Etapa 2", 60)]), "JMDroid", "Pixel 9");

        Assert.Equal("Novo título", updated!.Title);
        Assert.Equal("Descrição", updated.Description);
        var marked = _service.SetChecklistStep(task.Id, 0, true, "Jmdroid", "Pixel 9");
        Assert.True(marked!.Checklist![0].IsCompleted);
        Assert.Null(marked.CompletedAt);
        var latest = _service.GetTaskHistory("", 0, 20).Items;
        Assert.Equal("JMDroid", latest[0].Source);
        Assert.Equal("Pixel 9", latest[0].SourceDeviceName);
        Assert.Contains("Etapa 1", latest[0].AfterValue);
    }

    [Fact]
    public void Scheduled_reminder_can_be_updated_or_cleared_and_older_clients_preserve_it()
    {
        var reminderAt = DateTimeOffset.Parse("2026-11-17T09:30:00-03:00");
        var task = _service.Create(new TodoTaskApiTaskInput("Tarefa crítica", ScheduledReminderAt: reminderAt,
            IsCriticalReminder: true, ScheduledReminderSpecified: true));

        Assert.Equal(reminderAt, task.ScheduledReminderAt);
        Assert.True(task.IsCriticalReminder);

        var changed = _service.Update(task.Id, new TodoTaskApiTaskInput("Título atualizado"));
        Assert.Equal(reminderAt, changed!.ScheduledReminderAt);
        Assert.True(changed.IsCriticalReminder);

        var cleared = _service.Update(task.Id, new TodoTaskApiTaskInput("Título atualizado", ScheduledReminderSpecified: true));
        Assert.Null(cleared!.ScheduledReminderAt);
        Assert.False(cleared.IsCriticalReminder);
    }

    [Fact]
    public void Linked_tasks_are_created_and_updated_without_duplicate_ids()
    {
        var task = _service.Create(new TodoTaskApiTaskInput("Tarefa A", LinkedTaskIds: ["task-b", "task-b"]));
        Assert.Equal(["task-b"], task.LinkedTaskIds);

        var updated = _service.Update(task.Id, new TodoTaskApiTaskInput("Tarefa A", LinkedTaskIds: ["task-c"]));
        Assert.Equal(["task-c"], updated!.LinkedTaskIds);
    }

    [Fact]
    public void Deleting_task_removes_incoming_task_links()
    {
        var linked = _service.Create(new TodoTaskApiTaskInput("Tarefa vinculada"));
        var source = _service.Create(new TodoTaskApiTaskInput("Tarefa de origem", LinkedTaskIds: [linked.Id]));

        _service.Delete(linked.Id);

        Assert.Empty(_service.GetTask(source.Id)!.LinkedTaskIds ?? []);
    }

    [Fact]
    public void Add_attachments_to_existing_task_preserves_previous_files_and_records_device_origin()
    {
        var task = _service.Create(new TodoTaskApiTaskInput("Com comprovantes", Attachments: "C:\\old.pdf"));

        var updated = _service.AddAttachments(task.Id, ["C:\\new.pdf", "C:\\image.jpg"], "JMDroid", "Galaxy S24");

        Assert.Equal(["C:\\old.pdf", "C:\\new.pdf", "C:\\image.jpg"], updated!.Attachments.Split(Environment.NewLine));
        var history = _service.GetTaskHistory("", 0, 10).Items;
        Assert.Equal("JMDroid", history[0].Source);
        Assert.Equal("Galaxy S24", history[0].SourceDeviceName);
        Assert.Contains("C:\\new.pdf", history[0].AfterValue);
        Assert.Null(_service.AddAttachments("missing", ["C:\\missing.pdf"]));
    }

    [Fact]
    public void Completing_all_checklist_weight_completes_task_and_history_shows_app_origin_by_default()
    {
        var task = _service.Create(new TodoTaskApiTaskInput("Finalizar", Checklist:
            [new TodoTaskChecklistEntry("Tudo", 100)]));

        var completed = _service.SetChecklistStep(task.Id, 0, true);

        Assert.NotNull(completed!.CompletedAt);
        Assert.Empty(_service.GetTasks("open"));
        Assert.Single(_service.GetTasks("completed"));
        Assert.All(_service.GetTaskHistory("", 0, 20).Items, item => Assert.Equal("APP", item.Source));
    }

    [Fact]
    public void Task_lifecycle_supports_pause_reopen_and_delete()
    {
        var task = _service.Create(new TodoTaskApiTaskInput("Aguardando"));
        var paused = _service.Pause(task.Id, "Aprovação", "Ana", "JMDroid", "Galaxy");
        Assert.Equal("Aprovação", paused!.PauseReason);
        Assert.Equal("Ana", paused.PausedBy);
        Assert.Null(_service.Unpause(task.Id)!.PausedAt);
        Assert.NotNull(_service.SetCompleted(task.Id, true)!.CompletedAt);
        Assert.Null(_service.SetCompleted(task.Id, false)!.CompletedAt);
        Assert.NotNull(_service.Delete(task.Id));
        Assert.Empty(_service.GetTasks("all"));
    }

    [Fact]
    public void Missing_task_ids_and_invalid_checklist_positions_are_handled()
    {
        Assert.Null(_service.GetTask("missing"));
        Assert.Null(_service.Update("missing", new TodoTaskApiTaskInput("Valid")));
        Assert.Null(_service.SetCompleted("missing", true));
        Assert.Null(_service.Pause("missing", "", ""));
        Assert.Null(_service.Unpause("missing"));
        Assert.Null(_service.Delete("missing"));
        Assert.Throws<ArgumentException>(() => _service.GetTasks("paused"));

        var task = _service.Create(new TodoTaskApiTaskInput("Sem etapas"));
        Assert.Throws<ArgumentOutOfRangeException>(() => _service.SetChecklistStep(task.Id, 0, true));
    }

    [Fact]
    public void Task_history_search_and_paging_return_only_task_events_with_origin()
    {
        _service.Create(new TodoTaskApiTaskInput("Encontrar contrato"), "JMDroid", "Moto G");
        _history.Add("Executar comando", "entrada", "saída");
        _service.Create(new TodoTaskApiTaskInput("Outra tarefa"));

        var page = _service.GetTaskHistory("contrato", 0, 1);

        Assert.Equal(1, page.TotalCount);
        var item = Assert.Single(page.Items);
        Assert.Equal("JMDroid", item.Source);
        Assert.Equal("Moto G", item.SourceDeviceName);
        Assert.Empty(_service.GetTaskHistory("inexistente", 0, 10).Items);
    }

    [Fact]
    public void Invalid_task_input_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => _service.Create(new TodoTaskApiTaskInput("  ")));
        Assert.Throws<ArgumentException>(() => _service.Create(new TodoTaskApiTaskInput("Invalid checklist", Checklist:
            [new TodoTaskChecklistEntry("One", 60), new TodoTaskChecklistEntry("Two", 60)])));
        Assert.Throws<ArgumentOutOfRangeException>(() => _service.GetTaskHistory("", 0, 0));
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        SqliteTestCleanup.ClearPools(Path.Combine(_directory, "tasks.db"), Path.Combine(_directory, "history.db"));
        try { Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
