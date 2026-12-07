using System.Net;
using System.Net.Sockets;
using TestBuilder.Services;
using TestBuilder.Services.Http;

namespace TestBuilder.Tests.Services;

public class LauncherOptionsTests
{
    [Fact]
    public void LegacyArguments_MatchRtlSessionThenUserContract()
    {
        var options = LauncherOptions.Parse(new[] { "test-session-42", "Тестовый оператор" });
        Assert.True(options.IsValid);
        Assert.Equal("test-session-42", options.SessionId);
        Assert.Equal("Тестовый оператор", options.UserName);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("46")]
    public void CorporateLauncher_PassesSessionUserAndHelpType(string helpType)
    {
        var options = LauncherOptions.Parse(new[] { "test-session-42", "operator", helpType });
        Assert.True(options.IsValid);
        Assert.Equal("test-session-42", options.SessionId);
        Assert.Equal("operator", options.UserName);
        Assert.Equal(int.Parse(helpType), options.LauncherHelpType);
    }

    [Fact]
    public void CorporateLauncher_UnquotedDisplayName_KeepsAllWordsWithoutHelpType()
    {
        var options = LauncherOptions.Parse(new[] { "test-session-42", "Тестовый", "оператор", "46" });
        Assert.True(options.IsValid);
        Assert.Equal("Тестовый оператор", options.UserName);
        Assert.Equal(46, options.LauncherHelpType);
        Assert.False(LauncherOptions.Parse(new[] { "session", "operator", "not-a-help-code" }).IsValid);
        Assert.False(LauncherOptions.Parse(new[] { "session;bad", "operator", "46" }).IsValid);
    }

    [Fact]
    public void NamedArguments_DoNotBecomeSessionAndName()
    {
        var options = LauncherOptions.Parse(new[] { "--user", "Тест", "--session", "42" });
        Assert.True(options.IsValid);
        Assert.Equal("42", options.SessionId);
        Assert.Equal("Тест", options.UserName);
    }

    [Theory]
    [InlineData("--unknown")]
    [InlineData("--engineer")]
    [InlineData("--operator")]
    [InlineData("--session")]
    [InlineData("session;another=value")]
    [InlineData("session&login=admin")]
    [InlineData("session\r\nanything")]
    public void InvalidArguments_FailClosedWithoutEchoingSession(string argument)
    {
        var options = LauncherOptions.Parse(new[] { argument });
        Assert.False(options.IsValid);
        Assert.Empty(options.SessionId);
    }

    [Fact]
    public void LocalLaunch_HasNoLauncherIdentity()
    {
        var options = LauncherOptions.Parse(Array.Empty<string>());
        Assert.True(options.IsValid);
        Assert.Empty(options.SessionId);
        Assert.Empty(options.UserName);
    }

    [Theory]
    [InlineData("https://server.example/api/Api.svc/getSerialNum?devType=PSW")]
    [InlineData("https://server.example/?getSerialNum=1&devType=PSW")]
    public async Task SerialRequest_UsesLegacyHeadersThroughHttpService(string url)
    {
        using var handler = new CaptureHandler();
        using var client = new HttpClient(handler);
        using var service = new HttpRequestService(client, configureRequest: request =>
            LauncherServerClient.ApplyHeaders(request, "test-session", "https://server.example"));
        var result = await service.GetAsync(url, TimeSpan.FromSeconds(1), CancellationToken.None);
        Assert.True(result.IsSuccessStatusCode);
        Assert.Equal("SGUID=session_id=test-session&login=", handler.Cookie);
        Assert.Equal("ftstand", handler.UserAgent);
    }

    [Fact]
    public async Task LabelRequest_UsesCurrentConfiguredOriginAndLauncherSession()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var server = "http://previous.example";
        using var http = LauncherServerClient.Create("test-session", () => server);
        server = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";

        var request = http.GetAsync(server + "/api/api.svc/getdevicehistorylist?findParam=serial&findVal=3200428",
            TimeSpan.FromSeconds(5), timeout.Token);
        using var connection = await listener.AcceptTcpClientAsync(timeout.Token);
        using var stream = connection.GetStream();
        using var reader = new StreamReader(stream, leaveOpen: true);
        var headers = new List<string>();
        while (await reader.ReadLineAsync(timeout.Token) is { Length: > 0 } line)
            headers.Add(line);
        await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\n[]"u8.ToArray(), timeout.Token);

        Assert.Equal("[]", (await request).Body);
        Assert.Contains(headers, h => h.StartsWith("GET /api/api.svc/getdevicehistorylist?findParam=serial", StringComparison.Ordinal));
        Assert.Contains(headers, h => h.Equals("Cookie: SGUID=session_id=test-session&login=", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("http://192.168.0.1/api/Api.svc/getSerialNum")]
    [InlineData("https://other.example/api/Api.svc/getSerialNum")]
    [InlineData("http://server.example/api/Api.svc/getSerialNum")]
    [InlineData("https://server.example/test.shtml")]
    [InlineData("https://other.example/?getSerialNum=1&devType=PSW")]
    [InlineData("https://server.example/test.shtml?getSerialNum=1")]
    [InlineData("https://server.example/?getSerialNum=10")]
    public void Session_IsNotAttachedToDutOrOtherOriginOrUnrelatedEndpoint(string url)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        LauncherServerClient.ApplyHeaders(request, "test-session", "https://server.example");
        Assert.False(request.Headers.Contains("Cookie"));
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public string? Cookie { get; private set; }
        public string? UserAgent { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Cookie = request.Headers.GetValues("Cookie").Single();
            UserAgent = request.Headers.UserAgent.ToString();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("12345") });
        }
    }
}
