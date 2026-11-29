using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mordor.Core;

/// <summary>
/// The Bank written at its full forty slots (<see cref="Character.BankSlots"/>), an empty one as
/// <c>null</c>, as the pack is (docs/design/SAVES-0.2.md 4.1): a slot keeps its place in the file
/// whatever is taken out before it, so a withdrawal changes one slot of the array and not its
/// length. Read back, a <c>null</c> is an empty slot and the empty slots at the end are dropped, as
/// the Bank held them before (an empty slot is one whose item is nought or less, the holes
/// <see cref="Character.DepositToVault"/> fills first). Nothing changes in play. A 0.1 file's
/// shorter list, its holes written as items of nought, reads the same way.
/// </summary>
public sealed class BankSlotsJson : JsonConverter<List<InventorySlot>>
{
    public override List<InventorySlot> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return new();
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException($"the Bank is an array, not {reader.TokenType}");
        var bank = new List<InventorySlot>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            bank.Add(reader.TokenType == JsonTokenType.Null
                ? new InventorySlot()
                : JsonSerializer.Deserialize<InventorySlot>(ref reader, options) ?? new InventorySlot());
        while (bank.Count > 0 && bank[^1].ItemId <= 0) bank.RemoveAt(bank.Count - 1);
        return bank;
    }

    public override void Write(Utf8JsonWriter writer, List<InventorySlot> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        int slots = Math.Max(Character.BankSlots, value.Count);
        for (int i = 0; i < slots; i++)
        {
            if (i < value.Count && value[i] is InventorySlot s && s.ItemId > 0) JsonSerializer.Serialize(writer, s, options);
            else writer.WriteNullValue();
        }
        writer.WriteEndArray();
    }
}
