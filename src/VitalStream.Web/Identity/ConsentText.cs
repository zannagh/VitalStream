// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Web.Configuration;

namespace VitalStream.Web.Identity;

/// <summary>
/// The explicit consent to processing health data (GDPR Art. 9(2)(a)) asked for at account setup, and what this server
/// stores and sees (docs/privacy.md says the same at more length). A new wording needs a new <see cref="Version"/>,
/// which is what the account records; the operator's details from <see cref="ConsentOptions"/> are filled in and do not.
/// </summary>
public static class ConsentText
{
    public const string Version = "2026-12-29";

    /// <summary>Who the text names when the operator has not configured a name.</summary>
    public const string NeutralOperator = "the operator of this server";

    /// <summary>The text as paragraphs, without the link to the operator's privacy policy.</summary>
    public static IReadOnlyList<string> Paragraphs(ConsentOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var name = Trimmed(options.OperatorName);
        return
        [
            "By agreeing, you consent to this server storing health data about you that your iPhone uploads (GDPR Art. 9(2)(a)). " +
            "This text says what that means.",
            $"Who is responsible: {(name is null ? NeutralOperator : $"{name}, the operator of this server")}. " +
            "They run this server and decide how it is hosted and backed up. They may be someone other than the authors of VitalStream.",
            "What the server cannot see: your iPhone seals every record before uploading it, using keys your iPhone controls. " +
            "The server stores public keys and locked copies of private keys it cannot open. " +
            "The server stores these records from your iPhone sealed and cannot read their values. Only your iPhone, and what you " +
            "approve from it, can open them. When you read your data in a browser, the page that opens it comes from this server.",
            "What the server can see: for each record its type (such as heart rate), its start and end time, its size, when it " +
            "was uploaded and from which of your phones; how many records you store and how much space they take; your account " +
            "name, passkeys, phones (model and iOS version), API keys by name, webhooks by address, the rough network each API " +
            "key is used from, and the security notices about your account. With Sign in with Apple, also your Apple ID's identifier " +
            "and the e-mail address Apple shares. When a program you gave write access sends a value through the API, " +
            "the server receives it in readable form, checks it, and encrypts it for your iPhone before storing it. " +
            "For API writes and deletes, it stores readable details: the operation, data type, start and end times for a write, " +
            "record ID for a delete, which program asked, and the request status.",
            "Location and device events are off unless you turn them on. They are sealed and padded to one size. The server sees " +
            "their kind and time to the minute. Workout routes uploaded from Health are sealed like other health records, and " +
            "the server sees their start and end times. If the operator set up a map, your browser loads its images " +
            "from the map service they chose when you ask for them, and that service learns roughly which areas you look at.",
            "The server's own logs hold no IP addresses and no health data. The network in front of the server may log IP " +
            "addresses; that is up to the operator.",
            "Records stay until they are deleted. You can delete your account under Security: it is deleted 7 days later, " +
            "and until then you can cancel. Deleting it is how you withdraw this consent. An account whose setup is not " +
            "finished within 7 days is deleted. Copies of the database in the operator's backups keep deleted data as long " +
            "as those copies are kept; the records in them stay sealed.",
            "This server cannot export your account yet. Your health records also stay in Apple Health on your iPhone.",
            "VitalStream is not a medical device. Do not use it to diagnose or treat anything, or in an emergency.",
            $"Questions about this server or your data, and requests under data protection law, go to {Contact(options)}.",
        ];
    }

    /// <summary>The whole text as plain text, paragraphs separated by blank lines, with the privacy policy link if any.</summary>
    public static string Text(ConsentOptions options)
    {
        var paragraphs = Paragraphs(options);
        return PrivacyPolicyLink(options) is { } link
            ? string.Join("\n\n", [.. paragraphs, $"The operator's privacy policy: {link}"])
            : string.Join("\n\n", paragraphs);
    }

    /// <summary>The operator's privacy policy, if configured as an absolute https link; null otherwise.</summary>
    public static string? PrivacyPolicyLink(ConsentOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return Uri.TryCreate(Trimmed(options.PrivacyPolicyUrl), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            ? uri.AbsoluteUri
            : null;
    }

    private static string Contact(ConsentOptions options) => (Trimmed(options.OperatorName), Trimmed(options.OperatorContact)) switch
    {
        (null, null) => NeutralOperator,
        (null, { } contact) => $"{NeutralOperator} at {contact}",
        ({ } name, null) => name,
        ({ } name, { } contact) => $"{name} at {contact}",
    };

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
