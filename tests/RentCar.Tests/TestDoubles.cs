using Microsoft.Extensions.Options;
using RentCar.Shared.Auth;
using RentCar.Shared.Time;

namespace RentCar.Tests;

internal sealed record TestCurrentUser(UserRole? Role, Guid? PartnerId = null, Guid? UserId = null) : ICurrentUser
{
    public bool IsAuthenticated => Role is not null;

    Guid? ICurrentUser.UserId => UserId ?? (Role is null ? null : Guid.Parse("11111111-1111-1111-1111-111111111111"));

    public static TestCurrentUser Admin() => new(UserRole.Admin);

    public static TestCurrentUser Operator(Guid partnerId) => new(UserRole.Operator, partnerId);

    public static TestCurrentUser Mechanic(Guid partnerId) => new(UserRole.Mechanic, partnerId);

    public static TestCurrentUser Client() => new(UserRole.Client);

    public static TestCurrentUser Anonymous() => new(Role: null);
}

internal static class TestClocks
{
    /// <summary>The platform clock (Europe/Chisinau) on top of a test time provider.</summary>
    public static IClock Chisinau(TimeProvider time) => new SystemClock(time, Options.Create(new ClockOptions()));
}

/// <summary>A clock that can be moved.</summary>
internal sealed class TestTimeProvider(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;

    public void Advance(TimeSpan by) => Now = Now.Add(by);
}
