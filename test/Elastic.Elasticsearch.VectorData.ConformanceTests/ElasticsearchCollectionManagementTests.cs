using Elastic.Elasticsearch.VectorData.ConformanceTests.Support;
using VectorData.ConformanceTests;
using VectorData.ConformanceTests.ModelTests;
using VectorData.ConformanceTests.Support;
using VectorData.ConformanceTests.TypeTests;
using Xunit;

namespace Elastic.Elasticsearch.VectorData.ConformanceTests;

public class ElasticsearchCollectionManagementTests(ElasticsearchCollectionManagementTests.Fixture fixture)
    : CollectionManagementTests<string>(fixture), IClassFixture<ElasticsearchCollectionManagementTests.Fixture>
{
    public new class Fixture : VectorStoreFixture
    {
        public override TestStore TestStore => ElasticsearchTestStore.Instance;
    }
}
