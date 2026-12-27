# ⚡ HutchNetBoost v2.1 PRO

Cross-platform **Hutch 4G/LTE Keep-Alive, Anti-Lag & Floating Kick Bubble** suite for **Android (Kotlin)** and **Windows (C# / PowerShell)** — engineered to eliminate cellular idle-throttling and video/gaming lag on Hutch 4G networks.

---

## 📁 Repository Structure

```text
HutchNetBoost/
├── android/                # Native Android App (Kotlin, Foreground Service, Floating Overlay, Sparkline)
├── windows/                # Windows System Tray & Floating Bubble App (C# WinForms, PowerShell, Silent VBS)
├── screenshots/            # App UI screenshots
└── .github/workflows/      # GitHub Actions CI/CD pipeline for automated R8-optimized Release APKs
```

## 🚀 What's New in v2.1 PRO

* **Customizable Floating Kick Bubble (Android & Windows):** Draggable on-screen glowing orb that stays above YouTube, Reels, and games for 1-tap instant bursts — while keeping the Notification `⚡ KICK NOW` button intact.
  * **Live Size & Opacity Sliders** with real-time preview.
  * **Auto-Snap to Screen Edge** & **Auto-Dim Stealth Mode** (fades gently after 4s idle during videos).
  * **Live Ping Readout (`ms`) & Color-Coded Status Ring** right inside the floating orb.
  * **Position Lock** (anti-accidental drag for gaming) + **Multi-Gesture Controls** (Tap = Kick, Double-Tap = Open App, Hold/Right-Click = Lock/Unlock).
* **Streamlined Hutch-First Dashboard:** Clean, distraction-free UI with a collapsible **Live Telemetry Log** drawer (`>_ Live Telemetry Log`) so logs stay tucked away until needed.
* **Live Latency Waveform Sparkline:** Custom Canvas / GDI+ real-time ping graph tracking peak and minimum latency.
* **Gaming Turbo Mode (`3s`):** Ultra-responsive 3-second pulse option alongside `5s`, `10s`, and `20s`.
* **Core Anti-Lag Engine:** Parallel dual-probe with 5.8s Hard Watchdog, Pre-Emptive Anti-Lag Kick (>600ms), Wi-Fi Low-Latency Lock, Network Switch Listener, DNS Flush, and 1-Click Router Gateway UI.

## 📦 Downloads

Get the latest pre-built **Android APK** (`HutchNetBoost-v2.1.apk`) and **Windows Tray App** (`HutchNetBoost_PC_v2.1.zip`) from the [Releases](../../releases) page.
