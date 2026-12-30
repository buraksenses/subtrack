using System.ComponentModel.DataAnnotations;
using System.Text;
using Amazon;
using Amazon.SimpleEmailV2;
using Amazon.SimpleEmailV2.Model;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace SubTrack.Api;

internal sealed record EmailRecoveryPolicy(bool Enabled);
internal interface IAccountEmailSender
{
    Task SendAsync(string recipient, string subject, string text, CancellationToken ct);
}

internal sealed class DisabledAccountEmailSender : IAccountEmailSender
{
    public Task SendAsync(string recipient, string subject, string text, CancellationToken ct) =>
        throw new InvalidOperationException("Account email is disabled.");
}

internal sealed class SesAccountEmailSender(IAmazonSimpleEmailServiceV2 ses, string sender) : IAccountEmailSender
{
    public async Task SendAsync(string recipient, string subject, string text, CancellationToken ct)
    {
        await ses.SendEmailAsync(new SendEmailRequest
        {
            FromEmailAddress = sender,
            Destination = new Destination { ToAddresses = [recipient] },
            Content = new EmailContent
            {
                Simple = new Message
                {
                    Subject = new Content { Data = subject, Charset = "UTF-8" },
                    Body = new Body { Text = new Content { Data = text, Charset = "UTF-8" } }
                }
            }
        }, ct);
    }
}

internal sealed record RegistrationInput(string? Email, string? Password);
internal sealed record EmailInput(string? Email);
internal sealed record ConfirmationInput(string? Email, string? Code);
internal sealed record ResetInput(string? Email, string? ResetCode, string? NewPassword);

internal static class AccountRecovery
{
    internal static void AddDefaults(IServiceCollection services)
    {
        services.TryAddSingleton(new EmailRecoveryPolicy(false));
        services.TryAddSingleton<IAccountEmailSender, DisabledAccountEmailSender>();
    }

    internal static void ConfigurePolicy(IServiceCollection services, bool enabled)
    {
        services.AddSingleton(new EmailRecoveryPolicy(enabled));
        services.Configure<IdentityOptions>(o => o.SignIn.RequireConfirmedEmail = enabled);
        services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromMinutes(30));
    }

    internal static void AddSesAccountRecovery(this IServiceCollection services, IConfiguration configuration)
    {
        var enabled = configuration.GetValue<bool>("EmailRecovery:Enabled");
        ConfigurePolicy(services, enabled);
        if (!enabled) return;
        var sender = configuration["EmailRecovery:FromAddress"];
        var region = configuration["EmailRecovery:Region"];
        if (!ValidEmail(sender) || string.IsNullOrWhiteSpace(region))
            throw new InvalidOperationException("EmailRecovery requires a verified FromAddress and SES Region.");
        services.AddSingleton<IAmazonSimpleEmailServiceV2>(_ =>
            new AmazonSimpleEmailServiceV2Client(RegionEndpoint.GetBySystemName(region)));
        services.AddSingleton<IAccountEmailSender>(sp =>
            new SesAccountEmailSender(sp.GetRequiredService<IAmazonSimpleEmailServiceV2>(), sender!));
    }

    internal static void MapAccountRecovery(this RouteGroupBuilder group)
    {
        group.MapPost("/register", RegisterAsync);
        group.MapPost("/resendConfirmationEmail", ResendAsync);
        group.MapPost("/confirmEmail", ConfirmAsync);
        group.MapPost("/forgotPassword", ForgotAsync);
        group.MapPost("/resetPassword", ResetAsync);
    }

    private static bool ValidEmail(string? email) =>
        RequestInputPolicy.ValidEmailInput(email) && new EmailAddressAttribute().IsValid(email);

    private static IResult BadInput() => Results.Problem(statusCode: 400, title: "Invalid account input.");
    private static IResult InvalidCode() => Results.Problem(statusCode: 400, title: "Invalid or expired code.");
    private static IResult Disabled() => Results.Problem(statusCode: 503, title: "Account email is temporarily unavailable.");
    private static IResult Errors(IdentityResult result) => Results.ValidationProblem(result.Errors
        .GroupBy(e => e.Code).ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray()));

    private static string Encode(string token) => WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
    private static string? Decode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 4096) return null;
        try { return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(code)); }
        catch (FormatException) { return null; }
    }

    private static async Task SendAsync(IAccountEmailSender sender, HttpContext http, string email, string subject, string code)
    {
        // Never return or log codes, recipients or provider exception bodies.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            await sender.SendAsync(email, subject,
                "Subviora\n\nCopy this code into the app:\n\n" + code +
                "\n\nThe code expires in 30 minutes. If you did not request it, ignore this email.", timeout.Token);
        }
        catch (Exception error) when (!http.RequestAborted.IsCancellationRequested)
        {
            // Same public response for unknown accounts and provider failures.
            // Never pass the exception itself to the logger: AWS error messages can contain recipient addresses.
            http.RequestServices.GetRequiredService<ILogger<EmailRecoveryPolicy>>()
                .LogWarning("Account email delivery failed; the user can request another code. FailureCode={FailureCode} ExceptionType={ExceptionType} ProviderStatus={ProviderStatus}",
                    DeliveryFailureCode(error), error.GetType().Name,
                    error is Amazon.Runtime.AmazonServiceException aws ? (int?)aws.StatusCode : null);
        }
    }

    internal static string DeliveryFailureCode(Exception error) => error switch
    {
        Amazon.Runtime.AmazonServiceException aws => aws.ErrorCode switch
        {
            "AccessDenied" or "AccessDeniedException" or "UnauthorizedOperation"
                or "MessageRejected" or "MessageRejectedException"
                or "MailFromDomainNotVerified" or "MailFromDomainNotVerifiedException"
                or "NotFoundException" or "BadRequestException"
                or "AccountSuspendedException" or "SendingPausedException"
                or "TooManyRequestsException" or "LimitExceededException"
                or "Throttling" or "ThrottlingException"
                or "InvalidClientTokenId" or "ExpiredToken" or "ExpiredTokenException"
                or "UnrecognizedClientException" or "InvalidSignatureException"
                or "SignatureDoesNotMatch" => aws.ErrorCode,
            _ => "OtherAwsServiceError"
        },
        OperationCanceledException => "DeliveryTimeout",
        System.Net.Http.HttpRequestException => "TransportFailure",
        Amazon.Runtime.AmazonClientException => "AwsClientFailure",
        _ => "UnexpectedFailure"
    };

    private static async Task<IResult> RegisterAsync(RegistrationInput input, UserManager<IdentityUser> users,
        EmailRecoveryPolicy policy, IAccountEmailSender sender, HttpContext http)
    {
        SessionAccessTokens.NoStore(http.Response);
        if (!ValidEmail(input.Email) || string.IsNullOrEmpty(input.Password)) return BadInput();
        var user = new IdentityUser { UserName = input.Email, Email = input.Email };
        var created = await users.CreateAsync(user, input.Password);
        if (!created.Succeeded) return Errors(created);
        if (policy.Enabled)
            await SendAsync(sender, http, user.Email!, "Subviora email verification",
                Encode(await users.GenerateEmailConfirmationTokenAsync(user)));
        return Results.Ok(new { requiresEmailConfirmation = policy.Enabled });
    }

    private static async Task<IResult> ResendAsync(EmailInput input, UserManager<IdentityUser> users,
        EmailRecoveryPolicy policy, IAccountEmailSender sender, HttpContext http)
    {
        SessionAccessTokens.NoStore(http.Response);
        if (!policy.Enabled) return Disabled();
        if (!ValidEmail(input.Email)) return BadInput();
        var user = await users.FindByEmailAsync(input.Email!);
        if (user is not null && !user.EmailConfirmed)
            await SendAsync(sender, http, user.Email!, "Subviora email verification",
                Encode(await users.GenerateEmailConfirmationTokenAsync(user)));
        return Results.Ok();
    }

    private static async Task<IResult> ConfirmAsync(ConfirmationInput input, UserManager<IdentityUser> users,
        AppDbContext db, EmailRecoveryPolicy policy, HttpContext http)
    {
        SessionAccessTokens.NoStore(http.Response);
        if (!policy.Enabled) return Disabled();
        if (!ValidEmail(input.Email) || Decode(input.Code) is not { } code) return InvalidCode();
        var user = await users.FindByEmailAsync(input.Email!);
        if (user is null || user.EmailConfirmed) return InvalidCode();
        // Confirmation and stamp invalidation commit together. Old unverified sessions
        // must never become valid again simply because the email is now confirmed.
        await using var tx = await db.Database.BeginTransactionAsync(http.RequestAborted);
        var confirmed = await users.ConfirmEmailAsync(user, code);
        if (!confirmed.Succeeded) return InvalidCode();
        var stamp = await users.UpdateSecurityStampAsync(user);
        if (!stamp.Succeeded) return InvalidCode();
        await tx.CommitAsync(http.RequestAborted);
        return Results.NoContent();
    }

    private static async Task<IResult> ForgotAsync(EmailInput input, UserManager<IdentityUser> users,
        EmailRecoveryPolicy policy, IAccountEmailSender sender, HttpContext http)
    {
        SessionAccessTokens.NoStore(http.Response);
        if (!policy.Enabled) return Disabled();
        if (!ValidEmail(input.Email)) return BadInput();
        var user = await users.FindByEmailAsync(input.Email!);
        if (user is not null && user.EmailConfirmed)
            await SendAsync(sender, http, user.Email!, "Subviora password reset",
                Encode(await users.GeneratePasswordResetTokenAsync(user)));
        return Results.Ok();
    }

    private static async Task<IResult> ResetAsync(ResetInput input, UserManager<IdentityUser> users,
        EmailRecoveryPolicy policy, HttpContext http)
    {
        SessionAccessTokens.NoStore(http.Response);
        if (!policy.Enabled) return Disabled();
        if (!ValidEmail(input.Email) || Decode(input.ResetCode) is not { } code || string.IsNullOrEmpty(input.NewPassword))
            return InvalidCode();
        var user = await users.FindByEmailAsync(input.Email!);
        if (user is null || !user.EmailConfirmed) return InvalidCode();
        // Validate the security-stamp-bound token before exposing password validation.
        if (!await users.VerifyUserTokenAsync(user, users.Options.Tokens.PasswordResetTokenProvider,
                UserManager<IdentityUser>.ResetPasswordTokenPurpose, code)) return InvalidCode();
        // Identity updates hash and security stamp atomically using optimistic concurrency.
        var result = await users.ResetPasswordAsync(user, code, input.NewPassword);
        if (result.Succeeded) return Results.NoContent();
        if (result.Errors.Any(e => e.Code is "InvalidToken" or "ConcurrencyFailure")) return InvalidCode();
        return Errors(result);
    }
}
