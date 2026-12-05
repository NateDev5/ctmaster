using Microsoft.EntityFrameworkCore;

namespace CTMaster.Api.Data;

public static class DatabaseInitializer
{
    /// <summary>
    /// Applies pending Code First migrations, then runs the repeatable seeder.
    /// Called once at API start-up, so a fresh local, Docker or Azure SQL
    /// database is ready without manual steps.
    /// </summary>
    public static async Task InitializeDatabaseAsync(this IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        await db.Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
    }
}
