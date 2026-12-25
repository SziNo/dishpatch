using Dishpatch.Shared;
using Dishpatch.Shared.Logging;
using Dishpatch.Shared.Settings;

const string ServiceName = "dishpatch-api";

try
{
    var builder = WebApplication.CreateSlimBuilder(args);
    builder.AddDishpatchDefaults(ServiceName);

    var app = builder.Build();
    app.UseDishpatchDefaults();

    var api = app.MapGroup("/api");
    api.MapGet("/version", () => TypedResults.Ok(ServiceVersion.Current));

    await app.RunAsync();
    return 0;
}
catch (SettingsException exception)
{
    return StartupFailure.Report(ServiceName, exception);
}
