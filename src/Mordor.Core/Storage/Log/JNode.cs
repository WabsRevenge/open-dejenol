using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mordor.Core.Storage.Log;

/// <summary>
/// The JSON tree the character log works on (docs/CHARACTER_LOG.md): immutable, so
/// a merge patch shares whatever it does not change, and with each number kept as the text it was
/// written in, so replaying a log gives back exactly what was saved. The game's own
/// <see cref="JsonNode"/> and serializer output come in through <see cref="From(JsonNode)"/> and
/// <see cref="Parse(ReadOnlySpan{byte})"/>; nothing here depends on the shape of the Character class.
///
/// Two numbers are equal when they are the same decimal value however written (<c>5000</c>,
/// <c>5000.00</c>, <c>5e3</c>), never by way of a double, so a change in a digit a double cannot hold
/// is still a change (<see cref="MergePatch.Diff"/>). The hash goes through doubles, as RFC 8785
/// says (<see cref="CanonicalJson"/>).
/// </summary>
public abstract class JNode
{
    private protected JNode() { }

    public static readonly JNull Null = new();
    public static readonly JBool True = new(true), False = new(false);

    /// <summary>
    /// One JSON text, UTF-8, parsed strictly: no comments, no trailing commas, no member named twice
    /// in an object, no lone surrogate in a string. <see cref="JsonException"/> when it is not that.
    /// </summary>
    public static JNode Parse(ReadOnlySpan<byte> utf8)
    {
        var options = new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 64 };
        try
        {
            using var doc = JsonDocument.Parse(utf8.ToArray(), options);
            return FromElement(doc.RootElement);
        }
        catch (Exception e) when (e is InvalidOperationException or FormatException)
        {
            // GetString's answer to an escaped lone surrogate; JNumber's to an exponent past 9 digits
            throw new JsonException(e.Message, e);
        }
    }

    /// <summary><see cref="Parse(ReadOnlySpan{byte})"/> of a string.</summary>
    public static JNode Parse(string json) => Parse(Encoding.UTF8.GetBytes(json));

    /// <summary>The tree of a <see cref="JsonNode"/> (null for JSON null), by way of its UTF-8 text.</summary>
    public static JNode From(JsonNode? node)
    {
        if (node == null) return Null;
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            node.WriteTo(w);
        return Parse(buffer.WrittenSpan);
    }

    private static JNode FromElement(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                var members = new Dictionary<string, JNode>(StringComparer.Ordinal);
                foreach (var p in e.EnumerateObject())
                    if (!members.TryAdd(p.Name, FromElement(p.Value))) throw new JsonException($"the member \"{p.Name}\" twice");
                return new JObject(members);
            case JsonValueKind.Array:
                var items = new JNode[e.GetArrayLength()];
                int i = 0;
                foreach (var x in e.EnumerateArray()) items[i++] = FromElement(x);
                return new JArray(items);
            case JsonValueKind.String: return new JString(e.GetString()!);
            case JsonValueKind.Number: return new JNumber(e.GetRawText());
            case JsonValueKind.True: return True;
            case JsonValueKind.False: return False;
            case JsonValueKind.Null: return Null;
            default: throw new JsonException("not a JSON value");
        }
    }

    /// <summary>A <see cref="JsonNode"/> of this tree, for the game to deserialize (null for JSON null).</summary>
    public JsonNode? ToJsonNode() => JsonNode.Parse(ToText(keepNullMembers: true));

    /// <summary>
    /// This tree as compact JSON: object members in UTF-16 order, strings escaped as RFC 8785 escapes
    /// them, numbers as they were written. The record lines' <c>set</c> is written this way.
    /// Null-valued members are written only when asked for (a merge patch's removals).
    /// </summary>
    public string ToText(bool keepNullMembers)
    {
        var sb = new StringBuilder();
        Write(sb, keepNullMembers, canonicalNumbers: false);
        return sb.ToString();
    }

    internal abstract void Write(StringBuilder sb, bool keepNullMembers, bool canonicalNumbers);

    private string? _canonical;

    /// <summary>
    /// The canonical text (<see cref="CanonicalJson.Text"/>), kept once made: the tree is immutable
    /// and a replayed character shares every part a record did not change, so hashing the next
    /// character makes text only for what changed.
    /// </summary>
    internal string Canonical
    {
        get
        {
            if (_canonical == null)
            {
                var sb = new StringBuilder();
                Write(sb, keepNullMembers: false, canonicalNumbers: true);
                _canonical = sb.ToString();
            }
            return _canonical;
        }
    }

    /// <summary>A member's or an element's text: from its kept canonical text when canonical text is being made.</summary>
    private protected static void WriteChild(StringBuilder sb, JNode child, bool keepNullMembers, bool canonicalNumbers)
    {
        if (!keepNullMembers && canonicalNumbers) sb.Append(child.Canonical);
        else child.Write(sb, keepNullMembers, canonicalNumbers);
    }

    /// <summary>The same tree with every null-valued object member left out, at any depth (arrays keep their nulls).</summary>
    public abstract JNode WithoutNullMembers();

    /// <summary>Deep equality: members by name in any order, arrays element by element, numbers by decimal value.</summary>
    public abstract bool DeepEquals(JNode other);

    public override string ToString() => ToText(keepNullMembers: true);

    /// <summary>A JSON string literal as RFC 8785 3.2.2.2 writes it. A lone surrogate is refused.</summary>
    internal static void WriteString(StringBuilder sb, string s)
    {
        sb.Append('"');
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\b': sb.Append("\\b"); break;
                case '\t': sb.Append("\\t"); break;
                case '\n': sb.Append("\\n"); break;
                case '\f': sb.Append("\\f"); break;
                case '\r': sb.Append("\\r"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else if (char.IsHighSurrogate(c))
                    {
                        if (i + 1 >= s.Length || !char.IsLowSurrogate(s[i + 1])) throw new ArgumentException("a string with a lone surrogate cannot be written");
                        sb.Append(c).Append(s[++i]);
                    }
                    else if (char.IsLowSurrogate(c)) throw new ArgumentException("a string with a lone surrogate cannot be written");
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
    }
}

public sealed class JNull : JNode
{
    internal JNull() { }
    internal override void Write(StringBuilder sb, bool keepNullMembers, bool canonicalNumbers) => sb.Append("null");
    public override JNode WithoutNullMembers() => this;
    public override bool DeepEquals(JNode other) => other is JNull;
}

public sealed class JBool : JNode
{
    public bool Value { get; }
    internal JBool(bool value) => Value = value;
    internal override void Write(StringBuilder sb, bool keepNullMembers, bool canonicalNumbers) => sb.Append(Value ? "true" : "false");
    public override JNode WithoutNullMembers() => this;
    public override bool DeepEquals(JNode other) => other is JBool b && b.Value == Value;
}

public sealed class JString : JNode
{
    public string Value { get; }
    public JString(string value) => Value = value ?? throw new ArgumentNullException(nameof(value));
    internal override void Write(StringBuilder sb, bool keepNullMembers, bool canonicalNumbers) => WriteString(sb, Value);
    public override JNode WithoutNullMembers() => this;
    public override bool DeepEquals(JNode other) => other is JString s && string.Equals(s.Value, Value, StringComparison.Ordinal);
}

/// <summary>A number, kept as the JSON text it was written in.</summary>
public sealed class JNumber : JNode
{
    /// <summary>The number's JSON text, exactly as it was read or given.</summary>
    public string Literal { get; }

    private string? _exact;

    public JNumber(string literal)
    {
        Literal = literal;
        _ = Exact;   // refuses text that is not a JSON number
    }

    /// <summary>
    /// The decimal value, written one way only: <c>-</c> for a negative, the significant digits
    /// with no zeros at either end, <c>e</c> and the power of ten of the last digit; zero is
    /// <c>0</c>, whatever its sign. Equal values give equal text however they were written.
    /// </summary>
    public string Exact => _exact ??= ExactOf(Literal);

    internal override void Write(StringBuilder sb, bool keepNullMembers, bool canonicalNumbers) =>
        sb.Append(canonicalNumbers ? CanonicalJson.Number(this) : Literal);

    public override JNode WithoutNullMembers() => this;
    public override bool DeepEquals(JNode other) => other is JNumber n && n.Exact == Exact;

    /// <summary>The digits and the power of ten of a JSON number's text (<see cref="Exact"/>).</summary>
    internal static (bool Negative, string Digits, long Exponent) Decompose(string s)
    {
        int i = 0;
        bool neg = false;
        if (i < s.Length && s[i] == '-') { neg = true; i++; }
        int intStart = i;
        while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
        int intLen = i - intStart;
        if (intLen == 0 || (intLen > 1 && s[intStart] == '0')) throw new FormatException($"not a JSON number: {s}");
        string digits = s.Substring(intStart, intLen);
        long exp = 0;
        if (i < s.Length && s[i] == '.')
        {
            i++;
            int fracStart = i;
            while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
            if (i == fracStart) throw new FormatException($"not a JSON number: {s}");
            digits += s.Substring(fracStart, i - fracStart);
            exp -= i - fracStart;
        }
        if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
        {
            i++;
            bool eneg = false;
            if (i < s.Length && (s[i] == '+' || s[i] == '-')) { eneg = s[i] == '-'; i++; }
            int expStart = i;
            while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
            if (i == expStart) throw new FormatException($"not a JSON number: {s}");
            string e = s.Substring(expStart, i - expStart).TrimStart('0');
            if (e.Length > 9) throw new FormatException($"a number with an exponent this large is not kept: {s}");
            long ev = e.Length == 0 ? 0 : long.Parse(e, CultureInfo.InvariantCulture);
            exp += eneg ? -ev : ev;
        }
        if (i != s.Length) throw new FormatException($"not a JSON number: {s}");
        int lead = 0;
        while (lead < digits.Length && digits[lead] == '0') lead++;
        digits = digits.Substring(lead);
        int trail = 0;
        while (trail < digits.Length && digits[digits.Length - 1 - trail] == '0') trail++;
        digits = digits.Substring(0, digits.Length - trail);
        exp += trail;
        if (digits.Length == 0) return (false, "", 0);
        return (neg, digits, exp);
    }

    private static string ExactOf(string literal)
    {
        var (neg, digits, exp) = Decompose(literal);
        if (digits.Length == 0) return "0";
        return (neg ? "-" : "") + digits + "e" + exp.ToString(CultureInfo.InvariantCulture);
    }
}

public sealed class JArray : JNode
{
    private readonly JNode[] _items;
    private bool _clean;   // known to have no null members (the tree is immutable)
    public JArray(IEnumerable<JNode> items) => _items = items.ToArray();
    public JArray(params JNode[] items) => _items = (JNode[])items.Clone();
    public IReadOnlyList<JNode> Items => _items;
    public int Count => _items.Length;
    public JNode this[int i] => _items[i];

    internal override void Write(StringBuilder sb, bool keepNullMembers, bool canonicalNumbers)
    {
        sb.Append('[');
        for (int i = 0; i < _items.Length; i++)
        {
            if (i > 0) sb.Append(',');
            WriteChild(sb, _items[i], keepNullMembers, canonicalNumbers);
        }
        sb.Append(']');
    }

    public override JNode WithoutNullMembers()
    {
        if (_clean) return this;
        JNode[]? copy = null;
        for (int i = 0; i < _items.Length; i++)
        {
            var n = _items[i].WithoutNullMembers();
            if (!ReferenceEquals(n, _items[i])) (copy ??= (JNode[])_items.Clone())[i] = n;
        }
        if (copy == null) { _clean = true; return this; }
        return new JArray(copy) { _clean = true };
    }

    public override bool DeepEquals(JNode other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is not JArray a || a._items.Length != _items.Length) return false;
        for (int i = 0; i < _items.Length; i++) if (!_items[i].DeepEquals(a._items[i])) return false;
        return true;
    }
}

public sealed class JObject : JNode
{
    private readonly Dictionary<string, JNode> _members;
    private string[]? _sortedKeys;
    private bool _clean;   // known to have no null members (the tree is immutable)

    public static readonly JObject Empty = new(new Dictionary<string, JNode>(StringComparer.Ordinal));

    public JObject(IEnumerable<KeyValuePair<string, JNode>> members)
    {
        _members = new Dictionary<string, JNode>(StringComparer.Ordinal);
        foreach (var (k, v) in members)
            if (!_members.TryAdd(k, v ?? throw new ArgumentNullException(nameof(members)))) throw new ArgumentException($"the member \"{k}\" twice");
    }

    /// <summary>Takes the dictionary as it is (the parser's and the merge patch's own).</summary>
    internal JObject(Dictionary<string, JNode> members) => _members = members;

    public int Count => _members.Count;
    public IReadOnlyDictionary<string, JNode> Members => _members;
    public bool TryGet(string name, out JNode value) => _members.TryGetValue(name, out value!);
    public JNode? this[string name] => _members.TryGetValue(name, out var v) ? v : null;

    /// <summary>The member names in RFC 8785's order: UTF-16 code units, compared as unsigned numbers.</summary>
    public IReadOnlyList<string> SortedKeys
    {
        get
        {
            if (_sortedKeys == null)
            {
                var keys = _members.Keys.ToArray();
                Array.Sort(keys, string.CompareOrdinal);
                _sortedKeys = keys;
            }
            return _sortedKeys;
        }
    }

    internal Dictionary<string, JNode> CopyMembers() => new(_members, StringComparer.Ordinal);

    internal override void Write(StringBuilder sb, bool keepNullMembers, bool canonicalNumbers)
    {
        sb.Append('{');
        bool first = true;
        foreach (string k in SortedKeys)
        {
            var v = _members[k];
            if (v is JNull && !keepNullMembers) continue;
            if (!first) sb.Append(',');
            first = false;
            WriteString(sb, k);
            sb.Append(':');
            WriteChild(sb, v, keepNullMembers, canonicalNumbers);
        }
        sb.Append('}');
    }

    public override JNode WithoutNullMembers()
    {
        if (_clean) return this;
        Dictionary<string, JNode>? copy = null;
        foreach (var (k, v) in _members)
        {
            if (v is JNull) { (copy ??= CopyMembers()).Remove(k); continue; }
            var n = v.WithoutNullMembers();
            if (!ReferenceEquals(n, v)) (copy ??= CopyMembers())[k] = n;
        }
        if (copy == null) { _clean = true; return this; }
        return new JObject(copy) { _clean = true };
    }

    public override bool DeepEquals(JNode other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is not JObject o || o._members.Count != _members.Count) return false;
        foreach (var (k, v) in _members)
            if (!o._members.TryGetValue(k, out var w) || !v.DeepEquals(w)) return false;
        return true;
    }
}
