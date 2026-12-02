using System.Diagnostics;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace RentCar.Shared.Api;

/// <summary>
/// Correlation id of a request: taken from <c>X-Correlation-Id</c> (when a gateway / the frontend sends a sane one) or generated;
/// returned in the response header, used as <see cref="HttpContext.TraceIdentifier"/>, pushed into every log line
/// (<c>CorrelationId</c>, a logging scope — Serilog makes it a property) and into every ProblemDetails.
/// </summary>
public sealed class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public const string HeaderName = "X-Correlation-Id";

    public async Task InvokeAsync(HttpContext context)
    {
        var incoming = context.Request.Headers[HeaderName].ToString();
        var correlationId = incoming.Length is > 0 and <= 64 && incoming.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.')
            ? incoming
            : Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N");

        context.TraceIdentifier = correlationId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId }))
        {
            await next(context);
        }
    }
}

/// <summary>
/// Security headers on every response. The strict CSP is not applied to the Scalar UI / OpenAPI document (Development only),
/// which need their own scripts and styles.
/// </summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers["X-Content-Type-Options"] = "nosniff";
            headers["X-Frame-Options"] = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            headers["Cross-Origin-Resource-Policy"] = "same-site";
            if (!context.Request.Path.StartsWithSegments("/scalar") && !context.Request.Path.StartsWithSegments("/openapi"))
            {
                headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
            }

            headers.Remove("Server");
            headers.Remove("X-Powered-By");
            return Task.CompletedTask;
        });
        return next(context);
    }
}

/// <summary>
/// Last line of defence: an exception no module turned into a <c>Result</c> becomes a ProblemDetails. Business errors are
/// returned as results (400 / 404 / 409 / 422 …); here only technical failures arrive. Details are hidden outside Development.
/// </summary>
public sealed class GlobalExceptionHandler(IProblemDetailsService problemDetails, IHostEnvironment environment, ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && context.RequestAborted.IsCancellationRequested)
        {
            context.Response.StatusCode = 499; // client closed the request: nothing to answer
            return true;
        }

        var (status, title, detail) = exception switch
        {
            ValidationException v => (StatusCodes.Status400BadRequest, "Validation", string.Join(" ", v.Errors.Select(e => e.ErrorMessage))),
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict, "Concurrency", "The data was changed by someone else; reload and try again."),
            BadHttpRequestException b => (b.StatusCode, "BadRequest", b.Message),
            _ => (StatusCodes.Status500InternalServerError, "Internal", "An unexpected error occurred.")
        };

        if (status >= 500) logger.LogError(exception, "Unhandled exception on {Method} {Path}", context.Request.Method, context.Request.Path);
        else logger.LogWarning(exception, "Request failed with {Status}: {Title}", status, title);

        context.Response.StatusCode = status;
        var problem = new ProblemDetails { Status = status, Title = title, Detail = detail };
        if (status >= 500 && environment.IsDevelopment()) problem.Extensions["exception"] = exception.ToString();

        return await problemDetails.TryWriteAsync(new ProblemDetailsContext { HttpContext = context, ProblemDetails = problem, Exception = exception });
    }
}

/// <summary>Adds the same fields to every ProblemDetails: type (RFC 9110 section), instance, traceId / correlationId.</summary>
public static class ProblemDetailsEnrichment
{
    public static void Enrich(ProblemDetails problem, HttpContext context)
    {
        problem.Instance ??= context.Request.Path;
        problem.Type ??= problem.Status switch
        {
            400 => "https://tools.ietf.org/html/rfc9110#section-15.5.1",
            401 => "https://tools.ietf.org/html/rfc9110#section-15.5.2",
            403 => "https://tools.ietf.org/html/rfc9110#section-15.5.4",
            404 => "https://tools.ietf.org/html/rfc9110#section-15.5.5",
            409 => "https://tools.ietf.org/html/rfc9110#section-15.5.10",
            422 => "https://tools.ietf.org/html/rfc9110#section-15.5.21",
            429 => "https://tools.ietf.org/html/rfc6585#section-4",
            _ => "https://tools.ietf.org/html/rfc9110#section-15.6.1"
        };
        problem.Extensions["correlationId"] = context.TraceIdentifier;
    }
}

/// <summary>The ProblemDetails returned by controllers (<c>Error.ToProblem()</c>) get the same enrichment as the framework's.</summary>
public sealed class ProblemDetailsResultFilter : IAlwaysRunResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is ObjectResult { Value: ProblemDetails problem }) ProblemDetailsEnrichment.Enrich(problem, context.HttpContext);
    }

    public void OnResultExecuted(ResultExecutedContext context)
    {
    }
}

/// <summary>
/// Unified validation: before any action, every argument that has a FluentValidation validator in DI is validated, and a
/// failure is answered with the same 400 ValidationProblemDetails (title "Validation", errors per field) as the services'
/// <c>ValidateToErrorAsync</c> and as model binding. The services keep validating too (they are also called from other modules,
/// jobs and the seed).
/// </summary>
public sealed class FluentValidationActionFilter : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var errors = new Dictionary<string, string[]>();
        foreach (var argument in context.ActionArguments.Values)
        {
            if (argument is null || argument.GetType().IsPrimitive || argument is string) continue;
            var validatorType = typeof(IValidator<>).MakeGenericType(argument.GetType());
            if (context.HttpContext.RequestServices.GetService(validatorType) is not IValidator validator) continue;

            var result = await validator.ValidateAsync(new ValidationContext<object>(argument), context.HttpContext.RequestAborted);
            foreach (var group in result.Errors.GroupBy(e => e.PropertyName))
            {
                errors[group.Key] = group.Select(e => e.ErrorMessage).Distinct().ToArray();
            }
        }

        if (errors.Count > 0)
        {
            context.Result = ValidationProblem(errors);
            return;
        }

        await next();
    }

    /// <summary>The single shape of a validation error (also used for model-binding errors).</summary>
    public static ObjectResult ValidationProblem(IDictionary<string, string[]> errors) =>
        new(new ValidationProblemDetails(errors)
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Validation",
            Detail = "One or more validation errors occurred."
        })
        { StatusCode = StatusCodes.Status400BadRequest };
}
