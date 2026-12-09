using CommunityToolkit.Mvvm.ComponentModel;
using PVpn.Core.Routing;

namespace PVpn.App;

/// <summary>
/// Раздел «Исключения (Direct / мимо VPN)» на странице «Маршруты»:
/// многострочный список правил (IP, CIDR, домены, port:, process:) с валидацией на лету и сохранением в AppSettings.
/// </summary>
public sealed partial class DirectBypassViewModel : ObservableObject
{
    private readonly DirectBypassSettings settings;
    private readonly Action save;
    private readonly bool loading;

    [ObservableProperty] private bool enabled;
    [ObservableProperty] private string rulesText = "";
    [ObservableProperty] private string? validationError;
    [ObservableProperty] private string summary = "Список пуст";
    [ObservableProperty] private bool canApply = true;
    [ObservableProperty] private bool hasUnsavedChanges;

    private DirectBypassParseResult lastParse = new(new DirectBypassOptions(), []);

    public DirectBypassViewModel(DirectBypassSettings settings, Action save)
    {
        this.settings = settings;
        this.save = save;
        loading = true;
        Enabled = settings.Enabled;
        RulesText = settings.RulesText ?? "";
        loading = false;
        Revalidate(markDirty: false);
    }

    partial void OnEnabledChanged(bool value)
    {
        if (loading)
            return;
        settings.Enabled = value;
        save();
        Revalidate(markDirty: true);
    }

    partial void OnRulesTextChanged(string value)
    {
        if (loading)
            return;
        Revalidate(markDirty: true);
    }

    private void Revalidate(bool markDirty)
    {
        lastParse = DirectBypassRules.Parse(RulesText);
        if (!lastParse.Ok)
        {
            var first = lastParse.Errors[0];
            var prefix = first.Line > 0 ? $"Строка {first.Line}: " : "";
            var extra = lastParse.Errors.Count > 1 ? $" (и ещё ошибок: {lastParse.Errors.Count - 1})" : "";
            ValidationError = prefix + first.Message + extra;
            Summary = "Есть ошибки в списке правил";
            CanApply = false;
        }
        else
        {
            ValidationError = null;
            Summary = FormatSummary(lastParse.Options, Enabled);
            CanApply = true;
        }
        if (markDirty)
            HasUnsavedChanges = true;
    }

    private static string FormatSummary(DirectBypassOptions opts, bool isEnabled)
    {
        if (opts.IsEmpty)
            return "Список пуст";
        var parts = new List<string>();
        if (opts.IpCidrs.Count > 0)
            parts.Add($"IP/подсетей: {opts.IpCidrs.Count}");
        if (opts.Domains.Count > 0)
            parts.Add($"доменов: {opts.Domains.Count}");
        if (opts.Ports.Count > 0)
            parts.Add($"портов: {opts.Ports.Count}");
        if (opts.Processes.Count > 0)
            parts.Add($"процессов: {opts.Processes.Count}");
        var text = string.Join(" · ", parts);
        return isEnabled ? text : $"Выключено ({text})";
    }

    /// <summary>Правила для подключения (из последнего корректного разбора); null — выключено или пусто.</summary>
    public DirectBypassOptions? ToOptions() =>
        Enabled && lastParse.Ok && !lastParse.Options.IsEmpty ? lastParse.Options : null;

    /// <summary>Проверяет текущий текст и сохраняет его в AppSettings.</summary>
    public bool TryCommit()
    {
        Revalidate(markDirty: false);
        if (!lastParse.Ok)
            return false;
        settings.Enabled = Enabled;
        settings.RulesText = RulesText;
        save();
        HasUnsavedChanges = false;
        return true;
    }
}
