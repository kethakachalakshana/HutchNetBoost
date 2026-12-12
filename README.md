# ⚡ HutchNetBoost v2.0 PRO

Cross-platform **4G/LTE Keep-Alive & Auto-Kick** utility suite (Android & Windows) built to prevent cellular idle-throttling and streaming lag on Sri Lankan mobile networks (optimized for Hutch `oneapp.hutch.lk`, with support for Mobitel, Dialog, Airtel, and Custom endpoints).

---

## 📁 Repository Structure

```text
HutchNetBoost/
├── android/                # Native Android App (Kotlin, Foreground Service, Coroutines, QS Tile)
├── windows/                # Windows System Tray App (C# WinForms, PowerShell, Silent VBS)
├── screenshots/            # App UI screenshots
└── .github/workflows/      # GitHub Actions CI/CD workflow for automated Release APK builds
```

## 🚀 Key Engineering Features

* **Parallel Dual-Probe Engine + Hard Watchdog (5.8s):** Runs target and internet latency probes concurrently with strict socket cancellation so stalled DNS lookups never freeze background loops.
* **Pre-Emptive Anti-Lag Kick (>600ms):** Triggers parallel micro-bursts before full packet drops occur.
* **Wi-Fi Low-Latency Lock & Auto-Recovery (Android):** Uses `WifiManager.WifiLock`, `WakeLock`, and `ConnectivityManager.NetworkCallback` to prevent background throttling during video playback.
* **Native System Tray Experience (Windows):** Runs silently with zero CMD window, live color-coded tray status icon, DNS cache flush, and 1-click Router Admin Gateway shortcut.
* **Automated CI/CD:** GitHub Actions compiles, shrinks (R8), signs, and packages the Android Release APK directly from `android/`.

## 📦 Downloads

Get the latest pre-built **Android APK** and **Windows Tray App** from the [Releases](../../releases) section.
