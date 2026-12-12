package com.hutchnetboost.app

import android.Manifest
import android.animation.ObjectAnimator
import android.animation.PropertyValuesHolder
import android.animation.ValueAnimator
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.PowerManager
import android.provider.Settings
import android.text.Editable
import android.text.SpannableStringBuilder
import android.text.Spanned
import android.text.TextWatcher
import android.text.style.ForegroundColorSpan
import android.view.View
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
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
    private lateinit var tvActiveEndpoint: TextView
    private lateinit var btnKickNow: TextView

    private lateinit var tvPingValue: TextView
    private lateinit var tvAvgPing: TextView
    private lateinit var tvOkCount: TextView
    private lateinit var tvKickCount: TextView
    private lateinit var tvDropSub: TextView
    private lateinit var tvUptime: TextView

    private lateinit var chipHutch: TextView
    private lateinit var chipMobitel: TextView
    private lateinit var chipDialog: TextView
    private lateinit var chipAirtel: TextView
    private lateinit var chipCustom: TextView
    private lateinit var layoutCustomUrl: LinearLayout
    private lateinit var etCustomUrl: EditText

    private lateinit var chipInt5: TextView
    private lateinit var chipInt10: TextView
    private lateinit var chipInt15: TextView
    private lateinit var chipInt25: TextView

    private lateinit var switchPreEmptive: SwitchCompat
    private lateinit var switchAutoPause: SwitchCompat
    private lateinit var switchAutoBoot: SwitchCompat
    private lateinit var btnBatterySettings: TextView
    private lateinit var btnForce4G: TextView
    private lateinit var btnClearLog: TextView
    private lateinit var tvLogConsole: TextView

    private var pulseAnimator: ObjectAnimator? = null
    private var pendingStartAfterPermission = false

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
        setupControls()
        refreshPresetChips()
        refreshIntervalChips()
        updateBatteryButtonState()
        tvNetworkSignal.text = "NET: ${NetworkInspector.getSummary(this)}"
        observeState()
    }

    override fun onResume() {
        super.onResume()
        updateBatteryButtonState()
        if (!BoostState.uiState.value.isRunning) {
            tvNetworkSignal.text = "NET: ${NetworkInspector.getSummary(this)}"
        }
    }

    private fun bindViews() {
        tvNetworkSignal = findViewById(R.id.tvNetworkSignal)
        btnPower = findViewById(R.id.btnPower)
        tvPowerLabel = findViewById(R.id.tvPowerLabel)
        tvStatusBadge = findViewById(R.id.tvStatusBadge)
        tvActiveEndpoint = findViewById(R.id.tvActiveEndpoint)
        btnKickNow = findViewById(R.id.btnKickNow)

        tvPingValue = findViewById(R.id.tvPingValue)
        tvAvgPing = findViewById(R.id.tvAvgPing)
        tvOkCount = findViewById(R.id.tvOkCount)
        tvKickCount = findViewById(R.id.tvKickCount)
        tvDropSub = findViewById(R.id.tvDropSub)
        tvUptime = findViewById(R.id.tvUptime)

        chipHutch = findViewById(R.id.chipHutch)
        chipMobitel = findViewById(R.id.chipMobitel)
        chipDialog = findViewById(R.id.chipDialog)
        chipAirtel = findViewById(R.id.chipAirtel)
        chipCustom = findViewById(R.id.chipCustom)
        layoutCustomUrl = findViewById(R.id.layoutCustomUrl)
        etCustomUrl = findViewById(R.id.etCustomUrl)

        chipInt5 = findViewById(R.id.chipInt5)
        chipInt10 = findViewById(R.id.chipInt10)
        chipInt15 = findViewById(R.id.chipInt15)
        chipInt25 = findViewById(R.id.chipInt25)

        switchPreEmptive = findViewById(R.id.switchPreEmptive)
        switchAutoPause = findViewById(R.id.switchAutoPause)
        switchAutoBoot = findViewById(R.id.switchAutoBoot)
        btnBatterySettings = findViewById(R.id.btnBatterySettings)
        btnForce4G = findViewById(R.id.btnForce4G)
        btnClearLog = findViewById(R.id.btnClearLog)
        tvLogConsole = findViewById(R.id.tvLogConsole)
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

        mapOf(
            chipHutch to NetworkPreset.HUTCH,
            chipMobitel to NetworkPreset.MOBITEL,
            chipDialog to NetworkPreset.DIALOG,
            chipAirtel to NetworkPreset.AIRTEL,
            chipCustom to NetworkPreset.CUSTOM
        ).forEach { (view, preset) ->
            view.setOnClickListener {
                BoostPrefs.setPreset(this, preset)
                refreshPresetChips()
            }
        }

        etCustomUrl.setText(BoostPrefs.getCustomUrl(this))
        etCustomUrl.addTextChangedListener(object : TextWatcher {
            override fun beforeTextChanged(s: CharSequence?, start: Int, count: Int, after: Int) {}
            override fun onTextChanged(s: CharSequence?, start: Int, before: Int, count: Int) {}
            override fun afterTextChanged(s: Editable?) {
                BoostPrefs.setCustomUrl(this@MainActivity, s?.toString() ?: "")
                updateActiveEndpointText()
            }
        })

        mapOf(
            chipInt5 to 5,
            chipInt10 to 10,
            chipInt15 to 15,
            chipInt25 to 25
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

        btnBatterySettings.setOnClickListener {
            requestDirectBatteryExemption()
        }

        btnForce4G.setOnClickListener {
            openForce4GSettings()
        }

        btnClearLog.setOnClickListener { BoostState.clearLogs() }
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

    private fun refreshPresetChips() {
        val selected = BoostPrefs.getPreset(this)
        listOf(
            chipHutch to NetworkPreset.HUTCH,
            chipMobitel to NetworkPreset.MOBITEL,
            chipDialog to NetworkPreset.DIALOG,
            chipAirtel to NetworkPreset.AIRTEL,
            chipCustom to NetworkPreset.CUSTOM
        ).forEach { (chip, preset) ->
            val active = preset == selected
            chip.setBackgroundResource(if (active) R.drawable.bg_chip_selected else R.drawable.bg_chip_unselected)
            chip.setTextColor(ContextCompat.getColor(this, if (active) R.color.bg_obsidian else R.color.text_secondary))
        }
        layoutCustomUrl.visibility = if (selected == NetworkPreset.CUSTOM) View.VISIBLE else View.GONE
        updateActiveEndpointText()
    }

    private fun refreshIntervalChips() {
        val current = BoostPrefs.getIntervalSeconds(this)
        listOf(chipInt5 to 5, chipInt10 to 10, chipInt15 to 15, chipInt25 to 25).forEach { (chip, sec) ->
            val active = sec == current
            chip.setBackgroundResource(if (active) R.drawable.bg_chip_selected else R.drawable.bg_chip_unselected)
            chip.setTextColor(ContextCompat.getColor(this, if (active) R.color.bg_obsidian else R.color.text_secondary))
        }
    }

    private fun updateActiveEndpointText() {
        val preset = BoostPrefs.getPreset(this)
        tvActiveEndpoint.text = "TARGET: ${preset.label.uppercase(Locale.US)}  •  ${BoostPrefs.getEffectiveTargetUrl(this)}"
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
            }
            EngineStatus.CONNECTING -> {
                btnPower.setBackgroundResource(R.drawable.bg_power_ring_on)
                tvStatusBadge.text = "● CONNECTING..."
                tvStatusBadge.setTextColor(ContextCompat.getColor(this, R.color.neon_orange))
            }
            EngineStatus.FAST -> {
                btnPower.setBackgroundResource(R.drawable.bg_power_ring_on)
                tvStatusBadge.text = "● BOOST ACTIVE • FAST"
                tvStatusBadge.setTextColor(ContextCompat.getColor(this, R.color.neon_green))
            }
            EngineStatus.SLOW -> {
                btnPower.setBackgroundResource(R.drawable.bg_power_ring_paused)
                tvStatusBadge.text = "● BOOST ACTIVE • SLOW"
                tvStatusBadge.setTextColor(ContextCompat.getColor(this, R.color.neon_amber))
            }
            EngineStatus.KICK -> {
                btnPower.setBackgroundResource(R.drawable.bg_power_ring_paused)
                tvStatusBadge.text = "● ANTI-LAG KICK BURST"
                tvStatusBadge.setTextColor(ContextCompat.getColor(this, R.color.neon_orange_bright))
            }
            EngineStatus.DROP -> {
                btnPower.setBackgroundResource(R.drawable.bg_power_ring_paused)
                tvStatusBadge.text = "● DROP DETECTED • WAKE-UP"
                tvStatusBadge.setTextColor(ContextCompat.getColor(this, R.color.neon_red))
            }
            EngineStatus.PAUSED -> {
                btnPower.setBackgroundResource(R.drawable.bg_power_ring_paused)
                tvStatusBadge.text = "● AUTO-PAUSED (OFFLINE)"
                tvStatusBadge.setTextColor(ContextCompat.getColor(this, R.color.neon_cyan))
            }
        }

        tvPingValue.text = if (state.lastPingMs > 0) "${state.lastPingMs} ms" else "-- ms"
        tvAvgPing.text = if (state.avgPingMs > 0) "AVG ${state.avgPingMs}ms" else "AVG --"
        tvOkCount.text = state.okCount.toString()
        tvKickCount.text = state.kickCount.toString()
        tvDropSub.text = "${state.dropCount} DRP"
        tvUptime.text = formatUptime(state.uptimeSeconds)

        if (state.logs.isEmpty()) {
            tvLogConsole.text = "> v2.0 PRO Ready. Parallel Engine + WifiLock + Watchdog."
            tvLogConsole.setTextColor(ContextCompat.getColor(this, R.color.text_muted))
        } else {
            val ssb = SpannableStringBuilder()
            state.logs.forEachIndexed { idx, entry ->
                val line = "[${entry.timestamp}] ${entry.message}" + if (idx < state.logs.lastIndex) "\n" else ""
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
