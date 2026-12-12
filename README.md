# HutchNetBoost

Neon Hutch-themed Android Keep-Alive & Auto-Kick app designed to keep 4G/LTE mobile data and router connections active without dropping to idle.

## Features
- **One-Tap Boost (Foreground Service):** Runs smoothly in the background with screen off and live status notification.
- **Network Mode Selector:** Hutch (`oneapp.hutch.lk`), Mobitel, Dialog, Airtel, and Custom URL.
- **Smart Auto-Kick Engine:** Detects FAST / SLOW / DROP states and triggers a 3-second wake-up burst on drops.
- **Interval Control:** Selectable 5s, 10s, 15s, or 25s intervals.
- **Smart Auto-Pause:** Automatically pauses when offline (no Wi-Fi or Mobile Data) to save battery.
- **Live Neon Dashboard & Terminal Log:** Real-time ping (ms), OK/Drop counters, uptime timer, and color-coded logs.

## Build APK on GitHub
1. Upload all files in this folder to a GitHub repository.
2. Go to the **Actions** tab and wait ~3 minutes for `Build HutchNetBoost APK` to finish.
3. Click the completed run and download **HutchNetBoost-APK** from Artifacts.
