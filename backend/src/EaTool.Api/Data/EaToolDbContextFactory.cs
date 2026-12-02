using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace EaTool.Api.Data;

/// <summary>
/// Allows <c>dotnet ef</c> commands (migrations add, script, bundle) to instantiate
/// <see cref="EaToolDbContext"/> offline without executing <c>Program.cs</c> or
/// connecting to a live PostgreSQL server.
/// </summary>
public sealed class EaToolDbContextFactory : IDesignTimeDbContextFactory<EaToolDbContext>
{
    public EaToolDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
            ?? "Host=localhost;Port=5432;Database=eatool;Username=eatool;Password=eatool_dev_password";

        var optionsBuilder = new DbContextOptionsBuilder<EaToolDbContext>();
        optionsBuilder.UseNpgsql(connectionString);

        return new EaToolDbContext(optionsBuilder.Options);
    }
}
