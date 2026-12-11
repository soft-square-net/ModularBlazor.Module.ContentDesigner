using Ardalis.Specification;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.UseCases;

/// <summary>The view commands (V1) as the API runs them: the base as it was when a view was copied comes from the revisions.</summary>
public class ViewCommandsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly IReadRepository<PostDesign> _reads = Substitute.For<IReadRepository<PostDesign>>();
    private readonly IReadRepository<PostDesignRevision> _revisions = Substitute.For<IReadRepository<PostDesignRevision>>();

    [Fact]
    public async Task The_comparison_finds_the_base_as_it_was_in_an_earlier_revision()
    {
        // Created (Desktop copied from Mobile), then Mobile hides the headline and drops the author.
        var design = PostDesign.Create(7, "pub-7", "post.news", 2, Samples.Design(), null, "editor-1", TestClock.Start);
        var mobile = design.Draft.Mobile with
        {
            Placements = [.. design.Draft.Mobile.AllPlacements.Where(p => p.Part != "prop:author").Select(p => p.Part == "prop:headline" ? p with { Hidden = true } : p)]
        };
        design.ReplaceDraft(design.Draft with { Mobile = mobile }, "editor-1", TestClock.Start.AddMinutes(1));
        _reads.FirstOrDefaultAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>()).Returns(design);
        _revisions.ListAsync(Arg.Any<ISpecification<PostDesignRevision>>(), Arg.Any<CancellationToken>()).Returns([.. design.Recorded]);

        var result = await new CompareViewWithBaseHandler(_reads, _revisions).Handle(new CompareViewWithBaseQuery(7, ViewKind.Desktop), Ct);

        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors));
        result.Value.AncestorFound.ShouldBeTrue();
        result.Value.Changes.Select(c => c.Id).ShouldBe(["placement:prop:headline/hidden", "placement:prop:author/presence"], ignoreOrder: true);
    }

    [Fact]
    public async Task Without_the_revision_the_comparison_is_of_the_view_and_its_base_now()
    {
        var design = PostDesign.Create(7, "pub-7", "post.news", 2, Samples.Design(), null, "editor-1", TestClock.Start);
        var mobile = design.Draft.Mobile with { Placements = [.. design.Draft.Mobile.AllPlacements.Where(p => p.Part != "prop:author")] };
        design.ReplaceDraft(design.Draft with { Mobile = mobile }, "editor-1", TestClock.Start.AddMinutes(1));
        _reads.FirstOrDefaultAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>()).Returns(design);
        _revisions.ListAsync(Arg.Any<ISpecification<PostDesignRevision>>(), Arg.Any<CancellationToken>()).Returns([]);

        var result = await new CompareViewWithBaseHandler(_reads, _revisions).Handle(new CompareViewWithBaseQuery(7, ViewKind.Desktop), Ct);

        result.Value.AncestorFound.ShouldBeFalse();
        result.Value.Changes.ShouldContain(c => c.Id == "placement:prop:author/presence");
    }
}
