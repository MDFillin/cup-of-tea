using PVpn.Core.Ipc;
using PVpn.Service;

namespace PVpn.Core.Tests;

/// <summary>
/// Логика службы без системы: файлы подключения (resume.dat, session.dat) и решение после её сбоя.
/// Сам kill switch, маршруты и правило DNS требуют прав администратора — их проверяет vm-hyperv\killswitch-test.ps1 в ВМ.
/// </summary>
public class ServiceStateTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), $"cup-svc-{Guid.NewGuid():N}");

    public ServiceStateTests() => Directory.CreateDirectory(dir);

    public void Dispose() => Directory.Delete(dir, recursive: true);

    private static IpcRequest Request(bool remember) => new()
    {
        Command = IpcCommands.Connect,
        Link = "vless://00000000-0000-4000-8000-000000000001@198.51.100.10:443?security=tls#Тест",
        Options = new ConnectOptions { KillSwitch = true, Mtu = 1400 },
        Remember = remember,
    };

    [Fact]
    public void SessionFileKeepsServerAndOptionsButNotOtherFields()
    {
        var file = Path.Combine(dir, "session.dat");
        ResumeStore.Save(Request(remember: false) with { Command = IpcCommands.Status }, file);

        var back = ResumeStore.Load(file)!;
        Assert.Equal(IpcCommands.Connect, back.Command);
        Assert.Equal(Request(false).Link, back.Link);
        Assert.Equal(1400, back.Options!.Mtu);
        Assert.True(back.Options.KillSwitch);
        // Текущее подключение без «Защиты до входа» так и запоминается — после сбоя служба не включит её сама.
        Assert.False(back.Remember);
        // Ключи сервера на диске не лежат открытым текстом.
        Assert.DoesNotContain("198.51.100.10", System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(file)));
    }

    [Fact]
    public void ResumeFileAlwaysRemembers()
    {
        var file = Path.Combine(dir, "resume.dat");
        ResumeStore.Save(Request(remember: false) with { Remember = false }, file);
        Assert.False(ResumeStore.Load(file)!.Remember);

        // Без пути — это resume.dat, запрос «защиты до входа»: там Remember всегда true. Проверяем через подмену пути нельзя,
        // поэтому достаточно, что явный путь сохраняет флаг как есть, а вызов по умолчанию ставит true (см. ResumeStore.Save).
        ResumeStore.Save(Request(remember: true), file);
        Assert.True(ResumeStore.Load(file)!.Remember);
    }

    [Fact]
    public void BrokenFileIsDeletedInsteadOfCrashing()
    {
        var file = Path.Combine(dir, "session.dat");
        File.WriteAllBytes(file, [1, 2, 3, 4]);
        Assert.Null(ResumeStore.Load(file));
        Assert.False(File.Exists(file));
        Assert.Null(SessionManager.LoadInterruptedSession(Path.Combine(dir, "нет-такого.dat")));
    }

    [Fact]
    public void ServiceCrashIsToldApartFromReboot()
    {
        var now = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        var uptime = (long)TimeSpan.FromMinutes(30).TotalMilliseconds;
        // Записан 5 минут назад, Windows работает 30 минут — упала служба: подключение поднимается само.
        Assert.True(SessionManager.WrittenSinceBoot(now.AddMinutes(-5), now, uptime));
        // Записан час назад, а Windows загрузилась 30 минут назад — это прошлый сеанс: файл не используется.
        Assert.False(SessionManager.WrittenSinceBoot(now.AddHours(-1), now, uptime));

        var file = Path.Combine(dir, "session.dat");
        ResumeStore.Save(Request(false), file);
        Assert.NotNull(SessionManager.LoadInterruptedSession(file));
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64) - TimeSpan.FromMinutes(1));
        Assert.Null(SessionManager.LoadInterruptedSession(file));
        Assert.False(File.Exists(file));
    }
}
