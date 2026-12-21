// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;

using Elastic.Clients.Elasticsearch;
using Elastic.Elasticsearch.VectorData.ConformanceTests.Support;
using Elastic.Transport;

using Microsoft.Extensions.VectorData;

using Xunit;

namespace Elastic.Elasticsearch.VectorData.ConformanceTests;

// The scores of a search: the value of the distance function of the vector property, from the similarity of the index the
// connector creates for it.
public class ElasticsearchScoreTests(ElasticsearchFixture fixture) : IClassFixture<ElasticsearchFixture>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static ElasticsearchClient Client => ElasticsearchTestStore.Instance.Client;

    // Every distance function on an index the connector creates: the value of the function, and a threshold that keeps the record
    // on the better side of it. The functions of max_inner_product throw for a threshold, before any request.
    [Theory]
    [InlineData(DistanceFunction.CosineSimilarity, 1d, 0.6d, 0.8d)]
    [InlineData(DistanceFunction.CosineDistance, 0d, 0.4d, 0.2d)]
    [InlineData(DistanceFunction.DotProductSimilarity, 1d, 0.6d, 0.8d)]
    [InlineData(DistanceFunction.NegativeDotProductSimilarity, -1d, -0.6d, -0.8d)]
    [InlineData(MaxInnerProduct, 1d, 0.6d, 0.8d)]
    [InlineData(DistanceFunction.EuclideanDistance, 0d, 0.89d, 0.5d)]
    [InlineData(DistanceFunction.EuclideanSquaredDistance, 0d, 0.8d, 0.5d)]
    public async Task Every_distance_function_scores_an_index_the_connector_creates(string distanceFunction, double same, double other, double threshold)
    {
        var collection = await CreateCollectionAsync($"function_{distanceFunction}", distanceFunction, IndexKind.Flat, dimensions: 4);

        var results = await collection.SearchAsync(Vector(4, 1, 0), top: 2, cancellationToken: Cancellation).ToListAsync(Cancellation);
        Task<List<VectorSearchResult<Dictionary<string, object?>>>> SearchWithThresholdAsync()
            => collection.SearchAsync(Vector(4, 1, 0), top: 2, new() { ScoreThreshold = threshold }, Cancellation).ToListAsync(Cancellation).AsTask();

        Assert.Equal(["same", "other"], results.Select(r => r.Record["Key"]));
        Assert.Equal([same, other], results.Select(r => Math.Round(r.Score!.Value, 2)));
        if (distanceFunction is DistanceFunction.DotProductSimilarity or DistanceFunction.NegativeDotProductSimilarity or MaxInnerProduct)
        {
            var exception = await Assert.ThrowsAsync<NotSupportedException>(SearchWithThresholdAsync);
            Assert.Contains("max_inner_product", exception.Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(["same"], (await SearchWithThresholdAsync()).Select(r => r.Record["Key"]));
        }
    }

    // The index kinds that quantize the vectors: the read takes the similarity whatever the index options, and the scores are
    // close to the exact ones. bbq takes 64 dimensions or more, and int4 an even number. The vectors are dense, since int4 ranks
    // vectors of mostly zeros wrong. A refresh of Elasticsearch can come between the two records and put each in a segment of
    // its own, which quantizes it alone: the test writes them so too.
    [Theory]
    [InlineData("int8_hnsw", false)]
    [InlineData("int4_hnsw", false)]
    [InlineData("bbq_hnsw", false)]
    [InlineData("int8_flat", false)]
    [InlineData("int4_flat", false)]
    [InlineData("bbq_flat", false)]
    [InlineData("int8_hnsw", true)]
    [InlineData("int4_hnsw", true)]
    [InlineData("bbq_hnsw", true)]
    [InlineData("int8_flat", true)]
    [InlineData("int4_flat", true)]
    [InlineData("bbq_flat", true)]
    public async Task The_index_kinds_that_quantize_score_by_the_distance_function(string indexKind, bool twoSegments)
    {
        var collection = await CreateCollectionAsync($"kind_{indexKind}", DistanceFunction.CosineSimilarity, indexKind, dimensions: 64, twoSegments);

        var results = await collection.SearchAsync(DenseVector(64, 1, 0), top: 2, cancellationToken: Cancellation).ToListAsync(Cancellation);

        Assert.Equal(["same", "other"], results.Select(r => r.Record["Key"]));
        Assert.InRange(results[0].Score!.Value, 0.9, 1.1);
        Assert.InRange(results[1].Score!.Value, 0.5, 0.7);
    }

    // A short array of numbers comes from the dynamic mapping as float, not as a vector field: the search fails in Elasticsearch,
    // as with Elastic.SemanticKernel.Connectors.Elasticsearch 0.3.1.
    [Fact]
    public async Task A_float_field_from_the_dynamic_mapping_fails_the_search_in_Elasticsearch()
    {
        var name = fixture.TestStore.AdjustCollectionName("dynamic_float");
        await ElasticsearchRequests.CreateIndexAsync(Client, name, ElasticsearchRequests.TextIndex);
        await ElasticsearchRequests.WriteDocumentAsync(Client, name, "same");
        var collection = fixture.TestStore.DefaultVectorStore
            .GetDynamicCollection(name, Definition(DistanceFunction.CosineSimilarity, IndexKind.Flat, dimensions: 4));

        var exception = await Assert.ThrowsAsync<VectorStoreException>(
            () => collection.SearchAsync(Vector(4, 1, 0), top: 1, cancellationToken: Cancellation).ToListAsync(Cancellation).AsTask());

        Assert.Equal(400, (exception.InnerException as TransportException)?.ApiCallDetails?.HttpStatusCode);
    }

    // A vector field with index false has no similarity, and a kNN search on it fails in Elasticsearch: the collection does not take
    // it for a vector field with the similarity cosine, so the search goes to Elasticsearch, as on a float field.
    [Fact]
    public async Task A_vector_field_that_is_not_indexed_fails_the_search_in_Elasticsearch()
    {
        var name = fixture.TestStore.AdjustCollectionName(nameof(A_vector_field_that_is_not_indexed_fails_the_search_in_Elasticsearch));
        await ElasticsearchRequests.CreateIndexAsync(Client, name, /*lang=json,strict*/ """{"mappings":{"properties":{"vector":{"type":"dense_vector","dims":4,"index":false}}}}""");
        await ElasticsearchRequests.WriteDocumentAsync(Client, name, "same");
        using var collection = fixture.TestStore.DefaultVectorStore.GetDynamicCollection(name, Definition(DistanceFunction.EuclideanDistance, IndexKind.Flat, dimensions: 4));

        var exception = await Assert.ThrowsAsync<VectorStoreException>(
            () => collection.SearchAsync(Vector(4, 1, 0), top: 1, cancellationToken: Cancellation).ToListAsync(Cancellation).AsTask());

        Assert.Equal(400, (exception.InnerException as TransportException)?.ApiCallDetails?.HttpStatusCode);
    }

    // Names with a dot on an index the connector creates: the mapping expands them into objects, and a search with a filter
    // finds them.
    [Fact]
    public async Task Names_with_a_dot_search_an_index_the_connector_creates()
    {
        var collection = fixture.TestStore.DefaultVectorStore.GetCollection<string, DottedRecord>(
            fixture.TestStore.AdjustCollectionName(nameof(Names_with_a_dot_search_an_index_the_connector_creates)));
        await collection.EnsureCollectionDeletedAsync(Cancellation);
        await collection.EnsureCollectionExistsAsync(Cancellation);
        await collection.UpsertAsync(new DottedRecord { Key = "other", Price = 10m, Vector = new float[] { 0.6f, 0.8f, 0, 0 } }, Cancellation);
        await ElasticsearchTestStore.Instance.RefreshAsync(collection.Name);

        var result = await collection.SearchAsync(Vector(4, 1, 0), top: 1, new() { Filter = r => r.Price > 5m }, Cancellation).SingleAsync(Cancellation);

        Assert.Equal(0.6d, Math.Round(result.Score!.Value, 2));
    }

    // The stored vector is read as the floats the document holds: a threshold of 0 keeps the record whose vector is the query.
    [Fact]
    public async Task A_threshold_of_zero_keeps_the_record_whose_vector_is_the_query()
    {
        var query = new float[] { 0.1f, 0.2f, 0.3f, 0.4f };
        var collection = fixture.TestStore.DefaultVectorStore.GetDynamicCollection(
            fixture.TestStore.AdjustCollectionName("threshold_zero"), Definition(DistanceFunction.EuclideanDistance, IndexKind.Flat, dimensions: 4));
        await collection.EnsureCollectionDeletedAsync(Cancellation);
        await collection.EnsureCollectionExistsAsync(Cancellation);
        await collection.UpsertAsync(new Dictionary<string, object?> { ["Key"] = "same", ["Vector"] = new ReadOnlyMemory<float>(query) }, Cancellation);
        await ElasticsearchTestStore.Instance.RefreshAsync(collection.Name);

        var kept = await collection.SearchAsync(new ReadOnlyMemory<float>(query), top: 1, new() { ScoreThreshold = 0 }, Cancellation).ToListAsync(Cancellation);

        Assert.Equal(["same"], kept.Select(r => r.Record["Key"]));
        Assert.Equal(0d, kept[0].Score);
    }

    // Two records that Elasticsearch gives the same float score: the search with a threshold computes the values of the distance
    // function before it skips and takes, so the record of the query comes first on every page.
    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 0)]
    [InlineData(1, 1)]
    public async Task A_threshold_pages_the_records_in_the_order_of_the_distance_function(int top, int skip)
    {
        var collection = fixture.TestStore.DefaultVectorStore.GetDynamicCollection(
            fixture.TestStore.AdjustCollectionName("threshold_pages"), Definition(DistanceFunction.EuclideanDistance, IndexKind.Flat, dimensions: 4));
        await collection.EnsureCollectionDeletedAsync(Cancellation);
        await collection.EnsureCollectionExistsAsync(Cancellation);
        await collection.UpsertAsync(new Dictionary<string, object?> { ["Key"] = "near", ["Vector"] = Vector(4, 1, 0.0001f) }, Cancellation);
        await ElasticsearchTestStore.Instance.RefreshAsync(collection.Name);
        await collection.UpsertAsync(new Dictionary<string, object?> { ["Key"] = "same", ["Vector"] = Vector(4, 1, 0) }, Cancellation);
        await ElasticsearchTestStore.Instance.RefreshAsync(collection.Name);

        var page = await collection.SearchAsync(Vector(4, 1, 0), top, new() { ScoreThreshold = 0.001, Skip = skip }, Cancellation).ToListAsync(Cancellation);

        Assert.Equal(new[] { "same", "near" }.Skip(skip).Take(top), page.Select(r => r.Record["Key"]));
    }

    // More records of the same float score than the nearest neighbors of the first request: the search asks again with a wider
    // window, so the record of the query comes first, and two pages hold every record once.
    [Fact]
    public async Task A_threshold_widens_the_window_past_records_of_the_same_score()
    {
        var collection = fixture.TestStore.DefaultVectorStore.GetDynamicCollection(
            fixture.TestStore.AdjustCollectionName("threshold_ties"), Definition(DistanceFunction.EuclideanDistance, IndexKind.Flat, dimensions: 4));
        await collection.EnsureCollectionDeletedAsync(Cancellation);
        await collection.EnsureCollectionExistsAsync(Cancellation);
        await collection.UpsertAsync(
            Enumerable.Range(0, 10).Select(i => new Dictionary<string, object?> { ["Key"] = $"near{i}", ["Vector"] = Vector(4, 1, 0.0001f) }).ToList(), Cancellation);
        await ElasticsearchTestStore.Instance.RefreshAsync(collection.Name);
        await collection.UpsertAsync(new Dictionary<string, object?> { ["Key"] = "same", ["Vector"] = Vector(4, 1, 0) }, Cancellation);
        await ElasticsearchTestStore.Instance.RefreshAsync(collection.Name);

        var first = await collection.SearchAsync(Vector(4, 1, 0), top: 1, new() { ScoreThreshold = 0 }, Cancellation).ToListAsync(Cancellation);
        var pages = new List<string>();
        foreach (var skip in new[] { 0, 10 })
        {
            pages.AddRange((await collection.SearchAsync(Vector(4, 1, 0), top: 10, new() { ScoreThreshold = 0.001, Skip = skip }, Cancellation).ToListAsync(Cancellation))
                .Select(r => (string)r.Record["Key"]!));
        }

        Assert.Equal(["same"], first.Select(r => r.Record["Key"]));
        Assert.Equal("same", pages[0]);
        Assert.Equal(11, pages.Distinct().Count());
        Assert.Equal(11, pages.Count);

        // The search asks again once where the 11 records of the same score fill the 10 neighbors of the first request, and asks
        // once where its window holds them all.
        var client = new CountingElasticsearchClient(ElasticsearchTestStore.Instance.Client);
        using var counted = new ElasticsearchCollection<string, TieRecord>(() => client, collection.Name);

        var widened = await counted.SearchAsync(Vector(4, 1, 0), top: 1, new() { ScoreThreshold = 0 }, Cancellation).ToListAsync(Cancellation);
        var searchesToWiden = client.Searches;
        var whole = await counted.SearchAsync(Vector(4, 1, 0), top: 20, new() { ScoreThreshold = 0.001 }, Cancellation).ToListAsync(Cancellation);

        Assert.Equal(["same"], widened.Select(r => r.Record.Key));
        Assert.Equal(2, searchesToWiden);
        Assert.Equal(11, whole.Count);
        Assert.Equal(3, client.Searches);
    }

    // Without records of the same score at the end of the window, a search with a threshold sends one request, also where the
    // window is full.
    [Fact]
    public async Task A_threshold_asks_once_without_records_of_the_same_score_at_the_end_of_the_window()
    {
        var name = fixture.TestStore.AdjustCollectionName("threshold_once");
        var store = fixture.TestStore.DefaultVectorStore.GetCollection<string, TieRecord>(name);
        await store.EnsureCollectionDeletedAsync(Cancellation);
        await store.EnsureCollectionExistsAsync(Cancellation);
        await store.UpsertAsync(Enumerable.Range(0, 12).Select(i => new TieRecord { Key = $"r{i}", Vector = Vector(4, 1, i * 0.1f) }).ToList(), Cancellation);
        await ElasticsearchTestStore.Instance.RefreshAsync(name);
        var client = new CountingElasticsearchClient(ElasticsearchTestStore.Instance.Client);
        using var counted = new ElasticsearchCollection<string, TieRecord>(() => client, name);

        var first = await counted.SearchAsync(Vector(4, 1, 0), top: 1, new() { ScoreThreshold = 10 }, Cancellation).ToListAsync(Cancellation);
        var searchesForOne = client.Searches;
        var ten = await counted.SearchAsync(Vector(4, 1, 0), top: 10, new() { ScoreThreshold = 10 }, Cancellation).ToListAsync(Cancellation);

        Assert.Equal(["r0"], first.Select(r => r.Record.Key));
        Assert.Equal(1, searchesForOne);
        Assert.Equal(Enumerable.Range(0, 10).Select(i => $"r{i}"), ten.Select(r => r.Record.Key));
        Assert.Equal(2, client.Searches);
    }

    // At the limit of 10,000 neighbors, with hits that a client writes without Elasticsearch: where the window tells the results
    // apart from the records it leaves out the search returns them, and where a record left out can be among them, as with records
    // of the same score at the end of the window, it throws.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_threshold_at_the_limit_throws_only_where_a_record_left_out_can_be_among_the_results(bool sameScore)
    {
        var client = new SyntheticSearchClient(ElasticsearchTestStore.Instance.Client, "vector", i => sameScore
            ? ($"r{i}", 1d, new float[] { 1, 0.0001f, 0, 0 })
            : ($"r{i}", 1d / (1 + (i * 0.001 * i * 0.001)), new float[] { 1, i * 0.001f, 0, 0 }));
        using var collection = new ElasticsearchCollection<string, TieRecord>(() => client, "threshold_limit");

        Task<List<VectorSearchResult<TieRecord>>> SearchAsync()
            => collection.SearchAsync(Vector(4, 1, 0), top: sameScore ? 10_000 : 9_990, new() { ScoreThreshold = 100 }, Cancellation).ToListAsync(Cancellation).AsTask();

        if (sameScore)
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(SearchAsync);
            Assert.Contains("within the precision of the float score", exception.Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(Enumerable.Range(0, 9_990).Select(i => $"r{i}"), (await SearchAsync()).Select(r => r.Record.Key));
        }

        Assert.Equal(1, client.Searches);
    }

    // Records whose float score rounds to a value that misses the threshold, while one of them meets it: the search widens the
    // window, since a record left out with that score can be as near as the greatest score that rounds to it.
    [Theory]
    [InlineData(1)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    public async Task A_threshold_widens_the_window_where_the_rounded_score_misses_it(int top)
    {
        var name = fixture.TestStore.AdjustCollectionName($"threshold_rounded_{top}");
        var collection = fixture.TestStore.DefaultVectorStore.GetCollection<string, TieRecord>(name);
        await collection.EnsureCollectionDeletedAsync(Cancellation);
        await collection.EnsureCollectionExistsAsync(Cancellation);
        await collection.UpsertAsync(Enumerable.Range(0, 10).Select(i => new TieRecord { Key = $"far{i}", Vector = Vector(4, 1, 0.0003f) }).ToList(), Cancellation);
        await ElasticsearchTestStore.Instance.RefreshAsync(name);
        await collection.UpsertAsync(new TieRecord { Key = "near", Vector = Vector(4, 1, 0.00025f) }, Cancellation);
        await ElasticsearchTestStore.Instance.RefreshAsync(name);

        var results = await collection.SearchAsync(Vector(4, 1, 0), top, new() { ScoreThreshold = 0.00026 }, Cancellation).ToListAsync(Cancellation);

        Assert.Equal(["near"], results.Select(r => r.Record.Key));
    }

    // With hits that a client writes without Elasticsearch, twenty records whose _score falls a little at each. Within the error of
    // the float similarity, the sixteenth is the nearest by the exact cosine although Elasticsearch scores it below the window:
    // the search widens the window from 10 to 20 and to 40 neighbors, as all twenty are within the error, and returns it first.
    // With _score values far apart, which follow the cosine, the first request finds the result.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_threshold_widens_the_window_only_for_a_record_left_out_within_the_error_of_the_score(bool withinError)
    {
        var client = new SyntheticSearchClient(ElasticsearchTestStore.Instance.Client, "vector", i =>
        {
            var cosine = withinError ? (i == 15 ? 0.9800001 : 0.98) : 0.98 - (i * 2e-3);
            var score = withinError ? 0.99 - (i * 1e-8) : (1 + cosine) / 2;
            return ($"r{i}", score, new float[] { (float)cosine, (float)Math.Sqrt(1 - (cosine * cosine)), 0, 0 });
        }, count: 20);
        using var collection = new ElasticsearchCollection<string, CosineRecord>(() => client, "threshold_error");

        var first = await collection.SearchAsync(Vector(4, 1, 0), top: 1, new() { ScoreThreshold = -1 }, Cancellation).SingleAsync(Cancellation);

        Assert.Equal(withinError ? "r15" : "r0", first.Record.Key);
        Assert.Equal(withinError ? 3 : 1, client.Searches);
    }

    // Elasticsearch does not normalize a vector whose squared length is within 0.001 of 1: the record of the cosine 1, a little
    // shorter than a unit vector, scores below ten records of the cosine 0.99995. The search with a threshold finds it first.
    [Theory]
    [InlineData(1, 0.9)]
    [InlineData(11, 0.9)]
    [InlineData(1, 0.99999)]
    [InlineData(11, 0.99999)]
    public async Task A_threshold_finds_the_nearest_by_cosine_among_vectors_that_Elasticsearch_does_not_normalize(int top, double threshold)
    {
        var name = fixture.TestStore.AdjustCollectionName($"threshold_unit_{top}_{(threshold > 0.9999 ? "strict" : "loose")}");
        var collection = fixture.TestStore.DefaultVectorStore.GetCollection<string, CosineRecord>(name);
        await collection.EnsureCollectionDeletedAsync(Cancellation);
        await collection.EnsureCollectionExistsAsync(Cancellation);
        await collection.UpsertAsync(
            Enumerable.Range(0, 10).Select(i => new CosineRecord { Key = $"other{i}", Vector = new float[] { 0.9998f, 0.01f, 0, 0 } }).ToList(), Cancellation);
        await collection.UpsertAsync(new CosineRecord { Key = "same", Vector = new float[] { 0.9996f, 0, 0, 0 } }, Cancellation);
        await ElasticsearchTestStore.Instance.RefreshAsync(name);

        var results = await collection.SearchAsync(Vector(4, 1, 0), top, new() { ScoreThreshold = threshold }, Cancellation).ToListAsync(Cancellation);

        Assert.Equal("same", results[0].Record.Key);
        Assert.Equal(threshold > 0.9999 ? 1 : Math.Min(top, 11), results.Count);
    }

    // The same with negative cosines, where a vector longer than a unit vector has a dot product below its cosine: ten records of
    // the squared length 1.0001 at the cosine -0.5001, and one of 1.0009 at -0.5, the nearest by cosine, whose dot product is the
    // lowest, so that Elasticsearch scores it last. For a negative dot product the cosine of a record left out is at most the dot
    // product over the greater product of the lengths: the search widens the window and finds the nearest first. Without that
    // bound, or with the smaller product in its place, the bound is below the cosine of the ten, and the search stops before it.
    [Fact]
    public async Task A_threshold_finds_the_nearest_by_a_negative_cosine_among_vectors_that_Elasticsearch_does_not_normalize()
    {
        var name = fixture.TestStore.AdjustCollectionName("threshold_unit_negative");
        var collection = fixture.TestStore.DefaultVectorStore.GetCollection<string, CosineRecord>(name);
        await collection.EnsureCollectionDeletedAsync(Cancellation);
        await collection.EnsureCollectionExistsAsync(Cancellation);
        await collection.UpsertAsync(
            Enumerable.Range(0, 10).Select(i => new CosineRecord { Key = $"other{i}", Vector = WithLength(-0.5001, 1.0001) }).ToList(), Cancellation);
        await collection.UpsertAsync(new CosineRecord { Key = "nearest", Vector = WithLength(-0.5, 1.0009) }, Cancellation);
        await ElasticsearchTestStore.Instance.RefreshAsync(name);

        var results = await collection.SearchAsync(Vector(4, 1, 0), top: 1, new() { ScoreThreshold = -1 }, Cancellation).ToListAsync(Cancellation);

        Assert.Equal(["nearest"], results.Select(r => r.Record.Key));

        // A vector at the cosine from the first unit vector, with the squared length.
        static ReadOnlyMemory<float> WithLength(double cosine, double squaredLength)
        {
            var length = Math.Sqrt(squaredLength);
            return new float[] { (float)(cosine * length), (float)(Math.Sqrt(1 - (cosine * cosine)) * length), 0, 0 };
        }
    }

    public sealed class CosineRecord
    {
        [VectorStoreKey]
        public string Key { get; set; } = "";

        [VectorStoreVector(4, DistanceFunction = DistanceFunction.CosineSimilarity, IndexKind = IndexKind.Flat)]
        public ReadOnlyMemory<float> Vector { get; set; }
    }

    public sealed class TieRecord
    {
        [VectorStoreKey]
        public string Key { get; set; } = "";

        [VectorStoreVector(4, DistanceFunction = DistanceFunction.EuclideanDistance, IndexKind = IndexKind.Flat)]
        public ReadOnlyMemory<float> Vector { get; set; }
    }

    private const string MaxInnerProduct = "max_inner_product";

    // A vector of the dimensions whose first two values are the ones given, and the rest 0.
    private static ReadOnlyMemory<float> Vector(int dimensions, float first, float second)
    {
        var vector = new float[dimensions];
        vector[0] = first;
        vector[1] = second;
        return vector;
    }

    // The same in a dense basis of unit vectors: the first takes the values 1 to 4 in turn, and the second alternates its sign,
    // made orthogonal to the first. A vector whose values are all equal, quantized alone in a segment by int4, scores 0.
    private static ReadOnlyMemory<float> DenseVector(int dimensions, float first, float second)
    {
        var u = Enumerable.Range(0, dimensions).Select(i => 1d + (i % 4)).ToArray();
        var uNorm = Math.Sqrt(u.Sum(x => x * x));
        u = u.Select(x => x / uNorm).ToArray();

        var v = Enumerable.Range(0, dimensions).Select(i => i % 2 == 0 ? 1d : -1d).ToArray();
        var projection = v.Zip(u, (a, b) => a * b).Sum();
        v = v.Zip(u, (a, b) => a - (projection * b)).ToArray();
        var vNorm = Math.Sqrt(v.Sum(x => x * x));

        return u.Zip(v, (a, b) => (float)((first * a) + (second * b / vNorm))).ToArray();
    }

    private static VectorStoreCollectionDefinition Definition(string distanceFunction, string indexKind, int dimensions) => new()
    {
        Properties =
        [
            new VectorStoreKeyProperty("Key", typeof(string)),
            new VectorStoreVectorProperty("Vector", typeof(ReadOnlyMemory<float>), dimensions) { DistanceFunction = distanceFunction, IndexKind = indexKind }
        ]
    };

    // A collection the connector creates, with the records "same", the first unit vector, and "other", at a dot product of 0.6 and
    // a distance of the square root of 0.8 from it: sparse vectors for 4 dimensions, dense ones for more.
    private async Task<VectorStoreCollection<object, Dictionary<string, object?>>> CreateCollectionAsync(string name, string distanceFunction, string indexKind, int dimensions, bool twoSegments = false)
    {
        Func<int, float, float, ReadOnlyMemory<float>> vector = dimensions == 4 ? Vector : DenseVector;
        var collection = fixture.TestStore.DefaultVectorStore.GetDynamicCollection(fixture.TestStore.AdjustCollectionName(name), Definition(distanceFunction, indexKind, dimensions));
        await collection.EnsureCollectionDeletedAsync(Cancellation);
        await collection.EnsureCollectionExistsAsync(Cancellation);
        if (twoSegments)
        {
            await collection.UpsertAsync(new Dictionary<string, object?> { ["Key"] = "same", ["Vector"] = vector(dimensions, 1, 0) }, Cancellation);
            await ElasticsearchTestStore.Instance.RefreshAsync(collection.Name);
            await collection.UpsertAsync(new Dictionary<string, object?> { ["Key"] = "other", ["Vector"] = vector(dimensions, 0.6f, 0.8f) }, Cancellation);
        }
        else
        {
            await collection.UpsertAsync(
            [
                new Dictionary<string, object?> { ["Key"] = "same", ["Vector"] = vector(dimensions, 1, 0) },
                new Dictionary<string, object?> { ["Key"] = "other", ["Vector"] = vector(dimensions, 0.6f, 0.8f) },
            ], Cancellation);
        }

        await ElasticsearchTestStore.Instance.RefreshAsync(collection.Name);
        return collection;
    }

    public sealed class DottedRecord
    {
        [VectorStoreKey]
        public string Key { get; set; } = "";

        [JsonPropertyName("meta.price")]
        [VectorStoreData(IsIndexed = true)]
        public decimal Price { get; set; }

        [JsonPropertyName("emb.v")]
        [VectorStoreVector(4, DistanceFunction = DistanceFunction.DotProductSimilarity, IndexKind = IndexKind.Flat)]
        public ReadOnlyMemory<float> Vector { get; set; }
    }
}
