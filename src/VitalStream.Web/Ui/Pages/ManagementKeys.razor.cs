// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Components;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Web.Credentials;
using VitalStream.Web.Webhooks;

namespace VitalStream.Web.Ui.Pages;

/// <summary>Making, listing and revoking management keys, with the checks of the JSON routes (<see cref="PageActions"/>).</summary>
public partial class ManagementKeys
{
    private static readonly string[] Groups = [.. Enum.GetValues<TypeGroup>().Select(TypeGroupNames.NameOf)];

    private IReadOnlyList<ManagementKeyView> keys = [];
    private HashSet<string> chosen = [];
    private CreatedCredentialView? created;
    private string? nonce;
    private string? error;
    private bool stepUpNeeded;
    private bool phoneKeyedAccount;

    [CascadingParameter]
    private HttpContext Http { get; set; } = null!;

    [SupplyParameterFromQuery]
    private string? Done { get; set; }

    [SupplyParameterFromQuery(Name = "revoke")]
    private Guid? RevokeId { get; set; }

    private string Nonce => nonce ??= Nonces.Issue(Viewer.SessionId ?? Guid.Empty);

    private string? DoneText => Done switch
    {
        "revoked" => "The management key was revoked.",
        "leaked" => phoneKeyedAccount
            ? "The management key was revoked and every webhook it made was stopped."
            : "The management key was revoked, its webhooks were stopped, and all your data groups got new keys.",
        _ => null,
    };

    private string StepUpText => phoneKeyedAccount
        ? "Making one needs a passkey sign-in at most 10 minutes old. Webhooks it makes wait for your phone's approval."
        : "Making one needs your passphrase typed within the last 10 minutes.";

    protected override async Task OnInitializedAsync()
    {
        phoneKeyedAccount = await PhoneKeyed.IsAsync(Http.RequestAborted);
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        var listed = await ManagementKeyEndpoints.ListAsync(Viewer, Contexts, Guard, Time, Http.RequestAborted);
        keys = PageOutcome.From(listed).Value as IReadOnlyList<ManagementKeyView> ?? [];
    }

    private async Task CreateAsync()
    {
        var form = Http.Request.Form;
        chosen = [.. form["Groups"].OfType<string>()];
        var request = new ManagementKeyRequest(
            form["Name"], form["Manage"] == "yes", form["Deliveries"] == "yes", [.. chosen], int.TryParse(form["Hours"], out var hours) ? hours : null, form["PublicKey"], RestrictedGroups.Confirmed(form));
        error = RestrictedGroups.Unconfirmed(chosen, form) is { } noun ? $"Confirm that its webhooks may send your {noun}."
            : request.Scopes() is null ? "Choose what it may do and at least one data group."
            : !ClientPublicKey.TryParse(request.PublicKey, out _) ? "The public key is not valid. Paste the line the key pair command printed."
            : Nonces.TrySpend(Viewer.SessionId ?? Guid.Empty, form["Nonce"]) ? null
            : "This form was already used. Nothing was made. Reload the page to start again.";
        if (error is not null)
        {
            return;
        }

        var outcome = await Actions.OwnerStepUpAsync(
            Http,
            () => ManagementKeyEndpoints.CreateAsync(Http, request, Viewer, Issuer, PhoneIssuer, PhoneKeyed, Http.RequestAborted));
        if (outcome.Value is CreatedCredentialView view)
        {
            (created, chosen) = (view, []);
            await LoadAsync();
            return;
        }

        Refuse(outcome, "Give it a name. If your keys changed or this session is locked, unlock again and retry.");
    }

    private async Task RevokeAsync()
    {
        var reason = Http.Request.Form["Reason"].ToString();
        var leaked = reason == RevokeRequest.Leaked;
        var id = Guid.TryParse(Http.Request.Form["Key"], out var parsed) ? parsed : Guid.Empty;
        Task<IResult> Revoke() => CredentialEndpoints.RevokeAsync(id, new RevokeRequest(reason), Viewer, Vault, Revocation, PhoneKeyed, Time, Http.RequestAborted);
        var outcome = leaked ? await Actions.OwnerStepUpAsync(Http, Revoke) : await Actions.PostAsync(Http, Revoke);
        if (outcome.Succeeded)
        {
            Navigation.NavigateTo("/webhooks/keys?done=" + (leaked ? "leaked" : "revoked"));
            return;
        }

        Refuse(outcome, "It may be revoked, but a data group could not get a new key. Unlock again and revoke it again.");
    }

    private void Refuse(PageOutcome outcome, string message)
    {
        stepUpNeeded = outcome.StepUpRequired;
        error = stepUpNeeded ? null : outcome.Status is StatusCodes.Status400BadRequest or StatusCodes.Status409Conflict ? message : CommonMessages.For(outcome.Status);
    }
}
