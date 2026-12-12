package com.hutchnetboost.app

import android.content.Context
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.os.Build
import android.telephony.TelephonyManager
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update

enum class NetworkPreset(val id: String, val label: String, val defaultUrl: String) {
    HUTCH("hutch", "Hutch", "https://oneapp.hutch.lk"),
    MOBITEL("mobitel", "Mobitel", "https://selfcare.mobitel.lk"),
    DIALOG("dialog", "Dialog", "https://www.dialog.lk"),
    AIRTEL("airtel", "Airtel", "https://www.airtel.lk"),
    CUSTOM("custom", "Custom", "https://oneapp.hutch.lk");

    companion object {
        fun fromId(id: String?): NetworkPreset =
            values().firstOrNull { it.id == id } ?: HUTCH
    }
}

enum class EngineStatus {
    STOPPED, CONNECTING, FAST, SLOW, KICK, DROP, PAUSED
}

data class LogEntry(
    val timestamp: String,
    val status: EngineStatus,
    val message: String
)

data class BoostUiState(
    val isRunning: Boolean = false,
    val status: EngineStatus = EngineStatus.STOPPED,
    val lastPingMs: Int = 0,
    val avgPingMs: Int = 0,
    val okCount: Int = 0,
    val kickCount: Int = 0,
    val dropCount: Int = 0,
    val uptimeSeconds: Long = 0L,
    val activeTargetName: String = "Hutch",
    val networkSummary: String = "CHECKING...",
    val logs: List<LogEntry> = emptyList()
)

object BoostState {
    private val _uiState = MutableStateFlow(BoostUiState())
    val uiState: StateFlow<BoostUiState> = _uiState.asStateFlow()

    fun update(transform: (BoostUiState) -> BoostUiState) {
        _uiState.update(transform)
    }

    fun addLog(entry: LogEntry) {
        _uiState.update { current ->
            current.copy(logs = (listOf(entry) + current.logs).take(120))
        }
    }

    fun clearLogs() {
        _uiState.update { it.copy(logs = emptyList()) }
    }

    fun resetSession(targetName: String, netSummary: String) {
        _uiState.update { current ->
            current.copy(
                isRunning = true,
                status = EngineStatus.CONNECTING,
                lastPingMs = 0,
                avgPingMs = 0,
                okCount = 0,
                kickCount = 0,
                dropCount = 0,
                uptimeSeconds = 0L,
                activeTargetName = targetName,
                networkSummary = netSummary
            )
        }
    }

    fun markStopped() {
        _uiState.update { it.copy(isRunning = false, status = EngineStatus.STOPPED) }
    }
}

object BoostPrefs {
    private const val PREF_NAME = "hutchnetboost_prefs_v2"
    private const val KEY_PRESET = "preset_id"
    private const val KEY_CUSTOM_URL = "custom_url"
    private const val KEY_INTERVAL = "interval_sec"
    private const val KEY_AUTO_PAUSE = "auto_pause"
    private const val KEY_PREEMPTIVE = "preemptive_kick"
    private const val KEY_AUTO_BOOT = "auto_boot"

    private fun prefs(context: Context) =
        context.getSharedPreferences(PREF_NAME, Context.MODE_PRIVATE)

    fun getPreset(context: Context): NetworkPreset =
        NetworkPreset.fromId(prefs(context).getString(KEY_PRESET, NetworkPreset.HUTCH.id))

    fun setPreset(context: Context, preset: NetworkPreset) {
        prefs(context).edit().putString(KEY_PRESET, preset.id).apply()
    }

    fun getCustomUrl(context: Context): String =
        prefs(context).getString(KEY_CUSTOM_URL, "https://oneapp.hutch.lk") ?: "https://oneapp.hutch.lk"

    fun setCustomUrl(context: Context, url: String) {
        prefs(context).edit().putString(KEY_CUSTOM_URL, url.trim()).apply()
    }

    fun getIntervalSeconds(context: Context): Int =
        prefs(context).getInt(KEY_INTERVAL, 10).coerceIn(5, 30)

    fun setIntervalSeconds(context: Context, seconds: Int) {
        prefs(context).edit().putInt(KEY_INTERVAL, seconds.coerceIn(5, 30)).apply()
    }

    fun isAutoPauseEnabled(context: Context): Boolean =
        prefs(context).getBoolean(KEY_AUTO_PAUSE, true)

    fun setAutoPauseEnabled(context: Context, enabled: Boolean) {
        prefs(context).edit().putBoolean(KEY_AUTO_PAUSE, enabled).apply()
    }

    fun isPreEmptiveEnabled(context: Context): Boolean =
        prefs(context).getBoolean(KEY_PREEMPTIVE, true)

    fun setPreEmptiveEnabled(context: Context, enabled: Boolean) {
        prefs(context).edit().putBoolean(KEY_PREEMPTIVE, enabled).apply()
    }

    fun isAutoBootEnabled(context: Context): Boolean =
        prefs(context).getBoolean(KEY_AUTO_BOOT, false)

    fun setAutoBootEnabled(context: Context, enabled: Boolean) {
        prefs(context).edit().putBoolean(KEY_AUTO_BOOT, enabled).apply()
    }

    fun getEffectiveTargetUrl(context: Context): String {
        val preset = getPreset(context)
        if (preset == NetworkPreset.CUSTOM) {
            val raw = getCustomUrl(context).trim()
            if (raw.isEmpty()) return NetworkPreset.HUTCH.defaultUrl
            return if (raw.startsWith("http://") || raw.startsWith("https://")) raw else "https://$raw"
        }
        return preset.defaultUrl
    }
}

object NetworkInspector {
    fun getSummary(context: Context): String {
        return try {
            val cm = context.getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager
            val network = cm.activeNetwork ?: return "OFFLINE"
            val caps = cm.getNetworkCapabilities(network) ?: return "OFFLINE"

            when {
                caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) -> {
                    val sig = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                        val dbm = caps.signalStrength
                        if (dbm != NetworkCapabilities.SIGNAL_STRENGTH_UNSPECIFIED && dbm < 0) " • ${dbm} dBm" else ""
                    } else ""
                    "WI-FI ROUTER$sig"
                }
                caps.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR) -> {
                    val tm = context.getSystemService(Context.TELEPHONY_SERVICE) as TelephonyManager
                    val bars = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) {
                        try {
                            val lvl = tm.signalStrength?.level ?: -1
                            if (lvl in 0..4) " • ${lvl}/4 BARS" else ""
                        } catch (_: Exception) { "" }
                    } else ""
                    "MOBILE DATA$bars"
                }
                caps.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET) -> "ETHERNET"
                else -> "CONNECTED"
            }
        } catch (_: Exception) {
            "ACTIVE"
        }
    }
}
