using Amazon;
using Amazon.KeyManagementService;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SubTrack.Api;
using System.Text.Json;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);
if (builder.Environment.IsProduction())
{
    builder.Logging.ClearProviders();
    builder.Logging.AddJsonConsole(options =>
    {
        options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
        options.UseUtcTimestamp = true;
        options.IncludeScopes = false;
    });
    builder.Logging.SetMinimumLevel(LogLevel.Information);
    builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
    builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning);
    // RequestTelemetry supplies a safe summary without raw URLs, SQL or exception messages.
    builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.None);
    builder.Logging.AddFilter("Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware", LogLevel.None);
    builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.None);
}
RequestInputPolicy.Configure(builder);
builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(
    builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Missing database connection")));
builder.Services.AddDataProtection()
    .SetApplicationName("Subviora")
    .PersistKeysToDbContext<AppDbContext>();

var kmsKeyArn = builder.Configuration["DataProtection:KmsKeyArn"];
var requireKms = builder.Environment.IsProduction() ||
    builder.Configuration.GetValue<bool>("DataProtection:RequireKms");
if (!string.IsNullOrWhiteSpace(kmsKeyArn))
{
    var arnParts = kmsKeyArn.Split(':');
    if (arnParts.Length != 6 || arnParts[0] != "arn" || arnParts[2] != "kms" ||
        string.IsNullOrWhiteSpace(arnParts[3]) || !arnParts[5].StartsWith("key/", StringComparison.Ordinal))
        throw new InvalidOperationException("DataProtection:KmsKeyArn must be a KMS key ARN (not an alias).");

    builder.Services.AddSingleton<IAmazonKeyManagementService>(_ =>
        new AmazonKeyManagementServiceClient(RegionEndpoint.GetBySystemName(arnParts[3])));
    builder.Services.AddSingleton(sp =>
        new KmsXmlCipher(sp.GetRequiredService<IAmazonKeyManagementService>(), kmsKeyArn));
    builder.Services.AddOptions<KeyManagementOptions>().Configure<KmsXmlCipher>((options, cipher) =>
        options.XmlEncryptor = new KmsXmlEncryptor(cipher));
}
builder.Services.AddSessionAuth();
builder.Services.AddAuthorization();
builder.Services.AddIdentityCore<IdentityUser>()
    .AddEntityFrameworkStores<AppDbContext>()
    .AddApiEndpoints();
builder.Services.AddPasswordHashingPolicy();
builder.Services.AddSesAccountRecovery(builder.Configuration);
builder.Services.AddAuthProtection(builder.Configuration, builder.Environment.IsProduction());
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(
    new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, false)));
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();
var app = builder.Build();
if (requireKms && string.IsNullOrWhiteSpace(kmsKeyArn))
    throw new InvalidOperationException("DataProtection:KmsKeyArn is required in production.");
if (app.Environment.IsProduction())
    app.UseMiddleware<RequestTelemetry>();
app.UseExceptionHandler();
app.UseForwardedHeaders();
app.UseRequestInputPolicy();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapHealthChecks("/health");
app.MapGroup("/api/auth")
    .WithMetadata(AuthProtectionPolicy.Marker)
    .MapSessionAuth();
app.MapSubscriptionEndpoints();
if (args.Contains("--migrate"))
{
    await using var scope = app.Services.CreateAsyncScope();

    var dbContext = scope.ServiceProvider
        .GetRequiredService<AppDbContext>();

    app.Logger.LogInformation("Database migration started.");

    await dbContext.Database.MigrateAsync();

    app.Logger.LogInformation("Database migration completed.");

    if (!string.IsNullOrWhiteSpace(kmsKeyArn))
        ValidateKmsKeyRing(app.Services, app.Logger);

    return;
}
if (!string.IsNullOrWhiteSpace(kmsKeyArn))
    ValidateKmsKeyRing(app.Services, app.Logger);

app.Run();

static void ValidateKmsKeyRing(IServiceProvider services, ILogger logger)
{
    var repository = services.GetRequiredService<IOptions<KeyManagementOptions>>().Value.XmlRepository
        ?? throw new InvalidOperationException("Missing Data Protection key repository.");

    // Existing plaintext keys must be handled explicitly, never silently accepted or deleted.
    void VerifyStoredKeys(bool requireAtLeastOne)
    {
        var keys = repository.GetAllElements().Where(element => element.Name.LocalName == "key").ToArray();
        if (keys.Any(key => !key.Descendants(KmsXmlCipher.EnvelopeName).Any() ||
                key.Descendants().Any(element => element.Name.LocalName == "masterKey")))
            throw new InvalidOperationException("Data Protection contains non-KMS-encrypted keys. Review the key ring before deployment.");
        if (requireAtLeastOne && keys.Length == 0)
            throw new InvalidOperationException("Data Protection did not persist an encrypted key.");
    }

    VerifyStoredKeys(requireAtLeastOne: false);

    // Verify the actual ECS task role, network path and configured KMS key.
    var cipher = services.GetRequiredService<KmsXmlCipher>();
    var probe = new System.Xml.Linq.XElement("probe", "data-protection-check");
    if (!System.Xml.Linq.XNode.DeepEquals(probe, cipher.Decrypt(cipher.Encrypt(probe))))
        throw new InvalidOperationException("KMS encryption round-trip failed.");

    var protector = services.GetRequiredService<IDataProtectionProvider>()
        .CreateProtector("Subviora.StartupCheck.v1");
    const string value = "data-protection-check";
    if (protector.Unprotect(protector.Protect(value)) != value)
        throw new InvalidOperationException("Data Protection round-trip failed.");

    VerifyStoredKeys(requireAtLeastOne: true);
    logger.LogInformation("KMS-backed Data Protection startup check passed.");
}
