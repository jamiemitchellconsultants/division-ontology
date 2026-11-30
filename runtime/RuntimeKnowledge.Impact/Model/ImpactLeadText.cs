using System.Text;
using RuntimeKnowledge.Impact.Json;

namespace RuntimeKnowledge.Impact.Model;

/// <summary>Projects large search text into ordered, independently decoded parts.</summary>
public static class ImpactLeadText
{
    private const int PartCharacters = 8192;
    public const int InlineDescriptorBytes = 64 * 1024;

    public static bool NeedsParts(string descriptor) => Encoding.UTF8.GetByteCount(descriptor) > InlineDescriptorBytes;

    public static string Display(string label, string? definition) =>
        definition is null ? label : label + " — " + definition;

    public static IEnumerable<string> Parts(string label, string? definition)
    {
        var normalized = EcmaText.ToLower(Display(label, definition));
        for (var offset = 0; offset < normalized.Length;)
        {
            var length = Math.Min(PartCharacters, normalized.Length - offset);
            if (offset + length < normalized.Length && char.IsHighSurrogate(normalized[offset + length - 1])) length--;
            yield return normalized.Substring(offset, length);
            offset += length;
        }
    }
}
