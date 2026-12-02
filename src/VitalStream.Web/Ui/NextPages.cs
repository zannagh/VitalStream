// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Ui;

/// <summary>
/// Where the unlock page may go afterwards. A request names one of these keys, never an address, so it cannot send the
/// visitor anywhere else.
/// </summary>
public static class NextPages
{
    public static string After(string? key, string fallback) => key switch
    {
        "data" => "/data",
        "context" => "/context",
        "security-context" => "/security/context",
        "devices" => "/devices",
        "api-access" => "/api-access",
        "webhooks" => "/webhooks",
        "webhook-keys" => "/webhooks/keys",
        "security" => "/security",
        "security-keys" => "/security/keys",
        "security-export" => "/security/export",
        _ => fallback,
    };
}
