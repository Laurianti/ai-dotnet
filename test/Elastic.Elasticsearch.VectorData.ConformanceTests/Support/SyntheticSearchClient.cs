// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using System.Text;
using System.Text.Json.Nodes;

using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.Core.Search;
using Elastic.Clients.Elasticsearch.QueryDsl;

namespace Elastic.Elasticsearch.VectorData.ConformanceTests.Support;

// Answers a search with the hits that a function writes for the size the search asks for, up to a count of records, without a
// request to Elasticsearch: each hit has an _id, a _score and the vector in fields, as a search with a threshold asks for it.
internal sealed class SyntheticSearchClient(ElasticsearchClient client, string vectorField, Func<int, (string Id, double Score, float[] Vector)> hit, int count = int.MaxValue)
    : MockableElasticsearchClient(client)
{
    private int _searches;

    public int Searches => Volatile.Read(ref _searches);

    public override async Task<IReadOnlyCollection<Hit<JsonObject>>> SearchAsync(
        IndexName indexName, Query query, ICollection<SortOptions>? sort, Fields? sourceExcludes, ICollection<FieldAndFormat>? fields, int? from, int? size, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _searches);
        var hits = new JsonArray();
        for (var i = from ?? 0; i < Math.Min(count, (from ?? 0) + (size ?? 10)); i++)
        {
            var (id, score, vector) = hit(i);
            hits.Add(new JsonObject
            {
                ["_index"] = indexName.ToString(),
                ["_id"] = id,
                ["_score"] = score,
                ["_source"] = new JsonObject(),
                ["fields"] = new JsonObject { [vectorField] = new JsonArray([.. vector.Select(v => (JsonNode?)JsonValue.Create(v))]) }
            });
        }

        var body = new JsonObject
        {
            ["took"] = 0,
            ["timed_out"] = false,
            ["_shards"] = new JsonObject { ["total"] = 1, ["successful"] = 1, ["failed"] = 0 },
            ["hits"] = new JsonObject { ["total"] = new JsonObject { ["value"] = hits.Count, ["relation"] = "eq" }, ["hits"] = hits }
        };

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(body.ToJsonString()));
        var response = await ElasticsearchClient.ElasticsearchClientSettings.RequestResponseSerializer.DeserializeAsync<SearchResponse<JsonObject>>(stream, cancellationToken);
        return response.Hits;
    }
}
