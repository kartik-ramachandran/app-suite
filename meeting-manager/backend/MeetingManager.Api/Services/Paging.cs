namespace MeetingManager.Api.Services;

/// <summary>
/// Optional <c>skip</c>/<c>take</c> for list endpoints. They return a plain JSON
/// array as they always have, so without parameters a caller gets the first
/// <see cref="DefaultTake"/> rows rather than an unbounded read.
/// </summary>
public static class Paging
{
    public const int DefaultTake = 500;
    public const int MaxTake = 500;

    public static (int Skip, int Take) Clamp(int skip, int take) =>
        (Math.Max(0, skip), take <= 0 ? DefaultTake : Math.Min(take, MaxTake));

    /// <summary>Apply to an ordered query, last: after Where, OrderBy and any Select.</summary>
    public static IQueryable<T> Page<T>(this IQueryable<T> query, int skip, int take)
    {
        (skip, take) = Clamp(skip, take);
        return query.Skip(skip).Take(take);
    }
}
