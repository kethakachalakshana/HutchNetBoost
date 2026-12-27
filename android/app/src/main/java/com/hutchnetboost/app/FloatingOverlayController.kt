package com.hutchnetboost.app

import android.animation.ValueAnimator
import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.PixelFormat
import android.graphics.Typeface
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.os.VibrationEffect
import android.os.Vibrator
import android.os.VibratorManager
import android.provider.Settings
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.view.ViewConfiguration
import android.view.WindowManager
import android.view.animation.DecelerateInterpolator
import kotlin.math.abs

class BubbleOrbView(context: Context) : View(context) {

    var ringColor: Int = Color.parseColor("#FF6A00")
        set(value) { field = value; invalidate() }

    var badgeText: String = ""
        set(value) { field = value; invalidate() }

    var showPingText: Boolean = true
        set(value) { field = value; invalidate() }

    var isLocked: Boolean = false
        set(value) { field = value; invalidate() }

    var flashProgress: Float = 0f
        set(value) { field = value; invalidate() }

    private val bgPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.parseColor("#E8090A0F")
        style = Paint.Style.FILL
    }

    private val glowPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
    }

    private val ringPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
    }

    private val flashPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.FILL
    }

    private val boltOuterPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.parseColor("#FF6A00")
        style = Paint.Style.FILL
    }

    private val boltInnerPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.parseColor("#FFD000")
        style = Paint.Style.FILL
    }

    private val textPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.parseColor("#F5F7FF")
        textAlign = Paint.Align.CENTER
        typeface = Typeface.create(Typeface.MONOSPACE, Typeface.BOLD)
    }

    private val lockPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.parseColor("#00E5FF")
        style = Paint.Style.FILL
    }

    private val boltOuterPath = Path()
    private val boltInnerPath = Path()

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        val size = minOf(width, height).toFloat()
        if (size <= 0f) return

        val cx = width * 0.5f
        val cy = height * 0.5f
        val pad = size * 0.08f
        val radius = size * 0.5f - pad

        // Outer neon halo
        glowPaint.color = Color.argb(90, Color.red(ringColor), Color.green(ringColor), Color.blue(ringColor))
        glowPaint.strokeWidth = size * 0.08f
        canvas.drawCircle(cx, cy, radius, glowPaint)

        // Obsidian core
        canvas.drawCircle(cx, cy, radius, bgPaint)

        // Kick flash overlay
        if (flashProgress > 0.01f) {
            flashPaint.color = Color.argb((140 * flashProgress).toInt().coerceIn(0, 255), 255, 149, 0)
            canvas.drawCircle(cx, cy, radius * (0.65f + 0.35f * flashProgress), flashPaint)
        }

        // Sharp colored status ring
        ringPaint.color = ringColor
        ringPaint.strokeWidth = (size * 0.055f).coerceAtLeast(2.5f)
        canvas.drawCircle(cx, cy, radius, ringPaint)

        // Lightning Bolt (shifts slightly up when ping text is visible)
        val hasLabel = showPingText && badgeText.isNotEmpty()
        val boltScale = if (hasLabel) size * 0.44f else size * 0.58f
        val boltCenterY = if (hasLabel) cy - size * 0.11f else cy
        buildBoltPath(boltOuterPath, cx, boltCenterY, boltScale)
        buildBoltPath(boltInnerPath, cx, boltCenterY, boltScale * 0.72f)
        canvas.drawPath(boltOuterPath, boltOuterPaint)
        canvas.drawPath(boltInnerPath, boltInnerPaint)

        // Live Ping text inside bottom of orb
        if (hasLabel) {
            textPaint.textSize = (size * 0.19f).coerceIn(16f, 34f)
            canvas.drawText(badgeText, cx, cy + size * 0.30f, textPaint)
        }

        // Subtle cyan lock dot on top-right rim when position is locked
        if (isLocked) {
            val dotX = cx + radius * 0.70f
            val dotY = cy - radius * 0.70f
            val dotR = (size * 0.085f).coerceAtLeast(4f)
            canvas.drawCircle(dotX, dotY, dotR + 2f, bgPaint)
            canvas.drawCircle(dotX, dotY, dotR, lockPaint)
        }
    }

    private fun buildBoltPath(path: Path, cx: Float, cy: Float, s: Float) {
        path.reset()
        path.moveTo(cx + s * 0.08f, cy - s * 0.50f)
        path.lineTo(cx - s * 0.34f, cy + s * 0.06f)
        path.lineTo(cx - s * 0.03f, cy + s * 0.06f)
        path.lineTo(cx - s * 0.14f, cy + s * 0.50f)
        path.lineTo(cx + s * 0.34f, cy - s * 0.08f)
        path.lineTo(cx + s * 0.03f, cy - s * 0.08f)
        path.close()
    }
}

class FloatingOverlayController(
    private val context: Context,
    private val onKickTap: () -> Unit,
    private val onDoubleTapOpenApp: () -> Unit,
    private val onToggleLock: (Boolean) -> Unit
) {
    private val windowManager = context.getSystemService(Context.WINDOW_SERVICE) as WindowManager
    private val mainHandler = Handler(Looper.getMainLooper())

    private var bubbleView: BubbleOrbView? = null
    private var layoutParams: WindowManager.LayoutParams? = null
    private var isAttached = false

    private var snapAnimator: ValueAnimator? = null
    private var flashAnimator: ValueAnimator? = null
    private var lastTapTimeMs = 0L

    private var latestStatus: EngineStatus = EngineStatus.CONNECTING
    private var latestPingMs: Int = 0

    private val dimRunnable = Runnable {
        val v = bubbleView ?: return@Runnable
        if (!isAttached) return@Runnable
        if (BoostPrefs.isFloatingAutoDim(context)) {
            val baseAlpha = BoostPrefs.getFloatingOpacity(context) / 100f
            val dimAlpha = (baseAlpha * 0.45f).coerceAtLeast(0.18f)
            v.animate().alpha(dimAlpha).setDuration(350L).start()
        }
    }

    fun showOrUpdate() {
        mainHandler.post {
            if (!BoostPrefs.isFloatingEnabled(context) || !canDraw()) {
                hideInternal()
                return@post
            }
            if (!isAttached) {
                attachInternal()
            } else {
                applyPrefsInternal()
            }
        }
    }

    fun updateTelemetry(status: EngineStatus, pingMs: Int, triggerPulse: Boolean = false) {
        latestStatus = status
        latestPingMs = pingMs
        mainHandler.post {
            val v = bubbleView ?: return@post
            if (!isAttached) return@post
            applyVisualState(v)
            if (triggerPulse || status == EngineStatus.KICK || status == EngineStatus.DROP) {
                brightenAndScheduleDim()
                playKickPulse(v)
            }
        }
    }

    fun onConfigurationChanged() {
        mainHandler.post {
            val v = bubbleView ?: return@post
            val lp = layoutParams ?: return@post
            if (!isAttached) return@post
            clampPosition(lp)
            if (BoostPrefs.isFloatingSnapEdge(context)) {
                val screenW = getScreenWidth()
                val margin = dpToPx(8)
                lp.x = if (lp.x + lp.width / 2 < screenW / 2) margin else (screenW - lp.width - margin).coerceAtLeast(margin)
            }
            try {
                windowManager.updateViewLayout(v, lp)
            } catch (_: Exception) {}
        }
    }

    fun resetPositionToDefault() {
        BoostPrefs.resetFloatingPos(context)
        mainHandler.post {
            val v = bubbleView ?: return@post
            val lp = layoutParams ?: return@post
            if (!isAttached) return@post
            val margin = dpToPx(10)
            lp.x = (getScreenWidth() - lp.width - margin).coerceAtLeast(margin)
            lp.y = (getScreenHeight() * 0.36f).toInt()
            clampPosition(lp)
            try {
                windowManager.updateViewLayout(v, lp)
            } catch (_: Exception) {}
            brightenAndScheduleDim()
        }
    }

    fun hide() {
        mainHandler.post { hideInternal() }
    }

    private fun canDraw(): Boolean = Settings.canDrawOverlays(context)

    @SuppressLint("ClickableViewAccessibility")
    private fun attachInternal() {
        if (isAttached) return
        val sizePx = dpToPx(BoostPrefs.getFloatingSizeDp(context))
        val screenW = getScreenWidth()
        val screenH = getScreenHeight()
        val margin = dpToPx(10)

        val savedX = BoostPrefs.getFloatingPosX(context)
        val savedY = BoostPrefs.getFloatingPosY(context)
        val initX = if (savedX >= 0) savedX else (screenW - sizePx - margin).coerceAtLeast(margin)
        val initY = if (savedY >= 0) savedY else (screenH * 0.36f).toInt()

        val overlayType = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY
        } else {
            @Suppress("DEPRECATION")
            WindowManager.LayoutParams.TYPE_PHONE
        }

        val lp = WindowManager.LayoutParams(
            sizePx,
            sizePx,
            overlayType,
            WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL,
            PixelFormat.TRANSLUCENT
        ).apply {
            gravity = Gravity.TOP or Gravity.START
            x = initX
            y = initY
        }
        clampPosition(lp)

        val view = BubbleOrbView(context).apply {
            alpha = BoostPrefs.getFloatingOpacity(context) / 100f
        }
        applyVisualState(view)

        val touchSlop = ViewConfiguration.get(context).scaledTouchSlop
        var startRawX = 0f
        var startRawY = 0f
        var startX = 0
        var startY = 0
        var isDragging = false
        var longPressFired = false

        val longPressRunnable = Runnable {
            if (!isDragging && isAttached) {
                longPressFired = true
                val nextLocked = !BoostPrefs.isFloatingLocked(context)
                BoostPrefs.setFloatingLocked(context, nextLocked)
                view.isLocked = nextLocked
                vibrateLight(35L)
                onToggleLock(nextLocked)
                brightenAndScheduleDim()
            }
        }

        view.setOnTouchListener { _, event ->
            when (event.actionMasked) {
                MotionEvent.ACTION_DOWN -> {
                    snapAnimator?.cancel()
                    brightenAndScheduleDim()
                    startRawX = event.rawX
                    startRawY = event.rawY
                    startX = lp.x
                    startY = lp.y
                    isDragging = false
                    longPressFired = false
                    mainHandler.removeCallbacks(longPressRunnable)
                    mainHandler.postDelayed(longPressRunnable, 600L)
                    true
                }
                MotionEvent.ACTION_MOVE -> {
                    val dx = (event.rawX - startRawX).toInt()
                    val dy = (event.rawY - startRawY).toInt()
                    if (!isDragging && (abs(dx) > touchSlop || abs(dy) > touchSlop)) {
                        isDragging = true
                        mainHandler.removeCallbacks(longPressRunnable)
                    }
                    if (isDragging && !BoostPrefs.isFloatingLocked(context)) {
                        lp.x = startX + dx
                        lp.y = startY + dy
                        clampPosition(lp)
                        try {
                            windowManager.updateViewLayout(view, lp)
                        } catch (_: Exception) {}
                    }
                    true
                }
                MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                    mainHandler.removeCallbacks(longPressRunnable)
                    if (isDragging) {
                        if (!BoostPrefs.isFloatingLocked(context)) {
                            if (BoostPrefs.isFloatingSnapEdge(context)) {
                                snapToNearestEdge(view, lp)
                            } else {
                                BoostPrefs.setFloatingPos(context, lp.x, lp.y)
                            }
                        }
                    } else if (!longPressFired && event.actionMasked == MotionEvent.ACTION_UP) {
                        val nowMs = System.currentTimeMillis()
                        if (nowMs - lastTapTimeMs <= 280L) {
                            lastTapTimeMs = 0L
                            onDoubleTapOpenApp()
                        } else {
                            lastTapTimeMs = nowMs
                            vibrateLight(22L)
                            playKickPulse(view)
                            onKickTap()
                        }
                    }
                    brightenAndScheduleDim()
                    true
                }
                else -> false
            }
        }

        try {
            windowManager.addView(view, lp)
            bubbleView = view
            layoutParams = lp
            isAttached = true
            brightenAndScheduleDim()
        } catch (_: Exception) {
            bubbleView = null
            layoutParams = null
            isAttached = false
        }
    }

    private fun applyPrefsInternal() {
        val v = bubbleView ?: return
        val lp = layoutParams ?: return
        val sizePx = dpToPx(BoostPrefs.getFloatingSizeDp(context))
        lp.width = sizePx
        lp.height = sizePx
        clampPosition(lp)
        v.animate().cancel()
        v.alpha = BoostPrefs.getFloatingOpacity(context) / 100f
        applyVisualState(v)
        try {
            windowManager.updateViewLayout(v, lp)
        } catch (_: Exception) {}
        brightenAndScheduleDim()
    }

    private fun applyVisualState(view: BubbleOrbView) {
        view.showPingText = BoostPrefs.isFloatingShowPing(context)
        view.isLocked = BoostPrefs.isFloatingLocked(context)
        view.ringColor = when (latestStatus) {
            EngineStatus.FAST -> Color.parseColor("#00FF9D")
            EngineStatus.SLOW -> Color.parseColor("#FFD000")
            EngineStatus.KICK -> Color.parseColor("#FF9500")
            EngineStatus.DROP -> Color.parseColor("#FF2E63")
            EngineStatus.PAUSED -> Color.parseColor("#00E5FF")
            EngineStatus.CONNECTING -> Color.parseColor("#FF6A00")
            EngineStatus.STOPPED -> Color.parseColor("#9BA3BA")
        }
        view.badgeText = when (latestStatus) {
            EngineStatus.KICK -> "KICK"
            EngineStatus.DROP -> "DROP"
            EngineStatus.PAUSED -> "OFF"
            else -> if (latestPingMs > 0) "${latestPingMs}ms" else "..."
        }
    }

    private fun snapToNearestEdge(view: BubbleOrbView, lp: WindowManager.LayoutParams) {
        val screenW = getScreenWidth()
        val margin = dpToPx(8)
        val targetX = if (lp.x + lp.width / 2 < screenW / 2) margin else (screenW - lp.width - margin).coerceAtLeast(margin)
        snapAnimator?.cancel()
        snapAnimator = ValueAnimator.ofInt(lp.x, targetX).apply {
            duration = 220L
            interpolator = DecelerateInterpolator()
            addUpdateListener { anim ->
                if (!isAttached) return@addUpdateListener
                lp.x = anim.animatedValue as Int
                try {
                    windowManager.updateViewLayout(view, lp)
                } catch (_: Exception) {}
            }
            start()
        }
        BoostPrefs.setFloatingPos(context, targetX, lp.y)
    }

    private fun playKickPulse(view: BubbleOrbView) {
        flashAnimator?.cancel()
        flashAnimator = ValueAnimator.ofFloat(1f, 0f).apply {
            duration = 420L
            addUpdateListener { anim ->
                val p = anim.animatedValue as Float
                view.flashProgress = p
                val sc = 1.0f + 0.14f * p
                view.scaleX = sc
                view.scaleY = sc
            }
            start()
        }
    }

    private fun brightenAndScheduleDim() {
        mainHandler.removeCallbacks(dimRunnable)
        val v = bubbleView ?: return
        if (!isAttached) return
        val baseAlpha = BoostPrefs.getFloatingOpacity(context) / 100f
        v.animate().cancel()
        v.alpha = baseAlpha
        if (BoostPrefs.isFloatingAutoDim(context)) {
            mainHandler.postDelayed(dimRunnable, 4000L)
        }
    }

    private fun hideInternal() {
        mainHandler.removeCallbacksAndMessages(null)
        snapAnimator?.cancel()
        flashAnimator?.cancel()
        if (isAttached && bubbleView != null) {
            try {
                windowManager.removeView(bubbleView)
            } catch (_: Exception) {}
        }
        bubbleView = null
        layoutParams = null
        isAttached = false
    }

    private fun clampPosition(lp: WindowManager.LayoutParams) {
        val screenW = getScreenWidth()
        val screenH = getScreenHeight()
        val maxX = (screenW - lp.width).coerceAtLeast(0)
        val maxY = (screenH - lp.height - dpToPx(24)).coerceAtLeast(0)
        lp.x = lp.x.coerceIn(0, maxX)
        lp.y = lp.y.coerceIn(dpToPx(24), maxY.coerceAtLeast(dpToPx(24)))
    }

    private fun getScreenWidth(): Int = context.resources.displayMetrics.widthPixels
    private fun getScreenHeight(): Int = context.resources.displayMetrics.heightPixels
    private fun dpToPx(dp: Int): Int = (dp * context.resources.displayMetrics.density).toInt()

    @Suppress("DEPRECATION")
    private fun vibrateLight(ms: Long) {
        if (!BoostPrefs.isHapticEnabled(context)) return
        try {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
                val vm = context.getSystemService(Context.VIBRATOR_MANAGER_SERVICE) as VibratorManager
                vm.defaultVibrator.vibrate(VibrationEffect.createOneShot(ms, VibrationEffect.DEFAULT_AMPLITUDE))
            } else if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
                val vib = context.getSystemService(Context.VIBRATOR_SERVICE) as Vibrator
                vib.vibrate(VibrationEffect.createOneShot(ms, VibrationEffect.DEFAULT_AMPLITUDE))
            } else {
                val vib = context.getSystemService(Context.VIBRATOR_SERVICE) as Vibrator
                vib.vibrate(ms)
            }
        } catch (_: Exception) {}
    }
}
