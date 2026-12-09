using System.Net;
using System.Net.Sockets;
using System.Text.Json.Serialization;
using PVpn.Core.Config;

namespace PVpn.Core.Routing;

/// <summary>
/// Исключения (Direct / мимо VPN): IP-адреса, подсети CIDR, домены, порты и процессы, которые идут напрямую.
/// </summary>
public sealed record DirectBypassOptions
{
    public IReadOnlyList<string> IpCidrs { get; set; } = [];
    public IReadOnlyList<string> Domains { get; set; } = [];
    public IReadOnlyList<int> Ports { get; set; } = [];
    public IReadOnlyList<string> Processes { get; set; } = [];

    [JsonIgnore]
    public bool IsEmpty => IpCidrs.Count == 0 && Domains.Count == 0 && Ports.Count == 0 && Processes.Count == 0;
}

public sealed record DirectBypassParseError(int Line, string Input, string Message);

public sealed record DirectBypassParseResult(DirectBypassOptions Options, IReadOnlyList<DirectBypassParseError> Errors)
{
    public bool Ok => Errors.Count == 0;
}

public static class DirectBypassRules
{
    public const int MaxCidrs = 1000;
    public const int MaxDomains = 2000;
    public const int MaxPorts = 200;
    public const int MaxProcesses = 200;

    /// <summary>
    /// Разбирает многострочный список исключений: по одному правилу на строку, поддерживаются комментарии через #.
    /// Форматы: IP/CIDR (2.56.3.186, 10.0.0.0/8), домены/суффиксы (example.com, .ru), port:22, process:ssh.exe.
    /// </summary>
    public static DirectBypassParseResult Parse(string? text)
    {
        var cidrs = new List<string>();
        var domains = new List<string>();
        var ports = new List<int>();
        var processes = new List<string>();
        var errors = new List<DirectBypassParseError>();

        var seenCidrs = new HashSet<string>(StringComparer.Ordinal);
        var seenDomains = new HashSet<string>(StringComparer.Ordinal);
        var seenPorts = new HashSet<int>();
        var seenProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(text))
            return new DirectBypassParseResult(new DirectBypassOptions(), errors);

        var lines = text.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var raw = lines[i];
            var comment = raw.IndexOf('#');
            if (comment >= 0)
                raw = raw[..comment];
            var token = raw.Trim();
            if (token.Length == 0)
                continue;

            var lineNum = i + 1;
            if (token.StartsWith("port:", StringComparison.OrdinalIgnoreCase))
            {
                var arg = token[5..].Trim();
                if (!int.TryParse(arg, System.Globalization.CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535)
                {
                    errors.Add(new DirectBypassParseError(lineNum, token, $"Неверный порт «{arg}» (нужно число от 1 до 65535)"));
                    continue;
                }
                if (seenPorts.Add(port))
                    ports.Add(port);
                continue;
            }

            if (token.StartsWith("process:", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var proc = NormalizeProcess(token[8..]);
                    if (seenProcesses.Add(proc))
                        processes.Add(proc);
                }
                catch (FormatException e)
                {
                    errors.Add(new DirectBypassParseError(lineNum, token, e.Message));
                }
                continue;
            }

            if (TryParseCidrOrIp(token, out var cidr, out var ipError))
            {
                if (seenCidrs.Add(cidr))
                    cidrs.Add(cidr);
                continue;
            }

            if (ipError != null)
            {
                errors.Add(new DirectBypassParseError(lineNum, token, ipError));
                continue;
            }

            // Число без префикса port: не должно трактоваться как однометочный домен или IP.
            if (token.All(char.IsDigit))
            {
                errors.Add(new DirectBypassParseError(lineNum, token, $"Для порта используйте формат port:{token}"));
                continue;
            }

            try
            {
                var domain = SplitTunnelRules.NormalizeDomain(token);
                if (seenDomains.Add(domain))
                    domains.Add(domain);
            }
            catch (FormatException e)
            {
                errors.Add(new DirectBypassParseError(lineNum, token, e.Message));
            }
        }

        if (cidrs.Count > MaxCidrs)
            errors.Add(new DirectBypassParseError(0, "", $"Слишком много IP/подсетей (больше {MaxCidrs})"));
        if (domains.Count > MaxDomains)
            errors.Add(new DirectBypassParseError(0, "", $"Слишком много доменов (больше {MaxDomains})"));
        if (ports.Count > MaxPorts)
            errors.Add(new DirectBypassParseError(0, "", $"Слишком много портов (больше {MaxPorts})"));
        if (processes.Count > MaxProcesses)
            errors.Add(new DirectBypassParseError(0, "", $"Слишком много процессов (больше {MaxProcesses})"));

        return new DirectBypassParseResult(
            new DirectBypassOptions
            {
                IpCidrs = cidrs,
                Domains = domains,
                Ports = ports,
                Processes = processes,
            },
            errors);
    }

    /// <summary>Проверяет и нормализует правила на стороне службы (служба не доверяет данным из IPC).</summary>
    public static DirectBypassOptions Validate(DirectBypassOptions options)
    {
        options = options with
        {
            IpCidrs = options.IpCidrs ?? [],
            Domains = options.Domains ?? [],
            Ports = options.Ports ?? [],
            Processes = options.Processes ?? [],
        };
        if (options.IpCidrs.Count > MaxCidrs)
            throw new ConfigException($"Исключения: слишком много IP/подсетей (больше {MaxCidrs})");
        if (options.Domains.Count > MaxDomains)
            throw new ConfigException($"Исключения: слишком много доменов (больше {MaxDomains})");
        if (options.Ports.Count > MaxPorts)
            throw new ConfigException($"Исключения: слишком много портов (больше {MaxPorts})");
        if (options.Processes.Count > MaxProcesses)
            throw new ConfigException($"Исключения: слишком много процессов (больше {MaxProcesses})");

        try
        {
            var cidrs = new List<string>(options.IpCidrs.Count);
            foreach (var raw in options.IpCidrs)
            {
                if (!TryParseCidrOrIp(raw?.Trim() ?? "", out var cidr, out var err))
                    throw new FormatException(err ?? $"Неверный IP/CIDR: {raw}");
                cidrs.Add(cidr);
            }
            var domains = options.Domains.Select(SplitTunnelRules.NormalizeDomain).Distinct(StringComparer.Ordinal).ToList();
            foreach (var p in options.Ports)
            {
                if (p is < 1 or > 65535)
                    throw new FormatException($"Неверный порт: {p}");
            }
            var ports = options.Ports.Distinct().ToList();
            var processes = options.Processes.Select(NormalizeProcess).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return new DirectBypassOptions
            {
                IpCidrs = cidrs.Distinct(StringComparer.Ordinal).ToList(),
                Domains = domains,
                Ports = ports,
                Processes = processes,
            };
        }
        catch (FormatException e)
        {
            throw new ConfigException($"Исключения: {e.Message}");
        }
    }

    internal static string NormalizeProcess(string raw)
    {
        var name = raw.Trim();
        if (name.Length == 0)
            throw new FormatException("Укажите имя процесса после process: (например, process:ssh.exe)");
        if (name.Contains('/') || name.Contains('\\') || name.Contains('*') || name.Contains('?') || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new FormatException($"Неверное имя процесса «{name}» (нужно только имя файла, например ssh.exe)");
        return name;
    }

    internal static bool TryParseCidrOrIp(string token, out string normalized, out string? error)
    {
        normalized = "";
        error = null;
        if (string.IsNullOrWhiteSpace(token))
            return false;

        var slash = token.IndexOf('/');
        if (slash >= 0)
        {
            var addrPart = token[..slash].Trim();
            var prefixPart = token[(slash + 1)..].Trim();
            if (!TryParseStrictIp(addrPart, out var ip))
            {
                error = $"Неверный адрес в подсети «{token}»";
                return false;
            }
            var maxPrefix = ip.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
            if (!int.TryParse(prefixPart, System.Globalization.CultureInfo.InvariantCulture, out var prefix) || prefix < 1 || prefix > maxPrefix)
            {
                error = $"Неверная маска подсети в «{token}» (нужно от /1 до /{maxPrefix})";
                return false;
            }
            normalized = $"{ip}/{prefix}";
            return true;
        }

        if (TryParseStrictIp(token, out var single))
        {
            var prefix = single.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
            normalized = $"{single}/{prefix}";
            return true;
        }

        // Похоже на IPv4 или IPv6 с опечаткой (например, 999.1.1.1 или 1.2.3) — не передавать в парсер доменов.
        if (LooksLikeInvalidIp(token))
        {
            error = $"«{token}» — неверный IP-адрес";
            return false;
        }

        return false;
    }

    private static bool TryParseStrictIp(string text, out IPAddress ip)
    {
        ip = IPAddress.None;
        if (text.StartsWith('[') && text.EndsWith(']') && text.Length > 2)
            text = text[1..^1];
        if (!IPAddress.TryParse(text, out var parsed))
            return false;
        if (parsed.AddressFamily == AddressFamily.InterNetwork)
        {
            // IPAddress.TryParse("12345") и "10.0.1" парсятся в IPv4 — требуем ровно 4 десятичных октета.
            var parts = text.Split('.');
            if (parts.Length != 4)
                return false;
        }
        ip = parsed;
        return true;
    }

    private static bool LooksLikeInvalidIp(string token) =>
        token.Contains(':') || token.Split('.').All(part => part.Length > 0 && part.All(char.IsDigit));
}
