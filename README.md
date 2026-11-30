# KEMTIZ Emulator

Windows 11 x64 desktop launcher for a persistent Android virtual device.

## First-run experience

1. Install KEMTIZ from the Windows setup EXE.
2. Start KEMTIZ and click **Подготовить Android**.
3. If QEMU is missing, KEMTIZ installs it silently through Windows Package Manager (WinGet).
4. KEMTIZ downloads the prebuilt Android runtime from the KEMTIZ GitHub release and verifies every file against SHA-256.
5. Click **Запустить телефон**. Android boots directly in its own window; no Bliss installer, partition editor, or GRUB setup is required.
6. Complete Android's normal first-boot welcome screens.

The Android runtime is built in GitHub Actions from the Bliss OS x86-64 FOSS ISO. The workflow verifies the original ISO SHA-256, builds a persistent ext4 data/system disk, converts it to QCOW2, and publishes the disk, kernel, initrd and SHA256SUMS as the `android-runtime` prerelease.

## Build and install KEMTIZ

The workflow `.github/workflows/build-windows.yml` publishes a self-contained .NET 8 WPF application and packages it with Inno Setup. The installer artifact is named `KEMTIZ-Emulator-Setup-x64`.

The runtime image is built by `.github/workflows/build-android-runtime.yml` and published as the `android-runtime` GitHub prerelease.

## Features

- Native Windows WPF application (.NET 8, self-contained).
- QEMU system emulation in a separate window.
- WHPX hardware virtualization.
- Persistent 24 GB QCOW2 Android disk.
- Direct kernel/initrd boot; no interactive Android OS installation wizard.
- Automatic QEMU installation through WinGet when it is not already present.
- Automatic Android runtime download and SHA-256 verification.
- APK transfer through a read-only virtual USB/FAT volume backed by a Windows folder.
- Optional ADB-over-TCP APK installation when the guest image has ADB enabled and the user supplies adb.exe.

## Target PC settings

Default settings are 2048 MB RAM and 2 virtual CPU cores, with VirtIO video. This leaves memory for Windows on an 8 GB machine. If Windows becomes sluggish, reduce Android RAM to 1536 MB.

Ensure AMD SVM is enabled in BIOS/UEFI and Windows Hypervisor Platform is enabled in Windows Features. KEMTIZ includes an elevated action to enable WHPX; Windows must be restarted afterward. The CPU virtualization feature alone is not enough if SVM is disabled in firmware.

## Copy APK files into Android

1. Shut down the Android guest.
2. In KEMTIZ, open **Настройки** → **Открыть общую папку APK**.
3. Copy APK files into `%LOCALAPPDATA%\\KemtizEmulator\\Shared`. Use simple Latin filenames.
4. Start Android again. KEMTIZ exposes that folder to the guest as a read-only virtual USB/FAT drive.
5. In Android's Files app, browse the USB storage, select the APK and confirm installation. Android may ask permission to install unknown apps.

QEMU snapshots the virtual FAT directory when the VM starts, so copy new files while Android is stopped and then start the VM again.

## Optional ADB

The APK page also has ADB controls. To use them, install Android Platform Tools separately, select its `adb.exe`, and enable network ADB in the guest if the Bliss build exposes that setting. The app forwards host TCP port 5555 to guest TCP port 5555. ADB is optional; the virtual USB/FAT folder is the default transfer method.

## Components and source notes

- **QEMU** is an independent open-source machine emulator. Windows QEMU binaries are provided by the QEMU project and its Windows build maintainer. KEMTIZ installs QEMU through the WinGet package `SoftwareFreedomConservancy.QEMU` when needed. QEMU's Windows build is experimental; see https://www.qemu.org/download/ and https://qemu.weilnetz.de/w64/.
- **Bliss OS** is an independent Android-on-PC project. The currently available public x86 ISO is an archived FOSS build from 2024. The project states that new public images are paused and older SourceForge builds are frozen archives without current updates/support. See https://blissos.org/ and https://sourceforge.net/projects/blissos-x86/files/Official/.
- KEMTIZ is not affiliated with QEMU or Bliss OS. Their trademarks and software remain the property of their respective owners.

## Current scope

KEMTIZ now automates dependency setup, Android runtime provisioning and first boot. It is not a reimplementation of BlueStacks and does not currently include proprietary ARM translation, Google Play certification, advanced 3D GPU passthrough, per-game key mapping, multi-instance support or guaranteed anti-cheat compatibility. Some apps and games built only for ARM may not work in an x86-64 Android guest.

## Data locations

- Settings and guest files: `%LOCALAPPDATA%\\KemtizEmulator`
- Android disk: `devices\\Kemtiz-Android.qcow2`
- Android kernel: `devices\\kernel`
- Android initrd: `devices\\initrd.img`
- APK transfer folder: `Shared`

