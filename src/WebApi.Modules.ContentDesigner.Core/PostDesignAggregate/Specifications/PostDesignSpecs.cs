namespace soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate.Specifications;

public sealed class DesignByPostSpec : SingleResultSpecification<PostDesign>
{
    public DesignByPostSpec(int postId) => Query.Where(d => d.PostId == postId);
}

public sealed class DesignByPublicIdSpec : SingleResultSpecification<PostDesign>
{
    public DesignByPublicIdSpec(string publicId) => Query.Where(d => d.PublicId == publicId).AsNoTracking();
}

/// <summary>The published designs after one (by id), the oldest first: a batch of the field rules backfill.</summary>
public sealed class PublishedDesignsAfterSpec : Specification<PostDesign>
{
    public PublishedDesignsAfterSpec(int after, int take) =>
        Query.Where(d => d.Published != null && d.Id > after).OrderBy(d => d.Id).Take(take).AsNoTracking();
}

/// <summary>One page of designs, the latest change first; optionally of one kind.</summary>
public sealed class DesignsPageSpec : Specification<PostDesign>
{
    public DesignsPageSpec(int page, int pageSize, string? kind)
    {
        if (!string.IsNullOrWhiteSpace(kind)) Query.Where(d => d.Kind == kind);
        Query.OrderByDescending(d => d.UpdatedAt).ThenByDescending(d => d.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .AsNoTracking();
    }
}
