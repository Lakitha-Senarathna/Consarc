using TruckMate.Application.DTOs.MasterData;

namespace TruckMate.Application.Features.MasterData.Services;

public static class MasterDataLookupSearch
{
    private const int MaximumLimit = 25;

    public static IReadOnlyList<SupplierLookupDto> Suppliers(
        IReadOnlyList<SupplierLookupDto> source,
        string? query,
        int limit = 20)
    {
        var normalizedQuery = NormalizeQuery(query);
        if (normalizedQuery is null)
            return Array.Empty<SupplierLookupDto>();

        return source
            .Where(x => x.IsActive)
            .Select(x => new { Item = x, Rank = Rank(x.NormalizedCode, x.NormalizedName, normalizedQuery) })
            .Where(x => x.Rank < int.MaxValue)
            .OrderBy(x => x.Rank)
            .ThenBy(x => x.Item.NormalizedCode, StringComparer.Ordinal)
            .ThenBy(x => x.Item.NormalizedName, StringComparer.Ordinal)
            .ThenBy(x => x.Item.Id)
            .Take(NormalizeLimit(limit))
            .Select(x => x.Item)
            .ToArray();
    }

    public static IReadOnlyList<MaterialLookupDto> Materials(
        IReadOnlyList<MaterialLookupDto> source,
        string? query,
        int limit = 20)
    {
        var normalizedQuery = NormalizeQuery(query);
        if (normalizedQuery is null)
            return Array.Empty<MaterialLookupDto>();

        return source
            .Where(x => x.IsActive)
            .Select(x => new { Item = x, Rank = Rank(x.NormalizedCode, x.NormalizedName, normalizedQuery) })
            .Where(x => x.Rank < int.MaxValue)
            .OrderBy(x => x.Rank)
            .ThenBy(x => x.Item.NormalizedCode, StringComparer.Ordinal)
            .ThenBy(x => x.Item.NormalizedName, StringComparer.Ordinal)
            .ThenBy(x => x.Item.Id)
            .Take(NormalizeLimit(limit))
            .Select(x => x.Item)
            .ToArray();
    }

    private static int Rank(string normalizedCode, string normalizedName, string query)
    {
        if (string.Equals(normalizedCode, query, StringComparison.Ordinal))
            return 0;
        if (normalizedCode.StartsWith(query, StringComparison.Ordinal))
            return 1;
        if (normalizedName.StartsWith(query, StringComparison.Ordinal))
            return 2;
        if (normalizedCode.Contains(query, StringComparison.Ordinal))
            return 3;
        if (normalizedName.Contains(query, StringComparison.Ordinal))
            return 4;

        return int.MaxValue;
    }

    private static string? NormalizeQuery(string? query)
    {
        return string.IsNullOrWhiteSpace(query)
            ? null
            : query.Trim().ToUpperInvariant();
    }

    private static int NormalizeLimit(int limit) => Math.Clamp(limit, 1, MaximumLimit);
}
