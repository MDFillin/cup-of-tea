using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PVpn.Core.Profiles;

namespace PVpn.Core.Tests;

public class EncryptedLinkTests
{
    private const string ExpectedKeyFingerprint = "b6bf708471cc90043232967660aade86a50b4e57929db2e53c5fa34db624c08c";
    private const string PinnedPayload = "AAECAwQFBgcICQoLNyIQL3rDwRZqnyoD8pGKSLXP6o8NdSXQVSSALNbbUyIr__tWGFUexdIfKvvmDnuDGbmBvuppfNef6aKNZUwOm4c-Sg";

    private static string Encrypt(string url, string? name = null, string scheme = "cupoftea", byte[]? iv = null)
    {
        var dict = new SortedDictionary<string, object>(StringComparer.Ordinal)
        {
            ["url"] = url,
            ["v"] = 1,
        };
        if (name != null)
            dict["n"] = name;
        var plaintext = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(dict, new JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }));
        iv ??= RandomNumberGenerator.GetBytes(12);
        var ct = new byte[plaintext.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(EncryptedSubscriptionLink.KeyV1Bytes, 16);
        aes.Encrypt(iv, plaintext, ct, tag);

        var wire = new byte[iv.Length + ct.Length + tag.Length];
        iv.CopyTo(wire, 0);
        ct.CopyTo(wire, iv.Length);
        tag.CopyTo(wire, iv.Length + ct.Length);

        var b64url = Convert.ToBase64String(wire).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        return $"{scheme}://crypt1/{b64url}";
    }

    [Fact]
    public void KeyFingerprintMatchesReference()
    {
        var hash = SHA256.HashData(EncryptedSubscriptionLink.KeyV1Bytes);
        Assert.Equal(ExpectedKeyFingerprint, Convert.ToHexStringLower(hash));
    }

    [Fact]
    public void DecryptsPinnedCrossPlatformVector()
    {
        var link = $"app://crypt1/{PinnedPayload}";
        Assert.True(EncryptedSubscriptionLink.IsEncrypted(link));
        Assert.True(EncryptedSubscriptionLink.TryDecrypt(link, out var decoded));
        Assert.NotNull(decoded);
        Assert.Equal("https://sub.example.com/test-vector", decoded.Url);
        Assert.Null(decoded.Name);
    }

    [Fact]
    public void DecryptsWithNameQueryParamsTrailingSlashAndAnyScheme()
    {
        var url = "https://panel.example/sub?token=abc&format=v2ray";
        var link = Encrypt(url, name: "  My VPN  ", scheme: "APP") + "/";
        var decoded = EncryptedSubscriptionLink.Decrypt(link);
        Assert.Equal(url, decoded.Url);
        Assert.Equal("My VPN", decoded.Name);

        var longName = new string('X', 200);
        var longDecoded = EncryptedSubscriptionLink.Decrypt(Encrypt(url, name: longName));
        Assert.Equal(128, longDecoded.Name!.Length);
    }

    [Fact]
    public void RejectsTamperedTruncatedAndNonHttpPayloads()
    {
        var valid = Encrypt("https://panel.example/sub");
        var i = valid.Length - 5;
        var flipped = valid[i] == 'A' ? 'B' : 'A';
        var tampered = valid[..i] + flipped + valid[(i + 1)..];
        Assert.Throws<SubscriptionException>(() => EncryptedSubscriptionLink.Decrypt(tampered));
        Assert.False(EncryptedSubscriptionLink.TryDecrypt(tampered, out _));

        // Слишком короткий payload (< 29 байт)
        Assert.Throws<SubscriptionException>(() => EncryptedSubscriptionLink.Decrypt("app://crypt1/AAAA"));
        // Невалидный base64
        Assert.Throws<SubscriptionException>(() => EncryptedSubscriptionLink.Decrypt("app://crypt1/***not-base64***"));
        // Внутри не http(s)
        var ftpLink = Encrypt("ftp://panel.example/sub");
        Assert.Throws<SubscriptionException>(() => EncryptedSubscriptionLink.Decrypt(ftpLink));
        // Не crypt1 action
        Assert.False(EncryptedSubscriptionLink.IsEncrypted("app://add/https://panel.example/sub"));
        Assert.Throws<SubscriptionException>(() => EncryptedSubscriptionLink.Decrypt("app://add/https://panel.example/sub"));

        // Отсутствует поле url
        var iv = RandomNumberGenerator.GetBytes(12);
        var noUrl = Encoding.UTF8.GetBytes("""{"v":1,"n":"NoUrl"}""");
        var ct = new byte[noUrl.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(EncryptedSubscriptionLink.KeyV1Bytes, 16))
            aes.Encrypt(iv, noUrl, ct, tag);
        var wire = iv.Concat(ct).Concat(tag).ToArray();
        var missingUrlLink = "app://crypt1/" + Convert.ToBase64String(wire).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        Assert.Throws<SubscriptionException>(() => EncryptedSubscriptionLink.Decrypt(missingUrlLink));
    }

    private sealed class FakeHandler(string? title, Action<HttpRequestMessage>? inspect = null) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            inspect?.Invoke(request);
            var r = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(LinkParserTests.Hy2Link),
            };
            if (title != null)
                r.Headers.TryAddWithoutValidation("profile-title", title);
            return Task.FromResult(r);
        }
    }

    [Fact]
    public async Task SubscriptionServiceAddAcceptsEncryptedLinkAndUsesNameFallback()
    {
        const string plainUrl = "https://panel.example/sub/token123";
        var encrypted = Encrypt(plainUrl, name: "Fallback Name");

        Uri? requested = null;
        using var httpNoTitle = new HttpClient(new FakeHandler(null, r => requested = r.RequestUri));
        var data = new ProfileData();

        var added = await SubscriptionService.AddAsync(data, httpNoTitle, encrypted, null);
        Assert.Equal(plainUrl, requested?.AbsoluteUri);
        Assert.Equal(plainUrl, added.Subscription.Url);
        Assert.Equal("Fallback Name", added.Subscription.Name);

        // Дубликат ловится и по обычному URL, и по зашифрованной ссылке.
        await Assert.ThrowsAsync<SubscriptionException>(() => SubscriptionService.AddAsync(data, httpNoTitle, plainUrl, null));
        await Assert.ThrowsAsync<SubscriptionException>(() => SubscriptionService.AddAsync(data, httpNoTitle, Encrypt(plainUrl, name: "Other"), null));

        // Заголовок profile-title имеет приоритет над именем из crypt1.
        using var httpWithTitle = new HttpClient(new FakeHandler("Server Title"));
        var data2 = new ProfileData();
        var added2 = await SubscriptionService.AddAsync(data2, httpWithTitle, encrypted, null);
        Assert.Equal("Server Title", added2.Subscription.Name);
    }
}
