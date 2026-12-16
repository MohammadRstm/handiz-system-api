using System.Security.Claims;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Proton;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Conversation;
using ID_Indetails.api.Proton.Prompts;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Usage;
using ID_Indetails.api.Services.Auth.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Proton.Voice;

/// <summary>
/// Starts and ends voice sessions. A session is only the person's ears and voice: every question in it goes to the
/// same Proton conversation, tools and checks as typed ones, so it grants nothing the person's account doesn't. The
/// provider key stays here; the browser gets the provider's connection answer and the session's id, nothing else.
/// </summary>
public sealed class ProtonVoiceService(
    IProtonVoiceProvider provider,
    ProtonVoiceSessions sessions,
    ProtonVoiceWatch watch,
    History.ProtonHistoryService history,
    ProtonUsageService usage,
    Offers.ProtonOfferService offers,
    IPermissionService permissions,
    IClock clock,
    IOptions<ProtonOptions> options,
    IOptions<EmailOptions> email)
{
    /// <summary>What the voice is told about an offer that is due: ask it once, and tell nothing until they say yes.</summary>
    private static string OfferAloud(DTO.Response.Proton.ProtonOfferItem offer)
        => "\n\n# One thing to ask, once\n\n"
           + "You have something to offer this person, and you ask before you tell. Once in this conversation, at the first "
           + "natural pause (after your greeting if you speak first, otherwise after you have dealt with what they first "
           + $"asked), ask this in your own voice and nothing more: \"{offer.Text}\"\n"
           + $"- If they say yes, delegate this question for them: \"{offer.Ask}\"\n"
           + "- If they say no, not now, or go on to something else, drop it and don't bring it up again.\n"
           + "- You don't know what the things are until the backend answers: never guess them.";

    public async Task<ProtonVoiceSessionResponse> StartAsync(
        ClaimsPrincipal caller, long userId, StartProtonVoiceRequest request, CancellationToken cancellationToken)
    {
        var voice = options.Value.Voice;
        if (!voice.IsOn)
        {
            throw new ServiceUnavailableException(ErrorCodes.ProtonVoiceUnavailable, "Voice isn't switched on. You can still type your question.");
        }

        await usage.EnsureCanAskAsync(userId, cancellationToken);
        var access = await permissions.GetAccessAsync(userId, cancellationToken);
        var conversation = await history.OpenAsync(userId, request.ConversationId, ProtonToolbox.FingerprintOf(access), cancellationToken);

        var now = clock.UtcNow;
        var session = new ProtonVoiceSession(userId, conversation.Id, now, now.AddMinutes(voice.MaxSessionMinutes));
        if (!sessions.TryReserve(session))
        {
            throw new ConflictException(ErrorCodes.ProtonVoiceBusy, "You already have a voice conversation open. End it first, or carry on there.");
        }

        ProtonVoiceStarted started;
        DTO.Response.Proton.ProtonOfferItem? offer;
        try
        {
            var name = caller.FindFirst(AuthClaimTypes.FirstName)?.Value;
            // Proton asks before it speaks, aloud too: an offer that is due is asked once, and told only on a yes
            offer = (await offers.NextAsync(caller, userId, null, cancellationToken)).Offer;
            var instructions = ProtonPrompts.VoiceFor(email.Value.ProductName)
                + (string.IsNullOrWhiteSpace(name) ? "" : $"\n\nThe person you're talking with is called {name}.")
                + (offer is null ? "" : OfferAloud(offer));
            cancellationToken.ThrowIfCancellationRequested();
            // Not the request's token: a session the provider started is paid for, so the server must learn its id
            // and watch it, even if the browser has gone in the meantime.
            started = await provider.StartAsync(
                new ProtonVoiceStart(userId, instructions, conversation.Exchanges, request.Sdp), CancellationToken.None);
        }
        catch
        {
            sessions.Release(session);
            throw;
        }

        session.Started(started.SessionId);
        watch.Watch(session);
        if (offer is not null)
        {
            await offers.SaidAloudAsync(userId, offer.Id, CancellationToken.None);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            // the browser left before it got the provider's answer: nobody will talk in this session
            session.Close();
        }

        return new ProtonVoiceSessionResponse(started.SessionId, started.SdpAnswer, conversation.Id, session.EndsAt);
    }

    /// <summary>Ends the person's session: the server closes it with the provider and records what it used. Ending one that already ended is fine.</summary>
    public void End(long userId, string sessionId) => sessions.Find(userId, sessionId)?.Close();
}
