using Elastic.Elasticsearch.VectorData.ConformanceTests.Support;
using Elastic.Transport;

using Microsoft.Extensions.VectorData;

using Xunit;

namespace Elastic.Elasticsearch.VectorData.ConformanceTests;

// A document whose _id is not a value of the type of the key property, as an index written by other code can hold.
public class ElasticsearchDynamicKeyTests(ElasticsearchFixture fixture) : IClassFixture<ElasticsearchFixture>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_id_that_is_not_a_key_throws_VectorStoreException()
    {
        using var collection = await CreateCollectionAsync(nameof(An_id_that_is_not_a_key_throws_VectorStoreException), compatibility: false);

        var exception = await Assert.ThrowsAsync<VectorStoreException>(
            () => collection.GetAsync(r => true, top: 10, cancellationToken: Cancellation).ToListAsync(Cancellation).AsTask());

        Assert.Contains("'abc'", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Guid", exception.Message, StringComparison.Ordinal);
    }

    // With SemanticKernelConnectorCompatibility the key is the string id, as 0.3.1 returned it.
    [Fact]
    public async Task Compatibility_returns_the_id_as_a_string()
    {
        using var collection = await CreateCollectionAsync(nameof(Compatibility_returns_the_id_as_a_string), compatibility: true);

        var record = await collection.GetAsync(r => true, top: 10, cancellationToken: Cancellation).SingleAsync(Cancellation);

        Assert.Equal("abc", record["Key"]);
    }

    private async Task<VectorStoreCollection<object, Dictionary<string, object?>>> CreateCollectionAsync(string name, bool compatibility)
    {
        VectorStoreCollectionDefinition definition = new()
        {
            Properties =
            [
                new VectorStoreKeyProperty("Key", typeof(Guid)),
                new VectorStoreVectorProperty("Vector", typeof(ReadOnlyMemory<float>), 4)
            ]
        };

        var store = ElasticsearchTestStore.Instance.GetVectorStore(new() { SemanticKernelConnectorCompatibility = compatibility });
        var collection = store.GetDynamicCollection(fixture.TestStore.AdjustCollectionName(name), definition);
        await collection.EnsureCollectionDeletedAsync(Cancellation);
        await collection.EnsureCollectionExistsAsync(Cancellation);

        // Written without the connector, with an _id that is not a Guid.
        await ElasticsearchTestStore.Instance.Client.Transport.RequestAsync<StringResponse>(
            Transport.HttpMethod.PUT,
            $"/{collection.Name}/_doc/abc?refresh=true",
            PostData.String(/*lang=json,strict*/ """{"vector":[1,0,0,0]}"""),
            Cancellation);

        return collection;
    }
}
