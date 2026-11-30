# KEMTIZ Emulator

Windows x64 desktop launcher for a persistent Android virtual machine.

## What this build contains

- Native Windows WPF application (.NET 8, self-contained).
- QEMU launcher in a separate window.
- WHPX hardware-virtualization backend.
- Persistent 32 GB QCOW2 virtual disk.
- First-boot flow for Bliss OS x86-64.
- APK transfer through a read-only virtual USB/FAT volume backed by a Windows folder.
- Optional ADB-over-TCP APK installation when the guest image has ADB enabled and the user supplies adb.exe.
- SHA-512 verification of the QEMU installer and SHA-256 verification of the Android ISO.

## Build and install

The GitHub Actions workflow `.github/workflows/build-windows.yml` publishes a Windows x64 self-contained application and packages it with Inno Setup. The resulting installer artifact is named `KEMTIZ-Emulator-Setup-x64`.

Install the generated `Kemtiz-Emulator-Setup-x64.exe` on Windows 11 x64. The app itself is installed per-user in LocalAppData.

## First launch

1. Start KEMTIZ Emulator and click **Подготовить Android**.
2. If QEMU is not installed, KEMTIZ downloads the Windows installer and verifies its SHA-512 before opening it. Complete the QEMU installer normally, then press **Подготовить Android** again.
3. KEMTIZ downloads the Bliss OS ISO from the project's official SourceForge archive and verifies SHA-256. The ISO is about 2 GB.
4. KEMTIZ creates a sparse 32 GB QCOW2 virtual disk under `%LOCALAPPDATA%\\KemtizEmulator\\devices`.
5. Open **Моё Android** → **Установить Android**. In the Bliss boot menu choose the hard-disk installation option, select the QEMU virtual disk (about 32 GB, normally `/dev/vda`), create an ext4 partition and install the bootloader if prompted.
6. When the installer finishes, shut down the guest. Press **Я завершил установку**, then **Запустить телефон**. Future starts boot from the virtual disk and do not need the ISO.

**Important:** only select the virtual 32 GB QEMU disk inside the Bliss installer. Do not select or format any physical Windows drive.

## Copy APK files into Android

1. Shut down the Android guest.
2. In KEMTIZ, open **Настройки** → **Открыть общую папку APK** (or the APK page button).
3. Copy APK files into the Windows folder `%LOCALAPPDATA%\\KemtizEmulator\\Shared`. Use simple Latin filenames.
4. Start Android again. KEMTIZ exposes that folder to the guest as a read-only virtual USB/FAT drive.
5. In Bliss OS open the Files app, browse the USB storage, select the APK and confirm installation. Android may ask permission to install unknown apps.

QEMU snapshots the virtual FAT directory when the VM starts, so copy new files while Android is stopped and then start the VM again. Do not edit the host folder while the guest is using it.

## Optional ADB

The APK page also has ADB controls. To use them, install Android Platform Tools separately, select its `adb.exe`, and enable network ADB in the guest if the Bliss build exposes that setting. The app forwards host TCP port 5555 to guest TCP port 5555. ADB is optional; the virtual USB/FAT folder is the default transfer method.

## Performance profile for the target PC

Default settings are 2048 MB RAM and 2 virtual CPU cores, with VirtIO video. This leaves memory for Windows on an 8 GB machine. If Windows becomes sluggish, reduce Android RAM to 1536 MB. Ensure AMD SVM is enabled in BIOS/UEFI and enable **Windows Hypervisor Platform** in Windows Features. KEMTIZ has an elevated button to enable WHPX and then Windows must be restarted.

The processor's virtualization support alone is not enough: SVM must be enabled in firmware, and WHPX must be available to QEMU. QEMU's WHPX backend is documented by the QEMU project: https://www.qemu.org/docs/master/system/whpx.html

## Components and source notes

- **QEMU** is an independent open-source machine emulator. Windows binaries are linked from the QEMU download page, which points Windows users to Stefan Weil's builds. Those builds are experimental and their signing certificate may be expired; KEMTIZ verifies the published SHA-512 before launching the installer. QEMU download page: https://www.qemu.org/download/ and Windows builds: https://qemu.weilnetz.de/w64/
- **Bliss OS** is an independent Android-on-PC project. This KEMTIZ build uses the public FOSS Bliss-Surface 14.10.3 x86-64 image archived on SourceForge (published 2024-10-13). Bliss OS currently states that it has no new official public ISO and that archived builds are frozen snapshots without official updates/support. Archive status: https://blissos.org/download.html
- KEMTIZ is not affiliated with QEMU or Bliss OS and does not redistribute their installers or ISO inside the Windows setup package. The app downloads these components directly from their publishers/mirrors at first use.

## Current scope

This is a QEMU/Bliss-based emulator frontend, not a reimplementation of BlueStacks. It provides a real Android guest, a separate device window, persistent storage, USB-folder APK transfer and optional ADB. It does not currently include proprietary ARM translation, Google Play certification, advanced 3D GPU passthrough, per-game key mapping, multi-instance support or guaranteed anti-cheat compatibility. APKs built only for ARM may not work in an x86-64 guest.

## Data locations

- Settings and guest files: `%LOCALAPPDATA%\\KemtizEmulator`
- Android disk: `devices\\Kemtiz-Android.qcow2`
- Downloaded Bliss ISO: `images\\BlissOS-14.10.3-x86_64.iso`
- APK transfer folder: `Shared`

