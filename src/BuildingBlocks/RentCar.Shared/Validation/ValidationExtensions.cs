using FluentValidation;
using RentCar.Shared.Results;

namespace RentCar.Shared.Validation;

public static class ValidationExtensions
{
    /// <summary>Runs the validator and converts failures into a validation <see cref="Error"/> (null when valid).</summary>
    public static async Task<Error?> ValidateToErrorAsync<T>(
        this IValidator<T> validator,
        T instance,
        CancellationToken cancellationToken)
    {
        var result = await validator.ValidateAsync(instance, cancellationToken);
        if (result.IsValid)
        {
            return null;
        }

        var details = result.Errors
            .GroupBy(e => e.PropertyName)
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).Distinct().ToArray());

        return Error.Validation("Validation", "One or more validation errors occurred.", details);
    }
}
