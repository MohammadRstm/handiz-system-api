using System.Globalization;
using FluentValidation;
using FluentValidation.Results;
using ID_Indetails.api.Business.Execution;
using ID_Indetails.api.DTO.Request.Execution;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using ID_Indetails.api.Validators.Clients;
using ID_Indetails.api.Validators.Common;
using ID_Indetails.api.Validators.Employees;

namespace ID_Indetails.api.Validators.Execution;

public sealed class CreateSupplierOrderRequestValidator : AbstractValidator<CreateSupplierOrderRequest>
{
    public CreateSupplierOrderRequestValidator()
    {
        RuleFor(x => x.SupplierName).ClientText("The supplier", SupplierOrderRules.MaxSupplierNameLength);
        RuleFor(x => x.Currency).Must(c => c is null || SupplierOrderRules.Currencies.Contains(c)).WithMessage("Choose USD or LBP.");
        RuleFor(x => x.OrderDate).ThisCentury("The date");
    }
}

public sealed class SaveSupplierOrderRequestValidator : AbstractValidator<SaveSupplierOrderRequest>
{
    public SaveSupplierOrderRequestValidator()
    {
        RuleFor(x => x.SupplierName).ClientText("The supplier", SupplierOrderRules.MaxSupplierNameLength);
        RuleFor(x => x.Currency).Must(c => SupplierOrderRules.Currencies.Contains(c)).WithMessage("Choose USD or LBP.");
        RuleFor(x => x.OrderDate).ThisCentury("The date");
        RuleFor(x => x.Content).NotNull().WithMessage("The order is missing.")
            .Custom((content, context) =>
            {
                if (content is not null)
                {
                    foreach (var failure in SupplierOrderContentCheck.Failures(content))
                    {
                        context.AddFailure(failure);
                    }
                }
            });
    }
}

/// <summary>
/// The shape of an order's header, columns and rows, each problem named by where it is (<c>content.rows[2].amount</c>),
/// so the editor shows it next to the field.
/// </summary>
public static class SupplierOrderContentCheck
{
    public static IEnumerable<ValidationFailure> Failures(SupplierOrderContent content)
    {
        var columns = content.Columns ?? [];
        var fields = content.Fields ?? [];
        var rows = content.Rows ?? [];

        if (columns.Count is 0 or > SupplierOrderRules.MaxColumns)
        {
            yield return new("content.columns", $"An order has 1 to {SupplierOrderRules.MaxColumns} columns.");
        }

        foreach (var kind in SupplierOrderRules.RequiredKinds.Where(k => columns.Count(c => c.Kind == k) != 1))
        {
            yield return new("content.columns", $"An order has one {Words(kind)} column.");
        }

        if (columns.Count(c => c.Kind == SupplierOrderColumnKind.Discount) > 1)
        {
            yield return new("content.columns", "An order has at most one discount column.");
        }

        var ids = new HashSet<string>();
        for (var i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            var at = $"content.columns[{i}]";
            if (string.IsNullOrWhiteSpace(column.Id) || column.Id.Length > SupplierOrderRules.MaxColumnIdLength || !ids.Add(column.Id))
            {
                yield return new($"{at}.id", "Each column needs its own key.");
            }

            if (!Enum.IsDefined(column.Kind) || !Enum.IsDefined(column.Direction))
            {
                yield return new($"{at}.kind", "Unknown kind of column.");
            }

            foreach (var failure in Labels(at, column.LabelAr, column.LabelEn, "Name the column in Arabic or English."))
            {
                yield return failure;
            }

            if (column.Width is < 1 or > SupplierOrderRules.MaxWidth)
            {
                yield return new($"{at}.width", $"A column's width is 1 to {SupplierOrderRules.MaxWidth}.");
            }
        }

        if (fields.Count > SupplierOrderRules.MaxFields)
        {
            yield return new("content.fields", $"An order has at most {SupplierOrderRules.MaxFields} header fields.");
        }

        for (var i = 0; i < fields.Count; i++)
        {
            var at = $"content.fields[{i}]";
            foreach (var failure in Labels(at, fields[i].LabelAr, fields[i].LabelEn, "Name the field in Arabic or English."))
            {
                yield return failure;
            }

            if (fields[i].Value?.Trim().Length > SupplierOrderRules.MaxFieldValueLength)
            {
                yield return new($"{at}.value", $"A field is at most {SupplierOrderRules.MaxFieldValueLength} characters.");
            }

            if (!Enum.IsDefined(fields[i].Direction))
            {
                yield return new($"{at}.direction", "Unknown direction.");
            }
        }

        if (rows.Count > SupplierOrderRules.MaxRows)
        {
            yield return new("content.rows", $"An order has at most {SupplierOrderRules.MaxRows} rows.");
        }

        // a repeated key is reported above; the first column with it stands for the rows
        var free = columns.Where(c => !SupplierOrderRules.IsSingle(c.Kind) && c.Id is not null).DistinctBy(c => c.Id).ToDictionary(c => c.Id, c => c.Kind);
        for (var i = 0; i < rows.Count; i++)
        {
            foreach (var failure in Row($"content.rows[{i}]", rows[i], free))
            {
                yield return failure;
            }
        }

        foreach (var failure in Money("content.tax", content.Tax, "The tax"))
        {
            yield return failure;
        }

        foreach (var failure in Money("content.discount", content.Discount, "The discount"))
        {
            yield return failure;
        }

        if (content.Note?.Trim().Length > SupplierOrderRules.MaxNoteLength)
        {
            yield return new("content.note", $"The note is at most {SupplierOrderRules.MaxNoteLength} characters.");
        }
    }

    private static IEnumerable<ValidationFailure> Row(string at, SupplierOrderRow row, IReadOnlyDictionary<string, SupplierOrderColumnKind> free)
    {
        foreach (var failure in Money($"{at}.quantity", row.Quantity, "The quantity")
                     .Concat(Money($"{at}.unitPrice", row.UnitPrice, "The unit price")))
        {
            yield return failure;
        }

        if (row.Discount is < 0 or > 100)
        {
            yield return new($"{at}.discount", "The discount is 0 to 100%.");
        }

        if (row.Quantity is null || row.UnitPrice is null)
        {
            if (row.Amount is null)
            {
                yield return new($"{at}.amount", "Enter the amount, or the quantity and the unit price.");
            }
            else if (Math.Abs(row.Amount.Value) > SupplierOrderRules.MaxAmount)
            {
                yield return new($"{at}.amount", "The amount is too large.");
            }
        }

        foreach (var (key, value) in row.Cells ?? new Dictionary<string, string?>())
        {
            if (!free.TryGetValue(key, out var kind))
            {
                yield return new($"{at}.cells", "A value is in a column the order doesn't have.");
            }
            else if (value?.Trim().Length > SupplierOrderRules.MaxCellLength)
            {
                yield return new($"{at}.cells.{key}", $"A cell is at most {SupplierOrderRules.MaxCellLength} characters.");
            }
            else if (kind == SupplierOrderColumnKind.Number && !string.IsNullOrWhiteSpace(value)
                     && !decimal.TryParse(value.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out _))
            {
                yield return new($"{at}.cells.{key}", "Enter a number.");
            }
        }
    }

    private static IEnumerable<ValidationFailure> Money(string at, decimal? value, string label)
    {
        if (value is < 0)
        {
            yield return new(at, $"{label} can't be negative.");
        }
        else if (value > SupplierOrderRules.MaxAmount)
        {
            yield return new(at, $"{label} is too large.");
        }
    }

    private static IEnumerable<ValidationFailure> Labels(string at, string? arabic, string? english, string missing)
    {
        if (string.IsNullOrWhiteSpace(arabic) && string.IsNullOrWhiteSpace(english))
        {
            yield return new($"{at}.labelEn", missing);
        }

        if (arabic?.Trim().Length > SupplierOrderRules.MaxLabelLength || english?.Trim().Length > SupplierOrderRules.MaxLabelLength)
        {
            yield return new($"{at}.labelEn", $"A name is at most {SupplierOrderRules.MaxLabelLength} characters.");
        }
    }

    private static string Words(SupplierOrderColumnKind kind) => kind switch
    {
        SupplierOrderColumnKind.UnitPrice => "unit price",
        _ => kind.ToString().ToLowerInvariant(),
    };
}

public sealed class SupplierOrderListQueryValidator : AbstractValidator<SupplierOrderListQuery>
{
    public SupplierOrderListQueryValidator()
    {
        RuleFor(x => x.Search).MaximumLength(100).WithMessage("Search must be at most 100 characters.");
        RuleFor(x => x.Page).ValidPage();
        RuleFor(x => x.PageSize).InclusiveBetween(1, EmployeeListQueryValidator.MaxPageSize)
            .WithMessage($"Page size must be between 1 and {EmployeeListQueryValidator.MaxPageSize}.");
    }
}

public sealed class SupplierOrderRateQueryValidator : AbstractValidator<SupplierOrderRateQuery>
{
    public SupplierOrderRateQueryValidator()
    {
        RuleFor(x => x.Date).ThisCentury("The date");
    }
}
