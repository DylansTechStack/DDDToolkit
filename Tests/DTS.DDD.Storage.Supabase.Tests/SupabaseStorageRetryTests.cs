using System.Net;
using System.Net.Sockets;

namespace DTS.DDD.Storage.Supabase.Tests;

/// <summary>Requests to a server that breaks the connection.</summary>
public sealed class SupabaseStorageRetryTests
{
    private static readonly StorageObject Report = new("reports", "harbor-works/quay-inspection.pdf");
    private static readonly byte[] Pdf = [0x25, 0x50, 0x44, 0x46];

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_write_whose_connection_broke_is_sent_again_with_the_same_content()
    {
        var server = new Server(Broken, () => Json(HttpStatusCode.OK, "{}"));
        using var storage = StorageOn(server);

        await storage.WriteAsync(Report, Pdf, "application/pdf", overwrite: false, Cancel);

        server.Bodies.Should().HaveCount(2).And.AllSatisfy(body => body.Should().Equal(Pdf));
    }

    [Fact]
    public async Task The_third_broken_connection_reaches_the_caller()
    {
        var server = new Server(Broken, Broken, Broken);
        using var storage = StorageOn(server);

        var write = () => storage.WriteAsync(Report, Pdf, "application/pdf", overwrite: false, Cancel);

        await write.Should().ThrowAsync<HttpRequestException>();
        server.Bodies.Should().HaveCount(3);
    }

    [Fact]
    public async Task An_object_at_the_path_after_a_broken_connection_gives_the_error_of_the_connection()
    {
        var server = new Server(Broken, Duplicate);
        using var storage = StorageOn(server);

        var write = () => storage.WriteAsync(Report, Pdf, "application/pdf", overwrite: false, Cancel);

        await write.Should().ThrowAsync<HttpRequestException>();
        server.Bodies.Should().HaveCount(2);
    }

    [Fact]
    public async Task A_refusal_of_Storage_is_not_sent_again()
    {
        var server = new Server(Duplicate);
        using var storage = StorageOn(server);

        var write = () => storage.WriteAsync(Report, Pdf, "application/pdf", overwrite: false, Cancel);

        await write.Should().ThrowAsync<SupabaseStorageException>();
        server.Bodies.Should().ContainSingle();
    }

    [Fact]
    public async Task A_refused_certificate_is_not_sent_again()
    {
        var server = new Server(() => throw new HttpRequestException(HttpRequestError.SecureConnectionError, "refused", new IOException()));
        using var storage = StorageOn(server);

        var write = () => storage.WriteAsync(Report, Pdf, "application/pdf", overwrite: false, Cancel);

        await write.Should().ThrowAsync<HttpRequestException>();
        server.Bodies.Should().ContainSingle();
    }

    [Fact]
    public async Task A_read_whose_connection_broke_is_sent_again()
    {
        var server = new Server(Broken, () => new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(Pdf) });
        using var storage = StorageOn(server);

        (await storage.ReadStartAsync(Report, 4, Cancel)).Should().Equal(Pdf);
    }

    private static HttpResponseMessage Broken()
        => throw new HttpRequestException("An error occurred while sending the request.", new IOException("broken", new SocketException((int)SocketError.ConnectionReset)));

    private static HttpResponseMessage Duplicate()
        => Json(HttpStatusCode.BadRequest, """{"statusCode":"409","error":"Duplicate","message":"The resource already exists"}""");

    private static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status) { Content = new StringContent(body) };

    private static SupabaseStorage StorageOn(Server server)
        => new(new SupabaseStorageOptions { ProjectUrl = "https://ref.supabase.co" }, "sb_secret_fake", server);

    /// <summary>Gives one answer per request, in order, and keeps the bodies of the requests.</summary>
    private sealed class Server(params Func<HttpResponseMessage>[] answers) : HttpMessageHandler
    {
        public List<byte[]> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Bodies.Add(request.Content is { } content ? await content.ReadAsByteArrayAsync(cancellationToken) : []);
            return answers[Bodies.Count - 1]();
        }
    }
}
