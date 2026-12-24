using Microsoft.AspNetCore.Routing;

namespace SubTrack.Api;

internal static class RequestInputPolicy
{
    // This API accepts small JSON requests only; there are no upload endpoints.
    internal const int MaxBodyBytes = 16 * 1024;

    internal static void Configure(WebApplicationBuilder builder)
    {
        builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = MaxBodyBytes);
        // Make malformed input a client error consistently across environments.
        builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
    }

    internal static void UseRequestInputPolicy(this WebApplication app)
    {
        // Reject declared oversized bodies before routing, authentication or JSON binding.
        // Kestrel independently enforces the limit while reading chunked/unknown-size bodies.
        app.Use(async (context, next) =>
        {
            if (context.Request.ContentLength > MaxBodyBytes)
            {
                await Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge,
                    title: "Request body is too large.").ExecuteAsync(context);
                return;
            }
            await next(context);
        });
    }

    internal static bool ValidEmailInput(string? email) =>
        !string.IsNullOrWhiteSpace(email) && email.Length <= 256 && !email.Any(char.IsControl);
}
