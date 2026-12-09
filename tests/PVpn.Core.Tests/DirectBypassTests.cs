using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using PVpn.Core.Config;
using PVpn.Core.Cores;
using PVpn.Core.Ipc;
using PVpn.Core.Profiles;
using PVpn.Core.Routing;

namespace PVpn.Core.Tests;

public class DirectBypassTests
{
    private static SingBoxOptions SingBox(DirectBypassOptions? directBypass, SplitTunnelOptions? split = null, bool dnsViaProxy = false) => new()
    {
        SocksPort = 23456,
        SocksUser = "u",
        SocksPassword = "p4ssw0rd",
        ServerAddresses = [IPAddress.Parse("203.0.113.10")],
        BlockQuic = true,
        SplitTunnel = split,
        DirectBypass = directBypass,
        DnsViaProxy = dnsViaProxy,
    };

    [Fact]
    public void ParsesAllSupportedFormatsAndComments()
    {
        var input = """
            # Мои VPS и локальные исключения
            2.56.3.186 # тестовый сервер
            89.47.163.58
            2.56.3.186
            10.0.0.0/8
            2001:db8::1
            2001:db8::/32
            example.com
            .ru
            *.corp.example.org
            пример.рф
            port:22
            PORT:2222
            process:ssh.exe
            process:SSH.EXE
            """;

        var res = DirectBypassRules.Parse(input);
        Assert.True(res.Ok);
        Assert.Equal(["2.56.3.186/32", "89.47.163.58/32", "10.0.0.0/8", "2001:db8::1/128", "2001:db8::/32"], res.Options.IpCidrs);
        Assert.Equal(["example.com", "ru", "corp.example.org", "xn--e1afmkfd.xn--p1ai"], res.Options.Domains);
        Assert.Equal([22, 2222], res.Options.Ports);
        Assert.Equal(["ssh.exe"], res.Options.Processes);
    }

    [Theory]
    [InlineData("port:0")]
    [InlineData("port:70000")]
    [InlineData("port:abc")]
    [InlineData("process:")]
    [InlineData(@"process:C:\Windows\System32\ssh.exe")]
    [InlineData("10.0.0.0/33")]
    [InlineData("0.0.0.0/0")]
    [InlineData("999.1.1.1")]
    [InlineData("10.0.1")]
    [InlineData("12345")]
    [InlineData("bad domain")]
    public void RejectsInvalidLinesWithErrors(string line)
    {
        var res = DirectBypassRules.Parse(line);
        Assert.False(res.Ok);
        Assert.Single(res.Errors);
        Assert.Equal(1, res.Errors[0].Line);
    }

    [Fact]
    public void ValidateNormalizesAndRejectsBadInput()
    {
        var v = DirectBypassRules.Validate(new DirectBypassOptions
        {
            IpCidrs = ["2.56.3.186", "10.0.0.0/8", "2.56.3.186/32"],
            Domains = [".RU", "WWW.Example.com"],
            Ports = [22, 22],
            Processes = ["ssh.exe", "SSH.EXE"],
        });
        Assert.Equal(["2.56.3.186/32", "10.0.0.0/8"], v.IpCidrs);
        Assert.Equal(["ru", "example.com"], v.Domains);
        Assert.Equal([22], v.Ports);
        Assert.Equal(["ssh.exe"], v.Processes);

        Assert.Throws<ConfigException>(() => DirectBypassRules.Validate(new DirectBypassOptions { Ports = [0] }));
        Assert.Throws<ConfigException>(() => DirectBypassRules.Validate(new DirectBypassOptions { IpCidrs = ["bad"] }));
        Assert.Throws<ConfigException>(() => DirectBypassRules.Validate(new DirectBypassOptions { Processes = [@"a\b.exe"] }));
    }

    [Fact]
    public void SingBoxPlacesDirectBypassAboveSplitIpv6AndQuicAndConfiguresDirectDns()
    {
        var db = DirectBypassRules.Parse("""
            2.56.3.186
            10.0.0.0/8
            example.com
            .ru
            port:22
            process:ssh.exe
            """).Options;
        var split = new SplitTunnelOptions
        {
            Mode = SplitTunnelMode.OnlySelected,
            Domains = ["youtube.com"],
        };

        var c = SingBoxConfigBuilder.Build(SingBox(db, split));
        Assert.True((bool)c["route"]!["auto_detect_interface"]!);
        Assert.Equal("direct-dns", (string?)c["route"]!["default_domain_resolver"]);

        var rules = c["route"]!["rules"]!.AsArray();
        var ipRule = rules.Single(r => r!["ip_cidr"]?.AsArray().Any(x => (string?)x == "2.56.3.186/32") == true)!;
        var domRule = rules.Single(r => r!["domain_suffix"]?.AsArray().Any(x => (string?)x == "example.com") == true)!;
        var portRule = rules.Single(r => r!["port"] is JsonArray pa && pa.Any(x => (int?)x == 22))!;
        var procRule = rules.Single(r => r!["process_name"] != null)!;

        Assert.Equal("direct", (string?)ipRule["outbound"]);
        Assert.Equal("direct", (string?)domRule["outbound"]);
        Assert.Equal("direct", (string?)portRule["outbound"]);
        Assert.Equal("direct", (string?)procRule["outbound"]);

        var dnsIndex = rules.IndexOf(rules.Single(r => (string?)r!["protocol"] == "dns"));
        var splitIndex = rules.IndexOf(rules.Single(r => (string?)r!["outbound"] == "proxy" && r["domain_suffix"]?.AsArray().Any(x => (string?)x == "youtube.com") == true));
        var ipv6RejectIndex = rules.IndexOf(rules.Single(r => (int?)r!["ip_version"] == 6));

        Assert.True(rules.IndexOf(ipRule) > dnsIndex);
        Assert.True(rules.IndexOf(procRule) < splitIndex);
        Assert.True(rules.IndexOf(procRule) < ipv6RejectIndex);

        // Без SplitTunnel direct-dns тоже должен создаваться для доменов из DirectBypass.
        var onlyBypass = SingBoxConfigBuilder.Build(SingBox(db));
        Assert.Equal("direct-dns", (string?)onlyBypass["route"]!["default_domain_resolver"]);
        var dnsRule = onlyBypass["dns"]!["rules"]!.AsArray().Single(r => r!["domain_suffix"] != null)!;
        Assert.Equal("direct-dns", (string?)dnsRule["server"]);
        Assert.Contains("example.com", dnsRule["domain_suffix"]!.AsArray().Select(x => (string?)x));
        Assert.Contains("ru", dnsRule["domain_suffix"]!.AsArray().Select(x => (string?)x));
    }

    [Fact]
    public async Task RealSingBoxAcceptsDirectBypassConfigs()
    {
        var db = DirectBypassRules.Parse("""
            2.56.3.186
            10.0.0.0/8
            example.com
            .ru
            port:22
            process:ssh.exe
            """).Options;
        var split = new SplitTunnelOptions
        {
            Mode = SplitTunnelMode.ExcludeSelected,
            Apps = [new SplitApp(@"C:\Windows\System32\notepad.exe", IsFolder: false)],
            Domains = ["gosuslugi.ru"],
        };
        var cores = CorePaths.Resolve(allowDevFallback: true);

        foreach (var cfg in new[]
        {
            SingBoxConfigBuilder.Build(SingBox(db)),
            SingBoxConfigBuilder.Build(SingBox(db, split)),
            SingBoxConfigBuilder.Build(SingBox(db, split with { Mode = SplitTunnelMode.OnlySelected })),
            SingBoxConfigBuilder.Build(SingBox(db, dnsViaProxy: true)),
        })
        {
            var r = await CoreValidator.ValidateSingBoxAsync(cores, cfg.ToJsonString());
            Assert.True(r.Ok, r.Output);
        }
    }

    [Fact]
    public async Task XrayProxyModeIncludesDirectBypassAndPassesValidation()
    {
        var db = DirectBypassRules.Parse("""
            2.56.3.186
            10.0.0.0/8
            example.com
            port:22
            """).Options;
        var profile = LinkParser.Parse(LinkParserTests.VisionLink);
        var cfg = XrayConfigBuilder.Build(profile, new XrayOptions
        {
            Mode = XrayMode.Proxy,
            SocksPort = 10828,
            HttpPort = 10829,
            DirectBypass = db,
        });

        var rules = cfg["routing"]!["rules"]!.AsArray();
        Assert.Contains(rules, r => (string?)r!["outboundTag"] == "direct" && r["ip"]?.AsArray().Any(x => (string?)x == "2.56.3.186/32") == true);
        Assert.Contains(rules, r => (string?)r!["outboundTag"] == "direct" && r["domain"]?.AsArray().Any(x => (string?)x == "domain:example.com") == true);
        Assert.Contains(rules, r => (string?)r!["outboundTag"] == "direct" && (string?)r["port"] == "22");

        var cores = CorePaths.Resolve(allowDevFallback: true);
        var res = await CoreValidator.ValidateXrayAsync(cores, cfg.ToJsonString());
        Assert.True(res.Ok, res.Output);
    }

    [Fact]
    public void ConnectOptionsWithDirectBypassSerializesWithIpcJsonContext()
    {
        var options = new ConnectOptions
        {
            DirectBypass = DirectBypassRules.Parse("2.56.3.186\nexample.com\nport:22\nprocess:ssh.exe").Options,
        };
        var json = JsonSerializer.Serialize(options, IpcJsonContext.Default.IpcRequest.Options);
        var back = JsonSerializer.Deserialize<ConnectOptions>(json, IpcJsonContext.Default.IpcRequest.Options)!;
        Assert.NotNull(back.DirectBypass);
        Assert.Equal(["2.56.3.186/32"], back.DirectBypass!.IpCidrs);
        Assert.Equal(["example.com"], back.DirectBypass.Domains);
        Assert.Equal([22], back.DirectBypass.Ports);
        Assert.Equal(["ssh.exe"], back.DirectBypass.Processes);
    }
}
