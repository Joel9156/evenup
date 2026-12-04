using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using EvenUp.Api.Data;
using EvenUp.Api.Models;
using EvenUp.Api.Services;

namespace EvenUp.Api.Tests.Controllers;

// Boots the real API (routing, auth middleware, model validation) against a throwaway SQLite
// file, so controller-level behavior like "[Authorize] actually rejects a missing token" is
// tested through HTTP rather than assumed from the attributes. Keys below are random per
// run and exist only for this test host.
public class ApiFactory : WebApplicationFactory<Program>
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"evenup-test-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", $"Data Source={_dbPath}");
        builder.UseSetting("ConnectionStrings:Postgres", "");
        builder.UseSetting("SeedDemoData", "false");
        builder.UseSetting("Jwt:Key", Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48)));
        builder.UseSetting("Encryption:AesKeyBase64", Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));

        builder.ConfigureServices(services =>
        {
            var real = services.Single(d => d.ServiceType == typeof(IAiExpenseParser));
            services.Remove(real);
            services.AddScoped<IAiExpenseParser, FakeAiExpenseParser>();
        });
    }

    // Runs the callback inside a DI scope of the running app (same DbContext/services the
    // controllers use) — for arranging data and minting JWTs without going through the API.
    public async Task<T> WithScopeAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        return await action(scope.ServiceProvider);
    }

    public string CreateToken(User user)
    {
        using var scope = Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IJwtTokenGenerator>().GenerateToken(user);
    }

    public async Task<User> AddUserAsync(string displayName, string? bankName = null, string? accountNumber = null)
    {
        return await WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<EvenUpDbContext>();
            var encryption = sp.GetRequiredService<IAccountEncryptionService>();
            var user = new User
            {
                Id = Guid.NewGuid(),
                Email = $"{Guid.NewGuid():N}@example.com",
                PasswordHash = "x",
                DisplayName = displayName,
                BankName = bankName,
                AccountNumberEncrypted = accountNumber is null ? null : encryption.Encrypt(accountNumber),
                CreatedAt = DateTime.UtcNow,
            };
            db.Users.Add(user);
            await db.SaveChangesAsync();
            return user;
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            SqliteConnection.ClearAllPools();
            try { File.Delete(_dbPath); } catch (IOException) { }
        }
    }
}
