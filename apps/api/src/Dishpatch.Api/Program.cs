using System.Text.Json.Serialization;
using Dishpatch.Api.Auth;
using Dishpatch.Api.Caching;
using Dishpatch.Api.Commands;
using Dishpatch.Api.Endpoints;
using Dishpatch.Api.Faults;
using Dishpatch.Api.Live;
using Dishpatch.Api.Orders;
using Dishpatch.Api.Payments;
using Dishpatch.Api.Restaurants;
using Dishpatch.Data;
using Dishpatch.Messaging;
using Dishpatch.Shared;
using Dishpatch.Shared.Logging;
using Dishpatch.Shared.Settings;

const string ServiceName = "dishpatch-api";

// The first word chooses the command; without one it is the API. "--name=value" is a setting (the
// tests use that form).
var command = args.Length > 0 && !args[0].StartsWith('-') ? args[0] : null;
try
{
    if (command == SalesReport.Command)
    {
        return await SalesReport.Run();
    }

    if (command is not null)
    {
        return await OperatorCommand.Run(ServiceName, command);
    }

    var builder = WebApplication.CreateSlimBuilder(args);
    builder.AddDishpatchDefaults(ServiceName);
    var reader = new SettingsReader(builder.Configuration);
    var database = DatabaseSettings.Read(reader, DatabaseRoles.Api, "DISHPATCH_DB_PASSWORD");
    var auth = AuthSettings.Read(reader);
    var cache = CacheSettings.Read(reader);
    var payment = PaymentSettings.Read(reader);
    // It also measures the workers' queues: when a worker is down, somebody must still see its queue grow.
    var queues = QueueSettings.Read(
        reader, consumes: QueueInfo.Status, sends: [QueueInfo.Kitchen], QueueInfo.Kitchen, QueueInfo.Dispatch);
    var timeZone = reader.TimeZone("DISHPATCH_TIME_ZONE", "Europe/Budapest");
    reader.ThrowIfInvalid();
    builder.Services.AddDishpatchDatabase(database, ServiceName);
    builder.Services.AddDishpatchAuth(auth);
    builder.Services.AddHttpContextAccessor();
    builder.Services.AddScoped<AuditLog>();
    builder.Services.AddSingleton(TimeProvider.System);
    builder.Services.AddSingleton(services => new CityClock(services.GetRequiredService<TimeProvider>(), timeZone));
    builder.Services.AddSingleton(cache);
    builder.Services.AddSingleton<Valkey>();
    builder.Services.AddHostedService(services => services.GetRequiredService<Valkey>());
    builder.Services.AddSingleton<MenuCache>();
    builder.Services.AddLive(cache);
    builder.Services.AddApiFaults();
    builder.Services.AddPayments(payment);
    builder.Services.AddScoped<CartStore>();
    builder.Services.AddScoped<Checkout>();
    builder.Services.AddMessaging<StatusMessages>(queues, DatabaseSchemas.Api, readyNeedsQueue: false);
    builder.Services.AddHostedService<AbandonedOrders>();
    builder.Services.AddHostedService<Settlements>();
    builder.Services.AddScoped<BoardWatch>();
    builder.Services.AddScoped<BoardActions>();
    builder.Services.AddValidation(); // the [Range] and the like on the endpoints' parameters
    builder.Services.ConfigureHttpJsonOptions(json =>
    {
        // A field left out, or a null where there must be a value, is a 400 and not a silent default.
        json.SerializerOptions.RespectRequiredConstructorParameters = true;
        json.SerializerOptions.RespectNullableAnnotations = true;
        json.SerializerOptions.NumberHandling = JsonNumberHandling.Strict; // "2" is not 2
        json.SerializerOptions.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false));
    });

    // The frontend's types come from this document (api/openapi.json). It is not served in production:
    // nobody needs it there.
    builder.Services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
    {
        document.Info = new() { Title = "Dishpatch", Version = "1" };
        document.Servers = null;
        return Task.CompletedTask;
    }));

    var app = builder.Build();
    app.UseDishpatchDefaults();
    app.UseApiFaults();
    app.UseAuthentication();
    app.UseAuthorization();

    // Closed by default: an endpoint is open only where it says AllowAnonymous.
    var api = app.MapGroup("/api").RequireAuthorization();
    api.MapGet("/version", () => TypedResults.Ok(ServiceVersion.Current)).AllowAnonymous();
    api.MapAccount();
    api.MapRestaurants();
    api.MapOrders();
    api.MapBoard();
    var admin = api.MapGroup("/admin").RequireAuthorization(Roles.Admin);
    admin.MapAdminUsers();
    admin.MapAdminMenus();
    admin.MapAdminOverview();
    app.MapLive();
    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi().AllowAnonymous();
    }

    await app.RunAsync();
    return 0;
}
catch (SettingsException exception)
{
    return StartupFailure.Report(ServiceName, exception);
}
