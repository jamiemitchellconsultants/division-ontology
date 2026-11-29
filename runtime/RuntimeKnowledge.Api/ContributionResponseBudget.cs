using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Amazon.Lambda.APIGatewayEvents;
using Amazon.Lambda.AspNetCoreServer;
using Amazon.Lambda.Core;
using Amazon.Lambda.Serialization.SystemTextJson;
using Microsoft.Extensions.Primitives;

namespace RuntimeKnowledge.Api;

public sealed class ContributionResponseBudget
{
    public const int MaxBytes = 5 * 1024 * 1024;
    internal const string JsonContentType = "application/json; charset=utf-8";
    internal const string InvocationHeader = "X-Workspace-Invocation-Id";
    internal static readonly object CoveredResponse = new();
    private static readonly BudgetSerializer Serializer = new();
    private static readonly LambdaHosting EncodingRules = new();

    public bool Fits(ReadOnlyMemory<byte> utf8Body, IReadOnlyDictionary<string, string> headers, int statusCode) =>
        Fits(utf8Body.Span, headers.Select(header => KeyValuePair.Create(header.Key, new StringValues(header.Value))), statusCode);

    internal static bool Fits(ReadOnlySpan<byte> utf8Body, IHeaderDictionary headers, int statusCode) =>
        Fits(utf8Body, (IEnumerable<KeyValuePair<string, StringValues>>)headers, statusCode);

    private static bool Fits(ReadOnlySpan<byte> utf8Body, IEnumerable<KeyValuePair<string, StringValues>> headers, int statusCode)
    {
        if (utf8Body.Length > MaxBytes) return false;
        var envelope = CreateEnvelope(headers, statusCode);
        var capacity = MaxBytes - Serializer.FrameBytes(envelope);
        return capacity >= 0 && (envelope.IsBase64Encoded
            ? 4L * ((utf8Body.Length + 2L) / 3)
            : EscapedBytes(utf8Body, capacity)) <= capacity;
    }

    internal static void MarkCovered(HttpContext context, string route) => context.Items[CoveredResponse] = route;

    internal static void PrepareHeaders(HttpContext context)
    {
        context.Response.ContentType = JsonContentType;
        context.Response.Headers[InvocationHeader] =
            context.Items.TryGetValue(AbstractAspNetCoreFunction.LAMBDA_CONTEXT, out var value) && value is ILambdaContext invocation
                ? invocation.AwsRequestId
                : Guid.NewGuid().ToString("D");
    }

    internal static long BodyCapacity(IHeaderDictionary headers, int statusCode) =>
        MaxBytes - Serializer.FrameBytes(CreateEnvelope(headers, statusCode));

    private static APIGatewayHttpApiV2ProxyResponse CreateEnvelope(
        IEnumerable<KeyValuePair<string, StringValues>> headers, int statusCode)
    {
        var result = new APIGatewayHttpApiV2ProxyResponse
        {
            StatusCode = statusCode, Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), Body = ""
        };
        foreach (var (key, value) in headers)
        {
            if (key.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase)) result.Cookies = value.ToArray()!;
            else result.SetHeaderValues(key, value.ToArray()!, false);
        }
        if (!result.Headers.TryGetValue("Content-Type", out var contentType)) result.Headers["Content-Type"] = null!;
        result.Headers.TryGetValue("Content-Encoding", out var contentEncoding);
        result.IsBase64Encoded =
            EncodingRules.GetResponseContentEncodingForContentEncoding(contentEncoding) == ResponseContentEncoding.Base64 ||
            EncodingRules.GetResponseContentEncodingForContentType(contentType) == ResponseContentEncoding.Base64;
        return result;
    }

    // A JSON body is serialized as one string in the proxy. With the Lambda writer's
    // encoder, the escaped byte counts of complete UTF-8 fragments are additive.
    internal static long EscapedBytes(ReadOnlySpan<byte> utf8, long capacity = long.MaxValue)
    {
        Span<byte> buffer = stackalloc byte[4096];
        long bytes = 0;
        while (!utf8.IsEmpty && bytes <= capacity)
        {
            Serializer.Encoder.EncodeUtf8(utf8, buffer, out var consumed, out var written);
            utf8 = utf8[consumed..];
            bytes += written;
        }
        return bytes;
    }

    internal static long Measure(APIGatewayHttpApiV2ProxyResponse actual)
    {
        var frame = new APIGatewayHttpApiV2ProxyResponse
        {
            StatusCode = actual.StatusCode,
            Headers = actual.Headers,
            Cookies = actual.Cookies,
            IsBase64Encoded = actual.IsBase64Encoded,
            Body = actual.Body is null ? null : ""
        };
        var bytes = Serializer.FrameBytes(frame);
        var body = actual.Body.AsSpan();
        Span<char> buffer = stackalloc char[2048];
        while (!body.IsEmpty)
        {
            Serializer.Encoder.Encode(body, buffer, out var consumed, out var written);
            body = body[consumed..];
            bytes += Encoding.UTF8.GetByteCount(buffer[..written]);
        }
        return bytes;
    }

    private sealed class BudgetSerializer : DefaultLambdaJsonSerializer
    {
        public JavaScriptEncoder Encoder => WriterOptions.Encoder!;

        public long FrameBytes(APIGatewayHttpApiV2ProxyResponse frame)
        {
            using var count = new CountingStream();
            using var writer = new Utf8JsonWriter(count, WriterOptions);
            InternalSerialize(writer, frame);
            writer.Flush();
            return count.Length;
        }
    }

    private sealed class CountingStream : Stream
    {
        private long _length;
        public override long Length => _length;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Position { get => _length; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override void Write(byte[] buffer, int offset, int count) => _length += count;
        public override void Write(ReadOnlySpan<byte> buffer) => _length += buffer.Length;
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
