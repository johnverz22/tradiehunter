using FixoApi.DTOs;
using FixoApi.Enums;
using FixoApi.Models;
using Microsoft.EntityFrameworkCore;

namespace FixoApi.Services;

/// <summary>A catalog change that current data does not allow (HTTP 409).</summary>
public sealed class CatalogConflictException(string message) : Exception(message);

public partial class AdminService
{
    private const int ServiceNameMaxLength = 100;
    private const int LicenceBoardMaxLength = 20;

    // ── Categories ─────────────────────────────────────────────────────────────

    public async Task<List<AdminCategoryDto>> GetCategoryTreeAsync()
    {
        var tree = await CategoryTree.LoadAsync(_db);
        var counts = await _db.Services.GroupBy(s => s.CategoryId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);

        List<AdminCategoryDto> Build(int? parentId) => tree.ChildrenOf(parentId)
            .Select(c => ToCategoryDto(c, counts.GetValueOrDefault(c.Id), Build(c.Id)))
            .ToList();

        return Build(null);
    }

    public async Task<AdminCategoryDto> CreateCategoryAsync(SaveCategoryRequest request, string adminUserId)
    {
        var all = await _db.ServiceCategories.ToListAsync();
        var tree = new CategoryTree(all);
        var name = ValidateCategory(tree, null, request);

        var category = new ServiceCategory
        {
            Name = name,
            Description = Blank(request.Description),
            ParentId = request.ParentId,
            IsActive = request.IsActive,
            Code = request.ParentId is null ? tree.NewCode(name) : null,
        };
        Place(category, tree.ChildrenOf(request.ParentId), request.SortOrder);
        _db.ServiceCategories.Add(category);
        await _db.SaveChangesAsync();

        await _audit.LogAsync(adminUserId, "category.create", "ServiceCategory", category.Id.ToString(),
            null, Snapshot(category));
        return ToCategoryDto(category, 0, new());
    }

    public async Task<AdminCategoryDto?> UpdateCategoryAsync(int id, SaveCategoryRequest request, string adminUserId)
    {
        var all = await _db.ServiceCategories.ToListAsync();
        var category = all.FirstOrDefault(c => c.Id == id);
        if (category is null) return null;

        var tree = new CategoryTree(all);
        var moved = category.ParentId != request.ParentId;
        if (moved && TradeCodes.IsBuiltIn(category.Code))
            throw new CatalogConflictException(
                $"\"{category.Name}\" is a built-in trade and must stay at the top level.");
        var name = ValidateCategory(tree, id, request);

        var before = Snapshot(category);
        // Computed before ParentId changes, so the list is the destination's siblings.
        var siblings = tree.ChildrenOf(request.ParentId).Where(c => c.Id != id).ToList();
        var position = request.SortOrder
            ?? (moved ? siblings.Count : tree.ChildrenOf(category.ParentId).ToList().FindIndex(c => c.Id == id));

        category.Name = name;
        category.Description = Blank(request.Description);
        category.IsActive = request.IsActive;
        category.ParentId = request.ParentId;
        if (category.ParentId is null) category.Code ??= tree.NewCode(name);
        Place(category, siblings, position);
        await _db.SaveChangesAsync();

        await _audit.LogAsync(adminUserId, "category.update", "ServiceCategory", id.ToString(),
            before, Snapshot(category));
        var count = await _db.Services.CountAsync(s => s.CategoryId == id);
        return ToCategoryDto(category, count, new());
    }

    public async Task<bool> DeleteCategoryAsync(int id, string adminUserId)
    {
        var category = await _db.ServiceCategories.FirstOrDefaultAsync(c => c.Id == id);
        if (category is null) return false;

        if (TradeCodes.IsBuiltIn(category.Code))
            throw new CatalogConflictException(
                $"\"{category.Name}\" is a built-in trade and cannot be deleted. Deactivate it instead.");
        var children = await _db.ServiceCategories.CountAsync(c => c.ParentId == id);
        var services = await _db.Services.CountAsync(s => s.CategoryId == id);
        if (children > 0 || services > 0)
            throw new CatalogConflictException(
                $"Only an empty category can be deleted. This one has {children} sub-categories and {services} services.");
        // Jobs and tradies keep a top-level code, so a code in use must keep its category.
        if (category.Code is { } code
            && (await _db.Jobs.AnyAsync(j => j.Category == code)
                || await _db.TradieProfiles.AnyAsync(t => t.TradeType == code)))
            throw new CatalogConflictException(
                "Jobs or tradie profiles still use this category. Deactivate it instead.");

        var before = Snapshot(category);
        _db.ServiceCategories.Remove(category);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(adminUserId, "category.delete", "ServiceCategory", id.ToString(), before, null);
        return true;
    }

    // ── Services ───────────────────────────────────────────────────────────────

    public async Task<List<AdminServiceDto>> GetServicesAsync()
    {
        var tree = await CategoryTree.LoadAsync(_db);
        var order = tree.InTreeOrder().Select((id, index) => (id, index)).ToDictionary(x => x.id, x => x.index);
        var rows = await _db.Services.ToListAsync();
        return rows
            .OrderBy(s => order.GetValueOrDefault(s.CategoryId, int.MaxValue)).ThenBy(s => s.Name)
            .Select(s => ToAdminServiceDto(s, tree))
            .ToList();
    }

    public async Task<AdminServiceDto> CreateServiceAsync(SaveServiceRequest request, string adminUserId)
    {
        var service = new Service();
        await ApplyServiceAsync(service, request);
        _db.Services.Add(service);
        await _db.SaveChangesAsync();

        await _audit.LogAsync(adminUserId, "service.create", "Service", service.Id.ToString(),
            null, Snapshot(service));
        return ToAdminServiceDto(service, await CategoryTree.LoadAsync(_db));
    }

    public async Task<AdminServiceDto?> UpdateServiceAsync(int id, SaveServiceRequest request, string adminUserId)
    {
        var service = await _db.Services.FirstOrDefaultAsync(s => s.Id == id);
        if (service is null) return null;

        var before = Snapshot(service);
        await ApplyServiceAsync(service, request);
        await _db.SaveChangesAsync();

        await _audit.LogAsync(adminUserId, "service.update", "Service", id.ToString(), before, Snapshot(service));
        return ToAdminServiceDto(service, await CategoryTree.LoadAsync(_db));
    }

    public async Task<bool> DeleteServiceAsync(int id, string adminUserId)
    {
        var service = await _db.Services.FirstOrDefaultAsync(s => s.Id == id);
        if (service is null) return false;

        // The database would cascade rates and unlink credentials silently, and Job.ServiceId has
        // no foreign key at all, so every reference blocks the delete.
        var jobs = await _db.Jobs.CountAsync(j => j.ServiceId == id);
        var rates = await _db.TradieRates.CountAsync(r => r.ServiceId == id);
        var credentials = await _db.TradieCredentials.CountAsync(c => c.ServiceId == id);
        if (jobs + rates + credentials > 0)
            throw new CatalogConflictException(
                $"This service is in use: {jobs} jobs, {rates} tradie rates, {credentials} credentials. " +
                "It cannot be deleted.");

        var before = Snapshot(service);
        _db.Services.Remove(service);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(adminUserId, "service.delete", "Service", id.ToString(), before, null);
        return true;
    }

    // ── Helpers ────────────────────────────────────────────────────────────────

    private async Task ApplyServiceAsync(Service service, SaveServiceRequest request)
    {
        var name = RequireName(request.Name, ServiceNameMaxLength, "Service");
        if (!await _db.ServiceCategories.AnyAsync(c => c.Id == request.CategoryId))
            throw new ArgumentException("Choose an existing category.");
        var lower = name.ToLower();
        if (await _db.Services.AnyAsync(s => s.Id != service.Id && s.Name.ToLower() == lower))
            throw new CatalogConflictException($"A service called \"{name}\" already exists.");

        var (board, requiredTypes) = ResolveRequirements(request.RequiresLicence, request.LicenceBoard,
            request.RequiredCredentialTypes, service.RequiredCredentialTypes);
        service.Name = name;
        service.CategoryId = request.CategoryId;
        service.RequiresLicence = request.RequiresLicence;
        service.LicenceBoard = board;
        service.RequiresInsurance = request.RequiresInsurance;
        service.RequiredCredentialTypes = requiredTypes;
    }

    private static (string? Board, string? RequiredTypes) ResolveRequirements(
        bool requiresLicence, string? licenceBoard, List<string>? requestedTypes, string? storedTypes)
    {
        var board = LicenceRules.NormaliseBoard(licenceBoard);
        if (requiresLicence && board == null)
            throw new ArgumentException("A licence board is required when the service needs a licence.");
        if (board is { Length: > LicenceBoardMaxLength })
            throw new ArgumentException($"Licence board must be {LicenceBoardMaxLength} characters or fewer.");

        // Null leaves the stored set alone so older clients that only send the two flags keep working.
        var requiredTypes = storedTypes;
        if (requestedTypes is not null)
        {
            var (types, error) = CredentialServiceRules.ParseRequest(requestedTypes);
            if (error != null) throw new ArgumentException(error);
            requiredTypes = CredentialServiceRules.Serialise(types!);
        }

        return (requiresLicence ? board : null, requiredTypes);
    }

    private static string ValidateCategory(CategoryTree tree, int? id, SaveCategoryRequest request)
    {
        var name = RequireName(request.Name, ServiceCategory.NameMaxLength, "Category");
        if (request.Description?.Trim().Length > ServiceCategory.DescriptionMaxLength)
            throw new ArgumentException(
                $"Description must be {ServiceCategory.DescriptionMaxLength} characters or fewer.");
        if (tree.ParentError(id, request.ParentId) is { } error) throw new ArgumentException(error);
        if (tree.ChildrenOf(request.ParentId)
            .Any(c => c.Id != id && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new CatalogConflictException($"There is already a category called \"{name}\" at this level.");
        return name;
    }

    private static string RequireName(string? value, int max, string what)
    {
        var name = value?.Trim();
        if (string.IsNullOrEmpty(name)) throw new ArgumentException($"{what} name is required.");
        if (name.Length > max) throw new ArgumentException($"{what} name must be {max} characters or fewer.");
        return name;
    }

    /// <summary>Puts a category at <paramref name="position"/> among its siblings and renumbers them.</summary>
    private static void Place(ServiceCategory category, IEnumerable<ServiceCategory> siblings, int? position)
    {
        var ordered = siblings.Where(c => c.Id != category.Id).ToList();
        ordered.Insert(Math.Clamp(position ?? ordered.Count, 0, ordered.Count), category);
        for (var i = 0; i < ordered.Count; i++) ordered[i].SortOrder = i;
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static object Snapshot(ServiceCategory c) =>
        new { c.Name, c.Description, c.ParentId, c.SortOrder, c.IsActive };

    private static object Snapshot(Service s) => new
    {
        s.Name, s.CategoryId, s.RequiresLicence, s.LicenceBoard, s.RequiresInsurance, s.RequiredCredentialTypes,
    };

    private static AdminCategoryDto ToCategoryDto(ServiceCategory c, int serviceCount, List<AdminCategoryDto> children) => new()
    {
        Id = c.Id,
        Name = c.Name,
        Description = c.Description,
        ParentId = c.ParentId,
        SortOrder = c.SortOrder,
        IsActive = c.IsActive,
        IsBuiltIn = TradeCodes.IsBuiltIn(c.Code),
        ServiceCount = serviceCount,
        Children = children,
    };

    private static AdminServiceDto ToAdminServiceDto(Service s, CategoryTree tree) => new()
    {
        Id = s.Id,
        Name = s.Name,
        Category = tree.RootCode(s.CategoryId),
        CategoryId = s.CategoryId,
        CategoryPath = tree.PathNames(s.CategoryId),
        RequiresLicence = s.RequiresLicence,
        LicenceBoard = s.LicenceBoard,
        RequiresInsurance = s.RequiresInsurance,
        RequiredCredentialTypes = CredentialServiceRules.ParseRequired(s.RequiredCredentialTypes)
            .Select(t => t.ToString()).ToList(),
    };
}
