using ID_Indetails.api.Repositories.Boa.Abstraction;
using ID_Indetails.api.Repositories.Boa.Implementation;
using ID_Indetails.api.Services.Boa.Abstraction;
using ID_Indetails.api.Services.Boa.Implementation;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Hubs;
using ID_Indetails.api.Jobs;
using ID_Indetails.api.Proton.Safety;
using ID_Indetails.api.Repositories.Activity.Abstraction;
using ID_Indetails.api.Repositories.Activity.Implementation;
using ID_Indetails.api.Repositories.Auth.Abstraction;
using ID_Indetails.api.Repositories.Auth.Implementation;
using ID_Indetails.api.Repositories.Billing.Abstraction;
using ID_Indetails.api.Repositories.Billing.Implementation;
using ID_Indetails.api.Repositories.BoardLayouts.Abstraction;
using ID_Indetails.api.Repositories.BoardLayouts.Implementation;
using ID_Indetails.api.Repositories.Clients.Abstraction;
using ID_Indetails.api.Repositories.Clients.Implementation;
using ID_Indetails.api.Repositories.Common.Abstraction;
using ID_Indetails.api.Repositories.Common.Implementation;
using ID_Indetails.api.Repositories.Company.Abstraction;
using ID_Indetails.api.Repositories.Company.Implementation;
using ID_Indetails.api.Repositories.Employees.Abstraction;
using ID_Indetails.api.Repositories.Employees.Implementation;
using ID_Indetails.api.Repositories.Execution.Abstraction;
using ID_Indetails.api.Repositories.Execution.Implementation;
using ID_Indetails.api.Repositories.Expenses.Abstraction;
using ID_Indetails.api.Repositories.Expenses.Implementation;
using ID_Indetails.api.Repositories.Files.Abstraction;
using ID_Indetails.api.Repositories.Files.Implementation;
using ID_Indetails.api.Repositories.Finance.Abstraction;
using ID_Indetails.api.Repositories.Finance.Implementation;
using ID_Indetails.api.Repositories.Invitations.Abstraction;
using ID_Indetails.api.Repositories.Invitations.Implementation;
using ID_Indetails.api.Repositories.Labour.Abstraction;
using ID_Indetails.api.Repositories.Labour.Implementation;
using ID_Indetails.api.Repositories.Meetings.Abstraction;
using ID_Indetails.api.Repositories.Meetings.Implementation;
using ID_Indetails.api.Repositories.Messaging.Abstraction;
using ID_Indetails.api.Repositories.Messaging.Implementation;
using ID_Indetails.api.Repositories.Social.Abstraction;
using ID_Indetails.api.Repositories.Social.Implementation;
using ID_Indetails.api.Services.Social.Abstraction;
using ID_Indetails.api.Services.Social.Implementation;
using ID_Indetails.api.Repositories.Talent.Abstraction;
using ID_Indetails.api.Repositories.Talent.Implementation;
using ID_Indetails.api.Services.Talent.Abstraction;
using ID_Indetails.api.Services.Talent.Implementation;
using ID_Indetails.api.Repositories.MoneySummaries.Abstraction;
using ID_Indetails.api.Repositories.MoneySummaries.Implementation;
using ID_Indetails.api.Repositories.Notifications.Abstraction;
using ID_Indetails.api.Repositories.Notifications.Implementation;
using ID_Indetails.api.Repositories.Payroll.Abstraction;
using ID_Indetails.api.Repositories.Payroll.Implementation;
using ID_Indetails.api.Repositories.Portal.Abstraction;
using ID_Indetails.api.Repositories.Portal.Implementation;
using ID_Indetails.api.Repositories.Projects.Abstraction;
using ID_Indetails.api.Repositories.Projects.Implementation;
using ID_Indetails.api.Repositories.Push.Abstraction;
using ID_Indetails.api.Repositories.Push.Implementation;
using ID_Indetails.api.Repositories.Reports.Abstraction;
using ID_Indetails.api.Repositories.Reports.Implementation;
using ID_Indetails.api.Repositories.Requirements.Abstraction;
using ID_Indetails.api.Repositories.Requirements.Implementation;
using ID_Indetails.api.Repositories.LeadSearch.Abstraction;
using ID_Indetails.api.Repositories.LeadSearch.Implementation;
using ID_Indetails.api.Repositories.Opportunities.Abstraction;
using ID_Indetails.api.Repositories.Opportunities.Implementation;
using ID_Indetails.api.Services.Opportunities.Abstraction;
using ID_Indetails.api.Services.Opportunities.Implementation;
using ID_Indetails.api.Repositories.Research.Abstraction;
using ID_Indetails.api.Repositories.Research.Implementation;
using ID_Indetails.api.Repositories.Settings.Abstraction;
using ID_Indetails.api.Repositories.Settings.Implementation;
using ID_Indetails.api.Repositories.SiteExpenses.Abstraction;
using ID_Indetails.api.Repositories.SiteExpenses.Implementation;
using ID_Indetails.api.Repositories.Boqs.Abstraction;
using ID_Indetails.api.Repositories.Boqs.Implementation;
using ID_Indetails.api.Repositories.Teams.Abstraction;
using ID_Indetails.api.Repositories.Teams.Implementation;
using ID_Indetails.api.Repositories.Website.Abstraction;
using ID_Indetails.api.Repositories.Website.Implementation;
using ID_Indetails.api.Repositories.WorkEntries.Abstraction;
using ID_Indetails.api.Repositories.WorkEntries.Implementation;
using ID_Indetails.api.Services.Activity.Abstraction;
using ID_Indetails.api.Services.Activity.Implementation;
using ID_Indetails.api.Services.Auth.Abstraction;
using ID_Indetails.api.Services.Auth.Implementation;
using ID_Indetails.api.Services.Billing.Abstraction;
using ID_Indetails.api.Services.Billing.Implementation;
using ID_Indetails.api.Services.BoardLayouts.Abstraction;
using ID_Indetails.api.Services.BoardLayouts.Implementation;
using ID_Indetails.api.Services.Clients.Abstraction;
using ID_Indetails.api.Services.Clients.Implementation;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Common.Implementation;
using ID_Indetails.api.Services.Company.Abstraction;
using ID_Indetails.api.Services.Company.Implementation;
using ID_Indetails.api.Services.Dashboard.Abstraction;
using ID_Indetails.api.Services.Dashboard.Implementation;
using ID_Indetails.api.Services.Documents.Abstraction;
using ID_Indetails.api.Services.Documents.Implementation;
using ID_Indetails.api.Services.Email.Abstraction;
using ID_Indetails.api.Services.Email.Implementation;
using ID_Indetails.api.Services.Employees.Abstraction;
using ID_Indetails.api.Services.Employees.Implementation;
using ID_Indetails.api.Services.Execution.Abstraction;
using ID_Indetails.api.Services.Execution.Implementation;
using ID_Indetails.api.Services.Expenses.Abstraction;
using ID_Indetails.api.Services.Expenses.Implementation;
using ID_Indetails.api.Services.Files.Abstraction;
using ID_Indetails.api.Services.Files.Implementation;
using ID_Indetails.api.Services.Finance.Abstraction;
using ID_Indetails.api.Services.Finance.Implementation;
using ID_Indetails.api.Services.Geocoding.Abstraction;
using ID_Indetails.api.Services.Geocoding.Implementation;
using ID_Indetails.api.Services.GoogleAnalytics.Abstraction;
using ID_Indetails.api.Services.GoogleAnalytics.Implementation;
using ID_Indetails.api.Services.Insights.Abstraction;
using ID_Indetails.api.Services.Insights.Implementation;
using ID_Indetails.api.Services.Invitations.Abstraction;
using ID_Indetails.api.Services.Invitations.Implementation;
using ID_Indetails.api.Services.Labour.Abstraction;
using ID_Indetails.api.Services.Labour.Implementation;
using ID_Indetails.api.Services.Meetings.Abstraction;
using ID_Indetails.api.Services.Meetings.Implementation;
using ID_Indetails.api.Services.Messaging.Abstraction;
using ID_Indetails.api.Services.Messaging.Implementation;
using ID_Indetails.api.Services.MoneySummaries.Abstraction;
using ID_Indetails.api.Services.MoneySummaries.Implementation;
using ID_Indetails.api.Services.Notifications.Abstraction;
using ID_Indetails.api.Services.Notifications.Implementation;
using ID_Indetails.api.Services.Payroll.Abstraction;
using ID_Indetails.api.Services.Payroll.Implementation;
using ID_Indetails.api.Services.TimeOff.Abstraction;
using ID_Indetails.api.Services.TimeOff.Implementation;
using ID_Indetails.api.Repositories.TimeOff.Abstraction;
using ID_Indetails.api.Repositories.TimeOff.Implementation;
using ID_Indetails.api.Services.Permissions.Abstraction;
using ID_Indetails.api.Services.Permissions.Implementation;
using ID_Indetails.api.Services.Portal.Abstraction;
using ID_Indetails.api.Services.Portal.Implementation;
using ID_Indetails.api.Services.Projects.Abstraction;
using ID_Indetails.api.Services.Projects.Implementation;
using ID_Indetails.api.Services.Push.Abstraction;
using ID_Indetails.api.Services.Push.Implementation;
using ID_Indetails.api.Services.Realtime.Abstraction;
using ID_Indetails.api.Services.Realtime.Implementation;
using ID_Indetails.api.Services.Reports.Abstraction;
using ID_Indetails.api.Services.Reports.Implementation;
using ID_Indetails.api.Services.Requirements.Abstraction;
using ID_Indetails.api.Services.Requirements.Implementation;
using ID_Indetails.api.Services.LeadSearch.Abstraction;
using ID_Indetails.api.Services.LeadSearch.Implementation;
using ID_Indetails.api.Services.Research.Abstraction;
using ID_Indetails.api.Services.Research.Implementation;
using ID_Indetails.api.Services.Search.Abstraction;
using ID_Indetails.api.Services.Search.Implementation;
using ID_Indetails.api.Services.Settings.Abstraction;
using ID_Indetails.api.Services.Settings.Implementation;
using ID_Indetails.api.Services.Setup.Abstraction;
using ID_Indetails.api.Services.Setup.Implementation;
using ID_Indetails.api.Services.SiteExpenses.Abstraction;
using ID_Indetails.api.Services.SiteExpenses.Implementation;
using ID_Indetails.api.Services.Boqs.Abstraction;
using ID_Indetails.api.Services.Boqs.Implementation;
using ID_Indetails.api.Services.Support.Abstraction;
using ID_Indetails.api.Services.Support.Implementation;
using ID_Indetails.api.Services.Teams.Abstraction;
using ID_Indetails.api.Services.Teams.Implementation;
using ID_Indetails.api.Services.Website.Abstraction;
using ID_Indetails.api.Services.Website.Implementation;
using ID_Indetails.api.Services.WorkEntries.Abstraction;
using ID_Indetails.api.Services.WorkEntries.Implementation;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using System.ComponentModel.DataAnnotations;
using System.Net;

namespace ID_Indetails.api.Extensions;

public static class ApplicationServiceCollectionExtensions
{
    /// <summary>Repositories, services and their settings.</summary>
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        services.AddOptions<CompanyOptions>().BindConfiguration(CompanyOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate(o => TimeZoneInfo.TryFindSystemTimeZoneById(o.TimeZone, out _), "Company:TimeZone is not a known time zone.")
            .ValidateOnStart();
        services.AddOptions<InvitationOptions>().BindConfiguration(InvitationOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<PasswordResetOptions>().BindConfiguration(PasswordResetOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<FrontendOptions>().BindConfiguration(FrontendOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<EmailOptions>().BindConfiguration(EmailOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<BugReportOptions>().BindConfiguration(BugReportOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<WebsiteContactOptions>().BindConfiguration(WebsiteContactOptions.SectionName)
            .Validate(o => o.FallbackAddress.Length == 0 || new EmailAddressAttribute().IsValid(o.FallbackAddress), "WebsiteContact:FallbackAddress is not an email address.")
            .ValidateOnStart();
        services.AddOptions<WebsiteOptions>().BindConfiguration(WebsiteOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<FileStorageOptions>().BindConfiguration(FileStorageOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<PortalContentOptions>().BindConfiguration(PortalContentOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<NotificationSchedulerOptions>().BindConfiguration(NotificationSchedulerOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<ExchangeRateFeedOptions>().BindConfiguration(ExchangeRateFeedOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<PushOptions>().BindConfiguration(PushOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate(
                o => o.WebPush is { PublicKey: "", PrivateKey: "" } || WebPushCrypto.IsKeyPair(o.WebPush.PublicKey, o.WebPush.PrivateKey),
                "Push:WebPush:PublicKey and PrivateKey must both be set, to a VAPID key pair, or both be empty.")
            .ValidateOnStart();

        services.AddMemoryCache();
        services.AddSignalR();
        services.AddSingleton<IUserIdProvider, LiveUserIdProvider>();
        services.AddSingleton<ILivePublisher, SignalRLivePublisher>();
        services.AddSingleton<IPortalLivePublisher, SignalRPortalLivePublisher>();
        services.AddScoped<ILiveUpdates, LiveUpdates>();
        services.AddSingleton<IPresence, Presence>();
        services.AddScoped<IPresenceService, PresenceService>();
        services.AddSingleton<IClock, SystemClock>();

        // Repositories
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.AddScoped<IPasswordResetRepository, PasswordResetRepository>();
        services.AddScoped<IPermissionRepository, PermissionRepository>();
        services.AddScoped<IInvitationRepository, InvitationRepository>();
        services.AddScoped<IPortalAccountRepository, PortalAccountRepository>();
        services.AddScoped<IPortalInvitationRepository, PortalInvitationRepository>();
        services.AddScoped<IPortalAccessRepository, PortalAccessRepository>();
        services.AddScoped<IPortalSessionRepository, PortalSessionRepository>();
        services.AddScoped<IPortalContentRepository, PortalContentRepository>();
        services.AddScoped<IProjectFileCommentRepository, ProjectFileCommentRepository>();
        services.AddScoped<IWebsiteRepository, WebsiteRepository>();
        services.AddScoped<ISocialRepository, SocialRepository>();
        services.AddScoped<IPortalDiscussionRepository, PortalDiscussionRepository>();
        services.AddScoped<ITeamRepository, TeamRepository>();
        services.AddScoped<IMessagingRepository, MessagingRepository>();
        services.AddScoped<IFileRepository, FileRepository>();
        services.AddScoped<IActivityEventRepository, ActivityEventRepository>();
        services.AddScoped<IActivityFeedRepository, ActivityFeedRepository>();
        services.AddScoped<IEmployeeRepository, EmployeeRepository>();
        services.AddScoped<IProjectFinanceRepository, ProjectFinanceRepository>();
        services.AddScoped<ICompanyRepository, CompanyRepository>();
        services.AddScoped<IScheduleRepository, ScheduleRepository>();
        services.AddScoped<IOverheadRepository, OverheadRepository>();
        services.AddScoped<ICompanyCashRepository, CompanyCashRepository>();
        services.AddScoped<IAccountLabelRepository, AccountLabelRepository>();
        services.AddScoped<IProjectTypeRepository, ProjectTypeRepository>();
        services.AddScoped<IHolidayRepository, HolidayRepository>();
        services.AddScoped<ICompanyFinanceRepository, CompanyFinanceRepository>();
        services.AddScoped<IPayrollRepository, PayrollRepository>();
        services.AddScoped<IHourExcuseRepository, HourExcuseRepository>();
        services.AddScoped<IReopenedMonthRepository, ReopenedMonthRepository>();
        services.AddScoped<ITimeOffRepository, TimeOffRepository>();
        services.AddScoped<ISalaryAdvanceRepository, SalaryAdvanceRepository>();
        services.AddScoped<IClientRepository, ClientRepository>();
        services.AddScoped<IProjectRepository, ProjectRepository>();
        services.AddScoped<IProjectDeletionRepository, ProjectDeletionRepository>();
        services.AddScoped<IRequirementRepository, RequirementRepository>();
        services.AddScoped<IExpenseRepository, ExpenseRepository>();
        services.AddScoped<IExpenseCategoryRepository, ExpenseCategoryRepository>();
        services.AddScoped<IBoaRepository, BoaRepository>();
        services.AddScoped<IBillingSettingsRepository, BillingSettingsRepository>();
        services.AddScoped<IExchangeRateRepository, ExchangeRateRepository>();
        services.AddScoped<IInvoiceRepository, InvoiceRepository>();
        services.AddScoped<IPaymentRepository, PaymentRepository>();
        services.AddScoped<INotificationRepository, NotificationRepository>();
        services.AddScoped<INotificationSettingsRepository, NotificationSettingsRepository>();
        services.AddScoped<IDomainSettingsRepository, DomainSettingsRepository>();
        services.AddScoped<IWorkEntryRepository, WorkEntryRepository>();
        services.AddScoped<IWorkEntryCommentRepository, WorkEntryCommentRepository>();
        services.AddScoped<IMeetingRepository, MeetingRepository>();
        services.AddScoped<IReportRepository, ReportRepository>();
        services.AddScoped<IMoneySummaryRepository, MoneySummaryRepository>();
        services.AddScoped<ISiteExpenseRepository, SiteExpenseRepository>();
        services.AddScoped<ILabourRepository, LabourRepository>();
        services.AddScoped<IBoqRepository, BoqRepository>();
        services.AddScoped<ISiteRecordsRepository, SiteRecordsRepository>();
        services.AddScoped<ISiteTeamRepository, SiteTeamRepository>();
        services.AddScoped<IPocketRepository, PocketRepository>();
        services.AddScoped<ISupervisionWithdrawalRepository, SupervisionWithdrawalRepository>();
        services.AddScoped<IAccountFiguresRepository, AccountFiguresRepository>();
        services.AddScoped<IBlockedChangeRepository, BlockedChangeRepository>();
        services.AddScoped<IProjectDepartmentRepository, ProjectDepartmentRepository>();
        services.AddScoped<IProjectBudgetRepository, ProjectBudgetRepository>();
        services.AddScoped<IDesignVoRepository, DesignVoRepository>();
        services.AddScoped<IBoardLayoutRepository, BoardLayoutRepository>();
        services.AddScoped<IUserDeviceRepository, UserDeviceRepository>();

        // Services
        services.AddSingleton<IPasswordService, PasswordService>();
        services.AddSingleton<IAccessTokenService, AccessTokenService>();
        services.AddScoped<IPermissionService, PermissionService>();
        services.AddSingleton<PermissionLoads>();
        services.AddScoped<ISessionService, SessionService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IPasswordResetService, PasswordResetService>();
        services.AddScoped<IInvitationService, InvitationService>();
        services.AddSingleton<IPortalPasswordService, PortalPasswordService>();
        services.AddScoped<IPortalSessionService, PortalSessionService>();
        services.AddScoped<IPortalAuthService, PortalAuthService>();
        services.AddScoped<IPortalAccessService, PortalAccessService>();
        services.AddScoped<IPortalContentViews, PortalContentViews>();
        services.AddScoped<IPortalContentService, PortalContentService>();
        services.AddScoped<IPortalPublishingService, PortalPublishingService>();
        services.AddScoped<IProjectFileCommentService, ProjectFileCommentService>();
        services.AddScoped<IWebsiteProjectService, WebsiteProjectService>();
        services.AddScoped<IWebsiteContentService, WebsiteContentService>();
        services.AddScoped<IPublicWebsiteService, PublicWebsiteService>();
        services.AddScoped<IWebsitePageService, WebsitePageService>();
        services.AddScoped<IWebsiteAnalyticsService, WebsiteAnalyticsService>();
        services.AddOptions<GoogleAnalyticsOptions>().BindConfiguration(GoogleAnalyticsOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate(o => !o.Enabled || (o.PropertyId.Length > 0 && o.PropertyId.All(char.IsAsciiDigit)),
                "GoogleAnalytics:PropertyId must be the property's number when Google Analytics is enabled.")
            .Validate(o => !o.Enabled || GoogleAnalyticsClient.KeyJson(o.ServiceAccountKeyBase64) is not null,
                "GoogleAnalytics:ServiceAccountKeyBase64 must be a service account's JSON key, base64-encoded, when Google Analytics is enabled.")
            .ValidateOnStart();
        // the demo server answers with made-up visitors instead of Google (docs/demo.md)
        services.AddSingleton<IGoogleAnalyticsClient>(sp => sp.GetRequiredService<IOptions<DemoOptions>>().Value.Enabled
            ? ActivatorUtilities.CreateInstance<DemoGoogleAnalyticsClient>(sp)
            : ActivatorUtilities.CreateInstance<GoogleAnalyticsClient>(sp));
        services.AddOptions<MetaOptions>().BindConfiguration(MetaOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate(o => o.Problem() is null, "Social:Meta needs its app ID, app secret, access token and Page ID when it is enabled.")
            .ValidateOnStart();
        // nothing about its requests is logged by the client factory: one of them carries the access token in its address
        services.AddHttpClient<MetaGraphClient>((provider, client) =>
            {
                // the client's own limit only has to outlast the longest call: each call is held to its own (MetaGraphClient.SendAsync)
                var meta = provider.GetRequiredService<IOptions<MetaOptions>>().Value;
                client.Timeout = TimeSpan.FromSeconds(Math.Max(meta.TimeoutSeconds, meta.UploadTimeoutSeconds) + 5);
            })
            .RemoveAllLoggers();
        // the demo server answers as a connected Page, Instagram account and ad account without calling Meta (docs/demo.md)
        services.AddTransient<IMetaClient>(sp => sp.GetRequiredService<IOptions<DemoOptions>>().Value.Enabled
            ? ActivatorUtilities.CreateInstance<DemoMetaClient>(sp)
            : sp.GetRequiredService<MetaGraphClient>());
        services.AddScoped<ISocialSettingsService, SocialSettingsService>();
        services.AddScoped<ISocialConnectionService, SocialConnectionService>();
        services.AddScoped<ISocialPermissionLetterService, SocialPermissionLetterService>();
        services.AddOptions<SocialMediaOptions>().BindConfiguration(SocialMediaOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
        services.AddSingleton<SocialMediaSignal>();
        services.AddScoped<SocialAssetViews>();
        services.AddScoped<ISocialAssetService, SocialAssetService>();
        services.AddScoped<ISocialUploadService, SocialUploadService>();
        services.AddSingleton<SocialVideos>();
        services.AddScoped<SocialVideoRenderer>();
        services.AddScoped<ISocialMediaProcessor, SocialMediaProcessor>();
        services.AddScoped<ISocialMediaMaintenance, SocialMediaMaintenance>();
        services.AddHostedService<SocialMediaWorker>();
        services.AddHostedService<SocialMediaCleanupJob>();
        services.AddOptions<SocialPublishingOptions>().BindConfiguration(SocialPublishingOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
        services.AddScoped<ISocialPostRepository, SocialPostRepository>();
        services.AddScoped<ISocialCampaignRepository, SocialCampaignRepository>();
        services.AddOptions<SocialAnalyticsOptions>().BindConfiguration(SocialAnalyticsOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
        services.AddScoped<ISocialAnalyticsRepository, SocialAnalyticsRepository>();
        services.AddScoped<ISocialInsightsReader, SocialInsightsReader>();
        services.AddScoped<ISocialAnalyticsService, SocialAnalyticsService>();
        services.AddScoped<ISocialAnalyticsWorkspaceService, SocialAnalyticsWorkspaceService>();
        services.AddScoped<ISocialAudienceService, SocialAudienceService>();
        services.AddScoped<ISocialPaidMediaService, SocialPaidMediaService>();
        services.AddScoped<ISocialFindingsService, SocialFindingsService>();
        services.AddScoped<ISocialMetricCheckService, SocialMetricCheckService>();
        services.AddHostedService<SocialInsightsJob>();
        services.AddOptions<SocialAdsOptions>().BindConfiguration(SocialAdsOptions.SectionName).ValidateDataAnnotations()
            .Validate(o => o.Problem() is null, "Social:Ads needs the ad account's id when it is enabled.").ValidateOnStart();
        services.AddScoped<ISocialAdsRepository, SocialAdsRepository>();
        services.AddScoped<ISocialAdsReader, SocialAdsReader>();
        services.AddScoped<ISocialAdsService, SocialAdsService>();
        services.AddScoped<ISocialBoostSuggestionService, SocialBoostSuggestionService>();
        services.AddScoped<ISocialLeadsService, SocialLeadsService>();
        services.AddHostedService<SocialAdsJob>();
        services.AddScoped<ISocialOutcomesRepository, SocialOutcomesRepository>();
        services.AddScoped<ISocialLinksService, SocialLinksService>();
        services.AddScoped<ISocialLinkVisitsReader, SocialLinkVisitsReader>();
        services.AddHostedService<SocialLinkVisitsJob>();
        services.AddScoped<ISocialEnquiriesService, SocialEnquiriesService>();
        services.AddScoped<ISocialOutcomesService, SocialOutcomesService>();
        services.AddHostedService<SocialEnquiryCleanupJob>();
        services.AddScoped<ISocialCampaignService, SocialCampaignService>();
        services.AddScoped<ISocialProjectPicturesService, SocialProjectPicturesService>();
        services.AddSingleton<SocialPublishSignal>();
        services.AddScoped<SocialRenderer>();
        services.AddScoped<SocialPostViews>();
        services.AddScoped<SocialNotifier>();
        services.AddScoped<SocialPostChanges>();
        services.AddScoped<ISocialPostService, SocialPostService>();
        services.AddScoped<ISocialPostPictureService, SocialPostPictureService>();
        services.AddScoped<ISocialPostVideoService, SocialPostVideoService>();
        services.AddScoped<ISocialNoticeService, SocialNoticeService>();
        services.AddScoped<ISocialCalendarService, SocialCalendarService>();
        services.AddScoped<ISocialPlanRunRepository, SocialPlanRunRepository>();
        services.AddSingleton<SocialPlanSignal>();
        services.AddSingleton<SocialPlanRunControl>();
        services.AddScoped<ISocialPlanRunService, SocialPlanRunService>();
        services.AddScoped<ISocialPlanRunner, SocialPlanRunner>();
        services.AddHostedService<SocialPlanWorker>();
        services.AddOptions<HiggsfieldOptions>().BindConfiguration(HiggsfieldOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate(o => o.Problem() is null, "Social:Higgsfield needs its key id, key secret, models and result hosts when it is enabled.")
            .ValidateOnStart();
        // nothing about its requests is logged by the client factory: each carries the key in its Authorization header
        services.AddHttpClient<HiggsfieldClient>((provider, client) =>
                // each call is held to its own limit (HiggsfieldClient.SendAsync); the client's only has to outlast it
                client.Timeout = TimeSpan.FromSeconds(provider.GetRequiredService<IOptions<HiggsfieldOptions>>().Value.TimeoutSeconds + 5))
            .RemoveAllLoggers();
        // made files are fetched with no key and no redirects, so a link can't lead anywhere but the allowed hosts
        services.AddHttpClient(HiggsfieldClient.ResultsClient, client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false })
            .RemoveAllLoggers();
        services.AddTransient<IHiggsfieldClient>(sp => sp.GetRequiredService<HiggsfieldClient>());
        services.AddScoped<SocialMediaLinks>();
        services.AddSingleton<SocialGenerationSignal>();
        services.AddScoped<ISocialGenerationRepository, SocialGenerationRepository>();
        services.AddScoped<ISocialGenerationService, SocialGenerationService>();
        services.AddScoped<ISocialPromptRepository, SocialPromptRepository>();
        services.AddScoped<ISocialPromptService, SocialPromptService>();
        services.AddScoped<ISocialGenerationRunner, SocialGenerationRunner>();
        services.AddHostedService<SocialGenerationWorker>();
        services.AddScoped<ITalentRepository, TalentRepository>();
        services.AddScoped<TalentCvStore>();
        services.AddScoped<TalentIntake>();
        services.AddScoped<TalentNotifier>();
        services.AddScoped<ITalentJobService, TalentJobService>();
        services.AddScoped<ITalentApplicationService, TalentApplicationService>();
        services.AddScoped<IPublicCareersService, PublicCareersService>();
        services.AddScoped<ITalentMaintenance, TalentMaintenance>();
        services.AddHostedService<TalentCleanupJob>();
        services.AddScoped<ISocialPublisher, SocialPublisher>();
        services.AddScoped<ISocialConnectionWatch, SocialConnectionWatch>();
        services.AddHostedService<SocialPublishJob>();
        services.AddHostedService<SocialConnectionJob>();

        // Research services: the providers, the cost ledger and caps, and the source registry (docs/research.md)
        services.AddOptions<ResearchOptions>().BindConfiguration(ResearchOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate(o => o.Problem() is null, "Research needs an Exa key when Exa is enabled, an https Exa address and no negative price.")
            .ValidateOnStart();
        services.AddSingleton<IResearchAnthropicClients, ResearchAnthropicClients>();
        services.AddSingleton<ResearchBudgetHolds>();
        services.AddSingleton<IResearchSpending, ResearchSpending>();
        services.AddScoped<IResearchRepository, ResearchRepository>();
        services.AddScoped<IResearchSourceRegistry, ResearchSourceRegistry>();
        services.AddScoped<IResearchClaude, ResearchClaudeClient>();
        // nothing about its requests is logged by the client factory: each carries the key in a header
        services.AddHttpClient<IExaClient, ExaSearchClient>(client => client.Timeout = Timeout.InfiniteTimeSpan).RemoveAllLoggers();

        // Lead Search: its settings, the search job and the deeper look (docs/lead-search.md)
        services.AddOptions<LeadSearchOptions>().BindConfiguration(LeadSearchOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate(o => o.Problem() is null, "LeadSearch needs caps within the month's, a model for each step and estimates above zero.")
            .ValidateOnStart();
        services.AddScoped<ILeadSearchRepository, LeadSearchRepository>();
        services.AddSingleton<LeadSearchSignal>();
        services.AddScoped<LeadSearchPass>();
        services.AddScoped<LeadDeeperLook>();
        services.AddScoped<ILeadSearchRunner, LeadSearchRunner>();
        services.AddScoped<LeadSearchViews>();
        services.AddScoped<ILeadService, LeadService>();
        services.AddScoped<ILeadSearchRunService, LeadSearchRunService>();
        services.AddScoped<ILeadSearchSetupService, LeadSearchSetupService>();
        services.AddHostedService<LeadSearchJob>();

        // the opportunity board: the work the company is trying to win (docs/lead-search.md, "Opportunities")
        services.AddScoped<IOpportunityRepository, OpportunityRepository>();
        services.AddScoped<OpportunityOrigins>();
        services.AddScoped<IOpportunityService, OpportunityService>();
        services.AddScoped<IOpportunityUpkeep, OpportunityUpkeep>();
        services.AddHostedService<OpportunityCleanupJob>();

        services.AddScoped<WebsitePlaceResolver>();
        services.AddSingleton<IPlaceDirectory, GeoNamesDirectory>();
        services.AddOptions<GeocodingOptions>().BindConfiguration(GeocodingOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
        services.AddHttpClient<IGeocoder, NominatimGeocoder>((provider, client) =>
            client.Timeout = TimeSpan.FromSeconds(provider.GetRequiredService<IOptions<GeocodingOptions>>().Value.TimeoutSeconds));
        services.AddScoped<IPortalPresentationService, PortalPresentationService>();
        services.AddScoped<IPortalDiscussionService, PortalDiscussionService>();
        services.AddScoped<IPortalNotificationService, PortalNotificationService>();
        services.AddScoped<IPortalContentMaintenance, PortalContentMaintenance>();
        services.AddHostedService<PortalContentCleanupJob>();
        services.AddScoped<IPermissionManagementService, PermissionManagementService>();
        services.AddScoped<IEmployeeService, EmployeeService>();
        services.AddScoped<ISignInEmailService, SignInEmailService>();
        services.AddScoped<IProjectFinanceService, ProjectFinanceService>();
        services.AddScoped<ICompanySettingsService, CompanySettingsService>();
        services.AddScoped<IWorkingTimeService, WorkingTimeService>();
        services.AddScoped<IScheduleService, ScheduleService>();
        services.AddScoped<IOverheadService, OverheadService>();
        services.AddScoped<ICompanyCashService, CompanyCashService>();
        services.AddScoped<IAccountLabelService, AccountLabelService>();
        services.AddScoped<IProjectTypeService, ProjectTypeService>();
        services.AddScoped<IHolidayCalendar, HolidayCalendar>();
        services.AddScoped<IHolidayService, HolidayService>();
        services.AddScoped<ICompanyCalendarService, CompanyCalendarService>();
        services.AddScoped<ICompanyOverviewService, CompanyOverviewService>();
        services.AddScoped<IPayrollInputs, PayrollInputs>();
        services.AddScoped<IOvertimeService, OvertimeService>();
        services.AddScoped<ISalaryService, SalaryService>();
        services.AddScoped<IMyTimeService, MyTimeService>();
        services.AddScoped<IHourExcuseService, HourExcuseService>();
        services.AddScoped<IExcuseTrimmer, ExcuseTrimmer>();
        services.AddScoped<ITimeOffService, TimeOffService>();
        services.AddScoped<ISalaryAdvanceSchedules, SalaryAdvanceSchedules>();
        services.AddScoped<IPayChangeEffects, PayChangeEffects>();
        services.AddScoped<ISalaryAdvanceService, SalaryAdvanceService>();
        services.AddScoped<ITimeOffWatch, TimeOffWatch>();
        services.AddScoped<ITimeOffSchedule, TimeOffSchedule>();
        services.AddScoped<IProjectPayService, ProjectPayService>();
        services.AddScoped<ITeamService, TeamService>();
        services.AddScoped<IMessagingService, MessagingService>();
        services.AddSingleton<IFileStorage, LocalFileStorage>();
        services.AddScoped<IFileService, FileService>();
        services.AddScoped<IPictureSizes, PictureSizes>();
        services.AddScoped<IFileClaims, FileClaims>();
        services.AddHostedService<FileCleanupJob>();
        services.AddScoped<ISetupService, SetupService>();
        services.AddScoped<IClientService, ClientService>();
        services.AddScoped<IProjectService, ProjectService>();
        services.AddScoped<IProjectAutoArchive, ProjectAutoArchive>();
        services.AddScoped<IProjectProgress, ProjectProgress>();
        services.AddScoped<IProjectStatusService, ProjectStatusService>();
        services.AddScoped<IProjectDeletionService, ProjectDeletionService>();
        services.AddScoped<IRequirementService, RequirementService>();
        services.AddScoped<IExpenseService, ExpenseService>();
        services.AddScoped<IExpenseCategoryService, ExpenseCategoryService>();
        services.AddScoped<IBoaService, BoaService>();
        services.AddScoped<IBillingSettingsService, BillingSettingsService>();
        services.AddHttpClient<IExchangeRateFeed, OpenExchangeRateFeed>((provider, client) =>
            client.Timeout = TimeSpan.FromSeconds(provider.GetRequiredService<IOptions<ExchangeRateFeedOptions>>().Value.TimeoutSeconds));
        services.AddScoped<IExchangeRateFeedService, ExchangeRateFeedService>();
        services.AddHostedService<ExchangeRateFeedJob>();
        services.AddScoped<IInvoiceService, InvoiceService>();
        services.AddScoped<IInvoiceScheduleService, InvoiceScheduleService>();
        services.AddScoped<IInvoiceReminderService, InvoiceReminderService>();
        services.AddScoped<IPaymentService, PaymentService>();
        services.AddScoped<IDomainSettingsService, DomainSettingsService>();
        services.AddScoped<IWorkLogNotifier, WorkLogNotifier>();
        services.AddScoped<IWorkEntryService, WorkEntryService>();
        services.AddScoped<IOpenMonths, OpenMonthsService>();
        services.AddScoped<IReopenedMonthService, ReopenedMonthService>();
        services.AddScoped<IWorkEntryQueryService, WorkEntryQueryService>();
        services.AddScoped<IWorkEntryCommentService, WorkEntryCommentService>();
        services.AddScoped<IMyWorkService, MyWorkService>();
        services.AddScoped<IWorkInsightsService, WorkInsightsService>();
        services.AddScoped<IMeetingService, MeetingService>();
        services.AddScoped<IMeetingReminders, MeetingReminders>();
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<IUtilizationService, UtilizationService>();
        services.AddScoped<IWorkAnalysisService, WorkAnalysisService>();
        services.AddScoped<IWorkloadService, WorkloadService>();
        services.AddScoped<IMonthlyReportService, MonthlyReportService>();
        services.AddScoped<IAnnualReportService, AnnualReportService>();
        services.AddScoped<ProgressEarnings>();
        services.AddScoped<INotLoggingService, NotLoggingService>();
        services.AddScoped<IMoneyRollupService, MoneyRollupService>();
        services.AddScoped<IFinanceInsightService, FinanceInsightService>();
        services.AddScoped<IDomainInsightService, DomainInsightService>();
        services.AddScoped<ICashForecastService, CashForecastService>();
        services.AddScoped<IPipelineService, PipelineService>();
        services.AddScoped<IDomainFinanceService, DomainFinanceService>();
        services.AddScoped<IDashboardService, DashboardService>();
        services.AddScoped<IActivityFeedService, ActivityFeedService>();
        services.AddScoped<INotificationSender, NotificationSender>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<INotificationSettingsService, NotificationSettingsService>();
        services.AddScoped<IProjectNotifier, ProjectNotifier>();
        services.AddScoped<IScheduledNotifications, ScheduledNotifications>();
        services.AddHostedService<NotificationScheduler>();
        services.AddHostedService<NotificationCleanupJob>();
        services.AddScoped<ISiteExpenseService, SiteExpenseService>();
        services.AddScoped<ILabourService, LabourService>();
        services.AddScoped<IBoqService, BoqService>();
        services.AddScoped<IDocumentService, DocumentService>();
        services.AddScoped<ISiteRecordsService, SiteRecordsService>();
        services.AddScoped<ISiteLogService, SiteLogService>();
        // nothing about its requests is logged by the client factory: each carries the key in its Authorization header
        services.AddHttpClient(OpenAiVoiceTranscriber.ClientName, client => client.Timeout = TimeSpan.FromSeconds(60)).RemoveAllLoggers();
        services.AddTransient<IVoiceTranscriber, OpenAiVoiceTranscriber>();
        services.AddSingleton<VoiceTranscriptSignal>();
        services.AddScoped<IVoiceTranscriptRunner, VoiceTranscriptRunner>();
        services.AddHostedService<VoiceTranscriptWorker>();
        services.AddScoped<IPocketService, PocketService>();
        services.AddScoped<IProfitFloor, ProfitFloor>();
        services.AddScoped<IBlockedChangeRecorder, BlockedChangeRecorder>();
        services.AddScoped<IBlockedChangeService, BlockedChangeService>();
        services.AddScoped<IProjectDepartmentService, ProjectDepartmentService>();
        services.AddScoped<IProjectBudgetService, ProjectBudgetService>();
        services.AddScoped<IDesignVoService, DesignVoService>();
        services.AddScoped<ISiteMoneyService, SiteMoneyService>();
        services.AddScoped<ISupervisionWithdrawalService, SupervisionWithdrawalService>();
        services.AddScoped<IAccountFiguresService, AccountFiguresService>();
        services.AddScoped<IBoardLayoutService, BoardLayoutService>();
        services.AddScoped<IDeviceService, DeviceService>();
        services.AddScoped<IWebPushService, WebPushService>();
        services.AddHostedService<DeviceCleanupJob>();
        services.AddSingleton<PushChannel>();
        services.AddSingleton<PushThrottle>();
        services.AddSingleton<PushReceipts>();
        services.AddSingleton<ReminderLog>();
        services.AddScoped<IPushReminders, PushReminders>();
        services.AddScoped<IPushQueue, PushQueue>();
        services.AddScoped<IPushDelivery, PushDelivery>();
        services.AddHttpClient<ExpoPushProvider>(client => client.Timeout = TimeSpan.FromSeconds(20))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All });
        // never follows a redirect: it only ever posts to the browsers' own push services (WebPushEndpoints)
        services.AddHttpClient<WebPushProvider>(client => client.Timeout = TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
        services.AddTransient<IPushProvider, PushRouter>();
        services.AddHostedService<PushDispatcher>();
        services.AddHostedService<PushReceiptsJob>();
        services.AddScoped<ISearchService, SearchService>();
        services.AddScoped<IBugReportService, BugReportService>();
        services.AddSingleton<IEmailSender, SmtpEmailSender>();

        services.AddProton();
        // last, so they wrap the real senders: no email, file, notification or live signal while a Proton tool runs
        services.AddProtonSideEffectGuards();

        return services;
    }
}
