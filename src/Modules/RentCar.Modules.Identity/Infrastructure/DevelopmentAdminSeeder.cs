using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RentCar.Modules.Identity.Application;
using RentCar.Modules.Identity.Domain.Users;
using RentCar.Modules.Identity.Infrastructure.Persistence;
using RentCar.Shared.Auth;
using RentCar.Shared.Security;

namespace RentCar.Modules.Identity.Infrastructure;

/// <summary>
/// Creates the initial Admin user at startup, in Development only, from
/// <c>Identity:Seed:AdminEmail</c> / <c>Identity:Seed:AdminPassword</c>. Does nothing if the user exists.
/// </summary>
internal sealed class DevelopmentAdminSeeder(
    IServiceScopeFactory scopeFactory,
    IHostEnvironment environment,
    IConfiguration configuration,
    TimeProvider timeProvider,
    ILogger<DevelopmentAdminSeeder> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment())
        {
            return;
        }

        var email = configuration["Identity:Seed:AdminEmail"];
        var password = configuration["Identity:Seed:AdminPassword"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning("Admin seed skipped: Identity:Seed:AdminEmail / AdminPassword are not configured.");
            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>();

        try
        {
            var normalizedEmail = User.NormalizeEmail(email);
            var admin = await db.Users.FirstOrDefaultAsync(u => u.Email == normalizedEmail, cancellationToken);
            if (admin is null)
            {
                admin = User.CreateStaff(normalizedEmail, "Platform", "Admin", UserRole.Admin, null, timeProvider.GetUtcNow().UtcDateTime).Value;
                admin.SetPasswordHash(hasher.HashPassword(admin, password));
                db.Users.Add(admin);
                logger.LogInformation("Seeded Development admin user {Email}.", normalizedEmail);
            }

            // 2FA is mandatory for admins. With Identity:Seed:AdminTotpSecret (User Secrets) the admin's authenticator is known in
            // advance (scripts, the demo); without it the admin sets it up at the first sign-in.
            if (configuration["Identity:Seed:AdminTotpSecret"] is { Length: > 0 } secret && !admin.TwoFactorEnabled)
            {
                admin.BeginTwoFactorSetup(scope.ServiceProvider.GetRequiredService<ITwoFactorProtector>().ProtectSecret(Totp.Base32Encode(Totp.Base32Decode(secret))));
                admin.EnableTwoFactor(0, []);
                logger.LogInformation("Development admin: two-factor authentication enabled with the configured secret.");
            }

            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is DbUpdateException or Npgsql.PostgresException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Admin seed failed. Are the Identity migrations applied?");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
