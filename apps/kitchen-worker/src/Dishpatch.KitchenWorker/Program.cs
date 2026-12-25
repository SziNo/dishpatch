using Dishpatch.Data;
using Dishpatch.KitchenWorker;
using Dishpatch.Messaging;
using Dishpatch.Shared;
using Dishpatch.Shared.Logging;
using Dishpatch.Shared.Settings;

const string ServiceName = "dishpatch-kitchen-worker";

try
{
    var builder = WebApplication.CreateSlimBuilder(args);
    builder.AddDishpatchDefaults(ServiceName, isWorker: true);
    var reader = new SettingsReader(builder.Configuration);
    var database = DatabaseSettings.Read(reader, DatabaseRoles.Kitchen, "DISHPATCH_DB_PASSWORD");
    var queues = QueueSettings.Read(reader, consumes: QueueInfo.Kitchen, sends: [QueueInfo.Dispatch, QueueInfo.Status]);
    var speed = SimulationSpeed.Read(reader);
    var staff = StaffWait.Read(reader);
    reader.ThrowIfInvalid();
    builder.Services.AddDishpatchDatabase(database, ServiceName);
    builder.Services.AddMessaging<KitchenMessages>(queues, DatabaseSchemas.Kitchen, readyNeedsQueue: true);
    builder.Services.AddSingleton(speed);
    builder.Services.AddSingleton(staff);
    builder.Services.AddSingleton<Tickets>();
    builder.Services.AddHostedService<Kitchen>();

    var app = builder.Build();
    app.UseDishpatchDefaults();
    await app.RunAsync();
    return 0;
}
catch (SettingsException exception)
{
    return StartupFailure.Report(ServiceName, exception);
}
