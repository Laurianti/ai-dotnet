using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Text.Json;
using System.Text.Json.Nodes;

using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.QueryDsl;
using Elastic.Transport.Extensions;

using Microsoft.Extensions.VectorData.ProviderServices;
using Microsoft.Extensions.VectorData.ProviderServices.Filter;

namespace Elastic.Elasticsearch.VectorData;

internal sealed class ElasticsearchFilterTranslator :
    FilterTranslatorBase
{
    private readonly IElasticsearchClientSettings _elasticsearchClientSettings;

    public ElasticsearchFilterTranslator(IElasticsearchClientSettings elasticsearchClientSettings)
    {
        _elasticsearchClientSettings = elasticsearchClientSettings;
    }

    public Query? Translate(LambdaExpression? lambdaExpression, CollectionModel model)
    {
        if (lambdaExpression is null)
        {
            return null;
        }

        var preprocessedExpression = PreprocessFilter(lambdaExpression, model, new FilterPreprocessingOptions());

        return Translate(preprocessedExpression);
    }

    private Query Translate(Expression? node)
    {
        return node switch
        {
            BinaryExpression { NodeType: ExpressionType.Equal } equal => TranslateEqual(equal.Left, equal.Right),
            BinaryExpression { NodeType: ExpressionType.NotEqual } notEqual => TranslateEqual(notEqual.Left, notEqual.Right, negated: true),

            BinaryExpression
            {
                NodeType: ExpressionType.GreaterThan or ExpressionType.GreaterThanOrEqual or ExpressionType.LessThan or ExpressionType.LessThanOrEqual
            } comparison => TranslateComparison(comparison),

            BinaryExpression { NodeType: ExpressionType.AndAlso } andAlso => TranslateAndAlso(andAlso.Left, andAlso.Right),
            BinaryExpression { NodeType: ExpressionType.OrElse } orElse => TranslateOrElse(orElse.Left, orElse.Right),
            UnaryExpression { NodeType: ExpressionType.Not } not => TranslateNot(not.Operand),

            // Special handling for bool constant as the filter expression (r => r.Bool)
            { } when node.Type == typeof(bool) && TryBindProperty(node, out var property) => GenerateEqual(property, value: true),

            // r => true: every record.
            ConstantExpression { Value: true } => new MatchAllQuery(),

            MethodCallExpression methodCall => TranslateMethodCall(methodCall),

#pragma warning disable CA1508
            _ => throw new NotSupportedException("Elasticsearch does not support the following NodeType in filters: " + node?.NodeType)
#pragma warning restore CA1508
        };
    }

    private Query TranslateEqual(Expression left, Expression right, bool negated = false)
    {
        return TryBindProperty(left, out var property) && TryGetConstant(right, out var rightConstant)
            ? GenerateEqual(property, rightConstant, negated)
            : TryBindProperty(right, out property) && TryGetConstant(left, out var leftConstant)
                ? GenerateEqual(property, leftConstant, negated)
                : throw new NotSupportedException("Invalid equality/comparison.");
    }

    private Query GenerateEqual(PropertyModel property, object? value, bool negated = false)
    {
        Query coreQuery = value is null
            ? new BoolQuery { MustNot = [ new ExistsQuery(FieldName(property)) ] }
            : new TermQuery(FieldName(property), ToFieldValue(property, value));

        return negated
            ? new BoolQuery { MustNot = [coreQuery] }
            : coreQuery;
    }

    private Query TranslateComparison(BinaryExpression comparison)
    {
        if (TryBindProperty(comparison.Left, out var property) && TryGetConstant(comparison.Right, out var rightConstant))
        {
            return GenerateComparison(comparison.NodeType, RangeFieldName(property), rightConstant);
        }

        // The value on the left: 0 <= r.Number is r.Number >= 0.
        if (TryBindProperty(comparison.Right, out property) && TryGetConstant(comparison.Left, out var leftConstant))
        {
            var mirrored = comparison.NodeType switch
            {
                ExpressionType.GreaterThan => ExpressionType.LessThan,
                ExpressionType.GreaterThanOrEqual => ExpressionType.LessThanOrEqual,
                ExpressionType.LessThan => ExpressionType.GreaterThan,
                ExpressionType.LessThanOrEqual => ExpressionType.GreaterThanOrEqual,
                _ => throw new InvalidOperationException("Unreachable")
            };

            return GenerateComparison(mirrored, RangeFieldName(property), leftConstant);
        }

        throw new NotSupportedException("Comparison expression not supported by Elasticsearch.");
    }

    private static Query GenerateComparison(ExpressionType nodeType, string propertyStorageName, object? value)
    {
        // A comparison with null is false in C#: no record. A range without bounds would match every record with the field.
        if (value is null)
        {
            return new BoolQuery { MustNot = [new MatchAllQuery()] };
        }

        // A date with milliseconds, or Elasticsearch rounds the bound to the end of its second.
        value = DateText(value) ?? value;

        return nodeType switch
        {
            ExpressionType.GreaterThan => new UntypedRangeQuery(propertyStorageName) { Gt = value },
            ExpressionType.GreaterThanOrEqual => new UntypedRangeQuery(propertyStorageName) { Gte = value },
            ExpressionType.LessThan => new UntypedRangeQuery(propertyStorageName) { Lt = value },
            ExpressionType.LessThanOrEqual => new UntypedRangeQuery(propertyStorageName) { Lte = value },

            _ => throw new InvalidOperationException("Unreachable")
        };
    }

    private Query TranslateAndAlso(Expression left, Expression right)
    {
        var leftFilter = Translate(left);
        var rightFilter = Translate(right);

        return leftFilter && rightFilter;
    }

    private Query TranslateOrElse(Expression left, Expression right)
    {
        var leftFilter = Translate(left);
        var rightFilter = Translate(right);

        return leftFilter || rightFilter;
    }

    private Query TranslateNot(Expression expression)
    {
        var filter = Translate(expression);

        return !filter;
    }

    private Query TranslateMethodCall(MethodCallExpression methodCall)
    {
        if (TryMatchContains(methodCall, out var source, out var item))
        {
            return TranslateContains(source, item);
        }

        // Enumerable.Any() with a Contains predicate (r => r.Strings.Any(s => values.Contains(s))).
        if (methodCall is { Method.Name: nameof(Enumerable.Any), Arguments: [var anySource, LambdaExpression lambda] }
            && methodCall.Method.DeclaringType == typeof(Enumerable))
        {
            return TranslateAny(anySource, lambda);
        }

        throw new NotSupportedException($"Unsupported method call: {methodCall.Method.DeclaringType?.Name}.{methodCall.Method.Name}.");
    }

    private Query TranslateAny(Expression source, LambdaExpression lambda)
    {
        // r.Strings.Any(s => values.Contains(s)): a terms query matches a document when any element of the field is one of the values.
        if (!TryBindProperty(source, out var property)
            || lambda.Body is not MethodCallExpression containsCall
            || !TryMatchContains(containsCall, out var values, out var item)
            || item != lambda.Parameters[0])
        {
            throw new NotSupportedException("Unsupported method call: Enumerable.Any.");
        }

        var elements = values switch
        {
            NewArrayExpression newArray => newArray.Expressions.Select(e => TryGetConstant(e, out var value)
                ? value
                : throw new NotSupportedException("Inline array elements must be constants.")),
            ConstantExpression { Value: IEnumerable enumerable and not string } => enumerable.Cast<object?>(),
            _ => throw new NotSupportedException("Unsupported method call: Enumerable.Any.")
        };

        return new TermsQuery(property.StorageName, new TermsQueryField(elements.Select(ToFieldValue).ToArray()));
    }

    private Query TranslateContains(Expression source, Expression item)
    {
        switch (source)
        {
            // Contains over field enumerable.
            case var _ when TryBindProperty(source, out var enumerableProperty):
            {
                if (!TryGetConstant(item, out var value))
                {
                    throw new NotSupportedException("Value must be a constant.");
                }

                return new TermsQuery(enumerableProperty.StorageName, new TermsQueryField([ToFieldValue(value)]));
            }

            // Contains over inline enumerable.
            case NewArrayExpression newArray:
            {
                var elements = new object?[newArray.Expressions.Count];

                for (var i = 0; i < newArray.Expressions.Count; i++)
                {
                    if (!TryGetConstant(newArray.Expressions[i], out var elementValue))
                    {
                        throw new NotSupportedException("Inline array elements must be constants.");
                    }

                    elements[i] = elementValue;
                }

                return ProcessInlineEnumerable(elements, item);
            }

            case ConstantExpression { Value: IEnumerable enumerable and not string }:
            {
                return ProcessInlineEnumerable(enumerable, item);
            }

            default:
                throw new NotSupportedException("Unsupported Contains filter.");
        }

        Query ProcessInlineEnumerable(IEnumerable elements, Expression item)
        {
            if (!TryBindProperty(item, out var property))
            {
                throw new NotSupportedException("Unsupported item type in Contains filter.");
            }

            var values = new List<FieldValue>();
            var containsNull = false;

            foreach (var element in elements)
            {
                if (element is null)
                {
                    containsNull = true;
                    continue;
                }

                values.Add(ToFieldValue(property, element));
            }

            if (!containsNull)
            {
                return new TermsQuery(FieldName(property), new TermsQueryField(values.ToArray()));
            }

            // null is the records without the field: a terms query takes no null.
            Query missing = new BoolQuery { MustNot = [new ExistsQuery(FieldName(property))] };

            return values.Count == 0
                ? missing
                : new BoolQuery
                {
                    Should = [new TermsQuery(FieldName(property), new TermsQueryField(values.ToArray())), missing],
                    MinimumShouldMatch = 1
                };
        }
    }

    // The key of a record is the _id of its document: the document has no field for it.
    private static string FieldName(PropertyModel property) => property is KeyPropertyModel ? "_id" : property.StorageName;

    private static string RangeFieldName(PropertyModel property)
        => property is KeyPropertyModel
            ? throw new NotSupportedException("Elasticsearch does not compare the key, the _id of a document, by range; use == or Contains.")
            : property.StorageName;

    // The value of the key is the id the connector writes for it.
    private FieldValue ToFieldValue(PropertyModel property, object? value)
        => property is KeyPropertyModel && value is not null
            ? FieldValue.String(ElasticsearchKeyMapping.KeyToElasticsearchId(value))
            : ToFieldValue(value);

    /// <summary>
    /// Gets a <see cref="DateTime"/> or a <see cref="DateTimeOffset"/> as text with milliseconds and its offset, or
    /// <see langword="null"/> for another value. Without milliseconds Elasticsearch takes the whole second for a term, and the
    /// end of the second for the bound of a range; a date field keeps milliseconds, so the ticks below them are dropped.
    /// </summary>
    private static string? DateText(object? value) => value switch
    {
        DateTimeOffset dateTimeOffset => dateTimeOffset.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture),
        DateTime dateTime => dateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffK", CultureInfo.InvariantCulture),
        _ => null
    };

    /// <summary>
    /// Gets the value of a constant, also of one converted to its nullable type, as C# writes a value compared with a nullable
    /// property (<c>r => r.NullableInt == 0</c>) or an element of an array of a nullable type.
    /// </summary>
    private static bool TryGetConstant(Expression expression, out object? value)
    {
        switch (expression)
        {
            case ConstantExpression constant:
                value = constant.Value;
                return true;

            case UnaryExpression { NodeType: ExpressionType.Convert, Operand: ConstantExpression constant } convert
                when Nullable.GetUnderlyingType(convert.Type) == constant.Type:
                value = constant.Value;
                return true;

            default:
                value = null;
                return false;
        }
    }

    /// <summary>
    /// Gets the value to compare a field with. A date, a time, a <see cref="decimal" /> or a <see cref="Guid" /> is compared
    /// with the text the source serializer stores it as.
    /// </summary>
    private FieldValue ToFieldValue(object? value)
    {
        if (DateText(value) is { } date)
        {
            return FieldValue.String(date);
        }

        var serializeAsText = value is decimal or Guid;
#if NET
        serializeAsText |= value is DateOnly or TimeOnly;
#endif

        if (!serializeAsText)
        {
            return FieldValue.FromValue(value);
        }

        return SerializeSource(value) switch
        {
            JsonValue text when text.GetValueKind() is JsonValueKind.String => FieldValue.String(text.GetValue<string>()),
            JsonValue number when number.GetValueKind() is JsonValueKind.Number => FieldValue.String(number.ToJsonString()),
            _ => throw new NotSupportedException($"Unsupported value type '{value!.GetType().Name}'.")
        };
    }

    private JsonNode? SerializeSource(object? value)
    {
        if (_elasticsearchClientSettings.SourceSerializer.TryGetJsonSerializerOptions(out var options))
        {
            return JsonSerializer.SerializeToNode(value, options);
        }

        using var stream = _elasticsearchClientSettings.MemoryStreamFactory.Create();

        _elasticsearchClientSettings.SourceSerializer.Serialize(value, stream);
        stream.Position = 0;

        return _elasticsearchClientSettings.SourceSerializer.Deserialize<JsonNode>(stream);
    }
}
