using System.Text.Json;
using System.Text.Json.Serialization;
using Dishpatch.PaymentProvider;
using Dishpatch.Shared;
using Dishpatch.Shared.Logging;
using Dishpatch.Shared.Settings;

const string ServiceName = "dishpatch-payment-provider";

try
{
    var builder = WebApplication.CreateSlimBuilder(args);
    builder.AddDishpatchDefaults(ServiceName);
    var reader = new SettingsReader(builder.Configuration);
    var latency = Latency.Read(reader);
    reader.ThrowIfInvalid();
    builder.Services.AddSingleton(latency);
    builder.Services.ConfigureHttpJsonOptions(json =>
    {
        json.SerializerOptions.RespectRequiredConstructorParameters = true;
        json.SerializerOptions.RespectNullableAnnotations = true;
        json.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false));
    });

    var app = builder.Build();
    app.UseDishpatchDefaults();
    app.UsePaymentFaults();
    app.MapPayments();

    await app.RunAsync();
    return 0;
}
catch (SettingsException exception)
{
    return StartupFailure.Report(ServiceName, exception);
}
