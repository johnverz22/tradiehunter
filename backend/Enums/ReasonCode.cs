namespace FixoApi.Enums;

public enum ReasonCode
{
    homeowner_changed_mind,
    tradie_unavailable,
    tradie_no_show,
    homeowner_no_show,
    scope_change_declined,
    homeowner_issue,
    tradie_issue,
    emergency,
    no_tradie_found,
    no_payment,
    overdue_payment,
    system_failure,
    dispute_outcome,
    no_response,
    system_expired,
    /// <summary>P14: set only by the homeowner credential check; the cancel endpoints refuse it.</summary>
    credential_not_verified
}
