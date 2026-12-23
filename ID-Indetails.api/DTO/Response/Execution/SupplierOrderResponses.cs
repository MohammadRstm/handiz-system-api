using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;

namespace ID_Indetails.api.DTO.Response.Execution;

/// <summary>An Execution project orders can be kept under. Only open ones take new orders or changes.</summary>
public sealed record SupplierOrderProjectResponse(long Id, string Title, string Code, string? Location, ProjectStatus Status, bool IsOpen);

/// <summary>An order in the list, newest made first.</summary>
/// <param name="LastEdited">The most recently changed of the project's orders the caller sees.</param>
public sealed record SupplierOrderSummaryResponse(
    long Id,
    string Number,
    string SupplierName,
    string Currency,
    DateOnly OrderDate,
    decimal Total,
    SupplierOrderProjectResponse Project,
    PersonRefResponse CreatedBy,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    bool LastEdited,
    bool CanEdit);

/// <param name="ItemCount">The quantities added up.</param>
/// <param name="OtherTotal">The total in <paramref name="OtherCurrency"/> at <paramref name="LbpPerUsd"/>; null without a rate on the order's date.</param>
public sealed record SupplierOrderTotalsResponse(
    int Rows,
    decimal ItemCount,
    decimal Sum,
    decimal Tax,
    decimal Discount,
    decimal Total,
    string OtherCurrency,
    decimal? OtherTotal,
    decimal? LbpPerUsd,
    DateOnly? RateFrom);

public sealed record AmountInWordsResponse(string Arabic, string English);

/// <summary>The whole order, with each row's amount and the totals as the server works them out.</summary>
public sealed record SupplierOrderResponse(
    long Id,
    string Number,
    string SupplierName,
    string Currency,
    DateOnly OrderDate,
    SupplierOrderContent Content,
    SupplierOrderTotalsResponse Totals,
    AmountInWordsResponse AmountInWords,
    SupplierOrderProjectResponse Project,
    PersonRefResponse CreatedBy,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    bool CanEdit);

/// <summary>The company's LBP rate in force on a day, for the editor to show an order's other currency as it is typed.</summary>
public sealed record SupplierOrderRateResponse(DateOnly Date, decimal? LbpPerUsd, DateOnly? EffectiveFrom);
