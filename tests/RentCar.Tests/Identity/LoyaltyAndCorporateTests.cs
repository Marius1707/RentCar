using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using RentCar.Modules.Identity.Application;
using RentCar.Modules.Identity.Domain.Users;
using RentCar.Shared.Time;

namespace RentCar.Tests.Identity;

public sealed class LoyaltyAndCorporateTests
{
    private static readonly DateTime Now = new(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);
    private readonly InMemoryUserRepository _users = new();
    private readonly LoyaltyProgram _program = new();

    private User Client()
    {
        var user = User.RegisterClient("ana@mail.md", "Ana", "Rusu",
            new ClientProfileDetails("+37369000000", "2001234567890", new DateOnly(1990, 1, 1), "MD1", "B", new DateOnly(2010, 1, 1)), Now);
        _users.Add(user);
        return user;
    }

    private LoyaltyPointsHandler Handler()
    {
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(Now);
        return new LoyaltyPointsHandler(_users, Options.Create(_program), clock, NullLogger<LoyaltyPointsHandler>.Instance);
    }

    private static BookingRentalCompletedIntegrationEvent Completed(Guid customerId, decimal total, Guid? bookingId = null) =>
        new(bookingId ?? Guid.NewGuid(), Guid.NewGuid(), 1000, true, Now, Guid.NewGuid(), customerId, "MDL", total);

    [Theory]
    [InlineData(0, LoyaltyTier.None)]
    [InlineData(1, LoyaltyTier.Bronze)]
    [InlineData(999, LoyaltyTier.Bronze)]
    [InlineData(1000, LoyaltyTier.Silver)]
    [InlineData(2999, LoyaltyTier.Silver)]
    [InlineData(3000, LoyaltyTier.Gold)]
    public void Tier_follows_the_points(int points, LoyaltyTier tier) => Assert.Equal(tier, _program.TierFor(points));

    [Fact]
    public async Task Completed_rental_awards_one_point_per_10_lei()
    {
        var client = Client();

        await Handler().HandleAsync(Completed(client.Id, 1155m));

        Assert.Equal(115, client.ClientProfile!.LoyaltyPoints);
        Assert.Equal(LoyaltyTier.Bronze, client.ClientProfile.LoyaltyTier);
    }

    [Fact]
    public async Task The_same_booking_never_awards_points_twice()
    {
        var client = Client();
        var e = Completed(client.Id, 5000m);

        await Handler().HandleAsync(e);
        await Handler().HandleAsync(e); // the outbox delivers at least once

        Assert.Equal(500, client.ClientProfile!.LoyaltyPoints);
        Assert.Single(_users.LoyaltyTransactions);
    }

    [Fact]
    public async Task Points_accumulate_up_to_gold()
    {
        var client = Client();

        await Handler().HandleAsync(Completed(client.Id, 12_000m));
        Assert.Equal(LoyaltyTier.Silver, client.ClientProfile!.LoyaltyTier);

        await Handler().HandleAsync(Completed(client.Id, 18_000m));
        Assert.Equal(LoyaltyTier.Gold, client.ClientProfile.LoyaltyTier);
    }

    [Fact]
    public void Corporate_account_is_valid_only_within_its_framework_contract()
    {
        var account = CorporateAccount.Create("Logistic SRL", "1009600000001", "acc@logistic.md", null, "FC-1",
            new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), monthlyBilling: true);

        Assert.True(account.IsValidOn(new DateOnly(2026, 6, 1)));
        Assert.False(account.IsValidOn(new DateOnly(2027, 1, 1)));

        account.Update("Logistic SRL", "acc@logistic.md", null, "FC-1", new DateOnly(2026, 1, 1), null, true, isActive: false);
        Assert.False(account.IsValidOn(new DateOnly(2026, 6, 1)));
    }

    [Fact]
    public void Only_clients_can_be_corporate_drivers()
    {
        var client = Client();
        var accountId = Guid.NewGuid();

        Assert.True(client.SetCorporateAccount(accountId).IsSuccess);
        Assert.Equal(accountId, client.ClientProfile!.CorporateAccountId);

        var admin = User.CreateStaff("a@x.md", "A", "B", RentCar.Shared.Auth.UserRole.Admin, null, Now).Value;
        Assert.Equal("Identity.User.NotAClient", admin.SetCorporateAccount(accountId).Error.Code);
    }
}
