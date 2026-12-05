using System.Linq.Expressions;

using Elastic.Elasticsearch.VectorData.ConformanceTests.Support;

using Microsoft.Extensions.VectorData;

using Xunit;

namespace Elastic.Elasticsearch.VectorData.ConformanceTests;

// Filters the conformance tests do not write, found by fuzzing the connector: each filter must return the records C# returns for it.
public class ElasticsearchFilterTranslationTests(ElasticsearchFilterTranslationTests.Fixture fixture) : IClassFixture<ElasticsearchFilterTranslationTests.Fixture>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    // A nullable property compared with a value: C# writes the value as Convert(constant, T?).
    public static TheoryData<string> NullableComparisons => [.. NullableFilters.Keys];

    private static readonly Dictionary<string, Expression<Func<Record, bool>>> NullableFilters = new()
    {
        ["NI == 0"] = r => r.NI == 0,
        ["0 == NI"] = r => 0 == r.NI,
        ["NI != 0"] = r => r.NI != 0,
        ["NI == captured int"] = CapturedInt(),
        ["NI > -1"] = r => r.NI > -1,
        ["ND == 0d"] = r => r.ND == 0d,
        ["NB == true"] = r => r.NB == true,
        ["int?[] Contains NI"] = r => new int?[] { 0 }.Contains(r.NI),
        ["double?[] Contains ND"] = r => new double?[] { 0d }.Contains(r.ND),
        ["bool?[] Contains NB"] = r => new bool?[] { true }.Contains(r.NB),
    };

    [Theory]
    [MemberData(nameof(NullableComparisons))]
    public Task Nullable_property_compared_with_a_value(string filter) => TestAsync(NullableFilters[filter]);

    // A comparison with the value on the left (ES-FZ-2): 0 <= r.D is r.D >= 0.
    public static TheoryData<string> ReversedComparisons => [.. ReversedFilters.Keys];

    private static readonly Dictionary<string, Expression<Func<Record, bool>>> ReversedFilters = new()
    {
        ["0 <= D"] = r => 0d <= r.D,
        ["0 < D"] = r => 0d < r.D,
        ["0 >= D"] = r => 0d >= r.D,
        ["0 > D"] = r => 0d > r.D,
        ["-1 < NI"] = r => -1 < r.NI,
    };

    [Theory]
    [MemberData(nameof(ReversedComparisons))]
    public Task Comparison_with_the_value_on_the_left(string filter) => TestAsync(ReversedFilters[filter]);

    // null in the values of a Contains (ES-FZ-5): the records where the property is null.
    public static TheoryData<string> ContainsNull => [.. ContainsNullFilters.Keys];

    private static readonly Dictionary<string, Expression<Func<Record, bool>>> ContainsNullFilters = new()
    {
        ["int?[] { null } Contains NI"] = r => new int?[] { null }.Contains(r.NI),
        ["int?[] { null, 0 } Contains NI"] = r => new int?[] { null, 0 }.Contains(r.NI),
        ["captured int?[] { null, 1 } Contains NI"] = CapturedArrayWithNull(),
        ["!int?[] { null } Contains NI"] = r => !new int?[] { null }.Contains(r.NI),
    };

    [Theory]
    [MemberData(nameof(ContainsNull))]
    public Task Contains_with_null(string filter) => TestAsync(ContainsNullFilters[filter]);

    private static Expression<Func<Record, bool>> CapturedArrayWithNull()
    {
        int?[] values = [null, 1];
        return r => values.Contains(r.NI);
    }

    // A filter on the key (ES-FZ-6): the key of a document is its _id.
    public static TheoryData<string> KeyComparisons => [.. KeyFilters.Keys];

    private static readonly Dictionary<string, Expression<Func<Record, bool>>> KeyFilters = new()
    {
        ["Key == k3"] = r => r.Key == "k3",
        ["Key != k3"] = r => r.Key != "k3",
        ["string[] Contains Key"] = r => new[] { "k1", "k2" }.Contains(r.Key),
        ["Key == k3 && D > 0"] = r => r.Key == "k3" && r.D > 0,
    };

    [Theory]
    [MemberData(nameof(KeyComparisons))]
    public Task Key_compared_with_a_value(string filter) => TestAsync(KeyFilters[filter]);

    [Theory]
    [MemberData(nameof(KeyComparisons))]
    public async Task Key_compared_with_a_value_in_a_search(string filter)
    {
        var expected = Fixture.Records.Where(KeyFilters[filter].Compile()).Select(r => r.Key).Order().ToList();

        var actual = (await fixture.Collection.SearchAsync(new ReadOnlyMemory<float>([1, 0, 0, 0]), top: 10, new() { Filter = KeyFilters[filter] }, Cancellation)
            .ToListAsync(Cancellation)).Select(r => r.Record.Key).Order().ToList();

        Assert.Equal(expected, actual);
    }

    // <, <=, > and >= with null (ES-FZ-8): in C# always false, so no record; the negation, every record.
    public static TheoryData<string> NullComparisons => [.. NullComparisonFilters.Keys];

    private static readonly Dictionary<string, Expression<Func<Record, bool>>> NullComparisonFilters = NullComparisonFiltersOf(null);

    private static Dictionary<string, Expression<Func<Record, bool>>> NullComparisonFiltersOf(int? none) => new()
    {
        ["NI < null"] = r => r.NI < none,
        ["NI <= null"] = r => r.NI <= none,
        ["NI > null"] = r => r.NI > none,
        ["NI >= null"] = r => r.NI >= none,
        ["null < NI"] = r => none < r.NI,
        ["!(NI < null)"] = r => !(r.NI < none),
    };

    [Theory]
    [MemberData(nameof(NullComparisons))]
    public Task Comparison_with_null(string filter) => TestAsync(NullComparisonFilters[filter]);

    // A date on the whole second (ES-FZ-9): the filter must not take the whole second, nor round the bound of a range to its end.
    private static readonly DateTimeOffset WholeSecond = new(2024, 6, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTime WholeSecondUtc = new(2024, 6, 1, 10, 0, 0, DateTimeKind.Utc);

    public static TheoryData<string> DateComparisons => [.. DateFilters.Keys];

    private static readonly Dictionary<string, Expression<Func<Record, bool>>> DateFilters = new()
    {
        ["Dto == whole second"] = r => r.Dto == WholeSecond,
        ["Dto != whole second"] = r => r.Dto != WholeSecond,
        ["Dto > whole second"] = r => r.Dto > WholeSecond,
        ["Dto <= whole second"] = r => r.Dto <= WholeSecond,
        ["Dt == whole second"] = r => r.Dt == WholeSecondUtc,
        ["Dt > whole second"] = r => r.Dt > WholeSecondUtc,
    };

    [Theory]
    [MemberData(nameof(DateComparisons))]
    public Task Date_on_the_whole_second(string filter) => TestAsync(DateFilters[filter]);

    private static Expression<Func<Record, bool>> CapturedInt()
    {
        var zero = 0;
        return r => r.NI == zero;
    }

    // The keys of the records the filter returns, against the keys of the records C# returns for it.
    private async Task TestAsync(Expression<Func<Record, bool>> filter)
    {
        var expected = Fixture.Records.Where(filter.Compile()).Select(r => r.Key).Order().ToList();

        var actual = (await fixture.Collection.GetAsync(filter, top: 100, cancellationToken: Cancellation).ToListAsync(Cancellation))
            .Select(r => r.Key).Order().ToList();

        Assert.Equal(expected, actual);
    }

    public sealed class Record
    {
        [VectorStoreKey]
        public string Key { get; set; } = "";

        [VectorStoreData(IsIndexed = true)]
        public int? NI { get; set; }

        [VectorStoreData(IsIndexed = true)]
        public double? ND { get; set; }

        [VectorStoreData(IsIndexed = true)]
        public bool? NB { get; set; }

        [VectorStoreData(IsIndexed = true)]
        public double D { get; set; }

        [VectorStoreData(IsIndexed = true)]
        public DateTimeOffset Dto { get; set; }

        [VectorStoreData(IsIndexed = true)]
        public DateTime Dt { get; set; }

        [VectorStoreVector(4)]
        public ReadOnlyMemory<float> Vector { get; set; }
    }

    public sealed class Fixture : IAsyncLifetime
    {
        internal static readonly Record[] Records =
        [
            new() { Key = "k0", Dto = WholeSecond.AddMilliseconds(0), Dt = WholeSecondUtc.AddMilliseconds(0), NI = 0, ND = 0d, NB = true, D = -0.25, Vector = new float[] { 1, 0, 0, 0 } },
            new() { Key = "k1", Dto = WholeSecond.AddMilliseconds(123), Dt = WholeSecondUtc.AddMilliseconds(123), NI = 1, ND = 1d, NB = false, D = 0, Vector = new float[] { 0, 1, 0, 0 } },
            new() { Key = "k2", Dto = WholeSecond.AddMilliseconds(1000), Dt = WholeSecondUtc.AddMilliseconds(1000), NI = -2, ND = -2d, NB = true, D = 0.5, Vector = new float[] { 0, 0, 1, 0 } },
            new() { Key = "k3", Dto = WholeSecond.AddMilliseconds(999), Dt = WholeSecondUtc.AddMilliseconds(999), NI = null, ND = null, NB = null, D = 2, Vector = new float[] { 0, 0, 0, 1 } },
        ];

        public VectorStoreCollection<string, Record> Collection { get; private set; } = null!;

        public async ValueTask InitializeAsync()
        {
            await ElasticsearchTestStore.Instance.ReferenceCountingStartAsync();
            Collection = ElasticsearchTestStore.Instance.DefaultVectorStore.GetCollection<string, Record>("filtertranslation");
            await Collection.EnsureCollectionDeletedAsync();
            await Collection.EnsureCollectionExistsAsync();
            await Collection.UpsertAsync(Records);
            await ElasticsearchTestStore.Instance.RefreshAsync(Collection.Name);
        }

        public async ValueTask DisposeAsync()
        {
            Collection.Dispose();
            await ElasticsearchTestStore.Instance.ReferenceCountingStopAsync();
        }
    }
}
