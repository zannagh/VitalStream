// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>Puts an endpoint behind the owner's step-up (<see cref="OwnerStepUpFilter"/>) or the phone-keys refusal.</summary>
public static class StepUpRoutes
{
    public static RouteHandlerBuilder RequireOwnerStepUp(this RouteHandlerBuilder endpoint) =>
        endpoint.AddEndpointFilter(new OwnerStepUpFilter());

    /// <summary>Refuses an account whose phone holds the keys first (<see cref="PhoneKeysFilter"/>), then asks for the step-up.</summary>
    public static RouteHandlerBuilder RequireServerKeysAndStepUp(this RouteHandlerBuilder endpoint) =>
        endpoint.AddEndpointFilter(new PhoneKeysFilter()).AddEndpointFilter(new OwnerStepUpFilter());
}
