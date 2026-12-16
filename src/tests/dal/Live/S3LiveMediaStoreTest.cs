using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Amazon.S3;
using AwesomeAssertions;
using Microsoft.Extensions.Options;
using TNO.Core.Storage.Configuration;
using TNO.Core.Storage.Live;

namespace TNO.Test.DAL.Live;

/// <summary>
/// S3LiveMediaStore: the requests it sends are ones our S3-compatible object store accepts.
/// </summary>
public sealed class S3LiveMediaStoreTest : IDisposable
{
    private readonly FakeS3 _s3 = new();
    private readonly S3LiveMediaStore _store;

    public S3LiveMediaStoreTest()
    {
        _store = new S3LiveMediaStore(
            new S3Options { BucketName = "bucket", ServiceUrl = _s3.Url, AccessKey = "key", SecretKey = "secret" },
            Options.Create(new LiveMediaOptions { S3Prefix = "live" }));
    }

    public void Dispose()
    {
        _store.Dispose();
        _s3.Dispose();
    }

    [Fact]
    public async Task DeletePrefixAsync_DeletesEveryObjectUnderThePrefixOnly()
    {
        for (var i = 0; i < 25; i++) _s3.Objects[$"live/4/{i}.ts"] = true;
        _s3.Objects["live/4/state.json"] = true;
        _s3.Objects["live/40/0.ts"] = true;

        await _store.DeletePrefixAsync(LiveMediaKey.EventPrefix(4), TestContext.Current.CancellationToken);

        _s3.Objects.Keys.Should().BeEquivalentTo("live/40/0.ts");
    }

    [Fact]
    public async Task DeletePrefixAsync_ReportsAnObjectThatCannotBeDeleted()
    {
        _s3.Objects["live/4/0.ts"] = true;
        _s3.RejectDeletes = true;

        var act = () => _store.DeletePrefixAsync(LiveMediaKey.EventPrefix(4), TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<AmazonS3Exception>();
    }

    /// <summary>
    /// An S3 endpoint that, like our object store, rejects a multi-object delete without a Content-MD5 header.
    /// </summary>
    private sealed class FakeS3 : IDisposable
    {
        private readonly HttpListener _listener = new();

        public ConcurrentDictionary<string, bool> Objects { get; } = new();
        public bool RejectDeletes { get; set; }
        public string Url { get; }

        public FakeS3()
        {
            using (var socket = new TcpListener(IPAddress.Loopback, 0))
            {
                socket.Start();
                this.Url = $"http://localhost:{((IPEndPoint)socket.LocalEndpoint).Port}/";
            }
            _listener.Prefixes.Add(this.Url);
            _listener.Start();
            _ = Task.Run(ListenAsync);
        }

        private async Task ListenAsync()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync();
                }
                catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
                {
                    return;
                }
                var (status, body) = Handle(context.Request);
                context.Response.StatusCode = status;
                if (body != null)
                {
                    context.Response.ContentType = "application/xml";
                    await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(body));
                }
                context.Response.Close();
            }
        }

        private (int Status, string? Body) Handle(HttpListenerRequest request)
        {
            if (request.HttpMethod == "GET")
            {
                var prefix = request.QueryString["prefix"] ?? "";
                var contents = this.Objects.Keys.Where(k => k.StartsWith(prefix)).Select(k => $"<Contents><Key>{k}</Key><Size>1</Size></Contents>");
                return (200, $"<ListBucketResult><Name>bucket</Name><IsTruncated>false</IsTruncated>{String.Concat(contents)}</ListBucketResult>");
            }
            if (request.HttpMethod == "POST" && request.Headers["Content-MD5"] == null)
                return (400, "<Error><Code>InvalidRequest</Code><Message>Missing required header for this request: Content-MD5</Message></Error>");
            if (request.HttpMethod == "DELETE" && !this.RejectDeletes)
            {
                this.Objects.TryRemove(request.Url!.AbsolutePath["/bucket/".Length..], out _);
                return (204, null);
            }
            return (403, "<Error><Code>AccessDenied</Code><Message>Access Denied</Message></Error>");
        }

        public void Dispose() => _listener.Close();
    }
}
