using RuntimeKnowledge.Contracts;

namespace RuntimeKnowledge.Web.Pages;

public partial class GraphExplorer
{
    private readonly ViewLifecycle lifecycle = new();

    // The late-result guards (#348): which read owns the view, so a result arriving after a later read started is dropped,
    // and which exploration is the open arrangement's, so its saved view, later pages and unfinished state apply to it
    // alone. Everything that decides whether a result is late asks here.
    private sealed class ViewLifecycle
    {
        private CancellationTokenSource? request;
        private long requestId;
        // The read whose arrangement's page one is on screen: a later page that is gone then finds the view kept (R24, R49).
        private long openedRequest = -1;
        // The exploration an opened arrangement started, and the saved view it opens on (B14). A later exploration, after
        // a direction change for example, is not the arrangement any more.
        private long arrangementGeneration = -1;
        private ArrangementViewport? arrangementView;
        // The exploration a failed read cut short (KeepUnfinishedArrangement); a Reload starts another and leaves it behind.
        private long interruptedGeneration = -1;

        // The read in progress, if any.
        public GraphRead? Pending { get; private set; }

        // Whether every page of the arrangement's exploration has merged. Paging cut short or made stale leaves it false.
        public bool ArrangementPaged { get; private set; }

        // Starts a read that owns the view until another starts: any earlier read is cancelled and its results are late.
        public long Start(GraphRead read, CancellationTokenSource cancellation)
        {
            Cancel();
            request = cancellation;
            Pending = read;
            return requestId;
        }

        public bool IsCurrent(long id) => id == requestId;

        // The read is over. Only the current one clears what is pending: a late one finishing changes nothing.
        public void Finish(long id)
        {
            if (!IsCurrent(id)) return;
            Pending = null;
            request = null;
        }

        // No read owns the view any more; whatever is still on its way is late.
        public void Cancel()
        {
            requestId++;
            request?.Cancel();
            request = null;
            Pending = null;
        }

        public void Opened(long id) => openedRequest = id;
        public bool OpenedBy(long id) => openedRequest == id;
        public bool OpenedByCurrent => openedRequest == requestId;

        public void ArrangementStarted(long generation, ArrangementViewport? view)
        {
            arrangementGeneration = generation;
            arrangementView = view;
            ArrangementPaged = false;
        }

        public void ArrangementPagesMerged() => ArrangementPaged = true;

        public bool IsArrangement(long generation) => generation == arrangementGeneration;

        // The saved view an exploration opens on: the arrangement's own, and none for any other exploration.
        public ArrangementViewport? SavedView(long generation) => IsArrangement(generation) ? arrangementView : null;

        public void Interrupted(long generation) => interruptedGeneration = generation;
        public bool WasInterrupted(long generation) => generation == interruptedGeneration;
    }
}
