using Elastic.Elasticsearch.VectorData.ConformanceTests.Support;

using VectorData.ConformanceTests.ModelTests;
using VectorData.ConformanceTests.Support;

using Xunit;

namespace Elastic.Elasticsearch.VectorData.ConformanceTests.ModelTests;

public class ElasticsearchBasicModelTests(ElasticsearchBasicModelTests.Fixture fixture)
    : BasicModelTests<string>(fixture), IClassFixture<ElasticsearchBasicModelTests.Fixture>
{
    public new class Fixture : BasicModelTests<string>.Fixture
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
