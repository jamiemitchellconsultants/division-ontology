using System.Net;
using Microsoft.AspNetCore.Components;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Web.Services;

namespace RuntimeKnowledge.Web.Components;

// B20: changes refused because the arrangement was saved again since this page opened it, by someone else or by the
// reader in another window. A refused save says so in the SaveConflict dialog and offers Save as, Open newer and Replace
// after a confirmation. A refused rename, delete or default marking says so and reads the arrangement again.
public partial class ArrangementControls
{
    // The arrangement whose save was refused, as this page held it, while the conflict dialog is open.
    private ArrangementRecord? conflicted;
    private bool confirmingReplace, focusConflict;
    // A Replace is being sent from the conflict dialog.
    private bool replacing;
    private SaveConflict? conflictDialog;

    private ElementReference ConflictElement => conflictDialog?.Element ?? default;

    // A save was refused for a newer version. A save the explorer asked for before it replaces the view or leaves (B15) has
    // failed, so the explorer stays where it is; the conflict dialog then has focus, not the control the explorer asked
    // from. A refusal for a route entry that has gone, or for a Replace whose dialog was closed while it ran, only says
    // what happened.
    private async Task Conflicted(ArrangementRecord open, long started)
    {
        if (disposed)
        {
            AbandonLeaving();
            return;
        }
        if (prompt == Prompt.Conflict)
        {
            // Replace was refused too: it was saved again after Replace read it.
            confirmingReplace = false;
            dialogStatus = $"“{open.Name}” was saved again while you were replacing it.";
            focusConflict = true;
        }
        else if (!Current(started) || replacing)
        {
            if (prompt != Prompt.None) await ClosePrompt();
            status = $"Could not save “{open.Name}”. It has changed since you opened it.";
        }
        else
        {
            if (prompt != Prompt.None) await ClosePrompt();
            Show(Prompt.Conflict);
            conflicted = open;
        }
        // Settled once the dialog is on its way, so the explorer sees it and leaves focus to it.
        AbandonLeaving();
    }

    private void AbandonLeaving()
    {
        if (leaving is not { } asked) return;
        leaving = null;
        asked.TrySetResult(false);
    }

    // Save as keeps the reader's layout as a new arrangement, in the usual name dialog (B8).
    private async Task ConflictSaveAs()
    {
        if (busy || prompt != Prompt.Conflict) return;
        await ClosePrompt();
        Ask(Prompt.SaveAs);
    }

    // Open newer opens the arrangement again by id, as it is saved now. Its positions replace the reader's unsaved ones
    // without the unsaved-changes question (B15): choosing Open newer here is already the reader's answer to it. Focus goes
    // back to Save once it has opened (Q5).
    private async Task OpenNewer()
    {
        if (busy || prompt != Prompt.Conflict || conflicted is not { } refused) return;
        busy = true;
        try
        {
            await ClosePrompt();
            await OnOpenNewer.InvokeAsync(refused.Id);
        }
        finally
        {
            busy = false;
        }
    }

    // Replace saves over what someone else saved, so it is confirmed first. The confirmation's own Cancel takes focus,
    // since the Replace button that had it has gone (Q5).
    private void AskReplace()
    {
        if (busy || prompt != Prompt.Conflict || confirmingReplace) return;
        confirmingReplace = true;
        dialogStatus = null;
        focusConflict = true;
    }

    // Once confirmed, the arrangement is read for its current version, and the layout on screen now is saved with it. A
    // newer default saved with another focus warns first, as Save does (B18). Refused again, the conflict is shown again.
    private async Task ConfirmReplace()
    {
        if (busy || prompt != Prompt.Conflict || !confirmingReplace || conflicted is not { } refused) return;
        busy = true;
        replacing = true;
        dialogStatus = null;
        var started = Entry;
        try
        {
            // Only the arrangement still open is replaced, so another view's layout is never saved into it.
            if (Open?.Id != refused.Id)
            {
                await ClosePrompt();
                status = $"“{refused.Name}” is no longer open, so it was not replaced.";
                return;
            }
            var parts = await Capture();
            if (parts is null)
            {
                Tell(Unavailable);
                return;
            }
            var newer = await Api.GetArrangement(refused.Id);
            if (newer.IsDefault && parts.Focus != newer.Focus && Current(started) && prompt == Prompt.Conflict)
            {
                await ClosePrompt();
                refocusing = new Refocusing(newer, parts, started);
                Show(Prompt.Refocus);
                return;
            }
            await Put(newer, parts, started);
        }
        catch (WorkspaceApiException problem) when (problem.Status == HttpStatusCode.Forbidden)
        {
            await Refuse();
        }
        catch (WorkspaceApiException problem) when (problem.Status == HttpStatusCode.NotFound)
        {
            confirmingReplace = false;
            focusConflict = true;
            Tell($"“{refused.Name}” no longer exists, so there is nothing to replace. Use Save as to keep your layout.");
        }
        catch (WorkspaceApiException problem)
        {
            Tell($"Could not replace “{refused.Name}”. {problem.Message}");
        }
        finally
        {
            busy = false;
            replacing = false;
            SettleLeaving();
        }
    }

    // A rename, delete or default marking is sent with the version this page opened, so it is refused when the
    // arrangement was saved since, and nothing changes. The arrangement is read again so the explorer names it as it is
    // now and knows whether it is the default; its version stays the one opened, as after R35's read, so a save over the
    // newer version is still refused. The way on is to open the newer version from the view picker and try again. A
    // dialog that asked closes, and focus goes back to the button that opened it (Q5). True when the read found it gone.
    private async Task<bool> RefusedAsStale(ArrangementRecord open, string notDone, long started)
    {
        string? name = open.Name;
        try
        {
            var current = await Api.GetArrangement(open.Id);
            name = current.Name;
            if (Current(started) && (current.Name != open.Name || current.IsDefault != open.IsDefault))
                await OnChanged.InvokeAsync(open with { Name = current.Name, IsDefault = current.IsDefault });
        }
        catch (WorkspaceApiException problem) when (problem.Status == HttpStatusCode.NotFound)
        {
            name = null;
        }
        catch (WorkspaceApiException)
        {
            // The refusal is still said, under the name this page holds.
        }
        if (disposed) return name is null;
        if (prompt != Prompt.None) await ClosePrompt();
        status = name is null
            ? $"“{open.Name}” no longer exists."
            : $"“{name}” has changed since you opened it, so it was not {notDone}. Choose it in the view picker to open the newer version, then try again.";
        return name is null;
    }
}
