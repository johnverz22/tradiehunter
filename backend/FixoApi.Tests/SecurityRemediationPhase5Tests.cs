using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace FixoApi.Tests;

/// <summary>Plan 17 P5.1 to P5.4.</summary>
public class SecurityRemediationPhase5Tests
{
    private static async Task<FixoDbContext> SeedAsync(bool active = true)
    {
        var db = DirectTestDoubles.NewDb();
        db.Users.Add(new ApplicationUser
        {
            Id = "tr", UserName = "tr", Email = "tr@test.nz", FirstName = "T", LastName = "R",
            Role = UserRole.Tradie, IsActive = active, EmailVerified = true,
        });
        db.TradieProfiles.Add(new TradieProfile
        {
            Id = 1, UserId = "tr", TradeType = "Plumber",
            BankAccountName = "T Radie", BankAccountNumber = "12-3456-7890123-00",
            BankAccountVerified = true, BankVerifiedById = "staff", BankVerifiedAtUtc = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
        return db;
    }

    private static TradieCredential Cred(CredentialType type, CredentialStatus status, DateTime? reviewed = null) => new()
    {
        TradieProfileId = 1, Type = type, Status = status, FileKey = "k", OriginalFileName = "f.pdf",
        ReviewedAtUtc = reviewed, LicenceExpiresUtc = DateTime.UtcNow.AddYears(1),
    };

    // ── P5.1 ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_rejection_holds_that_type_until_staff_approve_one()
    {
        using var db = await SeedAsync();
        db.TradieCredentials.Add(Cred(CredentialType.Insurance, CredentialStatus.Rejected, DateTime.UtcNow.AddDays(-2)));
        db.TradieCredentials.Add(Cred(CredentialType.Insurance, CredentialStatus.Pending));
        await db.SaveChangesAsync();

        await DeclaredVerification.BackfillAsync(db);
        Assert.Contains(db.TradieCredentials, c => c.Status == CredentialStatus.Pending);
        Assert.DoesNotContain(db.TradieCredentials, c => c.Status == CredentialStatus.Declared);

        db.TradieCredentials.Add(Cred(CredentialType.Insurance, CredentialStatus.Approved, DateTime.UtcNow.AddDays(-1)));
        await db.SaveChangesAsync();
        Assert.False(await DeclaredVerification.TypeRejectedAsync(db, 1, CredentialType.Insurance));
    }

    [Fact]
    public async Task A_deactivated_tradie_is_not_approved_automatically()
    {
        using var db = await SeedAsync(active: false);
        db.TradieCredentials.Add(Cred(CredentialType.Insurance, CredentialStatus.Pending));
        await db.SaveChangesAsync();

        Assert.Equal((0, 0), await DeclaredVerification.BackfillAsync(db));
    }

    [Fact]
    public void A_certification_without_a_file_is_not_complete()
    {
        var c = Cred(CredentialType.Certification, CredentialStatus.Pending);
        c.FileKey = null;
        Assert.False(DeclaredVerification.IsComplete(c, DateTime.UtcNow));
    }

    // ── P5.2 ─────────────────────────────────────────────────────────────────

    private static DirectPaymentReceipt Receipt(int id, decimal amount, bool autoConfirmed = false) => new()
    {
        Id = id, JobId = 1, Amount = amount, AutoConfirmed = autoConfirmed,
        Status = autoConfirmed ? DirectReceiptStatus.Confirmed : DirectReceiptStatus.Submitted,
        SubmittedAtUtc = DateTime.UtcNow.AddHours(-100 + id),
    };

    [Fact]
    public void The_cap_counts_per_job_so_splitting_does_not_pass()
    {
        Assert.Equal(new[] { 1 }, DirectReceiptRules.AutoConfirmable([Receipt(1, 300m), Receipt(2, 300m)]));
        Assert.Empty(DirectReceiptRules.AutoConfirmable([Receipt(1, 400m, autoConfirmed: true), Receipt(2, 100.01m)]));
        Assert.Equal(new[] { 2 }, DirectReceiptRules.AutoConfirmable([Receipt(1, 400m, autoConfirmed: true), Receipt(2, 100m)]));
        Assert.Empty(DirectReceiptRules.AutoConfirmable([Receipt(1, 500.01m)]));
    }

    // ── P5.3 ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_new_account_name_needs_checking_again()
    {
        using var db = await SeedAsync();
        var profiles = new ProfileService(db, null!, new ConfigurationBuilder().Build(), null!);

        await profiles.UpdateProfileAsync("tr", new ProfileUpdateDto { BankAccountName = "Someone Else" });

        var p = db.TradieProfiles.Single();
        Assert.False(p.BankAccountVerified);
        Assert.Null(p.BankVerifiedById);
        Assert.Null(p.BankVerifiedAtUtc);
    }

    // ── P5.4 ─────────────────────────────────────────────────────────────────

    [Fact]
    public void Bank_numbers_round_trip_and_older_plain_rows_still_read()
    {
        BankAccountCipher.Configure(new EphemeralDataProtectionProvider(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

        var stored = BankAccountCipher.Protect("12-3456-7890123-00");

        Assert.StartsWith(BankAccountCipher.Prefix, stored);
        Assert.DoesNotContain("7890123", stored);
        Assert.Equal("12-3456-7890123-00", BankAccountCipher.Unprotect(stored));
        Assert.Equal("01-0001-0000001-00", BankAccountCipher.Unprotect("01-0001-0000001-00"));
        Assert.Equal(string.Empty, BankAccountCipher.Unprotect(BankAccountCipher.Prefix + "not-a-payload"));
    }

    [Fact]
    public void Code_hashes_are_peppered()
    {
        var plain = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData("123456"u8.ToArray()));
        var hash = OtpHasher.Hash("123456");

        Assert.NotEqual(plain, hash);
        Assert.True(OtpHasher.Matches("123456", hash));
        Assert.False(OtpHasher.Matches("654321", hash));
    }
}
