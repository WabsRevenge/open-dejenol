using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mordor.Core;

/// <summary>
/// A set of ints written as a JSON array in ascending order, read as the default converter reads
/// one. A <see cref="HashSet{T}"/> has no defined order, so the same set could be written two ways;
/// sorted, equal states give equal text (docs/design/SAVES-0.2.md 4.1, "Sets are written sorted").
/// Reading is unchanged, and any order reads.
/// </summary>
public sealed class SortedIntSetJson : JsonConverter<HashSet<int>>
{
    public override HashSet<int> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException($"a set of numbers is an array, not {reader.TokenType}");
        var set = new HashSet<int>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.Number) throw new JsonException($"a set of numbers holds numbers, not {reader.TokenType}");
            set.Add(reader.GetInt32());
        }
        return set;
    }

    public override void Write(Utf8JsonWriter writer, HashSet<int> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (int i in value.Order()) writer.WriteNumberValue(i);
        writer.WriteEndArray();
    }
}
