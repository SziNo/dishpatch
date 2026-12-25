using Dishpatch.Api.Live;
using Dishpatch.Shared.Http;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Dishpatch.Api.Auth;

/// <summary>The groups in the token that mean something here. Everyone who is signed in is a customer.</summary>
internal static class Roles
{
    public const string Customer = "customer";
    public const string Staff = "staff";
    public const string Admin = "admin";
}

internal static class AuthExtensions
{
    public static void AddDishpatchAuth(this IServiceCollection services, AuthSettings settings)
    {
        services.AddSingleton(settings);
        services.AddScoped<CurrentUser>();
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.MetadataAddress = settings.MetadataUrl.OriginalString;
            options.RequireHttpsMetadata = settings.MetadataUrl.Scheme == Uri.UriSchemeHttps;
            options.BackchannelTimeout = TimeSpan.FromSeconds(5);
            options.MapInboundClaims = false; // keep the names of the token ("sub", not a long URL)
            options.IncludeErrorDetails = false; // a client learns that the token is bad, not why
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = settings.Issuer.OriginalString,
                // The key set decides which key, this decides how: no "none", and no HMAC with a public key.
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                AudienceValidator = (_, token, _) => HasAudience(token, settings),
                ClockSkew = TimeSpan.FromSeconds(30),
                NameClaimType = JwtRegisteredClaimNames.Sub,
                RoleClaimType = settings.GroupsClaim,
            };
            options.Events = new JwtBearerEvents { OnAuthenticationFailed = Failed, OnMessageReceived = ReadLiveToken };
        });
        services.AddAuthorizationBuilder()
            .AddPolicy(Roles.Staff, policy => policy.RequireRole(Roles.Staff))
            .AddPolicy(Roles.Admin, policy => policy.RequireRole(Roles.Admin));
    }

    /// <summary>
    /// A browser cannot send a header with a WebSocket, so SignalR puts the token into the URL. Only
    /// the live connection may do that: a URL is written into many logs.
    /// </summary>
    private static Task ReadLiveToken(MessageReceivedContext context)
    {
        if (context.HttpContext.Request.Path == LiveExtensions.Path)
        {
            context.Token = context.Request.Query["access_token"];
        }

        return Task.CompletedTask;
    }

    private static bool HasAudience(SecurityToken token, AuthSettings settings) =>
        token is JsonWebToken jwt
        && jwt.Claims.Any(claim => claim.Type == settings.AudienceClaim && claim.Value == settings.Audience);

    /// <summary>
    /// A bad token is a 401. But the token also "fails" when the provider's keys could never be read,
    /// and that is not the client's fault: with a 401 the frontend would send it to sign in again and
    /// again. So ask for the keys here. They are cached: once read, this costs nothing.
    /// </summary>
    private static async Task Failed(AuthenticationFailedContext context)
    {
        try
        {
            await context.Options.ConfigurationManager!.GetConfigurationAsync(context.HttpContext.RequestAborted);
        }
        catch (InvalidOperationException exception)
        {
            throw new DependencyUnavailableException("The identity provider", exception);
        }
    }
}
