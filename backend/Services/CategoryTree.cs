using FixoApi.Data;
using FixoApi.Enums;
using FixoApi.Models;
using Microsoft.EntityFrameworkCore;

namespace FixoApi.Services;

/// <summary>
/// An in-memory snapshot of the service categories and where each service sits. The catalog is
/// small, so it is loaded whole instead of walked with recursive SQL.
/// </summary>
public sealed class CategoryTree
{
    private readonly Dictionary<int, ServiceCategory> _byId;
    private readonly Dictionary<int, int> _serviceCategory;

    public CategoryTree(IEnumerable<ServiceCategory> categories, IEnumerable<(int ServiceId, int CategoryId)>? services = null)
    {
        _byId = categories.ToDictionary(c => c.Id);
        _serviceCategory = (services ?? []).ToDictionary(s => s.ServiceId, s => s.CategoryId);
    }

    public static async Task<CategoryTree> LoadAsync(FixoDbContext db)
    {
        var categories = await db.ServiceCategories.AsNoTracking().ToListAsync();
        var services = await db.Services.AsNoTracking()
            .Select(s => new { s.Id, s.CategoryId }).ToListAsync();
        return new CategoryTree(categories, services.Select(s => (s.Id, s.CategoryId)));
    }

    public IReadOnlyCollection<ServiceCategory> All => _byId.Values;

    public ServiceCategory? Find(int id) => _byId.GetValueOrDefault(id);

    public int? CategoryIdOfService(int serviceId) =>
        _serviceCategory.TryGetValue(serviceId, out var id) && _byId.ContainsKey(id) ? id : null;

    /// <summary>Root first, ending at <paramref name="categoryId"/>. Empty when it is unknown.</summary>
    public IReadOnlyList<ServiceCategory> PathTo(int? categoryId)
    {
        var path = new List<ServiceCategory>();
        var seen = new HashSet<int>();
        // "seen" stops a corrupt parent loop from hanging a request.
        while (categoryId is int id && seen.Add(id) && _byId.TryGetValue(id, out var node))
        {
            path.Add(node);
            categoryId = node.ParentId;
        }
        path.Reverse();
        return path;
    }

    public List<string> PathNames(int? categoryId) => PathTo(categoryId).Select(c => c.Name).ToList();

    /// <summary>Code of the top-level ancestor; <see cref="TradeCodes.General"/> when unknown.</summary>
    public string RootCode(int? categoryId) => PathTo(categoryId).FirstOrDefault()?.Code ?? TradeCodes.General;

    /// <summary>True unless this category or an ancestor is switched off.</summary>
    public bool IsActive(int? categoryId) => PathTo(categoryId).All(c => c.IsActive);

    public IReadOnlyList<ServiceCategory> ChildrenOf(int? parentId) => _byId.Values
        .Where(c => c.ParentId == parentId)
        .OrderBy(c => c.SortOrder).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Id)
        .ToList();

    /// <summary>Every category id in display order (depth first).</summary>
    public IEnumerable<int> InTreeOrder(int? parentId = null) =>
        ChildrenOf(parentId).SelectMany(c => InTreeOrder(c.Id).Prepend(c.Id));

    /// <summary>Levels in the subtree starting at this node; a leaf is 1.</summary>
    public int Height(int categoryId) =>
        1 + ChildrenOf(categoryId).Select(c => Height(c.Id)).DefaultIfEmpty(0).Max();

    /// <summary>Why a category cannot go under <paramref name="newParentId"/>, or null when it can.</summary>
    public string? ParentError(int? categoryId, int? newParentId)
    {
        if (newParentId is int parentId)
        {
            if (!_byId.ContainsKey(parentId)) return "The parent category does not exist.";
            if (categoryId is int self && PathTo(parentId).Any(c => c.Id == self))
                return "A category cannot be moved under itself.";
        }

        var height = categoryId is int id ? Height(id) : 1;
        if (PathTo(newParentId).Count + height <= ServiceCategory.MaxDepth) return null;
        return ServiceCategory.MaxDepth == 1
            ? "Categories cannot have sub-categories."
            : $"Categories can be at most {ServiceCategory.MaxDepth} levels deep.";
    }

    /// <summary>An unused code for a new top-level category; never collides with a legacy label.</summary>
    public string NewCode(string name)
    {
        var taken = _byId.Values.Select(c => c.Code).OfType<string>()
            .Concat(TradeCodes.BuiltIn).Concat(TradeCodes.LegacyLabels.Keys)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var stem = name.Trim();
        stem = stem[..Math.Min(stem.Length, ServiceCategory.NameMaxLength - 4)];
        var code = stem;
        for (var n = 2; taken.Contains(code); n++) code = $"{stem}-{n}";
        return code;
    }
}
