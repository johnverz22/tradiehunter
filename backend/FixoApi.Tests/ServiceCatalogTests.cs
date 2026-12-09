using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Services;
using FixoApi.Validators;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FixoApi.Tests;

/// <summary>Category tree rules, catalog CRUD guards and legacy trade labels.</summary>
public class ServiceCatalogTests
{
    private sealed class NullAudit : IAuditLogService
    {
        public List<string> Actions { get; } = [];

        public Task LogAsync(string? userId, string action, string? entityType = null, string? entityId = null,
            object? oldValues = null, object? newValues = null, string? ipAddress = null, CancellationToken ct = default)
        {
            Actions.Add(action);
            return Task.CompletedTask;
        }

        public Task<FixoApi.DTOs.PagedResult<AuditLogDto>> QueryAsync(DateTime? fromUtc, DateTime? toUtc,
            string? action, string? userId, int page, int pageSize, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    // EnsureCreated applies HasData: the six built-in roots, their children and the ten services.
    private static FixoDbContext MakeDb()
    {
        var db = new FixoDbContext(new DbContextOptionsBuilder<FixoDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Database.EnsureCreated();
        return db;
    }

    private static AdminService MakeSut(FixoDbContext db, NullAudit? audit = null) => new(
        db, userManager: null!, emailSender: null!, tokenService: null!, blob: null!, photoSigner: null!,
        config: new ConfigurationBuilder().Build(),
        locale: Microsoft.Extensions.Options.Options.Create(new LocaleOptions()),
        notifications: null!, jobStatusService: null!, audit: audit ?? new NullAudit(),
        logger: NullLogger<AdminService>.Instance);

    private static SaveCategoryRequest Category(string name, int? parentId = null, int? sortOrder = null) =>
        new() { Name = name, ParentId = parentId, SortOrder = sortOrder };

    [Theory]
    [InlineData("Plumbing", "Plumber")]
    [InlineData(" electrical ", "Electrician")]
    [InlineData("Carpentry", "Builder")]
    [InlineData("Painting", "Painter")]
    [InlineData("Landscaping", "Landscaper")]
    [InlineData("Handyman", "General")]
    [InlineData("Cleaning", "General")]
    [InlineData("builder", "Builder")]
    public void TryNormalize_MapsLegacyLabelsAndCodes(string input, string expected)
    {
        Assert.True(TradeCodes.TryNormalize(input, out var code));
        Assert.Equal(expected, code);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("Astronaut")]
    [InlineData("")]
    [InlineData(null)]
    public void TryNormalize_RejectsUnknownValues(string? input) =>
        Assert.False(TradeCodes.TryNormalize(input, out _));

    [Fact]
    public async Task ProfileValidator_AcceptsLegacyLabelsAndCustomTopLevelCategories()
    {
        using var db = MakeDb();
        await MakeSut(db).CreateCategoryAsync(Category("Locksmith"), "admin");
        var validator = new ProfileUpdateValidator(db);

        ProfileUpdateDto dto(string trade) => new() { FirstName = "A", LastName = "B", TradeType = trade };
        Assert.True(validator.Validate(dto("Plumbing")).IsValid);
        Assert.True(validator.Validate(dto("Locksmith")).IsValid);
        Assert.False(validator.Validate(dto("Astronaut")).IsValid);
    }

    [Fact]
    public async Task Admin_CanBuildThreeLevelsAndCrudAServiceUnderThem()
    {
        using var db = MakeDb();
        var audit = new NullAudit();
        var sut = MakeSut(db, audit);

        var a = await sut.CreateCategoryAsync(Category("Outdoor"), "admin");
        var b = await sut.CreateCategoryAsync(Category("Water", a.Id), "admin");
        var c = await sut.CreateCategoryAsync(Category("Pools", b.Id), "admin");
        var service = await sut.CreateServiceAsync(new SaveServiceRequest { Name = "Pool cleaning", CategoryId = c.Id }, "admin");

        Assert.Equal(["Outdoor", "Water", "Pools"], service.CategoryPath);
        Assert.Equal("Outdoor", service.Category);

        await sut.UpdateServiceAsync(service.Id, new SaveServiceRequest { Name = "Pool care", CategoryId = b.Id }, "admin");
        Assert.True(await sut.DeleteServiceAsync(service.Id, "admin"));
        Assert.True(await sut.DeleteCategoryAsync(c.Id, "admin"));
        Assert.Contains("category.create", audit.Actions);
        Assert.Contains("service.update", audit.Actions);
        Assert.Contains("service.delete", audit.Actions);
        Assert.Contains("category.delete", audit.Actions);
    }

    [Fact]
    public async Task UpdateCategory_RejectsCycles()
    {
        using var db = MakeDb();
        var sut = MakeSut(db);
        var a = await sut.CreateCategoryAsync(Category("A"), "admin");
        var b = await sut.CreateCategoryAsync(Category("B", a.Id), "admin");

        await Assert.ThrowsAsync<ArgumentException>(() => sut.UpdateCategoryAsync(a.Id, Category("A", a.Id), "admin"));
        await Assert.ThrowsAsync<ArgumentException>(() => sut.UpdateCategoryAsync(a.Id, Category("A", b.Id), "admin"));
    }

    [Fact]
    public async Task CreateCategory_StopsAtMaxDepth()
    {
        using var db = MakeDb();
        var sut = MakeSut(db);
        int? parent = null;
        for (var level = 1; level <= ServiceCategory.MaxDepth; level++)
            parent = (await sut.CreateCategoryAsync(Category($"L{level}", parent), "admin")).Id;

        await Assert.ThrowsAsync<ArgumentException>(() => sut.CreateCategoryAsync(Category("Too deep", parent), "admin"));
    }

    [Fact]
    public async Task BuiltInTrade_CanBeRenamedButNotMovedOrDeleted()
    {
        using var db = MakeDb();
        var sut = MakeSut(db);

        await sut.UpdateCategoryAsync(1, Category("Plumbing & gas"), "admin");

        var plumbing = (await sut.GetServicesAsync()).Single(s => s.Id == 1);
        Assert.Equal("Plumber", plumbing.Category);
        Assert.Equal("Plumbing & gas", plumbing.CategoryPath[0]);
        await Assert.ThrowsAsync<CatalogConflictException>(() => sut.UpdateCategoryAsync(1, Category("Plumber", 3), "admin"));
        await Assert.ThrowsAsync<CatalogConflictException>(() => sut.DeleteCategoryAsync(1, "admin"));
    }

    [Fact]
    public async Task DeleteCategory_BlocksWhenItHasChildrenOrServices()
    {
        using var db = MakeDb();
        var sut = MakeSut(db);
        var a = await sut.CreateCategoryAsync(Category("A"), "admin");
        var b = await sut.CreateCategoryAsync(Category("B", a.Id), "admin");
        await sut.CreateServiceAsync(new SaveServiceRequest { Name = "Thing", CategoryId = b.Id }, "admin");

        await Assert.ThrowsAsync<CatalogConflictException>(() => sut.DeleteCategoryAsync(a.Id, "admin"));
        await Assert.ThrowsAsync<CatalogConflictException>(() => sut.DeleteCategoryAsync(b.Id, "admin"));
    }

    [Fact]
    public async Task DeleteService_BlocksWhenInUseAndReportsCounts()
    {
        using var db = MakeDb();
        db.TradieRates.Add(new TradieRate { TradieProfileId = 1, ServiceId = 1, HourlyRate = 90m });
        db.Jobs.Add(new Job { HomeownerId = "ho", Title = "Leak", ServiceId = 1 });
        await db.SaveChangesAsync();

        var error = await Assert.ThrowsAsync<CatalogConflictException>(() => MakeSut(db).DeleteServiceAsync(1, "admin"));

        Assert.Contains("1 jobs, 1 tradie rates, 0 credentials", error.Message);
        Assert.True(await db.Services.AnyAsync(s => s.Id == 1));
    }

    [Fact]
    public async Task UpdateCategory_ReordersSiblings()
    {
        using var db = MakeDb();
        var sut = MakeSut(db);

        await sut.UpdateCategoryAsync(8, Category("Gas", 1, 0), "admin");

        var plumber = (await sut.GetCategoryTreeAsync()).Single(c => c.Id == 1);
        Assert.Equal(["Gas", "Plumbing"], plumber.Children.Select(c => c.Name));
    }

    [Fact]
    public async Task NewTopLevelCategory_NeverTakesOverALegacyLabel()
    {
        using var db = MakeDb();
        var created = await MakeSut(db).CreateCategoryAsync(Category("Cleaning"), "admin");

        Assert.Equal("Cleaning-2", (await db.ServiceCategories.SingleAsync(c => c.Id == created.Id)).Code);
    }
}
