// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Configuration;

/// <summary>
/// Settings under <c>VitalStream:Consent</c>: who runs this server, as the consent text names them. All optional; without
/// them the text speaks of "the operator of this server". Changing them needs no new consent: the version covers the wording.
/// </summary>
public sealed class ConsentOptions
{
    public const string SectionName = "VitalStream:Consent";

    /// <summary>Gets or sets the name of the person or organisation that runs this server.</summary>
    public string? OperatorName { get; set; }

    /// <summary>Gets or sets how to reach them about this server and the data on it, such as an e-mail address.</summary>
    public string? OperatorContact { get; set; }

    /// <summary>Gets or sets a link to the operator's own privacy policy. Only https links are shown.</summary>
    public string? PrivacyPolicyUrl { get; set; }
}
