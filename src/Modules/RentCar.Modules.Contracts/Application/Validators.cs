using FluentValidation;
using RentCar.Modules.Contracts.Domain.Templates;

namespace RentCar.Modules.Contracts.Application;

internal sealed class RequestOtpRequestValidator : AbstractValidator<RequestOtpRequest>
{
    public RequestOtpRequestValidator()
    {
        RuleFor(x => x.Channel).IsInEnum();
        RuleFor(x => x.AddendumId).NotEqual(Guid.Empty);
    }
}

internal sealed class SignWithOtpRequestValidator : AbstractValidator<SignWithOtpRequest>
{
    public SignWithOtpRequestValidator()
    {
        RuleFor(x => x.ChallengeId).NotEmpty();
        RuleFor(x => x.Code).NotEmpty().Matches(@"^\s*\d{6}\s*$").WithMessage("The code has 6 digits.");
    }
}

internal sealed class HandwrittenSignatureRequestValidator : AbstractValidator<HandwrittenSignatureRequest>
{
    public HandwrittenSignatureRequestValidator()
    {
        // 512 KB of PNG is about 700 000 base64 characters; the exact size is checked after decoding.
        RuleFor(x => x.ImageBase64).NotEmpty().MaximumLength(2_000_000);
    }
}

internal sealed class ContractTemplateRequestValidator : AbstractValidator<ContractTemplateRequest>
{
    public ContractTemplateRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Body).NotEmpty().MaximumLength(20_000);
        RuleFor(x => x.CorporateClause).NotNull().MaximumLength(5_000);
        RuleFor(x => x.Body)
            .Must((request, body) => ContractPlaceholders.FindUnknown($"{body}\n{request.CorporateClause}").Count == 0)
            .When(x => x.Body is not null && x.CorporateClause is not null)
            .WithMessage(x => $"Unknown placeholders: {string.Join(", ", ContractPlaceholders.FindUnknown($"{x.Body}\n{x.CorporateClause}"))}. " +
                              $"Allowed: {string.Join(", ", ContractPlaceholders.All.Keys)}.");
    }
}
