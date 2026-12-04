using System;
using System.Globalization;

using Microsoft.Extensions.VectorData;

namespace Elastic.Elasticsearch.VectorData;

/// <summary>
/// Contains helper methods for mapping keys to and from the format required by Elasticsearch.
/// </summary>
internal static class ElasticsearchKeyMapping
{
    public static TKey ElasticsearchIdToKey<TKey>(string id)
    {
        if (typeof(TKey) == typeof(object))
        {
            return (TKey)(object)id;
        }

        if (typeof(TKey) == typeof(string))
        {
            return (TKey)(object)id;
        }

        if (typeof(TKey) == typeof(long) || typeof(TKey) == typeof(Guid))
        {
            return (TKey)ElasticsearchIdToKey(id, typeof(TKey));
        }

        throw new NotSupportedException($"The provided key type '{typeof(TKey).Name}' is not supported by Elasticsearch.");
    }

    public static object ElasticsearchIdToKey(string id, Type keyType)
    {
        if (keyType == typeof(object) || keyType == typeof(string))
        {
            return id;
        }

        if (keyType == typeof(long))
        {
            return long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : throw NotAKey(id, keyType);
        }

        if (keyType == typeof(Guid))
        {
            return Guid.TryParse(id, out var guid) ? guid : throw NotAKey(id, keyType);
        }

        throw new NotSupportedException($"The provided key type '{keyType.Name}' is not supported by Elasticsearch.");
    }

    // A document written by other code can have an _id that is not a value of the key type: SemanticKernelConnectorCompatibility
    // reads it as a string in a dynamic collection, as Elastic.SemanticKernel.Connectors.Elasticsearch 0.3.1 did.
    private static VectorStoreException NotAKey(string id, Type keyType)
        => new($"The document id '{id}' is not a value of the key type '{keyType.Name}'.");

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
