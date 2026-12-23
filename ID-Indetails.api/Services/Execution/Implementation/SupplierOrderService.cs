using System.Text.Json;
using System.Text.Json.Serialization;
using ID_Indetails.api.Authorization;
using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Business.Execution;
using ID_Indetails.api.Business.Projects;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Execution;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.DTO.Response.Execution;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Models;
using ID_Indetails.api.Repositories.Billing.Abstraction;
using ID_Indetails.api.Repositories.Common.Abstraction;
using ID_Indetails.api.Repositories.Execution.Abstraction;
using ID_Indetails.api.Repositories.Projects.Abstraction;
using ID_Indetails.api.Services.Auth.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Documents.Abstraction;
using ID_Indetails.api.Services.Documents.Implementation;
using ID_Indetails.api.Services.Execution.Abstraction;

namespace ID_Indetails.api.Services.Execution.Implementation;

public sealed class SupplierOrderService(
    ICurrentUser currentUser,
    IPermissionService permissions,
    IProjectRepository projects,
    ISupplierOrderRepository orders,
    IExchangeRateRepository exchangeRates,
    IDocumentService documents,
    IUnitOfWork unitOfWork,
    IClock clock) : ISupplierOrderService
{
    private const string OrderNotFound = "Order not found.";

    /// <summary>How the content is kept: camelCase names and snake_case enums, as the API writes them.</summary>
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    public async Task<IReadOnlyList<SupplierOrderProjectResponse>> ProjectsAsync(CancellationToken cancellationToken = default)
    {
        await ActorAsync(cancellationToken);
        return (await orders.ProjectsAsync(cancellationToken)).Select(ToResponse).ToList();
    }

    public async Task<PagedResponse<SupplierOrderSummaryResponse>> ListAsync(SupplierOrderListQuery query, CancellationToken cancellationToken = default)
    {
        var actor = await ActorAsync(cancellationToken);
        long? onlyOf = ManagesAll(actor) ? null : actor.UserId;
        var (items, total) = await orders.SearchAsync(
            new SupplierOrderSearch(onlyOf, query.ProjectId, query.Search?.Trim(), query.Page, query.PageSize), cancellationToken);
        var lastEdited = await orders.LastEditedAsync(items.Select(i => i.Order.ProjectId).Distinct().ToList(), onlyOf, cancellationToken);
        var summaries = items.Select(v => new SupplierOrderSummaryResponse(
            v.Order.Id, v.Order.Number, v.Order.Currency, v.Order.OrderDate, v.Order.Total, ToResponse(v.Project),
            new PersonRefResponse(v.Order.CreatedById, v.CreatedByName), v.Order.CreatedAt, v.Order.UpdatedAt,
            lastEdited.Contains(v.Order.Id), CanEdit(actor, v))).ToList();
        return new PagedResponse<SupplierOrderSummaryResponse>(summaries, query.Page, query.PageSize, total);
    }

    public async Task<SupplierOrderResponse> GetAsync(long id, CancellationToken cancellationToken = default)
    {
        var actor = await ActorAsync(cancellationToken);
        return await DescribeAsync(actor, await ReachableAsync(actor, id, cancellationToken), cancellationToken);
    }

    public async Task<SupplierOrderResponse> CreateAsync(long projectId, CreateSupplierOrderRequest request, CancellationToken cancellationToken = default)
    {
        var actor = (await ActorAsync(cancellationToken)).Require(PermissionCodes.SupplierOrderCreate);
        await OpenProjectAsync(actor, projectId, cancellationToken);
        var currency = request.Currency ?? SupplierOrderRules.Usd;
        var content = SupplierOrderRules.DefaultContent();
        var id = await AddAsync(actor, projectId, currency, request.OrderDate ?? clock.CompanyToday, content, cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    public async Task<SupplierOrderResponse> SaveAsync(long id, SaveSupplierOrderRequest request, CancellationToken cancellationToken = default)
    {
        var actor = await ActorAsync(cancellationToken);
        var view = await ReachableAsync(actor, id, cancellationToken);
        await OpenProjectAsync(actor, view.Order.ProjectId, cancellationToken);
        var order = await orders.GetForUpdateAsync(id, cancellationToken) ?? throw new NotFoundException(OrderNotFound);
        if (request.UpdatedAt is { } loaded && Math.Abs((order.UpdatedAt - loaded).Ticks) >= TimeSpan.TicksPerMillisecond)
        {
            throw new ConflictException(ErrorCodes.SupplierOrderChanged, "Someone saved this order after you opened it. Reload it to see their changes.");
        }

        var content = Normalise(request.Content, request.Currency);
        order.SupplierName = request.SupplierName?.Trim() ?? string.Empty;
        order.Currency = request.Currency;
        order.OrderDate = request.OrderDate;
        order.Content = JsonSerializer.Serialize(content, Json);
        order.Total = TotalOf(content, request.Currency);
        order.UpdatedAt = clock.UtcNow;
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    public async Task<SupplierOrderResponse> DuplicateAsync(long id, CancellationToken cancellationToken = default)
    {
        var actor = (await ActorAsync(cancellationToken)).Require(PermissionCodes.SupplierOrderCreate);
        var view = await ReachableAsync(actor, id, cancellationToken);
        await OpenProjectAsync(actor, view.Order.ProjectId, cancellationToken);
        var copy = await AddAsync(actor, view.Order.ProjectId, view.Order.Currency, clock.CompanyToday,
            Read(view.Order.Content), cancellationToken, view.Order.SupplierName);
        return await GetAsync(copy, cancellationToken);
    }

    public async Task DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        var actor = await ActorAsync(cancellationToken);
        var view = await ReachableAsync(actor, id, cancellationToken);
        await OpenProjectAsync(actor, view.Order.ProjectId, cancellationToken);
        var order = await orders.GetForUpdateAsync(id, cancellationToken) ?? throw new NotFoundException(OrderNotFound);
        order.DeletedAt = clock.UtcNow;
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    public async Task<SupplierOrderRateResponse> RateAsync(SupplierOrderRateQuery query, CancellationToken cancellationToken = default)
    {
        await ActorAsync(cancellationToken);
        var day = query.Date ?? clock.CompanyToday;
        var rate = await exchangeRates.GetInForceAsync(SupplierOrderRules.Lbp, day, cancellationToken);
        return new SupplierOrderRateResponse(day, rate?.RatePerUsd, rate?.EffectiveFrom);
    }

    public async Task<PdfFile> PdfAsync(long id, CancellationToken cancellationToken = default)
    {
        var order = await GetAsync(id, cancellationToken);
        var head = await documents.LetterheadAsync(cancellationToken);
        return new PdfFile(SupplierOrderPdf.Render(order, head, clock.CompanyToday), order.Number.ToLowerInvariant() + ".pdf");
    }

    /// <summary>Numbers and saves a new order; the number is taken under a lock, so it is never handed out twice.</summary>
    private async Task<long> AddAsync(
        UserAccess actor, long projectId, string currency, DateOnly date, SupplierOrderContent content, CancellationToken cancellationToken,
        string supplier = "")
    {
        content = Normalise(content, currency);
        var now = clock.UtcNow;
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
        var year = clock.CompanyToday.Year;
        var order = new SupplierOrder
        {
            ProjectId = projectId,
            Number = SupplierOrderRules.Number(year, await orders.NextSequenceAsync(year, cancellationToken)),
            SupplierName = supplier,
            Currency = currency,
            OrderDate = date,
            Content = JsonSerializer.Serialize(content, Json),
            Total = TotalOf(content, currency),
            CreatedById = actor.UserId,
            CreatedAt = now,
            UpdatedAt = now,
        };
        orders.Add(order);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return order.Id;
    }

    /// <summary>An order on Execution the caller may reach: their own, or anyone's with the manage permission. Others read as not found.</summary>
    private async Task<SupplierOrderView> ReachableAsync(UserAccess actor, long id, CancellationToken cancellationToken)
    {
        var view = await orders.GetAsync(id, cancellationToken);
        return view is not null && actor.CanSee(DomainCodes.Execution)
               && SupplierOrderRules.CanReach(view.Order.CreatedById == actor.UserId, ManagesAll(actor))
            ? view
            : throw new NotFoundException(OrderNotFound);
    }

    /// <summary>A project the caller sees, of Execution, and open: once completed or archived, its orders are closed too.</summary>
    private async Task OpenProjectAsync(UserAccess actor, long projectId, CancellationToken cancellationToken)
    {
        var project = await projects.GetAsync(projectId, cancellationToken);
        if (project is null || !actor.CanSee(project.DomainCode))
        {
            throw new NotFoundException("Project not found.");
        }

        if (SiteRules.CheckOpen(project.DomainCode, project.Status, project.RevenueLockedAt is not null) is { } denial)
        {
            throw denial.ToException();
        }
    }

    private async Task<SupplierOrderResponse> DescribeAsync(UserAccess actor, SupplierOrderView view, CancellationToken cancellationToken)
    {
        var order = view.Order;
        var content = Read(order.Content);
        var totals = SupplierOrderRules.Compute(content, order.Currency);
        var rate = await exchangeRates.GetInForceAsync(SupplierOrderRules.Lbp, order.OrderDate, cancellationToken);
        var (arabic, english) = AmountInWords.Write(totals.Total, order.Currency);
        return new SupplierOrderResponse(
            order.Id, order.Number, order.Currency, order.OrderDate, content,
            new SupplierOrderTotalsResponse(
                totals.Rows, totals.ItemCount, totals.Sum, totals.Tax, totals.Discount, totals.Total,
                SupplierOrderRules.OtherCurrency(order.Currency), SupplierOrderRules.Converted(totals.Total, order.Currency, rate?.RatePerUsd),
                rate?.RatePerUsd, rate?.EffectiveFrom),
            new AmountInWordsResponse(arabic, english),
            ToResponse(view.Project),
            new PersonRefResponse(order.CreatedById, view.CreatedByName),
            order.CreatedAt,
            order.UpdatedAt,
            CanEdit(actor, view),
            string.IsNullOrWhiteSpace(order.SupplierName) ? null : order.SupplierName);
    }

    /// <summary>
    /// The content as it is kept: text trimmed, empty cells dropped, and each row's amount worked out when its quantity
    /// and unit price are both given. A total below nothing (a discount larger than the sum and tax) is refused.
    /// </summary>
    private static SupplierOrderContent Normalise(SupplierOrderContent content, string currency)
    {
        var normal = new SupplierOrderContent
        {
            Fields = (content.Fields ?? []).Select(f => f with { LabelAr = Trim(f.LabelAr), LabelEn = Trim(f.LabelEn), Value = Trim(f.Value) }).ToList(),
            Columns = (content.Columns ?? []).Select(c => c with { LabelAr = Trim(c.LabelAr), LabelEn = Trim(c.LabelEn), Width = Math.Round(c.Width, 2) }).ToList(),
            Rows = (content.Rows ?? []).Select(r => r with
            {
                Amount = SupplierOrderRules.RowAmount(r, currency),
                Cells = (r.Cells ?? new Dictionary<string, string?>())
                    .Where(c => !string.IsNullOrWhiteSpace(c.Value))
                    .ToDictionary(c => c.Key, c => (string?)c.Value!.Trim()),
            }).ToList(),
            Tax = content.Tax,
            Discount = content.Discount,
            Note = Trim(content.Note),
        };
        var total = SupplierOrderRules.Compute(normal, currency).Total;
        if (total < 0)
        {
            throw new RequestValidationException(ErrorCodes.ValidationFailed, "content.discount", "The discount can't be more than the sum and the tax.");
        }

        if (total > SupplierOrderRules.MaxAmount)
        {
            throw new RequestValidationException(ErrorCodes.ValidationFailed, "content", "The order's total is too large.");
        }

        return normal;
    }

    private static decimal TotalOf(SupplierOrderContent content, string currency) => SupplierOrderRules.Compute(content, currency).Total;

    private static SupplierOrderContent Read(string json) => JsonSerializer.Deserialize<SupplierOrderContent>(json, Json) ?? new SupplierOrderContent();

    private static bool ManagesAll(UserAccess actor) => actor.Has(PermissionCodes.SupplierOrderManage);

    private static bool CanEdit(UserAccess actor, SupplierOrderView view)
        => IsOpen(view.Project) && SupplierOrderRules.CanReach(view.Order.CreatedById == actor.UserId, ManagesAll(actor));

    private static bool IsOpen(SupplierOrderProjectRow project)
        => project.Status is ProjectStatus.Active or ProjectStatus.Hold && !project.RevenueLocked;

    private static SupplierOrderProjectResponse ToResponse(SupplierOrderProjectRow p)
        => new(p.Id, p.Title, ProjectCodeRules.Full(p.ProjectCode, p.BuildingCode), p.Location, p.Status, IsOpen(p), p.Icon, p.Tint, p.PhotoFileId);

    private static string? Trim(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>Anyone who writes orders or manages them, and sees Execution.</summary>
    private async Task<UserAccess> ActorAsync(CancellationToken cancellationToken)
    {
        var actor = (await permissions.GetAccessAsync(currentUser.Id, cancellationToken))
            .Require(PermissionCodes.SupplierOrderCreate, PermissionCodes.SupplierOrderManage);
        return actor.CanSee(DomainCodes.Execution) ? actor : throw new NotFoundException("Not found.");
    }
}
