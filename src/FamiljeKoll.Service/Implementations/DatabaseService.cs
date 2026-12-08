using FamiljeKoll.Repository.Repositories;
using FamiljeKoll.Service.Interfaces;

namespace FamiljeKoll.Service.Implementations;

/// <summary>
/// Migrations at startup (with a copy of the database first) and a nightly backup kept for <see cref="KeepBackups"/> days.
/// Backups are written next to the database in a "backups" folder unless another folder is configured.
/// </summary>
public class DatabaseService(IDatabaseRepository database, TimeProvider time, string? backupDirectory = null) : IDatabaseService
{
    public const int KeepBackups = 14;
    private static readonly TimeSpan BackupEvery = TimeSpan.FromHours(20);
    private const string DailyPrefix = "familjekoll-";

    private string? BackupDirectory =>
        backupDirectory is { Length: > 0 } dir ? dir
        : database.DataFilePath is { } file ? Path.Combine(Path.GetDirectoryName(file)!, "backups")
        : null;

    public async Task<IReadOnlyList<string>> MigrateAsync()
    {
        var pending = await database.GetPendingMigrationsAsync();
        if (pending.Count == 0)
        {
            await database.UseRollbackJournalAsync();
            return pending;
        }
        if (BackupDirectory is { } dir && database.DataFilePath is { } file && File.Exists(file) && new FileInfo(file).Length > 0)
            await database.BackupToAsync(Path.Combine(dir, $"pre-migration-{Stamp()}.db"));
        await database.MigrateAsync();
        return pending;
    }

    public async Task<string?> BackupIfDueAsync()
    {
        if (BackupDirectory is not { } dir) return null;
        var existing = Directory.Exists(dir)
            ? new DirectoryInfo(dir).GetFiles($"{DailyPrefix}*.db").OrderByDescending(f => f.Name).ToList()
            : [];
        if (existing.FirstOrDefault() is { } latest && StampOf(latest.Name) is { } taken && time.GetUtcNow() - taken < BackupEvery)
            return null;

        var path = Path.Combine(dir, $"{DailyPrefix}{Stamp()}.db");
        await database.BackupToAsync(path);
        foreach (var old in existing.Skip(KeepBackups - 1)) old.Delete();
        return path;
    }

    private const string StampFormat = "yyyyMMdd-HHmmss";

    private string Stamp() => time.GetUtcNow().ToString(StampFormat, System.Globalization.CultureInfo.InvariantCulture);

    private static DateTimeOffset? StampOf(string fileName) =>
        DateTimeOffset.TryParseExact(Path.GetFileNameWithoutExtension(fileName)[DailyPrefix.Length..], StampFormat,
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var t) ? t : null;
}
