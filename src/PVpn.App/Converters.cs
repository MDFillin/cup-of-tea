using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace PVpn.App;

/// <summary>Пустая строка или null → Collapsed (строка в карточке статуса не нужна).</summary>
public sealed class EmptyToCollapsed : IValueConverter
{
    public static readonly EmptyToCollapsed Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.IsNullOrEmpty(value as string) ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Показать, если значение равно параметру (номер страницы, имя страницы настроек; «none» — null).</summary>
public sealed class ShowWhen : IValueConverter
{
    public static readonly ShowWhen Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        (value?.ToString() ?? "none") == parameter as string ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>«24,6 Мбит/с» → число (параметр value) или единица (unit) — единицу пишем мельче.</summary>
public sealed class ValuePart : IValueConverter
{
    public static readonly ValuePart Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var unit = parameter as string == "unit";
        if (value is not string s)
            return unit ? "" : "—";
        var i = s.LastIndexOf(' ');
        return i < 0 ? (unit ? "" : s) : unit ? s[i..] : s[..i];
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>null → Collapsed (карточка сервера, пока серверов нет).</summary>
public sealed class NullToCollapsed : IValueConverter
{
    public static readonly NullToCollapsed Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value == null ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Режим подключения для подписи.</summary>
public sealed class ModeName : IValueConverter
{
    public static readonly ModeName Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? " · весь трафик" : " · прокси";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>
/// Развёрнута ли группа серверов: имя группы, окно (MainViewModel) и GroupsVersion — по нему значение пересчитывается,
/// когда группы сворачивают все разом или начинают поиск.
/// </summary>
public sealed class GroupExpanded : IMultiValueConverter
{
    public static readonly GroupExpanded Instance = new();

    public object Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values is [string group, MainViewModel vm, ..] ? vm.IsGroupExpanded(group) : true;

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Два значения — один и тот же объект (сервер в списке — текущий).</summary>
public sealed class SameItem : IMultiValueConverter
{
    public static readonly SameItem Instance = new();

    public object Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values is [{ } a, { } b, ..] && ReferenceEquals(a, b);

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Два значения равны (например, ключ палитры и выбранная палитра).</summary>
public sealed class EqualToBool : IMultiValueConverter
{
    public static readonly EqualToBool Instance = new();

    public object Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values is [{ } a, { } b, ..] && Equals(a, b);

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>true/false → текст из параметра вида "Включён|Выключен".</summary>
public sealed class BoolToText : IValueConverter
{
    public static readonly BoolToText Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var parts = (parameter as string)?.Split('|');
        if (parts is not { Length: >= 2 })
            return value is true ? "Вкл" : "Выкл";
        return value is true ? parts[0] : parts[1];
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Заголовок страницы настроек по её имени.</summary>
public sealed class SettingsTitle : IValueConverter
{
    public static readonly SettingsTitle Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        "dns" => "DNS",
        "bypass" => "Обход блокировок",
        "tun" => "Тонкая настройка TUN",
        "trusted" => "Доверенные сети",
        "subs" => "Подписки",
        "cores" => "Ядра",
        _ => "",
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Обратный BooleanToVisibility: true → Collapsed, false → Visible.</summary>
public sealed class InverseBoolToVisibility : IValueConverter
{
    public static readonly InverseBoolToVisibility Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Сравнение строки с параметром без учёта регистра → bool (например, выбор темы Dark/Light/System).</summary>
public sealed class StringEqualsToBool : IValueConverter
{
    public static readonly StringEqualsToBool Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Сравнение строки с параметром без учёта регистра → Visibility (например, галочка активной карточки темы).</summary>
public sealed class StringEqualsToVisibility : IValueConverter
{
    public static readonly StringEqualsToVisibility Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Число &gt; 0 → Visible, иначе Collapsed (счётчики в бейджах и вкладках).</summary>
public sealed class CountToVisibility : IValueConverter
{
    public static readonly CountToVisibility Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is int n && n > 0 ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
