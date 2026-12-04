using Microsoft.AspNetCore.Components;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Web.Components;
using RuntimeKnowledge.Web.Services;

namespace RuntimeKnowledge.Web.Pages;

// The explorer's view coordination (B13, B28): which views of the focus on screen the picker offers, and what choosing
// one of them, or automatic placement, does. Opening an arrangement and the late-result guards around it stay in
// GraphExplorer.razor; this part only asks for those reads.
public partial class GraphExplorer
{
    private const string ViewsUnavailable = "The saved views for this entity couldn't be loaded.";

    // B13, R48: the views an entity's entry answered with, or that they could not be loaded, which the notice says when
    // the entry falls back to automatic placement.
    private void ShowEntryViews(PublishedKey focus, ArrangementOpenPage? best)
    {
        if (best is null)
        {
            arrangements.ShowUnknownViews(focus);
            arrangementNotice = ViewsUnavailable;
            return;
        }
        var views = best.Views ?? [];
        arrangements.ShowViews(focus, views, views.Count >= ArrangementSession.MaxViews);
    }

    // R43: the picker lists the views of the focus on screen. They are listed again when the focus changes without opening
    // the entity, and when the controls change a view. Listing never opens, moves or reads the graph again, and a list that
    // fails or arrives for a focus no longer on screen changes nothing on it.
    private void ListViews(PublishedKey focus)
    {
        if (arrangements.ViewsFocus == focus) return;
        // The notice said the entry entity's views could not be loaded, which no longer describes this focus.
        if (arrangementNotice == ViewsUnavailable) arrangementNotice = null;
        ListViewsOf(focus);
    }

    private void ListViewsAgain()
    {
        if (ViewFocus is { } focus) ListViewsOf(focus);
    }

    private void ListViewsOf(PublishedKey focus)
    {
        var entered = routeEntry;
        _ = Listed();

        async Task Listed()
        {
            if (!await arrangements.RefreshViews(Api, focus, key => !disposed && routeEntry == entered && ViewFocus == key))
                return;
            // The views of the focus on screen are known now, so a notice that they couldn't be loaded is out of date.
            if (!arrangements.ViewsUnknown && arrangementNotice == ViewsUnavailable) arrangementNotice = null;
            StateHasChanged();
        }
    }

    // B28, R44, R49: choosing a view in the picker opens it as its link would (B14). Once its page one is on screen, the
    // address names it in place of the view left, as after Save as, replacing that history entry, and arriving there keeps
    // the view. Until then the address, the open view and the route entry stay as they were, so a pick that fails leaves
    // all three, and a save still running for the open view applies to it. Once the pick's page one is on screen the
    // route entry moves on (OpenArrangement), so a save still running then only says what happened (R57).
    // B15: unsaved changes are asked about first; focus then goes back to the picker, whose entry has gone (Q5).
    private async Task ChooseView(Guid id)
    {
        if (disposed || ViewFocus is null || !await ConfirmLeaving(FocusPicker, refocusOnProceed: true)) return;
        if (disposed || ViewFocus is null) return;
        await Read(new(null, ReadKind.Arrangement, id, Picked: true));
    }

    // B20, R64: the reader chose Open newer after a change was refused because the open arrangement was saved again. It
    // opens again by id, as a view picked in the picker does (R49), so a failure leaves the view, the address and the open
    // arrangement as they were. After a save conflict it does not ask about unsaved changes (B15), although it replaces
    // the reader's held positions: choosing Open newer from the conflict was already the reader's answer to that
    // question. After a refused rename, delete or default marking it asks first, and Cancel puts focus back on Open newer.
    private async Task OpenNewer(ArrangementControls.NewerVersion newer)
    {
        if (disposed || ViewFocus is null) return;
        if (newer.AskFirst && !await ConfirmLeaving(() => arrangementControls?.FocusOpenNewerAsync() ?? Task.CompletedTask)) return;
        if (disposed || ViewFocus is null) return;
        await Read(new(null, ReadKind.Arrangement, newer.Id, Picked: true));
    }

    // Automatic placement (B13, R42), from the view picker: the reader leaves the open arrangement for the focus drawn
    // afresh. It forgets the arrangement and the held positions, names the graph in the address, and does not ask for the
    // best view again. Unsaved changes are asked about first (B15).
    private async Task StartAutomatic()
    {
        // Without a graph (B24) the picker offers no automatic placement: the focus is not available to draw.
        if (disposed || frame is null || !await ConfirmLeaving(FocusPicker, refocusOnProceed: true)) return;
        if (disposed || frame is not { } current) return;
        NewViewEntry();
        arrangements.Closed();
        arrangements.ForgetChanges();
        memory.Replace([]);
        ReplaceWithGraphAddress();
        await Read(new(new GraphQuery(current.Focus, current.View.Direction), ReadKind.First));
    }

    // Leaving one view for another moves the route entry on, which drops a views list still running for the focus. That
    // list may be the one a save asked for, and the focus does not change, so it is asked for again (R43).
    private void NewViewEntry()
    {
        routeEntry++;
        if (arrangements.ListingViews) ListViewsAgain();
    }

    // B7, Q5: Reset layout makes no entity held and draws the focus on screen afresh, at its direction, by automatic
    // placement. Unlike automatic placement from the picker it changes only the screen: an open arrangement stays open,
    // the address stays, and no arrangement route is called. Focus moves to Undo reset, which the reset brings. Unsaved
    // changes are asked about first (B15), and Cancel puts focus back on Reset layout.
    private ElementReference resetButton, undoButton;
    // true: Undo reset takes focus after the next render; false: Reset layout does.
    private bool? focusAfterReset;
    // Counts resets and undos. A save records the count when it captures the screen, and re-holds what it captured only if
    // no reset or undo came since: the reset wins on screen, but the saved record and version are always applied.
    private long layoutChanges, capturedLayoutChanges;

    private async Task ResetLayout()
    {
        if (disposed || frame is null || memory.Held.Count == 0 || !await ConfirmLeaving(() => FocusOn(resetButton))) return;
        if (disposed || frame is not { } current || memory.Held.Count == 0) return;
        layoutChanges++;
        memory.Reset();
        moveStatus = "Layout reset";
        focusAfterReset = true;
        await Read(new(new GraphQuery(current.Focus, current.View.Direction), ReadKind.First));
    }

    // B7: brings back the held positions from before the reset, as the reader had them (B6). Follow and direction change
    // leave the undo available: it restores the held map and redraws the focus on screen with it.
    private Task UndoResetLayout()
    {
        if (disposed || frame is not { } current || !memory.CanUndoReset) return Task.CompletedTask;
        layoutChanges++;
        memory.UndoReset();
        moveStatus = "Layout restored";
        focusAfterReset = false;
        return Read(new(new GraphQuery(current.Focus, current.View.Direction), ReadKind.First));
    }
}
