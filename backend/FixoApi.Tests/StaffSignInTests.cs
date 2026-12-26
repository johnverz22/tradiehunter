using System.Security.Claims;
using FixoApi.Controllers;
using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Enums;
using FixoApi.Filters;
using FixoApi.Models;
using FixoApi.Services;
using FixoApi.Validators;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FixoApi.Tests;

/// <summary>Plan 17 P3.4.</summary>
public class StaffSignInTests
{
    private static FixoDbContext MakeDb() => new(new DbContextOptionsBuilder<FixoDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();

    private static async Task<(StaffSignInCodes Codes, ApplicationUser User)> SetupAsync(
        FixoDbContext db, params (string Key, string Value)[] config)
    {
        var user = new ApplicationUser
        {
            Id = "s1", UserName = "s1@test.nz", Email = "s1@test.nz", FirstName = "S", LastName = "One",
            Role = UserRole.Staff, IsActive = true, SecurityStamp = "stamp",
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        var users = new UserManager<ApplicationUser>(
            new UserStore<ApplicationUser>(db),
            Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
            new PasswordHasher<ApplicationUser>(),
            null!, null!, null!, null!, null!,
            NullLogger<UserManager<ApplicationUser>>.Instance);
        return (new StaffSignInCodes(users, Config(config)), user);
    }

    private static string Wrong(string code) => code == "000000" ? "111111" : "000000";

    [Fact]
    public async Task A_sign_in_code_works_once_and_only_with_its_challenge()
    {
        using var db = MakeDb();
        var (codes, user) = await SetupAsync(db);
        var issued = (await codes.IssueAsync(user, StaffCodePurpose.SignIn))!;

        Assert.False(await codes.VerifyAsync(user, StaffCodePurpose.SignIn, issued.Code, "other-challenge"));
        Assert.False(await codes.VerifyAsync(user, StaffCodePurpose.StepUp, issued.Code));
        Assert.True(await codes.VerifyAsync(user, StaffCodePurpose.SignIn, issued.Code, issued.Challenge));
        Assert.False(await codes.VerifyAsync(user, StaffCodePurpose.SignIn, issued.Code, issued.Challenge));
    }

    [Fact]
    public async Task Five_wrong_guesses_end_the_code()
    {
        using var db = MakeDb();
        var (codes, user) = await SetupAsync(db);
        var issued = (await codes.IssueAsync(user, StaffCodePurpose.StepUp))!;

        for (var i = 0; i < StaffSignInCodes.MaxAttempts; i++)
            Assert.False(await codes.VerifyAsync(user, StaffCodePurpose.StepUp, Wrong(issued.Code)));

        Assert.False(await codes.VerifyAsync(user, StaffCodePurpose.StepUp, issued.Code));
    }

    [Fact]
    public async Task A_second_code_has_to_wait_for_the_cooldown()
    {
        using var db = MakeDb();
        var (codes, user) = await SetupAsync(db);

        Assert.NotNull(await codes.IssueAsync(user, StaffCodePurpose.SignIn));
        Assert.Null(await codes.IssueAsync(user, StaffCodePurpose.SignIn));
    }

    [Theory]
    [InlineData(UserRole.Staff, false, true)]
    [InlineData(UserRole.Superadmin, false, true)]
    [InlineData(UserRole.Staff, true, false)]
    [InlineData(UserRole.Homeowner, false, false)]
    [InlineData(UserRole.Tradie, false, false)]
    public void Staff_get_no_password_token_unless_allowed(UserRole role, bool allowed, bool refused) =>
        Assert.Equal(refused, StaffSession.RefusesApiToken(
            role, Config(("StaffSignIn:AllowApiTokens", allowed.ToString()))));

    [Fact]
    public async Task A_staff_refresh_token_is_refused_and_revoked()
    {
        using var db = MakeDb();
        db.Users.Add(new ApplicationUser
        {
            Id = "s1", Email = "s1@test.nz", FirstName = "S", LastName = "One",
            Role = UserRole.Staff, IsActive = true,
        });
        db.RefreshTokens.Add(new RefreshToken
        {
            UserId = "s1", TokenHash = TokenService.HashToken("t"),
            ExpiresAtUtc = DateTime.UtcNow.AddDays(1), CreatedAtUtc = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
        var sut = new AuthController(null!, null!, new TokenService(Config()), db, null!, null!, null!, null!, null!,
            null!, Config(), null!, null!, NullLogger<AuthController>.Instance);

        var result = await sut.Refresh(new RefreshRequest { RefreshToken = "t" });

        Assert.IsType<UnauthorizedObjectResult>(result);
        Assert.False(await db.RefreshTokens.AnyAsync(t => t.ConsumedAtUtc == null));
    }

    private static IActionResult? RunStepUp(ClaimsPrincipal user, IConfiguration config)
    {
        var services = new ServiceCollection().AddSingleton(config).BuildServiceProvider();
        var http = new DefaultHttpContext { User = user, RequestServices = services };
        var context = new AuthorizationFilterContext(
            new ActionContext(http, new RouteData(), new ActionDescriptor()), []);
        new RequireRecentCodeAttribute().OnAuthorization(context);
        return context.Result;
    }

    private static ApplicationUser Staff => new()
    {
        Id = "s1", Email = "s1@test.nz", FirstName = "S", LastName = "One", Role = UserRole.Staff,
    };

    [Fact]
    public void A_recent_code_passes_step_up_and_an_old_one_does_not()
    {
        var fresh = StaffSession.CreatePrincipal(Staff, DateTimeOffset.UtcNow);
        var old = StaffSession.CreatePrincipal(Staff, DateTimeOffset.UtcNow.AddMinutes(-11));

        Assert.Null(RunStepUp(fresh, Config()));
        var refused = Assert.IsType<ObjectResult>(RunStepUp(old, Config()));
        Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
    }

    [Fact]
    public void Step_up_skips_api_tokens_only_where_they_are_allowed()
    {
        var bearer = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "s1")], "Bearer"));

        Assert.NotNull(RunStepUp(bearer, Config()));
        Assert.Null(RunStepUp(bearer, Config(("StaffSignIn:AllowApiTokens", "true"))));
    }

    [Theory]
    [InlineData("Aa1!Aa1!Aa1", false)]
    [InlineData("Aa1!Aa1!Aa1!", true)]
    public void Staff_passwords_need_twelve_characters(string password, bool valid) =>
        Assert.Equal(valid, new SetStaffPasswordRequestValidator().Validate(new SetStaffPasswordRequest
        {
            Email = "s1@test.nz", Token = "t", NewPassword = password,
        }).IsValid);

    [Fact]
    public void Breach_list_matches_the_suffix_and_ignores_padding()
    {
        const string body = "AAAA:3\r\nBBBB:0\r\n";

        Assert.True(PwnedPasswordsCheck.ContainsSuffix(body, "aaaa"));
        Assert.False(PwnedPasswordsCheck.ContainsSuffix(body, "BBBB"));
        Assert.False(PwnedPasswordsCheck.ContainsSuffix(body, "CCCC"));
    }
}
