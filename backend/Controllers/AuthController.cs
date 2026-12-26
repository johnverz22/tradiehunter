using FixoApi.DTOs;
using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Services;
using FixoApi.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using FluentValidation;
using Google.Apis.Auth;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.RateLimiting;

namespace FixoApi.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    // P1-03: OTP policy constants.
    private static readonly TimeSpan OtpLifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(60);
    private const int MaxVerifyAttempts = 5;
    private const int MaxOtpsPerHour = 5;

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly TokenService _tokenService;
    private readonly FixoDbContext _context;
    private readonly IEmailSender _emailSender;
    private readonly IValidator<RegisterRequest> _registerValidator;
    private readonly IValidator<CompleteRegistrationRequest> _completeRegValidator;
    private readonly IValidator<LoginRequest> _loginValidator;
    private readonly IValidator<VerifyEmailRequest> _verifyValidator;
    private readonly IValidator<ResendOtpRequest> _resendValidator;
    private readonly IConfiguration _config;
    private readonly AuthThrottle _throttle;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<AuthController> _logger;

    // BE-09: verified against when there is no real hash, so a miss costs as much as a wrong password.
    private static readonly Lazy<string> DummyPasswordHash = new(() =>
        new PasswordHasher<ApplicationUser>().HashPassword(new ApplicationUser(), "not-a-real-password"));

    private const string BadCredentialsMessage = "Invalid email or password.";
    private const string BadCodeMessage = "Invalid or expired code. Request a new one if this keeps happening.";

    public AuthController(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        TokenService tokenService,
        FixoDbContext context,
        IEmailSender emailSender,
        IValidator<RegisterRequest> registerValidator,
        IValidator<CompleteRegistrationRequest> completeRegValidator,
        IValidator<LoginRequest> loginValidator,
        IValidator<VerifyEmailRequest> verifyValidator,
        IValidator<ResendOtpRequest> resendValidator,
        IConfiguration config,
        AuthThrottle throttle,
        IServiceScopeFactory scopeFactory,
        ILogger<AuthController> logger)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _tokenService = tokenService;
        _context = context;
        _emailSender = emailSender;
        _registerValidator = registerValidator;
        _completeRegValidator = completeRegValidator;
        _loginValidator = loginValidator;
        _verifyValidator = verifyValidator;
        _resendValidator = resendValidator;
        _config = config;
        _throttle = throttle;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    [HttpPost("register")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request)
    {
        var validationResult = await _registerValidator.ValidateAsync(request);
        if (!validationResult.IsValid)
            return BadRequest(validationResult.Errors);

        if (!_throttle.TryAcquire("register", request.Email))
            return TooManyAttempts();

        var existing = await _userManager.FindByEmailAsync(request.Email);
        if (existing != null)
        {
            return CanReRegister(existing)
                ? await ReRegisterAsync(existing, request)
                : Conflict(new { message = "Email already exists" });
        }

        var user = new ApplicationUser
        {
            UserName = request.Email,
            Email = request.Email,
            FirstName = request.FirstName,
            LastName = request.LastName,
            Role = request.Role,
            AuthProvider = "password",
            EmailVerified = false,
            EmailVerifiedAtUtc = null,
        };

        var result = await _userManager.CreateAsync(user, request.Password);
        if (!result.Succeeded)
            return BadRequest(result.Errors);

        if (request.Role == UserRole.Tradie)
        {
            var tradieProfile = await DeclaredVerification.NewProfileAsync(_context, user.Id);
            tradieProfile.TradeType = "General"; // stub
            _context.TradieProfiles.Add(tradieProfile);
            await _context.SaveChangesAsync();
        }

        // P1-03: issue an OTP instead of a JWT — the account is unverified.
        var otpCode = await IssueOtpAsync(user);
        await _emailSender.SendOtpAsync(user.Email!, otpCode);

        return Ok(new { RequiresVerification = true, Email = user.Email });
    }

    /// <summary>
    /// BE-08: an address that never proved ownership can be registered again, so whoever
    /// registered it first cannot keep it. Staff invites and deactivated accounts are excluded.
    /// </summary>
    internal static bool CanReRegister(ApplicationUser user) =>
        !user.EmailVerified
        && user.IsActive
        && user.AuthProvider == "password"
        && user.Role is UserRole.Homeowner or UserRole.Tradie;

    private async Task<IActionResult> ReRegisterAsync(ApplicationUser user, RegisterRequest request)
    {
        if (await OtpCooldownMessageAsync(user.Id) is { } wait)
            return StatusCode(429, new { message = wait });

        foreach (var validator in _userManager.PasswordValidators)
        {
            var check = await validator.ValidateAsync(_userManager, user, request.Password);
            if (!check.Succeeded)
                return BadRequest(check.Errors);
        }

        user.FirstName = request.FirstName;
        user.LastName = request.LastName;
        user.Role = request.Role;
        user.PasswordHash = _userManager.PasswordHasher.HashPassword(user, request.Password);
        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        var result = await _userManager.UpdateSecurityStampAsync(user);
        if (!result.Succeeded)
            return BadRequest(result.Errors);

        var profile = await _context.TradieProfiles.FirstOrDefaultAsync(t => t.UserId == user.Id);
        if (request.Role == UserRole.Tradie && profile == null)
        {
            var created = await DeclaredVerification.NewProfileAsync(_context, user.Id);
            created.TradeType = "General"; // stub
            _context.TradieProfiles.Add(created);
            await _context.SaveChangesAsync();
        }
        else if (request.Role != UserRole.Tradie && profile != null)
        {
            _context.TradieProfiles.Remove(profile);
            await _context.SaveChangesAsync();
        }

        await RefreshTokenRevocation.RevokeAllAsync(_context, user.Id);

        var code = await IssueOtpAsync(user);
        await _emailSender.SendOtpAsync(user.Email!, code);
        return Ok(new { RequiresVerification = true, Email = user.Email });
    }

    /// <summary>Code returned with <see cref="InvitePendingMessage"/> so clients can tell a pending invite from a deactivation.</summary>
    internal const string InvitePendingCode = "invite_pending";
    internal const string InvitePendingMessage = "This invite hasn't been accepted yet. Use the link in your invite email.";

    private static object StaffUseWebBody =>
        new { code = "staff_use_web", message = "Staff accounts sign in on the admin website." };

    private static object InvitePendingBody => new { code = InvitePendingCode, message = InvitePendingMessage };

    /// <summary>
    /// A staff/superadmin account created by an invite that was never accepted: inactive and no password yet.
    /// Limited to staff roles so a deactivated Google or password user keeps "Account is deactivated.".
    /// </summary>
    internal static bool IsPendingStaffInvite(ApplicationUser user) =>
        !user.IsActive
        && string.IsNullOrEmpty(user.PasswordHash)
        && user.Role is UserRole.Staff or UserRole.Superadmin;

    [HttpPost("login")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        var validationResult = await _loginValidator.ValidateAsync(request);
        if (!validationResult.IsValid)
            return BadRequest(validationResult.Errors);

        if (!_throttle.TryAcquire("login", request.Email))
            return TooManyAttempts();

        var user = await _userManager.FindByEmailAsync(request.Email);
        if (user != null && IsPendingStaffInvite(user))
            return Unauthorized(InvitePendingBody);
        if (user == null)
        {
            SpendPasswordCheck(request.Password);
            return Unauthorized(new { message = BadCredentialsMessage });
        }

        // Accounts created through Google have no password. Say so, instead of
        // a misleading "invalid password" for a password that can never match.
        if (string.IsNullOrEmpty(user.PasswordHash))
            return Unauthorized(new
            {
                code = "use_google_sign_in",
                message = "This account uses Google sign-in. Tap \"Continue with Google\" to log in.",
            });

        // BE-09: account state is told only to someone who knows the password. Deactivation also
        // sets a permanent lockout, so it is checked here, ahead of the sign-in manager.
        if (!user.IsActive)
        {
            var known = await _userManager.CheckPasswordAsync(user, request.Password);
            return Unauthorized(new { message = known ? "Account is deactivated." : BadCredentialsMessage });
        }

        var result = await _signInManager.CheckPasswordSignInAsync(user, request.Password, true);
        if (result.IsLockedOut)
            return StatusCode(429, new { message = "Account temporarily locked. Please try again later." });
        if (!result.Succeeded)
            return Unauthorized(new { message = BadCredentialsMessage });

        // P3.4: a password alone never gives staff a token; they use admin-login and an emailed code.
        if (StaffSession.RefusesApiToken(user.Role, _config))
            return Unauthorized(StaffUseWebBody);

        // P1-03: unverified accounts must complete OTP verification first —
        // no JWT is issued here; the client routes to the OTP screen.
        if (!user.EmailVerified)
            return StatusCode(403, new { RequiresVerification = true, Email = user.Email });

        var (_, authResponse) = await CreateAuthResponseAsync(user);
        return Ok(authResponse);
    }

    [HttpPost("verify-email")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> VerifyEmail([FromBody] VerifyEmailRequest request)
    {
        var validationResult = await _verifyValidator.ValidateAsync(request);
        if (!validationResult.IsValid)
            return BadRequest(validationResult.Errors);

        if (!_throttle.TryAcquire("verify-email", request.Email))
            return TooManyAttempts();

        var user = await _userManager.FindByEmailAsync(request.Email);
        if (user == null || user.EmailVerified || !user.IsActive)
            return BadRequest(new { message = BadCodeMessage });

        var otp = await _context.EmailOtps
            .Where(o => o.UserId == user.Id
                && o.ConsumedAtUtc == null
                && o.ExpiresAtUtc > DateTime.UtcNow)
            .OrderByDescending(o => o.ExpiresAtUtc)
            .FirstOrDefaultAsync();

        if (otp == null)
            return BadRequest(new { message = BadCodeMessage });

        if (otp.Attempts >= MaxVerifyAttempts)
        {
            // Attempt cap reached — invalidate so a fresh code must be requested.
            otp.ConsumedAtUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return BadRequest(new { message = BadCodeMessage });
        }

        // BE-07: the attempt is counted before the code is compared. EmailOtp has a concurrency
        // token, so of several parallel guesses only one is counted and evaluated.
        otp.Attempts++;
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return BadRequest(new { message = BadCodeMessage });
        }

        if (!VerifyCodeHash(request.Code, otp.CodeHash))
            return BadRequest(new { message = BadCodeMessage });

        otp.ConsumedAtUtc = DateTime.UtcNow;
        user.EmailVerified = true;
        user.EmailVerifiedAtUtc = DateTime.UtcNow;
        await _userManager.UpdateAsync(user);
        await _context.SaveChangesAsync();

        var (_, authResponse) = await CreateAuthResponseAsync(user);
        return Ok(authResponse);
    }

    [HttpPost("resend-otp")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> ResendOtp([FromBody] ResendOtpRequest request)
    {
        var validationResult = await _resendValidator.ValidateAsync(request);
        if (!validationResult.IsValid)
            return BadRequest(validationResult.Errors);

        if (!_throttle.TryAcquire("resend-otp", request.Email))
            return TooManyAttempts();

        // BE-09: the same answer whether or not there is an account waiting for a code.
        var user = await _userManager.FindByEmailAsync(request.Email);
        if (user is { EmailVerified: false, IsActive: true }
            && await OtpCooldownMessageAsync(user.Id) == null)
        {
            var otpCode = await IssueOtpAsync(user);
            SendOtpInBackground(user.Email!, otpCode);
        }

        return Ok(new { RequiresVerification = true, Email = request.Email });
    }

    /// <summary>Why a new code cannot be sent yet, or null when it can.</summary>
    private async Task<string?> OtpCooldownMessageAsync(string userId)
    {
        var now = DateTime.UtcNow;

        // EmailOtp has no CreatedAt — ExpiresAtUtc is the proxy:
        // a code issued at T expires at T + OtpLifetime.
        var recentCutoff = now.AddHours(-1).Add(OtpLifetime);
        var recentCount = await _context.EmailOtps
            .CountAsync(o => o.UserId == userId && o.ExpiresAtUtc > recentCutoff);
        if (recentCount >= MaxOtpsPerHour)
            return "Too many codes requested. Please try again later.";

        var latestExpiry = await _context.EmailOtps
            .Where(o => o.UserId == userId && o.ConsumedAtUtc == null && o.ExpiresAtUtc > now)
            .OrderByDescending(o => o.ExpiresAtUtc)
            .Select(o => (DateTime?)o.ExpiresAtUtc)
            .FirstOrDefaultAsync();
        return latestExpiry.HasValue && latestExpiry.Value - OtpLifetime > now - ResendCooldown
            ? "Please wait before requesting a new code."
            : null;
    }

    /// <summary>Sent off the request, so the response time does not show whether an account exists.</summary>
    private void SendOtpInBackground(string email, string code)
    {
        var scopeFactory = _scopeFactory;
        var logger = _logger;
        _ = Task.Run(async () =>
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                await scope.ServiceProvider.GetRequiredService<IEmailSender>().SendOtpAsync(email, code);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Could not send a verification code.");
            }
        });
    }

    [HttpPost("refresh")]
    [EnableRateLimiting("auth-refresh")]
    public async Task<IActionResult> Refresh([FromBody] RefreshRequest request)
    {
        if (string.IsNullOrEmpty(request.RefreshToken))
            return Unauthorized(new { message = "Refresh token is required." });

        var hash = TokenService.HashToken(request.RefreshToken);
        var stored = await _context.RefreshTokens
            .Include(r => r.User)
            .FirstOrDefaultAsync(r => r.TokenHash == hash);

        var now = DateTime.UtcNow;
        var invalid = new { message = "Invalid or expired refresh token." };

        if (stored == null)
            return Unauthorized(invalid);

        if (stored.ConsumedAtUtc != null)
        {
            // BE-13: a rotated token presented again means two holders, so every session ends.
            // A token ended by logout has no successor and is simply refused.
            if (stored.ReplacedByTokenHash != null)
                await EndAllSessionsAsync(stored.UserId);
            return Unauthorized(invalid);
        }

        if (stored.ExpiresAtUtc < now)
            return Unauthorized(invalid);

        if (!stored.User.IsActive || StaffSession.RefusesApiToken(stored.User.Role, _config))
        {
            await RefreshTokenRevocation.RevokeAllAsync(_context, stored.UserId);
            return Unauthorized(invalid);
        }

        // Rotation-on-use in one SaveChanges: the old token is consumed and the new one added
        // together, and the concurrency token lets only one of two parallel calls through.
        var jwt = _tokenService.CreateToken(stored.User);
        var (plaintext, newHash) = TokenService.GenerateRefreshToken();
        stored.ConsumedAtUtc = now;
        stored.ReplacedByTokenHash = newHash;
        _context.RefreshTokens.Add(NewRefreshToken(stored.UserId, newHash));
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            var userId = stored.UserId;
            _context.ChangeTracker.Clear();
            var rotated = await _context.RefreshTokens
                .AnyAsync(r => r.TokenHash == hash && r.ReplacedByTokenHash != null);
            if (rotated)
                await EndAllSessionsAsync(userId);
            return Unauthorized(invalid);
        }

        return Ok(new AuthResponse { Token = jwt, RefreshToken = plaintext });
    }

    private async Task EndAllSessionsAsync(string userId)
    {
        _logger.LogWarning("Refresh token reuse for user {UserId}; all refresh tokens revoked.", userId);
        await RefreshTokenRevocation.RevokeAllAsync(_context, userId);
    }

    private static RefreshToken NewRefreshToken(string userId, string hash) => new()
    {
        UserId       = userId,
        TokenHash    = hash,
        ExpiresAtUtc = DateTime.UtcNow.Add(TokenService.RefreshTokenLifetime),
        CreatedAtUtc = DateTime.UtcNow,
    };

    [HttpDelete("refresh")]
    public async Task<IActionResult> RevokeRefreshToken([FromBody] RefreshRequest request)
    {
        if (string.IsNullOrEmpty(request.RefreshToken))
            return BadRequest();

        var hash = TokenService.HashToken(request.RefreshToken);
        var stored = await _context.RefreshTokens
            .FirstOrDefaultAsync(r => r.TokenHash == hash && r.ConsumedAtUtc == null);

        if (stored != null)
        {
            stored.ConsumedAtUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync();
        }

        // Return 200 even if token wasn't found — idempotent logout.
        return Ok();
    }

    [HttpPost("google")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> GoogleLogin([FromBody] GoogleAuthRequest request)
    {
        // An empty ClientId would make every Google token fail the audience
        // check and surface as a bogus "invalid token" 401 — report the real
        // problem (server misconfiguration) instead.
        var googleClientId = _config["Authentication:Google:ClientId"];
        if (string.IsNullOrWhiteSpace(googleClientId)
            || googleClientId.StartsWith("REPLACE_WITH", StringComparison.OrdinalIgnoreCase))
            return StatusCode(503, new
            {
                code = "google_not_configured",
                message = "Google sign-in is not available right now. Please use email instead.",
            });

        GoogleJsonWebSignature.Payload payload;
        try
        {
            payload = await GoogleJsonWebSignature.ValidateAsync(
                request.IdToken,
                new GoogleJsonWebSignature.ValidationSettings
                {
                    Audience = new[] { googleClientId }
                });
        }
        catch (InvalidJwtException)
        {
            return Unauthorized(new { code = "invalid_google_token", message = "Google sign-in could not be verified. Please try again." });
        }

        if (!payload.EmailVerified)
            return Unauthorized(new { message = "Google email is not verified." });

        var user = await _userManager.FindByEmailAsync(payload.Email);
        if (user == null)
        {
            // New user — Google has already verified this email, so the OTP
            // flow is skipped. Create a verified stub account and return
            // RequiresRegistration so the client can show the role-select
            // screen, then call PATCH /api/auth/complete-registration?userId=...
            // with the chosen role.
            user = new ApplicationUser
            {
                UserName  = payload.Email,
                Email     = payload.Email,
                FirstName = payload.GivenName  ?? "Unknown",
                LastName  = payload.FamilyName ?? "Unknown",
                AuthProvider = "google",
                EmailVerified = true,
                EmailVerifiedAtUtc = DateTime.UtcNow,
            };

            var result = await _userManager.CreateAsync(user);
            if (!result.Succeeded)
                return BadRequest(result.Errors);

            var regToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            user.RegistrationToken = HashCode(regToken);
            user.RegistrationTokenExpiresAtUtc = DateTime.UtcNow.AddMinutes(10);
            await _userManager.UpdateAsync(user);

            return Ok(new { RequiresRegistration = true, UserId = user.Id, RegistrationToken = regToken });
        }

        if (!user.IsActive)
            return Unauthorized(new { message = "Account is deactivated." });

        if (StaffSession.RefusesApiToken(user.Role, _config))
            return Unauthorized(StaffUseWebBody);

        // A Google stub account whose owner never finished the role-select step
        // still carries its RegistrationToken (cleared only by
        // complete-registration). Signing in again must resume role selection
        // with a fresh token — not mint a JWT for an account with no chosen role.
        if (user.AuthProvider == "google" && user.RegistrationToken != null)
        {
            var resumeToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            user.RegistrationToken = HashCode(resumeToken);
            user.RegistrationTokenExpiresAtUtc = DateTime.UtcNow.AddMinutes(10);
            await _userManager.UpdateAsync(user);
            return Ok(new { RequiresRegistration = true, UserId = user.Id, RegistrationToken = resumeToken });
        }

        // P1-04: only link a Google login to an existing password-based
        // account if that account already completed email verification.
        // Otherwise the OTP gate could be bypassed via Google SSO.
        if (!user.EmailVerified)
            return StatusCode(403, new
            {
                message = "This email is registered but not yet verified. Please complete email verification before linking Google sign-in.",
                RequiresVerification = true,
                Email = user.Email,
            });

        var (_, authResponse) = await CreateAuthResponseAsync(user);
        return Ok(authResponse);
    }

    [HttpPatch("complete-registration")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> CompleteRegistration(
        [FromBody] CompleteRegistrationRequest request,
        // Query values are for app builds older than BE-19. Remove once they are gone.
        [FromQuery] string? userId = null,
        [FromQuery] string? registrationToken = null)
    {
        userId = request.UserId ?? userId;
        registrationToken = request.RegistrationToken ?? registrationToken;
        // P9-02: constrain the role before touching the account — the caller
        // must hold a valid registration token AND may only pick a self-service
        // role (Staff/Superadmin remain invite-only via P9-01).
        var validationResult = await _completeRegValidator.ValidateAsync(request);
        if (!validationResult.IsValid)
            return BadRequest(validationResult.Errors);

        if (string.IsNullOrEmpty(registrationToken))
            return BadRequest(new { message = "Registration token is required." });

        if (string.IsNullOrEmpty(userId)) return NotFound();
        var user = await _userManager.FindByIdAsync(userId);
        if (user == null) return NotFound();

        if (user.RegistrationToken == null || user.RegistrationTokenExpiresAtUtc < DateTime.UtcNow)
            return BadRequest(new { message = "Registration token is missing or expired." });

        if (!VerifyCodeHash(registrationToken, user.RegistrationToken))
            return BadRequest(new { message = "Invalid registration token." });

        // P9-02: consume the token immediately (one-time use) so a captured
        // token cannot be replayed to re-run complete-registration.
        user.RegistrationToken = null;
        user.RegistrationTokenExpiresAtUtc = null;
        user.Role = request.Role;
        await _userManager.UpdateAsync(user);

        if (request.Role == UserRole.Tradie)
        {
            var exists = _context.TradieProfiles.Any(t => t.UserId == user.Id);
            if (!exists)
            {
                var tradieProfile = await DeclaredVerification.NewProfileAsync(_context, user.Id);
                tradieProfile.TradeType = "General"; // stub
                _context.TradieProfiles.Add(tradieProfile);
                await _context.SaveChangesAsync();
            }
        }

        var (_, authResponse) = await CreateAuthResponseAsync(user);
        return Ok(authResponse);
    }

    [HttpPost("admin-login")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> AdminLogin(
        [FromBody] LoginRequest request, [FromServices] StaffSignInCodes codes)
    {
        var validationResult = await _loginValidator.ValidateAsync(request);
        if (!validationResult.IsValid)
            return BadRequest(validationResult.Errors);

        if (!_throttle.TryAcquire("admin-login", request.Email))
            return TooManyAttempts();

        var user = await _userManager.FindByEmailAsync(request.Email);

        // A staff invite that was never accepted has no password and is not verified yet:
        // say so before the generic answer (plan 12 D6).
        if (user != null && IsPendingStaffInvite(user))
            return Unauthorized(InvitePendingBody);

        // BE-09: one answer for unknown, deactivated, unverified, not staff and wrong password.
        var refused = new { message = BadCredentialsMessage };
        if (user == null || !user.IsActive || string.IsNullOrEmpty(user.PasswordHash))
        {
            SpendPasswordCheck(request.Password);
            return Unauthorized(refused);
        }

        var result = await _signInManager.CheckPasswordSignInAsync(user, request.Password, true);
        if (result.IsLockedOut)
            return StatusCode(429, new { message = "Account temporarily locked. Please try again later." });
        if (!result.Succeeded
            || !user.EmailVerified
            || user.Role is not (UserRole.Staff or UserRole.Superadmin))
            return Unauthorized(refused);

        // P3.4: the password only earns an emailed code; admin-verify-code opens the session.
        var issued = await codes.IssueAsync(user, StaffCodePurpose.SignIn);
        if (issued == null)
            return StatusCode(429, new { message = "Please wait a minute before requesting a new code." });
        if (!await TrySendStaffCodeAsync(user, issued.Code, StaffCodePurpose.SignIn, codes))
            return StatusCode(503, new { message = CodeNotSentMessage });

        return Ok(new { codeRequired = true, challenge = issued.Challenge });
    }

    [HttpPost("admin-verify-code")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> AdminVerifyCode(
        [FromBody] AdminVerifyCodeRequest request, [FromServices] StaffSignInCodes codes)
    {
        if (!_throttle.TryAcquire("admin-code", request.Email))
            return TooManyAttempts();

        var refused = new { message = BadCodeMessage };
        var user = await _userManager.FindByEmailAsync(request.Email);
        if (user is not { IsActive: true, EmailVerified: true }
            || !StaffSession.IsStaff(user.Role)
            || await _userManager.IsLockedOutAsync(user)
            || !await codes.VerifyAsync(user, StaffCodePurpose.SignIn, request.Code, request.Challenge))
            return Unauthorized(refused);

        await HttpContext.SignInAsync(
            StaffSession.Scheme, StaffSession.CreatePrincipal(user, DateTimeOffset.UtcNow));

        return Ok(new { name = $"{user.FirstName} {user.LastName}", role = user.Role.ToString() });
    }

    /// <summary>P3.4: emails the signed-in staff member a code before a refund, payout or invite.</summary>
    [Authorize(AuthenticationSchemes = StaffSession.Scheme, Roles = "Staff,Superadmin")]
    [HttpPost("admin-step-up/send")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> SendStepUpCode([FromServices] StaffSignInCodes codes)
    {
        var user = await _userManager.FindByIdAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        if (user == null) return Unauthorized();

        var issued = await codes.IssueAsync(user, StaffCodePurpose.StepUp);
        if (issued == null)
            return StatusCode(429, new { message = "Please wait a minute before requesting a new code." });
        if (!await TrySendStaffCodeAsync(user, issued.Code, StaffCodePurpose.StepUp, codes))
            return StatusCode(503, new { message = CodeNotSentMessage });
        return NoContent();
    }

    [Authorize(AuthenticationSchemes = StaffSession.Scheme, Roles = "Staff,Superadmin")]
    [HttpPost("admin-step-up/verify")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> VerifyStepUpCode(
        [FromBody] StepUpVerifyRequest request, [FromServices] StaffSignInCodes codes)
    {
        var user = await _userManager.FindByIdAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        if (user == null) return Unauthorized();
        if (!_throttle.TryAcquire("step-up", user.Email!))
            return TooManyAttempts();

        // 400, not 401: the session is fine, only the code is wrong.
        if (!await codes.VerifyAsync(user, StaffCodePurpose.StepUp, request.Code))
            return BadRequest(new { message = BadCodeMessage });

        // Keeping the ticket's properties means a step-up does not extend the session.
        var current = await HttpContext.AuthenticateAsync(StaffSession.Scheme);
        await HttpContext.SignInAsync(
            StaffSession.Scheme, StaffSession.CreatePrincipal(user, DateTimeOffset.UtcNow), current.Properties);
        return NoContent();
    }

    private const string CodeNotSentMessage = "We could not email your code. Please try again.";

    private async Task<bool> TrySendStaffCodeAsync(
        ApplicationUser user, string code, StaffCodePurpose purpose, StaffSignInCodes codes)
    {
        try
        {
            await _emailSender.SendStaffSignInCodeAsync(user.Email!, code);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not send a staff sign-in code to user {UserId}.", user.Id);
            await codes.DiscardAsync(user, purpose);
            return false;
        }
    }

    [HttpPost("admin-logout")]
    public async Task<IActionResult> AdminLogout()
    {
        await HttpContext.SignOutAsync("AdminCookie");
        return Ok();
    }

    [Authorize(Policy = "RequireStaffRole")]
    [HttpGet("admin-me")]
    public IActionResult AdminMe()
    {
        var name = User.FindFirstValue(ClaimTypes.Name);
        var role = User.FindFirstValue(ClaimTypes.Role);
        return Ok(new { name, role });
    }

    private ObjectResult TooManyAttempts() =>
        StatusCode(429, new { message = "Too many attempts. Please wait before trying again." });

    private void SpendPasswordCheck(string password) =>
        _userManager.PasswordHasher.VerifyHashedPassword(new ApplicationUser(), DummyPasswordHash.Value, password);

    // ── P9-06 helpers ─────────────────────────────────────────────────────────

    /// <summary>
    /// Issues a JWT + persisted refresh token for the user and returns
    /// both as an <see cref="AuthResponse"/>. The plaintext refresh token
    /// is included once in the response; only its hash is stored.
    /// </summary>
    private async Task<(string jwt, AuthResponse response)> CreateAuthResponseAsync(ApplicationUser user)
    {
        var jwt = _tokenService.CreateToken(user);
        var (plaintext, hash) = TokenService.GenerateRefreshToken();

        _context.RefreshTokens.Add(NewRefreshToken(user.Id, hash));
        await _context.SaveChangesAsync();

        return (jwt, new AuthResponse { Token = jwt, RefreshToken = plaintext });
    }

    // ── P1-03 helpers ─────────────────────────────────────────────────────────

    /// <summary>
    /// Voids any pending OTPs for the user, stores a fresh hashed code, and
    /// returns the plaintext code for email delivery. Caller sends the email.
    /// </summary>
    private async Task<string> IssueOtpAsync(ApplicationUser user)
    {
        var now = DateTime.UtcNow;
        var pending = await _context.EmailOtps
            .Where(o => o.UserId == user.Id && o.ConsumedAtUtc == null && o.ExpiresAtUtc > now)
            .ToListAsync();
        foreach (var old in pending)
            old.ConsumedAtUtc = now;

        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        _context.EmailOtps.Add(new EmailOtp
        {
            UserId = user.Id,
            CodeHash = HashCode(code),
            ExpiresAtUtc = now.Add(OtpLifetime),
            Attempts = 0,
        });
        await _context.SaveChangesAsync();
        return code;
    }

    private static string HashCode(string code) => OtpHasher.Hash(code);

    private static bool VerifyCodeHash(string code, string expectedHash) =>
        OtpHasher.Matches(code.Trim(), expectedHash);
}
