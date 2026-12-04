using Elastic.Elasticsearch.VectorData.ConformanceTests.Support;

using VectorData.ConformanceTests.ModelTests;
using VectorData.ConformanceTests.Support;

using Xunit;

namespace Elastic.Elasticsearch.VectorData.ConformanceTests.ModelTests;

public class ElasticsearchDynamicModelTests(ElasticsearchDynamicModelTests.Fixture fixture)
    : DynamicModelTests<string>(fixture), IClassFixture<ElasticsearchDynamicModelTests.Fixture>
{
    public new class Fixture : DynamicModelTests<string>.Fixture
    {
        public override TestStore TestStore => ElasticsearchTestStore.Instance;
    }
}
