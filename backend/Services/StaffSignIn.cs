using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FixoApi.Enums;
using FixoApi.Models;
using Microsoft.AspNetCore.Identity;

namespace FixoApi.Services;

/// <summary>Plan 17 P3.4: the rules for Staff and Superadmin sessions.</summary>
public static class StaffSession
{
    public const string Scheme = "AdminCookie";
    private const string MethodClaim = "th:amr";
    private const string EmailCodeMethod = "email_code";
    private const string VerifiedAtClaim = "th:code_at";

    public static bool IsStaff(UserRole role) => role is UserRole.Staff or UserRole.Superadmin;

    /// <summary>Development only (checked at startup): lets local scripts call the admin API with a password token.</summary>
    public static bool AllowsApiTokens(IConfiguration config) =>
        config.GetValue<bool>("StaffSignIn:AllowApiTokens");

    /// <summary>Staff sign in with a password and an emailed code, so a password alone must not yield a token.</summary>
    public static bool RefusesApiToken(UserRole role, IConfiguration config) =>
        IsStaff(role) && !AllowsApiTokens(config);

    /// <summary>How long one emailed code covers refunds, payouts and invites.</summary>
    public static TimeSpan StepUpWindow(IConfiguration config) =>
        TimeSpan.FromMinutes(Math.Max(1, config.GetValue("StaffSignIn:StepUpMinutes", 10)));

    /// <summary>The cookie principal, built only after an emailed code has been accepted.</summary>
    public static ClaimsPrincipal CreatePrincipal(ApplicationUser user, DateTimeOffset codeAcceptedAt) =>
        new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, user.Id),
            new Claim(ClaimTypes.Email, user.Email!),
            new Claim(ClaimTypes.Role, user.Role.ToString()),
            new Claim(ClaimTypes.Name, $"{user.FirstName} {user.LastName}"),
            new Claim(MethodClaim, EmailCodeMethod),
            new Claim(VerifiedAtClaim, codeAcceptedAt.ToUnixTimeSeconds().ToString()),
        ], Scheme));

    public static bool SignedInWithCode(ClaimsPrincipal? principal) =>
        principal?.HasClaim(MethodClaim, EmailCodeMethod) == true;

    public static bool VerifiedRecently(ClaimsPrincipal principal, TimeSpan window, DateTimeOffset now) =>
        long.TryParse(principal.FindFirstValue(VerifiedAtClaim), out var at)
        && now - DateTimeOffset.FromUnixTimeSeconds(at) < window;
}

public enum StaffCodePurpose { SignIn, StepUp }

/// <param name="Challenge">Ties the sign-in code to whoever passed the password step.</param>
public sealed record IssuedStaffCode(string Code, string Challenge);

/// <summary>
/// Short-lived 6-digit codes for staff. Kept in Identity's user-token table, one per user and
/// purpose, hashed. Every write also updates the user row, whose concurrency stamp lets only one
/// of several parallel requests count an attempt or use the code.
/// </summary>
public sealed class StaffSignInCodes(UserManager<ApplicationUser> users, IConfiguration config)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    public const int MaxAttempts = 5;
    private const string Provider = "StaffSignIn";

    private sealed record Stored(string CodeHash, string ChallengeHash, DateTimeOffset IssuedAt, int Attempts);

    /// <summary>A new code, replacing any earlier one; null while the resend cooldown runs.</summary>
    public async Task<IssuedStaffCode?> IssueAsync(ApplicationUser user, StaffCodePurpose purpose)
    {
        var now = DateTimeOffset.UtcNow;
        var cooldown = TimeSpan.FromSeconds(config.GetValue("StaffSignIn:ResendCooldownSeconds", 60));
        var previous = await ReadAsync(user, purpose);
        if (previous != null && now - previous.IssuedAt < cooldown)
            return null;

        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var challenge = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var saved = await WriteAsync(user, purpose, new Stored(Hash(code), Hash(challenge), now, 0));
        return saved.Succeeded ? new IssuedStaffCode(code, challenge) : null;
    }

    /// <summary>True once for the right code. Pass the challenge for sign-in; step-up has a session instead.</summary>
    public async Task<bool> VerifyAsync(
        ApplicationUser user, StaffCodePurpose purpose, string code, string? challenge = null)
    {
        var stored = await ReadAsync(user, purpose);
        if (stored == null || DateTimeOffset.UtcNow - stored.IssuedAt >= Lifetime || stored.Attempts >= MaxAttempts)
            return false;
        // A wrong challenge costs no attempt, so a stranger cannot use up someone else's code.
        if (purpose == StaffCodePurpose.SignIn && !Matches(challenge ?? "", stored.ChallengeHash))
            return false;

        // The attempt is counted before the code is compared.
        if (!(await WriteAsync(user, purpose, stored with { Attempts = stored.Attempts + 1 })).Succeeded)
            return false;
        if (!Matches(code.Trim(), stored.CodeHash))
            return false;

        return (await users.RemoveAuthenticationTokenAsync(user, Provider, purpose.ToString())).Succeeded;
    }

    /// <summary>Drops a code that could not be delivered, so a retry is not held by the cooldown.</summary>
    public Task DiscardAsync(ApplicationUser user, StaffCodePurpose purpose) =>
        users.RemoveAuthenticationTokenAsync(user, Provider, purpose.ToString());

    private async Task<Stored?> ReadAsync(ApplicationUser user, StaffCodePurpose purpose)
    {
        var json = await users.GetAuthenticationTokenAsync(user, Provider, purpose.ToString());
        return string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<Stored>(json);
    }

    private Task<IdentityResult> WriteAsync(ApplicationUser user, StaffCodePurpose purpose, Stored value) =>
        users.SetAuthenticationTokenAsync(user, Provider, purpose.ToString(), JsonSerializer.Serialize(value));

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static bool Matches(string value, string expectedHash) =>
        CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(value)), Convert.FromHexString(expectedHash));
}
