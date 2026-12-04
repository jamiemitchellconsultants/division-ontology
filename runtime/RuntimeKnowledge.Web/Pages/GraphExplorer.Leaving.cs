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

    private bool Unsaved => ViewFocus is { } focus
        ? arrangements.HasUnsavedChanges(memory, focus, frame?.View.Direction ?? arrangements.Open?.Direction ?? "both")
        : arrangements.Open is null && memory.Held.Count > 0;

    private void GuardLocations() => locationGuard = Navigation.RegisterLocationChangingHandler(LocationChanging);

    // Navigates to an address of the explorer's own choosing, which the location-changing handler lets through.
    private void NavigateOwn(string address, NavigationOptions options)
    {
        ownNavigations.Add(Navigation.ToAbsoluteUri(address).AbsoluteUri);
        Navigation.NavigateTo(address, options);
    }

    // The gate. True when nothing would be lost, or once the reader discarded the changes or saved them; false when they
    // cancelled, or the save failed or was cancelled, and the caller then changes nothing. Cancel and Escape put focus
    // back on the control that asked (Q5), through returnFocus when that control is gone or moved.
    private async Task<bool> ConfirmLeaving(Func<Task>? returnFocus)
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
                    if (returnFocus is not null) await returnFocus();
                    return false;
            }
        }
        finally
        {
            askingToLeave = false;
        }
    }

    // Leaving the explorer within the app: a link, Back to search, the arrangements list, or the browser's Back and
    // Forward. The navigation is stopped while the reader is asked, and made again once they let it go on.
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
