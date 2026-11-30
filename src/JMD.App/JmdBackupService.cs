using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using JMD.Core;
using Microsoft.Data.Sqlite;

namespace JMD.App;

internal enum BackupRestoreMode { Replace, Merge }

internal sealed record BackupRestoreResult(int AddedTasks, int AddedHistoryEntries, int AddedCommandSettings);

internal static class JmdBackupService
{
    private const int FormatVersion = 1;
    private const string SettingsEntry = "settings.json";
    private const string HistoryEntry = "history.db";
    private const string TasksEntry = "tasks.db";
    private const string AttachmentsPrefix = "TaskAttachments/";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string DefaultBackupDirectory(string appDataDirectory)
        => Path.Combine(appDataDirectory, "backups");

    public static string CreateBackup(string appDataDirectory, string backupDirectory, int retentionCount, SettingsStore settingsStore,
        string? preserveFile = null)
    {
        if (!File.Exists(settingsStore.FilePath)) settingsStore.Save(new UserSettings());
        Directory.CreateDirectory(backupDirectory);
        var workDirectory = Path.Combine(Path.GetTempPath(), $"jmd-backup-{Guid.NewGuid():N}");
        Directory.CreateDirectory(workDirectory);
        var now = DateTimeOffset.UtcNow;
        var fileName = $"JMD-backup-{now:yyyyMMdd-HHmmss-fff}.jmdbackup";
        var finalPath = Path.Combine(backupDirectory, fileName);
        var tempArchivePath = finalPath + ".partial";
        try
        {
            var historyPath = Path.Combine(appDataDirectory, HistoryEntry);
            var tasksPath = Path.Combine(appDataDirectory, TasksEntry);
            var stagedHistory = Path.Combine(workDirectory, HistoryEntry);
            var stagedTasks = Path.Combine(workDirectory, TasksEntry);
            SnapshotDatabase(historyPath, stagedHistory);
            SnapshotDatabase(tasksPath, stagedTasks);

            using (var stream = new FileStream(tempArchivePath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                WriteEntry(archive, "manifest.json", JsonSerializer.SerializeToUtf8Bytes(new BackupManifest(
                    FormatVersion, now, Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown")));
                WriteEntry(archive, SettingsEntry, settingsStore.ReadAllBytes());
                archive.CreateEntryFromFile(stagedHistory, HistoryEntry, CompressionLevel.Optimal);
                archive.CreateEntryFromFile(stagedTasks, TasksEntry, CompressionLevel.Optimal);
                var attachmentsDirectory = Path.Combine(appDataDirectory, "TaskAttachments");
                if (Directory.Exists(attachmentsDirectory))
                {
                    foreach (var file in Directory.EnumerateFiles(attachmentsDirectory, "*", SearchOption.AllDirectories))
                    {
                        var relative = Path.GetRelativePath(attachmentsDirectory, file).Replace('\\', '/');
                        archive.CreateEntryFromFile(file, AttachmentsPrefix + relative, CompressionLevel.Optimal);
                    }
                }
            }
            File.Move(tempArchivePath, finalPath);
            PruneBackups(backupDirectory, Math.Clamp(retentionCount, 1, 100), preserveFile);
            return finalPath;
        }
        catch
        {
            if (File.Exists(tempArchivePath)) File.Delete(tempArchivePath);
            throw;
        }
        finally
        {
            try { Directory.Delete(workDirectory, recursive: true); } catch (IOException) { }
        }
    }

    public static BackupRestoreResult Restore(string archivePath, string appDataDirectory, SettingsStore settingsStore,
        UserSettings currentSettings, TodoTaskStore currentTaskStore, ConversionHistoryStore currentHistoryStore,
        BackupRestoreMode mode)
    {
        var stagingDirectory = Path.Combine(Path.GetTempPath(), $"jmd-restore-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingDirectory);
        try
        {
            ExtractAndValidate(archivePath, stagingDirectory);
            var incomingSettings = JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(Path.Combine(stagingDirectory, SettingsEntry)))
                ?? throw new InvalidDataException("O backup não contém configurações válidas.");
            var taskDatabase = Path.Combine(stagingDirectory, TasksEntry);
            var historyDatabase = Path.Combine(stagingDirectory, HistoryEntry);
            var incomingTaskStore = new TodoTaskStore(taskDatabase);
            var currentTasks = currentTaskStore.GetAll();
            var incomingTasks = incomingTaskStore.GetAll();
            int addedTasks;
            int addedHistory;
            int addedSettings;

            if (mode == BackupRestoreMode.Replace)
            {
                ReplaceDatabase(historyDatabase, Path.Combine(appDataDirectory, HistoryEntry));
                ReplaceDatabase(taskDatabase, Path.Combine(appDataDirectory, TasksEntry));
                ReplaceAttachments(stagingDirectory, appDataDirectory);
                ReplaceSettings(currentSettings, incomingSettings);
                addedTasks = incomingTasks.Count;
                addedHistory = -1;
                addedSettings = -1;
            }
            else
            {
                var knownTaskIds = currentTasks.Select(task => task.Id).ToHashSet(StringComparer.Ordinal);
                var mergedTasks = currentTasks.Concat(incomingTasks.Where(task => knownTaskIds.Add(task.Id))).ToList();
                addedTasks = mergedTasks.Count - currentTasks.Count;
                if (addedTasks > 0) currentTaskStore.SaveAll(mergedTasks);
                addedHistory = currentHistoryStore.MergeFromDatabase(historyDatabase);
                addedSettings = MergeCommandSettings(currentSettings, incomingSettings);
                MergeAttachments(stagingDirectory, appDataDirectory);
            }

            settingsStore.Save(currentSettings);
            return new BackupRestoreResult(addedTasks, addedHistory, addedSettings);
        }
        finally
        {
            try { Directory.Delete(stagingDirectory, recursive: true); } catch (IOException) { }
        }
    }

    private static void SnapshotDatabase(string sourcePath, string destinationPath)
    {
        if (!File.Exists(sourcePath)) throw new FileNotFoundException("Um dos bancos do JMD não foi encontrado.", sourcePath);
        using var source = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = sourcePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        using var destination = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = destinationPath, Pooling = false }.ToString());
        source.Open();
        destination.Open();
        source.BackupDatabase(destination);
    }

    private static void WriteEntry(ZipArchive archive, string name, byte[] content)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        stream.Write(content);
    }

    private static void PruneBackups(string directory, int retentionCount, string? preserveFile)
    {
        var preserved = string.IsNullOrWhiteSpace(preserveFile) ? null : Path.GetFullPath(preserveFile);
        var backups = Directory.EnumerateFiles(directory, "JMD-backup-*.jmdbackup")
            .Where(path => preserved is null || !Path.GetFullPath(path).Equals(preserved, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(File.GetLastWriteTimeUtc).ToList();
        foreach (var obsolete in backups.Skip(retentionCount))
            try { File.Delete(obsolete); } catch (IOException) { }
    }

    private static void ExtractAndValidate(string archivePath, string destinationDirectory)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        if (archive.Entries.Sum(entry => entry.Length) > 50L * 1024 * 1024 * 1024)
            throw new InvalidDataException("O backup excede o limite de 50 GiB descompactados.");
        using (var manifestStream = archive.GetEntry("manifest.json")?.Open() ?? throw new InvalidDataException("Arquivo de backup JMD inválido."))
        {
            var manifest = JsonSerializer.Deserialize<BackupManifest>(manifestStream)
                ?? throw new InvalidDataException("O manifesto do backup é inválido.");
            if (manifest.FormatVersion != FormatVersion) throw new InvalidDataException("Esta versão do JMD não reconhece o formato deste backup.");
        }
        ExtractRequiredFile(archive, SettingsEntry, destinationDirectory);
        ExtractRequiredFile(archive, HistoryEntry, destinationDirectory);
        ExtractRequiredFile(archive, TasksEntry, destinationDirectory);
        foreach (var entry in archive.Entries.Where(entry => entry.FullName.StartsWith(AttachmentsPrefix, StringComparison.Ordinal)))
        {
            var relative = entry.FullName[AttachmentsPrefix.Length..];
            if (!IsSafeRelativePath(relative)) throw new InvalidDataException("O backup contém um caminho de anexo inválido.");
            var target = Path.Combine(destinationDirectory, "TaskAttachments", relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
        ValidateDatabase(Path.Combine(destinationDirectory, HistoryEntry));
        ValidateDatabase(Path.Combine(destinationDirectory, TasksEntry));
        using var settings = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(destinationDirectory, SettingsEntry)));
    }

    private static void ExtractRequiredFile(ZipArchive archive, string entryName, string destinationDirectory)
    {
        var entry = archive.GetEntry(entryName) ?? throw new InvalidDataException($"O backup não contém {entryName}.");
        entry.ExtractToFile(Path.Combine(destinationDirectory, entryName), overwrite: true);
    }

    private static bool IsSafeRelativePath(string path)
        => !string.IsNullOrWhiteSpace(path) && !Path.IsPathRooted(path) &&
           path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries).All(segment => segment is not ("." or ".."));

    private static void ValidateDatabase(string path)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA integrity_check;";
        if (!string.Equals(Convert.ToString(command.ExecuteScalar()), "ok", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"O banco {Path.GetFileName(path)} está corrompido.");
    }

    private static void ReplaceDatabase(string stagedPath, string targetPath)
    {
        SqliteConnection.ClearAllPools();
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        foreach (var suffix in new[] { "-wal", "-shm" })
            if (File.Exists(targetPath + suffix)) File.Delete(targetPath + suffix);
        File.Copy(stagedPath, targetPath, overwrite: true);
    }

    private static void ReplaceAttachments(string stagingDirectory, string appDataDirectory)
    {
        var staged = Path.Combine(stagingDirectory, "TaskAttachments");
        var target = Path.Combine(appDataDirectory, "TaskAttachments");
        if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
        if (Directory.Exists(staged)) CopyDirectory(staged, target, overwrite: true);
    }

    private static void MergeAttachments(string stagingDirectory, string appDataDirectory)
    {
        var staged = Path.Combine(stagingDirectory, "TaskAttachments");
        if (Directory.Exists(staged)) CopyDirectory(staged, Path.Combine(appDataDirectory, "TaskAttachments"), overwrite: false);
    }

    private static void CopyDirectory(string source, string destination, bool overwrite)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (overwrite || !File.Exists(target)) File.Copy(file, target, overwrite);
        }
    }

    private static void ReplaceSettings(UserSettings current, UserSettings incoming)
    {
        var automaticBackupsEnabled = current.AutomaticBackupsEnabled;
        var backupDirectory = current.BackupDirectory;
        var interval = current.BackupIntervalDays;
        var retention = current.BackupRetentionCount;
        var lastBackup = current.LastBackupAtUtc;
        foreach (var property in typeof(UserSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(property => property.CanRead && property.CanWrite))
            property.SetValue(current, property.GetValue(incoming));
        current.AutomaticBackupsEnabled = automaticBackupsEnabled;
        current.BackupDirectory = backupDirectory;
        current.BackupIntervalDays = interval;
        current.BackupRetentionCount = retention;
        current.LastBackupAtUtc = lastBackup;
    }

    private static int MergeCommandSettings(UserSettings current, UserSettings incoming)
    {
        var added = 0;
        foreach (var (key, value) in incoming.Shortcuts)
            if (current.Shortcuts.TryAdd(key, value)) added++;
        foreach (var (key, phrases) in incoming.VoicePhrases)
        {
            if (!current.VoicePhrases.TryGetValue(key, out var currentPhrases))
            {
                current.VoicePhrases[key] = phrases.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                added++;
                continue;
            }
            var known = currentPhrases.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var newPhrases = phrases.Where(known.Add).ToList();
            currentPhrases.AddRange(newPhrases);
            added += newPhrases.Count;
        }
        var shortcutIds = current.CustomShortcuts.Select(entry => entry.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var entry in incoming.CustomShortcuts.Where(entry => shortcutIds.Add(entry.Id)))
        {
            current.CustomShortcuts.Add(JsonSerializer.Deserialize<CustomShortcutEntry>(JsonSerializer.Serialize(entry))!);
            added++;
        }
        var snippetIds = current.Snippets.Select(entry => entry.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var entry in incoming.Snippets.Where(entry => snippetIds.Add(entry.Id)))
        {
            current.Snippets.Add(JsonSerializer.Deserialize<SnippetEntry>(JsonSerializer.Serialize(entry))!);
            added++;
        }
        var variableNames = current.WorkflowVariables.Select(entry => entry.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in incoming.WorkflowVariables.Where(entry => variableNames.Add(entry.Name)))
        {
            current.WorkflowVariables.Add(JsonSerializer.Deserialize<WorkflowVariableEntry>(JsonSerializer.Serialize(entry))!);
            added++;
        }
        foreach (var command in incoming.DisabledCommands)
            if (current.DisabledCommands.Add(command)) added++;
        return added;
    }

    private sealed record BackupManifest(int FormatVersion, DateTimeOffset CreatedAtUtc, string AppVersion);
}
