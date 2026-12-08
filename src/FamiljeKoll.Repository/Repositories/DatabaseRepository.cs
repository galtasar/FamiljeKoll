using Microsoft.EntityFrameworkCore;

namespace FamiljeKoll.Repository.Repositories;

public interface IDatabaseRepository
{
    /// <summary>Full path of the SQLite file, or null for in-memory databases.</summary>
    string? DataFilePath { get; }
    Task<IReadOnlyList<string>> GetPendingMigrationsAsync();
    /// <summary>Applies migrations and makes sure the file uses the rollback journal (see <see cref="UseRollbackJournalAsync"/>).</summary>
    Task MigrateAsync();
    Task UseRollbackJournalAsync();
    /// <summary>Writes a consistent copy of the whole database to <paramref name="path"/> (SQLite VACUUM INTO).</summary>
    Task BackupToAsync(string path);
}

public class DatabaseRepository(FamiljeKollDbContext db) : IDatabaseRepository
{
    public string? DataFilePath
    {
        get
        {
            var source = db.Database.GetDbConnection().DataSource;
            return string.IsNullOrWhiteSpace(source) || source == ":memory:" ? null : Path.GetFullPath(source);
        }
    }

    public async Task<IReadOnlyList<string>> GetPendingMigrationsAsync() =>
        (await db.Database.GetPendingMigrationsAsync()).ToList();

    public async Task MigrateAsync()
    {
        if (DataFilePath is { } file) Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await db.Database.MigrateAsync();
        await UseRollbackJournalAsync();
    }

    /// <summary>
    /// EF Core creates SQLite databases in WAL mode, which is not safe on network storage such as App Service's /home.
    /// The classic rollback journal is; the setting is stored in the file.
    /// </summary>
    public async Task UseRollbackJournalAsync()
    {
        if (DataFilePath is null) return;
        await db.Database.OpenConnectionAsync();
        try
        {
            await using var cmd = db.Database.GetDbConnection().CreateCommand();
            cmd.CommandText = "PRAGMA journal_mode=DELETE;";
            await cmd.ExecuteScalarAsync();
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    public async Task BackupToAsync(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await db.Database.ExecuteSqlAsync($"VACUUM INTO {path}");
    }
}
