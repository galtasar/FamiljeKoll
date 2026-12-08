using FamiljeKoll.Repository;
using Microsoft.EntityFrameworkCore;

// Usage: dotnet run --project tools/MigrateToSqlite -- <target.db>
// The Azure SQL connection string is read from the environment variable FK_SOURCE_SQL (not a command-line argument,
// so it does not end up in shell history).
if (args.Length != 1)
{
    Console.Error.WriteLine("Användning: dotnet run --project tools/MigrateToSqlite -- <mål.db>   (källa i miljövariabeln FK_SOURCE_SQL)");
    return 1;
}
var source = Environment.GetEnvironmentVariable("FK_SOURCE_SQL");
if (string.IsNullOrWhiteSpace(source))
{
    Console.Error.WriteLine("Sätt miljövariabeln FK_SOURCE_SQL till anslutningssträngen för Azure SQL.");
    return 1;
}
var target = Path.GetFullPath(args[0]);
if (File.Exists(target))
{
    Console.Error.WriteLine($"{target} finns redan – välj en ny fil.");
    return 1;
}

await using var from = new FamiljeKollDbContext(new DbContextOptionsBuilder<FamiljeKollDbContext>()
    .UseSqlServer(source, o => o.EnableRetryOnFailure(6, TimeSpan.FromSeconds(30), null)).Options);
await using var to = new FamiljeKollDbContext(new DbContextOptionsBuilder<FamiljeKollDbContext>()
    .UseSqlite($"Data Source={target};Pooling=False").Options);

Console.WriteLine("Läser från Azure SQL (kan ta en stund om databasen är pausad)...");
var categories = await from.Categories.AsNoTracking().ToListAsync();
var members = await from.Members.AsNoTracking().ToListAsync();
var patterns = await from.RecurringPatterns.AsNoTracking().ToListAsync();
var activities = await from.Activities.AsNoTracking().ToListAsync();
var links = await from.ActivityMembers.AsNoTracking().ToListAsync();

Console.WriteLine($"Skapar {target}...");
await to.Database.MigrateAsync();
// The migration seeds the default categories; replace them with the real ones (which may have been edited).
await to.Categories.ExecuteDeleteAsync();
to.AddRange(categories);
to.AddRange(members);
to.AddRange(patterns);
to.AddRange(activities);
to.AddRange(links);
await to.SaveChangesAsync();
// A single self-contained file (no -wal/-shm) that is safe on App Service storage.
await to.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=DELETE;");

Console.WriteLine($"Klart: {categories.Count} kategorier, {members.Count} medlemmar, {patterns.Count} serier, " +
                  $"{activities.Count} aktiviteter, {links.Count} ansvarskopplingar.");
return 0;
