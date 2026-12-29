// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Web.Api;
using VitalStream.Web.Hosting;
using VitalStream.Web.Identity;
using VitalStream.Web.Logging;
using VitalStream.Web.Maps;
using VitalStream.Web.PhoneSetup;
using VitalStream.Web.Security;
using VitalStream.Web.Sync;
using VitalStream.Web.Telemetry;
using VitalStream.Web.Ui;

CrashExit.Register();

if (args is [MigrateCommand.Name])
{
    await MigrateCommand.RunAsync();
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.AddVitalStreamLogging();
builder.AddVitalStreamHosting();
builder.AddVitalStreamTelemetry();
builder.AddVitalStreamIdentity();
builder.AddVitalStreamUi();
builder.AddVitalStreamMap();
builder.Services.AddVitalStreamApiDocument();

var app = builder.Build();

// Order matters: the headers cover every response, the request log sees the final status, and the exception
// boundary keeps exceptions from everything below it out of responses.
app.UseVitalStreamForwardedHeaders();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseMiddleware<RequestLogMiddleware>();
app.UseMiddleware<ExceptionBoundaryMiddleware>();
app.UseMiddleware<TraceRefusalMiddleware>();
app.UseMiddleware<HostCheckMiddleware>();
app.UseMiddleware<InternalPortMiddleware>();
app.UseMiddleware<RequireHttpsMiddleware>();
app.UseMiddleware<OriginCheckMiddleware>();
app.UseVitalStreamIdentity();
app.UseMiddleware<ReaderDeletionMiddleware>();
app.UseMiddleware<PageAccessMiddleware>();
app.UseMiddleware<PendingSetupMiddleware>();
app.MapVitalStreamHealthEndpoints();
app.MapVitalStreamIdentityEndpoints();
app.MapVitalStreamSyncEndpoints();
app.MapVitalStreamApiEndpoints();
app.MapVitalStreamUi();

await app.RunAsync();
