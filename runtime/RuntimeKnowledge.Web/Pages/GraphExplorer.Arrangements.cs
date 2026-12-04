using Microsoft.AspNetCore.Components;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Web.Services;

namespace RuntimeKnowledge.Web.Pages;

// The explorer's arrangements (B8-B14, B24, B30): opening one page by page or by an entity's best view, what the
// controls' saves, renames and deletes do to the page, and the address that names the view on screen. The late-result
// guards that decide which read owns the view stay with Read in GraphExplorer.razor.
public partial class GraphExplorer
{
    // The exploration an opened arrangement started, and the saved view it opens on (B14). A later exploration, after a
    // direction change for example, is not the arrangement any more.
    private long arrangementGeneration = -1;
    private ArrangementViewport? arrangementView;
    // Whether every page of the arrangement's exploration has merged. Paging cut short or made stale leaves it false.
    private bool arrangementPaged;

    // The request whose arrangement's page one is on screen: a later page that is gone then finds the view kept (R24, R49).
    private long openedRequest = -1;

    // R24: said politely when an arrangement open here was deleted elsewhere and the view was kept. B13: also says when the
    // entity's views could not be loaded, so it opened on automatic placement.
    private string? arrangementNotice;
    private const string DeletedKept = "This arrangement was deleted. Your view is kept.";

    // The address Save as or Delete put the view in, while it is still the address (ReplaceAddress).
    private string? replacedAddress;

    // The focus whose views the picker offers and whose graph the address names: the frame's, or an unavailable focus's.
    private PublishedKey? ViewFocus => frame?.Focus ?? arrangements.UnavailableFocus;

    // The open arrangement's exploration whose later pages have not all merged: a stale page or a failed one cut it short.
    private bool ArrangementUnfinished => frame is not null && frame.View.Generation == arrangementGeneration && !arrangementPaged;

    // B8, B9: a save records the current frame's focus and direction, the centred view and every drawn entity where it
    // is now: the renderer's position, or the reader's held one, which wins.
    private async Task<ArrangementDraftParts?> CaptureArrangement()
    {
        if (frame is not { } before || diagram is null || diagramFailed) return null;
        var view = await diagram.CaptureViewAsync();
        var drawn = await diagram.ModelPositionsAsync();
        if (view is null || drawn is null || frame is not { } current || current.View != before.View) return null;
        var positions = drawn.Select(node => memory.Held.TryGetValue(node.Key, out var held)
            ? new HeldPosition(node.Key, held.X, held.Y)
            : new HeldPosition(node.Key, node.Value.X, node.Value.Y)).ToList();
        capturedRevision = memory.Revision;
        return new ArrangementDraftParts(current.Focus, current.View.Direction, view, positions);
    }

    // The layout memory's revision when the last save captured the screen. Moves, resets and undos all move it on.
    private long capturedRevision = -1;

    // B8: the saved arrangement is the open one, and every entity it holds is held. The view stays as it is. R63: a save
    // defines the view, so what it left out (a held entity not drawn, such as one no longer available or hidden by a
    // direction change) is no longer held either, and nothing is left unsaved (B15). R69: that holds only while the
    // layout is still the one captured. A move, reset or undo made while the save was on its way wins on screen and stays
    // unsaved; the saved record and its version are applied either way.
    private void ArrangementSaved(ArrangementRecord record)
    {
        if (disposed) return;
        arrangements.Opened(record);
        // What was saved is what is on screen now, so it has not changed since.
        arrangements.ForgetChanges();
        memory.ForgetUndo();
        if (memory.Revision == capturedRevision)
            memory.Replace(record.Positions.Select(position => (position.Key, new HeldPoint(position.X, position.Y))));
        // R19: the address names the arrangement that is open now, so a refresh or a copied address opens it, not the
        // graph or arrangement the reader started from. The route entry is the new address already, so arriving there
        // keeps this view, its held positions and the open record instead of opening the arrangement again.
        if (Id != record.Id) ReplaceAddress(("", record.Id, null, null, null), $"graph/arrangement/{record.Id:D}");
        ListViewsAgain();
    }

    // A rename (B10) or a default marked or cleared (B18) changes the open record but not the view.
    private void ArrangementChanged(ArrangementRecord record)
    {
        if (disposed) return;
        arrangements.Opened(record);
        ListViewsAgain();
    }

    // B10: after a delete the graph stays as it is, and no arrangement is open. The address names the graph on screen
    // instead of the deleted arrangement, so a refresh shows that graph rather than "no longer exists". As with Save as, the
    // route entry is the new address already, so arriving there keeps this view.
    private void ArrangementDeleted()
    {
        if (disposed) return;
        arrangements.Closed();
        arrangements.ForgetChanges();
        ReplaceWithGraphAddress();
        ListViewsAgain();
    }

    // Names the graph on screen, at its focus and direction, in the address in place of an arrangement that is gone.
    // Without a graph on screen (B24) the address stays as it was: the unavailable focus's graph would not load.
    private void ReplaceWithGraphAddress()
    {
        if (frame is not { } current || !WorkspaceLinks.CanGraph(current.Focus)) return;
        var direction = current.View.Direction;
        ReplaceAddress((WorkspaceLinks.Encode(current.Focus), null, direction, null, null),
            $"{WorkspaceLinks.Graph(current.Focus)}?direction={direction}");
    }

    // B22: what the open arrangement's exploration has drawn that the record does not hold, while the session marks new
    // entities (from a changed last page until the reader dismisses the marks, saves, follows or leaves the saved view).
    // The saved entities arrive with the arrangement's pages, so everything else was placed by expansion. Computed again
    // only when the exploration grows or the open record changes.
    private static readonly IReadOnlySet<PublishedKey> NoMarks = new HashSet<PublishedKey>();
    private (GraphExploration View, long Revision, ArrangementRecord Record, IReadOnlySet<PublishedKey> Keys)? newMarks;

    private IReadOnlySet<PublishedKey> NewToArrangement
    {
        get
        {
            if (!arrangements.MarkingNew || frame is not { } current || current.View.Generation != arrangementGeneration ||
                arrangements.Open is not { } open)
                return NoMarks;
            if (newMarks is { } cached && cached.View == current.View && cached.Revision == current.View.Revision &&
                ReferenceEquals(cached.Record, open))
                return cached.Keys;
            var held = open.Positions.Select(position => position.Key).ToHashSet();
            var keys = current.View.Nodes.Keys.Where(key => !held.Contains(key)).ToHashSet();
            newMarks = (current.View, current.View.Revision, open, keys);
            return keys;
        }
    }

    // B22, Q5: the Dismiss marks button goes with the marks, so focus moves to Inspect focus on the same toolbar.
    private bool focusAfterDismiss;

    private void DismissNewMarks()
    {
        arrangements.DismissNewMarks();
        focusAfterDismiss = true;
    }

    // Q5: where focus goes when the control that had it has gone and nothing else on the page takes it.
    private bool focusPicker;
    private Task FocusPicker() => viewPicker?.FocusSummaryAsync() ?? Task.CompletedTask;

    // Puts the view on screen in the address without opening it again: the route entry is the new address already. Until
    // the address changes again, any parameters the page is given describe that address, even when they arrive in parts
    // (a changed query value can be supplied before the router supplies the new route's values), so none of them restarts
    // the view.
    // The hop limit is the reader's, not the view's, so every address the explorer names keeps it.
    private void ReplaceAddress((string, Guid?, string?, string?, string?) route, string address)
    {
        var (key, arrangement, direction, action, id) = route;
        if (HopsText is { } text) address += $"{(address.Contains('?') ? '&' : '?')}hops={text}";
        ReplaceRoute((key, arrangement, direction, action, id, HopsText), address);
    }

    private void ReplaceRoute((string, Guid?, string?, string?, string?, string?) route, string address)
    {
        if (disposed) return;
        entry = route;
        replacedAddress = Navigation.ToAbsoluteUri(address).AbsoluteUri;
        // The view on screen stays, so nothing is lost and leaving is not asked about (B15).
        NavigateOwn(address, new NavigationOptions { ReplaceHistoryEntry = true });
    }

    // A read that opens an arrangement: by its link or a restart, or an entity's entry that may choose one.
    private static bool OpensArrangement(GraphRead? read) => read is { Kind: ReadKind.Arrangement } or { BestView: true };

    // A pick that never opened stopped the open arrangement's later pages, if they were still loading (Read cancels the
    // read before it). The arrangement stays open, so Reload finishes opening it before it can be saved (B9). Its results
    // did not change, so the status says the view is kept and how to finish it, not that the results changed (R57).
    private void KeepUnfinishedArrangement()
    {
        if (!ArrangementUnfinished || frame!.View.OutOfDate) return;
        MarkStale();
        interruptedGeneration = frame.View.Generation;
    }

    // The exploration a failed pick cut short (KeepUnfinishedArrangement); a Reload starts another and leaves it behind.
    private long interruptedGeneration = -1;
    private const string PickInterrupted = "Your current view is kept. Reload to finish loading it.";

    // R57: what a failed read offers to retry. A failed pick tries that view again, by name, so it is never confused with
    // Reload, which finishes the view still on screen.
    private string RetryLabel(GraphRead attempted) => attempted.Picked ? $"Try opening {PickedName(attempted)} again" : "Retry";

    private string FailedReadMessage(GraphRead attempted) => attempted switch
    {
        { Picked: true } => $"Could not open {PickedName(attempted)}.",
        { Query: { } query } => $"Could not load the graph for {Name(query.Focus)}.",
        _ => "Could not load the arrangement."
    };

    private string PickedName(GraphRead attempted) =>
        arrangements.Views.FirstOrDefault(view => view.Id == attempted.Arrangement) is { } picked ? $"“{picked.Name}”" : "that view";

    // B13, R42: an entity's route entry asks for its best view and its first traversal together. A chosen arrangement opens
    // from the page one that came with the answer, and the traversal is discarded unread, however late it arrives. With no
    // view chosen, or when views could not be loaded, the traversal is drawn as it always was. Either way the address
    // still names the entity the reader asked for, and the picker shows which view is open.
    private async Task OpenBestView(GraphRead read, long id, CancellationToken token)
    {
        var query = read.Query!;
        using var traversalRequest = CancellationTokenSource.CreateLinkedTokenSource(token);
        var traversal = Api.Traverse(query.ToRequest(), traversalRequest.Token);
        var drawTraversal = false;
        try
        {
            ArrangementOpenPage? best = null;
            try
            {
                best = await Api.OpenForEntity(query.Focus, token);
            }
            catch (WorkspaceApiException) when (id == requestId)
            {
                // Any failure but a later read's cancellation falls back to automatic placement.
            }
            if (id != requestId) return;
            ShowEntryViews(query.Focus, best);
            if (best is { Chosen: { } chosen })
            {
                traversalRequest.Cancel();
                await OpenArrangement(chosen, read.KeepHeld, id, token, best);
                return;
            }
            drawTraversal = true;
            var page = await traversal;
            if (id != requestId) return;
            ApplyPage(read, page);
        }
        finally
        {
            if (!drawTraversal)
            {
                traversalRequest.Cancel();
                // Observed, so a discarded traversal's failure or cancellation is never reported as unobserved.
                _ = traversal.ContinueWith(static discarded => _ = discarded.Exception, TaskScheduler.Default);
            }
        }
    }

    // Opens an arrangement (B14): page one replaces the held positions, starts an exploration at the saved focus and
    // direction and draws it on the saved view; each later page merges into it. Automatic expansion starts after the last.
    // An entity's entry passes the page one its best view came with (`first`) rather than asking for it again.
    // A view picked in the picker is named in the address once its page one is on screen (R44, R49).
    private async Task OpenArrangement(Guid arrangementId, bool keepHeld, long id, CancellationToken token,
        ArrangementOpenPage? first = null, bool picked = false)
    {
        var page = first ?? await Api.OpenArrangement(arrangementId, null, token);
        if (id != requestId) return;
        // R57: the picked view replaces the one on screen only now, so only now does a save of the view left stop applying.
        if (picked) NewViewEntry();
        if (page.FocusUnavailable)
        {
            ShowUnavailableFocus(page, keepHeld, picked);
            openedRequest = id;
            if (picked) ReplaceAddress(("", arrangementId, null, null, null), $"graph/arrangement/{arrangementId:D}");
            return;
        }
        var view = ApplyArrangement(page, keepHeld, entry: first is not null, picked);
        openedRequest = id;
        if (picked) ReplaceAddress(("", arrangementId, null, null, null), $"graph/arrangement/{arrangementId:D}");
        for (var cursor = page.NextCursor; cursor is not null; cursor = page.NextCursor)
        {
            StateHasChanged();
            try
            {
                page = await Api.OpenArrangement(arrangementId, cursor, token);
            }
            catch (WorkspaceApiException problem) when (problem.Code is "staleCursor" or "invalidCursor")
            {
                // The arrangement or the snapshot changed between pages: Reload opens it again from page one.
                if (id == requestId) MarkStale();
                return;
            }
            if (id != requestId) return;
            if (view.MergeSaved(page) == MergeResult.SnapshotChanged)
            {
                MarkStale();
                return;
            }
        }
        arrangementPaged = true;
        // R53: the notice describes the saved view, so it is said only while that view is on screen; a Follow or Back that
        // let these pages keep loading has already cleared it.
        if (frame?.View == view && frame.Focus == view.Entry && history.Count == 0) arrangements.SayChanges(page.Change);
        _ = scheduler.Start(view, frame?.View == view ? frame.Focus : view.Entry, hops);
    }

    // B24: the arrangement's focus is no longer available, so page one has nothing to draw. The arrangement is open, so
    // its controls offer what needs no graph (Delete, for whoever may change it), and the picker lists the views of its
    // focus. Whatever graph was on screen goes, with its explorer history, as when a link names an arrangement that is gone
    // (B12). The held positions become the record's, as any open makes them, so the open arrangement and the held
    // positions agree; a restart keeps the reader's moves (R16, R68).
    private void ShowUnavailableFocus(ArrangementOpenPage page, bool keepHeld, bool picked)
    {
        var record = page.Arrangement ?? throw new WorkspaceApiException(System.Net.HttpStatusCode.BadGateway,
            detail: "The arrangement's first page did not describe the arrangement.");
        var again = OpensAgain(record, keepHeld);
        var opened = HoldSavedPositions(record, keepHeld);
        // Q5: the graph and the toolbar control that had focus (Reload, say) go, so focus moves to the picker.
        focusPicker = frame is not null;
        arrangements.Opened(opened);
        arrangementNotice = null;
        arrangements.ForgetChanges();
        scheduler.Cancel();
        frame = null;
        history.Clear();
        moveStatus = null;
        diagramAvailable = false;
        diagramFailed = false;
        // Nothing is drawn, so the frame closes without saying a graph was restored.
        maximised = false;
        frameStatus = null;
        arrangements.FocusUnavailable(record.Focus);
        if (picked || again) ListViewsAgain();
        else ListViews(record.Focus);
    }

    // A restart (keepHeld: Reload, a save's refresh, Retry or a new snapshot) of the arrangement already open.
    private bool OpensAgain(ArrangementRecord record, bool keepHeld) => keepHeld && arrangements.Open?.Id == record.Id;

    // Opening replaces any held positions (B14), and returns the record that is open now. A restart of the same saved
    // version keeps what the reader has moved since, because those positions started as this record's (R16). R68: a
    // restart that finds a newer version (saved or renamed elsewhere meanwhile) keeps them too while the layout has
    // unsaved changes, without asking: the version opened stays the one a save is checked against, so the reader's next
    // Save meets the conflict and its choices (B20). Only the newer name and default flag are taken, as after a refused
    // rename. With nothing unsaved the newer version opens as any open does.
    private ArrangementRecord HoldSavedPositions(ArrangementRecord record, bool keepHeld)
    {
        if (OpensAgain(record, keepHeld) && arrangements.Open is { } open)
        {
            if (open.Version == record.Version) return record;
            if (Unsaved) return open with { Name = record.Name, IsDefault = record.IsDefault };
        }
        memory.Replace(record.Positions.Select(position => (position.Key, new HeldPoint(position.X, position.Y))));
        return record;
    }

    private GraphExploration ApplyArrangement(ArrangementOpenPage page, bool keepHeld, bool entry, bool picked = false)
    {
        var record = page.Arrangement ?? throw new WorkspaceApiException(System.Net.HttpStatusCode.BadGateway,
            detail: "The arrangement's first page did not describe the arrangement.");
        var again = OpensAgain(record, keepHeld);
        arrangements.Opened(HoldSavedPositions(record, keepHeld));
        arrangementNotice = null;
        arrangements.ForgetChanges();
        arrangements.ForgetUnavailableFocus();
        scheduler.Cancel();
        var direction = WorkspaceLinks.IsGraphDirection(record.Direction) ? record.Direction : "both";
        var view = new GraphExploration(record.Focus, direction, ++generation);
        view.MergeSaved(page);
        // Page one leads with the focus only when the focus is still available. A page one without it that does not say
        // its focus is unavailable (B24) still draws the other saved entities, and expansion grows from them.
        if (!view.Nodes.ContainsKey(record.Focus)) view.MarkFailed(record.Focus);
        diagramFailed = false;
        arrangementGeneration = view.Generation;
        arrangementView = record.Viewport;
        arrangementPaged = false;
        frame = entry ? EntryFrame(view, record.Focus) : new(view, record.Focus, WorkspaceLinks.GraphNodeId(record.Focus));
        // R43: a view picked at the same focus still lists the views again, as opening one by link does. So does opening
        // the open view again: the open marked it seen, so a shared view listed as new or changed no longer is (B29).
        if (picked || again) ListViewsAgain();
        else ListViews(record.Focus);
        return view;
    }
}
