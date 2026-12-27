package com.hutchnetboost.app

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.content.res.Configuration
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.wifi.WifiManager
import android.os.Build
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.os.PowerManager
import android.service.quicksettings.TileService
import android.widget.Toast
import androidx.core.app.NotificationCompat
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.async
import kotlinx.coroutines.cancel
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import java.net.HttpURLConnection
import java.net.URL
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.concurrent.atomic.AtomicReference

class BoostService : Service() {

    companion object {
        const val ACTION_START = "com.hutchnetboost.app.ACTION_START"
        const val ACTION_STOP = "com.hutchnetboost.app.ACTION_STOP"
        const val ACTION_KICK_NOW = "com.hutchnetboost.app.ACTION_KICK_NOW"
        const val ACTION_UPDATE_OVERLAY = "com.hutchnetboost.app.ACTION_UPDATE_OVERLAY"
        const val ACTION_RESET_OVERLAY_POS = "com.hutchnetboost.app.ACTION_RESET_OVERLAY_POS"

        private const val CHANNEL_ID = "hutchnetboost_channel_v2"
        private const val NOTIFICATION_ID = 2001
        private const val NET_CHECK_URL = "https://clients3.google.com/generate_204"
        private const val FALLBACK_KICK_URL = "https://1.1.1.1"
        private const val WATCHDOG_TIMEOUT_MS = 5800L
        private const val PREEMPTIVE_PING_MS = 600
    }

    private val serviceScope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val mainHandler = Handler(Looper.getMainLooper())
    private var engineJob: Job? = null
    private var uptimeJob: Job? = null
    private var wakeLock: PowerManager.WakeLock? = null
    private var wifiLock: WifiManager.WifiLock? = null
    private var networkCallback: ConnectivityManager.NetworkCallback? = null
    private var floatingOverlay: FloatingOverlayController? = null
    private val wakeChannel = Channel<String>(Channel.CONFLATED)

    private var okCount = 0
    private var kickCount = 0
    private var dropCount = 0
    private var totalNetMs = 0L
    private var lastLockRenewMs = 0L
    private val timeFormat = SimpleDateFormat("HH:mm:ss", Locale.US)

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onCreate() {
        super.onCreate()
        createNotificationChannel()
        floatingOverlay = FloatingOverlayController(
            context = this,
            onKickTap = {
                wakeChannel.trySend("MANUAL_KICK")
            },
            onDoubleTapOpenApp = {
                try {
                    val launch = Intent(this, MainActivity::class.java).apply {
                        flags = Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_SINGLE_TOP
                    }
                    startActivity(launch)
                } catch (_: Exception) {}
            },
            onToggleLock = { locked ->
                mainHandler.post {
                    val msg = if (locked) "Bubble position locked" else "Bubble unlocked (drag to move)"
                    Toast.makeText(applicationContext, msg, Toast.LENGTH_SHORT).show()
                }
            }
        )
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        return when (intent?.action) {
            ACTION_STOP -> {
                stopEngine()
                START_NOT_STICKY
            }
            ACTION_UPDATE_OVERLAY -> {
                if (engineJob?.isActive == true) {
                    floatingOverlay?.showOrUpdate()
                }
                START_STICKY
            }
            ACTION_RESET_OVERLAY_POS -> {
                if (engineJob?.isActive == true) {
                    floatingOverlay?.resetPositionToDefault()
                }
                START_STICKY
            }
            ACTION_KICK_NOW -> {
                if (engineJob?.isActive == true) {
                    wakeChannel.trySend("MANUAL_KICK")
                } else {
                    startEngine()
                    wakeChannel.trySend("MANUAL_KICK")
                }
                START_STICKY
            }
            else -> {
                startEngine()
                START_STICKY
            }
        }
    }

    override fun onConfigurationChanged(newConfig: Configuration) {
        super.onConfigurationChanged(newConfig)
        floatingOverlay?.onConfigurationChanged()
    }

    private fun startEngine() {
        if (engineJob?.isActive == true) {
            floatingOverlay?.showOrUpdate()
            return
        }
        okCount = 0
        kickCount = 0
        dropCount = 0
        totalNetMs = 0L

        val netSummary = NetworkInspector.getSummary(this)
        BoostState.resetSession(netSummary)
        BoostState.addLog(
            LogEntry(now(), EngineStatus.CONNECTING, "v2.1 Engine ON | Hutch 4G Keep-Alive + WifiLock")
        )

        acquireLocks()
        registerNetworkMonitor()

        val initialNotification = buildNotification("Starting Hutch 4G boost...")
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            startForeground(NOTIFICATION_ID, initialNotification, ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC)
        } else {
            startForeground(NOTIFICATION_ID, initialNotification)
        }
        floatingOverlay?.showOrUpdate()
        floatingOverlay?.updateTelemetry(EngineStatus.CONNECTING, 0)
        requestTileSync()

        uptimeJob?.cancel()
        uptimeJob = serviceScope.launch {
            while (isActive) {
                delay(1000L)
                val netNow = NetworkInspector.getSummary(this@BoostService)
                BoostState.update { it.copy(uptimeSeconds = it.uptimeSeconds + 1L, networkSummary = netNow) }
            }
        }

        engineJob?.cancel()
        engineJob = serviceScope.launch {
            var wasPaused = false
            val targetUrl = BoostPrefs.TARGET_URL

            while (isActive) {
                renewLocksIfNeeded()

                val intervalSec = BoostPrefs.getIntervalSeconds(this@BoostService)
                val autoPause = BoostPrefs.isAutoPauseEnabled(this@BoostService)
                val preEmptive = BoostPrefs.isPreEmptiveEnabled(this@BoostService)

                if (autoPause && !isNetworkConnected()) {
                    if (!wasPaused) {
                        wasPaused = true
                        BoostState.update {
                            it.copy(
                                status = EngineStatus.PAUSED,
                                networkSummary = "OFFLINE"
                            )
                        }
                        BoostState.addLog(LogEntry(now(), EngineStatus.PAUSED, "PAUSED | Waiting for Wi-Fi or Mobile Data"))
                        updateNotification("PAUSED • Waiting for network...")
                        floatingOverlay?.updateTelemetry(EngineStatus.PAUSED, 0)
                        requestTileSync()
                    }
                    withTimeoutOrNull(5000L) { wakeChannel.receive() }
                    continue
                }

                if (wasPaused) {
                    wasPaused = false
                    BoostState.addLog(LogEntry(now(), EngineStatus.CONNECTING, "Network restored -> Instant Wake-Up Burst"))
                    fireParallelBurst(targetUrl, true)
                }

                val probePair = withTimeoutOrNull(WATCHDOG_TIMEOUT_MS) {
                    coroutineScope {
                        val targetDeferred = async { probeUrlWithCancel(targetUrl, 4500) }
                        val netDeferred = async { probeUrlWithCancel(NET_CHECK_URL, 3800) }
                        Pair(targetDeferred.await(), netDeferred.await())
                    }
                } ?: Pair(ProbeResult(0, WATCHDOG_TIMEOUT_MS), ProbeResult(0, WATCHDOG_TIMEOUT_MS))

                val targetRes = probePair.first
                val netRes = probePair.second
                val targetSecStr = String.format(Locale.US, "%.2f", targetRes.elapsedMs / 1000.0)
                val netMs = netRes.elapsedMs.toInt()
                val sleepSec: Int

                if (targetRes.code == 0 && netRes.code == 0) {
                    dropCount++
                    kickCount++
                    sleepSec = minOf(3, intervalSec)
                    BoostState.recordPing(0)
                    BoostState.update {
                        it.copy(
                            status = EngineStatus.DROP,
                            lastPingMs = 0,
                            kickCount = kickCount,
                            dropCount = dropCount
                        )
                    }
                    BoostState.addLog(
                        LogEntry(now(), EngineStatus.DROP, "DROP | Hutch: 000 (${targetSecStr}s) | Parallel Wake-Up Burst!")
                    )
                    updateNotification("DROP • Auto-Kick Burst! | OK: $okCount | Kicks: $kickCount")
                    floatingOverlay?.updateTelemetry(EngineStatus.DROP, 0, true)
                    requestTileSync()
                    fireParallelBurst(targetUrl, true)
                } else {
                    okCount++
                    val effectivePing = if (netRes.code != 0) netMs else targetRes.elapsedMs.toInt()
                    totalNetMs += effectivePing
                    val avgMs = (totalNetMs / okCount).toInt()
                    BoostState.recordPing(effectivePing)

                    val needsPreEmptive = preEmptive && (
                        targetRes.code == 0 ||
                        netRes.code == 0 ||
                        effectivePing > PREEMPTIVE_PING_MS ||
                        targetRes.elapsedMs > 1800L
                    )

                    if (needsPreEmptive) {
                        kickCount++
                        sleepSec = minOf(4, intervalSec)
                        BoostState.update {
                            it.copy(
                                status = EngineStatus.KICK,
                                lastPingMs = effectivePing,
                                avgPingMs = avgMs,
                                okCount = okCount,
                                kickCount = kickCount,
                                dropCount = dropCount
                            )
                        }
                        BoostState.addLog(
                            LogEntry(now(), EngineStatus.KICK, "KICK | Ping ${effectivePing}ms (${targetSecStr}s) -> Anti-Lag Burst! Next ${sleepSec}s")
                        )
                        updateNotification("ANTI-LAG KICK • ${effectivePing}ms | OK: $okCount | Kicks: $kickCount")
                        floatingOverlay?.updateTelemetry(EngineStatus.KICK, effectivePing, true)
                        fireParallelBurst(targetUrl, false)
                    } else if (effectivePing > 350) {
                        sleepSec = minOf(6, intervalSec)
                        BoostState.update {
                            it.copy(
                                status = EngineStatus.SLOW,
                                lastPingMs = effectivePing,
                                avgPingMs = avgMs,
                                okCount = okCount,
                                kickCount = kickCount,
                                dropCount = dropCount
                            )
                        }
                        BoostState.addLog(
                            LogEntry(now(), EngineStatus.SLOW, "SLOW | Hutch: ${targetRes.code} (${targetSecStr}s) | Net: ${effectivePing}ms | ${sleepSec}s")
                        )
                        updateNotification("SLOW • ${effectivePing}ms | OK: $okCount | Kicks: $kickCount")
                        floatingOverlay?.updateTelemetry(EngineStatus.SLOW, effectivePing)
                    } else {
                        sleepSec = intervalSec
                        BoostState.update {
                            it.copy(
                                status = EngineStatus.FAST,
                                lastPingMs = effectivePing,
                                avgPingMs = avgMs,
                                okCount = okCount,
                                kickCount = kickCount,
                                dropCount = dropCount
                            )
                        }
                        BoostState.addLog(
                            LogEntry(now(), EngineStatus.FAST, "FAST | Hutch: ${targetRes.code} (${targetSecStr}s) | Net: ${effectivePing}ms | ${sleepSec}s")
                        )
                        updateNotification("ACTIVE • ${effectivePing}ms | OK: $okCount | Kicks: $kickCount")
                        floatingOverlay?.updateTelemetry(EngineStatus.FAST, effectivePing)
                    }
                    requestTileSync()
                }

                val wakeSignal = withTimeoutOrNull(sleepSec * 1000L) { wakeChannel.receive() }
                if (wakeSignal == "MANUAL_KICK") {
                    kickCount++
                    BoostState.update { it.copy(status = EngineStatus.KICK, kickCount = kickCount) }
                    BoostState.addLog(LogEntry(now(), EngineStatus.KICK, "⚡ MANUAL KICK -> Firing 2x Parallel Burst!"))
                    updateNotification("⚡ MANUAL KICK BURST! | OK: $okCount | Kicks: $kickCount")
                    floatingOverlay?.updateTelemetry(EngineStatus.KICK, BoostState.uiState.value.lastPingMs, true)
                    fireParallelBurst(targetUrl, true)
                } else if (wakeSignal == "NET_SWITCH") {
                    BoostState.addLog(LogEntry(now(), EngineStatus.CONNECTING, "Network switch detected -> Instant re-sync"))
                    fireParallelBurst(targetUrl, false)
                }
            }
        }
    }

    private suspend fun fireParallelBurst(targetUrl: String, includeCloudflare: Boolean) {
        withTimeoutOrNull(3500L) {
            coroutineScope {
                launch { probeUrlWithCancel(targetUrl, 2800) }
                launch { probeUrlWithCancel(targetUrl, 2800) }
                if (includeCloudflare) {
                    launch { probeUrlWithCancel(FALLBACK_KICK_URL, 2500) }
                }
            }
        }
    }

    private fun stopEngine() {
        engineJob?.cancel()
        uptimeJob?.cancel()
        engineJob = null
        uptimeJob = null
        floatingOverlay?.hide()
        unregisterNetworkMonitor()
        releaseLocks()
        BoostState.addLog(LogEntry(now(), EngineStatus.STOPPED, "Boost stopped by user."))
        BoostState.markStopped()
        requestTileSync()
        stopForeground(STOP_FOREGROUND_REMOVE)
        stopSelf()
    }

    private data class ProbeResult(val code: Int, val elapsedMs: Long)

    private suspend fun probeUrlWithCancel(urlString: String, timeoutMs: Int): ProbeResult {
        val connRef = AtomicReference<HttpURLConnection?>(null)
        return try {
            withContext(Dispatchers.IO) {
                val start = System.currentTimeMillis()
                var conn: HttpURLConnection? = null
                try {
                    conn = (URL(urlString).openConnection() as HttpURLConnection).apply {
                        requestMethod = "GET"
                        connectTimeout = minOf(3200, timeoutMs)
                        readTimeout = timeoutMs
                        instanceFollowRedirects = false
                        useCaches = false
                        setRequestProperty("User-Agent", "Mozilla/5.0 (Linux; Android 13) AppleWebKit/537.36")
                        setRequestProperty("Connection", "close")
                    }
                    connRef.set(conn)
                    val code = conn.responseCode
                    try {
                        val stream = if (code in 200..399) conn.inputStream else conn.errorStream
                        stream?.use { it.read(ByteArray(512)) }
                    } catch (_: Exception) {}
                    ProbeResult(code, (System.currentTimeMillis() - start).coerceAtLeast(1L))
                } catch (_: Exception) {
                    ProbeResult(0, (System.currentTimeMillis() - start).coerceAtLeast(1L))
                } finally {
                    connRef.set(null)
                    try { conn?.disconnect() } catch (_: Exception) {}
                }
            }
        } finally {
            try { connRef.getAndSet(null)?.disconnect() } catch (_: Exception) {}
        }
    }

    private fun registerNetworkMonitor() {
        try {
            val cm = getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager
            val cb = object : ConnectivityManager.NetworkCallback() {
                override fun onAvailable(network: Network) {
                    wakeChannel.trySend("NET_SWITCH")
                }

                override fun onLost(network: Network) {
                    wakeChannel.trySend("NET_LOST")
                }
            }
            cm.registerDefaultNetworkCallback(cb)
            networkCallback = cb
        } catch (_: Exception) {}
    }

    private fun unregisterNetworkMonitor() {
        try {
            val cb = networkCallback ?: return
            val cm = getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager
            cm.unregisterNetworkCallback(cb)
        } catch (_: Exception) {}
        networkCallback = null
    }

    private fun isNetworkConnected(): Boolean {
        val cm = getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager
        val network = cm.activeNetwork ?: return false
        val caps = cm.getNetworkCapabilities(network) ?: return false
        return caps.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR) ||
            caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) ||
            caps.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET)
    }

    @Suppress("DEPRECATION")
    private fun acquireLocks() {
        try {
            if (wakeLock?.isHeld != true) {
                val pm = getSystemService(Context.POWER_SERVICE) as PowerManager
                wakeLock = pm.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "HutchNetBoost::KeepAliveLock").apply {
                    setReferenceCounted(false)
                    acquire(4 * 60 * 60 * 1000L)
                }
            }
        } catch (_: Exception) {}

        try {
            if (wifiLock?.isHeld != true) {
                val wm = applicationContext.getSystemService(Context.WIFI_SERVICE) as WifiManager
                val mode = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                    WifiManager.WIFI_MODE_FULL_LOW_LATENCY
                } else {
                    WifiManager.WIFI_MODE_FULL_HIGH_PERF
                }
                wifiLock = wm.createWifiLock(mode, "HutchNetBoost::WifiLowLatency").apply {
                    setReferenceCounted(false)
                    acquire()
                }
            }
        } catch (_: Exception) {}

        lastLockRenewMs = System.currentTimeMillis()
    }

    private fun renewLocksIfNeeded() {
        val nowMs = System.currentTimeMillis()
        if (nowMs - lastLockRenewMs > 2 * 60 * 60 * 1000L) {
            try {
                if (wakeLock?.isHeld == true) wakeLock?.release()
            } catch (_: Exception) {}
            wakeLock = null
            acquireLocks()
        }
    }

    private fun releaseLocks() {
        try {
            if (wakeLock?.isHeld == true) wakeLock?.release()
        } catch (_: Exception) {}
        wakeLock = null

        try {
            if (wifiLock?.isHeld == true) wifiLock?.release()
        } catch (_: Exception) {}
        wifiLock = null
    }

    private fun requestTileSync() {
        try {
            TileService.requestListeningState(
                applicationContext,
                ComponentName(applicationContext, BoostTileService::class.java)
            )
        } catch (_: Exception) {}
    }

    private fun createNotificationChannel() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            val channel = NotificationChannel(CHANNEL_ID, "HutchNetBoost v2.1 Engine", NotificationManager.IMPORTANCE_LOW).apply {
                description = "Live connection keep-alive & instant kick"
                setShowBadge(false)
            }
            getSystemService(NotificationManager::class.java).createNotificationChannel(channel)
        }
    }

    private fun buildNotification(statusText: String): Notification {
        val openPending = PendingIntent.getActivity(
            this, 0,
            Intent(this, MainActivity::class.java).apply { flags = Intent.FLAG_ACTIVITY_SINGLE_TOP },
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )
        val kickPending = PendingIntent.getService(
            this, 1,
            Intent(this, BoostService::class.java).apply { action = ACTION_KICK_NOW },
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )
        val stopPending = PendingIntent.getService(
            this, 2,
            Intent(this, BoostService::class.java).apply { action = ACTION_STOP },
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )
        return NotificationCompat.Builder(this, CHANNEL_ID)
            .setSmallIcon(R.drawable.ic_bolt)
            .setContentTitle("HutchNetBoost v2.1 PRO")
            .setContentText(statusText)
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .setColor(0xFFFF6A00.toInt())
            .setContentIntent(openPending)
            .addAction(0, "⚡ KICK NOW", kickPending)
            .addAction(0, "STOP", stopPending)
            .build()
    }

    private fun updateNotification(statusText: String) {
        getSystemService(NotificationManager::class.java).notify(NOTIFICATION_ID, buildNotification(statusText))
    }

    private fun now(): String = timeFormat.format(Date())

    override fun onDestroy() {
        floatingOverlay?.hide()
        unregisterNetworkMonitor()
        releaseLocks()
        serviceScope.cancel()
        super.onDestroy()
    }
}
