namespace soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate.Specifications;

/// <summary>A revision without its views: what the history lists.</summary>
public sealed record DesignRevisionHead(int Id, int Number, string Kind, int KindVersion, int DesignVersion, int? PublishedVersion,
    int? RestoredFrom, int? TemplateId, string By, DateTimeOffset At);

/// <summary>One page of a post's design revisions, the newest first, without their views.</summary>
public sealed class RevisionHeadsPageSpec : Specification<PostDesignRevision, DesignRevisionHead>
{
    public RevisionHeadsPageSpec(int postId, int page, int pageSize)
    {
        Query.Where(r => r.PostId == postId)
            .OrderByDescending(r => r.Number)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .AsNoTracking();
        Query.Select(r => new DesignRevisionHead(r.Id, r.Number, r.Kind, r.KindVersion, r.DesignVersion, r.PublishedVersion,
            r.RestoredFrom, r.TemplateId, r.By, r.At));
    }
}

/// <summary>All of a post's design revisions (to count them).</summary>
public sealed class RevisionsOfPostSpec : Specification<PostDesignRevision>
{
    public RevisionsOfPostSpec(int postId) => Query.Where(r => r.PostId == postId).AsNoTracking();
}

/// <summary>One revision of a post's design, by its number.</summary>
public sealed class RevisionByNumberSpec : SingleResultSpecification<PostDesignRevision>
{
    public RevisionByNumberSpec(int postId, int number)
    {
        (PostId, Number) = (postId, number);
        Query.Where(r => r.PostId == postId && r.Number == number).AsNoTracking();
    }

    public int PostId { get; }
    public int Number { get; }
}

/// <summary>A revision as the retention reads it.</summary>
public sealed record RevisionKey(int Id, int Number, string Kind);

/// <summary>A design's revisions as the retention reads them: number and kind, the newest first.</summary>
public sealed class RevisionKeysSpec : Specification<PostDesignRevision, RevisionKey>
{
    public RevisionKeysSpec(int designId)
    {
        Query.Where(r => r.PostDesignId == designId).OrderByDescending(r => r.Number).AsNoTracking();
        Query.Select(r => new RevisionKey(r.Id, r.Number, r.Kind));
    }
}

/// <summary>Revisions by id (the ones the retention drops).</summary>
public sealed class RevisionsByIdSpec : Specification<PostDesignRevision>
{
    public RevisionsByIdSpec(IReadOnlyCollection<int> ids) => Query.Where(r => ids.Contains(r.Id));
}
