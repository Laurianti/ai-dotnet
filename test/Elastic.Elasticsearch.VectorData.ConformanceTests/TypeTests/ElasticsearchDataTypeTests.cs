using Elastic.Elasticsearch.VectorData.ConformanceTests.Support;
using VectorData.ConformanceTests;
using VectorData.ConformanceTests.ModelTests;
using VectorData.ConformanceTests.Support;
using VectorData.ConformanceTests.TypeTests;
using Xunit;

namespace Elastic.Elasticsearch.VectorData.ConformanceTests;

public class ElasticsearchDataTypeTests(ElasticsearchDataTypeTests.Fixture fixture)
    : DataTypeTests<string, DataTypeTests<string>.DefaultRecord>(fixture), IClassFixture<ElasticsearchDataTypeTests.Fixture>
{
    // A term query on an array field matches any element, not the whole array.
    [Fact]
    public override Task String_array()
        => this.Test<string[]>(
            "StringArray",
            ["foo", "bar"],
            ["foo", "baz"],
            isFilterable: false);

    public new class Fixture : DataTypeTests<string, DataTypeTests<string>.DefaultRecord>.Fixture
    {
        public override TestStore TestStore => ElasticsearchTestStore.Instance;
    }
}
