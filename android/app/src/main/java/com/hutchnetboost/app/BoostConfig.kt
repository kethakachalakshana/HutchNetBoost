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
    val networkSummary: String = "CHECKING...",
    val pingHistory: List<Int> = emptyList(),
    val logs: List<LogEntry> = emptyList()
)

object BoostState {
    private val _uiState = MutableStateFlow(BoostUiState())
    val uiState: StateFlow<BoostUiState> = _uiState.asStateFlow()

    fun update(transform: (BoostUiState) -> BoostUiState) {
        _uiState.update(transform)
    }

    fun recordPing(pingMs: Int) {
        _uiState.update { current ->
            val updated = (current.pingHistory + pingMs.coerceAtLeast(0)).takeLast(28)
            current.copy(pingHistory = updated)
        }
    }

    fun addLog(entry: LogEntry) {
        _uiState.update { current ->
            current.copy(logs = (listOf(entry) + current.logs).take(120))
        }
    }

    fun clearLogs() {
        _uiState.update { it.copy(logs = emptyList()) }
    }

    fun resetSession(netSummary: String) {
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
                networkSummary = netSummary,
                pingHistory = emptyList()
            )
        }
    }

    fun markStopped() {
        _uiState.update { it.copy(isRunning = false, status = EngineStatus.STOPPED) }
    }
}

object BoostPrefs {
    const val TARGET_URL = "https://oneapp.hutch.lk"

    private const val PREF_NAME = "hutchnetboost_prefs_v2"
    private const val KEY_INTERVAL = "interval_sec"
    private const val KEY_AUTO_PAUSE = "auto_pause"
    private const val KEY_PREEMPTIVE = "preemptive_kick"
    private const val KEY_AUTO_BOOT = "auto_boot"

    // Floating Kick Bubble prefs (v2.1 PRO)
    private const val KEY_FLOAT_ENABLED = "float_enabled"
    private const val KEY_FLOAT_SIZE_DP = "float_size_dp"
    private const val KEY_FLOAT_OPACITY = "float_opacity"
    private const val KEY_FLOAT_SHOW_PING = "float_show_ping"
    private const val KEY_FLOAT_SNAP_EDGE = "float_snap_edge"
    private const val KEY_FLOAT_AUTO_DIM = "float_auto_dim"
    private const val KEY_FLOAT_LOCKED = "float_locked"
    private const val KEY_FLOAT_HAPTIC = "float_haptic"
    private const val KEY_FLOAT_POS_X = "float_pos_x"
    private const val KEY_FLOAT_POS_Y = "float_pos_y"

    private fun prefs(context: Context) =
        context.getSharedPreferences(PREF_NAME, Context.MODE_PRIVATE)

    fun getIntervalSeconds(context: Context): Int =
        prefs(context).getInt(KEY_INTERVAL, 10).coerceIn(3, 30)

    fun setIntervalSeconds(context: Context, seconds: Int) {
        prefs(context).edit().putInt(KEY_INTERVAL, seconds.coerceIn(3, 30)).apply()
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

    // Floating Bubble getters/setters
    fun isFloatingEnabled(context: Context): Boolean =
        prefs(context).getBoolean(KEY_FLOAT_ENABLED, false)

    fun setFloatingEnabled(context: Context, enabled: Boolean) {
        prefs(context).edit().putBoolean(KEY_FLOAT_ENABLED, enabled).apply()
    }

    fun getFloatingSizeDp(context: Context): Int =
        prefs(context).getInt(KEY_FLOAT_SIZE_DP, 54).coerceIn(38, 76)

    fun setFloatingSizeDp(context: Context, sizeDp: Int) {
        prefs(context).edit().putInt(KEY_FLOAT_SIZE_DP, sizeDp.coerceIn(38, 76)).apply()
    }

    fun getFloatingOpacity(context: Context): Int =
        prefs(context).getInt(KEY_FLOAT_OPACITY, 85).coerceIn(20, 100)

    fun setFloatingOpacity(context: Context, percent: Int) {
        prefs(context).edit().putInt(KEY_FLOAT_OPACITY, percent.coerceIn(20, 100)).apply()
    }

    fun isFloatingShowPing(context: Context): Boolean =
        prefs(context).getBoolean(KEY_FLOAT_SHOW_PING, true)

    fun setFloatingShowPing(context: Context, enabled: Boolean) {
        prefs(context).edit().putBoolean(KEY_FLOAT_SHOW_PING, enabled).apply()
    }

    fun isFloatingSnapEdge(context: Context): Boolean =
        prefs(context).getBoolean(KEY_FLOAT_SNAP_EDGE, true)

    fun setFloatingSnapEdge(context: Context, enabled: Boolean) {
        prefs(context).edit().putBoolean(KEY_FLOAT_SNAP_EDGE, enabled).apply()
    }

    fun isFloatingAutoDim(context: Context): Boolean =
        prefs(context).getBoolean(KEY_FLOAT_AUTO_DIM, true)

    fun setFloatingAutoDim(context: Context, enabled: Boolean) {
        prefs(context).edit().putBoolean(KEY_FLOAT_AUTO_DIM, enabled).apply()
    }

    fun isFloatingLocked(context: Context): Boolean =
        prefs(context).getBoolean(KEY_FLOAT_LOCKED, false)

    fun setFloatingLocked(context: Context, locked: Boolean) {
        prefs(context).edit().putBoolean(KEY_FLOAT_LOCKED, locked).apply()
    }

    fun isHapticEnabled(context: Context): Boolean =
        prefs(context).getBoolean(KEY_FLOAT_HAPTIC, true)

    fun setHapticEnabled(context: Context, enabled: Boolean) {
        prefs(context).edit().putBoolean(KEY_FLOAT_HAPTIC, enabled).apply()
    }

    fun getFloatingPosX(context: Context): Int =
        prefs(context).getInt(KEY_FLOAT_POS_X, -1)

    fun getFloatingPosY(context: Context): Int =
        prefs(context).getInt(KEY_FLOAT_POS_Y, -1)

    fun setFloatingPos(context: Context, x: Int, y: Int) {
        prefs(context).edit().putInt(KEY_FLOAT_POS_X, x).putInt(KEY_FLOAT_POS_Y, y).apply()
    }

    fun resetFloatingPos(context: Context) {
        prefs(context).edit().remove(KEY_FLOAT_POS_X).remove(KEY_FLOAT_POS_Y).apply()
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
