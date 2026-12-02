using RentCar.Modules.Identity.Domain.Users;

namespace RentCar.Tests.Identity;

public sealed class ClientProfileTests
{
    private static readonly DateTime Now = new(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);
    private static readonly Guid OperatorId = Guid.NewGuid();

    [Fact]
    public void Approve_and_reject_set_verification_status()
    {
        var client = NewClient();

        Assert.True(client.RejectDocuments(OperatorId, "Blurry licence photo", Now).IsSuccess);
        Assert.Equal(VerificationStatus.Rejected, client.ClientProfile!.VerificationStatus);
        Assert.Equal("Blurry licence photo", client.ClientProfile.VerificationNote);

        Assert.True(client.ApproveDocuments(OperatorId, Now).IsSuccess);
        Assert.Equal(VerificationStatus.Approved, client.ClientProfile.VerificationStatus);
        Assert.Equal(OperatorId, client.ClientProfile.VerifiedBy);
    }

    [Fact]
    public void Changing_licence_data_sends_documents_back_to_review()
    {
        var client = NewClient();
        client.ApproveDocuments(OperatorId, Now);

        client.UpdateClientProfile("Ion", "Popescu", Details() with { LicenseNumber = "MD999999" });

        Assert.Equal(VerificationStatus.Pending, client.ClientProfile!.VerificationStatus);
    }

    [Fact]
    public void Changing_only_the_phone_keeps_approval()
    {
        var client = NewClient();
        client.ApproveDocuments(OperatorId, Now);

        client.UpdateClientProfile("Ion", "Popescu", Details() with { Phone = "+37379111111" });

        Assert.Equal(VerificationStatus.Approved, client.ClientProfile!.VerificationStatus);
    }

    [Fact]
    public void Blacklist_records_reason_and_date_and_can_be_lifted()
    {
        var client = NewClient();

        Assert.True(client.Blacklist(OperatorId, "Unpaid damage", Now).IsSuccess);
        Assert.True(client.ClientProfile!.IsBlacklisted);
        Assert.Equal("Unpaid damage", client.ClientProfile.BlacklistReason);
        Assert.Equal(Now, client.ClientProfile.BlacklistedAt);
        Assert.Equal("Identity.Client.AlreadyBlacklisted", client.Blacklist(OperatorId, "again", Now).Error.Code);

        Assert.True(client.RemoveFromBlacklist(Now).IsSuccess);
        Assert.False(client.ClientProfile.IsBlacklisted);
        Assert.Null(client.ClientProfile.BlacklistReason);
    }

    [Fact]
    public void Staff_users_have_no_client_profile()
    {
        var mechanic = User.CreateStaff("m@x.md", "M", "N", RentCar.Shared.Auth.UserRole.Mechanic, Guid.NewGuid(), Now).Value;

        Assert.Equal("Identity.User.NotAClient", mechanic.ApproveDocuments(OperatorId, Now).Error.Code);
        Assert.Equal("Identity.User.NotAClient", mechanic.Blacklist(OperatorId, "x", Now).Error.Code);
    }

    [Fact]
    public void Age_and_licence_years_are_full_years()
    {
        var client = NewClient();

        Assert.Equal(35, client.ClientProfile!.AgeOn(new DateOnly(2026, 5, 10)));
        Assert.Equal(35, client.ClientProfile.AgeOn(new DateOnly(2026, 5, 9)) + 1);
        Assert.Equal(16, client.ClientProfile.LicenseYearsOn(new DateOnly(2026, 6, 1)));
    }

    private static User NewClient() => User.RegisterClient("ion@example.md", "Ion", "Popescu", Details(), Now);

    private static ClientProfileDetails Details() =>
        new("+37369000000", "2001234567890", new DateOnly(1991, 5, 10), "MD123456", "B", new DateOnly(2010, 6, 1));
}
