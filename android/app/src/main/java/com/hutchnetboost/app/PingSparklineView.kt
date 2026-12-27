package com.hutchnetboost.app

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.Path
import android.graphics.Shader
import android.util.AttributeSet
import android.view.View

class PingSparklineView @JvmOverloads constructor(
    context: Context,
    attrs: AttributeSet? = null,
    defStyleAttr: Int = 0
) : View(context, attrs, defStyleAttr) {

    private var samples: List<Int> = emptyList()
    private val linePath = Path()
    private val fillPath = Path()

    private val gridPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.parseColor("#22263A")
        strokeWidth = 1.5f
        style = Paint.Style.STROKE
    }

    private val linePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.parseColor("#FF6A00")
        strokeWidth = 4.5f
        style = Paint.Style.STROKE
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
    }

    private val fillPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.FILL
    }

    private val dotGlowPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.FILL
    }

    private val dotCorePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.FILL
    }

    private val labelPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.parseColor("#6E7794")
        textSize = 24f
    }

    fun setSamples(newSamples: List<Int>) {
        samples = newSamples
        invalidate()
    }

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        val w = width.toFloat()
        val h = height.toFloat()
        if (w <= 0f || h <= 0f) return

        val padL = 8f
        val padR = 14f
        val padT = 14f
        val padB = 12f
        val chartW = (w - padL - padR).coerceAtLeast(1f)
        val chartH = (h - padT - padB).coerceAtLeast(1f)

        // Subtle horizontal guide lines
        canvas.drawLine(padL, padT, w - padR, padT, gridPaint)
        canvas.drawLine(padL, padT + chartH * 0.5f, w - padR, padT + chartH * 0.5f, gridPaint)
        canvas.drawLine(padL, h - padB, w - padR, h - padB, gridPaint)

        if (samples.isEmpty()) {
            labelPaint.textSize = 11f * resources.displayMetrics.density
            canvas.drawText("Waiting for live latency telemetry...", padL + 6f, h * 0.55f, labelPaint)
            return
        }

        val maxVal = (samples.maxOrNull() ?: 300).coerceAtLeast(250).toFloat()
        val minVal = samples.filter { it > 0 }.minOrNull() ?: 0
        val count = samples.size
        val stepX = if (count > 1) chartW / (count - 1) else 0f

        linePath.reset()
        fillPath.reset()

        var lastX = padL
        var lastY = h - padB
        for (i in 0 until count) {
            val v = samples[i].toFloat().coerceIn(0f, maxVal)
            val x = if (count > 1) padL + i * stepX else padL + chartW * 0.5f
            val y = h - padB - (v / maxVal) * chartH
            if (i == 0) {
                linePath.moveTo(x, y)
                fillPath.moveTo(x, h - padB)
                fillPath.lineTo(x, y)
            } else {
                linePath.lineTo(x, y)
                fillPath.lineTo(x, y)
            }
            lastX = x
            lastY = y
        }
        fillPath.lineTo(lastX, h - padB)
        fillPath.close()

        val latest = samples.last()
        val accentColor = when {
            latest == 0 -> Color.parseColor("#FF2E63")
            latest > 600 -> Color.parseColor("#FF9500")
            latest > 350 -> Color.parseColor("#FFD000")
            else -> Color.parseColor("#00FF9D")
        }

        linePaint.color = accentColor
        fillPaint.shader = LinearGradient(
            0f, padT, 0f, h - padB,
            Color.argb(72, Color.red(accentColor), Color.green(accentColor), Color.blue(accentColor)),
            Color.argb(0, Color.red(accentColor), Color.green(accentColor), Color.blue(accentColor)),
            Shader.TileMode.CLAMP
        )

        if (count > 1) {
            canvas.drawPath(fillPath, fillPaint)
            canvas.drawPath(linePath, linePaint)
        }

        dotGlowPaint.color = Color.argb(95, Color.red(accentColor), Color.green(accentColor), Color.blue(accentColor))
        dotCorePaint.color = accentColor
        canvas.drawCircle(lastX, lastY, 10f, dotGlowPaint)
        canvas.drawCircle(lastX, lastY, 5f, dotCorePaint)

        labelPaint.textSize = 9.5f * resources.displayMetrics.density
        canvas.drawText("PEAK ${maxVal.toInt()}ms  •  MIN ${minVal}ms", padL + 4f, padT + 10f * resources.displayMetrics.density, labelPaint)
    }
}
