using Dishpatch.Api.Auth;
using Dishpatch.Api.Commands;
using Dishpatch.Api.Endpoints;
using Dishpatch.Data;
using Dishpatch.Shared;
using Dishpatch.Shared.Logging;
using Dishpatch.Shared.Settings;

const string ServiceName = "dishpatch-api";

// The first word chooses the command; without one it is the API. "--name=value" is a setting (the
// tests use that form).
var command = args.Length > 0 && !args[0].StartsWith('-') ? args[0] : null;
try
{
    if (command is not null)
    {
        return await OperatorCommand.Run(ServiceName, command);
    }

    var builder = WebApplication.CreateSlimBuilder(args);
    builder.AddDishpatchDefaults(ServiceName);
    var reader = new SettingsReader(builder.Configuration);
    var database = DatabaseSettings.Read(reader, DatabaseRoles.Api, "DISHPATCH_DB_PASSWORD");
    var auth = AuthSettings.Read(reader);
    reader.ThrowIfInvalid();
    builder.Services.AddDishpatchDatabase(database, ServiceName);
    builder.Services.AddDishpatchAuth(auth);
    builder.Services.AddHttpContextAccessor();
    builder.Services.AddSingleton(TimeProvider.System);
    builder.Services.AddValidation(); // the [Range] and the like on the endpoints' parameters

    var app = builder.Build();
    app.UseDishpatchDefaults();
    app.UseAuthentication();
    app.UseAuthorization();

    // Closed by default: an endpoint is open only where it says AllowAnonymous.
    var api = app.MapGroup("/api").RequireAuthorization();
    api.MapGet("/version", () => TypedResults.Ok(ServiceVersion.Current)).AllowAnonymous();
    api.MapAccount();
    api.MapBoard();
    api.MapGroup("/admin").RequireAuthorization(Roles.Admin).MapAdminUsers();

    await app.RunAsync();
    return 0;
}
catch (SettingsException exception)
{
    return StartupFailure.Report(ServiceName, exception);
}
