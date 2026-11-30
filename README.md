# KEMTIZ Emulator

KEMTIZ is a Windows desktop launcher for an Android 11 virtual device.

## What it installs

The first-run setup downloads and installs the official Android SDK command-line tools, a portable Java 17 runtime, Android Emulator, Android Platform Tools (ADB), and the **Android 11 / API 30 / Google APIs x86_64** system image.

The virtual device is created automatically. There is no ISO installer, manual partitioning, GRUB setup, or separate QEMU installation step.

## First launch

1. Download and install **KEMTIZ Emulator** using the Windows x64 setup EXE.
2. Open KEMTIZ.
3. On the Home tab, review and accept the Google Android SDK license terms.
4. Click **Установить Android 11**. KEMTIZ downloads the required components, verifies the Java and command-line-tools archives, then installs Android packages through Google's SDK Manager.
5. When setup completes, KEMTIZ automatically starts Android 11 in its own window. On later launches, use **Запустить телефон** from the Home tab.
6. The Android Emulator window has a built-in right-side toolbar for power, volume, rotation, screenshot, zoom, and extended device controls.

The first setup requires an internet connection and several GB of free disk space. Android SDK downloads are served by Google; Java 17 is downloaded from Eclipse Adoptium. Progress details are exact for direct archive downloads. During Google SDK Manager package installation, KEMTIZ displays the manager's own progress output rather than inventing byte counts or network speed.

## Android 11 and compatibility

- System image: Android 11 (API 30), x86_64, Google APIs.
- Android 11 x86_64 images include x86, x86_64, ARMv7 and ARM64 ABIs. Google notes that some ARMv7 binaries may still fail; game compatibility is not guaranteed.
- This is a Google Android SDK system image, not a Play Store-certified consumer phone. A Google Play Store system image is not installed by this build.
- Some games may reject emulators or require hardware/DRM/anti-cheat features that are not available in a virtual device.

## PC requirements and recommended settings

- Windows 10/11 x64.
- AMD-V/SVM enabled in BIOS/UEFI.
- Windows Hypervisor Platform (WHPX) enabled in Windows Features.
- At least 8 GB of host RAM is recommended; the default guest allocation is 2048 MB and 2 virtual CPU cores.
- Graphics mode is set to Auto by default so the emulator chooses hardware or software rendering for the host. SwiftShader is available as a compatibility fallback; Host mode can be tested if the AMD graphics driver supports it.

On an AMD Athlon Silver 3050U with 8 GB RAM, close other memory-heavy applications while Android is running. Performance in 3D games will be limited by the processor and integrated graphics.

## Install APK files

1. Start Android.
2. Open the **Приложения APK** tab.
3. Select an .apk file and click **Установить в Android**.
4. Android may ask for permission to install apps from the ADB source.

ADB is included with the SDK installation; no separate Platform Tools installation is needed.

## Persistent data

KEMTIZ stores the Android SDK, AVD and user data under:

%LOCALAPPDATA%\KemtizEmulator

The Android virtual device uses its own persistent userdata-qemu.img disk inside the AVD directory. Android apps, app data and settings are retained across normal emulator restarts and KEMTIZ application updates. Do not delete the KemtizEmulator data directory if you want to keep the virtual phone.

The app installer itself is stored separately under %LOCALAPPDATA%\Programs\KEMTIZ Emulator.

## What is and is not included

Included:
- Automatic Android 11 setup.
- AVD creation and persistent guest storage.
- Emulator launch and stop.
- ADB-powered APK installation.
- Home, Back, Recents, volume and power shortcuts.
- Screenshot capture.
- RAM, CPU-core and graphics-mode settings.

Not included in this version:
- Custom per-game touch mapping (for example WASD-to-touch overlays).
- Multiple simultaneous Android instances.
- Guaranteed compatibility with all games, anti-cheat systems or ARM-only apps.
- Google Play Store certification.

## Build from source

The project uses .NET 8 WPF. Run:

dotnet publish src/KemtizEmulator/KemtizEmulator.csproj -c Release -r win-x64 --self-contained true

The GitHub Actions workflow builds the self-contained Windows application and packages it using Inno Setup.

## Third-party components

KEMTIZ downloads third-party components from their official sources at first run:
- Android SDK Command-line Tools and Android Emulator: Google Android Developers — https://developer.android.com/studio
- Java 17 runtime: Eclipse Adoptium — https://adoptium.net/

KEMTIZ is an independent project and is not affiliated with Google or Eclipse Adoptium. Third-party components remain subject to their own license terms.
