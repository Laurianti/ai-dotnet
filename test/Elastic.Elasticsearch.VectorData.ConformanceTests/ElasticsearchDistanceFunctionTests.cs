using Elastic.Elasticsearch.VectorData.ConformanceTests.Support;
using Microsoft.Extensions.VectorData;
using VectorData.ConformanceTests;
using VectorData.ConformanceTests.ModelTests;
using VectorData.ConformanceTests.Support;
using VectorData.ConformanceTests.TypeTests;
using Xunit;

namespace Elastic.Elasticsearch.VectorData.ConformanceTests;

public class ElasticsearchDistanceFunctionTests(ElasticsearchDistanceFunctionTests.Fixture fixture)
    : DistanceFunctionTests<string>(fixture), IClassFixture<ElasticsearchDistanceFunctionTests.Fixture>
{
    // Elasticsearch takes dot_product only for unit-length vectors, and the test vectors are not.
    public override Task DotProductSimilarity() => Assert.ThrowsAsync<VectorStoreException>(base.DotProductSimilarity);

    // Elasticsearch has no similarity for these functions on float vectors.
    public override Task ManhattanDistance() => Assert.ThrowsAsync<NotSupportedException>(base.ManhattanDistance);

    public override Task HammingDistance() => Assert.ThrowsAsync<NotSupportedException>(base.HammingDistance);

    public new class Fixture : DistanceFunctionTests<string>.Fixture
    {
        public override TestStore TestStore => ElasticsearchTestStore.Instance;

        // The scores are the Elasticsearch _score, not the value of the distance function (#28).
        public override bool AssertScores => false;
    }
}
