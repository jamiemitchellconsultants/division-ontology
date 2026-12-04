using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using RuntimeKnowledge.Web.Services;

namespace RuntimeKnowledge.Tests;

internal static class GraphTestContext
{
    public static BunitJSModuleInterop SetupDiagram(BunitContext context) =>
        context.JSInterop.SetupModule(GraphDiagramModule.Path(0))
            .SetupModule(invocation => invocation.Identifier == "mount");

    public static void SetupUnavailableDiagram(BunitContext context) =>
        context.Services.AddSingleton<IJSRuntime>(new UnavailableDiagramRuntime(context.JSInterop.JSRuntime));

    private sealed class UnavailableDiagramRuntime(IJSRuntime inner) : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) =>
            InvokeAsync<T>(identifier, CancellationToken.None, args);

        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            identifier == "import" && args is [string path] && path == GraphDiagramModule.Path(0)
                ? ValueTask.FromResult(default(T)!)
                : inner.InvokeAsync<T>(identifier, cancellationToken, args);
    }

    // bUnit records a JS call on the renderer's dispatcher, into a list that is not safe to read while a render adds to it,
    // so tests copy it there rather than enumerate it from the test thread ("Collection was modified").
    public static JSRuntimeInvocation[] Invocations(BunitContext context) =>
        OnRenderer(context, () => context.JSInterop.Invocations.ToArray());

    public static JSRuntimeInvocation[] Invocations(BunitContext context, string identifier) =>
        Invocations(context).Where(call => call.Identifier == identifier).ToArray();

    // The same for a module's own calls, such as the diagram's renders, which bUnit records into the module (#350).
    public static JSRuntimeInvocation[] Invocations(BunitContext context, BunitJSInterop module) =>
        OnRenderer(context, () => module.Invocations.ToArray());

    public static JSRuntimeInvocation[] Invocations(BunitContext context, BunitJSInterop module, string identifier) =>
        OnRenderer(context, () => module.Invocations[identifier].ToArray());

    // Reads component state where the renderer changes it, so a poll from the test thread never sees it half updated.
    public static T OnRenderer<T>(BunitContext context, Func<T> read) =>
        context.Renderer.Dispatcher.InvokeAsync(read).GetAwaiter().GetResult();

    // The elements given focus through ElementReference.FocusAsync, in order.
    public static string[] Focused(BunitContext context) =>
        Invocations(context).Where(call => call.Identifier.EndsWith("domWrapper.focus", StringComparison.Ordinal))
            .Select(call => call.Arguments[0]).OfType<Microsoft.AspNetCore.Components.ElementReference>()
            .Select(element => element.Id).ToArray();

    // The element given focus last, or null when none has been.
    public static string? LastFocused(BunitContext context) => Focused(context).LastOrDefault();

    public static BunitContext Create(HttpMessageHandler handler, IReadOnlyDictionary<string, string>? evidenceRepositories = null)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton(_ => new WorkspaceClient(new HttpClient(handler)
        {
            BaseAddress = new Uri("https://workspace.test")
        }));
        context.Services.AddScoped<DraftState>();
        context.Services.AddSingleton(new GraphExpansionOptions());
        context.Services.AddSingleton(new GraphEvidenceRepositories(evidenceRepositories ?? new Dictionary<string, string>()));
        return context;
    }
}
