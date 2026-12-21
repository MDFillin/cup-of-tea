using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PVpn.Core.Profiles;

/// <summary>Расшифрованная ссылка подписки формата crypt1 (обфускация адреса от сканеров и ботов).</summary>
public sealed record DecryptedSubscriptionLink(string Url, string? Name);

/// <summary>
/// Декодер зашифрованных ссылок подписки вида &lt;схема&gt;://crypt1/&lt;base64url(iv[12] || ciphertext || tag[16])&gt;.
/// Внутри AES-256-GCM (без AAD) и компактный UTF-8 JSON {"url":"https://…","v":1,"n":"Название"}.
/// </summary>
public static partial class EncryptedSubscriptionLink
{
    private const int IvLength = 12;
    private const int TagLength = 16;
    private const int MaxNameLength = 128;

    private static readonly byte[] KeyV1 = Convert.FromBase64String("9tQOoMioiZ18aC0Jug1BZd/is91F5rs+JcsjPPAMJGI=");

    internal static ReadOnlySpan<byte> KeyV1Bytes => KeyV1;

    [GeneratedRegex(@"^[a-z][a-z0-9+.-]*://crypt1/(?<payload>[^\s]+)$", RegexOptions.IgnoreCase)]
    private static partial Regex Crypt1Regex();

    public static bool IsEncrypted(string? text) => text != null && Crypt1Regex().IsMatch(text.Trim());

    public static DecryptedSubscriptionLink Decrypt(string text)
    {
        var m = Crypt1Regex().Match(text.Trim());
        if (!m.Success)
            throw new SubscriptionException("Неверный формат зашифрованной ссылки подписки");

        var payload = m.Groups["payload"].Value.TrimEnd('/');
        if (payload.Length == 0 || !TryDecodeBase64Url(payload, out var wire) || wire.Length < IvLength + TagLength + 1)
            throw new SubscriptionException("Не удалось расшифровать ссылку подписки: неверный формат или повреждённые данные");

        var ciphertextLength = wire.Length - IvLength - TagLength;
        var plaintext = new byte[ciphertextLength];
        try
        {
            using var aes = new AesGcm(KeyV1, TagLength);
            aes.Decrypt(
                wire.AsSpan(0, IvLength),
                wire.AsSpan(IvLength, ciphertextLength),
                wire.AsSpan(IvLength + ciphertextLength, TagLength),
                plaintext);
        }
        catch (CryptographicException)
        {
            throw new SubscriptionException("Не удалось расшифровать ссылку подписки: неверный формат или повреждённые данные");
        }

        string? rawUrl;
        string? rawName = null;
        try
        {
            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(plaintext));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new SubscriptionException("Не удалось расшифровать ссылку подписки: повреждённые данные");

            rawUrl = root.TryGetProperty("url", out var urlProp) && urlProp.ValueKind == JsonValueKind.String
                ? urlProp.GetString()
                : null;
            if (root.TryGetProperty("n", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
                rawName = nameProp.GetString();
        }
        catch (JsonException)
        {
            throw new SubscriptionException("Не удалось расшифровать ссылку подписки: повреждённые данные");
        }

        if (string.IsNullOrWhiteSpace(rawUrl))
            throw new SubscriptionException("В зашифрованной ссылке отсутствует адрес подписки");

        var validatedUrl = SubscriptionClient.ValidateUrl(rawUrl);
        var name = rawName?.Trim();
        if (string.IsNullOrEmpty(name))
            name = null;
        else if (name.Length > MaxNameLength)
            name = name[..MaxNameLength];

        return new DecryptedSubscriptionLink(validatedUrl, name);
    }

    public static bool TryDecrypt(string? text, out DecryptedSubscriptionLink? result)
    {
        if (!IsEncrypted(text))
        {
            result = null;
            return false;
        }
        try
        {
            result = Decrypt(text!);
            return true;
        }
        catch (SubscriptionException)
        {
            result = null;
            return false;
        }
    }

    private static bool TryDecodeBase64Url(string input, out byte[] bytes)
    {
        foreach (var ch in input)
        {
            if (char.IsWhiteSpace(ch))
            {
                bytes = [];
                return false;
            }
        }
        var s = input.Replace('-', '+').Replace('_', '/');
        var mod = s.Length % 4;
        if (mod == 1)
        {
            bytes = [];
            return false;
        }
        if (mod > 0)
            s = s.PadRight(s.Length + (4 - mod), '=');
        try
        {
            bytes = Convert.FromBase64String(s);
            return true;
        }
        catch (FormatException)
        {
            bytes = [];
            return false;
        }
    }
}
