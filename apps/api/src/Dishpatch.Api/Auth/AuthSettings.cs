using Dishpatch.Shared.Settings;

namespace Dishpatch.Api.Auth;

/// <summary>
/// The OpenID Connect provider, whichever it is. Providers differ in two claims, so both are
/// settings: Keycloak writes the audience into "aud" and the groups into "groups"; an access token
/// of Cognito has no "aud" at all, its "client_id" names the app, and the groups are in "cognito:groups".
/// </summary>
internal sealed record AuthSettings(
    Uri Issuer, Uri MetadataUrl, string Audience, string AudienceClaim, string GroupsClaim, string ClientId, string Scope)
{
    public static AuthSettings Read(SettingsReader reader)
    {
        // The issuer is compared with the token as text, so it is used exactly as it was written.
        var issuer = reader.OptionalHttpUrl("DISHPATCH_AUTH_ISSUER");
        reader.Require(issuer is not null, "DISHPATCH_AUTH_ISSUER must be set");
        issuer ??= new Uri("http://not-set.example.com");
        return new AuthSettings(
            issuer,
            reader.OptionalHttpUrl("DISHPATCH_AUTH_METADATA_URL")
                ?? new Uri(issuer.OriginalString.TrimEnd('/') + "/.well-known/openid-configuration"),
            reader.Required("DISHPATCH_AUTH_AUDIENCE"),
            reader.WithDefault("DISHPATCH_AUTH_AUDIENCE_CLAIM", "aud"),
            reader.WithDefault("DISHPATCH_AUTH_GROUPS_CLAIM", "groups"),
            reader.Required("DISHPATCH_AUTH_CLIENT_ID"),
            reader.WithDefault("DISHPATCH_AUTH_SCOPE", "openid profile"));
    }
}
