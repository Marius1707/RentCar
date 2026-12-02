using FluentValidation;

namespace RentCar.Modules.Identity.Application;

/// <summary>
/// Password policy: 10–128 characters with an uppercase and a lowercase letter, a digit and a symbol; not one of the most
/// common passwords; not containing the e-mail's name part.
/// </summary>
internal static class IdentityRules
{
    public const int MinPasswordLength = 10;

    private static readonly HashSet<string> CommonPasswords = new(StringComparer.OrdinalIgnoreCase)
    {
        "Password123!", "Passw0rd!123", "Qwerty123456!", "Welcome123!", "Admin123456!", "P@ssw0rd1234", "Parola12345!", "Moldova2026!",
        "Chisinau2026!", "RentCar2026!", "Iloveyou123!", "Abcdef12345!", "Qwerty!23456", "Letmein12345!"
    };

    public static IRuleBuilderOptions<T, string> StrongPassword<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty()
            .MinimumLength(MinPasswordLength)
            .MaximumLength(128)
            .Matches("[A-Z]").WithMessage("Password must contain an uppercase letter.")
            .Matches("[a-z]").WithMessage("Password must contain a lowercase letter.")
            .Matches("[0-9]").WithMessage("Password must contain a digit.")
            .Matches("[^A-Za-z0-9]").WithMessage("Password must contain a symbol (e.g. ! ? # @).")
            .Must(p => !CommonPasswords.Contains(p)).WithMessage("This password is too common.");

    /// <summary>The password must not contain the part of the e-mail before "@".</summary>
    public static bool DoesNotContainEmailName(string? email, string? password)
    {
        var name = email?.Split('@')[0].Trim();
        return string.IsNullOrEmpty(name) || name.Length < 3 || password is null || !password.Contains(name, StringComparison.OrdinalIgnoreCase);
    }
}

public sealed class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordRequestValidator()
    {
        RuleFor(x => x.CurrentPassword).NotEmpty().MaximumLength(128);
        RuleFor(x => x.NewPassword).StrongPassword().NotEqual(x => x.CurrentPassword).WithMessage("The new password must differ from the current one.");
    }
}

public sealed class DocumentPhotoRequestValidator : AbstractValidator<DocumentPhotoRequest>
{
    public DocumentPhotoRequestValidator()
    {
        RuleFor(x => x.Kind).IsInEnum();
        RuleFor(x => x.ImageBase64).NotEmpty().MaximumLength(6_000_000);
    }
}

/// <summary>Rules for the client personal / licence data shared by registration and profile update.</summary>
internal sealed class ClientProfileDataValidator : AbstractValidator<IClientProfileData>
{
    public ClientProfileDataValidator(TimeProvider time)
    {
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);

        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.LastName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Phone).NotEmpty().Matches(@"^\+?[0-9 ()-]{6,20}$");
        RuleFor(x => x.Idnp).NotEmpty().Matches("^[0-9]{13}$").WithMessage("IDNP must have exactly 13 digits.");
        RuleFor(x => x.DateOfBirth)
            .LessThanOrEqualTo(today.AddYears(-18)).WithMessage("The client must be at least 18 years old.")
            .GreaterThan(today.AddYears(-110));
        RuleFor(x => x.LicenseNumber).NotEmpty().MaximumLength(30);
        RuleFor(x => x.LicenseCategory).NotEmpty().Matches("^[A-Za-z0-9]{1,3}([ ,]+[A-Za-z0-9]{1,3})*$");
        RuleFor(x => x.LicenseIssuedOn)
            .LessThanOrEqualTo(today).WithMessage("The licence issue date cannot be in the future.")
            .Must((x, issuedOn) => issuedOn >= x.DateOfBirth.AddYears(16))
            .WithMessage("The licence cannot be issued before the age of 16.");
    }
}

public sealed class RegisterClientRequestValidator : AbstractValidator<RegisterClientRequest>
{
    public RegisterClientRequestValidator(TimeProvider time)
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(254);
        RuleFor(x => x.Password).StrongPassword()
            .Must((x, p) => IdentityRules.DoesNotContainEmailName(x.Email, p)).WithMessage("The password must not contain the e-mail name.");
        RuleFor(x => x.AcceptTerms).Equal(true).WithMessage("The terms and conditions must be accepted.");
        RuleFor(x => x.AcceptDataProcessing).Equal(true).WithMessage("The processing of personal data must be accepted (Law no. 133 / GDPR).");
        Include(new ClientProfileDataValidator(time));
    }
}

public sealed class UpdateClientProfileRequestValidator : AbstractValidator<UpdateClientProfileRequest>
{
    public UpdateClientProfileRequestValidator(TimeProvider time)
    {
        Include(new ClientProfileDataValidator(time));
    }
}

public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(254);
        RuleFor(x => x.Password).NotEmpty().MaximumLength(128);
    }
}

public sealed class CreateStaffUserRequestValidator : AbstractValidator<CreateStaffUserRequest>
{
    public CreateStaffUserRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(254);
        RuleFor(x => x.Password).StrongPassword()
            .Must((x, p) => IdentityRules.DoesNotContainEmailName(x.Email, p)).WithMessage("The password must not contain the e-mail name.");
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.LastName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Role).IsInEnum();
    }
}

public sealed class RejectDocumentsRequestValidator : AbstractValidator<RejectDocumentsRequest>
{
    public RejectDocumentsRequestValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
}

public sealed class BlacklistClientRequestValidator : AbstractValidator<BlacklistClientRequest>
{
    public BlacklistClientRequestValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
}

public sealed class ClientListQueryValidator : AbstractValidator<ClientListQuery>
{
    public ClientListQueryValidator()
    {
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Text).MaximumLength(100);
    }
}
