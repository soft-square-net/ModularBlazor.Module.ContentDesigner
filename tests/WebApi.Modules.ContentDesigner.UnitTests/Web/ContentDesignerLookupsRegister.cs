using System.Linq.Expressions;
using soft.square.net.WebApi.Contracts.Lookups;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.Web.Lookups;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Web;

/// <summary>
/// The declaration of <c>contentdesigner.templates</c>. The host's engine (search, paging, take + 1, keys) is the
/// platform's and is tested there; here: what ContentDesigner declares, and that its expressions read the right fields.
/// </summary>
public sealed class ContentDesignerLookupsRegister
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);
    private readonly Recorder _lookups = new();

    public ContentDesignerLookupsRegister() => new ContentDesignerLookups().Register(_lookups);

    [Fact]
    public void DeclaresTheTemplatesLookup()
    {
        var templates = _lookups.Definitions.ShouldHaveSingleItem();
        templates.Name.ShouldBe("templates");
        templates.Entity.ShouldBe(typeof(DocumentTemplate));
        templates.SearchOn.ShouldBe(["Name", "Kind"]);
        // A cascade under the post kind picked from DynamicFields.
        templates.Parent.ShouldBe("Kind");
        templates.Filters.ShouldBe(new (string, string?)[] { ("Kind", "dynamicfields.post-kinds"), ("IsDefault", null) });
        templates.Columns.ShouldBe(["Kind", "IsDefault"]);
        // Like GET /document-templates.
        templates.Permission.ShouldBe(ContentDesignerPermissions.Read);
        templates.Label.ShouldBe("Document templates");
    }

    [Fact]
    public void TheKeyIsTheIdAndTheTextIsTheName()
    {
        var templates = _lookups.Definitions.Single();
        var news = DocumentTemplate.Create("خبر عاجل", null, "post.news", 2, DesignViews.Starter, "desk", Now);

        templates.Key!.Compile().DynamicInvoke(news).ShouldBe(news.Id);
        templates.Text!.Compile().DynamicInvoke(news).ShouldBe("خبر عاجل");
        templates.Order!.Compile().DynamicInvoke(news).ShouldBe("خبر عاجل");
    }

    [Fact]
    public void TheParentAndColumnsAreProperties()
    {
        var templates = _lookups.Definitions.Single();
        foreach (var property in templates.Columns.Append(templates.Parent!).Concat(templates.SearchOn))
            typeof(DocumentTemplate).GetProperty(property).ShouldNotBeNull(property);
    }

    public sealed class Definition(string name, Type entity)
    {
        public string Name { get; } = name;
        public Type Entity { get; } = entity;
        public LambdaExpression? Key { get; set; }
        public LambdaExpression? Text { get; set; }
        public LambdaExpression? Order { get; set; }
        public string[] SearchOn { get; set; } = [];
        public string? Parent { get; set; }
        public List<(string Property, string? ValueLookup)> Filters { get; } = [];
        public string[] Columns { get; set; } = [];
        public string? Permission { get; set; }
        public string? Label { get; set; }
    }

    /// <summary>Records the builder calls (the host's builder is internal to the platform).</summary>
    private sealed class Recorder : ILookupBuilder
    {
        public List<Definition> Definitions { get; } = [];

        public ILookupDefinitionBuilder<T> For<T>(string name) where T : class
        {
            var definition = new Definition(name, typeof(T));
            Definitions.Add(definition);
            return new Builder<T>(definition);
        }
    }

    private sealed class Builder<T>(Definition d) : ILookupDefinitionBuilder<T> where T : class
    {
        public ILookupDefinitionBuilder<T> Key<TKey>(Expression<Func<T, TKey>> key) { d.Key = key; return this; }
        public ILookupDefinitionBuilder<T> Text(Expression<Func<T, string>> text) { d.Text = text; return this; }
        public ILookupDefinitionBuilder<T> Text(string culture, Expression<Func<T, string>> text) => this;
        public ILookupDefinitionBuilder<T> TextField(string property) => this;
        public ILookupDefinitionBuilder<T> Render(Func<LookupItem, string> render) => this;
        public ILookupDefinitionBuilder<T> SearchOn(params string[] properties) { d.SearchOn = properties; return this; }
        public ILookupDefinitionBuilder<T> Where(Expression<Func<T, bool>> predicate) => this;
        public ILookupDefinitionBuilder<T> OrderBy<TValue>(Expression<Func<T, TValue>> order, bool descending = false) { d.Order = order; return this; }
        public ILookupDefinitionBuilder<T> ParentField(string property) { d.Parent = property; return this; }
        public ILookupDefinitionBuilder<T> Hierarchy(string parentProperty, string? leafProperty = null) => this;
        public ILookupDefinitionBuilder<T> FilterOn(string property, string? label = null, string? valueLookup = null) { d.Filters.Add((property, valueLookup)); return this; }
        public ILookupDefinitionBuilder<T> Columns(params string[] properties) { d.Columns = properties; return this; }
        public ILookupDefinitionBuilder<T> Permission(string permission) { d.Permission = permission; return this; }
        public ILookupDefinitionBuilder<T> Label(string label, string? description = null) { d.Label = label; return this; }
        public ILookupDefinitionBuilder<T> Source(Func<IServiceProvider, IQueryable<T>> source) => this;
        public ILookupDefinitionBuilder<T> FieldLabel(string property, string culture, string label) => this;
        public ILookupDefinitionBuilder<T> ColumnDisplay(string property, string display) => this;
    }
}
