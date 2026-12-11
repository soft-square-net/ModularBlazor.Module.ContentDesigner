using System.Linq.Expressions;
using soft.square.net.WebApi.Contracts.Lookups;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.Web.Lookups;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Web;

/// <summary>
/// The declarations of <c>contentdesigner.templates</c> and <c>contentdesigner.template-tags</c>. The host's engine (search, paging, take + 1, keys) is the
/// platform's and is tested there; here: what ContentDesigner declares, and that its expressions read the right fields.
/// </summary>
public sealed class ContentDesignerLookupsRegister
{
    private readonly Recorder _lookups = new();

    public ContentDesignerLookupsRegister() => new ContentDesignerLookups().Register(_lookups);

    [Fact]
    public void DeclaresTheTemplatesLookup()
    {
        var templates = _lookups.Definitions[0];
        templates.Name.ShouldBe("templates");
        templates.Entity.ShouldBe(typeof(TemplateLookupRow));
        templates.HasSource.ShouldBeTrue();
        templates.FoldArabic.ShouldBeTrue(); // "اخبار" finds "أخبار"
        templates.SearchOn.ShouldBe(["NameAr", "Name", "Kind", "Tags", "Description", "DescriptionEn"]);
        // A cascade under the post kind picked from DynamicFields.
        templates.Parent.ShouldBe("Kind");
        templates.Filters.ShouldBe(new (string, string?)[]
        {
            ("Kind", "dynamicfields.post-kinds"), ("PostKind", "dynamicfields.post-kinds"), ("IsDefault", null),
            ("Tags", "contentdesigner.template-tags"), ("Origin", null)
        });
        templates.Columns.ShouldBe(["Kind", "IsDefault", "Tags", "Description", "PreviewUrl", "Origin", "NameEn", "DescriptionEn"]);
        templates.Displays.ShouldBe(new Dictionary<string, string> { ["PreviewUrl"] = "hidden", ["NameEn"] = "hidden", ["DescriptionEn"] = "hidden" });
        // Arabic labels for what the library shows.
        templates.Labels.ShouldContain(("Tags", "ar", "الوسوم"));
        templates.Labels.ShouldContain(("Origin", "ar", "المصدر"));
        // Like GET /document-templates.
        templates.Permission.ShouldBe(ContentDesignerPermissions.Read);
        templates.Label.ShouldBe("Document templates");
    }

    [Fact]
    public void DeclaresTheTemplateTagsLookup()
    {
        var tags = _lookups.Definitions[1];
        tags.Name.ShouldBe("template-tags");
        tags.Entity.ShouldBe(typeof(TemplateTagLookupRow));
        tags.HasSource.ShouldBeTrue();
        tags.FoldArabic.ShouldBeTrue();
        tags.SearchOn.ShouldBe(["Tag"]);
        tags.Columns.ShouldBe(["Templates"]);
        tags.Permission.ShouldBe(ContentDesignerPermissions.Read);
        _lookups.Definitions.Count.ShouldBe(2);
        ("contentdesigner." + tags.Name).ShouldBe(ContentDesignerLookups.TemplateTagsLookup);
    }

    [Fact]
    public void TheTextIsArabicFirst()
    {
        var templates = _lookups.Definitions[0];
        var row = new TemplateLookupRow { Id = 4, Name = "Long read", NameAr = "قراءة طويلة" };
        var english = new TemplateLookupRow { Id = 5, Name = "Breaking" };

        templates.Key!.Compile().DynamicInvoke(row).ShouldBe(4);
        templates.Text!.Compile().DynamicInvoke(row).ShouldBe("قراءة طويلة");
        templates.Texts["ar"].Compile().DynamicInvoke(row).ShouldBe("قراءة طويلة");
        templates.Texts["en"].Compile().DynamicInvoke(row).ShouldBe("Long read");
        // Without an Arabic name, the name shows in Arabic too.
        templates.Texts["ar"].Compile().DynamicInvoke(english).ShouldBe("Breaking");
        templates.Order!.Compile().DynamicInvoke(row).ShouldBe("Long read");
    }

    [Fact]
    public void TheParentFiltersAndColumnsAreProperties()
    {
        foreach (var lookup in _lookups.Definitions)
            foreach (var property in lookup.Columns.Concat(lookup.SearchOn).Concat(lookup.Filters.Select(f => f.Property))
                         .Concat(lookup.Parent is { } parent ? [parent] : []))
                lookup.Entity.GetProperty(property).ShouldNotBeNull(property);
    }

    [Theory]
    [InlineData("/api/storage/items/{id}/content", "/api/storage/items/", "/content")]
    [InlineData("/api/storage/public/acme/{id}", "/api/storage/public/acme/", "")]
    [InlineData(null, "/api/storage/items/", "/content")]
    public void ThePreviewAddressFollowsTheAssetTemplate(string? template, string before, string after) =>
        TemplateLookupRow.PreviewAddress(template).ShouldBe((before, after));

    public sealed class Definition(string name, Type entity)
    {
        public string Name { get; } = name;
        public Type Entity { get; } = entity;
        public LambdaExpression? Key { get; set; }
        public LambdaExpression? Text { get; set; }
        public LambdaExpression? Order { get; set; }
        public Dictionary<string, LambdaExpression> Texts { get; } = [];
        public bool HasSource { get; set; }
        public bool FoldArabic { get; set; }
        public Dictionary<string, string> Displays { get; } = [];
        public List<(string Property, string Culture, string Label)> Labels { get; } = [];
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
        public ILookupDefinitionBuilder<T> Text(string culture, Expression<Func<T, string>> text) { d.Texts[culture] = text; return this; }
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
        public ILookupDefinitionBuilder<T> Source(Func<IServiceProvider, IQueryable<T>> source) { d.HasSource = true; return this; }
        public ILookupDefinitionBuilder<T> FieldLabel(string property, string culture, string label) { d.Labels.Add((property, culture, label)); return this; }
        public ILookupDefinitionBuilder<T> ColumnDisplay(string property, string display) { d.Displays[property] = display; return this; }
        public ILookupDefinitionBuilder<T> FoldArabic() { d.FoldArabic = true; return this; }
    }
}
