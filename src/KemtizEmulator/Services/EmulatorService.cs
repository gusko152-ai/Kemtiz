using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using KemtizEmulator.Models;

namespace KemtizEmulator.Services;

public sealed record InstallProgressInfo(
    string Stage,
    long? DownloadedBytes = null,
    long? TotalBytes = null,
    double? BytesPerSecond = null,
    TimeSpan? Remaining = null,
    int? Percent = null);

public sealed class EmulatorService
{
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    private const string CommandLineToolsUrl =
        "https://dl.google.com/android/repository/commandlinetools-win-15859902_latest.zip";
    private const string CommandLineToolsSha256 =
        "90ae805d20434428bffcb699c290860f19bb5f66a67e6b330067e3de801fb04a";
    private const string JavaRuntimeApi =
        "https://api.adoptium.net/v3/assets/latest/17/hotspot?architecture=x64&heap_size=normal&image_type=jre&jvm_impl=hotspot&os=windows&vendor=eclipse";
    private const string SystemImagePackage =
        "system-images;android-30;google_apis;x86_64";
    private const string AvdName = "KEMTIZ_Android_11";
    private const int DesktopWidth = 1280;
    private const int DesktopHeight = 720;
    private const int DesktopDensity = 160;

    public string DataRoot { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KemtizEmulator");
    public string SdkRoot => Path.Combine(DataRoot, "AndroidSdk");
    public string RuntimeRoot => Path.Combine(DataRoot, "runtime");
    public string JavaRoot => Path.Combine(RuntimeRoot, "jre");
    public string AndroidUserRoot => Path.Combine(DataRoot, "android-home");
    public string AvdRoot => Path.Combine(AndroidUserRoot, "avd");
    public string AvdDirectory => Path.Combine(AvdRoot, AvdName + ".avd");
    public string SharedPath => Path.Combine(DataRoot, "APKs");
    public string ScreenshotPath => Path.Combine(DataRoot, "Screenshots");
    public string JavaPath => Path.Combine(JavaRoot, "bin", "java.exe");
    public string SdkManagerPath => Path.Combine(SdkRoot, "cmdline-tools", "latest", "bin", "sdkmanager.bat");
    public string AvdManagerPath => Path.Combine(SdkRoot, "cmdline-tools", "latest", "bin", "avdmanager.bat");
    public string EmulatorPath => Path.Combine(SdkRoot, "emulator", "emulator.exe");
    public string AdbPath => Path.Combine(SdkRoot, "platform-tools", "adb.exe");
    public string SystemImagePath => Path.Combine(SdkRoot, "system-images", "android-30", "google_apis", "x86_64");

    public bool IsAndroidInstalled =>
        File.Exists(EmulatorPath) &&
        File.Exists(AdbPath) &&
        File.Exists(Path.Combine(SystemImagePath, "system.img")) &&
        File.Exists(Path.Combine(AvdDirectory, "config.ini"));

    public EmulatorService()
    {
        Directory.CreateDirectory(DataRoot);
        Directory.CreateDirectory(RuntimeRoot);
        Directory.CreateDirectory(SdkRoot);
        Directory.CreateDirectory(AndroidUserRoot);
        Directory.CreateDirectory(AvdRoot);
        Directory.CreateDirectory(SharedPath);
        Directory.CreateDirectory(ScreenshotPath);
    }

    public async Task EnsureAndroidReadyAsync(
        IProgress<InstallProgressInfo>? progress,
        CancellationToken token = default)
    {
        progress?.Report(new("Подготовка папок KEMTIZ…", Percent: 1));
        await EnsureJavaRuntimeAsync(progress, token);
        await EnsureCommandLineToolsAsync(progress, token);
        ConfigureEnvironmentVariables();

        var hasCorePackages =
            File.Exists(EmulatorPath) &&
            File.Exists(AdbPath) &&
            File.Exists(Path.Combine(SystemImagePath, "system.img"));

        if (!hasCorePackages)
        {
            progress?.Report(new("Проверка и принятие лицензии Android SDK…", Percent: 12));
            var licenseResult = await RunSdkManagerAsync(
                "--licenses", string.Concat(Enumerable.Repeat("y\n", 30)), progress, token);

            if (licenseResult.ExitCode != 0)
                throw new InvalidOperationException(
                    "Не удалось принять лицензионные условия Android SDK. " + TrimOutput(licenseResult.Output));

            progress?.Report(new("Загрузка Android Emulator, ADB и системного образа Android 11…", Percent: 15));
            var installArgs =
                Quote("emulator") + " " +
                Quote("platform-tools") + " " +
                Quote("platforms;android-30") + " " +
                Quote(SystemImagePackage) + " --verbose";

            var installResult = await RunSdkManagerAsync(
                installArgs, string.Concat(Enumerable.Repeat("y\n", 40)), progress, token);

            if (installResult.ExitCode != 0)
                throw new InvalidOperationException(
                    "Установка компонентов Android 11 завершилась с ошибкой. " +
                    TrimOutput(installResult.Output));
        }

        progress?.Report(new("Создание виртуального телефона Android 11…", Percent: 92));
        await EnsureAvdAsync(token);
        progress?.Report(new("Android 11 готов к запуску", Percent: 100));
    }

    private async Task EnsureJavaRuntimeAsync(
        IProgress<InstallProgressInfo>? progress,
        CancellationToken token)
    {
        if (File.Exists(JavaPath))
            return;

        progress?.Report(new("Получение переносимой Java 17…", Percent: 2));
        using var metadataResponse = await Http.GetAsync(JavaRuntimeApi, token);
        metadataResponse.EnsureSuccessStatusCode();
        using var metadata = JsonDocument.Parse(await metadataResponse.Content.ReadAsStringAsync(token));

        var package = metadata.RootElement[0]
            .GetProperty("binary")
            .GetProperty("package");

        var downloadUrl = package.GetProperty("link").GetString()
            ?? throw new InvalidDataException("Ссылка на Java Runtime отсутствует.");
        var checksum = package.GetProperty("checksum").GetString()
            ?? throw new InvalidDataException("Контрольная сумма Java Runtime отсутствует.");

        var downloads = Path.Combine(DataRoot, "downloads");
        Directory.CreateDirectory(downloads);
        var archive = Path.Combine(downloads, "temurin-jre17-windows-x64.zip");
        await DownloadAndVerifyAsync(
            downloadUrl, archive, checksum, "SHA256",
            "Загрузка Java 17", progress, token);

        var extractRoot = Path.Combine(RuntimeRoot, "jre-extract");
        if (Directory.Exists(extractRoot)) Directory.Delete(extractRoot, true);
        Directory.CreateDirectory(extractRoot);
        ZipFile.ExtractToDirectory(archive, extractRoot, true);

        var javaFile = Directory.EnumerateFiles(extractRoot, "java.exe", SearchOption.AllDirectories)
            .FirstOrDefault(path => path.Contains(
                $"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
                StringComparison.OrdinalIgnoreCase));

        if (javaFile is null)
            throw new InvalidDataException("В архиве Java Runtime не найден bin\\java.exe.");

        var extractedHome = Directory.GetParent(Path.GetDirectoryName(javaFile)!)!.FullName;
        if (Directory.Exists(JavaRoot)) Directory.Delete(JavaRoot, true);
        Directory.Move(extractedHome, JavaRoot);
        if (Directory.Exists(extractRoot)) Directory.Delete(extractRoot, true);

        if (!File.Exists(JavaPath))
            throw new InvalidDataException("Java Runtime распакован некорректно: java.exe не найден.");
    }

    private async Task EnsureCommandLineToolsAsync(
        IProgress<InstallProgressInfo>? progress,
        CancellationToken token)
    {
        if (File.Exists(SdkManagerPath) && File.Exists(AvdManagerPath))
            return;

        var downloads = Path.Combine(DataRoot, "downloads");
        Directory.CreateDirectory(downloads);
        var archive = Path.Combine(downloads, "android-command-line-tools.zip");

        await DownloadAndVerifyAsync(
            CommandLineToolsUrl, archive, CommandLineToolsSha256, "SHA256",
            "Загрузка официальных Android Command-line Tools", progress, token);

        var extractRoot = Path.Combine(RuntimeRoot, "cmdline-tools-extract");
        if (Directory.Exists(extractRoot)) Directory.Delete(extractRoot, true);
        Directory.CreateDirectory(extractRoot);
        ZipFile.ExtractToDirectory(archive, extractRoot, true);

        var source = Path.Combine(extractRoot, "cmdline-tools");
        if (!Directory.Exists(source) || !File.Exists(Path.Combine(source, "bin", "sdkmanager.bat")))
            throw new InvalidDataException("Архив Android Command-line Tools имеет неожиданную структуру.");

        var parent = Path.Combine(SdkRoot, "cmdline-tools");
        var target = Path.Combine(parent, "latest");
        Directory.CreateDirectory(parent);
        if (Directory.Exists(target)) Directory.Delete(target, true);
        Directory.Move(source, target);
        Directory.Delete(extractRoot, true);

        if (!File.Exists(SdkManagerPath))
            throw new InvalidDataException("Не удалось установить Android SDK Manager.");
    }

    private async Task DownloadAndVerifyAsync(
        string url,
        string target,
        string expectedHash,
        string algorithm,
        string stage,
        IProgress<InstallProgressInfo>? progress,
        CancellationToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);

        if (File.Exists(target))
        {
            var existingHash = await HashFileAsync(target, algorithm, token);
            if (string.Equals(existingHash, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                var existingLength = new FileInfo(target).Length;
                progress?.Report(new(stage + " — файл уже проверен", existingLength,
                    existingLength, 0, TimeSpan.Zero, 100));
                return;
            }
            File.Delete(target);
        }

        var temporary = target + ".partial";
        if (File.Exists(temporary)) File.Delete(temporary);

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("KEMTIZ-Emulator/1.2");
        using var response = await Http.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();

        var total = response.Content.Headers.ContentLength ?? -1L;
        await using var input = await response.Content.ReadAsStreamAsync(token);
        await using var output = new FileStream(
            temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            512 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);

        var buffer = new byte[512 * 1024];
        long received = 0;
        long lastBytes = 0;
        var stopwatch = Stopwatch.StartNew();
        var lastReport = stopwatch.Elapsed;

        try
        {
            while (true)
            {
                var read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), token);
                if (read == 0) break;

                await output.WriteAsync(buffer.AsMemory(0, read), token);
                received += read;

                var now = stopwatch.Elapsed;
                if (now - lastReport >= TimeSpan.FromMilliseconds(250))
                {
                    var interval = (now - lastReport).TotalSeconds;
                    var speed = interval > 0 ? (received - lastBytes) / interval : 0;
                    var percent = total > 0
                        ? (int)Math.Clamp(received * 100d / total, 0, 100)
                        : (int?)null;
                    var eta = total > received && speed > 1
                        ? TimeSpan.FromSeconds((total - received) / speed)
                        : (TimeSpan?)null;

                    progress?.Report(new(stage, received, total > 0 ? total : null,
                        speed, eta, percent));
                    lastReport = now;
                    lastBytes = received;
                }
            }

            await output.FlushAsync(token);
        }
        catch
        {
            // Close the exclusive writer before attempting to remove the partial file.
            await output.DisposeAsync();
            if (File.Exists(temporary)) File.Delete(temporary);
            throw;
        }

        // The archive must be closed before HashFileAsync opens it for reading.
        // FileShare.None intentionally prevents other processes from touching an
        // incomplete download, but it also blocks our own hash verification.
        await output.DisposeAsync();

        var actualHash = await HashFileAsync(temporary, algorithm, token);
        if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(temporary);
            throw new InvalidDataException(
                $"Проверка {algorithm} не пройдена для файла {Path.GetFileName(target)}. Повреждённая загрузка удалена.");
        }

        File.Move(temporary, target, true);
        progress?.Report(new(stage + " — проверка завершена", received,
            total > 0 ? total : received, 0, TimeSpan.Zero, 100));
    }

    private static async Task<string> HashFileAsync(
        string path, string algorithm, CancellationToken token)
    {
        await using var stream = File.OpenRead(path);
        var hash = algorithm.Equals("SHA512", StringComparison.OrdinalIgnoreCase)
            ? await SHA512.HashDataAsync(stream, token)
            : await SHA256.HashDataAsync(stream, token);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private async Task<(int ExitCode, string Output)> RunSdkManagerAsync(
        string arguments,
        string input,
        IProgress<InstallProgressInfo>? progress,
        CancellationToken token)
    {
        var completeArguments = "--sdk_root=" + Quote(SdkRoot) + " " + arguments;
        return await RunBatchAsync(SdkManagerPath, completeArguments, input, progress, token);
    }

    private async Task EnsureAvdAsync(CancellationToken token)
    {
        if (!Directory.Exists(AvdDirectory))
        {
            var arguments =
                "create avd --force --name " + Quote(AvdName) +
                " --package " + Quote(SystemImagePackage) +
                " --device " + Quote("pixel_2") +
                " --sdcard 2048M";

            var result = await RunBatchAsync(AvdManagerPath, arguments, "no\n", null, token);
            if (result.ExitCode != 0)
                throw new InvalidOperationException(
                    "Не удалось создать виртуальный телефон. " + TrimOutput(result.Output));
        }

        if (!Directory.Exists(AvdDirectory))
            throw new DirectoryNotFoundException("Android SDK Manager не создал папку виртуального устройства.");

        WriteAvdConfiguration(new AppSettings());
    }

    public void ApplySettings(AppSettings settings)
    {
        if (Directory.Exists(AvdDirectory))
            WriteAvdConfiguration(settings);
    }

    private void WriteAvdConfiguration(AppSettings settings)
    {
        var configPath = Path.Combine(AvdDirectory, "config.ini");
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["hw.cpu.arch"] = "x86_64",
            ["hw.cpu.ncore"] = "2",
            ["hw.ramSize"] = Math.Clamp(settings.RamMb, 1536, 2048).ToString(),
            ["hw.gpu.enabled"] = "yes",
            ["hw.gpu.mode"] = (settings.GpuMode == "swiftshader" ? "swiftshader" : "host"),
            ["hw.keyboard"] = "yes",
            ["hw.lcd.width"] = DesktopWidth.ToString(),
            ["hw.lcd.height"] = DesktopHeight.ToString(),
            ["hw.lcd.density"] = DesktopDensity.ToString(),
            ["hw.initialOrientation"] = "landscape",
            ["hw.camera.back"] = "none",
            ["hw.camera.front"] = "none",
            ["disk.dataPartition.size"] = "6G",
            ["showDeviceFrame"] = "no",
            ["hw.audioInput"] = "no",
            ["hw.audioOutput"] = "yes"
        };

        var lines = File.Exists(configPath)
            ? File.ReadAllLines(configPath).ToList()
            : new List<string>();

        foreach (var pair in values)
        {
            var index = lines.FindIndex(line =>
                line.StartsWith(pair.Key + "=", StringComparison.OrdinalIgnoreCase));
            var entry = pair.Key + "=" + pair.Value;
            if (index >= 0) lines[index] = entry;
            else lines.Add(entry);
        }

        File.WriteAllLines(configPath, lines, new UTF8Encoding(false));
    }

    public Process StartAndroid(AppSettings settings, Action<string> log)
    {
        if (!IsAndroidInstalled)
            throw new FileNotFoundException("Android 11 ещё не установлен. Сначала нажми «Установить Android 11».");

        ApplySettings(settings);
        var psi = new ProcessStartInfo
        {
            FileName = EmulatorPath,
            WorkingDirectory = Path.GetDirectoryName(EmulatorPath)!,
            UseShellExecute = false,
            CreateNoWindow = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        ConfigureEnvironment(psi);
        foreach (var argument in new[]
        {
            "-avd", AvdName,
            "-port", "5554",
            "-memory", Math.Clamp(settings.RamMb, 1536, 2048).ToString(),
            "-cores", "2",
            "-gpu", settings.GpuMode == "swiftshader" ? "swiftshader" : "host",
            "-no-boot-anim",
            "-netdelay", "none",
            "-netspeed", "full"
        })
            psi.ArgumentList.Add(argument);

        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data)) log(e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data)) log(e.Data);
        };

        if (!process.Start())
            throw new InvalidOperationException("Android Emulator не удалось запустить.");

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        _ = Task.Run(() => MakeEmulatorFullscreen(process));
        return process;
    }


    private static void MakeEmulatorFullscreen(Process process)
    {
        // Wait for the native emulator window to be created, then turn it into
        // a borderless full-screen desktop surface on the primary monitor.
        for (var attempt = 0; attempt < 120 && !process.HasExited; attempt++)
        {
            try
            {
                process.Refresh();
                var handle = process.MainWindowHandle;
                if (handle != IntPtr.Zero)
                {
                    var style = GetWindowLongPtr(handle, -16).ToInt64();
                    const long remove = 0x00C00000L | 0x00040000L | 0x00020000L | 0x00010000L;
                    SetWindowLongPtr(handle, -16, new IntPtr(style & ~remove));
                    var width = GetSystemMetrics(0);
                    var height = GetSystemMetrics(1);
                    SetWindowPos(handle, IntPtr.Zero, 0, 0, width, height,
                        0x0020 | 0x0040); // SWP_FRAMECHANGED | SWP_SHOWWINDOW
                    return;
                }
            }
            catch { }
            Thread.Sleep(250);
        }
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
        int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    public async Task StopAndroidAsync(Process? process, CancellationToken token = default)
    {
        if (process is null || process.HasExited) return;

        try
        {
            await RunAdbAsync(new[] { "emu", "kill" }, token);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                process.CloseMainWindow();
                using var secondWait = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                try { await process.WaitForExitAsync(secondWait.Token); }
                catch (OperationCanceledException)
                {
                    throw new TimeoutException(
                        "Эмулятор не завершил работу. Закрой окно Android вручную, чтобы корректно сохранить данные.");
                }
            }
        }
        catch (Exception ex) when (ex is not TimeoutException)
        {
            process.CloseMainWindow();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                throw new TimeoutException(
                    "Не получилось штатно закрыть Android. Закрой окно эмулятора вручную, чтобы сохранить данные.", ex);
            }
        }
    }

    public async Task<(int ExitCode, string Output)> RunAdbAsync(
        IEnumerable<string> arguments, CancellationToken token = default)
    {
        if (!File.Exists(AdbPath))
            throw new FileNotFoundException("ADB не найден. Сначала установи Android 11.");

        var psi = new ProcessStartInfo
        {
            FileName = AdbPath,
            WorkingDirectory = Path.GetDirectoryName(AdbPath)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        ConfigureEnvironment(psi);
        psi.ArgumentList.Add("-s");
        psi.ArgumentList.Add("emulator-5554");
        foreach (var argument in arguments)
            psi.ArgumentList.Add(argument);

        return await RunProcessAsync(psi, token);
    }


    public async Task ConfigureAndroidDesktopModeAsync(CancellationToken token = default)
    {
        var commands = new[]
        {
            new[] { "shell", "settings", "put", "global", "enable_freeform_support", "1" },
            new[] { "shell", "settings", "put", "global", "force_resizable_activities", "1" },
            new[] { "shell", "settings", "put", "global", "force_desktop_mode_on_external_displays", "1" },
            new[] { "shell", "settings", "put", "system", "accelerometer_rotation", "0" },
            new[] { "shell", "settings", "put", "system", "user_rotation", "1" }
        };

        foreach (var command in commands)
        {
            var result = await RunAdbAsync(command, token);
            if (result.ExitCode != 0)
                throw new InvalidOperationException(result.Output);
        }
    }

    public async Task CaptureScreenshotAsync(string destination, CancellationToken token = default)
    {
        if (!File.Exists(AdbPath))
            throw new FileNotFoundException("ADB не найден.");

        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var psi = new ProcessStartInfo
        {
            FileName = AdbPath,
            WorkingDirectory = Path.GetDirectoryName(AdbPath)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        ConfigureEnvironment(psi);
        foreach (var argument in new[] { "-s", "emulator-5554", "exec-out", "screencap", "-p" })
            psi.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = psi };
        process.Start();
        await using (var file = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None))
            await process.StandardOutput.BaseStream.CopyToAsync(file, token);

        var errorTask = process.StandardError.ReadToEndAsync(token);
        await process.WaitForExitAsync(token);
        var error = await errorTask;
        if (process.ExitCode != 0 || !File.Exists(destination) || new FileInfo(destination).Length < 100)
        {
            if (File.Exists(destination)) File.Delete(destination);
            throw new InvalidOperationException("Не удалось сделать скриншот Android. " + error);
        }
    }

    public async Task<string> CheckAccelerationAsync(CancellationToken token = default)
    {
        if (!File.Exists(EmulatorPath))
            return "Android Emulator ещё не установлен.";

        var psi = new ProcessStartInfo
        {
            FileName = EmulatorPath,
            WorkingDirectory = Path.GetDirectoryName(EmulatorPath)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        ConfigureEnvironment(psi);
        psi.ArgumentList.Add("-accel-check");

        var result = await RunProcessAsync(psi, token);
        return (result.Output + Environment.NewLine + "Код завершения: " + result.ExitCode).Trim();
    }

    private async Task<(int ExitCode, string Output)> RunBatchAsync(
        string batchPath,
        string arguments,
        string input,
        IProgress<InstallProgressInfo>? progress,
        CancellationToken token)
    {
        if (!File.Exists(batchPath))
            throw new FileNotFoundException("Не найден Android SDK Manager: " + batchPath);

        var psi = new ProcessStartInfo
        {
            FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe",
            Arguments = "/d /s /c \"\"" + batchPath + "\" " + arguments + "\"",
            WorkingDirectory = Path.GetDirectoryName(batchPath)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        ConfigureEnvironment(psi);

        using var process = new Process { StartInfo = psi };
        process.Start();

        if (!string.IsNullOrEmpty(input))
            await process.StandardInput.WriteAsync(input.AsMemory(), token);
        process.StandardInput.Close();

        var output = new StringBuilder();
        void HandleLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            lock (output) output.AppendLine(line);

            var match = Regex.Match(line, @"\]\s*(?<percent>\d{1,3})%\s*(?<description>.*)");
            if (match.Success && int.TryParse(match.Groups["percent"].Value, out var percent))
            {
                progress?.Report(new(
                    "Android SDK Manager: " + match.Groups["description"].Value.Trim(),
                    Percent: Math.Clamp(percent, 0, 100)));
            }
            else if (line.Contains("Downloading", StringComparison.OrdinalIgnoreCase) ||
                     line.Contains("Installing", StringComparison.OrdinalIgnoreCase))
            {
                progress?.Report(new("Android SDK Manager: " + line.Trim()));
            }
        }

        var stdoutTask = PumpOutputAsync(process.StandardOutput, HandleLine, token);
        var stderrTask = PumpOutputAsync(process.StandardError, HandleLine, token);
        await process.WaitForExitAsync(token);
        await Task.WhenAll(stdoutTask, stderrTask);
        return (process.ExitCode, output.ToString());
    }

    private static async Task PumpOutputAsync(
        StreamReader reader, Action<string> onLine, CancellationToken token)
    {
        var buffer = new char[1024];
        var line = new StringBuilder();

        while (true)
        {
            var count = await reader.ReadAsync(buffer.AsMemory(0, buffer.Length), token);
            if (count == 0) break;

            for (var index = 0; index < count; index++)
            {
                var character = buffer[index];
                if (character is '\r' or '\n')
                {
                    if (line.Length > 0)
                    {
                        onLine(line.ToString());
                        line.Clear();
                    }
                }
                else
                {
                    line.Append(character);
                }
            }
        }

        if (line.Length > 0) onLine(line.ToString());
    }

    private static async Task<(int ExitCode, string Output)> RunProcessAsync(
        ProcessStartInfo psi, CancellationToken token)
    {
        using var process = new Process { StartInfo = psi };
        process.Start();

        var stdoutTask = process.StandardOutput.ReadToEndAsync(token);
        var stderrTask = process.StandardError.ReadToEndAsync(token);
        await process.WaitForExitAsync(token);

        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        return (process.ExitCode, (stdout + Environment.NewLine + stderr).Trim());
    }

    private void ConfigureEnvironment(ProcessStartInfo psi)
    {
        psi.Environment["JAVA_HOME"] = JavaRoot;
        psi.Environment["ANDROID_HOME"] = SdkRoot;
        psi.Environment["ANDROID_SDK_ROOT"] = SdkRoot;
        psi.Environment["ANDROID_USER_HOME"] = AndroidUserRoot;
        psi.Environment["ANDROID_AVD_HOME"] = AvdRoot;

        var currentPath = psi.Environment.TryGetValue("PATH", out var value)
            ? value ?? string.Empty
            : Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        psi.Environment["PATH"] =
            Path.Combine(JavaRoot, "bin") + Path.PathSeparator +
            Path.Combine(SdkRoot, "platform-tools") + Path.PathSeparator +
            Path.Combine(SdkRoot, "emulator") + Path.PathSeparator +
            Path.Combine(SdkRoot, "cmdline-tools", "latest", "bin") + Path.PathSeparator +
            currentPath;
    }

    private void ConfigureEnvironmentVariables()
    {
        Environment.SetEnvironmentVariable("JAVA_HOME", JavaRoot);
        Environment.SetEnvironmentVariable("ANDROID_HOME", SdkRoot);
        Environment.SetEnvironmentVariable("ANDROID_SDK_ROOT", SdkRoot);
        Environment.SetEnvironmentVariable("ANDROID_USER_HOME", AndroidUserRoot);
        Environment.SetEnvironmentVariable("ANDROID_AVD_HOME", AvdRoot);
    }

    private static string Quote(string value) =>
        "\"" + value.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    private static string TrimOutput(string output)
    {
        var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        return string.Join(Environment.NewLine, lines.TakeLast(12));
    }
}