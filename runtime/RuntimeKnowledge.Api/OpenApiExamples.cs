using RuntimeKnowledge.Contracts;

namespace RuntimeKnowledge.Api;

/// <summary>Invented example values for the spec. None comes from a catalog or names a real person (B4).</summary>
internal static class OpenApiExamples
{
    public static readonly PublishedKey Order = new("example-sales", "concept", "https://example.test/sales#Order");
    public static readonly PublishedKey Invoice = new("example-billing", "concept", "https://example.test/billing#Invoice");
    public static readonly CreateAnnotation CreateAnnotation =
        new(Order, "businessExplanation", "Example: an order is accepted once payment is authorised.");
    public static readonly CreateRelationship CreateRelationship =
        new(Order, Invoice, new RelationshipMeaning(null, "is billed by", "Example: each accepted order is billed by one invoice."));
    public static readonly SearchRequest Search = new("example order lifecycle", 10);
    public static readonly TraversalRequest Traversal = new(Order, "outgoing", 2);
    public static readonly TraversalRequest TraversalNextPage = new(Order, "outgoing", 2, Cursor: "opaque-continuation-cursor");
    public static readonly ContributionCollectionRequest ContributionCollection =
        new("annotations", Order, "opaque-annotation-continuation");
    public static readonly ContributionRecordRequest ContributionRecordOpen =
        new("annotations", Order, Guid.Parse("98494115-4d57-402f-a91a-a85df8145549"), 2, "opaque-open-token");
    public static readonly ContributionRecordRequest ContributionRecordResume =
        ContributionRecordOpen with { Token = "opaque-next-part-token" };

    public static readonly ImpactKey ClaimLead = new("example-claims", "https://example.test/claims/graph#claim");
    public const string ExampleSnapshot = "example-snapshot-id";
    public static readonly ImpactSearchRequest ImpactSearch = new("example claim approval", null);
    public static readonly ImpactSearchRequest ImpactSearchNextPage = new("example claim approval", null, Cursor: "opaque-continuation-cursor");
    public static readonly ImpactPathsRequest ImpactPaths = new(ExampleSnapshot, [ClaimLead], 4);
    public static readonly ImpactViewRequest ImpactView = new(ExampleSnapshot, ClaimLead, "container");

    private static System.Text.Json.Nodes.JsonObject ExampleRecord() => new()
    {
        ["schemaVersion"] = 2,
        ["requestId"] = "example-CR-1",
        ["description"] = "Example: raise the claim approval threshold.",
        ["assessor"] = "Example assessor",
        ["pins"] = new System.Text.Json.Nodes.JsonObject
        {
            ["snapshotId"] = new System.Text.Json.Nodes.JsonObject { ["catalogCommit"] = "example-catalog-commit" },
            ["masterList"] = new System.Text.Json.Nodes.JsonObject { ["status"] = "none" },
            ["registry"] = null
        },
        ["confirmedLeads"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject
            { ["sourceId"] = ClaimLead.SourceId, ["nodeIri"] = ClaimLead.NodeIri }),
        ["rejectedLeads"] = new System.Text.Json.Nodes.JsonArray(),
        ["likelyImpacts"] = new System.Text.Json.Nodes.JsonArray(),
        ["unresolved"] = new System.Text.Json.Nodes.JsonArray()
    };
    public static readonly AssessmentDraftRequest AssessmentDraft = new(ExampleSnapshot, ExampleRecord());
    public static readonly AssessmentEditRequest AssessmentEdit = new(ExampleSnapshot, 1, ExampleRecord());

    private static readonly ArrangementViewport ArrangementView = new(120, 40, 1.25);
    private static readonly IReadOnlyList<HeldPosition> HeldPositions = [new(Order, 0, 0), new(Invoice, 240, 80)];
    public static readonly ArrangementDraft ArrangementDraft =
        new("Example order billing view", "personal", Order, "outgoing", ArrangementView, HeldPositions);
    public static readonly ArrangementChanges ArrangementChanges =
        new(1, Order, "both", ArrangementView with { Zoom = 0.8 }, [new(Order, 0, 0), new(Invoice, 300, 40)]);
    public static readonly RenameArrangementRequest RenameArrangement = new(2, "Example billing view");
    public static readonly DeleteArrangementRequest DeleteArrangement = new(3);
    public static readonly MarkDefaultRequest MarkDefault = new(1);
    private static readonly Guid ExampleArrangementId = Guid.Parse("3f6b2d1e-8c4a-4e7b-9a5d-2c1f0e9b8a76");
    public static readonly ClearDefaultRequest ClearDefault = new(Order, ExampleArrangementId);
    public static readonly OpenArrangementRequest OpenArrangement = new();
    public static readonly OpenArrangementRequest OpenArrangementNextPage = new("opaque-continuation-cursor");
    public static readonly OpenForEntityRequest OpenForEntity = new(Order);

    public static IReadOnlyList<object> All { get; } =
        [CreateAnnotation, CreateRelationship, Search, Traversal, TraversalNextPage, ContributionCollection,
         ContributionRecordOpen, ContributionRecordResume, ImpactSearch, ImpactSearchNextPage, ImpactPaths, ImpactView,
         AssessmentDraft, AssessmentEdit, ArrangementDraft, ArrangementChanges, RenameArrangement, DeleteArrangement,
         MarkDefault, ClearDefault, OpenArrangement, OpenArrangementNextPage, OpenForEntity];
}
