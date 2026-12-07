using Farmacia.Domain.Pharmacies;
using Farmacia.Infrastructure.Identity;
using Farmacia.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Farmacia.Infrastructure.Demo;

/// <summary>
/// Deletes a pharmacy's business data, keeping the pharmacy and its users: what the demo resets every day (ADR 0022).
/// The tables and their order come from the EF model (every table with PharmacyId, dependents before what they point
/// to), so a table added tomorrow is purged too without touching this class.
/// </summary>
public static class TenantDataPurge
{
    /// <summary>Schema-qualified tables, in an order that never deletes a row something else still points to.</summary>
    /// <param name="keep">Entity types whose rows stay (e.g. the number sequences).</param>
    public static IReadOnlyList<string> TablesInDeleteOrder(IModel model, IReadOnlySet<Type>? keep = null)
    {
        var tenantTypes = model.GetEntityTypes()
            .Where(t => t.FindProperty("PharmacyId") is not null
                && t.ClrType != typeof(Pharmacy)
                && t.ClrType != typeof(ApplicationUser)
                && keep?.Contains(t.ClrType) != true
                && t.GetTableName() is not null)
            .ToList();

        var tableOf = tenantTypes.ToDictionary(t => t, t => $"[{t.GetSchema() ?? "dbo"}].[{t.GetTableName()}]");
        var tables = tableOf.Values.Distinct().ToList();

        // Table -> the tenant tables it points to (its principals).
        var pointsTo = tables.ToDictionary(t => t, _ => new HashSet<string>());
        foreach (var type in tenantTypes)
            foreach (var foreignKey in type.GetForeignKeys())
                if (tableOf.TryGetValue(foreignKey.PrincipalEntityType, out var principal) && principal != tableOf[type])
                    pointsTo[tableOf[type]].Add(principal);

        // Delete first the tables nothing remaining points to.
        var ordered = new List<string>();
        var remaining = new HashSet<string>(tables);
        while (remaining.Count > 0)
        {
            var free = remaining
                .Where(table => !remaining.Any(other => other != table && pointsTo[other].Contains(table)))
                .OrderBy(table => table, StringComparer.Ordinal)
                .ToList();
            if (free.Count == 0)
                throw new InvalidOperationException("Circular foreign keys between tenant tables: " + string.Join(", ", remaining));
            ordered.AddRange(free);
            remaining.ExceptWith(free);
        }

        return ordered;
    }

    /// <summary>Must run with Row-Level Security bypassed or with this pharmacy as the session's tenant.</summary>
    public static async Task PurgeAsync(
        FarmaciaDbContext db, Guid pharmacyId, CancellationToken cancellationToken, IReadOnlySet<Type>? keep = null)
    {
        foreach (var table in TablesInDeleteOrder(db.Model, keep))
        {
            // The table name comes from the EF model, never from input (a table cannot be a parameter); the Id is one.
            var sql = "DELETE FROM " + table + " WHERE PharmacyId = {0}";
            await db.Database.ExecuteSqlRawAsync(sql, [pharmacyId], cancellationToken);
        }
    }
}
