using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Npgsql;
using RuntimeKnowledge.Contracts;
using Xunit;

namespace RuntimeKnowledge.Tests;

/// <summary>The arrangement routes (Task 11): who may read and change an arrangement, and how refusals are reported.</summary>
[Trait("Category", "Database")]
public sealed class ArrangementApiTests
{
    private static readonly string[] Read = ["ReadKnowledgeGraph"];
    private static readonly string[] Manage = ["ReadKnowledgeGraph", "ManageKnowledgeGraph"];
    private const string Owner = "fixture-user";
    private const string RelBase = "https://github.com/jamiemitchellconsultants/division-ontology#link-relations/";

    private static Task<ApiFixture> OpenAsync() =>
        ApiFixture.OpenAsync("Keycloak", scenario => scenario.ActivateTraversalAsync("arrangement"));

    // The focus hub at (0, 0), then s0, s1, ... at x = index * 10.
    private static IReadOnlyList<HeldPosition> Positions(Scenario scenario, int count) =>
        Enumerable.Range(0, count).Select(index =>
            new HeldPosition(index == 0 ? scenario.Hub : Scenario.TraversalKey($"s{index - 1}"), index * 10, 0)).ToArray();

    private static ArrangementDraft Draft(Scenario scenario, string name = "Ordering view", int count = 3, double zoom = 1) =>
        new(name, "personal", scenario.Hub, "outgoing", new ArrangementViewport(10, 20, zoom), Positions(scenario, count));

    private static ArrangementChanges Changes(Scenario scenario, int expectedVersion) =>
        new(expectedVersion, scenario.Hub, "both", new ArrangementViewport(-3, 4, 0.5), Positions(scenario, 4));

    private static async Task<ArrangementSaved> CreateAsync(HttpClient client, ArrangementDraft draft)
    {
        using var response = await client.PostAsJsonAsync("/api/arrangements", draft, WorkspaceJson.Options);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ArrangementSaved>(WorkspaceJson.Options))!;
    }

    private static async Task<ArrangementRecord> GetAsync(HttpClient client, Guid id)
    {
        using var response = await client.GetAsync($"/api/arrangements/{id:D}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ArrangementRecord>(WorkspaceJson.Options))!;
    }

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, Guid id, ArrangementChanges changes) =>
        client.PutAsJsonAsync($"/api/arrangements/{id:D}", changes, WorkspaceJson.Options);

    private static Task<HttpResponseMessage> RenameAsync(HttpClient client, Guid id, int expectedVersion, string name) =>
        client.PostAsJsonAsync($"/api/arrangements/{id:D}/rename", new RenameArrangementRequest(expectedVersion, name),
            WorkspaceJson.Options);

    private static Task<HttpResponseMessage> DeleteAsync(HttpClient client, Guid id, int expectedVersion) =>
        client.PostAsJsonAsync($"/api/arrangements/{id:D}/delete", new DeleteArrangementRequest(expectedVersion),
            WorkspaceJson.Options);

    private static Task<HttpResponseMessage> MarkDefaultAsync(HttpClient client, Guid id, int expectedVersion) =>
        client.PostAsJsonAsync($"/api/arrangements/{id:D}/default", new MarkDefaultRequest(expectedVersion), WorkspaceJson.Options);

    private static Task<HttpResponseMessage> ClearDefaultAsync(HttpClient client, PublishedKey focus, Guid arrangementId) =>
        client.PostAsJsonAsync("/api/arrangements/defaults/clear", new ClearDefaultRequest(focus, arrangementId),
            WorkspaceJson.Options);

    private static Task<HttpResponseMessage> OpenPageAsync(HttpClient client, Guid id, string? cursor) =>
        client.PostAsJsonAsync($"/api/arrangements/{id:D}/open", new OpenArrangementRequest(cursor), WorkspaceJson.Options);

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(status == response.StatusCode, $"Expected {(int)status} {code}, got {(int)response.StatusCode}: {text}");
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
            Assert.Equal(code, (string)JsonNode.Parse(text)!["code"]!);
        }
    }

    private static async Task<long> CountAsync(ApiFixture api, string sql)
    {
        await using var connection = await api.Scenario.Db.OpenAsync(CancellationToken.None);
        await using var command = new NpgsqlCommand(sql, connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static Task<long> RowCountAsync(ApiFixture api) =>
        CountAsync(api, "SELECT count(*) FROM workspace_projection.arrangements");

    private static Task<long> EventCountAsync(ApiFixture api) =>
        CountAsync(api, "SELECT count(*) FROM workspace_journal.events WHERE event_type LIKE 'arrangement%'");

    private static string Links(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Link", out var values) ? string.Join(",", values) : "";

    [Fact]
    public async Task A_reader_creates_and_reads_their_own_arrangement()                                   // B8
    {
        await using var api = await OpenAsync();
        var reader = api.ClientWithToken(Read);

        using var created = await reader.PostAsJsonAsync("/api/arrangements", Draft(api.Scenario, "  Ordering view "),
            WorkspaceJson.Options);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var saved = (await created.Content.ReadFromJsonAsync<ArrangementSaved>(WorkspaceJson.Options))!;
        Assert.Equal(1, saved.Version);
        Assert.Equal($"/api/arrangements/{saved.Id:D}", created.Headers.Location!.OriginalString);
        Assert.Contains($"</api/arrangements/{saved.Id:D}>; rel=\"{RelBase}arrangement\"", Links(created));

        using var response = await reader.GetAsync($"/api/arrangements/{saved.Id:D}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains($"</api/arrangements/{saved.Id:D}>; rel=\"{RelBase}arrangement\"", Links(response));
        var record = (await response.Content.ReadFromJsonAsync<ArrangementRecord>(WorkspaceJson.Options))!;
        Assert.Equal((saved.Id, 1, "Ordering view", "personal"), (record.Id, record.Version, record.Name, record.Scope));
        Assert.Equal(new Actor("https://issuer.test", Owner), record.Owner);
        Assert.Equal(new ArrangementViewport(10, 20, 1), record.Viewport);
        Assert.Equal(Positions(api.Scenario, 3), record.Positions);
        Assert.True(record.CanChange);

        using var changed = await PutAsync(reader, saved.Id, Changes(api.Scenario, 1));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(2, (await changed.Content.ReadFromJsonAsync<ArrangementSaved>(WorkspaceJson.Options))!.Version);
        using var renamed = await RenameAsync(reader, saved.Id, 2, "Billing view");
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.Equal(3, (await renamed.Content.ReadFromJsonAsync<ArrangementSaved>(WorkspaceJson.Options))!.Version);
        var after = await GetAsync(reader, saved.Id);
        Assert.Equal(("Billing view", 3, "both", 4), (after.Name, after.Version, after.Direction, after.Positions.Count));

        using var deleted = await DeleteAsync(reader, saved.Id, 3);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Empty(await deleted.Content.ReadAsByteArrayAsync());
        await AssertProblemAsync(await reader.GetAsync($"/api/arrangements/{saved.Id:D}"), HttpStatusCode.NotFound, "arrangementNotFound");
    }

    [Fact]
    public async Task A_save_carries_the_name_on_the_savers_token_else_their_username()                // B28, #358
    {
        await using var api = await OpenAsync();
        var named = api.ClientWithToken(Read, name: "Rae Reader", preferredUsername: "rae");
        var saved = await CreateAsync(named, Draft(api.Scenario));
        Assert.Equal("Rae Reader", (await GetAsync(named, saved.Id)).LastSavedByName);

        var username = api.ClientWithToken(Read, preferredUsername: "rae");
        using var changed = await PutAsync(username, saved.Id, Changes(api.Scenario, 1));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal("rae", (await GetAsync(username, saved.Id)).LastSavedByName);

        var bare = api.ClientWithToken(Read);
        using var renamed = await RenameAsync(bare, saved.Id, 2, "Billing view");
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.Null(Assert.Single((await ListAsync(bare)).Items).LastSavedByName);
    }

    [Fact]
    public async Task A_second_reader_reads_it_read_only_and_every_change_is_refused()                    // Review focus 2
    {
        await using var api = await OpenAsync();
        var owner = api.ClientWithToken(Read);
        var second = api.ClientWithToken(Read, subject: "second-reader");
        var saved = await CreateAsync(owner, Draft(api.Scenario));

        var record = await GetAsync(second, saved.Id);
        Assert.Equal(saved.Id, record.Id);
        Assert.Equal(new Actor("https://issuer.test", Owner), record.Owner);
        Assert.False(record.CanChange);

        await AssertProblemAsync(await PutAsync(second, saved.Id, Changes(api.Scenario, 1)), HttpStatusCode.Forbidden, "arrangementNotAllowed");
        await AssertProblemAsync(await RenameAsync(second, saved.Id, 1, "Taken over"), HttpStatusCode.Forbidden, "arrangementNotAllowed");
        await AssertProblemAsync(await DeleteAsync(second, saved.Id, 1), HttpStatusCode.Forbidden, "arrangementNotAllowed");

        var unchanged = await GetAsync(owner, saved.Id);
        Assert.Equal((1, "Ordering view", "outgoing"), (unchanged.Version, unchanged.Name, unchanged.Direction));
        Assert.Equal(1L, await EventCountAsync(api));
    }

    [Fact]
    public async Task A_manager_is_also_refused_on_someone_elses_personal_arrangement()
    {
        await using var api = await OpenAsync();
        var owner = api.ClientWithToken(Read);
        var manager = api.ClientWithToken(Manage, subject: "manager");
        var saved = await CreateAsync(owner, Draft(api.Scenario));

        Assert.False((await GetAsync(manager, saved.Id)).CanChange);
        await AssertProblemAsync(await PutAsync(manager, saved.Id, Changes(api.Scenario, 1)), HttpStatusCode.Forbidden, "arrangementNotAllowed");
        await AssertProblemAsync(await RenameAsync(manager, saved.Id, 1, "Taken over"), HttpStatusCode.Forbidden, "arrangementNotAllowed");
        await AssertProblemAsync(await DeleteAsync(manager, saved.Id, 1), HttpStatusCode.Forbidden, "arrangementNotAllowed");
        Assert.Equal(1L, await EventCountAsync(api));
    }

    [Fact]
    public async Task A_shared_arrangement_needs_the_manage_role()
    {
        await using var api = await OpenAsync();
        var shared = Draft(api.Scenario) with { Scope = "shared" };
        await AssertProblemAsync(await api.ClientWithToken(Read).PostAsJsonAsync("/api/arrangements", shared, WorkspaceJson.Options),
            HttpStatusCode.Forbidden, "arrangementNotAllowed");
        Assert.Equal(0L, await RowCountAsync(api));

        var saved = await CreateAsync(api.ClientWithToken(Manage, subject: "manager"), shared);
        Assert.True((await GetAsync(api.ClientWithToken(Manage, subject: "another-manager"), saved.Id)).CanChange);
        Assert.False((await GetAsync(api.ClientWithToken(Read, subject: "second-reader"), saved.Id)).CanChange);
    }

    [Fact]
    public async Task No_role_is_refused_and_writes_nothing()
    {
        await using var api = await OpenAsync();
        var nobody = api.ClientWithToken([]);
        await AssertProblemAsync(await nobody.PostAsJsonAsync("/api/arrangements", Draft(api.Scenario), WorkspaceJson.Options),
            HttpStatusCode.Forbidden, "roleRequired");
        Assert.Equal(0L, await RowCountAsync(api));
        Assert.Equal(0L, await EventCountAsync(api));

        var saved = await CreateAsync(api.ClientWithToken(Read), Draft(api.Scenario));
        await AssertProblemAsync(await nobody.GetAsync($"/api/arrangements/{saved.Id:D}"), HttpStatusCode.Forbidden, "roleRequired");
        await AssertProblemAsync(await PutAsync(nobody, saved.Id, Changes(api.Scenario, 1)), HttpStatusCode.Forbidden, "roleRequired");
        await AssertProblemAsync(await RenameAsync(nobody, saved.Id, 1, "Other"), HttpStatusCode.Forbidden, "roleRequired");
        await AssertProblemAsync(await DeleteAsync(nobody, saved.Id, 1), HttpStatusCode.Forbidden, "roleRequired");
        await AssertProblemAsync(await OpenPageAsync(nobody, saved.Id, null), HttpStatusCode.Forbidden, "roleRequired");
        Assert.Equal(1L, await RowCountAsync(api));
        Assert.Equal(1L, await EventCountAsync(api));
    }

    [Fact]
    public async Task An_unknown_id_is_not_found()
    {
        await using var api = await OpenAsync();
        var reader = api.ClientWithToken(Read);
        var unknown = Guid.NewGuid();
        await AssertProblemAsync(await reader.GetAsync($"/api/arrangements/{unknown:D}"), HttpStatusCode.NotFound, "arrangementNotFound");
        await AssertProblemAsync(await PutAsync(reader, unknown, Changes(api.Scenario, 1)), HttpStatusCode.NotFound, "arrangementNotFound");
        await AssertProblemAsync(await RenameAsync(reader, unknown, 1, "Other"), HttpStatusCode.NotFound, "arrangementNotFound");
        await AssertProblemAsync(await DeleteAsync(reader, unknown, 1), HttpStatusCode.NotFound, "arrangementNotFound");
        await AssertProblemAsync(await OpenPageAsync(reader, unknown, null), HttpStatusCode.NotFound, "arrangementNotFound");
    }

    [Fact]
    public async Task A_stale_version_is_a_conflict_and_changes_nothing()                                 // Review focus 1
    {
        await using var api = await OpenAsync();
        var reader = api.ClientWithToken(Read);
        var saved = await CreateAsync(reader, Draft(api.Scenario));
        using (var first = await PutAsync(reader, saved.Id, Changes(api.Scenario, 1)))
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        await AssertProblemAsync(await PutAsync(reader, saved.Id, Changes(api.Scenario, 1) with { Direction = "incoming" }),
            HttpStatusCode.Conflict, "versionConflict");
        await AssertProblemAsync(await RenameAsync(reader, saved.Id, 1, "Other"), HttpStatusCode.Conflict, "versionConflict");
        await AssertProblemAsync(await DeleteAsync(reader, saved.Id, 1), HttpStatusCode.Conflict, "versionConflict");

        var record = await GetAsync(reader, saved.Id);
        Assert.Equal((2, "Ordering view", "both"), (record.Version, record.Name, record.Direction));
        Assert.Equal(2L, await EventCountAsync(api));
    }

    [Fact]
    public async Task A_duplicate_name_is_taken()                                                         // B16
    {
        await using var api = await OpenAsync();
        var reader = api.ClientWithToken(Read);
        await CreateAsync(reader, Draft(api.Scenario));
        await AssertProblemAsync(await reader.PostAsJsonAsync("/api/arrangements", Draft(api.Scenario, "ORDERING view"),
            WorkspaceJson.Options), HttpStatusCode.Conflict, "arrangementNameTaken");

        var other = await CreateAsync(reader, Draft(api.Scenario, "Billing view"));
        await AssertProblemAsync(await RenameAsync(reader, other.Id, 1, " ordering VIEW "), HttpStatusCode.Conflict, "arrangementNameTaken");
        Assert.Equal(2L, await RowCountAsync(api));

        // Another reader's personal names are their own.
        await CreateAsync(api.ClientWithToken(Read, subject: "second-reader"), Draft(api.Scenario));
    }

    [Fact]
    public async Task An_invalid_draft_is_refused()
    {
        await using var api = await OpenAsync();
        await AssertProblemAsync(await api.ClientWithToken(Read).PostAsJsonAsync("/api/arrangements", Draft(api.Scenario, zoom: 0),
            WorkspaceJson.Options), (HttpStatusCode)422, "invalidArrangement");
        Assert.Equal(0L, await RowCountAsync(api));
    }

    [Fact]
    public async Task A_name_or_key_with_a_nul_character_is_invalid_not_a_server_error()
    {
        await using var api = await OpenAsync();
        var client = api.ClientWithToken(Read);
        await AssertProblemAsync(await client.PostAsJsonAsync("/api/arrangements", Draft(api.Scenario, "Ordering\0view"),
            WorkspaceJson.Options), (HttpStatusCode)422, "invalidArrangement");
        var good = Draft(api.Scenario);
        var nul = new PublishedKey("fixture/source", "node", "https://example.test/x\0");
        await AssertProblemAsync(await client.PostAsJsonAsync("/api/arrangements",
            good with { Positions = [.. good.Positions, new HeldPosition(nul, 1, 1)] }, WorkspaceJson.Options),
            (HttpStatusCode)422, "invalidArrangement");
        var saved = await CreateAsync(client, good);
        await AssertProblemAsync(await RenameAsync(client, saved.Id, 1, "Hand\0offs"), (HttpStatusCode)422, "invalidArrangement");
        Assert.Equal(1L, await RowCountAsync(api));
    }

    [Fact]
    public async Task Opening_pages_through_the_arrangement_and_links_the_next_page()                     // B14
    {
        await using var api = await OpenAsync();
        var owner = api.ClientWithToken(Read);
        var saved = await CreateAsync(owner, Draft(api.Scenario, count: 250));
        var second = api.ClientWithToken(Read, subject: "second-reader");

        using var first = await OpenPageAsync(second, saved.Id, null);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var page = (await first.Content.ReadFromJsonAsync<ArrangementOpenPage>(WorkspaceJson.Options))!;
        Assert.Equal(200, page.Entities.Count);
        Assert.Equal(api.Scenario.Hub, page.Entities[0].Key);
        Assert.Equal(saved.Id, page.Arrangement!.Id);
        Assert.False(page.Arrangement.CanChange);
        Assert.NotNull(page.NextCursor);
        Assert.Contains($"</api/arrangements/{saved.Id:D}>; rel=\"{RelBase}arrangement\"", Links(first));
        Assert.Contains($"</api/arrangements/{saved.Id:D}/open>; rel=\"next\"", Links(first));

        using var next = await OpenPageAsync(second, saved.Id, page.NextCursor);
        Assert.Equal(HttpStatusCode.OK, next.StatusCode);
        var last = (await next.Content.ReadFromJsonAsync<ArrangementOpenPage>(WorkspaceJson.Options))!;
        Assert.Equal(50, last.Entities.Count);
        Assert.Null(last.Arrangement);
        Assert.Null(last.NextCursor);
        Assert.DoesNotContain("rel=\"next\"", Links(next));

        // A save makes an outstanding cursor stale.
        using (var changed = await PutAsync(owner, saved.Id, Changes(api.Scenario, 1)))
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        await AssertProblemAsync(await OpenPageAsync(second, saved.Id, page.NextCursor), HttpStatusCode.Conflict, "staleCursor");
    }

    [Fact]
    public async Task An_open_page_over_the_response_budget_is_refused_whole_on_both_hosts()               // ADR 0042, ADR 0050
    {
        await using var api = await OpenAsync();
        var reader = api.ClientWithToken(Read);
        var saved = await CreateAsync(reader, Draft(api.Scenario));
        // A runtime relationship between two held entities, whose explanation escapes to more than the 5 MiB budget.
        await new RuntimeKnowledge.Store.ContributionStore(api.Scenario.Db).ApplyAsync(api.Scenario.Actor,
            new CreateRelationship(api.Scenario.Hub, Scenario.TraversalKey("s0"),
                RelationshipMeaning.Custom("Feeds", new string('"', 3 * 1024 * 1024))), CancellationToken.None);

        using var response = await OpenPageAsync(reader, saved.Id, null);
        Assert.DoesNotContain("rel=\"next\"", Links(response));
        Assert.DoesNotContain("arrangement\"", Links(response));
        await AssertProblemAsync(response, (HttpStatusCode)422, "responseBudgetExceeded");

        var refused = await api.CreateLambdaHost().FunctionHandlerAsync(ContributionResponseBudgetTests.Request(
                $"/api/arrangements/{saved.Id:D}/open", "{}", reader.DefaultRequestHeaders.Authorization?.ToString()),
            new ContributionResponseBudgetTests.FixtureContext());
        Assert.Equal(422, refused.StatusCode);
        Assert.Contains("responseBudgetExceeded", refused.Body);
        Assert.DoesNotContain("entities", refused.Body);
    }

    public static TheoryData<string> CraftedCursors => new()
    {
        "x",
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes("""{"v":1,"id":"ID","version":1,"page":1,"snapshot":"\ud800"}""")),
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes("""{"v":1,"id":"\ud800","version":1,"page":1,"snapshot":"s"}""")),
    };

    [Theory, MemberData(nameof(CraftedCursors))]
    public async Task A_crafted_cursor_is_invalid_not_a_server_error(string cursor)                       // Task 10 review
    {
        await using var api = await OpenAsync();
        var reader = api.ClientWithToken(Read);
        var saved = await CreateAsync(reader, Draft(api.Scenario));
        var text = Encoding.UTF8.GetString(Base64Url.IsValid(cursor) ? Base64Url.DecodeFromChars(cursor) : []);
        if (text.Contains("\"ID\"", StringComparison.Ordinal))
            cursor = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(text.Replace("\"ID\"", $"\"{saved.Id:D}\"", StringComparison.Ordinal)));
        await AssertProblemAsync(await OpenPageAsync(reader, saved.Id, cursor), (HttpStatusCode)422, "invalidCursor");
    }

    [Fact]
    public async Task A_manager_marks_and_clears_a_default_and_a_reader_cannot()                          // B18, B19
    {
        await using var api = await OpenAsync();
        var manager = api.ClientWithToken(Manage, subject: "manager");
        var reader = api.ClientWithToken(Read);
        var saved = await CreateAsync(manager, Draft(api.Scenario, "Shared view") with { Scope = "shared" });

        await AssertProblemAsync(await MarkDefaultAsync(reader, saved.Id, 1), HttpStatusCode.Forbidden, "roleRequired");
        await AssertProblemAsync(await ClearDefaultAsync(reader, api.Scenario.Hub, saved.Id), HttpStatusCode.Forbidden, "roleRequired");
        Assert.False((await GetAsync(manager, saved.Id)).IsDefault);

        using (var marked = await MarkDefaultAsync(manager, saved.Id, 1)) Assert.Equal(HttpStatusCode.NoContent, marked.StatusCode);
        var record = await GetAsync(reader, saved.Id);
        Assert.True(record.IsDefault);
        Assert.Equal(1, record.Version);

        await AssertProblemAsync(await ClearDefaultAsync(reader, api.Scenario.Hub, saved.Id), HttpStatusCode.Forbidden, "roleRequired");
        Assert.True((await GetAsync(manager, saved.Id)).IsDefault);

        using (var cleared = await ClearDefaultAsync(manager, api.Scenario.Hub, saved.Id)) Assert.Equal(HttpStatusCode.NoContent, cleared.StatusCode);
        Assert.False((await GetAsync(manager, saved.Id)).IsDefault);
        using (var again = await ClearDefaultAsync(manager, api.Scenario.Hub, saved.Id)) Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
    }

    [Fact]
    public async Task Marking_a_default_with_a_stale_version_or_a_personal_arrangement_is_refused()
    {
        await using var api = await OpenAsync();
        var manager = api.ClientWithToken(Manage, subject: "manager");
        var shared = await CreateAsync(manager, Draft(api.Scenario, "Shared view") with { Scope = "shared" });
        var personal = await CreateAsync(manager, Draft(api.Scenario, "Mine"));

        await AssertProblemAsync(await MarkDefaultAsync(manager, shared.Id, 7), HttpStatusCode.Conflict, "versionConflict");
        await AssertProblemAsync(await MarkDefaultAsync(manager, personal.Id, 1), HttpStatusCode.UnprocessableEntity, "invalidArrangement");
        await AssertProblemAsync(await MarkDefaultAsync(manager, Guid.NewGuid(), 1), HttpStatusCode.NotFound, "arrangementNotFound");
        Assert.False((await GetAsync(manager, shared.Id)).IsDefault);
        Assert.False((await GetAsync(manager, personal.Id)).IsDefault);
    }

    [Fact]
    public async Task Clearing_a_default_another_manager_replaced_leaves_the_new_default()                 // B18, R34
    {
        await using var api = await OpenAsync();
        var first = api.ClientWithToken(Manage, subject: "manager");
        var second = api.ClientWithToken(Manage, subject: "manager-2");
        var x = await CreateAsync(first, Draft(api.Scenario, "View X") with { Scope = "shared" });
        var y = await CreateAsync(second, Draft(api.Scenario, "View Y") with { Scope = "shared" });
        using (var marked = await MarkDefaultAsync(first, x.Id, 1)) Assert.Equal(HttpStatusCode.NoContent, marked.StatusCode);
        // The first manager still has X open as the default when the second marks Y instead.
        using (var marked = await MarkDefaultAsync(second, y.Id, 1)) Assert.Equal(HttpStatusCode.NoContent, marked.StatusCode);
        var events = await EventCountAsync(api);

        using (var stale = await ClearDefaultAsync(first, api.Scenario.Hub, x.Id)) Assert.Equal(HttpStatusCode.NoContent, stale.StatusCode);

        Assert.True((await GetAsync(first, y.Id)).IsDefault);
        Assert.False((await GetAsync(first, x.Id)).IsDefault);
        Assert.Equal(events, await EventCountAsync(api));
    }

    [Fact]
    public async Task Clearing_a_default_with_a_malformed_focus_or_no_arrangement_is_refused()           // B18
    {
        await using var api = await OpenAsync();
        var manager = api.ClientWithToken(Manage, subject: "manager");
        var saved = await CreateAsync(manager, Draft(api.Scenario, "Shared view") with { Scope = "shared" });
        using (var marked = await MarkDefaultAsync(manager, saved.Id, 1)) Assert.Equal(HttpStatusCode.NoContent, marked.StatusCode);

        await AssertProblemAsync(await ClearDefaultAsync(manager, new PublishedKey(" ", "node", "x"), saved.Id),
            HttpStatusCode.UnprocessableEntity, "invalidArrangement");
        await AssertProblemAsync(await ClearDefaultAsync(manager, api.Scenario.Hub, Guid.Empty),
            HttpStatusCode.UnprocessableEntity, "invalidArrangement");
        Assert.True((await GetAsync(manager, saved.Id)).IsDefault);
    }

    [Fact]
    public async Task A_token_without_the_manage_role_cannot_save_a_shared_arrangement_or_change_the_default()   // B19
    {
        await using var api = await OpenAsync();
        var manager = api.ClientWithToken(Manage, subject: "manager");
        var saved = await CreateAsync(manager, Draft(api.Scenario, "Shared view") with { Scope = "shared" });
        using (var marked = await MarkDefaultAsync(manager, saved.Id, 1)) Assert.Equal(HttpStatusCode.NoContent, marked.StatusCode);
        var before = await GetAsync(manager, saved.Id);
        var events = await EventCountAsync(api);

        // The same person after the manage role was removed: their token no longer carries it.
        var demoted = api.ClientWithToken(Read, subject: "manager");
        await AssertProblemAsync(await PutAsync(demoted, saved.Id, Changes(api.Scenario, 1)), HttpStatusCode.Forbidden, "arrangementNotAllowed");
        await AssertProblemAsync(await RenameAsync(demoted, saved.Id, 1, "Renamed"), HttpStatusCode.Forbidden, "arrangementNotAllowed");
        await AssertProblemAsync(await ClearDefaultAsync(demoted, api.Scenario.Hub, saved.Id), HttpStatusCode.Forbidden, "roleRequired");

        var after = await GetAsync(manager, saved.Id);
        Assert.Equal((before.Version, before.Name, before.IsDefault, before.Direction), (after.Version, after.Name, after.IsDefault, after.Direction));
        Assert.True(after.IsDefault);
        Assert.Equal(events, await EventCountAsync(api));
    }

    // Task 18: the fixture user A has personal P1 (hub); a second reader has personal P2 (hub); a manager shares S1
    // (hub, the default) and S2 (s0).
    private sealed record ListedViews(Guid P1, Guid P2, Guid S1, Guid S2);

    private static async Task<ListedViews> ViewsAsync(ApiFixture api)
    {
        var a = api.ClientWithToken(Read);
        var b = api.ClientWithToken(Read, subject: "second-reader");
        var manager = api.ClientWithToken(Manage, subject: "manager");
        var p1 = await CreateAsync(a, Draft(api.Scenario, "Ordering view"));
        var p2 = await CreateAsync(b, Draft(api.Scenario, "Billing view"));
        var s1 = await CreateAsync(manager, Draft(api.Scenario, "Hub overview") with { Scope = "shared" });
        using (var marked = await MarkDefaultAsync(manager, s1.Id, 1)) Assert.Equal(HttpStatusCode.NoContent, marked.StatusCode);
        var s2 = await CreateAsync(manager, Draft(api.Scenario, "Team spokes") with
        {
            Scope = "shared", Focus = Scenario.TraversalKey("s0")
        });
        return new ListedViews(p1.Id, p2.Id, s1.Id, s2.Id);
    }

    private static string Encoded(PublishedKey key) => Uri.EscapeDataString(key.StorageKey);

    private static async Task<ArrangementPage> ListAsync(HttpClient client, string query = "")
    {
        using var response = await client.GetAsync("/api/arrangements" + query);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ArrangementPage>(WorkspaceJson.Options))!;
    }

    private static Task<HttpResponseMessage> OpenForEntityAsync(HttpClient client, PublishedKey focus) =>
        client.PostAsJsonAsync("/api/arrangements/open", new OpenForEntityRequest(focus), WorkspaceJson.Options);

    private static async Task<ArrangementOpenPage> ReadOpenAsync(HttpResponseMessage response)
    {
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ArrangementOpenPage>(WorkspaceJson.Options))!;
    }

    [Fact]
    public async Task The_list_shows_the_callers_and_shared_arrangements_in_order_and_filters_them()       // B11, R39, R40
    {
        await using var api = await OpenAsync();
        var views = await ViewsAsync(api);
        var a = api.ClientWithToken(Read);

        var all = await ListAsync(a);
        Assert.Equal([views.S1, views.P1, views.S2], all.Items.Select(item => item.Id));
        Assert.Null(all.NextCursor);
        Assert.Equal(("hub", true, true, false), (all.Items[0].FocusLabel, all.Items[0].FocusAvailable, all.Items[0].IsDefault, all.Items[0].Mine));
        Assert.True(all.Items[1].Mine);
        Assert.Equal(new Actor("https://issuer.test", Owner), all.Items[1].LastSavedBy);

        Assert.Equal([views.S2], (await ListAsync(a, "?q=team")).Items.Select(item => item.Id));
        Assert.Equal([views.S2], (await ListAsync(a, "?q=S0")).Items.Select(item => item.Id));
        Assert.Equal([views.S1, views.P1], (await ListAsync(a, $"?focus={Encoded(api.Scenario.Hub)}")).Items.Select(item => item.Id));
        Assert.Equal([views.S1, views.P2, views.S2],
            (await ListAsync(api.ClientWithToken(Read, subject: "second-reader"))).Items.Select(item => item.Id));
        Assert.Equal([views.S1, views.S2],
            (await ListAsync(api.ClientWithToken(Manage, subject: "manager"))).Items.Select(item => item.Id));
    }

    [Fact]
    public async Task The_list_pages_and_links_the_next_page_with_the_same_filters()                       // B11
    {
        await using var api = await OpenAsync();
        var views = await ViewsAsync(api);
        var a = api.ClientWithToken(Read);
        var focus = Encoded(api.Scenario.Hub);

        using var first = await a.GetAsync($"/api/arrangements?q=view&focus={focus}&limit=1");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var page = (await first.Content.ReadFromJsonAsync<ArrangementPage>(WorkspaceJson.Options))!;
        Assert.Equal([views.S1], page.Items.Select(item => item.Id));
        Assert.NotNull(page.NextCursor);
        Assert.Contains($"</api/arrangements?cursor={Uri.EscapeDataString(page.NextCursor!)}&q=view&focus={focus}&limit=1>; rel=\"next\"",
            Links(first));

        var next = await ListAsync(a, $"?q=view&focus={focus}&limit=1&cursor={Uri.EscapeDataString(page.NextCursor!)}");
        Assert.Equal([views.P1], next.Items.Select(item => item.Id));
        Assert.Null(next.NextCursor);
    }

    [Theory]
    [InlineData("?limit=0", "invalidLimit")]
    [InlineData("?limit=101", "invalidLimit")]
    [InlineData("?cursor=not-a-cursor", "invalidCursor")]
    [InlineData("?focus=not-a-key", "invalidArrangement")]
    [InlineData("?focus=%5B%22fixture%2FT%22%2C%22node%22%5D", "invalidArrangement")]
    [InlineData("?focus=%5B%22%20%22%2C%22node%22%2C%22x%22%5D", "invalidArrangement")]
    public async Task A_bad_list_request_is_refused(string query, string code)
    {
        await using var api = await OpenAsync();
        await AssertProblemAsync(await api.ClientWithToken(Read).GetAsync("/api/arrangements" + query),
            HttpStatusCode.UnprocessableEntity, code);
    }

    [Fact]
    public async Task Opening_an_entity_chooses_the_callers_newest_view_then_the_default_then_nothing()    // B13, B28
    {
        await using var api = await OpenAsync();
        var views = await ViewsAsync(api);
        var a = api.ClientWithToken(Read);

        using var opened = await OpenForEntityAsync(a, api.Scenario.Hub);
        var page = await ReadOpenAsync(opened);
        Assert.Equal(views.P1, page.Chosen);
        Assert.Equal(views.P1, page.Arrangement!.Id);
        Assert.Equal([views.S1, views.P1], page.Views!.Select(view => view.Id));
        Assert.Equal(api.Scenario.Hub, page.Entities[0].Key);
        Assert.Equal(3, page.Entities.Count);
        Assert.Contains($"</api/arrangements/{views.P1:D}>; rel=\"{RelBase}arrangement\"", Links(opened));

        var p3 = await CreateAsync(a, Draft(api.Scenario, "Newer view"));
        Assert.Equal(p3.Id, (await ReadOpenAsync(await OpenForEntityAsync(a, api.Scenario.Hub))).Chosen);

        var c = await ReadOpenAsync(await OpenForEntityAsync(api.ClientWithToken(Read, subject: "third-reader"), api.Scenario.Hub));
        Assert.Equal(views.S1, c.Chosen);
        Assert.Equal([views.S1], c.Views!.Select(view => view.Id));

        using var nothing = await OpenForEntityAsync(a, Scenario.TraversalKey("s7"));
        var none = await ReadOpenAsync(nothing);
        Assert.Null(none.Chosen);
        Assert.Null(none.Arrangement);
        Assert.Empty(none.Entities);
        Assert.Empty(none.Views!);
        Assert.DoesNotContain("rel=", Links(nothing));

        await AssertProblemAsync(await OpenForEntityAsync(a, new PublishedKey(" ", "node", "x")),
            HttpStatusCode.UnprocessableEntity, "invalidArrangement");
    }

    [Fact]
    public async Task A_shared_view_lists_as_new_or_changed_until_the_reader_opens_it()                   // B29
    {
        await using var api = await OpenAsync();
        var views = await ViewsAsync(api);
        var a = api.ClientWithToken(Read);

        Assert.Equal([(views.S1, true), (views.P1, false), (views.S2, true)],
            (await ListAsync(a)).Items.Select(item => (item.Id, item.NewOrChanged)));
        using (var opened = await OpenPageAsync(a, views.S2, null)) await ReadOpenAsync(opened);
        var hub = await ReadOpenAsync(await OpenForEntityAsync(api.ClientWithToken(Read, subject: "third-reader"), api.Scenario.Hub));
        Assert.Equal([(views.S1, false)], hub.Views!.Select(view => (view.Id, view.NewOrChanged)));

        Assert.Equal([(views.S1, true), (views.P1, false), (views.S2, false)],
            (await ListAsync(a)).Items.Select(item => (item.Id, item.NewOrChanged)));
        Assert.Equal([(views.S1, false), (views.S2, true)],
            (await ListAsync(api.ClientWithToken(Read, subject: "third-reader"))).Items.Select(item => (item.Id, item.NewOrChanged)));
    }

    [Fact]
    public async Task Opening_an_entity_with_a_large_chosen_view_links_its_next_page()                     // B14, R38
    {
        await using var api = await OpenAsync();
        var a = api.ClientWithToken(Read);
        var saved = await CreateAsync(a, Draft(api.Scenario, count: 250));

        using var opened = await OpenForEntityAsync(a, api.Scenario.Hub);
        var page = await ReadOpenAsync(opened);
        Assert.Equal(saved.Id, page.Chosen);
        Assert.Equal(200, page.Entities.Count);
        Assert.Contains($"</api/arrangements/{saved.Id:D}/open>; rel=\"next\"", Links(opened));
        using var next = await OpenPageAsync(a, saved.Id, page.NextCursor);
        Assert.Equal(50, (await ReadOpenAsync(next)).Entities.Count);
    }
}
