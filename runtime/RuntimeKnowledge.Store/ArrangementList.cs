using System.Buffers.Text;
using System.Data;
using System.Text.Json;
using Npgsql;
using RuntimeKnowledge.Contracts;
using static RuntimeKnowledge.Store.WorkspaceSql;

namespace RuntimeKnowledge.Store;

/// <summary>Finding arrangements (B11, B13, B28): every arrangement a reader may see, and the views of one entity with
/// the one it opens on. A reader sees their own personal arrangements and every shared one, never another reader's
/// personal one, whatever their role.</summary>
public sealed partial class ArrangementStore
{
    private const int MaxListLimit = 100;

    /// <summary>The most views an entity's open lists (R41).</summary>
    private const int MaxViews = 100;

    /// <summary>
    /// One page of the arrangements the viewer may see, optionally only those of <paramref name="focus"/>, and only those
    /// whose name or focus label contains <paramref name="q"/> ignoring case (R40). The order is the defaults by name, then
    /// the viewer's own newest first, then the other shared ones by name (R39). The cursor is a position in that order,
    /// so it carries no snapshot and never goes stale.
    /// </summary>
    public async Task<ArrangementPage> ListAsync(Actor viewer, string? q, PublishedKey? focus, string? cursor, int limit,
        CancellationToken token)
    {
        RequireActor(viewer);
        if (limit is < 1 or > MaxListLimit)
            throw new WorkspaceException("invalidLimit", $"Arrangement list limit must be from 1 to {MaxListLimit}.");
        if (focus is not null && !ValidKey(focus)) throw Invalid("Choose the entity whose arrangements to list.");
        var after = cursor is null ? null : ListCursor.Decode(cursor);

        await using var connection = await db.OpenAsync(token);
        await using var tx = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var state = await ReadStateAsync(tx, token);
        var visible = await VisibleAsync(tx, state, viewer, focus, token);

        var query = q?.Trim();
        var items = visible
            .Where(item => string.IsNullOrEmpty(query) ||
                           item.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                           item.FocusLabel.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Where(item => after is null || ListCursor.Compare(ListCursor.Of(item), after) > 0)
            .Take(limit + 1)
            .ToList();
        var more = items.Count > limit;
        if (more) items.RemoveAt(items.Count - 1);
        return new ArrangementPage(items, more ? ListCursor.Encode(ListCursor.Of(items[^1])) : null);
    }

    /// <summary>
    /// Opens an entity on its best view (B13, R38): the viewer's newest personal arrangement for it, else its default,
    /// as the first page <see cref="OpenAsync"/> returns, with <c>Views</c> listing up to 100 of the entity's
    /// arrangements in the list's order. With neither, or when the entity is unavailable, <c>Chosen</c> is null and the
    /// page holds only the views. A chosen shared arrangement is marked seen by the viewer, and listed so (B29).
    /// </summary>
    public async Task<ArrangementOpenPage> OpenForEntityAsync(Actor viewer, bool canManage, PublishedKey focus,
        CancellationToken token)
    {
        RequireActor(viewer);
        if (!ValidKey(focus)) throw Invalid("Choose the entity to open.");

        await using var connection = await db.OpenAsync(token);
        await using var tx = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var state = await ReadStateAsync(tx, token);
        var snapshot = state.RequireSnapshot();
        var visible = await VisibleAsync(tx, state, viewer, focus, token);
        var views = visible.Take(MaxViews).ToArray();

        // The viewer's own arrangements list newest first, and a personal one is never a default, so the first personal
        // one of theirs is their newest. A shared one, even their own, is chosen only as the default (R39). A view whose
        // focus is unavailable is never chosen, so such a default has no effect (B24, R50).
        var chosen = visible.FirstOrDefault(item => item.FocusAvailable && item.Mine && item.Scope == "personal") ??
                     visible.FirstOrDefault(item => item.FocusAvailable && item.IsDefault);
        if (chosen is null) return new ArrangementOpenPage(snapshot, null, [], [], [], null, views);

        var row = await ReadAsync(tx, state, chosen.Id, forUpdate: false, token) ??
            throw new InvalidOperationException("A listed arrangement is missing from the same read.");
        var page = await PageAsync(tx, state, chosen.Id, row, ArrangementGraph.Order(row.Positions, row.Focus), 0, 0,
            viewer, canManage, token);
        await MarkOpenedSeenAsync(tx, state, viewer, chosen.Id, row, token);
        await tx.CommitAsync(token);
        // The views were read before the chosen one was marked seen, and are shown as they are now (B29).
        var seen = views.Select(view => view.Id == chosen.Id ? view with { NewOrChanged = false } : view).ToArray();
        return page with { Views = seen, Chosen = chosen.Id };
    }

    /// <summary>Every live arrangement the viewer may see, of <paramref name="focus"/> when it is given, in list order,
    /// with each distinct focus resolved once against the active snapshot.</summary>
    private static async Task<List<ArrangementSummary>> VisibleAsync(NpgsqlTransaction tx, ProjectionState state,
        Actor viewer, PublishedKey? focus, CancellationToken token)
    {
        state.RequireSnapshot();
        var rows = new List<(Guid Id, string Name, string Scope, Actor Owner, PublishedKey Focus, Actor SavedBy,
            DateTimeOffset SavedAt, bool IsDefault, bool NewOrChanged, string? SavedByName)>();
        // B29: a shared arrangement is new or changed to the viewer until they open it, and again once it changes. A
        // personal one never is. The marks are kept outside the generations, so they outlast a rebuild.
        await using (var command = Command(tx, """
                         SELECT a.arrangement_id, a.name, a.scope, a.owner_issuer, a.owner_subject, a.focus_key,
                                a.saved_by_issuer, a.saved_by_subject, a.saved_at, d.arrangement_id IS NOT NULL,
                                a.scope = 'shared' AND (v.seen_at IS NULL OR a.changed_at > v.seen_at), a.saved_by_name
                           FROM workspace_projection.arrangements a
                           LEFT JOIN workspace_projection.arrangement_defaults d
                             ON d.generation = a.generation AND d.arrangement_id = a.arrangement_id
                           LEFT JOIN workspace_state.arrangement_views v
                             ON v.reader_issuer = $2 AND v.reader_subject = $3 AND v.arrangement_id = a.arrangement_id
                          WHERE a.generation = $1 AND NOT a.deleted
                            AND (a.scope = 'shared' OR (a.owner_issuer = $2 AND a.owner_subject = $3))
                            AND ($4::text IS NULL OR a.focus_key = $4::text)
                         """, state.Generation, viewer.Issuer, viewer.Subject, focus?.StorageKey))
        await using (var reader = await command.ExecuteReaderAsync(token))
            while (await reader.ReadAsync(token))
                rows.Add((reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
                    new Actor(reader.GetString(3), reader.GetString(4)), KeyFromStorage(reader.GetString(5)),
                    new Actor(reader.GetString(6), reader.GetString(7)), reader.GetFieldValue<DateTimeOffset>(8),
                    reader.GetBoolean(9), reader.GetBoolean(10), reader.IsDBNull(11) ? null : reader.GetString(11)));

        var focuses = rows.Select(row => row.Focus).DistinctBy(key => key.StorageKey, StringComparer.Ordinal).ToArray();
        var endpoints = focuses.Length == 0
            ? new Dictionary<string, EndpointContext?>(StringComparer.Ordinal)
            : await GraphQueries.EndpointsAsync(tx, state, focuses, token);
        var items = rows.Select(row =>
        {
            var endpoint = endpoints.GetValueOrDefault(row.Focus.StorageKey);
            return new ArrangementSummary(row.Id, row.Name, row.Scope, row.Focus, endpoint?.Label ?? row.Focus.Identifier,
                row.SavedBy, row.SavedAt, row.IsDefault, endpoint?.Available ?? false, row.Owner == viewer, row.NewOrChanged,
                row.SavedByName);
        }).ToList();
        items.Sort((a, b) => ListCursor.Compare(ListCursor.Of(a), ListCursor.Of(b)));
        return items;
    }
}

/// <summary>A position in the list's order (R39), carried as base64url JSON <c>{ v: 1, tier, name, savedAt, id }</c>:
/// tier 0 for a default, 1 for the viewer's own, 2 for another shared one; the name in lower case; and the save time
/// in ticks. Defaults and other shared ones order by name, the viewer's own by save time, newest first; then by id.</summary>
internal sealed record ListCursor(int Tier, string Name, long SavedAt, Guid Id)
{
    private const int MaxChars = 2048;
    private static readonly string[] Fields = ["v", "tier", "name", "savedAt", "id"];

    public static ListCursor Of(ArrangementSummary item) =>
        new(item.IsDefault ? 0 : item.Mine ? 1 : 2, item.Name.ToLowerInvariant(), item.SavedAt.UtcTicks, item.Id);

    public static int Compare(ListCursor a, ListCursor b)
    {
        var order = a.Tier.CompareTo(b.Tier);
        if (order == 0) order = a.Tier == 1 ? b.SavedAt.CompareTo(a.SavedAt) : string.CompareOrdinal(a.Name, b.Name);
        return order != 0 ? order : a.Id.CompareTo(b.Id);
    }

    public static string Encode(ListCursor cursor) =>
        Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(
            new { v = 1, tier = cursor.Tier, name = cursor.Name, savedAt = cursor.SavedAt, id = cursor.Id }));

    public static ListCursor Decode(string cursor)
    {
        if (string.IsNullOrEmpty(cursor) || cursor.Length > MaxChars) throw Invalid();
        try
        {
            using var json = JsonDocument.Parse(Base64Url.DecodeFromChars(cursor));
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != Fields.Length ||
                Fields.Any(field => !root.TryGetProperty(field, out _)))
                throw Invalid();
            var v = root.GetProperty("v");
            var tier = root.GetProperty("tier");
            var name = root.GetProperty("name");
            var savedAt = root.GetProperty("savedAt");
            var id = root.GetProperty("id");
            if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out var schema) || schema != 1 ||
                tier.ValueKind != JsonValueKind.Number || !tier.TryGetInt32(out var position) || position is < 0 or > 2 ||
                name.ValueKind != JsonValueKind.String ||
                savedAt.ValueKind != JsonValueKind.Number || !savedAt.TryGetInt64(out var ticks) ||
                id.ValueKind != JsonValueKind.String || !id.TryGetGuid(out var arrangement))
                throw Invalid();
            return new ListCursor(position, name.GetString()!, ticks, arrangement);
        }
        // A lone escaped surrogate (for example "\ud800") parses, but reading it as text throws InvalidOperationException.
        catch (Exception error) when (error is FormatException or JsonException or InvalidOperationException)
        {
            throw Invalid();
        }
    }

    private static WorkspaceException Invalid() =>
        new("invalidCursor", "The arrangement list cursor is not valid. Start again from the first page.");
}
