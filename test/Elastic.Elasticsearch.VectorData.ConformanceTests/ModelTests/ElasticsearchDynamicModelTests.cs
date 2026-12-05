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

        // The reseed finds the records to delete with a search: refresh first, or it misses the records the test wrote.
        public override async Task ReseedAsync()
        {
            await ElasticsearchTestStore.Instance.RefreshAsync(Collection.Name);
            await base.ReseedAsync();
        }
    }
}
