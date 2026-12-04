using Elastic.Elasticsearch.VectorData.ConformanceTests.Support;
using Elastic.Transport;

using Microsoft.Extensions.VectorData;

using Xunit;

namespace Elastic.Elasticsearch.VectorData.ConformanceTests;

// A document id that parses as a key but is not the id the connector writes for that key: Get, Delete and Upsert of the key would
// address another document.
public class ElasticsearchDocumentIdTests(ElasticsearchFixture fixture) : IClassFixture<ElasticsearchFixture>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("+5", "plus")]
    [InlineData(" 5", "space")]
    [InlineData("05", "zero")]
    public async Task A_long_id_the_connector_does_not_write_throws_VectorStoreException(string id, string name)
    {
        using var collection = await CreateCollectionAsync<long, LongRecord>($"long_{name}", id, compatibility: false);

        var exception = await Assert.ThrowsAsync<VectorStoreException>(
            () => collection.GetAsync(r => true, top: 10, cancellationToken: Cancellation).ToListAsync(Cancellation).AsTask());

        Assert.Contains($"'{id}'", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("11111111222233334444555555555555", "n")]
    [InlineData("{11111111-2222-3333-4444-555555555555}", "b")]
    [InlineData("11111111-2222-3333-4444-5555555555AA", "upper")]
    public async Task A_Guid_id_the_connector_does_not_write_throws_VectorStoreException(string id, string name)
    {
        using var collection = await CreateCollectionAsync<Guid, GuidRecord>($"guid_{name}", id, compatibility: false);

        var exception = await Assert.ThrowsAsync<VectorStoreException>(
            () => collection.GetAsync(r => true, top: 10, cancellationToken: Cancellation).ToListAsync(Cancellation).AsTask());

        Assert.Contains($"'{id}'", exception.Message, StringComparison.Ordinal);
    }

    // With SemanticKernelConnectorCompatibility a typed collection parses the id as 0.3.1 did: "+5" is the key 5, and an id that
    // does not parse throws FormatException.
    [Fact]
    public async Task Compatibility_parses_the_id_as_0_3_1()
    {
        using var longs = await CreateCollectionAsync<long, LongRecord>("compat_long", "+5", compatibility: true);
        Assert.Equal(5, (await longs.GetAsync(r => true, top: 10, cancellationToken: Cancellation).SingleAsync(Cancellation)).Key);

        using var guids = await CreateCollectionAsync<Guid, GuidRecord>("compat_guid", "abc", compatibility: true);
        await Assert.ThrowsAsync<FormatException>(
            () => guids.GetAsync(r => true, top: 10, cancellationToken: Cancellation).ToListAsync(Cancellation).AsTask());
    }

    private async Task<VectorStoreCollection<TKey, TRecord>> CreateCollectionAsync<TKey, TRecord>(string name, string id, bool compatibility)
        where TKey : notnull
        where TRecord : class
    {
        var store = ElasticsearchTestStore.Instance.GetVectorStore(new() { SemanticKernelConnectorCompatibility = compatibility });
        var collection = store.GetCollection<TKey, TRecord>(fixture.TestStore.AdjustCollectionName($"documentid_{name}"));
        await collection.EnsureCollectionDeletedAsync(Cancellation);
        await collection.EnsureCollectionExistsAsync(Cancellation);

        // Written without the connector.
        await ElasticsearchTestStore.Instance.Client.Transport.RequestAsync<StringResponse>(
            Transport.HttpMethod.PUT,
            $"/{collection.Name}/_doc/{Uri.EscapeDataString(id)}?refresh=true",
            PostData.String(/*lang=json,strict*/ """{"vector":[1,0,0,0]}"""),
            Cancellation);

        return collection;
    }

    public sealed class LongRecord
    {
        [VectorStoreKey]
        public long Key { get; set; }

        [VectorStoreVector(4)]
        public ReadOnlyMemory<float> Vector { get; set; }
    }

    public sealed class GuidRecord
    {
        [VectorStoreKey]
        public Guid Key { get; set; }

        [VectorStoreVector(4)]
        public ReadOnlyMemory<float> Vector { get; set; }
    }
}
