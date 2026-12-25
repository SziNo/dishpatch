using Dishpatch.Data;
using Dishpatch.DispatchWorker;
using Dishpatch.Messaging;
using Dishpatch.Shared;
using Dishpatch.Shared.Logging;
using Dishpatch.Shared.Settings;

const string ServiceName = "dishpatch-dispatch-worker";

try
{
    var builder = WebApplication.CreateSlimBuilder(args);
    builder.AddDishpatchDefaults(ServiceName, isWorker: true);
    var reader = new SettingsReader(builder.Configuration);
    var database = DatabaseSettings.Read(reader, DatabaseRoles.Dispatch, "DISHPATCH_DB_PASSWORD");
    var queues = QueueSettings.Read(reader, consumes: QueueInfo.Dispatch, sends: [QueueInfo.Status]);
    var speed = SimulationSpeed.Read(reader);
    reader.ThrowIfInvalid();
    builder.Services.AddDishpatchDatabase(database, ServiceName);
    builder.Services.AddMessaging<DispatchMessages>(queues, DatabaseSchemas.Dispatch, readyNeedsQueue: true);
    builder.Services.AddSingleton(speed);
    builder.Services.AddHostedService<Couriers>();

    var app = builder.Build();
    app.UseDishpatchDefaults();
    await app.RunAsync();
    return 0;
}
catch (SettingsException exception)
{
    return StartupFailure.Report(ServiceName, exception);
}
