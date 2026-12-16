using ID_Indetails.api.Enums;

namespace ID_Indetails.api.DTO.Request.Employees;

/// <summary>Filters for the people list. Everything is optional.</summary>
public sealed record EmployeeListQuery
{
    /// <summary>Matches first name, last name, email and position; every word must match.</summary>
    public string? Search { get; init; }

    /// <summary>Just this person: where an alert about them leads.</summary>
    public long? Id { get; init; }

    public long? TeamId { get; init; }

    /// <summary>super_admin, admin, employee or staff (support staff).</summary>
    public string? Role { get; init; }

    /// <summary>Home domain. Must be one the caller can see, or nothing is returned.</summary>
    public string? Domain { get; init; }

    /// <summary>When empty, deactivated accounts are left out.</summary>
    public UserStatus? Status { get; init; }

    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = 25;
}

/// <summary>The profile fields an admin maintains. All of them are replaced.</summary>
public sealed record UpdateEmployeeRequest
{
    /// <summary>Required once the person has signed up; may stay empty while they are invited.</summary>
    public string? FirstName { get; init; }

    public string? LastName { get; init; }

    public string? Phone { get; init; }

    public string? Position { get; init; }

    /// <summary>A team of the person's domain, or null for none.</summary>
    public long? TeamId { get; init; }
}

/// <summary>A support staff member (a cleaner, a driver): no account, a fixed monthly salary from the day they start.</summary>
public sealed record AddSupportStaffRequest
{
    public string FirstName { get; init; } = string.Empty;

    public string LastName { get; init; } = string.Empty;

    /// <summary>Their job: cleaner, driver, guard.</summary>
    public string? Position { get; init; }

    public string? Phone { get; init; }

    public DateOnly StartedOn { get; init; }

    public decimal Amount { get; init; }

    public string Currency { get; init; } = "USD";
}

public sealed record ChangeRoleRequest
{
    /// <summary>super_admin, admin or employee.</summary>
    public string Role { get; init; } = string.Empty;

    /// <summary>Only when a super admin becomes an admin or employee: the domain they join.</summary>
    public string? DomainCode { get; init; }

    /// <summary>Their position (job title) in the new role; null leaves it as it is, an empty one clears it.</summary>
    public string? Position { get; init; }

    /// <summary>
    /// A department of the domain they end up in: needed when the new role needs one (a Design employee or admin) and
    /// they have none, or are joining a new domain. Null keeps their department, or leaves them without one.
    /// </summary>
    public long? TeamId { get; init; }
}

public sealed record MoveEmployeeRequest
{
    public string DomainCode { get; init; } = string.Empty;

    /// <summary>A team of the new domain, or null for none.</summary>
    public long? TeamId { get; init; }
}

public sealed record ChangePayRequest
{
    /// <summary>The monthly salary: everyone is paid one.</summary>
    public decimal Amount { get; init; }

    /// <summary>What an hour of overtime is paid at, before the multiplier. Leave it empty for the salary ÷ 184.</summary>
    public decimal? OvertimeRate { get; init; }

    public string Currency { get; init; } = "USD";

    /// <summary>Defaults to today in the company time zone. Never in the future, and after the latest change.</summary>
    public DateOnly? EffectiveFrom { get; init; }

    public string? Note { get; init; }
}

/// <summary>What people may change about themselves.</summary>
public sealed record UpdateMyProfileRequest
{
    public string FirstName { get; init; } = string.Empty;

    public string LastName { get; init; } = string.Empty;

    public string? Phone { get; init; }
}

/// <summary>Whether Proton suggests replies to the person in the discussions with clients.</summary>
public sealed record MyProtonSuggestionsRequest
{
    public bool Enabled { get; init; }
}

/// <summary>Whether Proton may ask the person if they want to hear something, before it tells them.</summary>
public sealed record MyProtonOffersRequest
{
    public bool Enabled { get; init; }
}

/// <summary>A new sign-in address, set by a super admin.</summary>
public sealed record ChangeEmailRequest
{
    public string Email { get; init; } = string.Empty;
}

/// <summary>A super admin's own new sign-in address, confirmed with their password.</summary>
public sealed record ChangeMyEmailRequest
{
    public string Email { get; init; } = string.Empty;

    public string CurrentPassword { get; init; } = string.Empty;
}

public sealed record DeactivateEmployeeRequest
{
    /// <summary>Their last day of work, paid; today when empty.</summary>
    public DateOnly? LastWorkingDay { get; init; }
}

public sealed record ReactivateEmployeeRequest
{
    /// <summary>
    /// Whether their time away is paid. Asked, and required, only when they left earlier this month; otherwise time
    /// away is never paid and this must be left out.
    /// </summary>
    public bool? PayGap { get; init; }
}
