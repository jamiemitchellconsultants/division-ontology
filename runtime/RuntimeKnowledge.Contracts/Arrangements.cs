namespace RuntimeKnowledge.Contracts;

/// <summary>The graph point at the centre of the view and the zoom, so a view restores at any window size (Q9).</summary>
public sealed record ArrangementViewport(double CentreX, double CentreY, double Zoom);

/// <summary>A held entity's position in graph coordinates, keyed by its published identity.</summary>
public sealed record HeldPosition(PublishedKey Key, double X, double Y);

/// <summary>A new arrangement. With <paramref name="ReplaceExisting"/>, a same-name arrangement the caller may change
/// is deleted in the same transaction.</summary>
public sealed record ArrangementDraft(string Name, string Scope, PublishedKey Focus, string Direction,
    ArrangementViewport Viewport, IReadOnlyList<HeldPosition> Positions, bool ReplaceExisting = false);

/// <summary>A save over an existing arrangement, checked against the version the caller opened.</summary>
public sealed record ArrangementChanges(int ExpectedVersion, PublishedKey Focus, string Direction,
    ArrangementViewport Viewport, IReadOnlyList<HeldPosition> Positions);

/// <remarks><paramref name="LastSavedByName"/> is the display name on the latest saver's token, or null when the token
/// carried none or the save predates names being recorded (#358).</remarks>
public sealed record ArrangementRecord(Guid Id, int Version, string Name, string Scope, Actor Owner, PublishedKey Focus,
    string Direction, ArrangementViewport Viewport, IReadOnlyList<HeldPosition> Positions, string SnapshotId,
    Actor CreatedBy, Actor LastSavedBy, DateTimeOffset SavedAt, bool IsDefault, bool CanChange,
    string? LastSavedByName = null);

public sealed record ArrangementSaved(Guid Id, int Version, long Position);

/// <summary>One page of an opened arrangement (ADR 0050): the available held entities in this page's slice, the
/// relationships between them and the entities of this or earlier pages, and the slice's keys that are no longer
/// available. Only the first page carries the arrangement. Later increments add nullable properties at the end.</summary>
/// <remarks>Opening an entity (B13, B28) also sets <paramref name="Views"/>, the caller's views of that entity in picker
/// order, and <paramref name="Chosen"/>, the arrangement this page is the first page of. With no chosen arrangement the
/// page is empty: no arrangement, entities, relationships, unavailable keys or cursor. A view whose focus is unavailable
/// is never chosen (B24).
/// <para>Only the last page carries <paramref name="Change"/> (B30). When the arrangement's focus is no longer
/// available (B24), page one is the last: <paramref name="FocusUnavailable"/> is true, it holds the arrangement and the
/// focus as its one unavailable key, no entities, relationships or cursor, and its change is <c>(true, 1)</c>.</para></remarks>
public sealed record ArrangementOpenPage(string SnapshotId, ArrangementRecord? Arrangement,
    IReadOnlyList<TraversalEntity> Entities, IReadOnlyList<TraversalStep> Relationships,
    IReadOnlyList<PublishedKey> Unavailable, string? NextCursor,
    IReadOnlyList<ArrangementSummary>? Views = null, Guid? Chosen = null,
    ArrangementChange? Change = null, bool FocusUnavailable = false);

/// <summary>Whether an opened arrangement's own entities have changed since it was saved (B30, ADR 0050), on its last
/// page. <paramref name="UnavailableCount"/> is how many held keys are no longer available, across every page. With
/// none, <paramref name="Changed"/> says whether the relationships the held entities have in the arrangement's direction
/// differ from those at the save, published or contributed; with any, it is true. Label and description changes and
/// annotations do not count.</summary>
public sealed record ArrangementChange(bool Changed, int UnavailableCount);

/// <summary>An arrangement as a list or the view picker shows it (B11, B28). <paramref name="FocusLabel"/> is the focus
/// entity's label, or its identifier when it no longer resolves, and <paramref name="FocusAvailable"/> says whether the
/// active snapshot holds it. <paramref name="Mine"/> is true when the caller owns it. <paramref name="LastSavedByName"/>
/// is as on <see cref="ArrangementRecord"/>.</summary>
public sealed record ArrangementSummary(Guid Id, string Name, string Scope, PublishedKey Focus, string FocusLabel,
    Actor LastSavedBy, DateTimeOffset SavedAt, bool IsDefault, bool FocusAvailable, bool Mine, bool NewOrChanged,
    string? LastSavedByName = null);

/// <summary>One page of the arrangements the caller may see; pass <c>NextCursor</c> back for the next.</summary>
public sealed record ArrangementPage(IReadOnlyList<ArrangementSummary> Items, string? NextCursor);

/// <summary>Opens an entity on its best view: the caller's newest personal arrangement for it, else its default.</summary>
public sealed record OpenForEntityRequest(PublishedKey Focus);

/// <summary>A new name for an arrangement, checked against the version the caller opened.</summary>
public sealed record RenameArrangementRequest(int ExpectedVersion, string Name);

/// <summary>A deletion, checked against the version the caller opened.</summary>
public sealed record DeleteArrangementRequest(int ExpectedVersion);

/// <summary>Makes a shared arrangement its focus entity's default, checked against the version the caller opened.</summary>
public sealed record MarkDefaultRequest(int ExpectedVersion);

/// <summary>Leaves an entity with no default arrangement, when its default is still the arrangement the caller saw as it.
/// Another arrangement marked since then stays the default.</summary>
public sealed record ClearDefaultRequest(PublishedKey Focus, Guid ArrangementId);

/// <summary>Opens an arrangement: no cursor for the first page, then the previous page's <c>NextCursor</c>.</summary>
public sealed record OpenArrangementRequest(string? Cursor = null);
