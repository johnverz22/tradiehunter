using FixoApi.Controllers;
using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FixoApi.Tests;

/// <summary>Plan 17 P3.3, P3.5 and P3.7.</summary>
public class SecurityRemediationPhase3AuthTests
{
    private static FixoDbContext MakeDb() => new(new DbContextOptionsBuilder<FixoDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();

    // Refresh uses only the context, the token service and the logger.
    private static AuthController Sut(FixoDbContext db)
    {
        var config = Config(("Jwt:Secret", new string('k', 48)), ("Jwt:ExpiryMinutes", "15"),
            ("Jwt:Issuer", "th-api"), ("Jwt:Audience", "th-client"));
        return new AuthController(null!, null!, new TokenService(config), db, null!, null!, null!, null!, null!,
            null!, config, null!, null!, NullLogger<AuthController>.Instance);
    }

    private static async Task SeedAsync(FixoDbContext db, bool active = true)
    {
        db.Users.Add(new ApplicationUser
        {
            Id = "u1", Email = "u1@test.nz", FirstName = "A", LastName = "B",
            Role = UserRole.Homeowner, IsActive = active,
        });
        foreach (var token in new[] { "first", "other-device" })
            db.RefreshTokens.Add(new RefreshToken
            {
                UserId = "u1", TokenHash = TokenService.HashToken(token),
                ExpiresAtUtc = DateTime.UtcNow.AddDays(1), CreatedAtUtc = DateTime.UtcNow,
            });
        await db.SaveChangesAsync();
    }

    private static Task<IActionResult> Refresh(AuthController sut, string token) =>
        sut.Refresh(new RefreshRequest { RefreshToken = token });

    [Fact]
    public async Task Reusing_a_rotated_refresh_token_revokes_every_session()
    {
        using var db = MakeDb();
        await SeedAsync(db);
        var sut = Sut(db);

        Assert.IsType<OkObjectResult>(await Refresh(sut, "first"));
        Assert.IsType<UnauthorizedObjectResult>(await Refresh(sut, "first"));

        Assert.False(await db.RefreshTokens.AnyAsync(t => t.ConsumedAtUtc == null));
    }

    [Fact]
    public async Task A_logged_out_token_is_refused_without_ending_other_sessions()
    {
        using var db = MakeDb();
        await SeedAsync(db);
        var sut = Sut(db);
        await sut.RevokeRefreshToken(new RefreshRequest { RefreshToken = "first" });

        Assert.IsType<UnauthorizedObjectResult>(await Refresh(sut, "first"));
        Assert.IsType<OkObjectResult>(await Refresh(sut, "other-device"));
    }

    [Fact]
    public async Task A_deactivated_user_cannot_refresh()
    {
        using var db = MakeDb();
        await SeedAsync(db, active: false);

        Assert.IsType<UnauthorizedObjectResult>(await Refresh(Sut(db), "first"));
        Assert.False(await db.RefreshTokens.AnyAsync(t => t.ConsumedAtUtc == null));
    }

    [Theory]
    [InlineData(UserRole.Homeowner, false, true, "password", true)]
    [InlineData(UserRole.Tradie, false, true, "password", true)]
    [InlineData(UserRole.Homeowner, true, true, "password", false)]
    [InlineData(UserRole.Homeowner, false, false, "password", false)]
    [InlineData(UserRole.Homeowner, false, true, "google", false)]
    [InlineData(UserRole.Staff, false, true, "password", false)]
    public void Only_an_unverified_self_service_account_can_be_registered_again(
        UserRole role, bool verified, bool active, string provider, bool expected)
    {
        var user = new ApplicationUser
        {
            Role = role, EmailVerified = verified, IsActive = active, AuthProvider = provider,
        };

        Assert.Equal(expected, AuthController.CanReRegister(user));
    }

    [Fact]
    public void Auth_throttle_counts_per_action_and_normalised_email()
    {
        using var throttle = new AuthThrottle(Config(("RateLimits:PerEmailPer15Minutes", "2")));

        Assert.True(throttle.TryAcquire("login", "a@test.nz"));
        Assert.True(throttle.TryAcquire("login", " A@TEST.NZ "));
        Assert.False(throttle.TryAcquire("login", "a@test.nz"));
        Assert.True(throttle.TryAcquire("register", "a@test.nz"));
    }
}
