using RuntimeKnowledge.Contracts;

namespace RuntimeKnowledge.Web.Services;

/// <summary>
/// The arrangement the explorer opened, for the life of one explorer page, so later controls know what is open, and the
/// views of the focus on screen, so the picker can offer them (B13, B28).
/// Created with <c>new</c> by the page, like <see cref="LayoutMemory"/>; deliberately not registered in dependency injection.
/// </summary>
public sealed class ArrangementSession
{
    /// <summary>The most views the picker lists for one focus; the list page finds the rest.</summary>
    public const int MaxViews = 100;

    private CancellationTokenSource? viewsRequest;

    public ArrangementRecord? Open { get; private set; }

    /// <summary>The views of <see cref="ViewsFocus"/> in picker order: default, own newest first, other shared by name.</summary>
    public IReadOnlyList<ArrangementSummary> Views { get; private set; } = [];

    /// <summary>The focus <see cref="Views"/> belongs to, or null before any focus's views are known.</summary>
    public PublishedKey? ViewsFocus { get; private set; }

    /// <summary>Whether the focus has more views than <see cref="Views"/> holds.</summary>
    public bool MoreViews { get; private set; }

    /// <summary>Whether the views of <see cref="ViewsFocus"/> could not be listed, so how many there are is unknown (R48).
    /// <see cref="Views"/> is then empty, and the picker lists them again when it opens.</summary>
    public bool ViewsUnknown { get; private set; }

    /// <summary>Whether a list of views is still on its way.</summary>
    public bool ListingViews => viewsRequest is not null;

    /// <summary>The first sentence of the change notice (B30).</summary>
    public const string EntitiesChanged = "This arrangement's entities have changed since it was saved.";

    /// <summary>What the open arrangement's last page said about its own entities since the save (B30, R53), or null.
    /// The explorer says it until the reader leaves the saved view.</summary>
    public string? ChangeNotice { get; private set; }

    /// <summary>The focus of an arrangement that opened with its focus no longer available, so no graph is drawn (B24).
    /// It stands in for the drawn graph's in the picker and the controls.</summary>
    public PublishedKey? UnavailableFocus { get; private set; }

    public void Opened(ArrangementRecord record) => Open = record;

    /// <summary>Says what a last page's <paramref name="change"/> reports, or nothing when nothing changed, and starts
    /// marking entities new to the arrangement when it changed (B22).</summary>
    public void SayChanges(ArrangementChange? change) =>
        (ChangeNotice, MarkingNew) = (DescribeChange(change), change is { Changed: true });

    /// <summary>Forgets the change notice and the marks on entities new to the arrangement: the reader left the saved
    /// view, saved it, or another view replaced it (B22, B30).</summary>
    public void ForgetChanges() => (ChangeNotice, MarkingNew) = (null, false);

    /// <summary>Whether entities the open arrangement does not hold are marked as new to it (B22): from a last page that
    /// says its entities changed until the reader dismisses the marks, saves or follows an entity, or another view
    /// replaces it (<see cref="ForgetChanges"/>).</summary>
    public bool MarkingNew { get; private set; }

    /// <summary>The reader dismissed the marks (B22). The change notice stays.</summary>
    public void DismissNewMarks() => MarkingNew = false;

    /// <summary>The open arrangement's focus is no longer available, so nothing of it is drawn (B24).</summary>
    public void FocusUnavailable(PublishedKey focus) => UnavailableFocus = focus;

    /// <summary>A graph is drawn again, or the explorer moved to another route entry.</summary>
    public void ForgetUnavailableFocus() => UnavailableFocus = null;

    /// <summary>The change notice for a last page (B30, R53): null when nothing changed, else the first sentence, followed
    /// by how many saved entities are no longer available when any are.</summary>
    public static string? DescribeChange(ArrangementChange? change) => change switch
    {
        null or { Changed: false } => null,
        { UnavailableCount: <= 0 } => EntitiesChanged,
        { UnavailableCount: 1 } => $"{EntitiesChanged} 1 saved entity is no longer available.",
        { UnavailableCount: var count } => $"{EntitiesChanged} {count} saved entities are no longer available."
    };

    /// <summary>How far, in graph units, a held position may be from the open record's and still count as saved (B15).</summary>
    public const double UnsavedTolerance = 0.5;

    /// <summary>
    /// Whether the layout on screen has changes no arrangement holds (B15). With an arrangement open, the held positions
    /// are compared with the record's by key, within <see cref="UnsavedTolerance"/> units, so a key held on one side only is
    /// a change; so are another focus and another direction. The viewport is not compared. With none open, any held
    /// position is unsaved.
    /// </summary>
    public bool HasUnsavedChanges(LayoutMemory memory, PublishedKey focus, string direction)
    {
        if (Open is not { } open) return memory.Held.Count > 0;
        // The explorer draws an arrangement whose direction it does not know in both directions, as it opens it.
        var saved = WorkspaceLinks.IsGraphDirection(open.Direction) ? open.Direction : "both";
        return open.Focus != focus || saved != direction || HasUnsavedPositions(memory);
    }

    /// <summary>
    /// Whether the held positions differ from the open record's (B15), ignoring the focus and direction: by key, within
    /// <see cref="UnsavedTolerance"/> units, so a key held on one side only is a change. With none open, any held position
    /// is unsaved. A restart that finds a newer version keeps the reader's positions only when these differ (R68).
    /// </summary>
    public bool HasUnsavedPositions(LayoutMemory memory)
    {
        if (Open is not { } open) return memory.Held.Count > 0;
        var keys = new HashSet<PublishedKey>();
        foreach (var position in open.Positions)
        {
            if (!memory.Held.TryGetValue(position.Key, out var held)) return true;
            var (dx, dy) = (held.X - position.X, held.Y - position.Y);
            if (Math.Sqrt(dx * dx + dy * dy) > UnsavedTolerance) return true;
            keys.Add(position.Key);
        }
        return memory.Held.Count != keys.Count;
    }

    /// <summary>Forgets the open arrangement, for example when the explorer moves to another route entry.</summary>
    public void Closed() => Open = null;

    /// <summary>Shows views the explorer already has, such as the ones opening an entity answered with. A list still on
    /// its way is dropped.</summary>
    public void ShowViews(PublishedKey focus, IReadOnlyList<ArrangementSummary> views, bool more)
    {
        CancelViews();
        (ViewsFocus, Views, MoreViews, ViewsUnknown) = (focus, views, more, false);
    }

    /// <summary>Says the views of <paramref name="focus"/> could not be loaded (R48). A list still on its way is dropped.</summary>
    public void ShowUnknownViews(PublishedKey focus)
    {
        CancelViews();
        (ViewsFocus, Views, MoreViews, ViewsUnknown) = (focus, [], false, true);
    }

    /// <summary>Forgets every view and drops a list still on its way, for a new route entry or when the page goes.</summary>
    public void ForgetViews()
    {
        CancelViews();
        (ViewsFocus, Views, MoreViews, ViewsUnknown) = (null, [], false, false);
    }

    /// <summary>
    /// Lists the views of <paramref name="focus"/> again (R43). It never opens or moves anything. The answer is dropped
    /// when a later list or <see cref="ShowViews"/> superseded it, or when <paramref name="shown"/> says the focus is no
    /// longer on screen. A failure keeps the views the focus already has, or says the views of a focus that had none known
    /// are unknown (R48), and never throws.
    /// </summary>
    /// <returns>Whether the views changed, so the page renders them.</returns>
    public async Task<bool> RefreshViews(WorkspaceClient api, PublishedKey focus, Func<PublishedKey, bool> shown)
    {
        CancelViews();
        var request = viewsRequest = new CancellationTokenSource();
        try
        {
            var page = await api.ListArrangements(focus: focus, limit: MaxViews, cancellationToken: request.Token);
            if (request != viewsRequest || !shown(focus)) return false;
            (ViewsFocus, Views, MoreViews, ViewsUnknown) = (focus, page.Items, page.NextCursor is not null, false);
            return true;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception) when (request == viewsRequest)
        {
            if (!shown(focus) || ViewsFocus == focus) return false;
            (ViewsFocus, Views, MoreViews, ViewsUnknown) = (focus, [], false, true);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            if (request == viewsRequest) viewsRequest = null;
            request.Dispose();
        }
    }

    private void CancelViews()
    {
        viewsRequest?.Cancel();
        viewsRequest = null;
    }
}

/// <summary>
/// What a save takes from the explorer at the moment it is made (B8, B9): the current frame's focus and direction, the
/// graph point at the centre of the view with the zoom, and every drawn entity's position, held ones where the reader put them.
/// </summary>
public sealed record ArrangementDraftParts(PublishedKey Focus, string Direction, ArrangementViewport View,
    IReadOnlyList<HeldPosition> Positions);
