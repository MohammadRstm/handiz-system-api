using System.Security.Claims;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Proton;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Models;
using ID_Indetails.api.Proton.Analysis;
using ID_Indetails.api.Proton.Usage;
using ID_Indetails.api.Repositories.Auth.Abstraction;
using ID_Indetails.api.Repositories.Common.Abstraction;
using ID_Indetails.api.Repositories.Proton.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Proton.Offers;

/// <summary>
/// Proton asking before it speaks (decided 15 December 2026). It never opens its panel or starts talking: when the
/// attention rules have found something the person hasn't been offered lately, it asks whether they want to hear it,
/// and what they answer is kept so it doesn't ask again. No model is called and no question is used until they say
/// yes; then the app asks the offer's own question for them, like any other. <see cref="ProtonOfferRules"/> says when.
/// </summary>
public sealed class ProtonOfferService(
    ProtonBriefingService briefing,
    ProtonUsageService usage,
    IProtonOfferRepository offers,
    IUserRepository users,
    IUnitOfWork unitOfWork,
    IClock clock,
    IOptions<ProtonOptions> options)
{
    private static readonly ProtonOfferResponse None = new(null);

    /// <summary>
    /// The offer to show the person now: the one still waiting for their answer, or a new one when one is due.
    /// </summary>
    /// <param name="projectId">The project they have open. One they can't see changes nothing: it is found in nothing they can read.</param>
    public async Task<ProtonOfferResponse> NextAsync(ClaimsPrincipal caller, long userId, long? projectId, CancellationToken cancellationToken)
    {
        var settings = options.Value.Offers;
        if (!settings.Enabled || !usage.IsSwitchedOn)
        {
            return None;
        }

        // their own switch, and an allowance left: an offer they couldn't take up is only noise
        var user = await users.GetByIdAsync(userId, cancellationToken);
        if (user is not { ProtonSpeaksFirst: true } || !(await usage.MineAsync(userId, cancellationToken)).Available)
        {
            return None;
        }

        var limits = new ProtonOfferLimits(settings.MaxPerDay, settings.MinGapMinutes, settings.RememberDays, settings.OpenMinutes);
        var now = clock.UtcNow;
        var recent = await offers.SinceAsync(userId, now.AddDays(-limits.RememberDays), cancellationToken);
        var waiting = recent.Where(o => o.Answer is null).ToList();
        var open = waiting.FirstOrDefault(o => ProtonOfferRules.StillOpen(o.CreatedAt, now, limits));
        foreach (var gone in waiting.Where(o => o != open))
        {
            gone.Answer = ProtonOfferAnswer.Ignored;
            gone.AnsweredAt = now;
        }

        if (open is not null)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return Shown(open);
        }

        var groups = await briefing.GroupsAsync(caller, userId, cancellationToken);
        var plan = ProtonOfferRules.Decide(
            groups,
            recent.Select(o => new ProtonPastOffer(ProtonOfferRules.Split(o.Items), o.CreatedAt)).ToList(),
            projectId, now, clock.CompanyDayStartUtc(clock.CompanyToday), limits);
        if (plan is null)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return None;
        }

        var offer = new ProtonOffer
        {
            UserId = userId,
            Moment = plan.Moment,
            ProjectId = plan.ProjectId,
            Items = ProtonOfferRules.Join(plan.Items),
            Text = plan.Text,
            Ask = plan.Ask,
            CreatedAt = now,
        };
        offers.Add(offer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Shown(offer);
    }

    /// <summary>
    /// An offer was made aloud as a voice conversation opened: the voice asked it once, and what the person said back
    /// is theirs to say, not recorded here. It is closed, so the note beside the button doesn't ask the same thing again.
    /// </summary>
    public async Task SaidAloudAsync(long userId, long offerId, CancellationToken cancellationToken)
    {
        var offer = await offers.FindAsync(userId, offerId, cancellationToken);
        if (offer is { Answer: null })
        {
            offer.Answer = ProtonOfferAnswer.Aloud;
            offer.AnsweredAt = clock.UtcNow;
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
    }

    /// <summary>The person's answer to one of their own offers. The first answer stands.</summary>
    public async Task AnswerAsync(long userId, long offerId, ProtonOfferAnswerRequest request, CancellationToken cancellationToken)
    {
        var offer = await offers.FindAsync(userId, offerId, cancellationToken)
            ?? throw new NotFoundException(ErrorCodes.NotFound, "That offer wasn't found.");
        if (offer.Answer is null or ProtonOfferAnswer.Ignored)
        {
            offer.Answer = request.Answer;
            offer.AnsweredAt = clock.UtcNow;
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
    }

    /// <summary>Deletes the offers too old to matter (Proton:Offers:RetentionDays); how many went.</summary>
    public Task<int> DeleteOldAsync(CancellationToken cancellationToken)
        => offers.DeleteBeforeAsync(clock.UtcNow.AddDays(-options.Value.Offers.RetentionDays), cancellationToken);

    private static ProtonOfferResponse Shown(ProtonOffer offer) => new(new ProtonOfferItem(offer.Id, offer.Moment, offer.Text, offer.Ask));
}
