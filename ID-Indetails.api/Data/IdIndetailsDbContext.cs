using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using Microsoft.EntityFrameworkCore;

namespace ID_Indetails.api.Data;

public class IdIndetailsDbContext(DbContextOptions<IdIndetailsDbContext> options) : DbContext(options)
{
    // Identity and access
    public DbSet<Domain> Domains => Set<Domain>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<UserPermissionOverride> UserPermissionOverrides => Set<UserPermissionOverride>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Team> Teams => Set<Team>();
    public DbSet<EmploymentPeriod> EmploymentPeriods => Set<EmploymentPeriod>();

    public DbSet<UserPayHistory> UserPayHistory => Set<UserPayHistory>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<UserInvitation> UserInvitations => Set<UserInvitation>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<PortalAccount> PortalAccounts => Set<PortalAccount>();
    public DbSet<PortalProjectAccess> PortalProjectAccess => Set<PortalProjectAccess>();
    public DbSet<PortalInvitation> PortalInvitations => Set<PortalInvitation>();
    public DbSet<PortalRefreshToken> PortalRefreshTokens => Set<PortalRefreshToken>();
    public DbSet<PortalPasswordResetToken> PortalPasswordResetTokens => Set<PortalPasswordResetToken>();
    public DbSet<PortalUpload> PortalUploads => Set<PortalUpload>();
    public DbSet<PortalFile> PortalFiles => Set<PortalFile>();
    public DbSet<PortalItem> PortalItems => Set<PortalItem>();
    public DbSet<PortalSettings> PortalSettings => Set<PortalSettings>();
    public DbSet<PortalHeroImage> PortalHeroImages => Set<PortalHeroImage>();
    public DbSet<PortalMessage> PortalMessages => Set<PortalMessage>();
    public DbSet<PortalComment> PortalComments => Set<PortalComment>();
    public DbSet<PortalRead> PortalReads => Set<PortalRead>();
    public DbSet<PortalCommentRead> PortalCommentReads => Set<PortalCommentRead>();
    public DbSet<PortalMention> PortalMentions => Set<PortalMention>();
    public DbSet<PortalNotification> PortalNotifications => Set<PortalNotification>();
    public DbSet<ProjectFileComment> ProjectFileComments => Set<ProjectFileComment>();
    public DbSet<WebsiteProject> WebsiteProjects => Set<WebsiteProject>();
    public DbSet<WebsiteProjectImage> WebsiteProjectImages => Set<WebsiteProjectImage>();
    public DbSet<WebsiteOffering> WebsiteServices => Set<WebsiteOffering>();
    public DbSet<WebsiteLocation> WebsiteLocations => Set<WebsiteLocation>();
    public DbSet<WebsiteSocialLink> WebsiteSocialLinks => Set<WebsiteSocialLink>();

    // Social media
    public DbSet<SocialSettings> SocialSettings => Set<SocialSettings>();
    public DbSet<SocialAccount> SocialAccounts => Set<SocialAccount>();
    public DbSet<SocialUpload> SocialUploads => Set<SocialUpload>();
    public DbSet<SocialAsset> SocialAssets => Set<SocialAsset>();
    public DbSet<SocialPost> SocialPosts => Set<SocialPost>();
    public DbSet<SocialPostMedia> SocialPostMedia => Set<SocialPostMedia>();
    public DbSet<SocialPostTarget> SocialPostTargets => Set<SocialPostTarget>();
    public DbSet<SocialRender> SocialRenders => Set<SocialRender>();
    public DbSet<SocialCampaign> SocialCampaigns => Set<SocialCampaign>();
    public DbSet<SocialPublishedItem> SocialPublishedItems => Set<SocialPublishedItem>();
    public DbSet<SocialPostMetric> SocialPostMetrics => Set<SocialPostMetric>();
    public DbSet<SocialAccountMetric> SocialAccountMetrics => Set<SocialAccountMetric>();
    public DbSet<SocialAccountBreakdown> SocialAccountBreakdowns => Set<SocialAccountBreakdown>();
    public DbSet<SocialAudienceSnapshot> SocialAudienceSnapshots => Set<SocialAudienceSnapshot>();
    public DbSet<SocialFollowerHour> SocialFollowerHours => Set<SocialFollowerHour>();
    public DbSet<SocialMetricCheck> SocialMetricChecks => Set<SocialMetricCheck>();
    public DbSet<SocialAdCampaign> SocialAdCampaigns => Set<SocialAdCampaign>();
    public DbSet<SocialAdMetric> SocialAdMetrics => Set<SocialAdMetric>();
    public DbSet<SocialAdBreakdown> SocialAdBreakdowns => Set<SocialAdBreakdown>();
    public DbSet<SocialLinkVisit> SocialLinkVisits => Set<SocialLinkVisit>();
    public DbSet<WebsiteEnquiry> WebsiteEnquiries => Set<WebsiteEnquiry>();
    public DbSet<SocialLead> SocialLeads => Set<SocialLead>();
    public DbSet<SocialPlanRun> SocialPlanRuns => Set<SocialPlanRun>();
    public DbSet<SocialPlanRunCampaign> SocialPlanRunCampaigns => Set<SocialPlanRunCampaign>();
    public DbSet<SocialGeneration> SocialGenerations => Set<SocialGeneration>();
    public DbSet<SocialPrompt> SocialPrompts => Set<SocialPrompt>();
    public DbSet<SocialGenerationCap> SocialGenerationCaps => Set<SocialGenerationCap>();

    // Talent: job openings and the people who apply
    public DbSet<JobPosition> JobPositions => Set<JobPosition>();
    public DbSet<JobRequirement> JobRequirements => Set<JobRequirement>();
    public DbSet<Applicant> Applicants => Set<Applicant>();
    public DbSet<JobApplication> JobApplications => Set<JobApplication>();

    // Clients and projects
    public DbSet<Client> Clients => Set<Client>();
    public DbSet<ClientContact> ClientContacts => Set<ClientContact>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectRequirement> ProjectRequirements => Set<ProjectRequirement>();
    public DbSet<RequirementAssignee> RequirementAssignees => Set<RequirementAssignee>();
    public DbSet<ProjectMeeting> ProjectMeetings => Set<ProjectMeeting>();
    public DbSet<MeetingAttendee> MeetingAttendees => Set<MeetingAttendee>();
    public DbSet<ProjectExpense> ProjectExpenses => Set<ProjectExpense>();

    // Design work tracking
    public DbSet<WorkEntry> WorkEntries => Set<WorkEntry>();
    public DbSet<WorkEntryComment> WorkEntryComments => Set<WorkEntryComment>();

    // Execution site costs
    public DbSet<SiteExpense> SiteExpenses => Set<SiteExpense>();
    public DbSet<LabourWeek> LabourWeeks => Set<LabourWeek>();
    public DbSet<LabourWeekDay> LabourWeekDays => Set<LabourWeekDay>();
    public DbSet<ProjectLabourDefault> ProjectLabourDefaults => Set<ProjectLabourDefault>();

    public DbSet<ProjectPaymentChange> ProjectPaymentChanges => Set<ProjectPaymentChange>();

    public DbSet<ProjectStaff> ProjectStaff => Set<ProjectStaff>();

    public DbSet<ProjectDepartment> ProjectDepartments => Set<ProjectDepartment>();

    public DbSet<ProjectDepartmentChange> ProjectDepartmentChanges => Set<ProjectDepartmentChange>();

    public DbSet<ProjectBudget> ProjectBudgets => Set<ProjectBudget>();

    public DbSet<ProjectBudgetLine> ProjectBudgetLines => Set<ProjectBudgetLine>();

    public DbSet<DesignVo> DesignVos => Set<DesignVo>();

    public DbSet<DesignVoLine> DesignVoLines => Set<DesignVoLine>();

    public DbSet<DesignVoAllocation> DesignVoAllocations => Set<DesignVoAllocation>();

    public DbSet<SiteLog> SiteLogs => Set<SiteLog>();

    public DbSet<SiteLogPhoto> SiteLogPhotos => Set<SiteLogPhoto>();

    public DbSet<PocketEntry> PocketEntries => Set<PocketEntry>();

    public DbSet<PocketRequest> PocketRequests => Set<PocketRequest>();

    public DbSet<SupervisionWithdrawal> SupervisionWithdrawals => Set<SupervisionWithdrawal>();







    public DbSet<BlockedChange> BlockedChanges => Set<BlockedChange>();

    public DbSet<Boq> Boqs => Set<Boq>();
    public DbSet<BoqLine> BoqLines => Set<BoqLine>();
    public DbSet<BoqDelivery> BoqDeliveries => Set<BoqDelivery>();
    public DbSet<BoqSequence> BoqSequences => Set<BoqSequence>();

    // Working time and the hours ledger
    public DbSet<WorkingTimePolicy> WorkingTimePolicies => Set<WorkingTimePolicy>();
    public DbSet<UserSchedule> UserSchedules => Set<UserSchedule>();
    public DbSet<UserScheduleDay> UserScheduleDays => Set<UserScheduleDay>();
    public DbSet<HourExcuse> HourExcuses => Set<HourExcuse>();
    public DbSet<HourExcuseDay> HourExcuseDays => Set<HourExcuseDay>();
    public DbSet<TimeOffRequest> TimeOffRequests => Set<TimeOffRequest>();
    public DbSet<CompanyHoliday> CompanyHolidays => Set<CompanyHoliday>();
    public DbSet<CompanyHolidayDay> CompanyHolidayDays => Set<CompanyHolidayDay>();

    // Billing
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();
    public DbSet<InvoiceDelivery> InvoiceDeliveries => Set<InvoiceDelivery>();
    public DbSet<InvoiceSequence> InvoiceSequences => Set<InvoiceSequence>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<BillingSettings> BillingSettings => Set<BillingSettings>();
    public DbSet<ExchangeRate> ExchangeRates => Set<ExchangeRate>();

    // Company layer
    public DbSet<OverheadGroup> OverheadGroups => Set<OverheadGroup>();
    public DbSet<AccountLabel> AccountLabels => Set<AccountLabel>();
    public DbSet<ProjectType> ProjectTypes => Set<ProjectType>();

    public DbSet<OverheadItem> OverheadItems => Set<OverheadItem>();
    public DbSet<OverheadAmount> OverheadAmounts => Set<OverheadAmount>();
    public DbSet<OneOffExpense> OneOffExpenses => Set<OneOffExpense>();
    public DbSet<CompanyCashOpening> CompanyCashOpenings => Set<CompanyCashOpening>();
    public DbSet<CompanyCashAdjustment> CompanyCashAdjustments => Set<CompanyCashAdjustment>();
    public DbSet<SalaryAdvance> SalaryAdvances => Set<SalaryAdvance>();
    public DbSet<SalaryAdvanceRepayment> SalaryAdvanceRepayments => Set<SalaryAdvanceRepayment>();
    public DbSet<CompanySettings> CompanySettings => Set<CompanySettings>();
    public DbSet<DomainSettings> DomainSettings => Set<DomainSettings>();

    // Activity, messaging and files
    public DbSet<ActivityEvent> ActivityEvents => Set<ActivityEvent>();
    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<NotificationSentKey> NotificationSentKeys => Set<NotificationSentKey>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<MessageMention> MessageMentions => Set<MessageMention>();
    public DbSet<MessageAttachment> MessageAttachments => Set<MessageAttachment>();
    public DbSet<ConversationRead> ConversationReads => Set<ConversationRead>();
    public DbSet<ConversationMember> ConversationMembers => Set<ConversationMember>();
    public DbSet<MessageRead> MessageReads => Set<MessageRead>();
    public DbSet<ReopenedMonth> ReopenedMonths => Set<ReopenedMonth>();
    public DbSet<ExpenseCategory> ExpenseCategories => Set<ExpenseCategory>();
    public DbSet<BoaEntry> BoaEntries => Set<BoaEntry>();
    public DbSet<StoredFile> Files => Set<StoredFile>();
    public DbSet<UserBoardLayout> UserBoardLayouts => Set<UserBoardLayout>();
    public DbSet<UserDevice> UserDevices => Set<UserDevice>();
    public DbSet<UserNotificationSettings> UserNotificationSettings => Set<UserNotificationSettings>();
    public DbSet<UserNotificationMute> UserNotificationMutes => Set<UserNotificationMute>();

    // Proton
    public DbSet<ProtonUsage> ProtonUsage => Set<ProtonUsage>();
    public DbSet<ProtonBudgetTopUp> ProtonBudgetTopUps => Set<ProtonBudgetTopUp>();
    public DbSet<ProtonAction> ProtonActions => Set<ProtonAction>();

    public DbSet<ProtonMemory> ProtonMemories => Set<ProtonMemory>();
    public DbSet<ProtonOffer> ProtonOffers => Set<ProtonOffer>();

    public DbSet<ProtonCommitment> ProtonCommitments => Set<ProtonCommitment>();
    public DbSet<ProtonStoredConversation> ProtonConversations => Set<ProtonStoredConversation>();
    public DbSet<ProtonStoredMessage> ProtonConversationMessages => Set<ProtonStoredMessage>();

    // Research services: the shared cost ledger and source registry, and Lead Search
    public DbSet<ResearchCost> ResearchCosts => Set<ResearchCost>();
    public DbSet<ResearchSource> ResearchSources => Set<ResearchSource>();
    public DbSet<LeadSearchSettings> LeadSearchSettings => Set<LeadSearchSettings>();
    public DbSet<LeadObjective> LeadObjectives => Set<LeadObjective>();
    public DbSet<LeadSearchRun> LeadSearchRuns => Set<LeadSearchRun>();
    public DbSet<Lead> Leads => Set<Lead>();
    public DbSet<LeadEvidence> LeadEvidence => Set<LeadEvidence>();
    public DbSet<LeadHit> LeadHits => Set<LeadHit>();

    // the opportunity board: the work the company is trying to win
    public DbSet<Opportunity> Opportunities => Set<Opportunity>();
    public DbSet<OpportunityEvent> OpportunityEvents => Set<OpportunityEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(IdIndetailsDbContext).Assembly);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Money: DECIMAL(18,2) unless a configuration says otherwise (rates, quantities).
        configurationBuilder.Properties<decimal>().HavePrecision(18, 2);

        // Timestamps: DATETIME(3), always UTC.
        configurationBuilder.Properties<DateTime>()
            .HavePrecision(3)
            .HaveConversion<UtcDateTimeConverter>();

        // Strings: VARCHAR(255) by default so every text column is indexable; long text
        // columns opt into TEXT explicitly.
        configurationBuilder.Properties<string>().HaveMaxLength(255);

        // Enums: readable snake_case strings, limited by a CHECK constraint per column.
        StoreAsSnakeCase<UserStatus>(configurationBuilder);
        StoreAsSnakeCase<BrandTheme>(configurationBuilder);
        StoreAsSnakeCase<OrbStyle>(configurationBuilder);
        StoreAsSnakeCase<ProjectStatus>(configurationBuilder);
        StoreAsSnakeCase<PocketEntryKind>(configurationBuilder);
        StoreAsSnakeCase<PocketRequestStatus>(configurationBuilder);
        StoreAsSnakeCase<BlockedChangeKind>(configurationBuilder);
        StoreAsSnakeCase<BlockedChangeStatus>(configurationBuilder);
        StoreAsSnakeCase<BillingType>(configurationBuilder);
        StoreAsSnakeCase<ContactKind>(configurationBuilder);
        StoreAsSnakeCase<DeliveryChannel>(configurationBuilder);
        StoreAsSnakeCase<PaymentMethod>(configurationBuilder);
        StoreAsSnakeCase<ConversationType>(configurationBuilder);
        StoreAsSnakeCase<EditWindow>(configurationBuilder);
        StoreAsSnakeCase<EntryNotificationMode>(configurationBuilder);
        StoreAsSnakeCase<ExcuseKind>(configurationBuilder);
        StoreAsSnakeCase<BoqKind>(configurationBuilder);
        StoreAsSnakeCase<BoqStatus>(configurationBuilder);
        StoreAsSnakeCase<BoqAdjustmentType>(configurationBuilder);
        StoreAsSnakeCase<BoqLineNature>(configurationBuilder);
        StoreAsSnakeCase<PermissionEffect>(configurationBuilder);
        StoreAsSnakeCase<ProtonOutcome>(configurationBuilder);
        StoreAsSnakeCase<ProtonChannel>(configurationBuilder);
        StoreAsSnakeCase<ProtonMessageRole>(configurationBuilder);
        StoreAsSnakeCase<ProtonMessageOrigin>(configurationBuilder);
        StoreAsSnakeCase<ProtonActionStatus>(configurationBuilder);
        StoreAsSnakeCase<ProtonActionRisk>(configurationBuilder);
        StoreAsSnakeCase<ProtonOfferMoment>(configurationBuilder);
        StoreAsSnakeCase<ProtonOfferAnswer>(configurationBuilder);
        StoreAsSnakeCase<ProtonCommitmentKind>(configurationBuilder);
        StoreAsSnakeCase<ProtonCommitmentStatus>(configurationBuilder);
        StoreAsSnakeCase<RefreshTokenClient>(configurationBuilder);
        StoreAsSnakeCase<RevokeReason>(configurationBuilder);
        StoreAsSnakeCase<PushProvider>(configurationBuilder);
        StoreAsSnakeCase<DevicePlatform>(configurationBuilder);
        StoreAsSnakeCase<NotificationCategory>(configurationBuilder);
        StoreAsSnakeCase<PortalAccountStatus>(configurationBuilder);
        StoreAsSnakeCase<PortalSection>(configurationBuilder);
        StoreAsSnakeCase<PortalUploadStatus>(configurationBuilder);
        StoreAsSnakeCase<PortalNotificationKind>(configurationBuilder);
        StoreAsSnakeCase<WebsiteProjectStatus>(configurationBuilder);
        StoreAsSnakeCase<ProjectDepartmentChangeKind>(configurationBuilder);
        StoreAsSnakeCase<DesignVoStatus>(configurationBuilder);
        StoreAsSnakeCase<DesignVoSplit>(configurationBuilder);
        StoreAsSnakeCase<OwedSettlement>(configurationBuilder);
        StoreAsSnakeCase<TimeOffStatus>(configurationBuilder);
        StoreAsSnakeCase<SalaryAdvanceStatus>(configurationBuilder);
        StoreAsSnakeCase<SalaryAdvanceSettlement>(configurationBuilder);
        StoreAsSnakeCase<SocialPlatform>(configurationBuilder);
        StoreAsSnakeCase<SocialAccountStatus>(configurationBuilder);
        StoreAsSnakeCase<SocialAssetKind>(configurationBuilder);
        StoreAsSnakeCase<SocialAssetStatus>(configurationBuilder);
        StoreAsSnakeCase<SocialAssetSource>(configurationBuilder);
        StoreAsSnakeCase<SocialPostStatus>(configurationBuilder);
        StoreAsSnakeCase<SocialTargetStatus>(configurationBuilder);
        StoreAsSnakeCase<SocialPlacement>(configurationBuilder);
        StoreAsSnakeCase<SocialShape>(configurationBuilder);
        StoreAsSnakeCase<SocialAdGoal>(configurationBuilder);
        StoreAsSnakeCase<SocialAdStatus>(configurationBuilder);
        StoreAsSnakeCase<SocialAdStep>(configurationBuilder);
        StoreAsSnakeCase<SocialAdChat>(configurationBuilder);
        StoreAsSnakeCase<SocialLeadStatus>(configurationBuilder);
        StoreAsSnakeCase<SocialPlanRunStatus>(configurationBuilder);
        StoreAsSnakeCase<SocialGenerationKind>(configurationBuilder);
        StoreAsSnakeCase<SocialGenerationStatus>(configurationBuilder);
        StoreAsSnakeCase<SocialPlanCampaignStatus>(configurationBuilder);
        StoreAsSnakeCase<SocialMetricLevel>(configurationBuilder);
        StoreAsSnakeCase<SocialMetricStatus>(configurationBuilder);
        StoreAsSnakeCase<SocialItemFormat>(configurationBuilder);
        StoreAsSnakeCase<SocialBreakdownMetric>(configurationBuilder);
        StoreAsSnakeCase<SocialBreakdownDimension>(configurationBuilder);
        StoreAsSnakeCase<SocialAudience>(configurationBuilder);
        StoreAsSnakeCase<SocialAudienceDimension>(configurationBuilder);
        StoreAsSnakeCase<SocialAdDimension>(configurationBuilder);
        StoreAsSnakeCase<ClientSource>(configurationBuilder);
        StoreAsSnakeCase<ResearchService>(configurationBuilder);
        StoreAsSnakeCase<ResearchProvider>(configurationBuilder);
        StoreAsSnakeCase<ResearchSearchStatus>(configurationBuilder);
        StoreAsSnakeCase<LeadSearchRunKind>(configurationBuilder);
        StoreAsSnakeCase<LeadSearchStopReason>(configurationBuilder);
        StoreAsSnakeCase<LeadObjectiveWindow>(configurationBuilder);
        StoreAsSnakeCase<LeadIntent>(configurationBuilder);
        StoreAsSnakeCase<LeadStage>(configurationBuilder);
        StoreAsSnakeCase<LeadService>(configurationBuilder);
        StoreAsSnakeCase<LeadLabel>(configurationBuilder);
        StoreAsSnakeCase<LeadDateSource>(configurationBuilder);
        StoreAsSnakeCase<LeadStatus>(configurationBuilder);
        StoreAsSnakeCase<LeadClientMatch>(configurationBuilder);
        StoreAsSnakeCase<LeadEvidenceSource>(configurationBuilder);
        StoreAsSnakeCase<LeadApproach>(configurationBuilder);
        StoreAsSnakeCase<OpportunityStage>(configurationBuilder);
        StoreAsSnakeCase<OpportunitySource>(configurationBuilder);
        StoreAsSnakeCase<OpportunityLostReason>(configurationBuilder);
        StoreAsSnakeCase<OpportunityEventKind>(configurationBuilder);
        StoreAsSnakeCase<JobPositionStatus>(configurationBuilder);
        StoreAsSnakeCase<JobWorkplace>(configurationBuilder);
        StoreAsSnakeCase<JobContractType>(configurationBuilder);
        StoreAsSnakeCase<JobPortfolioRule>(configurationBuilder);
        StoreAsSnakeCase<JobApplicationStatus>(configurationBuilder);
        StoreAsSnakeCase<RightToWork>(configurationBuilder);
    }

    private static void StoreAsSnakeCase<TEnum>(ModelConfigurationBuilder configurationBuilder)
        where TEnum : struct, Enum
        => configurationBuilder.Properties<TEnum>()
            .HaveConversion<SnakeCaseEnumConverter<TEnum>>()
            .HaveMaxLength(20);
}
