using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace RentCar.Api.OpenApi;

/// <summary>
/// The web JSON options read numbers also from strings, so the generated schema says <c>["number", "string"]</c>
/// (with a pattern). The API always writes JSON numbers, and clients should send numbers: the document describes
/// only the number type, so generated clients (the frontend) get <c>number</c> instead of <c>number | string</c>.
/// </summary>
internal sealed class StrictNumberSchemaTransformer : IOpenApiSchemaTransformer
{
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        if (schema.Type is { } type
            && (type & (JsonSchemaType.Number | JsonSchemaType.Integer)) != 0
            && (type & JsonSchemaType.String) != 0)
        {
            schema.Type = type & ~JsonSchemaType.String;
            schema.Pattern = null;
        }

        // A shared enum schema used by a nullable property gets "null" among its values; the property itself already says
        // "oneOf: [null, $ref]", so the null is removed from the enum (otherwise every use of the enum would become nullable).
        if (schema.Enum is { Count: > 0 } values && values.Any(v => v is null || v.GetValueKind() == System.Text.Json.JsonValueKind.Null))
        {
            schema.Enum = values.Where(v => v is not null && v.GetValueKind() != System.Text.Json.JsonValueKind.Null).ToList();
        }

        return Task.CompletedTask;
    }
}
