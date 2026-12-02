using System.Text;
using FluentValidation;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RentCar.Modules.Identity.Application;
using RentCar.Modules.Identity.Domain.Users;
using RentCar.Modules.Identity.Infrastructure;
using RentCar.Modules.Identity.Infrastructure.Persistence;
using RentCar.Modules.Identity.Infrastructure.Security;
using RentCar.Shared.Modules;
using RentCar.Shared.Outbox;

namespace RentCar.Modules.Identity;

public sealed class IdentityModule : IModule
{
    public const string ConnectionStringName = "RentCar";

    public string Name => "Identity";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        services.AddOutbox<IdentityDbContext>(); // delivers this module's integration events
        services.AddDbContext<IdentityDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", IdentityDbContext.Schema)));

        // JWT options + bearer authentication for the whole host.
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .Validate(o => Encoding.UTF8.GetByteCount(o.SigningKey) >= 32, "Identity:Jwt:SigningKey must be at least 32 bytes.")
            .Validate(o => o.AccessTokenMinutes > 0 && o.RefreshTokenDays > 0, "Token lifetimes must be positive.")
            .ValidateOnStart();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwt) =>
            {
                bearer.MapInboundClaims = false; // keep "sub", "role", "partner_id" as issued
                bearer.TokenValidationParameters = JwtTokenService.CreateValidationParameters(jwt.Value);
                // SignalR (WebSockets / SSE) cannot send headers: the hubs take the token from the query string.
                bearer.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        if (context.HttpContext.Request.Path.StartsWithSegments("/hubs") && context.Request.Query["access_token"] is { Count: > 0 } token)
                        {
                            context.Token = token.ToString();
                        }

                        return Task.CompletedTask;
                    }
                };
            });
        services.AddAuthorization();

        // Infrastructure
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IJwtTokenService, JwtTokenService>();
        services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
        services.AddHostedService<DevelopmentAdminSeeder>();
        services.AddScoped<RentCar.Shared.Contracts.ICustomerDirectory, CustomerDirectory>(); // public contract for other modules
        services.AddScoped<RentCar.Shared.Contracts.IStaffDirectory, StaffDirectory>();       // alert recipients (Maintenance)
        services.AddScoped<RentCar.Shared.Contracts.IUserContactDirectory, UserContactDirectory>(); // notification recipients and language

        // Loyalty (points on completed rentals, from Booking's outbox) and B2B accounts
        services.AddOptions<LoyaltyProgram>().Bind(configuration.GetSection(LoyaltyProgram.SectionName));
        services.AddScoped<RentCar.Shared.Events.IDomainEventHandler<RentCar.Shared.Contracts.BookingRentalCompletedIntegrationEvent>, LoyaltyPointsHandler>();
        services.AddScoped<ICorporateAccountService, CorporateAccountService>();
        services.AddScoped<IValidator<CorporateAccountRequest>, CorporateAccountRequestValidator>();

        // Application
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<IValidator<RegisterClientRequest>, RegisterClientRequestValidator>();
        services.AddScoped<IValidator<UpdateClientProfileRequest>, UpdateClientProfileRequestValidator>();
        services.AddScoped<IValidator<LoginRequest>, LoginRequestValidator>();
        services.AddScoped<IValidator<CreateStaffUserRequest>, CreateStaffUserRequestValidator>();
        services.AddScoped<IValidator<RejectDocumentsRequest>, RejectDocumentsRequestValidator>();
        services.AddScoped<IValidator<BlacklistClientRequest>, BlacklistClientRequestValidator>();
        services.AddScoped<IValidator<ClientListQuery>, ClientListQueryValidator>();

        // ---- Sign-in security: lockout, password policy, two-factor authentication (TOTP, mandatory for Admin / Operator) ----
        services.AddOptions<IdentitySecurityOptions>().Bind(configuration.GetSection(IdentitySecurityOptions.SectionName));
        // Key ring under the content root (App_Data/keys, ignored by git; DataProtection:KeysPath to share it between instances).
        services.AddDataProtection().SetApplicationName("RentCar");
        services.AddOptions<KeyManagementOptions>().Configure<IHostEnvironment, ILoggerFactory>((keys, environment, loggers) =>
            keys.XmlRepository = new FileSystemXmlRepository(
                new DirectoryInfo(Path.Combine(environment.ContentRootPath, configuration["DataProtection:KeysPath"] ?? Path.Combine("App_Data", "keys"))), loggers));
        services.AddScoped<ITwoFactorProtector, DataProtectionTwoFactorProtector>();
        services.AddScoped<IRequestOrigin, HttpRequestOrigin>();
        services.AddScoped<IAccountSecurityService, AccountSecurityService>();
        services.AddScoped<IValidator<ChangePasswordRequest>, ChangePasswordRequestValidator>();

        // ---- Privacy (GDPR / Law no. 133): consents, identity document photos, export, erasure, retention ----
        services.AddOptions<IdentityPrivacyOptions>().Bind(configuration.GetSection(IdentityPrivacyOptions.SectionName));
        services.AddScoped<IPrivacyService, PrivacyService>();
        // Platform Admin: users (deactivate, unlock, reset 2FA), global audit journal of the Admin's actions, GDPR requests, consents
        services.AddScoped<IIdentityAdminRepository, IdentityAdminRepository>();
        services.AddScoped<IIdentityAdminService, IdentityAdminService>();
        services.AddScoped<IValidator<UserListQuery>, UserListQueryValidator>();
        services.AddScoped<IValidator<AdminReasonRequest>, AdminReasonRequestValidator>();
        services.AddSingleton<RentCar.Shared.Contracts.IAdminAuditLog, AdminAuditLog>(); // written by the host's AdminAuditFilter
        services.AddScoped<IValidator<DocumentPhotoRequest>, DocumentPhotoRequestValidator>();
        services.AddScoped<RentCar.Shared.Contracts.IPersonalDataExporter, IdentityPersonalDataExporter>();
        services.AddScoped<DocumentRetentionService>();
        services.AddHostedService<DocumentRetentionBackgroundService>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        // Controllers are mapped by the host via MapControllers().
    }
}

public static class IdentityModuleExtensions
{
    /// <summary>Registers Identity: users, JWT bearer authentication, authorization, Development admin seed.</summary>
    public static IServiceCollection AddIdentityModule(this IServiceCollection services, IConfiguration configuration) =>
        services.AddModule<IdentityModule>(configuration);
}
