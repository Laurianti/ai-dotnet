using Elastic.Elasticsearch.VectorData.ConformanceTests.Support;
using VectorData.ConformanceTests;
using VectorData.ConformanceTests.ModelTests;
using VectorData.ConformanceTests.Support;
using VectorData.ConformanceTests.TypeTests;
using Xunit;

namespace Elastic.Elasticsearch.VectorData.ConformanceTests;

public class ElasticsearchKeyTypeTests(ElasticsearchKeyTypeTests.Fixture fixture)
    : KeyTypeTests(fixture), IClassFixture<ElasticsearchKeyTypeTests.Fixture>
{
    [Fact]
    public virtual Task String_key() => this.Test<string>("foo", "bar");

    public new class Fixture : KeyTypeTests.Fixture
    {
        public override TestStore TestStore => ElasticsearchTestStore.Instance;
    }
}
