using System.Text.Json;

namespace RuntimeKnowledge.Store;

/// <summary>Reads a verified input file one object member or array item at a time.</summary>
internal sealed class ImpactInputStream(Stream stream, CancellationToken token)
{
    private const int InitialBytes = 64 * 1024;
    private byte[] _buffer = new byte[InitialBytes];
    private int _start, _end;
    private bool _final;
    private JsonReaderState _state;

    public void Object(Action<string> member)
    {
        Expect(JsonTokenType.StartObject);
        JsonTokenType next;
        while ((next = Next(out var name)) == JsonTokenType.PropertyName) member(name!);
        if (next != JsonTokenType.EndObject) throw new JsonException("Expected an object member.");
    }

    public void Array(Action<JsonElement> item)
    {
        Expect(JsonTokenType.StartArray);
        while (Peek() != JsonTokenType.EndArray) item(Value());
        Expect(JsonTokenType.EndArray);
    }

    public JsonElement Value()
    {
        while (true)
        {
            var reader = Reader();
            if (reader.Read() && JsonDocument.TryParseValue(ref reader, out var document))
            {
                using (document)
                {
                    Consume(ref reader);
                    return document.RootElement.Clone();
                }
            }
            Fill();
        }
    }

    public void Skip()
    {
        if (Next(out _) is not (JsonTokenType.StartObject or JsonTokenType.StartArray)) return;
        var depth = 1;
        while (depth != 0)
        {
            switch (Next(out _))
            {
                case JsonTokenType.StartObject or JsonTokenType.StartArray: depth++; break;
                case JsonTokenType.EndObject or JsonTokenType.EndArray: depth--; break;
                case JsonTokenType.None: throw new JsonException("Incomplete impact input.");
            }
        }
    }

    public JsonTokenType Peek() => Next(out _, consume: false);

    public void Expect(JsonTokenType kind)
    {
        if (Next(out _) != kind) throw new JsonException($"Expected {kind} in impact input.");
    }

    private JsonTokenType Next(out string? property, bool consume = true)
    {
        property = null;
        while (true)
        {
            var reader = Reader();
            if (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.PropertyName) property = reader.GetString();
                if (consume) Consume(ref reader);
                return reader.TokenType;
            }
            if (_final) return JsonTokenType.None;
            Fill();
        }
    }

    private Utf8JsonReader Reader() => new(_buffer.AsSpan(_start, _end - _start), _final, _state);

    private void Consume(ref Utf8JsonReader reader)
    {
        _start += checked((int)reader.BytesConsumed);
        _state = reader.CurrentState;
    }

    private void Fill()
    {
        token.ThrowIfCancellationRequested();
        if (_final) throw new JsonException("Incomplete impact input.");
        var unread = _end - _start;
        if (_start > 0) Buffer.BlockCopy(_buffer, _start, _buffer, 0, unread);
        if (unread == _buffer.Length) System.Array.Resize(ref _buffer, checked(_buffer.Length * 2));
        else if (_buffer.Length > InitialBytes && unread < InitialBytes / 2)
            System.Array.Resize(ref _buffer, InitialBytes);
        _start = 0;
        var read = stream.Read(_buffer, unread, _buffer.Length - unread);
        _end = unread + read;
        _final = read == 0;
    }
}
