namespace FixoApi.DTOs;

/// <summary>13b A3 — one tradie application waiting in the review queue.</summary>
public class ApplicationListItemDto
{
    public string TradieUserId { get; set; } = string.Empty;
    public string TradieName { get; set; } = string.Empty;
    public string TradieEmail { get; set; } = string.Empty;
    public string TradeType { get; set; } = string.Empty;
    public string? BusinessName { get; set; }

    /// <summary>Readiness state: incomplete | waiting_for_review | action_needed | live.</summary>
    public string State { get; set; } = string.Empty;
    public int PendingCount { get; set; }
    public DateTime? OldestSubmittedAtUtc { get; set; }
    public int WaitingMinutes { get; set; }

    /// <summary>green | amber | red, by how long the oldest pending document has waited.</summary>
    public string Sla { get; set; } = "green";

    public ApplicationClaimDto? Claim { get; set; }
}

public class ApplicationClaimDto
{
    public string ClaimedById { get; set; } = string.Empty;
    public string ClaimedByName { get; set; } = string.Empty;
    public DateTime ClaimedAtUtc { get; set; }
    public bool IsMine { get; set; }
}

public class ApplicationCredentialDto : AdminCredentialDto
{
}

public class RejectReasonCodeDto
{
    public string Code { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
}

/// <summary>13b A3 — everything staff need to decide on one application.</summary>
public class ApplicationDetailDto
{
    public string TradieUserId { get; set; } = string.Empty;
    public string TradieName { get; set; } = string.Empty;
    public string TradieEmail { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string TradeType { get; set; } = string.Empty;
    public string? BusinessName { get; set; }
    public string? RegistrationNumber { get; set; }
    public bool IsVerified { get; set; }
    /// <summary>P14: "Staff", "Auto" or null.</summary>
    public string? VerificationSource { get; set; }

    public TradieReadinessDto Readiness { get; set; } = new();
    public int WaitingMinutes { get; set; }
    public string Sla { get; set; } = "green";
    public ApplicationClaimDto? Claim { get; set; }

    public List<ApplicationCredentialDto> Credentials { get; set; } = new();

    /// <summary>Why this tradie is not offered work, with the same codes as F3.1 (A8).</summary>
    public List<EligibilityReasonDto> EligibilityReasons { get; set; } = new();

    /// <summary>True when the tradie can be suggested for at least one listed service.</summary>
    public bool IsOfferable { get; set; }

    /// <summary>How many listed services have no licence/insurance block.</summary>
    public int OfferableServiceCount { get; set; }

    /// <summary>How many distinct services the tradie has rates for.</summary>
    public int ServiceCount { get; set; }

    public string? VerifiedOverrideReason { get; set; }
    public DateTime? VerifiedOverrideAtUtc { get; set; }
    public string? VerifiedOverrideByName { get; set; }

    public string? BankAccountName { get; set; }
    public string? BankAccountMasked { get; set; }
    public bool BankAccountVerified { get; set; }
    public DateTime? BankVerifiedAtUtc { get; set; }

    public List<RejectReasonCodeDto> RejectReasonCodes { get; set; } = new();
}

/// <summary>13b A4 — verify a tradie by hand. The reason is mandatory and goes in the audit log.</summary>
public class OverrideVerifyRequest
{
    public string Reason { get; set; } = string.Empty;
}

/// <summary>13b A4 — remove a staff override; the reason is mandatory.</summary>
public class RevokeOverrideRequest
{
    public string Reason { get; set; } = string.Empty;
}

/// <summary>13b A7 — confirm (or withdraw confirmation) that the payout account belongs to the tradie.</summary>
public class BankVerifyRequest
{
    public bool Verified { get; set; } = true;
    public string? Note { get; set; }
}

public class ApplicationActionResult
{
    public bool Succeeded { get; set; }
    public bool NotFound { get; set; }
    public bool Conflict { get; set; }
    public string? Error { get; set; }

    public static ApplicationActionResult Ok() => new() { Succeeded = true };
    public static ApplicationActionResult Missing() => new() { NotFound = true };
    public static ApplicationActionResult Clash(string message) => new() { Conflict = true, Error = message };
    public static ApplicationActionResult Invalid(string message) => new() { Error = message };
}
