// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using Elastic.Elasticsearch.VectorData.ConformanceTests.Support;

using Microsoft.Extensions.VectorData;

using VectorData.ConformanceTests;
using VectorData.ConformanceTests.Support;

using Xunit;

namespace Elastic.Elasticsearch.VectorData.ConformanceTests;

public class ElasticsearchDistanceFunctionTests(ElasticsearchDistanceFunctionTests.Fixture fixture)
    : DistanceFunctionTests<string>(fixture), IClassFixture<ElasticsearchDistanceFunctionTests.Fixture>
{
    // Elasticsearch has no similarity for these functions on float vectors.
    public override Task ManhattanDistance() => Assert.ThrowsAsync<NotSupportedException>(base.ManhattanDistance);

    public override Task HammingDistance() => Assert.ThrowsAsync<NotSupportedException>(base.HammingDistance);

    // The dot product functions take max_inner_product, whose float error grows with the length of the vectors the search has not
    // read: a threshold throws with them, and the rest of the test runs as in the package.
    private bool _thresholdThrows;

    public override Task DotProductSimilarity()
    {
        _thresholdThrows = true;
        return base.DotProductSimilarity();
    }

    public override Task NegativeDotProductSimilarity()
    {
        _thresholdThrows = true;
        return base.NegativeDotProductSimilarity();
    }

    protected override async Task TestScoreThreshold(VectorStoreCollection<string, SearchRecord> collection)
    {
        if (!_thresholdThrows)
        {
            await base.TestScoreThreshold(collection);
            return;
        }

        var exception = await Assert.ThrowsAsync<NotSupportedException>(
            async () => await collection.SearchAsync(new ReadOnlyMemory<float>([1, 0, 0, 0]), top: 3, new() { ScoreThreshold = 0.9 }).ToListAsync());
        Assert.Contains("max_inner_product", exception.Message, StringComparison.Ordinal);
    }

    public new class Fixture : DistanceFunctionTests<string>.Fixture
    {
        public override TestStore TestStore => ElasticsearchTestStore.Instance;
    }
}
