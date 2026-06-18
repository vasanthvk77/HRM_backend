using System.Text.Json;
using System.Text.Json.Serialization;
using backend.Services;

namespace backend.Services;

/// <summary>
/// A "Clever" JSON Converter that automatically encodes integers to HashIds (for outgoing JSON)
/// and decodes string HashIds back into integers (for incoming JSON).
/// </summary>
public class HashIdJsonConverter : JsonConverter<int>
{
    private readonly IHashIdService _hashIdService;

    public HashIdJsonConverter(IHashIdService hashIdService)
    {
        _hashIdService = hashIdService;
    }

    public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            var hashStr = reader.GetString();
            return _hashIdService.Decode(hashStr);
        }
        
        // If it's already a number (unlikely if coming from UI), try to return it
        if (reader.TokenType == JsonTokenType.Number) 
            return reader.GetInt32();

        return 0;
    }

    public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options)
    {
        // Don't hash 0 or negative IDs (usually special cases)
        if (value <= 0)
        {
            writer.WriteNumberValue(value);
            return;
        }

        var encoded = _hashIdService.Encode(value);
        writer.WriteStringValue(encoded);
    }

    public static void ApplyHashIdConverters(System.Text.Json.Serialization.Metadata.JsonTypeInfo jsonTypeInfo, HashIdJsonConverter intConverter, HashIdJsonConverterNullable intNullableConverter, HashIdJsonConverterList listIntConverter)
    {
        if (jsonTypeInfo.Kind != System.Text.Json.Serialization.Metadata.JsonTypeInfoKind.Object) return;
        foreach (var property in jsonTypeInfo.Properties)
        {
            var type = property.PropertyType;
            var name = property.Name;

            // 1. Handle single int or int? (id, managerId, organizationId, etc.)
            // Use a more specific suffix check to avoid matching words like 'paid', 'grid', 'liquid'
            if ((type == typeof(int) || type == typeof(int?)) &&
                (name.Equals("id", StringComparison.OrdinalIgnoreCase) || name.EndsWith("Id", StringComparison.OrdinalIgnoreCase)))
            {
                property.CustomConverter = type == typeof(int) ? (JsonConverter)intConverter : (JsonConverter)intNullableConverter;
            }

            // 2. Handle List<int> properties ending in 'Ids' (e.g. EmployeeIds)
            else if (type == typeof(List<int>) &&
                name.EndsWith("ids", StringComparison.OrdinalIgnoreCase))
            {
                property.CustomConverter = listIntConverter;
            }
        }
    }
}

/// <summary>
/// A version of HashIdJsonConverter for nullable integers (int?).
/// </summary>
public class HashIdJsonConverterNullable : JsonConverter<int?>
{
    private readonly IHashIdService _hashIdService;

    public HashIdJsonConverterNullable(IHashIdService hashIdService)
    {
        _hashIdService = hashIdService;
    }

    public override int? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;

        if (reader.TokenType == JsonTokenType.String)
        {
            var hashStr = reader.GetString();
            if (string.IsNullOrEmpty(hashStr)) return null;
            var decoded = _hashIdService.Decode(hashStr);
            return decoded > 0 ? decoded : null;
        }
        
        if (reader.TokenType == JsonTokenType.Number) 
            return reader.GetInt32();

        return null;
    }

    public override void Write(Utf8JsonWriter writer, int? value, JsonSerializerOptions options)
    {
        if (value == null || value <= 0)
        {
            writer.WriteNumberValue(value ?? 0);
            return;
        }

        var encoded = _hashIdService.Encode(value.Value);
        writer.WriteStringValue(encoded);
    }
}

/// <summary>
/// A version of HashIdJsonConverter for lists of integers (List<int>).
/// </summary>
public class HashIdJsonConverterList : JsonConverter<List<int>>
{
    private readonly IHashIdService _hashIdService;

    public HashIdJsonConverterList(IHashIdService hashIdService)
    {
        _hashIdService = hashIdService;
    }

    public override List<int>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;

        var list = new List<int>();
        if (reader.TokenType == JsonTokenType.StartArray)
        {
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                if (reader.TokenType == JsonTokenType.String)
                {
                    var hashStr = reader.GetString();
                    if (!string.IsNullOrEmpty(hashStr))
                    {
                        var decoded = _hashIdService.Decode(hashStr);
                        if (decoded > 0) list.Add(decoded);
                    }
                }
                else if (reader.TokenType == JsonTokenType.Number)
                {
                    list.Add(reader.GetInt32());
                }
            }
        }
        else if (reader.TokenType == JsonTokenType.String)
        {
            // Handle single string case if accidentally sent as string instead of array
            var hashStr = reader.GetString();
            if (!string.IsNullOrEmpty(hashStr))
            {
                var decoded = _hashIdService.Decode(hashStr);
                if (decoded > 0) list.Add(decoded);
            }
        }
        return list;
    }

    public override void Write(Utf8JsonWriter writer, List<int> value, JsonSerializerOptions options)
    {
        if (value == null)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStartArray();
        foreach (var id in value)
        {
            if (id <= 0)
                writer.WriteNumberValue(id);
            else
                writer.WriteStringValue(_hashIdService.Encode(id));
        }
        writer.WriteEndArray();
    }
}
