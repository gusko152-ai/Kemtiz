using System.Windows.Input;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using KemtizEmulator.Models;
using KemtizEmulator.Services;

namespace KemtizEmulator;

public partial class MainWindow : Window
{
    private readonly EmulatorService _service = new();
    private AppSettings _settings = AppSettings.Load();
    private Process? _vm;
    private bool _busy;

    public MainWindow()
    {
        InitializeComponent();
        LoadSettingsToUi();
        if (string.IsNullOrWhiteSpace(_settings.AdbPath))
            AdbPathBox.Text = _service.DefaultAdbPath;
        else
            AdbPathBox.Text = _settings.AdbPath;

        Log("KEMTIZ Emulator запущен.");
        Log($"Данные устройства: {_service.DataRoot}");
        UpdateStatus();
    }

    private void LoadSettingsToUi()
    {
        SelectTag(RamBox, _settings.RamMb.ToString());
        SelectTag(CpuBox, _settings.CpuCores.ToString());
        SelectTag(GpuBox, _settings.VideoAdapter);
    }

    private static void SelectTag(ComboBox box, string tag)
    {
        foreach (var item in box.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                box.SelectedItem = item;
                return;
            }
        }
        if (box.Items.Count > 0) box.SelectedIndex = 0;
    }

    private void SetBusy(bool value)
    {
        _busy = value;
        Mouse.OverrideCursor = value ? System.Windows.Input.Cursors.Wait : null;
    }

    private void Log(string message)
    {
        Dispatcher.InvokeAsync(() =>
        {
            LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
            LogBox.ScrollToEnd();
        });
    }

    private void SetProgress(string text, int? percent = null)
    {
        Dispatcher.Invoke(() =>
        {
            ProgressText.Text = text;
            if (percent.HasValue) DownloadProgress.Value = percent.Value;
        });
    }

    private void UpdateStatus()
    {
        if (_vm is { HasExited: false })
        {
            StatusText.Text = "● Android запущен";
            StatusText.Foreground = System.Windows.Media.Brushes.LightGreen;
        }
        else if (_service.IsAndroidInstalled)
        {
            StatusText.Text = "● Android установлен";
            StatusText.Foreground = System.Windows.Media.Brushes.LightGreen;
        }
        else if (File.Exists(_service.DiskPath))
        {
            StatusText.Text = "● Готов к установке";
            StatusText.Foreground = System.Windows.Media.Brushes.Khaki;
        }
        else
        {
            StatusText.Text = "● Не настроен";
            StatusText.Foreground = System.Windows.Media.Brushes.Orange;
        }
    }

    private async void Prepare_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        SetBusy(true);
        try
        {
            if (string.IsNullOrWhiteSpace(_service.QemuPath))
            {
                Log("QEMU не найден. Загружаю Windows-установщик QEMU с проверкой SHA-512…");
                SetProgress("Загрузка QEMU", 0);
                var installer = await _service.DownloadQemuInstallerAsync(new Progress<int>(p => SetProgress($"Загрузка QEMU: {p}%", p)));
                Log("Установщик QEMU загружен и проверен.");
                _service.LaunchQemuInstaller(installer);
                MessageBox.Show("Открылся официальный для QEMU проектом рекомендуемый Windows-сборщик QEMU (Stefan Weil). Заверши его обычную установку, затем снова нажми «Подготовить Android».", "Установка QEMU", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            Log("QEMU найден: " + _service.QemuPath);
            var systemCheck = await CheckVirtualizationAsync();
            Log(systemCheck);

            if (!File.Exists(_service.IsoPath))
            {
                Log("Загружаю Bliss OS x86-64. Образ около 2 ГБ; проверка SHA-256 включена.");
                SetProgress("Загрузка Android-образа", 0);
                await _service.EnsureBlissImageAsync(new Progress<int>(p => SetProgress($"Загрузка Android: {p}%", p)));
                Log("Образ Bliss OS загружен и проверен по SHA-256.");
            }
            else
            {
                Log("Проверяю существующий образ Bliss OS…");
                await _service.EnsureBlissImageAsync(new Progress<int>(p => SetProgress($"Проверка образа: {p}%", p)));
                Log("Образ Android проверен.");
            }

            await _service.CreateVirtualDiskAsync(32);
            Log("Виртуальный диск 32 ГБ готов.");
            SetProgress("Android готов к установке", 100);
            UpdateStatus();
            MessageBox.Show("Подготовка завершена. Перейди в раздел «Моё Android» и нажми «Установить Android».", "KEMTIZ Emulator", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            Log("ОШИБКА: " + ex.Message);
            MessageBox.Show(ex.Message, "KEMTIZ Emulator", MessageBoxButton.OK, MessageBoxImage.Error);
            SetProgress("Ошибка подготовки");
        }
        finally { SetBusy(false); }
    }

    private async Task<string> CheckVirtualizationAsync()
    {
        const string script = "$cpu=Get-CimInstance Win32_Processor | Select-Object -First 1; " +
            "$whpx=Get-WindowsOptionalFeature -Online -FeatureName HypervisorPlatform -ErrorAction SilentlyContinue; " +
            "'AMD_SVM=' + $cpu.VirtualizationFirmwareEnabled; " +
            "'WHPX=' + $whpx.State";
        var psi = new ProcessStartInfo("powershell.exe")
        {
            Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \"" + script + "\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        try
        {
            using var p = Process.Start(psi)!;
            var output = await p.StandardOutput.ReadToEndAsync();
            await p.WaitForExitAsync();
            return "Проверка виртуализации: " + output.Trim().Replace(Environment.NewLine, " | ");
        }
        catch (Exception ex)
        {
            return "Не удалось автоматически проверить WHPX: " + ex.Message;
        }
    }

    private async void CheckSystem_Click(object sender, RoutedEventArgs e)
    {
        SetBusy(true);
        try
        {
            var info = await CheckVirtualizationAsync();
            Log(info);
            MessageBox.Show(info + Environment.NewLine + Environment.NewLine +
                "Для ускорения нужен AMD SVM (в BIOS/UEFI) и Windows Hypervisor Platform (WHPX) в компонентах Windows.",
                "Проверка системы", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        finally { SetBusy(false); }
    }

    private void EnableWHPX_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var answer = MessageBox.Show("Windows включит компонент Hypervisor Platform от имени администратора. После завершения потребуется перезагрузить ПК. Продолжить?",
                "Включение WHPX", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;
            var psi = new ProcessStartInfo("dism.exe")
            {
                Arguments = "/Online /Enable-Feature /FeatureName:HypervisorPlatform /All /NoRestart",
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(psi);
            Log("Запущено включение Windows Hypervisor Platform. Перезагрузи ПК после завершения DISM.");
        }
        catch (Exception ex)
        {
            Log("Не удалось включить WHPX: " + ex.Message);
            MessageBox.Show(ex.Message, "WHPX", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void InstallAndroid_Click(object sender, RoutedEventArgs e)
    {
        StartVm(installMode: true);
    }

    private void LaunchAndroid_Click(object sender, RoutedEventArgs e)
    {
        if (!_service.IsAndroidInstalled)
        {
            MessageBox.Show("Сначала установи Bliss OS на виртуальный диск и нажми «Я завершил установку».", "KEMTIZ", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        StartVm(installMode: false);
    }

    private void StartVm(bool installMode)
    {
        try
        {
            if (_vm is { HasExited: false })
            {
                MessageBox.Show("Android уже запущен.", "KEMTIZ", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            SaveSettingsFromUi();
            _vm = _service.StartAndroid(installMode, _settings, Log);
            _vm.Exited += (_, _) => Dispatcher.Invoke(() =>
            {
                Log("Процесс QEMU завершён.");
                _vm?.Dispose();
                _vm = null;
                UpdateStatus();
            });
            Log(installMode
                ? "Открыт установочный образ Bliss OS в отдельном окне QEMU."
                : "Запущен установленный Android в отдельном окне QEMU.");
            UpdateStatus();
        }
        catch (Exception ex)
        {
            Log("Не удалось запустить Android: " + ex.Message);
            MessageBox.Show(ex.Message + Environment.NewLine + Environment.NewLine +
                "Проверь, что WHPX включён в Windows и AMD SVM включён в BIOS/UEFI.",
                "Ошибка запуска", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void StopAndroid_Click(object sender, RoutedEventArgs e)
    {
        if (_vm is not { HasExited: false })
        {
            UpdateStatus();
            return;
        }

        Log("Отправляю гостевой системе команду штатного выключения…");
        var sent = await _service.RequestGuestShutdownAsync();
        if (!sent)
        {
            MessageBox.Show("Не удалось связаться с монитором QEMU. Закрой окно Android штатно через меню питания гостевой системы.", "Выключение Android", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        await Task.Delay(1500);
        Log("Команда выключения отправлена. Дождись закрытия окна Android.");
    }

    private void MarkInstalled_Click(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(_service.DiskPath))
        {
            MessageBox.Show("Виртуальный диск ещё не создан. Сначала нажми «Подготовить Android».", "KEMTIZ", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var answer = MessageBox.Show("Подтверждаешь, что установщик Bliss OS завершил установку Android на виртуальный диск и загрузчик установлен?",
            "Подтверждение установки", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        _service.MarkAndroidInstalled();
        Log("Пользователь подтвердил установку Android на виртуальный диск.");
        UpdateStatus();
    }

    private void SaveSettingsFromUi()
    {
        _settings.RamMb = SelectedInt(RamBox, 2048);
        _settings.CpuCores = SelectedInt(CpuBox, 2);
        _settings.VideoAdapter = SelectedTag(GpuBox, "virtio");
        _settings.AdbPath = AdbPathBox.Text.Trim();
        _settings.Save();
    }

    private static int SelectedInt(ComboBox box, int fallback)
    {
        if (box.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out var value)) return value;
        return fallback;
    }

    private static string SelectedTag(ComboBox box, string fallback)
    {
        return (box.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? fallback;
    }

    private void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        SaveSettingsFromUi();
        Log($"Настройки сохранены: RAM={_settings.RamMb} MB, CPU={_settings.CpuCores}, GPU={_settings.VideoAdapter}.");
        MessageBox.Show("Настройки сохранены.", "KEMTIZ", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void BrowseAdb_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "ADB (adb.exe)|adb.exe|Все файлы|*.*", Title = "Выбери adb.exe" };
        if (dialog.ShowDialog() == true) AdbPathBox.Text = dialog.FileName;
    }

    private void BrowseApk_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Android APK (*.apk)|*.apk", Title = "Выбери APK" };
        if (dialog.ShowDialog() == true) ApkPathBox.Text = dialog.FileName;
    }

    private string ResolveAdbPath()
    {
        var path = AdbPathBox.Text.Trim();
        if (File.Exists(path)) return path;
        if (!string.IsNullOrWhiteSpace(_service.DefaultAdbPath)) return _service.DefaultAdbPath;
        return "";
    }

    private async void ConnectAdb_Click(object sender, RoutedEventArgs e)
    {
        await RunAdbActionAsync(new[] { "connect", "127.0.0.1:5555" }, "Подключение ADB");
    }

    private async void CheckAdb_Click(object sender, RoutedEventArgs e)
    {
        await RunAdbActionAsync(new[] { "devices", "-l" }, "Список устройств");
    }

    private async void InstallApk_Click(object sender, RoutedEventArgs e)
    {
        var apk = ApkPathBox.Text.Trim();
        if (!File.Exists(apk))
        {
            MessageBox.Show("Выбери существующий APK-файл.", "Установка APK", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var adb = ResolveAdbPath();
        if (string.IsNullOrWhiteSpace(adb))
        {
            MessageBox.Show("Не найден adb.exe. Установи Android Platform Tools и укажи путь к adb.exe.", "ADB не найден", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SetBusy(true);
        try
        {
            var connect = await _service.RunAdbAsync(adb, new[] { "connect", "127.0.0.1:5555" });
            Log(connect.Output.Trim());
            var result = await _service.RunAdbAsync(adb, new[] { "install", "-r", apk });
            Log(result.Output.Trim());
            if (result.ExitCode == 0 && result.Output.Contains("Success", StringComparison.OrdinalIgnoreCase))
                MessageBox.Show("APK успешно установлен.", "KEMTIZ", MessageBoxButton.OK, MessageBoxImage.Information);
            else
                MessageBox.Show("ADB не смог установить APK. Проверь подключение ADB по сети в Bliss OS и повтори команду «Подключить ADB».\n\n" + result.Output,
                    "Ошибка установки APK", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            Log("Ошибка ADB: " + ex.Message);
            MessageBox.Show(ex.Message, "ADB", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { SetBusy(false); }
    }

    private async Task RunAdbActionAsync(IEnumerable<string> args, string title)
    {
        var adb = ResolveAdbPath();
        if (string.IsNullOrWhiteSpace(adb))
        {
            MessageBox.Show("Не найден adb.exe. Укажи путь в поле ADB.", title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        SetBusy(true);
        try
        {
            var result = await _service.RunAdbAsync(adb, args);
            Log(result.Output.Trim());
            if (result.ExitCode != 0)
                MessageBox.Show(result.Output, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            Log(ex.Message);
            MessageBox.Show(ex.Message, title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { SetBusy(false); }
    }

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo("explorer.exe", _service.DataRoot) { UseShellExecute = true });
    }

    private void OpenSharedFolder_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo("explorer.exe", _service.SharedPath) { UseShellExecute = true });
        Log("Открыта папка передачи APK. Скопируй APK сюда, выключи Android и запусти его снова: KEMTIZ подключает папку как виртуальный USB-накопитель.");
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e) => LogBox.Clear();

    protected override void OnClosed(EventArgs e)
    {
        if (_vm is { HasExited: false })
            Log("Окно KEMTIZ закрыто, QEMU оставлен работать. Выключи Android штатно перед следующим запуском.");
        base.OnClosed(e);
    }
}
