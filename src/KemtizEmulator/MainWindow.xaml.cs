using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using KemtizEmulator.Models;
using KemtizEmulator.Services;

namespace KemtizEmulator;

public partial class MainWindow : Window
{
    private readonly EmulatorService _service = new();
    private AppSettings _settings = AppSettings.Load();
    private Process? _androidProcess;
    private bool _busy;

    public MainWindow()
    {
        InitializeComponent();
        LoadSettingsToUi();
        Log("KEMTIZ Emulator запущен.");
        Log($"Папка Android и пользовательские данные: {_service.DataRoot}");
        Log("Целевая система: Android 11 (API 30), x86_64.");
        UpdateStatus();
    }

    private void LoadSettingsToUi()
    {
        SelectTag(RamBox, _settings.RamMb.ToString());
        SelectTag(CpuBox, _settings.CpuCores.ToString());
        SelectTag(GpuBox, _settings.GpuMode);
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
        PrepareButton.IsEnabled = !value;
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

    private void UpdateStatus()
    {
        if (_androidProcess is { HasExited: false })
        {
            StatusText.Text = "● Android запущен";
            StatusText.Foreground = System.Windows.Media.Brushes.LightGreen;
        }
        else if (_service.IsAndroidInstalled)
        {
            StatusText.Text = "● Android 11 установлен";
            StatusText.Foreground = System.Windows.Media.Brushes.LightGreen;
        }
        else
        {
            StatusText.Text = "● Требуется установка";
            StatusText.Foreground = System.Windows.Media.Brushes.Khaki;
        }
    }

    private void UpdateInstallProgress(InstallProgressInfo info)
    {
        ProgressText.Text = info.Stage;

        if (info.Percent.HasValue)
            DownloadProgress.Value = Math.Clamp(info.Percent.Value, 0, 100);
        else if (!info.DownloadedBytes.HasValue)
            DownloadProgress.Value = 0;

        if (info.DownloadedBytes.HasValue)
        {
            DownloadedText.Text = FormatMegabytes(info.DownloadedBytes.Value);
            TotalText.Text = info.TotalBytes.HasValue
                ? FormatMegabytes(info.TotalBytes.Value)
                : "неизвестно";
            RemainingText.Text = info.TotalBytes.HasValue
                ? FormatMegabytes(Math.Max(0, info.TotalBytes.Value - info.DownloadedBytes.Value))
                : "—";
            SpeedText.Text = info.BytesPerSecond.HasValue
                ? FormatSpeed(info.BytesPerSecond.Value)
                : "—";
            EtaText.Text = info.Remaining.HasValue
                ? FormatDuration(info.Remaining.Value)
                : "—";
        }
        else
        {
            DownloadedText.Text = "SDK Manager";
            TotalText.Text = "—";
            RemainingText.Text = "—";
            SpeedText.Text = "по данным Google";
            EtaText.Text = "—";
        }
    }

    private static string FormatMegabytes(long bytes) =>
        (bytes / 1024d / 1024d).ToString("N1", CultureInfo.InvariantCulture) + " MB";

    private static string FormatSpeed(double bytesPerSecond) =>
        (bytesPerSecond / 1024d / 1024d).ToString("N2", CultureInfo.InvariantCulture) + " MB/s";

    private static string FormatDuration(TimeSpan duration)
    {
        if (duration.TotalHours >= 1)
            return $"{(int)duration.TotalHours} ч {duration.Minutes:00} мин";
        if (duration.TotalMinutes >= 1)
            return $"{duration.Minutes} мин {duration.Seconds:00} сек";
        return $"{Math.Max(0, duration.Seconds)} сек";
    }

    private async void Prepare_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;

        if (LicenseAcceptCheck.IsChecked != true)
        {
            MessageBox.Show(
                "Перед загрузкой Android SDK необходимо подтвердить принятие лицензионных условий Google.",
                "Требуется согласие с лицензией",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var answer = MessageBox.Show(
            "KEMTIZ загрузит официальные инструменты Android и образ Android 11. " +
            "Для первой установки потребуется интернет и несколько гигабайт свободного места. Продолжить?",
            "Установка Android 11",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        SetBusy(true);
        DownloadProgress.Value = 0;
        DownloadedText.Text = "0 MB";
        TotalText.Text = "—";
        RemainingText.Text = "—";
        SpeedText.Text = "—";
        EtaText.Text = "—";

        try
        {
            Log("Начата подготовка официального Android 11 SDK.");
            var progress = new Progress<InstallProgressInfo>(UpdateInstallProgress);
            await _service.EnsureAndroidReadyAsync(progress);
            Log("Android 11 установлен. Виртуальный диск пользователя создан и готов к сохранению данных.");
            DownloadProgress.Value = 100;
            UpdateStatus();

            if (TryStartAndroid(out var launchError))
            {
                ProgressText.Text = "Android 11 готов — окно эмулятора открывается";
                Log("Первый запуск Android выполнен автоматически после установки.");
                MessageBox.Show(
                    "Android 11 успешно подготовлен. Окно Android Emulator уже открывается. " +
                    "Первое включение системы может занять несколько минут.",
                    "KEMTIZ Emulator",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                ProgressText.Text = "Android 11 установлен, но запуск не удался";
                MessageBox.Show(
                    "Android 11 установлен, но эмулятор не удалось запустить." +
                    Environment.NewLine + Environment.NewLine + launchError +
                    Environment.NewLine + Environment.NewLine +
                    "Проверь AMD SVM в BIOS/UEFI и Windows Hypervisor Platform (WHPX).",
                    "Android установлен — ошибка запуска",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            Log("ОШИБКА УСТАНОВКИ: " + ex);
            ProgressText.Text = "Ошибка установки — смотри журнал";
            MessageBox.Show(
                ex.Message,
                "Не удалось установить Android 11",
                MessageBoxButton.OK, MessageBoxImage.Error);
            UpdateStatus();
        }
        finally
        {
            SetBusy(false);
        }
    }


    private async Task ApplyDesktopModeWhenReadyAsync()
    {
        try
        {
            for (var attempt = 0; attempt < 120; attempt++)
            {
                if (_androidProcess is null || _androidProcess.HasExited) return;

                try
                {
                    var boot = await _service.RunAdbAsync(new[] { "shell", "getprop", "sys.boot_completed" });
                    if (boot.ExitCode == 0 && boot.Output.Trim() == "1")
                    {
                        await _service.ConfigureAndroidDesktopModeAsync();
                        Log("Android desktop mode enabled: freeform windows, resizable apps, landscape.");
                        return;
                    }
                }
                catch { }

                await Task.Delay(1000);
            }

            Log("Android загрузился дольше обычного; режим рабочего стола можно применить при следующем запуске.");
        }
        catch (Exception ex)
        {
            Log("Не удалось включить дополнительные функции рабочего стола Android: " + ex.Message);
        }
    }

    private bool TryStartAndroid(out string error)
    {
        try
        {
            if (_androidProcess is { HasExited: false })
            {
                error = string.Empty;
                return true;
            }

            if (!_service.IsAndroidInstalled)
                throw new FileNotFoundException(
                    "Android 11 ещё не установлен. Сначала выполни установку на вкладке «Главная».");

            SaveSettingsFromUi();
            _service.ApplySettings(_settings);
            _androidProcess = _service.StartAndroid(_settings, Log);
            _ = ApplyDesktopModeWhenReadyAsync();
            _androidProcess.Exited += (_, _) => Dispatcher.InvokeAsync(() =>
            {
                Log("Окно Android Emulator закрыто.");
                _androidProcess?.Dispose();
                _androidProcess = null;
                UpdateStatus();
            });

            Log("Android 11 запущен. Пользовательские данные сохраняются в AVD userdata-диске.");
            UpdateStatus();
            error = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            Log("Ошибка запуска Android: " + ex);
            UpdateStatus();
            return false;
        }
    }

    private void LaunchAndroid_Click(object sender, RoutedEventArgs e)
    {
        if (_androidProcess is { HasExited: false })
        {
            MessageBox.Show("Android уже запущен.", "KEMTIZ",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!TryStartAndroid(out var error))
        {
            MessageBox.Show(
                error + Environment.NewLine + Environment.NewLine +
                "Проверь, что AMD SVM включён в BIOS/UEFI и Windows Hypervisor Platform включена в компонентах Windows.",
                "Ошибка запуска",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void StopAndroid_Click(object sender, RoutedEventArgs e)
    {
        if (_androidProcess is not { HasExited: false })
        {
            UpdateStatus();
            return;
        }

        try
        {
            Log("Отправляю Android команду штатного завершения…");
            await _service.StopAndroidAsync(_androidProcess);
            Log("Android Emulator закрыт.");
        }
        catch (Exception ex)
        {
            Log("Не удалось штатно завершить Android: " + ex.Message);
            MessageBox.Show(ex.Message, "Завершение Android",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            if (_androidProcess is { HasExited: true })
            {
                _androidProcess.Dispose();
                _androidProcess = null;
            }
            UpdateStatus();
        }
    }

    private async void QuickAction_Click(object sender, RoutedEventArgs e)
    {
        if (_androidProcess is not { HasExited: false })
        {
            MessageBox.Show("Сначала запусти Android.", "KEMTIZ",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (sender is not Button button || button.Tag is null) return;

        try
        {
            var result = await _service.RunAdbAsync(
                new[] { "shell", "input", "keyevent", button.Tag.ToString()! });
            if (result.ExitCode != 0)
                Log("ADB: " + result.Output);
        }
        catch (Exception ex)
        {
            Log("Команда управления не выполнена: " + ex.Message);
        }
    }

    private async void OpenAndroidSettings_Click(object sender, RoutedEventArgs e)
    {
        await RunPhoneCommandAsync(
            new[] { "shell", "am", "start", "-a", "android.settings.SETTINGS" },
            "Открыть настройки Android");
    }

    private async Task RunPhoneCommandAsync(IEnumerable<string> args, string title)
    {
        if (_androidProcess is not { HasExited: false })
        {
            MessageBox.Show("Сначала запусти Android.", title,
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var result = await _service.RunAdbAsync(args);
            Log(result.Output);
            if (result.ExitCode != 0)
                MessageBox.Show(result.Output, title,
                    MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            Log(title + ": " + ex.Message);
            MessageBox.Show(ex.Message, title,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void Screenshot_Click(object sender, RoutedEventArgs e)
    {
        if (_androidProcess is not { HasExited: false })
        {
            MessageBox.Show("Сначала запусти Android.", "Скриншот",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var file = Path.Combine(_service.ScreenshotPath,
                "KEMTIZ-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png");
            await _service.CaptureScreenshotAsync(file);
            Log("Скриншот сохранён: " + file);
            MessageBox.Show("Скриншот сохранён в папку Screenshots KEMTIZ.",
                "Скриншот", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            Log("Ошибка скриншота: " + ex.Message);
            MessageBox.Show(ex.Message, "Скриншот",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ControlHelp_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(
            "Клавиатура и мышь передаются Android Emulator как стандартный ввод. " +
            "Клавиши Home, Back, Recent, громкость и питание можно нажимать на вкладке «Управление»; " +
            "справа в окне Android доступна боковая панель эмулятора." +
            Environment.NewLine + Environment.NewLine +
            "Настраиваемая игровая раскладка (например, WASD → координаты касаний) в этой версии ещё не реализована.",
            "Управление KEMTIZ",
            MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void SaveSettingsFromUi()
    {
        _settings.RamMb = SelectedInt(RamBox, 2048);
        _settings.CpuCores = SelectedInt(CpuBox, 2);
        _settings.GpuMode = SelectedTag(GpuBox, "host");
        _settings.Save();
    }

    private static int SelectedInt(ComboBox box, int fallback)
    {
        if (box.SelectedItem is ComboBoxItem item &&
            int.TryParse(item.Tag?.ToString(), out var value))
            return value;
        return fallback;
    }

    private static string SelectedTag(ComboBox box, string fallback) =>
        (box.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? fallback;

    private void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        SaveSettingsFromUi();
        _service.ApplySettings(_settings);
        Log($"Настройки сохранены: RAM={_settings.RamMb} MB, CPU={_settings.CpuCores}, GPU={_settings.GpuMode}.");
        MessageBox.Show("Настройки сохранены. Они применятся при следующем запуске Android.",
            "KEMTIZ", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async void CheckSystem_Click(object sender, RoutedEventArgs e)
    {
        SetBusy(true);
        try
        {
            var acceleration = await _service.CheckAccelerationAsync();
            Log("Проверка Android Emulator: " + acceleration);
            MessageBox.Show(
                acceleration + Environment.NewLine + Environment.NewLine +
                "Для ускорения на AMD включи SVM в BIOS/UEFI и компонент Windows Hypervisor Platform (WHPX).",
                "Проверка виртуализации",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            Log("Проверка ускорения: " + ex.Message);
            MessageBox.Show(ex.Message, "Проверка системы",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { SetBusy(false); }
    }

    private void EnableWHPX_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var answer = MessageBox.Show(
                "Windows включит компонент Windows Hypervisor Platform от имени администратора. " +
                "После завершения потребуется перезагрузить ПК. Продолжить?",
                "Включение WHPX",
                MessageBoxButton.YesNo, MessageBoxImage.Question);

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
            MessageBox.Show(ex.Message, "WHPX",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void BrowseApk_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Android APK (*.apk)|*.apk|Все файлы|*.*",
            Title = "Выбери APK-файл"
        };
        if (dialog.ShowDialog() == true)
            ApkPathBox.Text = dialog.FileName;
    }

    private async void InstallApk_Click(object sender, RoutedEventArgs e)
    {
        var apk = ApkPathBox.Text.Trim();
        if (!File.Exists(apk))
        {
            MessageBox.Show("Выбери существующий APK-файл.",
                "Установка APK", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_androidProcess is not { HasExited: false })
        {
            MessageBox.Show("Сначала запусти Android.",
                "Установка APK", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        SetBusy(true);
        try
        {
            var result = await _service.RunAdbAsync(new[] { "install", "-r", apk });
            Log(result.Output);
            if (result.ExitCode == 0 &&
                result.Output.Contains("Success", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show("APK успешно установлен в Android 11.",
                    "KEMTIZ", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                MessageBox.Show(result.Output, "Не удалось установить APK",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            Log("Ошибка установки APK: " + ex.Message);
            MessageBox.Show(ex.Message, "Установка APK",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void OpenApkFolder_Click(object sender, RoutedEventArgs e) =>
        OpenFolder(_service.SharedPath);

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e) =>
        OpenFolder(_service.DataRoot);

    private static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo("explorer.exe", path) { UseShellExecute = true });
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e) => LogBox.Clear();

    protected override void OnClosed(EventArgs e)
    {
        if (_androidProcess is { HasExited: false })
            Log("Окно KEMTIZ закрыто; Android оставлен работать. Перед выключением используй штатное меню питания.");
        base.OnClosed(e);
    }
}