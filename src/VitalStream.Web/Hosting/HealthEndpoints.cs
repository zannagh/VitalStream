// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Diagnostics.HealthChecks;

namespace VitalStream.Web.Hosting;

/// <summary>
/// <c>/alive</c> says the process answers; <c>/health</c> (and the older <c>/healthz</c>) runs every check.
/// All of them return only the status word.
/// </summary>
public static class HealthEndpoints
{
    public const string Alive = "/alive";

    public const string Health = "/health";

    public const string Legacy = "/healthz";

    public static bool IsHealthPath(PathString path)
    {
        return path == Alive || path == Health || path == Legacy;
    }

    public static void MapVitalStreamHealthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // Liveness must not depend on a database or another service, or an outage there restarts the container.
        endpoints.MapHealthChecks(Alive, new HealthCheckOptions { Predicate = _ => false });
        endpoints.MapHealthChecks(Health);
        endpoints.MapHealthChecks(Legacy);
    }
}
