using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.JSInterop;
using RuntimeKnowledge.Web.Components;
using RuntimeKnowledge.Web.Services;

namespace RuntimeKnowledge.Web.Pages;

// B15, R60: unsaved changes. The explorer says when the layout on screen differs from the open arrangement, or holds
// positions no arrangement holds, and every route that would replace that layout passes one gate first: a view chosen in
// the picker or tried again, automatic placement, Reset layout, and leaving the explorer, in the app or by unloading the
// page. Follow, direction changes and Undo reset keep the held positions, so they are not asked about, and nor are the
// explorer's own address replacements.
public partial class GraphExplorer
{
    private UnsavedChangesDialog? unsavedDialog;
    private ArrangementControls? arrangementControls;
    private IDisposable? locationGuard;
    // What the page script was last told, so it is told only when that changes, and released on dispose.
    private bool unloadGuarded;
    private bool askingToLeave;
    // Addresses the explorer navigates to itself (ReplaceAddress, or a leave already confirmed), so the location-changing
    // handler lets them through without asking.
    private readonly HashSet<string> ownNavigations = [];

    // An arrangement being opened afresh (by link, or picked) replaces the held positions with its own once its page one
    // arrives (B14), so until then nothing is said to be unsaved, announced or guarded; the reader was already asked
    // before a pick. Without a drawn graph (B24) the open arrangement's direction stands in, normalised as opening it
    // does, so an unknown one is not a change.
    private bool Unsaved => !OpeningAfresh && (ViewFocus is { } focus
        ? arrangements.HasUnsavedChanges(memory, focus, frame?.View.Direction ?? SavedDirection)
        : arrangements.Open is null && memory.Held.Count > 0);

    private bool OpeningAfresh => lifecycle.Pending is { Kind: ReadKind.Arrangement, KeepHeld: false } && !lifecycle.OpenedByCurrent;

    private string SavedDirection =>
        arrangements.Open?.Direction is { } saved && WorkspaceLinks.IsGraphDirection(saved) ? saved : "both";

    private void GuardLocations() => locationGuard = Navigation.RegisterLocationChangingHandler(LocationChanging);

    // Navigates to an address of the explorer's own choosing, which the location-changing handler lets through.
    private void NavigateOwn(string address, NavigationOptions options)
    {
        ownNavigations.Add(Navigation.ToAbsoluteUri(address).AbsoluteUri);
        Navigation.NavigateTo(address, options);
    }

    // The gate. True when nothing would be lost, or once the reader discarded the changes or saved them; false when they
    // cancelled, or the save failed, was refused or was cancelled, and the caller then changes nothing. Q5: once the
    // reader has been asked, focus goes to returnFocus whenever the explorer stays, and also when it goes on if
    // refocusOnProceed says the control that asked is still there to take it (the picker's summary, whose entry has gone).
    // By then the dialog has closed, so the page behind it is no longer inert and focus never falls to the page body.
    // A save refused for a newer version leaves the controls' conflict dialog open instead, which then has focus (B20).
    private async Task<bool> ConfirmLeaving(Func<Task>? returnFocus, bool refocusOnProceed = false)
    {
        var asked = askingToLeave is false && unsavedDialog is not null && !disposed && Unsaved;
        var proceed = await AskToLeave();
        if (asked && !disposed && returnFocus is not null && (!proceed || refocusOnProceed) && arrangementControls?.Asking != true)
            await returnFocus();
        return proceed;
    }

    private async Task<bool> AskToLeave()
    {
        if (disposed) return false;
        if (!Unsaved) return true;
        if (askingToLeave || unsavedDialog is null) return false;
        askingToLeave = true;
        try
        {
            var controls = arrangementControls;
            var choice = await unsavedDialog.AskAsync(arrangements.Open?.Name, controls?.CanSaveOpen == true,
                controls?.CanSaveNew == true);
            if (disposed) return false;
            switch (choice)
            {
                case UnsavedChangesDialog.LeaveChoice.Discard:
                    return true;
                case UnsavedChangesDialog.LeaveChoice.Save or UnsavedChangesDialog.LeaveChoice.SaveAs when controls is not null:
                    return await controls.SaveBeforeLeavingAsync(choice == UnsavedChangesDialog.LeaveChoice.SaveAs) && !disposed;
                default:
                    return false;
            }
        }
        finally
        {
            askingToLeave = false;
        }
    }

    // Leaving the explorer within the app: a link, Back to search, the arrangements list, or the browser's Back and
    // Forward. The navigation is stopped while the reader is asked, and made again once they let it go on. The handler
    // does not await the question instead: Save and Save as name the saved arrangement in the address (ReplaceAddress)
    // while the question is open, and Blazor cancels a pending navigation when another starts, so an awaited Back or
    // Forward would be lost on exactly the paths that keep the reader's work. Made again, Back and Forward add a history
    // entry rather than moving through history, which is as far as the browser lets the page go.
    private ValueTask LocationChanging(LocationChangingContext context)
    {
        var target = Navigation.ToAbsoluteUri(context.TargetLocation).AbsoluteUri;
        if (ownNavigations.Remove(target) || disposed || !Unsaved) return ValueTask.CompletedTask;
        context.PreventNavigation();
        var state = context.HistoryEntryState;
        _ = InvokeAsync(() => LeaveTo(target, state));
        return ValueTask.CompletedTask;
    }

    private async Task LeaveTo(string target, string? state)
    {
        if (!await ConfirmLeaving(null)) return;
        // The changes were saved or discarded, so leaving the page no longer asks either.
        await GuardUnload(false);
        NavigateOwn(target, new NavigationOptions { HistoryEntryState = state });
    }

    // B15: the browser asks before the page unloads only while there are unsaved changes.
    private async Task GuardUnload(bool on)
    {
        if (unloadGuarded == on) return;
        unloadGuarded = on;
        try { await JS.InvokeVoidAsync("graphExplorer.guardUnload", on); }
        catch (Exception problem) when (problem is JSException or JSDisconnectedException or TaskCanceledException) { }
    }

    private async Task ReleaseLeavingGuards()
    {
        locationGuard?.Dispose();
        locationGuard = null;
        await GuardUnload(false);
    }

    // R57: trying a failed read again. Trying a picked view again replaces the view on screen, so it asks first.
    private async Task RetryRead(GraphRead attempted)
    {
        if (attempted.Picked && !await ConfirmLeaving(null)) return;
        if (disposed || failed != attempted) return;
        await Read(attempted with { KeepHeld = true });
    }

    private static async Task FocusOn(ElementReference element)
    {
        try { await element.FocusAsync(); }
        catch (Exception problem) when (problem is JSException or InvalidOperationException) { }
    }
}
