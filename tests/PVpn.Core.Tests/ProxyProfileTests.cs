using System.Text;
using System.Text.Json.Nodes;
using PVpn.Core.Config;
using PVpn.Core.Cores;
using PVpn.Core.Profiles;

namespace PVpn.Core.Tests;

// Подключение через обычные прокси (SOCKS5, HTTP, HTTPS): парсер, сериализация, конфиги xray и проверка реальным ядром.
public class ProxyProfileTests
{
    private const string SocksAuth = "socks5://alice:s3cr%40t@203.0.113.30:1080#my-socks";
    private const string SocksNoAuth = "socks5://203.0.113.30:1080";
    private const string HttpAuth = "http://bob:p4ss@203.0.113.31:8080#my-http";
    private const string HttpsAuth = "https://carol:topsecret@proxy.example.com:8443?sni=edge.example.com#my-https";
    private const string HttpsPinned = "https://carol:topsecret@203.0.113.32:8443?sni=proxy.example.com&pcs=AA:BB:CC:DD:EE:FF:00:11:22:33:44:55:66:77:88:99:AA:BB:CC:DD:EE:FF:00:11:22:33:44:55:66:77:88:99&vcn=real.example.com#pinned-https";

    [Fact]
    public void ParsesProxyUrls()
    {
        var s = Assert.IsType<ProxyProfile>(LinkParser.Parse(SocksAuth));
        Assert.Equal((ProxyScheme.Socks5, "my-socks", "203.0.113.30", 1080, "alice", "s3cr@t"),
            (s.Scheme, s.Name, s.Host, s.Port, s.Username, s.Password));
        Assert.Equal("SOCKS5", s.ProtocolLabel);
        Assert.Equal(ServerTransport.Tcp, s.Transport);
        Assert.Contains("s3cr@t", s.Secrets);

        var sNoAuth = Assert.IsType<ProxyProfile>(LinkParser.Parse(SocksNoAuth));
        Assert.Equal(("203.0.113.30:1080", (string?)null, (string?)null), (sNoAuth.Name, sNoAuth.Username, sNoAuth.Password));
        Assert.Empty(sNoAuth.Secrets);

        // socks:// с base64(user:pass)
        var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("user1:pass1"));
        var sB64 = Assert.IsType<ProxyProfile>(LinkParser.Parse($"socks://{b64}@203.0.113.30:1080#b64"));
        Assert.Equal((ProxyScheme.Socks5, "user1", "pass1"), (sB64.Scheme, sB64.Username, sB64.Password));

        var h = Assert.IsType<ProxyProfile>(LinkParser.Parse(HttpAuth));
        Assert.Equal((ProxyScheme.Http, "my-http", "203.0.113.31", 8080, "bob", "p4ss"),
            (h.Scheme, h.Name, h.Host, h.Port, h.Username, h.Password));
        Assert.Equal("HTTP", h.ProtocolLabel);

        var hs = Assert.IsType<ProxyProfile>(LinkParser.Parse(HttpsAuth));
        Assert.Equal((ProxyScheme.Https, "my-https", "proxy.example.com", 8443, "edge.example.com"),
            (hs.Scheme, hs.Name, hs.Host, hs.Port, hs.Sni));
        Assert.Equal("HTTPS", hs.ProtocolLabel);
    }

    [Fact]
    public void ParsesPlainProxyLinesAndRejectsVpnLinks()
    {
        var text = """
            # комментарий
            203.0.113.10:1080
            203.0.113.11:1080:usr:pwd:with:colon
            admin:pass123@203.0.113.12:3128#office
            [2001:db8::1]:1080:v6user:v6pass
            http://u:p@203.0.113.13:8080#explicit-http
            https://203.0.113.14:8443#explicit-https
            """;
        var res = LinkParser.ParseProxyLines(text, ProxyScheme.Socks5);
        Assert.Empty(res.Errors);
        Assert.Equal(6, res.Profiles.Count);

        var p0 = Assert.IsType<ProxyProfile>(res.Profiles[0]);
        Assert.Equal((ProxyScheme.Socks5, "203.0.113.10", 1080, (string?)null, (string?)null),
            (p0.Scheme, p0.Host, p0.Port, p0.Username, p0.Password));

        var p1 = Assert.IsType<ProxyProfile>(res.Profiles[1]);
        Assert.Equal(("usr", "pwd:with:colon"), (p1.Username, p1.Password));

        var p2 = Assert.IsType<ProxyProfile>(res.Profiles[2]);
        Assert.Equal(("office", "203.0.113.12", 3128, "admin", "pass123"), (p2.Name, p2.Host, p2.Port, p2.Username, p2.Password));

        var p3 = Assert.IsType<ProxyProfile>(res.Profiles[3]);
        Assert.Equal(("2001:db8::1", 1080, "v6user", "v6pass"), (p3.Host, p3.Port, p3.Username, p3.Password));

        Assert.Equal(ProxyScheme.Http, Assert.IsType<ProxyProfile>(res.Profiles[4]).Scheme);
        Assert.Equal(ProxyScheme.Https, Assert.IsType<ProxyProfile>(res.Profiles[5]).Scheme);

        // VPN-ссылка на вкладке прокси должна давать понятную ошибку.
        var bad = LinkParser.ParseProxyLines(LinkParserTests.VisionLink);
        Assert.Empty(bad.Profiles);
        Assert.Single(bad.Errors);
        Assert.Contains("Серверы", bad.Errors[0].Message);
    }

    [Fact]
    public void ParseManyIgnoresRegularHttpUrlsButFindsSocks()
    {
        var text = $"См. https://example.com/sub и http://192.168.1.1\n{SocksAuth}";
        var res = LinkParser.ParseMany(text);
        Assert.Empty(res.Errors);
        var only = Assert.Single(res.Profiles);
        Assert.IsType<ProxyProfile>(only);
        Assert.Equal("my-socks", only.Name);
    }

    [Fact]
    public void BuildProxyLinkRoundTrips()
    {
        var link = LinkParser.BuildProxyLink(ProxyScheme.Https, "2001:db8::5", 8443, "a@b", "c:d#e", "Дом #1");
        var p = Assert.IsType<ProxyProfile>(LinkParser.Parse(link));
        Assert.Equal((ProxyScheme.Https, "2001:db8::5", 8443, "a@b", "c:d#e", "Дом #1"),
            (p.Scheme, p.Host, p.Port, p.Username, p.Password, p.Name));
    }

    [Fact]
    public void ProxyCannotJoinAutoSelectAndRoundTripsInStore()
    {
        var p = Assert.IsType<ProxyProfile>(LinkParser.Parse(HttpsAuth));
        Assert.False(AutoSelect.CanJoin(p));

        var path = Path.Combine(Path.GetTempPath(), $"cup-proxy-{Guid.NewGuid():N}.dat");
        try
        {
            var store = new ProfileStore(path);
            store.Save(new ProfileData { Profiles = [p], SelectedId = p.Id });
            var loaded = store.Load();
            var back = Assert.IsType<ProxyProfile>(Assert.Single(loaded.Profiles));
            Assert.Equal((p.Scheme, p.Host, p.Port, p.Username, p.Password, p.Sni),
                (back.Scheme, back.Host, back.Port, back.Username, back.Password, back.Sni));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void BuildsExpectedXrayOutbounds()
    {
        JsonObject Out(string link) => (JsonObject)XrayConfigBuilder.Build(LinkParser.Parse(link), ConfigBuilderTests.TunOptions())["outbounds"]![0]!;

        var socks = Out(SocksAuth);
        Assert.Equal("socks", (string?)socks["protocol"]);
        Assert.Equal("203.0.113.30", (string?)socks["settings"]!["address"]);
        Assert.Equal(1080, (int?)socks["settings"]!["port"]);
        Assert.Equal("alice", (string?)socks["settings"]!["user"]);
        Assert.Equal("s3cr@t", (string?)socks["settings"]!["pass"]);
        Assert.Null(socks["settings"]!["servers"]);
        Assert.Null(socks["streamSettings"]?["security"]);

        var socksNoAuth = Out(SocksNoAuth);
        Assert.Equal("203.0.113.30", (string?)socksNoAuth["settings"]!["address"]);
        Assert.Null(socksNoAuth["settings"]!["user"]);
        Assert.Null(socksNoAuth["settings"]!["pass"]);
        Assert.Null(socksNoAuth["settings"]!["servers"]);

        var http = Out(HttpAuth);
        Assert.Equal("http", (string?)http["protocol"]);
        Assert.Equal("203.0.113.31", (string?)http["settings"]!["address"]);
        Assert.Equal(8080, (int?)http["settings"]!["port"]);
        Assert.Equal("bob", (string?)http["settings"]!["user"]);
        Assert.Equal("p4ss", (string?)http["settings"]!["pass"]);
        Assert.Null(http["settings"]!["servers"]);
        Assert.Null(http["streamSettings"]?["security"]);

        var https = Out(HttpsPinned);
        Assert.Equal("http", (string?)https["protocol"]);
        Assert.Equal("tls", (string?)https["streamSettings"]!["security"]);
        Assert.Equal("proxy.example.com", (string?)https["streamSettings"]!["tlsSettings"]!["serverName"]);
        Assert.Equal("real.example.com", (string?)https["streamSettings"]!["tlsSettings"]!["verifyPeerCertByName"]);
        Assert.NotNull(https["streamSettings"]!["tlsSettings"]!["pinnedPeerCertSha256"]);
    }

    [Theory]
    [InlineData(SocksAuth)]
    [InlineData(SocksNoAuth)]
    [InlineData(HttpAuth)]
    [InlineData(HttpsAuth)]
    [InlineData(HttpsPinned)]
    public async Task XrayAcceptsProxyConfigs(string link)
    {
        var profile = LinkParser.Parse(link);
        var cores = CorePaths.Resolve(allowDevFallback: true);
        foreach (var options in new[] { ConfigBuilderTests.TunOptions(), new XrayOptions { SocksPort = 10808, HttpPort = 10809 } })
        {
            var r = await CoreValidator.ValidateXrayAsync(cores, XrayConfigBuilder.Build(profile, options).ToJsonString());
            Assert.True(r.Ok, r.Output);
        }
    }
}
