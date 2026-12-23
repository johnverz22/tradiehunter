using FixoApi.DTOs;

namespace FixoApi.Services;

public interface IAdminService
{
    // Stats
    Task<AdminStatsDto> GetStatsAsync();

    // Users
    Task<PagedResult<AdminUserListItemDto>> GetUsersAsync(
        string? search, string? role, bool? isActive, int page, int pageSize, string? sortBy, bool sortDesc,
        bool flaggedOnly = false);

    Task<AdminUserDetailDto?> GetUserDetailAsync(string userId);

    /// <summary>Deactivates the user, recording <paramref name="reason"/>; null when the user does not exist.</summary>
    Task<UserStatusChangeResult?> DeactivateUserAsync(string userId, string reason, string? adminUserId = null);

    /// <summary>
    /// Records a warning flag and emails the user the reason; null when the user does not exist.
    /// While staff verification is off it also creates a disputable warning (P14 W5.2).
    /// Throws <see cref="ArgumentException"/> when <paramref name="reportId"/> is not an unused report on this user.
    /// </summary>
    Task<UserStatusChangeResult?> WarnUserAsync(
        string userId, string reason, string? adminUserId = null, int? reportId = null);

    /// <summary>Suspends the account (locks login, emails the user); same lockout as deactivation.</summary>
    Task<UserStatusChangeResult?> SuspendUserAsync(string userId, string reason, string? adminUserId = null);

    /// <summary>Marks every open flag on the user resolved; null when the user does not exist.</summary>
    Task<int?> ResolveUserFlagsAsync(string userId, string? adminUserId = null);

    /// <summary>Restores a deactivated user's access, recording <paramref name="note"/>; null when the user does not exist.</summary>
    Task<UserStatusChangeResult?> ReactivateUserAsync(string userId, string note, string? adminUserId = null);

    // Jobs
    Task<PagedResult<AdminJobSummaryDto>> GetJobsAsync(
        string? status, string? search, int page, int pageSize, string? sortBy, bool sortDesc);

    Task<AdminJobDetailDto?> GetJobDetailAsync(int jobId);

    // Disputes
    Task<PagedResult<AdminDisputeListItemDto>> GetDisputesAsync(string? disputeStatus, int page, int pageSize);

    Task<AdminDisputeDetailDto?> GetDisputeDetailAsync(int jobId);

    Task<bool> ResolveDisputeAsync(int jobId, ResolveDisputeRequest request, string adminUserId);

    // Settings
    Task<AdminSettingsDto> GetSettingsAsync();

    Task<AdminSettingsDto> UpdateSettingsAsync(AdminSettingsDto dto, string? adminUserId = null);

    // Staff invites (P1-05)
    Task<StaffInviteResult> InviteStaffAsync(StaffInviteRequest request, string? adminUserId = null);

    Task<SetStaffPasswordResult> SetStaffPasswordAsync(SetStaffPasswordRequest request);

    // Credentials (P1-07)
    Task<PagedResult<PendingCredentialDto>> GetPendingCredentialsAsync(int page, int pageSize);

    Task<ReviewCredentialResult> ReviewCredentialAsync(
        int credentialId, ReviewCredentialRequest request, string adminUserId);

    // Service requirements (13b D1/D2)
    Task<List<AdminServiceDto>> GetServicesAsync();

    // Service catalog. ArgumentException = bad input, CatalogConflictException = blocked by current data.
    Task<List<AdminCategoryDto>> GetCategoryTreeAsync();
    Task<AdminCategoryDto> CreateCategoryAsync(SaveCategoryRequest request, string adminUserId);
    Task<AdminCategoryDto?> UpdateCategoryAsync(int id, SaveCategoryRequest request, string adminUserId);
    Task<bool> DeleteCategoryAsync(int id, string adminUserId);
    Task<AdminServiceDto> CreateServiceAsync(SaveServiceRequest request, string adminUserId);
    Task<AdminServiceDto?> UpdateServiceAsync(int id, SaveServiceRequest request, string adminUserId);
    Task<bool> DeleteServiceAsync(int id, string adminUserId);

    /// <summary>Null when the service does not exist; throws <see cref="ArgumentException"/> on a bad board.</summary>
    Task<AdminServiceDto?> UpdateServiceRequirementsAsync(
        int serviceId, UpdateServiceRequirementsRequest request, string adminUserId);

    // Metrics
    Task<AdminMetricsDto> GetMetricsAsync();

    // Refunds (P6-04 / P6-05)
    Task<PagedResult<RefundSummaryDto>> GetPendingRefundsAsync(int page, int pageSize);

    Task<ProcessRefundResult> ProcessRefundAsync(
        Guid refundId, ProcessRefundRequest request, Stream? proofFile, string? proofFileContentType, string adminUserId);

    // Audit log (P8-04 / P8-07)
    Task<PagedResult<AuditLogDto>> GetAuditLogsAsync(
        DateTime? fromUtc, DateTime? toUtc, string? action, string? userId, int page, int pageSize);

    // Staff notifications (plan 09 N6)
    Task<StaffNotificationListDto> GetStaffNotificationsAsync(
        string userId, bool unreadOnly = false, int limit = 20, CancellationToken ct = default);

    Task<bool> MarkStaffNotificationReadAsync(int id, string userId, CancellationToken ct = default);

    Task<int> MarkAllStaffNotificationsReadAsync(string userId, CancellationToken ct = default);
}
