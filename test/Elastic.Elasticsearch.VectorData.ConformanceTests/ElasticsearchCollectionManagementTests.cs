using Elastic.Elasticsearch.VectorData.ConformanceTests.Support;

using VectorData.ConformanceTests;
using VectorData.ConformanceTests.Support;

using Xunit;

namespace Elastic.Elasticsearch.VectorData.ConformanceTests;

public class ElasticsearchCollectionManagementTests(ElasticsearchCollectionManagementTests.Fixture fixture)
    : CollectionManagementTests<string>(fixture), IClassFixture<ElasticsearchCollectionManagementTests.Fixture>
{
    public class Fixture : VectorStoreFixture
    {
        public override TestStore TestStore => ElasticsearchTestStore.Instance;
    }
}
