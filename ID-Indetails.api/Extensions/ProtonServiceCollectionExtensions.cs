using Anthropic;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Analysis;
using ID_Indetails.api.Proton.Agent;
using ID_Indetails.api.Proton.Conversation;
using ID_Indetails.api.Proton.Files;
using ID_Indetails.api.Proton.Suggestions;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Proton.Ui.Targets;
using ID_Indetails.api.Proton.Usage;
using ID_Indetails.api.Proton.Voice;
using ID_Indetails.api.Repositories.Proton.Abstraction;
using ID_Indetails.api.Repositories.Proton.Implementation;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Extensions;

public static class ProtonServiceCollectionExtensions
{
    /// <summary>Proton: its settings, the Claude client, the read-only tools, conversations and usage.</summary>
    public static IServiceCollection AddProton(this IServiceCollection services)
    {
        services.AddOptions<ProtonOptions>().BindConfiguration(ProtonOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate(o => !o.Enabled || !string.IsNullOrWhiteSpace(o.ApiKey), "Proton:ApiKey is required when Proton is enabled.")
            .Validate(o => !o.Voice.Enabled || !string.IsNullOrWhiteSpace(o.Voice.ApiKey), "Proton:Voice:ApiKey is required when voice is enabled.")
            .Validate(o => Uri.TryCreate(o.Voice.BaseUrl, UriKind.Absolute, out var url) && (url.Scheme == Uri.UriSchemeHttps || url.IsLoopback),
                "Proton:Voice:BaseUrl must be an https URL.")
            .Validate(o => o.History.RetentionDays is >= 1 and <= 3650, "Proton:History:RetentionDays must be between 1 and 3650.")
            .Validate(o => o.Visuals.MaxBlocksPerAnswer is >= 1 and <= 10 && o.Visuals.DatasetMinutes is >= 1 and <= 240, "Proton:Visuals limits are out of range.")
            .Validate(o => o.Voice.MaxSessionMinutes is >= 1 and <= 60 && o.Voice.PricePerMinuteUsd >= 0 && o.Voice.CloseWaitSeconds is >= 1 and <= 120,
                "Proton:Voice limits are out of range.")
            .Validate(o => o.SocialPlanning is { MaxToolCalls: >= 1 and <= 40, MaxRoundTrips: >= 1 and <= 20, MaxFileReads: >= 1 and <= 10, TimeoutSeconds: >= 30 and <= 600,
                    FallbackUsdPerCampaign: >= 0m and <= 100m, EstimateFromLast: >= 1 and <= 500, FallbackRunsNeeded: >= 1 and <= 100 },
                "Proton:SocialPlanning limits are out of range.")
            .Validate(o => o.Investigation is { MaxToolCalls: >= 1 and <= 60, MaxRoundTrips: >= 1 and <= 30, MaxHeavyToolCalls: >= 1 and <= 20,
                    MaxFileReads: >= 1 and <= 10, TimeoutSeconds: >= 10 and <= 600 },
                "Proton:Investigation limits are out of range.")
            .Validate(o => o.Analysis is { AfterLookups: >= 1 and <= 60, FollowUpMinutes: >= 0 and <= 60, QuestionHoldUsd: >= 0m and <= 100m, MaxBudgetUsedPct: >= 1 and <= 100 }
                    && !string.IsNullOrWhiteSpace(o.Analysis.Model) && o.Analysis.Effort is "low" or "medium" or "high" or "xhigh" or "max",
                "Proton:Analysis is out of range, or its Model or Effort isn't one.")
            .Validate(o => o.Context.MaxChatTokens is >= 5_000 and <= 500_000, "Proton:Context:MaxChatTokens must be between 5,000 and 500,000.")
            .Validate(o => o.HiddenDomains.All(DomainCodes.All.Contains), "Proton:HiddenDomains must hold domain codes.")
            .Validate(o => o.HiddenPermissions.All(code => PermissionCatalog.Definitions.Any(d => d.Code == code)), "Proton:HiddenPermissions must hold permission codes.")
            .ValidateOnStart();

        // One client for the app: it holds the HTTP connection pool. The SDK's own retry covers one transient failure.
        // Without a key Proton is off and the client is never called; the placeholder only lets it be constructed.
        services.AddSingleton<IAnthropicClient>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<ProtonOptions>>().Value;
            return new AnthropicClient
            {
                ApiKey = string.IsNullOrWhiteSpace(options.ApiKey) ? "not-configured" : options.ApiKey,
                MaxRetries = 1,
                Timeout = TimeSpan.FromSeconds(options.ModelTimeoutSeconds),
            };
        });

        services.AddSingleton<ProtonContextKeeper>();
        services.AddScoped<IProtonUsageRepository, ProtonUsageRepository>();
        services.AddScoped<IProtonActionRepository, ProtonActionRepository>();
        services.AddScoped<IProtonMemoryRepository, ProtonMemoryRepository>();
        services.AddScoped<IProtonOfferRepository, ProtonOfferRepository>();
        services.AddScoped<IProtonHistoryRepository, ProtonHistoryRepository>();
        services.AddScoped<Proton.History.ProtonHistoryService>();
        services.AddHostedService<Jobs.ProtonHistoryCleanupJob>();
        services.AddScoped<Proton.Memory.ProtonMemoryService>();
        // the memory file Proton keeps for the people who hold proton_memory:use, and the two tools that write it
        services.AddSingleton<Proton.Memory.ProtonMemoryFile>();
        services.AddScoped<Proton.Memory.ProtonMemoryFileService>();
        // the company's standing facts: one file beside the memory files, read with every question of those they are for
        services.AddSingleton<Proton.Memory.ProtonCompanyFacts>();
        services.AddScoped<Proton.Memory.ProtonCompanyFactsService>();
        services.AddScoped<IProtonTool, Proton.Memory.SaveToMemoryTool>();
        services.AddScoped<IProtonTool, Proton.Memory.ForgetFromMemoryTool>();
        services.AddScoped<ProtonUsageService>();
        services.AddScoped<ProtonReplySuggester>();
        services.AddSingleton<ProtonBudgetHolds>();
        services.AddSingleton<ProtonConversationStore>();
        services.AddScoped<ProtonToolbox>();
        services.AddScoped<ProtonChatAgent>();
        services.AddScoped<ProtonStreamingService>();
        services.AddScoped<ProtonActionService>();
        services.AddScoped<ProtonChangesService>();

        // Voice: the live model listens and speaks; its questions go to the agent above. The key stays on the server.
        services.AddHttpClient(OpenAiVoiceProvider.ClientName, client => client.Timeout = TimeSpan.FromSeconds(20));
        services.AddSingleton<IProtonVoiceProvider, OpenAiVoiceProvider>();
        services.AddSingleton<ProtonVoiceSessions>();
        services.AddSingleton<ProtonVoiceWatch>();
        services.AddHostedService(sp => sp.GetRequiredService<ProtonVoiceWatch>());
        services.AddScoped<ProtonVoiceService>();
        services.AddScoped<ProtonVoiceNoteService>();

        // Read-only tools, shared by every Proton interface.
        services.AddScoped<IProtonTool, FindTool>();
        services.AddScoped<IProtonTool, ListProjectsTool>();
        services.AddScoped<IProtonTool, GetProjectTool>();
        services.AddScoped<IProtonTool, GetProjectDepartmentsTool>();
        services.AddScoped<IProtonTool, GetProjectRequirementsTool>();
        services.AddScoped<IProtonTool, GetProjectTeamTool>();
        services.AddScoped<IProtonTool, GetProjectFinancialsTool>();
        services.AddScoped<IProtonTool, GetSiteSummaryTool>();
        services.AddScoped<IProtonTool, ListWorkEntriesTool>();
        services.AddScoped<IProtonTool, GetWorkEntryTool>();
        services.AddScoped<IProtonTool, ReadWorkEntryFileTool>();
        services.AddScoped<IProtonTool, ListMyWorkTool>();
        services.AddScoped<IProtonTool, ListMyDeletedWorkTool>();
        services.AddScoped<IProtonTool, GetMyBoardLayoutTool>();
        services.AddScoped<IProtonTool, ListTeamsTool>();
        services.AddScoped<IProtonTool, GetCompanySettingsTool>();
        services.AddScoped<IProtonTool, GetDomainSettingsTool>();
        services.AddScoped<IProtonTool, ListHolidaysTool>();
        services.AddScoped<IProtonTool, ListTimeOffTool>();
        services.AddScoped<IProtonTool, ListMyTimeOffTool>();
        services.AddScoped<IProtonTool, WhoIsAwayTool>();
        services.AddScoped<IProtonTool, GetCompanyCalendarTool>();
        services.AddScoped<IProtonTool, GetNotLoggingTool>();
        services.AddScoped<IProtonTool, GetWorkingTimeTool>();
        services.AddScoped<IProtonTool, ListSchedulesTool>();
        services.AddScoped<IProtonTool, ListProjectTypesTool>();
        services.AddScoped<IProtonTool, ListReopenedMonthsTool>();
        services.AddScoped<IProtonTool, GetProtonBudgetTool>();
        services.AddScoped<IProtonTool, GetHiggsfieldBudgetTool>();
        services.AddScoped<IProtonTool, ListProtonActionsTool>();
        services.AddScoped<IProtonTool, GetTimeSummaryTool>();
        services.AddScoped<IProtonTool, GetWorkOverviewTool>();
        // each Design employee's logged against expected hours in a month: hours only, never pay
        services.AddScoped<IProtonTool, AnalyzeEmployeeUtilizationTool>();
        // who of a business is overloaded and who has room, from stated rules: hours only, never pay
        services.AddScoped<IProtonTool, AnalyzeTeamWorkloadTool>();
        services.AddScoped<IProtonTool, GetPersonTool>();
        services.AddScoped<IProtonTool, GetPersonWorkTool>();
        services.AddScoped<IProtonTool, ListPeopleActivityTool>();
        services.AddScoped<IProtonTool, ListPeopleTool>();
        services.AddScoped<IProtonTool, GetPersonOvertimeTool>();
        services.AddScoped<IProtonTool, GetRecentActivityTool>();
        services.AddScoped<IProtonTool, ListMeetingsTool>();
        services.AddScoped<IProtonTool, GetDomainDashboardTool>();
        services.AddScoped<IProtonTool, ListClientsTool>();
        services.AddScoped<IProtonTool, GetClientTool>();
        services.AddScoped<IProtonTool, GetDomainFinanceTool>();
        services.AddScoped<IProtonTool, GetMoneyByMonthTool>();
        services.AddScoped<IProtonTool, GetFinanceProjectsTool>();
        services.AddScoped<IProtonTool, GetMoneyAttentionTool>();
        services.AddScoped<IProtonTool, ListInvoicesTool>();
        services.AddScoped<IProtonTool, ListPaymentsTool>();
        services.AddScoped<IProtonTool, GetInvoiceTool>();
        services.AddScoped<IProtonTool, GetPaymentTool>();
        services.AddScoped<IProtonTool, GetBlockedChangeTool>();
        services.AddScoped<IProtonTool, GetPaymentHistoryTool>();
        services.AddScoped<IProtonTool, GetBillingOverviewTool>();
        services.AddScoped<IProtonTool, GetDomainCostsTool>();
        services.AddScoped<IProtonTool, GetClientsOverviewTool>();
        services.AddScoped<IProtonTool, GetCompanyCashTool>();
        services.AddScoped<IProtonTool, ListExpenseCategoriesTool>();
        services.AddScoped<IProtonTool, ListExchangeRatesTool>();
        services.AddScoped<IProtonTool, GetCompanyByMonthTool>();
        services.AddScoped<IProtonTool, GetProjectBoaTool>();
        services.AddScoped<IProtonTool, ListExpensesTool>();
        services.AddScoped<IProtonTool, ListSiteExpensesTool>();
        // An Execution site's BOQs, labour, daily logs and account, and the pocket money
        services.AddScoped<IProtonTool, ListBoqsTool>();
        services.AddScoped<IProtonTool, GetBoqTool>();
        services.AddScoped<IProtonTool, ListDesignVosTool>();
        services.AddScoped<IProtonTool, GetLabourTool>();
        services.AddScoped<IProtonTool, ListSiteLogsTool>();
        services.AddScoped<IProtonTool, LookAtSitePhotosTool>();
        services.AddScoped<IProtonTool, ListMySiteLogsTool>();
        services.AddScoped<IProtonTool, ListMySitesTool>();
        services.AddScoped<IProtonTool, GetSiteAccountTool>();
        services.AddScoped<IProtonTool, GetPocketMoneyTool>();
        services.AddScoped<IProtonTool, GetSiteMoneyTimelineTool>();
        services.AddScoped<IProtonTool, GetSiteRecordsTool>();
        services.AddScoped<IProtonTool, GetMySiteRecordsTool>();
        services.AddScoped<IProtonTool, GetCompanyOverviewTool>();
        services.AddScoped<IProtonTool, ListOverheadTool>();

        // Analytical tools: comparisons and signals calculated in code over the existing services, read-only like the rest.
        services.AddScoped<ProtonAnalysisService>();
        services.AddScoped<IProtonTool, CompareWorkTool>();
        services.AddScoped<IProtonTool, CompareMoneyTool>();
        // cut any way, over any period: for questions no fixed report answers
        services.AddScoped<IProtonTool, AnalyzeHoursTool>();
        services.AddScoped<IProtonTool, FindUnusualHoursTool>();
        services.AddScoped<IProtonTool, ForecastTeamCapacityTool>();
        services.AddScoped<IProtonTool, AnalyzeMoneyTool>();
        services.AddScoped<IProtonTool, CompareProjectsTool>();
        services.AddScoped<IProtonTool, SimulateBusinessScenarioTool>();
        services.AddScoped<IProtonTool, ReviewProjectTool>();
        services.AddScoped<IProtonTool, GetProjectWorkTool>();
        services.AddScoped<IProtonTool, GetCompanySummaryTool>();
        services.AddScoped<IProtonTool, SummarizeChangesTool>();
        services.AddScoped<IProtonTool, GetAttentionTool>();

        // Financial Intelligence: one project's profitability and its simulations, from the insights service (nothing saved),
        // and a domain's project risks and spending trends, and Design's labour (never a person's), from the domain insights service.
        services.AddScoped<IProtonTool, GetProjectFinancialSummaryTool>();
        services.AddScoped<IProtonTool, SimulateProjectFinancialScenarioTool>();
        services.AddScoped<IProtonTool, DetectProjectFinancialRisksTool>();
        services.AddScoped<IProtonTool, ForecastCompanyCashTool>();
        // the pipeline: leads, prices sent, agreed work to bill and invoices owed, worked out in code
        services.AddScoped<IProtonTool, ReadPipelineTool>();
        services.AddScoped<IProtonTool, ReadHandedOutWorkTool>();
        services.AddScoped<IProtonTool, ListProtonChangesTool>();
        services.AddScoped<IProtonTool, AnalyzeExpenseTrendsTool>();
        services.AddScoped<IProtonTool, ListDomainExpensesTool>();
        services.AddScoped<IProtonTool, AnalyzeLaborCostsTool>();
        // a project's cost budget against its cost so far, without who set each version
        services.AddScoped<IProtonTool, GetProjectBudgetTool>();
        services.AddScoped<IProtonTool, GetBudgetOverviewTool>();

        // The user's own chats and notifications, read as them through their services (no message bodies).
        services.AddScoped<IProtonTool, FindRecipientTool>();
        services.AddScoped<IProtonTool, GetMyInboxTool>();
        services.AddScoped<IProtonTool, GetMyNotificationsTool>();

        // A Design project's files and client portal, and the discussion with its client, read as the person (Phase 2).
        services.AddSingleton<ProtonVideoFrames>();
        services.AddSingleton<ProtonFileReader>();
        services.AddScoped<IProtonTool, GetProjectFilesTool>();
        services.AddScoped<IProtonTool, GetFileCommentsTool>();
        services.AddScoped<IProtonTool, ReadProjectFileTool>();
        services.AddScoped<IProtonTool, GetPortalStatusTool>();
        services.AddScoped<IProtonTool, ReadDiscussionTool>();

        // The company's public website: its projects, what it says, and its visitors.
        services.AddScoped<IProtonTool, GetWebsiteProjectsTool>();
        services.AddScoped<IProtonTool, GetWebsiteContentTool>();
        services.AddScoped<IProtonTool, GetWebsiteAnalyticsTool>();

        // Social media: its posts, library, campaigns and accounts.
        services.AddScoped<IProtonTool, GetSocialOverviewTool>();
        services.AddScoped<IProtonTool, GetSocialPostsTool>();
        services.AddScoped<IProtonTool, GetSocialPostTool>();
        services.AddScoped<IProtonTool, GetSocialLibraryTool>();
        services.AddScoped<IProtonTool, GetSocialCampaignTool>();
        services.AddScoped<IProtonTool, GetSocialMaterialTool>();
        services.AddScoped<IProtonTool, LookAtSocialPicturesTool>();
        services.AddScoped<IProtonTool, GetSocialAnalyticsTool>();
        services.AddScoped<IProtonTool, GetSocialContentPerformanceTool>();
        services.AddScoped<IProtonTool, GetSocialAudienceTool>();
        services.AddScoped<IProtonTool, GetSocialPublishingTimesTool>();
        services.AddScoped<IProtonTool, GetSocialCampaignResultsTool>();
        services.AddScoped<IProtonTool, GetSocialFindingsTool>();
        services.AddScoped<IProtonTool, GetSocialTaggedLinksTool>();
        services.AddScoped<IProtonTool, GetSocialAdsTool>();
        services.AddScoped<IProtonTool, GetSocialAdTool>();
        services.AddScoped<IProtonTool, GetSocialPlanRunTool>();
        services.AddScoped<IProtonTool, GetSocialMetricChecksTool>();
        services.AddScoped<IProtonTool, GetSocialPostFiguresTool>();
        services.AddScoped<IProtonTool, GetSocialPaidMediaTool>();
        services.AddScoped<IProtonTool, SuggestSocialBoostsTool>();
        services.AddScoped<IProtonTool, GetSocialLeadsTool>();
        services.AddScoped<IProtonTool, GetSocialEnquiriesTool>();
        services.AddScoped<IProtonTool, GetSocialLeadTool>();
        services.AddScoped<IProtonTool, GetSocialEnquiryTool>();
        services.AddScoped<IProtonTool, GetSocialOutcomesTool>();

        // Lead Search: its leads, without their quotes, and its searches and their cost.
        services.AddScoped<IProtonTool, GetLeadsTool>();
        services.AddScoped<IProtonTool, GetLeadSearchesTool>();
        services.AddScoped<IProtonTool, GetLeadSearchSetupTool>();
        // the opportunity board: never a contact's email or phone.
        services.AddScoped<IProtonTool, GetOpportunitiesTool>();
        // Talent: the job openings and how many applied, never who.
        services.AddScoped<IProtonTool, GetJobOpeningsTool>();
        services.AddScoped<IProtonTool, GetJobOpeningTool>();
        services.AddScoped<ProtonBriefingService>();
        services.AddScoped<Proton.Offers.ProtonOfferService>();

        // Following up: what each person asked Proton to keep track of, and the changes they confirmed for later.
        services.AddScoped<IProtonCommitmentRepository, ProtonCommitmentRepository>();
        services.AddScoped<Proton.FollowUps.ProtonCommitmentService>();
        services.AddScoped<Proton.FollowUps.ProtonScheduledChangeService>();
        services.AddScoped<Proton.FollowUps.ProtonScheduledChangeRunner>();
        services.AddScoped<IProtonTool, Proton.FollowUps.KeepFollowUpTool>();
        services.AddScoped<IProtonTool, Proton.FollowUps.ChangeFollowUpTool>();
        services.AddScoped<IProtonTool, Proton.FollowUps.CloseFollowUpTool>();
        services.AddScoped<IProtonTool, Proton.FollowUps.ListFollowUpsTool>();
        services.AddScoped<IProtonTool, Proton.FollowUps.CancelScheduledChangeTool>();
        services.AddHostedService<Jobs.ProtonFollowUpJob>();

        // UI tools: they read nothing new, they ask the app to open a page or record the user may already open.
        services.AddScoped<ProtonRecords>();
        services.AddScoped<ProtonPortalTab>();
        // what open_record, open_surface and find read in each area (Proton/Ui/Targets): one reader and one set of window rules per area
        services.AddScoped<IProtonRecordReader, SocialRecordReader>();
        services.AddScoped<IProtonSurfaceRules, SharedSurfaceRules>();
        services.AddScoped<IProtonRecordReader, DesignRecordReader>();
        services.AddScoped<IProtonSurfaceRules, DesignSurfaceRules>();
        services.AddScoped<IProtonRecordReader, ExecutionRecordReader>();
        services.AddScoped<IProtonSurfaceRules, ExecutionSurfaceRules>();
        services.AddScoped<IProtonRecordReader, CompanyRecordReader>();
        services.AddScoped<IProtonSurfaceRules, CompanySurfaceRules>();
        services.AddScoped<IProtonRecordReader, WebsiteRecordReader>();
        services.AddScoped<IProtonSurfaceRules, WebsiteSurfaceRules>();
        services.AddScoped<IProtonRecordReader, TalentRecordReader>();
        services.AddScoped<IProtonSurfaceRules, TalentSurfaceRules>();
        services.AddScoped<IProtonRecordReader, LeadSearchRecordReader>();
        services.AddScoped<IProtonSurfaceRules, LeadSearchSurfaceRules>();
        services.AddScoped<IProtonSurfaceRules, SocialSurfaceRules>();
        services.AddScoped<IProtonTool, OpenRecordTool>();
        services.AddScoped<IProtonTool, OpenPageTool>();
        services.AddScoped<IProtonTool, OfferChoicesTool>();
        services.AddScoped<IProtonTool, SuggestRepliesTool>();
        services.AddScoped<IProtonTool, OpenSurfaceTool>();
        services.AddScoped<IProtonTool, FillFormTool>();
        services.AddScoped<IProtonTool, SetPreferenceTool>();
        services.AddScoped<IProtonTool, RefreshPageTool>();
        services.AddScoped<IProtonTool, ShowSpotTool>(); // a part of the page the user is on
        services.AddScoped<IProtonTool, ShowEvidenceTool>(); // the page behind an answer
        services.AddScoped<IProtonTool, PresentDataTool>();
        services.AddScoped<IProtonTool, AddUpTool>();
        services.AddScoped<IProtonTool, CalculateTool>(); // any other arithmetic

        // The user's yes or no to a card in their own words, typed or said: the toolbox checks it and runs the same
        // confirmation the card's buttons run.
        services.AddScoped<IProtonTool, ConfirmActionTool>();
        services.AddScoped<IProtonTool, CancelActionTool>();

        // Action tools: they only propose; the user's confirmation carries a proposal out (ProtonActionService).
        services.AddScoped<IProtonTool, ProposeAddRequirementTool>();
        services.AddScoped<IProtonTool, ProposeUpdateRequirementTool>();
        services.AddScoped<IProtonTool, ProposeSetRequirementDoneTool>();
        services.AddScoped<IProtonTool, ProposeCreateClientTool>();
        services.AddScoped<IProtonTool, ProposeUpdateClientTool>();
        services.AddScoped<IProtonTool, ProposeSetClientArchivedTool>();
        services.AddScoped<IProtonTool, ProposeScheduleMeetingTool>();
        services.AddScoped<IProtonTool, ProposeUpdateMeetingTool>();
        services.AddScoped<IProtonTool, ProposeMeetingNotesTool>();
        services.AddScoped<IProtonTool, ProposeCreateTeamTool>();
        services.AddScoped<IProtonTool, ProposeRenameTeamTool>();
        services.AddScoped<IProtonTool, ProposeUpdateMyProfileTool>();
        services.AddScoped<IProtonTool, ProposeCommentWorkEntryTool>();
        services.AddScoped<IProtonTool, ProposeProjectLifecycleTool>();
        services.AddScoped<IProtonTool, ProposeUpdateEmployeeTool>();
        services.AddScoped<IProtonTool, ProposeDeactivateEmployeeTool>();
        services.AddScoped<IProtonTool, ProposeReactivateEmployeeTool>();
        services.AddScoped<IProtonTool, ProposeSessionsTool>();
        services.AddScoped<IProtonTool, ProposeEmployeeAccessTool>();
        services.AddScoped<IProtonTool, ProposePermissionsTool>();
        services.AddScoped<IProtonTool, ProposeInvitationTool>();
        services.AddScoped<IProtonTool, ProposeCompanyProtonTool>();
        services.AddScoped<IProtonTool, ProposeCompanyFactTool>();
        services.AddScoped<IProtonTool, ProposeForgetCompanyFactTool>();
        services.AddScoped<IProtonTool, ProposeCompanyContactEmailTool>();
        services.AddScoped<IProtonTool, ProposeRemoveCompanyLogoTool>();
        services.AddScoped<IProtonTool, ProposeAccountLabelTool>();
        services.AddScoped<IProtonTool, ProposeProtonTopUpTool>();
        services.AddScoped<IProtonTool, ProposeHiggsfieldCapTool>();
        services.AddScoped<IProtonTool, ProposeRemoveMyPhotoTool>();
        services.AddScoped<IProtonTool, ProposeMyProtonSuggestionsTool>();
        services.AddScoped<IProtonTool, ProposeMyProtonOffersTool>();
        services.AddScoped<IProtonTool, ProposeNotificationSettingsTool>();
        services.AddScoped<IProtonTool, ProposeRemoveDeviceTool>();
        services.AddScoped<IProtonTool, GetPermissionsTool>();
        services.AddScoped<IProtonTool, GetMyPermissionsTool>();
        services.AddScoped<IProtonTool, ListHourExcusesTool>();
        services.AddScoped<IProtonTool, ListMyDevicesTool>();
        services.AddScoped<IProtonTool, GetMyNotificationSettingsTool>();
        services.AddScoped<IProtonTool, ProposeBlockedChangeTool>();
        services.AddScoped<IProtonTool, ProposeDeleteTeamTool>();
        services.AddScoped<IProtonTool, ProposeCompanySettingsTool>();
        services.AddScoped<IProtonTool, ProposeDomainSettingsTool>();
        services.AddScoped<IProtonTool, ProposeSendMessageTool>();
        services.AddScoped<IProtonTool, ProposeMarkChatReadTool>();
        services.AddScoped<IProtonTool, ProposeMarkNotificationsReadTool>();
        services.AddScoped<IProtonTool, ProposeSendAnnouncementTool>();
        services.AddScoped<IProtonTool, ProposeReportBugTool>();
        services.AddScoped<IProtonTool, ProposeCreateGeneralMeetingTool>();
        services.AddScoped<IProtonTool, ProposeRestoreMyWorkTool>();
        services.AddScoped<IProtonTool, ProposeSetWorkEntryScopeTool>();
        services.AddScoped<IProtonTool, ProposeArrangeBoardTool>();
        services.AddScoped<IProtonTool, ProposeLogWorkTool>();
        services.AddScoped<IProtonTool, ProposeUpdateMyWorkTool>();
        services.AddScoped<IProtonTool, ProposeDeleteMyWorkTool>();
        services.AddScoped<IProtonTool, ProposeCreateInvoiceTool>();
        services.AddScoped<IProtonTool, ProposeUpdateInvoiceTool>();
        services.AddScoped<IProtonTool, ProposeInvoiceStepTool>();
        services.AddScoped<IProtonTool, ProposeInvoiceDeliveryTool>();
        services.AddScoped<IProtonTool, ProposeSendInvoiceTool>();
        services.AddScoped<IProtonTool, ProposeInvoicePlanTool>();
        services.AddScoped<IProtonTool, ProposeRecordPaymentTool>();
        services.AddScoped<IProtonTool, ProposePaymentStepTool>();
        services.AddScoped<IProtonTool, ProposeSendReceiptTool>();
        services.AddScoped<IProtonTool, ProposePaymentLabelTool>();
        services.AddScoped<IProtonTool, ProposeAddExpenseTool>();
        services.AddScoped<IProtonTool, ProposeDeleteExpenseTool>();
        services.AddScoped<IProtonTool, ProposeAddSiteExpensesTool>();
        services.AddScoped<IProtonTool, ProposeSiteExpenseStepTool>();
        services.AddScoped<IProtonTool, ProposeSubmitLabourWeekTool>();
        services.AddScoped<IProtonTool, ProposeLabourDefaultsTool>();
        services.AddScoped<IProtonTool, ProposeBillingSettingsTool>();
        services.AddScoped<IProtonTool, ProposeExchangeRateTool>();
        services.AddScoped<IProtonTool, ProposeCompanyCashTool>();
        services.AddScoped<IProtonTool, ProposeProjectMoneyTool>();
        services.AddScoped<IProtonTool, ProposePocketContributionTool>();
        services.AddScoped<IProtonTool, ProposePocketDecisionTool>();
        services.AddScoped<IProtonTool, ProposePocketRequestTool>();
        services.AddScoped<IProtonTool, ProposeSupervisionTakenTool>();
        services.AddScoped<IProtonTool, ProposeSiteStaffTool>();
        services.AddScoped<IProtonTool, ProposeSiteLogTool>();
        services.AddScoped<IProtonTool, ProposeExpenseCategoryTool>();
        services.AddScoped<IProtonTool, ProposeBoqTool>();
        services.AddScoped<IProtonTool, ProposeEditBoqTool>();
        services.AddScoped<IProtonTool, ProposeBoqAgreementTool>();
        services.AddScoped<IProtonTool, ProposeSendBoqTool>();
        services.AddScoped<IProtonTool, ProposeDesignVoTool>();
        services.AddScoped<IProtonTool, ProposeSendDesignVoTool>();
        services.AddScoped<IProtonTool, ProposeSitePricingTool>();
        services.AddScoped<IProtonTool, ProposeProjectBillingTool>();
        services.AddScoped<IProtonTool, ProposeOverheadTool>();
        services.AddScoped<IProtonTool, ProposeWorkingTimeTool>();
        services.AddScoped<IProtonTool, ProposeScheduleTool>();
        services.AddScoped<IProtonTool, ProposeHourExcuseTool>();
        services.AddScoped<IProtonTool, ProposeMyTimeOffTool>();
        services.AddScoped<IProtonTool, ProposeTimeOffDecisionTool>();
        services.AddScoped<IProtonTool, ProposeHolidayTool>();
        services.AddScoped<IProtonTool, ProposeLoggingReminderTool>();
        services.AddScoped<IProtonTool, ProposeProjectTypeTool>();
        services.AddScoped<IProtonTool, ProposeReopenMonthTool>();
        services.AddScoped<IProtonTool, ProposeCompanyBrandingTool>();
        services.AddScoped<IProtonTool, ProposeDeleteRecordTool>();

        // A Design project's files and its client portal (Phase 4): a file's title, bringing one back, a comment for
        // the team; publishing or discarding the portal is strong, in the Access family.
        services.AddScoped<IProtonTool, ProposeRenameFileTool>();
        services.AddScoped<IProtonTool, ProposeRestoreFileTool>();
        services.AddScoped<IProtonTool, ProposeCommentOnFileTool>();
        services.AddScoped<IProtonTool, ProposePortalStepTool>();
        services.AddScoped<IProtonTool, ProposePortalInvitationTool>();
        services.AddScoped<IProtonTool, ProposePortalEndAccessTool>();
        services.AddScoped<IProtonTool, ProposePortalHeroesTool>();
        services.AddScoped<IProtonTool, ProposePortalSummaryTool>();
        services.AddScoped<IProtonTool, ProposeDiscussionPostTool>();
        services.AddScoped<IProtonTool, ProposeDiscussionChangeTool>();
        services.AddScoped<IProtonTool, ProposeMarkDiscussionReadTool>();
        services.AddScoped<IProtonTool, ProposeReorderFilesTool>();
        services.AddScoped<IProtonTool, ProposeFileForClientTool>();
        services.AddScoped<IProtonTool, ProposeEditFileCommentTool>();
        services.AddScoped<IProtonTool, ProposeSetCommentFixedTool>();
        services.AddScoped<IProtonTool, ProposeDeleteFileCommentTool>();

        // The company's public website: all strong, typed turns only, in the Website family (off by default).
        services.AddScoped<IProtonTool, ProposeWebsiteProjectTool>();
        services.AddScoped<IProtonTool, ProposeWebsiteFromDesignTool>(); // a project onto the website in one card, from its presentation file
        services.AddScoped<IProtonTool, ProposeUnderConstructionTool>();
        services.AddScoped<IProtonTool, ProposeWebsiteServiceTool>();
        services.AddScoped<IProtonTool, ProposeWebsiteLocationTool>();
        services.AddScoped<IProtonTool, ProposeWebsiteConveyorTool>();
        services.AddScoped<IProtonTool, ProposeWebsitePictureTool>();
        services.AddScoped<IProtonTool, ProposeWebsiteOrderTool>();
        services.AddScoped<IProtonTool, ProposeWebsiteSocialLinkTool>();
        services.AddScoped<IProtonTool, ProposeRemoveWebsiteFaviconTool>();
        services.AddScoped<IProtonTool, ProposeWebsiteFaviconTool>();

        // Talent's job openings: the careers page is the public website's (Website family); deleting one is Deletes.
        services.AddScoped<IProtonTool, ProposeJobTool>();
        services.AddScoped<IProtonTool, ProposeDeleteJobTool>();

        // Lead Search: a lead shortlisted, dismissed or noted. Strong, in Money: lead_search:run spends money elsewhere.
        services.AddScoped<IProtonTool, ProposeLeadDecisionTool>();

        // The opportunity board's everyday changes. A contact's details, winning and deleting stay on its page.
        services.AddScoped<IProtonTool, ProposeOpportunityTool>();
        services.AddScoped<IProtonTool, ProposeOpportunityChangeTool>();
        services.AddScoped<IProtonTool, ProposeOpportunityMoveTool>();
        services.AddScoped<IProtonTool, ProposeOpportunityNoteTool>();

        // Social media: drafts only, typed turns only, in the Social family (off by default).
        services.AddScoped<SocialDrafts>();
        services.AddScoped<IProtonTool, ProposeSocialPostTool>();
        services.AddScoped<IProtonTool, ProposeSocialCampaignTool>();
        services.AddScoped<IProtonTool, ProposeSocialSubmitTool>();
        services.AddScoped<IProtonTool, ProposeSocialBoostTool>();
        services.AddScoped<IProtonTool, ProposeSocialAdStepTool>();
        services.AddScoped<IProtonTool, ProposeSocialContactStatusTool>();
        services.AddScoped<IProtonTool, ProposeSocialCampaignChangeTool>();
        services.AddScoped<IProtonTool, ProposeSocialLibraryItemTool>();
        services.AddScoped<IProtonTool, ProposeSocialMediaMakeTool>();
        services.AddScoped<IProtonTool, MakeSocialMediaTool>();
        services.AddScoped<IProtonTool, ProposeDeleteSocialItemTool>();
        services.AddScoped<IProtonTool, ScheduleSocialPostsTool>();
        services.AddScoped<IProtonTool, ScheduleSocialCampaignTool>();
        services.AddScoped<IProtonTool, ProposeChangeProjectStatusTool>();
        services.AddScoped<IProtonTool, ProposeProjectProgressTool>();
        services.AddScoped<IProtonTool, ProposeUpdateProjectTool>();
        services.AddScoped<IProtonTool, ProposeCreateProjectTool>();
        services.AddScoped<IProtonTool, ProposeProjectDepartmentsTool>();
        services.AddScoped<IProtonTool, ProposeDepartmentSharesTool>();
        services.AddScoped<IProtonTool, ProposeProjectBudgetTool>();

        return services;
    }
}
