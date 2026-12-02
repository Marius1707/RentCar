using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Logging;
using RentCar.Shared.Auth;
using RentCar.Shared.Contracts;

namespace RentCar.Shared.Api;

/// <summary>
/// Records every change an Admin makes through the API (non-GET actions) in the global audit journal
/// (<see cref="IAdminAuditLog"/>): who, which action and route, the arguments without secrets, the HTTP status, the
/// correlation id. Recording never fails the request.
/// </summary>
public sealed class AdminAuditFilter(ICurrentUser user, IAdminAuditLog log, TimeProvider time, ILogger<AdminAuditFilter> logger) : IAsyncActionFilter
{
    /// <summary>Argument properties never written to the journal: names containing one of these, or exactly one of <see cref="SecretNames"/>.</summary>
    private static readonly string[] SecretParts = ["password", "token", "secret", "image", "base64", "signature"];

    private static readonly string[] SecretNames = ["code", "otp", "recoveryCode"];

    /// <summary>Readable text (diacritics as such); the journal is shown as text in the Admin's page, never as HTML.</summary>
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var method = context.HttpContext.Request.Method;
        var audited = user.IsAdmin() && !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method) && !HttpMethods.IsOptions(method);
        var details = audited ? Describe(context.ActionArguments) : null;

        var executed = await next();
        if (!audited) return;

        var status = executed.Exception is not null && !executed.ExceptionHandled ? 500
            : executed.Result is IStatusCodeActionResult { StatusCode: { } code } ? code
            : context.HttpContext.Response.StatusCode;
        var action = context.ActionDescriptor is ControllerActionDescriptor d ? $"{d.ControllerName}.{d.ActionName}" : context.ActionDescriptor.DisplayName ?? "?";
        try
        {
            await log.RecordAsync(new AdminAuditRecord(user.UserId, action, method, context.HttpContext.Request.Path.Value ?? "", status, details,
                context.HttpContext.TraceIdentifier, time.GetUtcNow().UtcDateTime), context.HttpContext.RequestAborted);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "The admin action {Action} could not be written to the audit journal.", action);
        }
    }

    /// <summary>The action's arguments as JSON (at most 4000 characters), with the secret properties replaced by "***".</summary>
    public static string? Describe(IDictionary<string, object?> arguments)
    {
        var shown = arguments.Where(a => a.Value is not CancellationToken).ToDictionary(a => a.Key, a => a.Value);
        if (shown.Count == 0) return null;

        JsonNode? node;
        try
        {
            node = JsonSerializer.SerializeToNode(shown, Json);
        }
        catch (Exception ex) when (ex is NotSupportedException or JsonException)
        {
            return null;
        }

        Mask(node, depth: 0);
        var text = node?.ToJsonString(Json);
        return text is { Length: > 4000 } ? text[..4000] + "…" : text;
    }

    /// <summary>
    /// Masks the secret properties: a name containing a secret part, at any depth; an exact secret name ("code", "otp") only
    /// on the arguments and their direct properties (a 2FA / OTP code), not deeper (e.g. the code of a plan's task is data).
    /// </summary>
    private static void Mask(JsonNode? node, int depth)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(p => p.Key).ToList())
                {
                    if (SecretParts.Any(s => key.Contains(s, StringComparison.OrdinalIgnoreCase)) || (depth <= 1 && SecretNames.Contains(key, StringComparer.OrdinalIgnoreCase))) obj[key] = "***";
                    else Mask(obj[key], depth + 1);
                }

                break;
            case JsonArray array:
                foreach (var item in array) Mask(item, depth + 1);
                break;
        }
    }
}
