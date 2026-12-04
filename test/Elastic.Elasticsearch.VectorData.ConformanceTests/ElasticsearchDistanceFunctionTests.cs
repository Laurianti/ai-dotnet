using Elastic.Elasticsearch.VectorData.ConformanceTests.Support;
using VectorData.ConformanceTests;
using VectorData.ConformanceTests.ModelTests;
using VectorData.ConformanceTests.Support;
using VectorData.ConformanceTests.TypeTests;
using Xunit;

namespace Elastic.Elasticsearch.VectorData.ConformanceTests;

public class ElasticsearchDistanceFunctionTests(ElasticsearchDistanceFunctionTests.Fixture fixture)
    : DistanceFunctionTests<string>(fixture), IClassFixture<ElasticsearchDistanceFunctionTests.Fixture>
{
    // Elasticsearch has no similarity for these functions on float vectors.
    public override Task ManhattanDistance() => Assert.ThrowsAsync<NotSupportedException>(base.ManhattanDistance);

    public override Task HammingDistance() => Assert.ThrowsAsync<NotSupportedException>(base.HammingDistance);

    public new class Fixture : DistanceFunctionTests<string>.Fixture
    {
        public override TestStore TestStore => ElasticsearchTestStore.Instance;
    }
}
