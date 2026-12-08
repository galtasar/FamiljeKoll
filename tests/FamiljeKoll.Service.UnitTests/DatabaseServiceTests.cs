using FamiljeKoll.Domain.Models;
using FamiljeKoll.Repository;
using FamiljeKoll.Repository.Repositories;
using FamiljeKoll.Service.Implementations;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace FamiljeKoll.Service.UnitTests;

// Runs against a real SQLite file, like production.
public sealed class DatabaseServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "fk-dbtests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 8, 3, 0, 0, TimeSpan.Zero));
    private string DbFile => Path.Combine(_dir, "data", "familjekoll.db");
    private string BackupDir => Path.Combine(_dir, "data", "backups");

    private FamiljeKollDbContext NewContext() =>
        new(new DbContextOptionsBuilder<FamiljeKollDbContext>().UseSqlite($"Data Source={DbFile};Pooling=False").Options);

    private DatabaseService Service(FamiljeKollDbContext db) => new(new DatabaseRepository(db), _time);

    [Fact]
    public async Task Migrate_CreatesFileWithSeededCategories_AndIsIdempotent()
    {
        using (var db = NewContext())
        {
            var applied = await Service(db).MigrateAsync();
            Assert.NotEmpty(applied);
            Assert.Equal(7, await db.Categories.CountAsync());
        }
        Assert.True(File.Exists(DbFile));
        Assert.False(File.Exists(DbFile + "-wal")); // rollback journal, not WAL (network storage on App Service)
        using (var db = NewContext())
        {
            await db.Database.OpenConnectionAsync();
            await using var cmd = db.Database.GetDbConnection().CreateCommand();
            cmd.CommandText = "PRAGMA journal_mode;";
            Assert.Equal("delete", (string?)await cmd.ExecuteScalarAsync());
        }
        Assert.False(Directory.Exists(BackupDir)); // nothing to back up for a brand-new database

        using (var db = NewContext())
            Assert.Empty(await Service(db).MigrateAsync());
    }

    [Fact]
    public async Task Backup_ContainsData_OncePerDay_AndKeeps14()
    {
        using (var db = NewContext())
        {
            await Service(db).MigrateAsync();
            db.Members.Add(new Member { Name = "Ella", Color = "#FFD54F" });
            await db.SaveChangesAsync();

            var first = await Service(db).BackupIfDueAsync();
            Assert.NotNull(first);
            Assert.Null(await Service(db).BackupIfDueAsync()); // same day: nothing new

            using var copy = new FamiljeKollDbContext(new DbContextOptionsBuilder<FamiljeKollDbContext>()
                .UseSqlite($"Data Source={first};Pooling=False").Options);
            Assert.Equal("Ella", (await copy.Members.SingleAsync()).Name);

            for (var day = 0; day < 20; day++)
            {
                _time.Advance(TimeSpan.FromDays(1));
                Assert.NotNull(await Service(db).BackupIfDueAsync());
            }
        }
        Assert.Equal(DatabaseService.KeepBackups, Directory.GetFiles(BackupDir, "familjekoll-*.db").Length);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }
}
