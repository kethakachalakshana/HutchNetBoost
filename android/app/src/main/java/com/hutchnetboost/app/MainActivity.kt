package com.hutchnetboost.app

import android.Manifest
import android.animation.ObjectAnimator
import android.animation.PropertyValuesHolder
import android.animation.ValueAnimator
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Color
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.PowerManager
import android.provider.Settings
import android.text.SpannableStringBuilder
import android.text.Spanned
import android.text.style.ForegroundColorSpan
import android.view.Gravity
import android.view.View
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.SeekBar
import android.widget.TextView
import android.widget.Toast
import androidx.activity.OnBackPressedCallback
import androidx.activity.result.contract.ActivityResultContracts
import androidx.appcompat.app.AppCompatActivity
import androidx.appcompat.widget.SwitchCompat
import androidx.core.content.ContextCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import kotlinx.coroutines.launch
import java.util.Locale

class MainActivity : AppCompatActivity() {

    private lateinit var tvNetworkSignal: TextView
    private lateinit var btnPower: FrameLayout
    private lateinit var tvPowerLabel: TextView
    private lateinit var tvStatusBadge: TextView
    private lateinit var btnKickNow: TextView

    private lateinit var tvPingValue: TextView
    private lateinit var tvAvgPing: TextView
    private lateinit var tvOkCount: TextView
    private lateinit var tvKickCount: TextView
    private lateinit var tvDropSub: TextView
    private lateinit var tvUptime: TextView
    private lateinit var pingSparkline: PingSparklineView

    // Floating Bubble Controls
    private lateinit var switchFloatingBubble: SwitchCompat
    private lateinit var previewBubbleHost: FrameLayout
    private lateinit var previewOrb: BubbleOrbView
    private lateinit var tvBubbleSizeVal: TextView
    private lateinit var seekBubbleSize: SeekBar
    private lateinit var tvBubbleOpacityVal: TextView
    private lateinit var seekBubbleOpacity: SeekBar
    private lateinit var switchFloatShowPing: SwitchCompat
    private lateinit var switchFloatSnap: SwitchCompat
    private lateinit var switchFloatAutoDim: SwitchCompat
    private lateinit var switchFloatLock: SwitchCompat
    private lateinit var switchHaptic: SwitchCompat
    private lateinit var btnResetBubblePos: TextView

    private lateinit var chipInt3: TextView
    private lateinit var chipInt5: TextView
    private lateinit var chipInt10: TextView
    private lateinit var chipInt20: TextView

    private lateinit var switchPreEmptive: SwitchCompat
    private lateinit var switchAutoPause: SwitchCompat
    private lateinit var switchAutoBoot: SwitchCompat
    private lateinit var btnBatterySettings: TextView
    private lateinit var btnForce4G: TextView

    // Collapsible Telemetry Log Drawer
    private lateinit var btnOpenLogDrawer: LinearLayout
    private lateinit var tvLogBadge: TextView
    private lateinit var logDrawerScrim: FrameLayout
    private lateinit var logDrawerPanel: LinearLayout
    private lateinit var btnClearLog: TextView
    private lateinit var btnCloseLogDrawer: TextView
    private lateinit var tvLogConsole: TextView

    private var pulseAnimator: ObjectAnimator? = null
    private var pendingStartAfterPermission = false
    private var pendingEnableFloatingAfterOverlayPerm = false
    private var suppressFloatingSwitchCallback = false

    private val notificationPermissionLauncher =
        registerForActivityResult(ActivityResultContracts.RequestPermission()) {
            if (pendingStartAfterPermission) {
                pendingStartAfterPermission = false
                startBoostService()
            }
        }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_main)
        bindViews()
        setupPreviewOrb()
        setupControls()
        setupBackNavigation()
        refreshIntervalChips()
        refreshFloatingPreview()
        updateBatteryButtonState()
        tvNetworkSignal.text = "NET: ${NetworkInspector.getSummary(this)}"
        observeState()
    }

    override fun onResume() {
        super.onResume()
        updateBatteryButtonState()
        syncOverlayPermissionAfterReturn()
        if (!BoostState.uiState.value.isRunning) {
            tvNetworkSignal.text = "NET: ${NetworkInspector.getSummary(this)}"
        }
    }

    private fun bindViews() {
        tvNetworkSignal = findViewById(R.id.tvNetworkSignal)
        btnPower = findViewById(R.id.btnPower)
        tvPowerLabel = findViewById(R.id.tvPowerLabel)
        tvStatusBadge = findViewById(R.id.tvStatusBadge)
        btnKickNow = findViewById(R.id.btnKickNow)

        tvPingValue = findViewById(R.id.tvPingValue)
        tvAvgPing = findViewById(R.id.tvAvgPing)
        tvOkCount = findViewById(R.id.tvOkCount)
        tvKickCount = findViewById(R.id.tvKickCount)
        tvDropSub = findViewById(R.id.tvDropSub)
        tvUptime = findViewById(R.id.tvUptime)
        pingSparkline = findViewById(R.id.pingSparkline)

        switchFloatingBubble = findViewById(R.id.switchFloatingBubble)
        previewBubbleHost = findViewById(R.id.previewBubbleHost)
        tvBubbleSizeVal = findViewById(R.id.tvBubbleSizeVal)
        seekBubbleSize = findViewById(R.id.seekBubbleSize)
        tvBubbleOpacityVal = findViewById(R.id.tvBubbleOpacityVal)
        seekBubbleOpacity = findViewById(R.id.seekBubbleOpacity)
        switchFloatShowPing = findViewById(R.id.switchFloatShowPing)
        switchFloatSnap = findViewById(R.id.switchFloatSnap)
        switchFloatAutoDim = findViewById(R.id.switchFloatAutoDim)
        switchFloatLock = findViewById(R.id.switchFloatLock)
        switchHaptic = findViewById(R.id.switchHaptic)
        btnResetBubblePos = findViewById(R.id.btnResetBubblePos)

        chipInt3 = findViewById(R.id.chipInt3)
        chipInt5 = findViewById(R.id.chipInt5)
        chipInt10 = findViewById(R.id.chipInt10)
        chipInt20 = findViewById(R.id.chipInt20)

        switchPreEmptive = findViewById(R.id.switchPreEmptive)
        switchAutoPause = findViewById(R.id.switchAutoPause)
        switchAutoBoot = findViewById(R.id.switchAutoBoot)
        btnBatterySettings = findViewById(R.id.btnBatterySettings)
        btnForce4G = findViewById(R.id.btnForce4G)

        btnOpenLogDrawer = findViewById(R.id.btnOpenLogDrawer)
        tvLogBadge = findViewById(R.id.tvLogBadge)
        logDrawerScrim = findViewById(R.id.logDrawerScrim)
        logDrawerPanel = findViewById(R.id.logDrawerPanel)
        btnClearLog = findViewById(R.id.btnClearLog)
        btnCloseLogDrawer = findViewById(R.id.btnCloseLogDrawer)
        tvLogConsole = findViewById(R.id.tvLogConsole)
    }

    private fun setupPreviewOrb() {
        previewOrb = BubbleOrbView(this).apply {
            ringColor = Color.parseColor("#00FF9D")
            badgeText = "48ms"
        }
        val sizePx = dpToPx(BoostPrefs.getFloatingSizeDp(this))
        previewBubbleHost.removeAllViews()
        previewBubbleHost.addView(previewOrb, FrameLayout.LayoutParams(sizePx, sizePx, Gravity.CENTER))
    }

    private fun setupBackNavigation() {
        onBackPressedDispatcher.addCallback(this, object : OnBackPressedCallback(true) {
            override fun handleOnBackPressed() {
                if (logDrawerScrim.visibility == View.VISIBLE) {
                    closeLogDrawer()
                } else {
                    isEnabled = false
                    onBackPressedDispatcher.onBackPressed()
                }
            }
        })
    }

    private fun setupControls() {
        btnPower.setOnClickListener {
            if (BoostState.uiState.value.isRunning) stopBoostService() else requestNotificationAndStart()
        }

        btnKickNow.setOnClickListener {
            val intent = Intent(this, BoostService::class.java).apply {
                action = BoostService.ACTION_KICK_NOW
            }
            if (BoostState.uiState.value.isRunning) {
                startService(intent)
            } else {
                ContextCompat.startForegroundService(this, intent)
            }
            Toast.makeText(this, "⚡ Instant Kick Burst fired!", Toast.LENGTH_SHORT).show()
        }

        // Floating Bubble controls
        val hasOverlay = Settings.canDrawOverlays(this)
        suppressFloatingSwitchCallback = true
        switchFloatingBubble.isChecked = BoostPrefs.isFloatingEnabled(this) && hasOverlay
        suppressFloatingSwitchCallback = false

        switchFloatingBubble.setOnCheckedChangeListener { _, isChecked ->
            if (suppressFloatingSwitchCallback) return@setOnCheckedChangeListener
            if (isChecked && !Settings.canDrawOverlays(this)) {
                pendingEnableFloatingAfterOverlayPerm = true
                suppressFloatingSwitchCallback = true
                switchFloatingBubble.isChecked = false
                suppressFloatingSwitchCallback = false
                requestOverlayPermission()
                return@setOnCheckedChangeListener
            }
            BoostPrefs.setFloatingEnabled(this, isChecked)
            if (isChecked && !BoostState.uiState.value.isRunning) {
                Toast.makeText(this, "Floating Bubble ON — Tap START BOOST to display over apps!", Toast.LENGTH_SHORT).show()
            }
            notifyServiceOverlayChanged()
        }

        val curSize = BoostPrefs.getFloatingSizeDp(this)
        seekBubbleSize.progress = (curSize - 38).coerceIn(0, 38)
        tvBubbleSizeVal.text = "$curSize dp"
        seekBubbleSize.setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
            override fun onProgressChanged(sb: SeekBar?, progress: Int, fromUser: Boolean) {
                val dp = 38 + progress
                tvBubbleSizeVal.text = "$dp dp"
                BoostPrefs.setFloatingSizeDp(this@MainActivity, dp)
                refreshFloatingPreview()
                notifyServiceOverlayChanged()
            }
            override fun onStartTrackingTouch(sb: SeekBar?) {}
            override fun onStopTrackingTouch(sb: SeekBar?) {}
        })

        val curOpacity = BoostPrefs.getFloatingOpacity(this)
        seekBubbleOpacity.progress = (curOpacity - 20).coerceIn(0, 80)
        tvBubbleOpacityVal.text = "$curOpacity%"
        seekBubbleOpacity.setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
            override fun onProgressChanged(sb: SeekBar?, progress: Int, fromUser: Boolean) {
                val pct = 20 + progress
                tvBubbleOpacityVal.text = "$pct%"
                BoostPrefs.setFloatingOpacity(this@MainActivity, pct)
                refreshFloatingPreview()
                notifyServiceOverlayChanged()
            }
            override fun onStartTrackingTouch(sb: SeekBar?) {}
            override fun onStopTrackingTouch(sb: SeekBar?) {}
        })

        switchFloatShowPing.isChecked = BoostPrefs.isFloatingShowPing(this)
        switchFloatShowPing.setOnCheckedChangeListener { _, isChecked ->
            BoostPrefs.setFloatingShowPing(this, isChecked)
            refreshFloatingPreview()
            notifyServiceOverlayChanged()
        }

        switchFloatSnap.isChecked = BoostPrefs.isFloatingSnapEdge(this)
        switchFloatSnap.setOnCheckedChangeListener { _, isChecked ->
            BoostPrefs.setFloatingSnapEdge(this, isChecked)
            notifyServiceOverlayChanged()
        }

        switchFloatAutoDim.isChecked = BoostPrefs.isFloatingAutoDim(this)
        switchFloatAutoDim.setOnCheckedChangeListener { _, isChecked ->
            BoostPrefs.setFloatingAutoDim(this, isChecked)
            notifyServiceOverlayChanged()
        }

        switchFloatLock.isChecked = BoostPrefs.isFloatingLocked(this)
        switchFloatLock.setOnCheckedChangeListener { _, isChecked ->
            BoostPrefs.setFloatingLocked(this, isChecked)
            refreshFloatingPreview()
            notifyServiceOverlayChanged()
        }

        switchHaptic.isChecked = BoostPrefs.isHapticEnabled(this)
        switchHaptic.setOnCheckedChangeListener { _, isChecked ->
            BoostPrefs.setHapticEnabled(this, isChecked)
        }

        btnResetBubblePos.setOnClickListener {
            BoostPrefs.resetFloatingPos(this)
            if (BoostState.uiState.value.isRunning) {
                startService(Intent(this, BoostService::class.java).apply {
                    action = BoostService.ACTION_RESET_OVERLAY_POS
                })
            }
            Toast.makeText(this, "Bubble position reset to screen edge", Toast.LENGTH_SHORT).show()
        }

        // Interval chips (3s Game, 5s Max, 10s, 20s Eco)
        mapOf(
            chipInt3 to 3,
            chipInt5 to 5,
            chipInt10 to 10,
            chipInt20 to 20
        ).forEach { (view, sec) ->
            view.setOnClickListener {
                BoostPrefs.setIntervalSeconds(this, sec)
                refreshIntervalChips()
            }
        }

        switchPreEmptive.isChecked = BoostPrefs.isPreEmptiveEnabled(this)
        switchPreEmptive.setOnCheckedChangeListener { _, isChecked ->
            BoostPrefs.setPreEmptiveEnabled(this, isChecked)
        }

        switchAutoPause.isChecked = BoostPrefs.isAutoPauseEnabled(this)
        switchAutoPause.setOnCheckedChangeListener { _, isChecked ->
            BoostPrefs.setAutoPauseEnabled(this, isChecked)
        }

        switchAutoBoot.isChecked = BoostPrefs.isAutoBootEnabled(this)
        switchAutoBoot.setOnCheckedChangeListener { _, isChecked ->
            BoostPrefs.setAutoBootEnabled(this, isChecked)
        }

        btnBatterySettings.setOnClickListener { requestDirectBatteryExemption() }
        btnForce4G.setOnClickListener { openForce4GSettings() }

        // Collapsible Telemetry Log Drawer
        btnOpenLogDrawer.setOnClickListener { openLogDrawer() }
        btnCloseLogDrawer.setOnClickListener { closeLogDrawer() }
        logDrawerScrim.setOnClickListener { closeLogDrawer() }
        logDrawerPanel.setOnClickListener { /* absorb tap inside sheet */ }
        btnClearLog.setOnClickListener { BoostState.clearLogs() }
    }

    private fun openLogDrawer() {
        logDrawerScrim.visibility = View.VISIBLE
        logDrawerScrim.alpha = 0f
        logDrawerPanel.translationY = dpToPx(360).toFloat()
        logDrawerScrim.animate().alpha(1f).setDuration(180L).start()
        logDrawerPanel.animate().translationY(0f).setDuration(220L).start()
    }

    private fun closeLogDrawer() {
        logDrawerPanel.animate().translationY(dpToPx(360).toFloat()).setDuration(180L).start()
        logDrawerScrim.animate().alpha(0f).setDuration(180L).withEndAction {
            logDrawerScrim.visibility = View.GONE
        }.start()
    }

    private fun requestOverlayPermission() {
        Toast.makeText(this, "Allow 'Display over other apps' for HutchNetBoost", Toast.LENGTH_LONG).show()
        try {
            val intent = Intent(
                Settings.ACTION_MANAGE_OVERLAY_PERMISSION,
                Uri.parse("package:$packageName")
            )
            startActivity(intent)
        } catch (_: Exception) {
            Toast.makeText(this, "Enable 'Display over other apps' in Phone Settings", Toast.LENGTH_LONG).show()
        }
    }

    private fun syncOverlayPermissionAfterReturn() {
        val granted = Settings.canDrawOverlays(this)
        if (pendingEnableFloatingAfterOverlayPerm) {
            pendingEnableFloatingAfterOverlayPerm = false
            if (granted) {
                BoostPrefs.setFloatingEnabled(this, true)
                suppressFloatingSwitchCallback = true
                switchFloatingBubble.isChecked = true
                suppressFloatingSwitchCallback = false
                notifyServiceOverlayChanged()
                Toast.makeText(this, "Floating Kick Bubble enabled!", Toast.LENGTH_SHORT).show()
            }
        } else if (!granted && BoostPrefs.isFloatingEnabled(this)) {
            suppressFloatingSwitchCallback = true
            switchFloatingBubble.isChecked = false
            suppressFloatingSwitchCallback = false
        }
        if (switchFloatLock.isChecked != BoostPrefs.isFloatingLocked(this)) {
            switchFloatLock.isChecked = BoostPrefs.isFloatingLocked(this)
            refreshFloatingPreview()
        }
    }

    private fun notifyServiceOverlayChanged() {
        if (BoostState.uiState.value.isRunning) {
            try {
                startService(Intent(this, BoostService::class.java).apply {
                    action = BoostService.ACTION_UPDATE_OVERLAY
                })
            } catch (_: Exception) {}
        }
    }

    private fun refreshFloatingPreview() {
        val sizePx = dpToPx(BoostPrefs.getFloatingSizeDp(this))
        val lp = FrameLayout.LayoutParams(sizePx, sizePx, Gravity.CENTER)
        previewOrb.layoutParams = lp
        previewOrb.alpha = BoostPrefs.getFloatingOpacity(this) / 100f
        previewOrb.showPingText = BoostPrefs.isFloatingShowPing(this)
        previewOrb.isLocked = BoostPrefs.isFloatingLocked(this)
        val livePing = BoostState.uiState.value.lastPingMs
        previewOrb.badgeText = if (livePing > 0) "${livePing}ms" else "48ms"
        previewOrb.requestLayout()
    }

    private fun updateBatteryButtonState() {
        val pm = getSystemService(Context.POWER_SERVICE) as PowerManager
        val ignoring = pm.isIgnoringBatteryOptimizations(packageName)
        if (ignoring) {
            btnBatterySettings.text = "✓ Battery Unrestricted"
            btnBatterySettings.setBackgroundResource(R.drawable.bg_btn_ok)
            btnBatterySettings.setTextColor(ContextCompat.getColor(this, R.color.neon_green))
        } else {
            btnBatterySettings.text = "⚡ Battery Allow"
            btnBatterySettings.setBackgroundResource(R.drawable.bg_chip_unselected)
            btnBatterySettings.setTextColor(ContextCompat.getColor(this, R.color.neon_orange_bright))
        }
    }

    private fun requestDirectBatteryExemption() {
        val pm = getSystemService(Context.POWER_SERVICE) as PowerManager
        if (pm.isIgnoringBatteryOptimizations(packageName)) {
            Toast.makeText(this, "Background battery is already unrestricted!", Toast.LENGTH_SHORT).show()
            return
        }
        try {
            val intent = Intent(Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS).apply {
                data = Uri.parse("package:$packageName")
            }
            startActivity(intent)
        } catch (_: Exception) {
            try {
                startActivity(Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS))
            } catch (_: Exception) {
                startActivity(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS).apply {
                    data = Uri.parse("package:$packageName")
                })
            }
        }
    }

    private fun openForce4GSettings() {
        val candidates = listOf(
            Intent(Intent.ACTION_MAIN).setClassName("com.android.phone", "com.android.phone.settings.RadioInfo"),
            Intent(Intent.ACTION_MAIN).setClassName("com.android.settings", "com.android.settings.RadioInfo"),
            Intent(Settings.ACTION_NETWORK_OPERATOR_SETTINGS),
            Intent(Settings.ACTION_WIRELESS_SETTINGS)
        )
        for (intent in candidates) {
            try {
                startActivity(intent)
                Toast.makeText(this, "Set Preferred Network -> LTE only (4G)", Toast.LENGTH_LONG).show()
                return
            } catch (_: Exception) {}
        }
        Toast.makeText(this, "Dial *#*#4636#*#* -> Phone info -> LTE only", Toast.LENGTH_LONG).show()
    }

    private fun refreshIntervalChips() {
        val current = BoostPrefs.getIntervalSeconds(this)
        listOf(chipInt3 to 3, chipInt5 to 5, chipInt10 to 10, chipInt20 to 20).forEach { (chip, sec) ->
            val active = sec == current
            chip.setBackgroundResource(if (active) R.drawable.bg_chip_selected else R.drawable.bg_chip_unselected)
            chip.setTextColor(ContextCompat.getColor(this, if (active) R.color.bg_obsidian else R.color.text_secondary))
        }
    }

    private fun requestNotificationAndStart() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            val granted = ContextCompat.checkSelfPermission(this, Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED
            if (!granted) {
                pendingStartAfterPermission = true
                notificationPermissionLauncher.launch(Manifest.permission.POST_NOTIFICATIONS)
                return
            }
        }
        startBoostService()
    }

    private fun startBoostService() {
        ContextCompat.startForegroundService(this, Intent(this, BoostService::class.java).apply {
            action = BoostService.ACTION_START
        })
    }

    private fun stopBoostService() {
        startService(Intent(this, BoostService::class.java).apply {
            action = BoostService.ACTION_STOP
        })
    }

    private fun observeState() {
        lifecycleScope.launch {
            repeatOnLifecycle(Lifecycle.State.STARTED) {
                BoostState.uiState.collect { renderState(it) }
            }
        }
    }

    private fun renderState(state: BoostUiState) {
        if (state.isRunning) {
            tvPowerLabel.text = "STOP BOOST"
            startPulse()
        } else {
            tvPowerLabel.text = "START BOOST"
            stopPulse()
        }

        if (state.networkSummary.isNotEmpty() && state.networkSummary != "CHECKING...") {
            tvNetworkSignal.text = "NET: ${state.networkSummary}"
        }

        when (state.status) {
            EngineStatus.STOPPED -> {
                btnPower.setBackgroundResource(R.drawable.bg_power_ring_off)
                tvStatusBadge.text = "● IDLE / READY"
                tvStatusBadge.setTextColor(ContextCompat.getColor(this, R.color.text_secondary))
                previewOrb.ringColor = Color.parseColor("#FF6A00")
            }
            EngineStatus.CONNECTING -> {
                btnPower.setBackgroundResource(R.drawable.bg_power_ring_on)
                tvStatusBadge.text = "● CONNECTING..."
                tvStatusBadge.setTextColor(ContextCompat.getColor(this, R.color.neon_orange))
                previewOrb.ringColor = Color.parseColor("#FF6A00")
            }
            EngineStatus.FAST -> {
                btnPower.setBackgroundResource(R.drawable.bg_power_ring_on)
                tvStatusBadge.text = "● BOOST ACTIVE • FAST"
                tvStatusBadge.setTextColor(ContextCompat.getColor(this, R.color.neon_green))
                previewOrb.ringColor = Color.parseColor("#00FF9D")
            }
            EngineStatus.SLOW -> {
                btnPower.setBackgroundResource(R.drawable.bg_power_ring_paused)
                tvStatusBadge.text = "● BOOST ACTIVE • SLOW"
                tvStatusBadge.setTextColor(ContextCompat.getColor(this, R.color.neon_amber))
                previewOrb.ringColor = Color.parseColor("#FFD000")
            }
            EngineStatus.KICK -> {
                btnPower.setBackgroundResource(R.drawable.bg_power_ring_paused)
                tvStatusBadge.text = "● ANTI-LAG KICK BURST"
                tvStatusBadge.setTextColor(ContextCompat.getColor(this, R.color.neon_orange_bright))
                previewOrb.ringColor = Color.parseColor("#FF9500")
            }
            EngineStatus.DROP -> {
                btnPower.setBackgroundResource(R.drawable.bg_power_ring_paused)
                tvStatusBadge.text = "● DROP DETECTED • WAKE-UP"
                tvStatusBadge.setTextColor(ContextCompat.getColor(this, R.color.neon_red))
                previewOrb.ringColor = Color.parseColor("#FF2E63")
            }
            EngineStatus.PAUSED -> {
                btnPower.setBackgroundResource(R.drawable.bg_power_ring_paused)
                tvStatusBadge.text = "● AUTO-PAUSED (OFFLINE)"
                tvStatusBadge.setTextColor(ContextCompat.getColor(this, R.color.neon_cyan))
                previewOrb.ringColor = Color.parseColor("#00E5FF")
            }
        }

        tvPingValue.text = if (state.lastPingMs > 0) "${state.lastPingMs} ms" else "-- ms"
        tvAvgPing.text = if (state.avgPingMs > 0) "AVG ${state.avgPingMs}ms" else "AVG --"
        tvOkCount.text = state.okCount.toString()
        tvKickCount.text = state.kickCount.toString()
        tvDropSub.text = "${state.dropCount} DRP"
        tvUptime.text = formatUptime(state.uptimeSeconds)
        pingSparkline.setSamples(state.pingHistory)
        previewOrb.badgeText = if (state.lastPingMs > 0) "${state.lastPingMs}ms" else "48ms"
        tvLogBadge.text = state.logs.size.toString()

        if (state.logs.isEmpty()) {
            tvLogConsole.text = "> v2.1 PRO Ready. Floating Bubble + Parallel Watchdog + WifiLock."
            tvLogConsole.setTextColor(ContextCompat.getColor(this, R.color.text_muted))
        } else {
            val ssb = SpannableStringBuilder()
            state.logs.forEachIndexed { idx, entry ->
                val suffix = if (idx < state.logs.lastIndex) "\n" else ""
                val line = "[${entry.timestamp}] ${entry.message}$suffix"
                val start = ssb.length
                ssb.append(line)
                val colorRes = when (entry.status) {
                    EngineStatus.FAST -> R.color.neon_green
                    EngineStatus.SLOW -> R.color.neon_amber
                    EngineStatus.KICK -> R.color.neon_orange_bright
                    EngineStatus.DROP -> R.color.neon_red
                    EngineStatus.PAUSED -> R.color.neon_cyan
                    EngineStatus.CONNECTING -> R.color.neon_orange
                    EngineStatus.STOPPED -> R.color.text_secondary
                }
                ssb.setSpan(ForegroundColorSpan(ContextCompat.getColor(this, colorRes)), start, ssb.length, Spanned.SPAN_EXCLUSIVE_EXCLUSIVE)
            }
            tvLogConsole.text = ssb
        }
    }

    private fun startPulse() {
        if (pulseAnimator?.isRunning == true) return
        pulseAnimator = ObjectAnimator.ofPropertyValuesHolder(
            btnPower,
            PropertyValuesHolder.ofFloat(View.SCALE_X, 1.0f, 1.045f),
            PropertyValuesHolder.ofFloat(View.SCALE_Y, 1.0f, 1.045f)
        ).apply {
            duration = 950L
            repeatCount = ValueAnimator.INFINITE
            repeatMode = ValueAnimator.REVERSE
            start()
        }
    }

    private fun stopPulse() {
        pulseAnimator?.cancel()
        pulseAnimator = null
        btnPower.scaleX = 1.0f
        btnPower.scaleY = 1.0f
    }

    private fun dpToPx(dp: Int): Int = (dp * resources.displayMetrics.density).toInt()

    private fun formatUptime(totalSec: Long): String {
        val h = totalSec / 3600
        val m = (totalSec % 3600) / 60
        val s = totalSec % 60
        return String.format(Locale.US, "%02d:%02d:%02d", h, m, s)
    }

    override fun onDestroy() {
        stopPulse()
        super.onDestroy()
    }
}
