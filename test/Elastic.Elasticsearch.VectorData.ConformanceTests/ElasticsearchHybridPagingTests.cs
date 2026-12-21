// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using Elastic.Elasticsearch.VectorData.ConformanceTests.Support;

using Microsoft.Extensions.VectorData;

using Xunit;

namespace Elastic.Elasticsearch.VectorData.ConformanceTests;

// Pages of a hybrid search whose text ranks the records in the reverse order of the vector: each record is on one page only.
public class ElasticsearchHybridPagingTests(ElasticsearchFixture fixture) : IClassFixture<ElasticsearchFixture>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private const int Count = 11;

    private static VectorStoreCollectionDefinition Definition => new()
    {
        Properties =
        [
            new VectorStoreKeyProperty("Key", typeof(string)),
            new VectorStoreDataProperty("Text", typeof(string)) { IsFullTextIndexed = true },
            new VectorStoreVectorProperty("Vector", typeof(ReadOnlyMemory<float>), 4) { DistanceFunction = DistanceFunction.EuclideanDistance, IndexKind = IndexKind.Flat }
        ]
    };

    [Fact]
    public async Task The_pages_of_a_hybrid_search_hold_every_record_once()
    {
        var collection = fixture.TestStore.DefaultVectorStore.GetDynamicCollection(fixture.TestStore.AdjustCollectionName("hybrid_pages"), Definition);
        await collection.EnsureCollectionDeletedAsync(Cancellation);
        await collection.EnsureCollectionExistsAsync(Cancellation);

        // R1 is the nearest to the query vector and the last for the keyword, R11 the farthest and the first: the texts have the
        // same length, and the keyword more times in each.
        await collection.UpsertAsync(Enumerable.Range(1, Count).Select(i => new Dictionary<string, object?>
        {
            ["Key"] = $"R{i}",
            ["Text"] = string.Join(" ", Enumerable.Repeat("apple", i).Concat(Enumerable.Repeat("pear", Count - i))),
            ["Vector"] = new ReadOnlyMemory<float>(new float[] { 1, i * 0.1f, 0, 0 })
        }).ToList(), Cancellation);
        await ElasticsearchTestStore.Instance.RefreshAsync(collection.Name);

        var keys = new List<string>();
        for (var skip = 0; skip < Count; skip += 10)
        {
            var page = await ((IKeywordHybridSearchable<Dictionary<string, object?>>)collection).HybridSearchAsync(new ReadOnlyMemory<float>(new float[] { 1, 0, 0, 0 }), ["apple"], top: 10, new() { Skip = skip }, Cancellation)
                .ToListAsync(Cancellation);
            keys.AddRange(page.Select(r => (string)r.Record["Key"]!));
        }

        Assert.Equal(Enumerable.Range(1, Count).Select(i => $"R{i}").OrderBy(key => key, StringComparer.Ordinal), keys.OrderBy(key => key, StringComparer.Ordinal));
    }

    // The pages stay inside the window of 100 results that every page ranks: a page past it throws before any request.
    [Theory]
    [InlineData(101, 0, "top")]
    [InlineData(10, 91, "options.Skip")]
    public async Task A_page_past_the_window_of_a_hybrid_search_throws(int top, int skip, string parameter)
    {
        var collection = (IKeywordHybridSearchable<Dictionary<string, object?>>)fixture.TestStore.DefaultVectorStore.GetDynamicCollection(
            fixture.TestStore.AdjustCollectionName("hybrid_window"), Definition);

        var exception = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => collection.HybridSearchAsync(new ReadOnlyMemory<float>(new float[] { 1, 0, 0, 0 }), ["apple"], top, new() { Skip = skip }, Cancellation)
                .ToListAsync(Cancellation).AsTask());

        Assert.Equal(parameter, exception.ParamName);
    }
}
