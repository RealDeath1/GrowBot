using System.Text.Json;
using System.Text.Json.Serialization;

namespace GrowBot.Core;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, WriteIndented = true,
    Converters = [typeof(LooseInt), typeof(LooseLong)])]
[JsonSerializable(typeof(Profile))]
[JsonSerializable(typeof(Settings))]
[JsonSerializable(typeof(List<Note>))]
internal sealed partial class JsonShape : JsonSerializerContext;

// The Python version sometimes saved whole numbers as 12.0; read both.
internal sealed class LooseInt : JsonConverter<int>
{
    public override int Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) =>
        r.TryGetInt32(out var v) ? v : (int)Math.Round(r.GetDouble());
    public override void Write(Utf8JsonWriter w, int v, JsonSerializerOptions o) => w.WriteNumberValue(v);
}

internal sealed class LooseLong : JsonConverter<long>
{
    public override long Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) =>
        r.TryGetInt64(out var v) ? v : (long)Math.Round(r.GetDouble());
    public override void Write(Utf8JsonWriter w, long v, JsonSerializerOptions o) => w.WriteNumberValue(v);
}

/// <summary>["w", 0.0, 1.25]</summary>
internal sealed class KeyPressConverter : JsonConverter<KeyPress>
{
    public override KeyPress Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        using var doc = JsonDocument.ParseValue(ref r);
        var e = doc.RootElement;
        return new KeyPress(e[0].GetString()!, e[1].GetDouble(), e[2].GetDouble());
    }

    public override void Write(Utf8JsonWriter w, KeyPress v, JsonSerializerOptions o)
    {
        w.WriteStartArray();
        w.WriteStringValue(v.Key);
        w.WriteNumberValue(v.Down);
        w.WriteNumberValue(v.Up);
        w.WriteEndArray();
    }
}

/// <summary>[time, table, {"Uncommon": 12}, money]</summary>
internal sealed class HarvestConverter : JsonConverter<Harvest>
{
    public override Harvest Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        using var doc = JsonDocument.ParseValue(ref r);
        var e = doc.RootElement;
        return new Harvest
        {
            Time = e[0].GetDouble(),
            Table = e[1].GetInt32(),
            Bags = e[2].EnumerateObject().ToDictionary(p => p.Name, p => (int)Math.Round(p.Value.GetDouble())),
            Money = (long)Math.Round(e[3].GetDouble()),
        };
    }

    public override void Write(Utf8JsonWriter w, Harvest v, JsonSerializerOptions o)
    {
        w.WriteStartArray();
        w.WriteNumberValue(v.Time);
        w.WriteNumberValue(v.Table);
        w.WriteStartObject();
        foreach (var (k, n) in v.Bags) w.WriteNumber(k, n);
        w.WriteEndObject();
        w.WriteNumberValue(v.Money);
        w.WriteEndArray();
    }
}

/// <summary>["Epic", 10], or ["Epic", null] when the number wasn't read</summary>
internal sealed class SafeSlotConverter : JsonConverter<SafeSlot>
{
    public override SafeSlot Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        using var doc = JsonDocument.ParseValue(ref r);
        var e = doc.RootElement;
        return new SafeSlot(e[0].GetString()!, e[1].ValueKind == JsonValueKind.Number ? e[1].GetInt32() : null);
    }

    public override void Write(Utf8JsonWriter w, SafeSlot v, JsonSerializerOptions o)
    {
        w.WriteStartArray();
        w.WriteStringValue(v.Kind);
        if (v.Count is { } n) w.WriteNumberValue(n); else w.WriteNullValue();
        w.WriteEndArray();
    }
}
