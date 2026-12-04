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

public sealed record ArrangementRecord(Guid Id, int Version, string Name, string Scope, Actor Owner, PublishedKey Focus,
    string Direction, ArrangementViewport Viewport, IReadOnlyList<HeldPosition> Positions, string SnapshotId,
    Actor CreatedBy, Actor LastSavedBy, DateTimeOffset SavedAt, bool IsDefault, bool CanChange);

public sealed record ArrangementSaved(Guid Id, int Version, long Position);

/// <summary>One page of an opened arrangement (ADR 0050): the available held entities in this page's slice, the
/// relationships between them and the entities of this or earlier pages, and the slice's keys that are no longer
/// available. Only the first page carries the arrangement. Later increments add nullable properties at the end.</summary>
public sealed record ArrangementOpenPage(string SnapshotId, ArrangementRecord? Arrangement,
    IReadOnlyList<TraversalEntity> Entities, IReadOnlyList<TraversalStep> Relationships,
    IReadOnlyList<PublishedKey> Unavailable, string? NextCursor);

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
