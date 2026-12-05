using Elastic.Elasticsearch.VectorData.ConformanceTests.Support;

using VectorData.ConformanceTests;
using VectorData.ConformanceTests.Support;

using Xunit;

namespace Elastic.Elasticsearch.VectorData.ConformanceTests;

public class ElasticsearchIndexKindTests(ElasticsearchIndexKindTests.Fixture fixture)
    : IndexKindTests<string>(fixture), IClassFixture<ElasticsearchIndexKindTests.Fixture>
{
    public new class Fixture : IndexKindTests<string>.Fixture
    {
        public override TestStore TestStore => ElasticsearchTestStore.Instance;
    }
}
