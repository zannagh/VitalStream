// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Components;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Web.Credentials;
using VitalStream.Web.Webhooks;

namespace VitalStream.Web.Ui.Pages;

/// <summary>The webhooks page: every form runs the JSON route's handler behind the same checks (<see cref="PageActions"/>).</summary>
public partial class Webhooks
{
    private const string AlreadyUsed = "This form was already used. Nothing was made. Reload the page to start again.";

    private static readonly int[] Lifetimes = [30, 90, 180, 365];

    private static readonly string[] Groups = [.. Enum.GetValues<TypeGroup>().Select(TypeGroupNames.NameOf)];

    private IReadOnlyList<WebhookView> webhooks = [];
    private IReadOnlyList<WebhookDeliveryView>? log;
    private HashSet<string> chosen = [];
    private CreatedWebhookView? created;
    private string? nonce;
    private string? error;
    private bool stepUpNeeded;

    [CascadingParameter]
    private HttpContext Http { get; set; } = null!;

    [SupplyParameterFromQuery]
    private string? Done { get; set; }

    [SupplyParameterFromQuery(Name = "delete")]
    private Guid? DeleteId { get; set; }

    [SupplyParameterFromQuery(Name = "rotate")]
    private Guid? RotateId { get; set; }

    [SupplyParameterFromQuery(Name = "log")]
    private Guid? LogId { get; set; }

    [SupplyParameterFromQuery(Name = "location")]
    private Guid? LocationId { get; set; }

    [SupplyParameterFromForm(FormName = "create")]
    private string? Name { get; set; }

    [SupplyParameterFromForm(FormName = "create")]
    private string? Url { get; set; }

    [SupplyParameterFromForm(FormName = "create")]
    private string? PublicKey { get; set; }

    [SupplyParameterFromForm(FormName = "create")]
    private int? Days { get; set; }

    // Drawn with the page, after any handler ran, so a form sent again finds its number spent.
    private string Nonce => nonce ??= Nonces.Issue(Viewer.SessionId ?? Guid.Empty);

    private string? DoneText => Done switch
    {
        "deleted" => "The webhook was deleted.",
        "leaked" => "The webhook was deleted, and all your data groups got new keys.",
        "pause" => "The webhook is paused.",
        "resume" => "The webhook sends again, from where it stopped.",
        "ping" => "A test ping was queued. Look at the deliveries in a few seconds.",
        "again" => "It will be sent again in a few seconds.",
        "location" => "From now on it sends the location records you chose.",
        _ => null,
    };

    protected override async Task OnInitializedAsync()
    {
        await LoadAsync();
        if (Find(LogId) is { } hook)
        {
            var listed = await WebhookDeliveryEndpoints.ListAsync(hook.Id, Viewer, Contexts, Http.RequestAborted);
            log = PageOutcome.From(listed).Value as IReadOnlyList<WebhookDeliveryView>;
        }
    }

    private WebhookView? Find(Guid? id) => webhooks.FirstOrDefault(h => h.Id == id);

    private async Task LoadAsync()
    {
        var listed = await WebhookEndpoints.ListAsync(Viewer, Contexts, Gate, Time, Http.RequestAborted);
        webhooks = PageOutcome.From(listed).Value as IReadOnlyList<WebhookView> ?? [];
    }

    private async Task CreateAsync()
    {
        chosen = [.. Http.Request.Form["Groups"].OfType<string>()];
        var invalid = chosen.Count == 0 ? "Choose at least one data group it sends." : null;
        invalid ??= RestrictedGroups.Unconfirmed(chosen, Http.Request.Form) is { } noun ? $"Confirm that the webhook may send your {noun}." : null;
        string?[]? events = null;
        int? collect = null;
        if (chosen.Contains("location"))
        {
            (events, collect) = LocationChoice();
        }

        var request = new WebhookRequest(
            Name, Url, PublicKey, [.. chosen], Days is null or 0 ? null : Days, RestrictedGroups.Confirmed(Http.Request.Form), events, collect);
        if (await IssueAsync(invalid, serverKeys: false, () => WebhookEndpoints.CreateAsync(Http, request, Viewer, Vault, Issuer, PhoneKeyed, Http.RequestAborted)))
        {
            (chosen, Name, Url, PublicKey) = ([], null, null, null);
        }
    }

    private Task<bool> RotateAsync() =>
        IssueAsync(null, serverKeys: true, () => WebhookEndpoints.RotateAsync(Http, Field("Webhook"), new WebhookRotation(Http.Request.Form["PublicKey"]), Viewer, Vault, Lifecycle, Http.RequestAborted));

    private async Task<bool> IssueAsync(string? invalid, bool serverKeys, Func<Task<IResult>> handler)
    {
        if (invalid is null && !Nonces.TrySpend(Viewer.SessionId ?? Guid.Empty, Http.Request.Form["Nonce"]))
        {
            invalid = AlreadyUsed;
        }

        if (invalid is not null)
        {
            error = invalid;
            return false;
        }

        var outcome = serverKeys ? await Actions.ServerKeysStepUpAsync(Http, handler) : await Actions.StepUpAsync(Http, handler);
        if (outcome.Value is CreatedWebhookView view)
        {
            created = view;
            await LoadAsync();
            return true;
        }

        var message = outcome.Status switch
        {
            StatusCodes.Status400BadRequest => "Give it a name, an address that starts with https:// on an allowed port (normally 443 or 8443), the receiver's public key, and at least one group.",
            StatusCodes.Status404NotFound => "That webhook does not exist.",
            StatusCodes.Status409Conflict => "Your keys changed meanwhile, or the webhook failed an integrity check. Sign in with your passkey again and retry.",
            StatusCodes.Status429TooManyRequests => "Too many webhooks or new secrets today. Try again tomorrow.",
            StatusCodes.Status422UnprocessableEntity => "You have the most webhooks an account can have. Delete one first.",
            var status => CommonMessages.For(status),
        };
        Refuse(outcome, message);
        return false;
    }

    private async Task DeleteAsync()
    {
        var reason = Http.Request.Form["Reason"].ToString();
        var leaked = reason == RevokeRequest.Leaked;
        Task<IResult> Delete() => WebhookEndpoints.DeleteAsync(Field("Webhook"), new RevokeRequest(reason), Viewer, Time, Deletion, Http.RequestAborted);
        var outcome = leaked ? await Actions.StepUpAsync(Http, Delete) : await Actions.PostAsync(Http, Delete);
        Finish(outcome, leaked ? "leaked" : "deleted", "It was stopped, but deleting it could not be finished. If it is still listed, sign in with your passkey again and delete it again. If that does not help, or it is no longer listed, replace all your keys.");
    }

    private async Task ActAsync()
    {
        var parts = Http.Request.Form["Act"].ToString().Split(':');
        var id = parts.Length == 2 && Guid.TryParse(parts[1], out var parsed) ? parsed : Guid.Empty;
        var outcome = parts[0] switch
        {
            "pause" => await Actions.PostAsync(Http, () => WebhookEndpoints.PauseAsync(id, Viewer, Lifecycle, Http.RequestAborted)),
            "resume" => await Actions.ServerKeysStepUpAsync(Http, () => WebhookEndpoints.ResumeAsync(id, Viewer, Lifecycle, Http.RequestAborted)),
            "ping" => await Actions.PostAsync(Http, () => WebhookDeliveryEndpoints.PingAsync(id, Viewer, Manual, Http.RequestAborted)),
            _ => new PageOutcome(StatusCodes.Status400BadRequest, null),
        };
        Finish(outcome, parts[0], "That could not be done. A stopped webhook needs a new secret first.");
    }

    private async Task RedeliverAsync()
    {
        var outcome = await Actions.PostAsync(
            Http,
            () => WebhookDeliveryEndpoints.RedeliverAsync(LogId ?? Guid.Empty, Field("Delivery"), Viewer, Manual, Http.RequestAborted));
        Finish(outcome, "again", "That could not be sent again. The webhook must be active.");
    }

    private async Task SetLocationAsync()
    {
        var (events, collect) = LocationChoice();
        var outcome = await Actions.PostAsync(
            Http,
            () => WebhookEndpoints.SetLocationEventsAsync(Field("Webhook"), new WebhookLocationChoice(events, collect), Viewer, Time, Lifecycle, Http.RequestAborted));
        if (outcome.Status == StatusCodes.Status403Forbidden)
        {
            // Adding a type needs the owner's step-up; leaving one out does not.
            stepUpNeeded = true;
            return;
        }

        Finish(outcome, "location", "That could not be saved.");
    }

    // The form's choice, the default when it names none; a collect window only counts with track points.
    private (string?[]? Events, int Collect) LocationChoice()
    {
        var text = Http.Request.Form["Events"].ToString();
        string?[]? events = text.Length == 0 ? null : text.Split(',');
        var collect = events?.Contains("track") == true && int.TryParse(Http.Request.Form["Collect"], out var minutes) ? minutes : 0;
        return (events, collect);
    }

    private Guid Field(string name) => Guid.TryParse(Http.Request.Form[name], out var id) ? id : Guid.Empty;

    private void Finish(PageOutcome outcome, string done, string conflict)
    {
        if (outcome.Succeeded)
        {
            Navigation.NavigateTo("/webhooks?done=" + done);
            return;
        }

        var message = outcome.Status switch
        {
            StatusCodes.Status404NotFound => "That webhook or delivery does not exist.",
            StatusCodes.Status409Conflict => conflict,
            StatusCodes.Status429TooManyRequests => "Too many at once. Wait a minute and try again.",
            var status => CommonMessages.For(status),
        };
        Refuse(outcome, message);
    }

    private void Refuse(PageOutcome outcome, string message)
    {
        stepUpNeeded = outcome.StepUpRequired;
        error = stepUpNeeded ? null : outcome.PhoneKeys ? CommonMessages.PhoneKeys : message;
    }
}
