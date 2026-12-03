using RuntimeKnowledge.Contracts;

namespace RuntimeKnowledge.Web.Services;

/// <summary>
/// The arrangement the explorer opened, for the life of one explorer page, so later controls know what is open.
/// Created with <c>new</c> by the page, like <see cref="LayoutMemory"/>; deliberately not registered in dependency injection.
/// </summary>
public sealed class ArrangementSession
{
    public ArrangementRecord? Open { get; private set; }

    public void Opened(ArrangementRecord record) => Open = record;

    /// <summary>Forgets the open arrangement, for example when the explorer moves to another route entry.</summary>
    public void Closed() => Open = null;
}

/// <summary>
/// What a save takes from the explorer at the moment it is made (B8, B9): the current frame's focus and direction, the
/// graph point at the centre of the view with the zoom, and every drawn entity's position, held ones where the reader put them.
/// </summary>
public sealed record ArrangementDraftParts(PublishedKey Focus, string Direction, ArrangementViewport View,
    IReadOnlyList<HeldPosition> Positions);
