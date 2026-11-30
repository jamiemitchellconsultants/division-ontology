using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using RuntimeKnowledge.Impact.Json;
using RuntimeKnowledge.Impact.Model;

namespace RuntimeKnowledge.Impact.Engine;

/// <summary>Verifies a source inspection against the exact bytes in the pinned bundle.</summary>
public static class CodeSupplement
{
    public static JsonObject Verify(ImpactModel model, (string SourceId, string NodeIri) focus, JsonObject supplement) =>
        VerifyOfflineAsync(model, focus, supplement).GetAwaiter().GetResult();

    private static async Task<JsonObject> VerifyOfflineAsync(ImpactModel model, (string SourceId, string NodeIri) focus,
        JsonObject supplement)
    {
        await using var reader = model.OpenReader();
        return await VerifyAsync(reader, focus, supplement, CancellationToken.None);
    }

    internal static async Task<JsonObject> VerifyAsync(IImpactSnapshotReader reader,
        (string SourceId, string NodeIri) focus, JsonObject supplement, CancellationToken token)
    {
        if (supplement["component"] is not JsonObject component ||
            (string?)supplement["sourceId"] != focus.SourceId ||
            (string?)component["sourceId"] != focus.SourceId || (string?)component["nodeIri"] != focus.NodeIri)
            throw new ImpactException("component focus mismatch");

        var sourceId = focus.SourceId;
        var source = await reader.FindAsync("source", sourceId, sourceId, token)
            ?? throw new ImpactException("source unavailable");
        var reason = (string?)supplement["reason"];
        if (string.IsNullOrWhiteSpace(reason)) throw new ImpactException("inspection reason required");

        var path = (string)supplement["path"]!;
        var file = await reader.FileAsync("inspectedSource", sourceId, path, token)
            ?? throw new ImpactException("source path missing");
        var (length, lines) = await ScanAsync(reader, file, null, token);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hash.AppendData(Encoding.ASCII.GetBytes($"blob {length.ToString(CultureInfo.InvariantCulture)}\0"));
        await ScanAsync(reader, file, hash, token);
        var blob = (string)supplement["blobId"]!;
        if (Convert.ToHexStringLower(hash.GetHashAndReset()) != blob) throw new ImpactException("blob mismatch");

        var startLine = (int)supplement["startLine"]!;
        var endLine = (int)supplement["endLine"]!;
        if (startLine < 1 || endLine < startLine || endLine > lines) throw new ImpactException("invalid line range");
        var role = (string?)supplement["role"] ?? "implementation";
        if (source["evidenceSelectors"]?[role] is not JsonArray selectors ||
            !selectors.Any(selector => Glob.Matches((string)selector!, path)))
            throw new ImpactException("role selector mismatch");

        return new JsonObject
        {
            ["sourceId"] = sourceId, ["path"] = path, ["startLine"] = startLine, ["endLine"] = endLine,
            ["blobId"] = blob, ["component"] = component.DeepClone(), ["reason"] = reason, ["role"] = role,
            ["commit"] = (string?)source["commit"], ["basis"] = "architect-inspected"
        };
    }

    private static async Task<(long Length, long Lines)> ScanAsync(IImpactSnapshotReader reader, ImpactEvidenceFile file,
        IncrementalHash? hash, CancellationToken token)
    {
        // Match the CLI's UTF-8 replacement semantics and Git's header length, including for malformed UTF-8.
        var decoder = Encoding.UTF8.GetDecoder();
        var encoder = Encoding.UTF8.GetEncoder();
        var chars = new char[8192];
        var encoded = new byte[Encoding.UTF8.GetMaxByteCount(chars.Length)];
        long length = 0, lines = 1;
        char last = '\0';
        for (var ordinal = 0; (long)ordinal * ImpactReaderLimits.BlockBytes < file.Bytes; ordinal++)
        {
            using var lease = await reader.ReadBlockAsync(file.Sha256, file.Bytes, ordinal, token);
            var bytes = lease.Content;
            var final = (long)ordinal * ImpactReaderLimits.BlockBytes + bytes.Length == file.Bytes;
            while (!bytes.IsEmpty)
            {
                token.ThrowIfCancellationRequested();
                decoder.Convert(bytes.Span, chars, final, out var used, out var count, out _);
                bytes = bytes[used..];
                for (var index = 0; index < count; index++)
                    if (chars[index] == '\n') lines++;
                if (count > 0) last = chars[count - 1];
                var size = encoder.GetBytes(chars.AsSpan(0, count), encoded, final && bytes.IsEmpty);
                length += size;
                hash?.AppendData(encoded.AsSpan(0, size));
            }
        }
        return (length, last == '\n' ? lines - 1 : lines);
    }
}
