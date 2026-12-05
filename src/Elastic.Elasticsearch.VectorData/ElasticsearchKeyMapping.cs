using System;
using System.Globalization;

using Microsoft.Extensions.VectorData;

namespace Elastic.Elasticsearch.VectorData;

/// <summary>
/// Contains helper methods for mapping keys to and from the format required by Elasticsearch.
/// </summary>
internal static class ElasticsearchKeyMapping
{
    /// <summary>
    /// Gets the key of a document id. <paramref name="exact"/> takes only the id that <see cref="KeyToElasticsearchId{TKey}"/>
    /// writes for the key, so that Get, Delete and Upsert of the key address the same document; without it, the id parses as
    /// Elastic.SemanticKernel.Connectors.Elasticsearch 0.3.1 parsed it.
    /// </summary>
    public static TKey ElasticsearchIdToKey<TKey>(string id, bool exact)
    {
        if (typeof(TKey) == typeof(object) || typeof(TKey) == typeof(string) || typeof(TKey) == typeof(long) || typeof(TKey) == typeof(Guid))
        {
            return (TKey)ElasticsearchIdToKey(id, typeof(TKey), exact);
        }

        throw new NotSupportedException($"The provided key type '{typeof(TKey).Name}' is not supported by Elasticsearch.");
    }

    /// <inheritdoc cref="ElasticsearchIdToKey{TKey}(string, bool)"/>
    public static object ElasticsearchIdToKey(string id, Type keyType, bool exact)
    {
        if (keyType == typeof(object) || keyType == typeof(string))
        {
            return id;
        }

        if (keyType == typeof(long))
        {
            if (!exact)
            {
                return long.Parse(id, CultureInfo.InvariantCulture);
            }

            return long.TryParse(id, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) && KeyToElasticsearchId(number) == id
                ? number
                : throw NotAKey(id, keyType);
        }

        if (keyType == typeof(Guid))
        {
            if (!exact)
            {
                return Guid.Parse(id);
            }

            return Guid.TryParseExact(id, "D", out var guid) && KeyToElasticsearchId(guid) == id
                ? guid
                : throw NotAKey(id, keyType);
        }

        throw new NotSupportedException($"The provided key type '{keyType.Name}' is not supported by Elasticsearch.");
    }

    // A document written by other code can have an _id that is not the id the connector writes for any key, such as "+5" or a
    // Guid in another format: SemanticKernelConnectorCompatibility reads it as Elastic.SemanticKernel.Connectors.Elasticsearch
    // 0.3.1 did.
    private static VectorStoreException NotAKey(string id, Type keyType)
        => new($"The document id '{id}' is not the id of a key of type '{keyType.Name}'.");

    public static string KeyToElasticsearchId<TKey>(TKey key)
        where TKey : notnull
    {
        return key switch
        {
            string value => value,
            long value => value.ToString(CultureInfo.InvariantCulture),
            Guid value => value.ToString(),
            _ => throw new NotSupportedException($"The provided key type '{key.GetType().Name}' is not supported by Elasticsearch.")
        };
    }
}
