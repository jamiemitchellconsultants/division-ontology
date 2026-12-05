using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using RuntimeKnowledge.Api;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Tests.OpenApi;

namespace RuntimeKnowledge.Tests;

internal sealed class ApiFixture : IAsyncDisposable
{
    private const string Issuer = "https://issuer.test";
    private const string Audience = "workspace-api";
    private const string ClientId = "workspace-client";
    private readonly Scenario _scenario;
    private WebApplicationFactory<ApiProgram> _factory;
    private readonly RSA _rsa;
    private readonly RsaSecurityKey _signingKey;
    private readonly string _provider;
    private readonly IEmbeddingProvider? _embeddings;
    private readonly ConcurrentBag<ObservedResponse> _observed = [];

    internal ApiFixture(Scenario scenario, string provider, IEmbeddingProvider? embeddings = null)
    {
        _scenario = scenario;
        _provider = provider;
        _embeddings = embeddings;
        _rsa = RSA.Create(2048);
        _signingKey = new RsaSecurityKey(_rsa) { KeyId = "workspace-fixture" };
        _factory = CreateFactory();
    }

    /// <summary>Stops the API and starts a fresh one on the same database, as a process restart would (Q5).</summary>
    public async Task RestartAsync()
    {
        await _factory.DisposeAsync();
        _factory = CreateFactory();
    }

    private WebApplicationFactory<ApiProgram> CreateFactory()
    {
        var scenario = _scenario;
        var provider = _provider;
        var embeddings = _embeddings;
        var metadata = new OpenIdConnectConfiguration { Issuer = Issuer };
        metadata.SigningKeys.Add(_signingKey);
        return new WebApplicationFactory<ApiProgram>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Workspace"] = scenario.ConnectionString,
                    ["Workspace:Identity:Provider"] = provider,
                    ["Workspace:Identity:Issuer"] = Issuer,
                    ["Workspace:Identity:Audience"] = Audience,
                    ["Workspace:Identity:ClientId"] = ClientId
                }));
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IStartupFilter>(new ResponseConformance.Recorder(_observed));
                if (embeddings is not null) services.AddSingleton(embeddings);
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                    options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(metadata));
            });
        });
    }

    public static async Task<ApiFixture> OpenAsync(string provider)
    {
        var scenario = await Scenario.OpenAsync();
        try
        {
            await scenario.ActivateAsync("initial");
            return new ApiFixture(scenario, provider);
        }
        catch
        {
            await scenario.DisposeAsync();
            throw;
        }
    }

    /// <summary>As <see cref="OpenAsync(string)"/>, but runs <paramref name="arrange"/> in place of activating "initial".</summary>
    public static async Task<ApiFixture> OpenAsync(string provider, Func<Scenario, Task> arrange)
    {
        var scenario = await Scenario.OpenAsync();
        try
        {
            await arrange(scenario);
            return new ApiFixture(scenario, provider);
        }
        catch
        {
            await scenario.DisposeAsync();
            throw;
        }
    }

    public HttpClient CreateClient() => _factory.CreateClient();

    internal LambdaHosting CreateLambdaHost() => new(builder =>
    {
        var metadata = new OpenIdConnectConfiguration { Issuer = Issuer };
        metadata.SigningKeys.Add(_signingKey);
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Workspace"] = _scenario.ConnectionString,
            ["Workspace:Identity:Provider"] = _provider,
            ["Workspace:Identity:Issuer"] = Issuer,
            ["Workspace:Identity:Audience"] = Audience,
            ["Workspace:Identity:ClientId"] = ClientId
        }));
        builder.ConfigureServices(services => services.PostConfigure<JwtBearerOptions>(
            JwtBearerDefaults.AuthenticationScheme, options =>
                options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(metadata)));
    });

    internal Scenario Scenario => _scenario;

    public T Service<T>() where T : notnull => _factory.Services.GetRequiredService<T>();

    public HttpClient ClientWithToken(string[] roles, bool expired = false, string? issuer = null,
        string? audience = null, bool wrongSignature = false, string? keycloakClient = null, bool injectCapability = false,
        string subject = "fixture-user", string? name = null, string? preferredUsername = null)
    {
        var claims = new List<Claim> { new("sub", subject) };
        if (name is not null) claims.Add(new Claim("name", name));
        if (preferredUsername is not null) claims.Add(new Claim("preferred_username", preferredUsername));
        if (_provider == "Keycloak")
        {
            var resources = new Dictionary<string, object> { [keycloakClient ?? ClientId] = new { roles } };
            claims.Add(new Claim("resource_access", JsonSerializer.Serialize(resources), JsonClaimValueTypes.Json));
        }
        else
        {
            claims.AddRange(roles.Select(role => new Claim("roles", role)));
        }
        if (injectCapability)
        {
            claims.Add(new Claim("runtime-knowledge:capability", "read"));
            claims.Add(new Claim("runtime-knowledge:capability", "manage"));
        }

        using var wrong = wrongSignature ? RSA.Create(2048) : null;
        var key = wrong is null ? _signingKey : new RsaSecurityKey(wrong) { KeyId = _signingKey.KeyId };
        var now = DateTime.UtcNow;
        var token = new JwtSecurityToken(issuer ?? Issuer, audience ?? Audience, claims,
            now.AddHours(-2), expired ? now.AddHours(-1) : now.AddHours(1),
            new SigningCredentials(key, SecurityAlgorithms.RsaSha256));
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            new JwtSecurityTokenHandler().WriteToken(token));
        return client;
    }

    public Task<HttpResponseMessage> PostAnnotationAsync(HttpClient client) =>
        client.PostAsJsonAsync("/api/contributions/annotations",
            new CreateAnnotation(_scenario.A, "businessExplanation", "Created by verified fixture contributor."));

    public async Task<int> AnnotationCountAsync()
    {
        using var reader = ClientWithToken(["ReadKnowledgeGraph"]);
        using var response = await reader.PostAsJsonAsync("/api/entities/detail", new EntityDetailRequest(_scenario.A));
        response.EnsureSuccessStatusCode();
        var detail = (await response.Content.ReadFromJsonAsync<EntityDetail>(WorkspaceJson.Options))!;
        return detail.Annotations.Count;
    }

    /// <summary>Fails the scenario if it observed a status the spec does not declare (ADR 0016).</summary>
    public async ValueTask DisposeAsync()
    {
        IReadOnlyList<string> undeclared;
        try
        {
            using var client = _factory.CreateClient();
            var spec = JsonNode.Parse(await client.GetStringAsync("/api/openapi/v1.json"))!;
            undeclared = ResponseConformance.Undeclared(_observed.Where(o => o.Route != "/api/openapi/v1.json"), spec);
        }
        finally
        {
            await _factory.DisposeAsync();
            _rsa.Dispose();
            await _scenario.DisposeAsync();
        }
        if (undeclared.Count > 0) throw new UndeclaredResponseException(undeclared);
    }
}
