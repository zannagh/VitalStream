// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>Puts an endpoint behind the owner's step-up (see <see cref="OwnerStepUpFilter"/>).</summary>
public static class StepUpRoutes
{
    public static RouteHandlerBuilder RequireOwnerStepUp(this RouteHandlerBuilder endpoint) =>
        endpoint.AddEndpointFilter(new OwnerStepUpFilter());
}
