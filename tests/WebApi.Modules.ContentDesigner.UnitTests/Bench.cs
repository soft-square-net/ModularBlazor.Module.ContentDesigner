using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using soft.square.net.ContentDesigner.Rendering;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Events;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests;

/// <summary>The design workbench over substituted ports: DynamicFields answers with the sample fields.</summary>
public static class Bench
{
    /// <summary>JSON-LD with a "&lt;/script&gt;" in it, to see it escaped in the page.</summary>
    public const string JsonLd = """
    {"@context":"https://schema.org","@type":"NewsArticle","headline":"Final </script> day","image":"https://news.example/a.jpg",
     "datePublished":"2026-11-20T09:00:00Z","author":{"@type":"Person","name":"Mona"}}
    """;

    /// <summary>The JSON-LD of a post without a main image.</summary>
    public const string JsonLdWithoutImage = """
    {"@context":"https://schema.org","@type":"NewsArticle","headline":"Final day","datePublished":"2026-11-20T09:00:00Z",
     "author":{"@type":"Person","name":"Mona"}}
    """;

    /// <summary>The samples are English: a draft without a culture renders in English here (the module's default is Arabic).</summary>
    public static ContentDesignerOptions Options { get; } = new() { SiteBaseUrl = "https://news.example", Studio = new StudioOptions { DefaultCulture = "en" } };

    /// <summary>DynamicFields answering with the sample fields (<paramref name="kind"/>: the post's kind, <see cref="Samples.Kind"/> by default).</summary>
    public static IFieldsApi Fields(string? jsonLd = JsonLd, IReadOnlyList<ContentIssue>? issues = null, FieldVersionInfo? kind = null)
    {
        var fields = Substitute.For<IFieldsApi>();
        fields.GetFieldVersionAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<FieldVersionInfo?>(call.ArgAt<string>(0).StartsWith("post.", StringComparison.Ordinal)
                ? kind ?? Samples.Kind
                : Samples.Block(call.ArgAt<string>(0))));
        fields.ValidateAsync(Arg.Any<JsonNode>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(issues ?? (IReadOnlyList<ContentIssue>)[]));
        fields.BuildJsonLdAsync(Arg.Any<JsonNode>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<IReadOnlyDictionary<string, RenderAsset>?>(),
                Arg.Any<IReadOnlyDictionary<string, string>?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(jsonLd is null ? null : new JsonLdResult(jsonLd, [])));
        return fields;
    }

    /// <summary>The rights over a caller, with the module's default settings.</summary>
    public static DesignRights Rights(IAccessScopes access, IContentApi content) =>
        new(access, content, Microsoft.Extensions.Options.Options.Create(Options));

    /// <summary>The publish gate over a NewsRoom that answers this (default: the deployment has none).</summary>
    public static PublishGate Gate(PostProjects? answer = null)
    {
        var newsRoom = Substitute.For<INewsRoomApi>();
        newsRoom.GetPostProjectsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(answer ?? PostProjects.Of(NewsRoomAnswer.NotInstalled)));
        return new PublishGate(newsRoom);
    }

    /// <summary>A caller who holds every permission everywhere.</summary>
    public static IAccessScopes AllowEverything(IAccessScopes access)
    {
        access.HasPermissionAsync(default!, default!, default).ReturnsForAnyArgs(Task.FromResult(true));
        access.HasPermissionAsync(default!, default).ReturnsForAnyArgs(Task.FromResult(true));
        return access;
    }

    /// <summary>A caller with exactly these grants: a permission on a scope.</summary>
    public static IAccessScopes Grants(params (string Permission, string Scope)[] grants)
    {
        var access = Substitute.For<IAccessScopes>();
        access.UserId.Returns("editor-1");
        access.HasPermissionAsync(default!, default!, default).ReturnsForAnyArgs(call => Task.FromResult(grants.Any(g =>
            g.Permission == call.ArgAt<string>(0) && ((IEnumerable<string>)call.Args()[1]).Contains(g.Scope, StringComparer.OrdinalIgnoreCase))));
        // Held in some scope (the tenant-wide check of the new studio permissions).
        access.HasPermissionAsync(default!, default).ReturnsForAnyArgs(call => Task.FromResult(grants.Any(g => g.Permission == call.ArgAt<string>(0))));
        return access;
    }

    public static IOrganizationApi Organization(IReadOnlyList<UnitName>? units = null, IReadOnlyList<UnitMemberName>? members = null)
    {
        var organization = Substitute.For<IOrganizationApi>();
        organization.ListUnitsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(units ?? []));
        organization.MembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(members ?? []));
        return organization;
    }

    public static PageRenderer Renderer() => new(new ServiceCollection().BuildServiceProvider(), NullLoggerFactory.Instance);

    /// <summary>The tenant the server resolved for the request.</summary>
    public static ITenantContext Tenant(string id = "acme")
    {
        var tenant = Substitute.For<ITenantContext>();
        var info = new TenantInfo(id, id, TenantStatus.Active, [], "", "");
        tenant.Tenant.Returns(info);
        tenant.TenantId.Returns(id);
        tenant.Required.Returns(info);
        return tenant;
    }

    /// <summary>The design events over an outbox that only records what is published.</summary>
    public static DesignEvents Events(IIntegrationEvents? outbox = null) => new(outbox ?? Substitute.For<IIntegrationEvents>());

    /// <summary>Keywords and Taxonomies that name these concepts and terms (by default none: neither is installed).</summary>
    public static ITermsApi Terms(IEnumerable<TermInfo>? concepts = null, IEnumerable<TermInfo>? terms = null)
    {
        var api = Substitute.For<ITermsApi>();
        var byConcept = (concepts ?? []).ToDictionary(c => c.Id, StringComparer.Ordinal);
        var byTerm = (terms ?? []).ToDictionary(t => t.Id, StringComparer.Ordinal);
        api.ConceptsAsync(default!, default, default).ReturnsForAnyArgs(call => Task.FromResult<IReadOnlyDictionary<string, TermInfo>>(
            call.ArgAt<IReadOnlyCollection<string>>(0).Where(byConcept.ContainsKey).ToDictionary(id => id, id => byConcept[id], StringComparer.Ordinal)));
        api.TermsAsync(default!, default).ReturnsForAnyArgs(call => Task.FromResult<IReadOnlyDictionary<string, TermInfo>>(
            call.ArgAt<IReadOnlyCollection<string>>(0).Where(byTerm.ContainsKey).ToDictionary(id => id, id => byTerm[id], StringComparer.Ordinal)));
        return api;
    }

    public static DesignWorkbench Workbench(IFieldsApi? fields = null, IReadRepository<BlockTemplate>? blockTemplates = null,
        ContentDesignerOptions? options = null, ITenantContext? tenant = null, ITermsApi? terms = null,
        IContentApi? content = null, IBrandingApi? branding = null)
    {
        if (blockTemplates is null)
        {
            blockTemplates = Substitute.For<IReadRepository<BlockTemplate>>();
            blockTemplates.ListAsync(Arg.Any<Ardalis.Specification.ISpecification<BlockTemplate>>(), Arg.Any<CancellationToken>()).Returns([]);
        }
        return new(fields ?? Fields(), blockTemplates, Microsoft.Extensions.Options.Options.Create(options ?? Options), Renderer(), tenant ?? Tenant(), terms ?? Terms(), content, branding);
    }
}
