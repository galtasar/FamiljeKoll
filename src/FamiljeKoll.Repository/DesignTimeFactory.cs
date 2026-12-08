using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FamiljeKoll.Repository;

// Used only by `dotnet ef` at design time; never connects to a database.
public class DesignTimeFactory : IDesignTimeDbContextFactory<FamiljeKollDbContext>
{
    public FamiljeKollDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<FamiljeKollDbContext>()
            .UseSqlite("Data Source=design-time.db")
            .Options);
}
