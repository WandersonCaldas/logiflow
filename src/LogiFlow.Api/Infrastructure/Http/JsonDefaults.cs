using System.Text.Json;
using System.Text.Json.Serialization;

namespace LogiFlow.Api.Infrastructure.Http;

public static class JsonDefaults
{
    /// <summary>camelCase, sem campos nulos, enums textuais; campo desconhecido rejeitado no contrato de entrada.</summary>
    public static readonly JsonSerializerOptions Web = Configure(new JsonSerializerOptions(JsonSerializerDefaults.Web));

    public static JsonSerializerOptions Configure(JsonSerializerOptions o)
    {
        o.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        o.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
        o.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
        o.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower));
        o.Converters.Add(new UtcDateTimeOffsetConverter());
        return o;
    }
}

/// <summary>Timestamps de resposta em UTC com sufixo Z.</summary>
public sealed class UtcDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var s = reader.GetString() ?? throw new JsonException("Timestamp obrigatório.");
        var t = s.IndexOf('T');
        var tail = t >= 0 ? s[t..] : "";
        if (t < 0 || !(tail.EndsWith('Z') || tail.Contains('+') || tail.Contains('-')) ||
            !DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var v))
            throw new JsonException("Timestamp ISO 8601 com offset obrigatório.");
        return v;
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture));
}
