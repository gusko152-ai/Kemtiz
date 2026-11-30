using System.IO;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using KemtizEmulator.Models;

namespace KemtizEmulator.Services;

public sealed class EmulatorService
{
    private static readonly HttpClient Http = new()
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    public const string BlissIsoUrl =
        "https://sourceforge.net/projects/blissos-x86/files/latest/download";
    public const string BlissSha256 =
        "97a59efca5bd675d1b062931cd3642d8262bac392e9adfba63a38fb43ff0f255";
    public const string RuntimeReleaseBase =
        "https://github.com/gusko152-ai/Kemtiz/releases/download/android-runtime/";
    public const string RuntimeManifestUrl = RuntimeReleaseBase + "SHA256SUMS";
    public const string QemuInstallerUrl =
        "https://qemu.weilnetz.de/w64/qemu-w64-setup-20260811.exe";
    public const string QemuSha512 =
        "5bcf9eed634e8575a37b74f445af41a2fe4106da512d0c30c368301d4c105037fdfab40a5287367a28a957624cddebbc8c07e16c88ab6634f554cdf3d16bf543";

    public string DataRoot { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KemtizEmulator");
    public string IsoPath => Path.Combine(DataRoot, "images", "BlissOS-14.10.3-x86_64.iso");
    public string DiskPath => Path.Combine(DataRoot, "devices", "Kemtiz-Android.qcow2");
    public string KernelPath => Path.Combine(DataRoot, "devices", "kernel");
    public string InitrdPath => Path.Combine(DataRoot, "devices", "initrd.img");
    public string RuntimeDiskDownloadPath => Path.Combine(DataRoot, "downloads", "KEMTIZ-Android-Disk.qcow2");
    public string RuntimeKernelDownloadPath => Path.Combine(DataRoot, "downloads", "kernel");
    public string RuntimeInitrdDownloadPath => Path.Combine(DataRoot, "downloads", "initrd.img");
    public string SharedPath => Path.Combine(DataRoot, "Shared");
    public string QemuPath => FindProgram("qemu-system-x86_64.exe");
    public string QemuImgPath => FindProgram("qemu-img.exe");
    public string DefaultAdbPath => FindProgram("adb.exe");

    public EmulatorService()
    {
        Directory.CreateDirectory(DataRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(IsoPath)!);
        Directory.CreateDirectory(Path.GetDirectoryName(DiskPath)!);
        Directory.CreateDirectory(SharedPath);
    }

    private static string FindProgram(string file)
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "qemu", file),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "QEMU", file),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "qemu", file),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "QEMU", file),
            Path.Combine(AppContext.BaseDirectory, "runtime", file),
            Path.Combine(AppContext.BaseDirectory, "platform-tools", file)
        };
        foreach (var candidate in candidates)
            if (File.Exists(candidate)) return candidate;

        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var folder in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(folder.Trim(), file);
                if (File.Exists(candidate)) return candidate;
            }
            catch { }
        }
        return "";
    }

    public async Task<string> DownloadQemuInstallerAsync(IProgress<int>? progress, CancellationToken token = default)
    {
        var target = Path.Combine(DataRoot, "downloads", "qemu-w64-setup.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        await DownloadAndVerifyAsync(QemuInstallerUrl, target, QemuSha512, "SHA512", progress, token);
        return target;
    }
    
    public async Task EnsureQemuInstalledAsync(CancellationToken token = default)
    {
        if (!string.IsNullOrWhiteSpace(QemuPath)) return;

        var psi = new ProcessStartInfo
        {
            FileName = "winget.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in new[]
        {
            "install", "--exact", "--id", "SoftwareFreedomConservancy.QEMU",
            "--silent", "--accept-package-agreements", "--accept-source-agreements"
        })
            psi.ArgumentList.Add(arg);

        using var process = new Process { StartInfo = psi };
        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                "Не удалось запустить winget для автоматической установки QEMU. Установи «Установщик приложений» Windows из Microsoft Store и повтори попытку.", ex);
        }

        var stdout = process.StandardOutput.ReadToEndAsync(token);
        var stderr = process.StandardError.ReadToEndAsync(token);
        await process.WaitForExitAsync(token);
        if (process.ExitCode != 0)
            throw new InvalidOperationException(
                "Автоматическая установка QEMU через winget завершилась с ошибкой. " +
                (await stdout) + Environment.NewLine + (await stderr));

        if (string.IsNullOrWhiteSpace(QemuPath))
            throw new FileNotFoundException(
                "Установка QEMU завершилась, но KEMTIZ пока не нашёл qemu-system-x86_64.exe. Перезапусти KEMTIZ и повтори подготовку.");
    }

    public async Task EnsureBlissImageAsync(IProgress<int>? progress, CancellationToken token = default)
    {
        if (File.Exists(IsoPath))
        {
            var existingHash = await HashFileAsync(IsoPath, "SHA256", token);
            if (string.Equals(existingHash, BlissSha256, StringComparison.OrdinalIgnoreCase))
                return;
            File.Delete(IsoPath);
        }
        await DownloadAndVerifyAsync(BlissIsoUrl, IsoPath, BlissSha256, "SHA256", progress, token);
    }
    
    public bool IsAndroidInstalled =>
        File.Exists(DiskPath) && File.Exists(KernelPath) && File.Exists(InitrdPath);

    public async Task EnsureAndroidRuntimeAsync(IProgress<int>? progress, CancellationToken token = default)
    {
        if (IsAndroidInstalled) return;

        var downloads = Path.Combine(DataRoot, "downloads");
        Directory.CreateDirectory(downloads);
        Directory.CreateDirectory(Path.GetDirectoryName(DiskPath)!);
        LogicallyDeleteInvalidRuntime();

        var manifest = await Http.GetStringAsync(RuntimeManifestUrl, token);
        var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in manifest.Split(new[] { '\\r', '\\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && parts[0].Length == 64 && parts[0].All(Uri.IsHexDigit))
                hashes[parts[^1].TrimStart('*')] = parts[0];
        }

        async Task Fetch(string fileName, string destination, int start, int span)
        {
            if (!hashes.TryGetValue(fileName, out var hash))
                throw new InvalidDataException($"В манифесте Android отсутствует SHA-256 для {fileName}.");
            var url = RuntimeReleaseBase + fileName;
            var stage = new Progress<int>(p => progress?.Report(start + p * span / 100));
            await DownloadAndVerifyAsync(url, destination, hash, "SHA256", stage, token);
        }

        await Fetch("KEMTIZ-Android-Disk.qcow2", RuntimeDiskDownloadPath, 0, 85);
        await Fetch("kernel", RuntimeKernelDownloadPath, 85, 8);
        await Fetch("initrd.img", RuntimeInitrdDownloadPath, 93, 7);

        File.Copy(RuntimeDiskDownloadPath, DiskPath, true);
        File.Copy(RuntimeKernelDownloadPath, KernelPath, true);
        File.Copy(RuntimeInitrdDownloadPath, InitrdPath, true);

        if (!IsAndroidInstalled)
            throw new InvalidDataException("Не удалось подготовить файлы Android после загрузки.");
        progress?.Report(100);
    }

    private void LogicallyDeleteInvalidRuntime()
    {
        foreach (var path in new[] { DiskPath, KernelPath, InitrdPath })
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static async Task DownloadAndVerifyAsync(
        string url, string target, string expectedHash, string algorithm,
        IProgress<int>? progress, CancellationToken token)
    {
        var temp = target + ".download";
        if (File.Exists(temp)) File.Delete(temp);

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("KemtizEmulator/1.0");
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (!response.IsSuccessStatusCode)
        {
            var finalUrl = response.RequestMessage?.RequestUri?.ToString() ?? url;
            throw new HttpRequestException(
                $"Сервер загрузки Android вернул HTTP {(int)response.StatusCode} ({response.ReasonPhrase}). Адрес: {finalUrl}");
        }

        var total = response.Content.Headers.ContentLength ?? -1L;
        await using (var input = await response.Content.ReadAsStreamAsync(token))
        await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1024 * 1024, true))
        {
            var buffer = new byte[1024 * 1024];
            long received = 0;
            int read;
            while ((read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), token)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), token);
                received += read;
                if (total > 0)
                    progress?.Report((int)Math.Clamp(received * 100 / total, 0, 100));
            }
            await output.FlushAsync(token);
        }

        var actual = await HashFileAsync(temp, algorithm, token);
        if (!string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(temp);
            throw new InvalidDataException($"Проверка контрольной суммы {algorithm} не пройдена. Файл удалён.");
        }
        File.Move(temp, target, true);
        progress?.Report(100);
    }

    private static async Task<string> HashFileAsync(string path, string algorithm, CancellationToken token)
    {
        await using var stream = File.OpenRead(path);
        byte[] hash = algorithm == "SHA512"
            ? await SHA512.HashDataAsync(stream, token)
            : await SHA256.HashDataAsync(stream, token);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public Process? LaunchQemuInstaller(string installerPath)
    {
        return Process.Start(new ProcessStartInfo
        {
            FileName = installerPath,
            UseShellExecute = true
        });
    }

    public Process StartAndroid(AppSettings settings, Action<string> log)
    {
        if (string.IsNullOrWhiteSpace(QemuPath) || !File.Exists(QemuPath))
            throw new FileNotFoundException("QEMU не найден. Нажми «Подготовить Android».");
        if (!IsAndroidInstalled)
            throw new FileNotFoundException("Android Runtime не найден. Сначала нажми «Подготовить Android».");

        var psi = new ProcessStartInfo
        {
            FileName = QemuPath,
            WorkingDirectory = Path.GetDirectoryName(QemuPath)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };

        void Add(string value) => psi.ArgumentList.Add(value);
        Add("-name"); Add("KEMTIZ Android");
        Add("-machine"); Add("q35,accel=whpx");
        Add("-cpu"); Add("max");
        Add("-smp"); Add(Math.Clamp(settings.CpuCores, 1, 2).ToString());
        Add("-m"); Add(Math.Clamp(settings.RamMb, 1536, 3072).ToString());
        Add("-drive"); Add($"file={DiskPath},if=virtio,format=qcow2,cache=writeback");
        Add("-kernel"); Add(KernelPath);
        Add("-initrd"); Add(InitrdPath);
        Add("-append"); Add("root=/dev/ram0 quiet SRC=/ console=ttyS0 androidboot.enable_console=1");
        Add("-vga"); Add(settings.VideoAdapter == "std" ? "std" : "virtio");
        Add("-display"); Add("sdl");
        Add("-usb");
        Add("-device"); Add("usb-tablet");
        Add("-device"); Add("usb-kbd");
        Add("-netdev"); Add("user,id=net0,hostfwd=tcp:127.0.0.1:5555-:5555");
        Add("-device"); Add("virtio-net-pci,netdev=net0");
        var sharedDirectory = SharedPath.Replace('\\', '/');
        Add("-drive"); Add($"file=fat:{sharedDirectory},format=raw,if=none,id=sharedapk,readonly=on");
        Add("-device"); Add("usb-storage,drive=sharedapk");
        Add("-monitor"); Add("tcp:127.0.0.1:4444,server,nowait");
        Add("-rtc"); Add("base=localtime");
        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) log(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) log(e.Data); };
        if (!process.Start()) throw new InvalidOperationException("QEMU не удалось запустить.");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    public async Task<bool> RequestGuestShutdownAsync(CancellationToken token = default)
    {
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync("127.0.0.1", 4444, token);
            var bytes = Encoding.ASCII.GetBytes("system_powerdown\n");
            await client.GetStream().WriteAsync(bytes, token);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public async Task<(int ExitCode, string Output)> RunAdbAsync(
        string adbPath, IEnumerable<string> args, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(adbPath) || !File.Exists(adbPath))
            throw new FileNotFoundException("Не найден adb.exe. Укажи путь в разделе APK.");
        return await RunProcessAsync(adbPath, args, token);
    }

    private static async Task<(int ExitCode, string Output)> RunProcessAsync(
        string executable, IEnumerable<string> args, CancellationToken token)
    {
        var psi = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = psi };
        process.Start();
        var stdout = process.StandardOutput.ReadToEndAsync(token);
        var stderr = process.StandardError.ReadToEndAsync(token);
        await process.WaitForExitAsync(token);
        return (process.ExitCode, (await stdout) + Environment.NewLine + (await stderr));
    }

}
