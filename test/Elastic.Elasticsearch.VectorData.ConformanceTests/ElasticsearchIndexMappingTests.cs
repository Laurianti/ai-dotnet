using Elastic.Elasticsearch.VectorData.ConformanceTests.Support;
using Elastic.Transport;

using Microsoft.Extensions.VectorData;

using Xunit;

namespace Elastic.Elasticsearch.VectorData.ConformanceTests;

// Index kinds the conformance tests do not cover: they always set one (#27).
public class ElasticsearchIndexMappingTests(ElasticsearchFixture fixture) : IClassFixture<ElasticsearchFixture>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public Task Distance_function_without_index_kind_creates_int8_hnsw()
        => TestAsync(nameof(Distance_function_without_index_kind_creates_int8_hnsw), DistanceFunction.CosineSimilarity, indexKind: null, "int8_hnsw");

    [Fact]
    public Task Index_kind_without_distance_function_creates_the_index_kind()
        => TestAsync(nameof(Index_kind_without_distance_function_creates_the_index_kind), distanceFunction: null, IndexKind.Hnsw, "hnsw");

    [Fact]
    public Task Neither_creates_int8_hnsw()
        => TestAsync(nameof(Neither_creates_int8_hnsw), distanceFunction: null, indexKind: null, "int8_hnsw");

    private async Task TestAsync(string name, string? distanceFunction, string? indexKind, string expectedType)
    {
        VectorStoreCollectionDefinition definition = new()
        {
            Properties =
            [
                new VectorStoreKeyProperty("Key", typeof(string)),
                new VectorStoreVectorProperty("Vector", typeof(ReadOnlyMemory<float>), 4) { DistanceFunction = distanceFunction, IndexKind = indexKind }
            ]
        };

        var collection = fixture.TestStore.DefaultVectorStore.GetDynamicCollection(fixture.TestStore.AdjustCollectionName(name), definition);
        await collection.EnsureCollectionDeletedAsync(Cancellation);
        await collection.EnsureCollectionExistsAsync(Cancellation);

        var response = await ElasticsearchTestStore.Instance.Client.Transport.RequestAsync<StringResponse>(
            Elastic.Transport.HttpMethod.GET, $"/{collection.Name}/_mapping", Cancellation);

        Assert.Contains($"\"type\":\"{expectedType}\"", response.Body, StringComparison.Ordinal);
        await collection.EnsureCollectionDeletedAsync(Cancellation);
    }
}
