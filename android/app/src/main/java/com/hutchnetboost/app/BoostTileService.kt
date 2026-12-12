package com.hutchnetboost.app

import android.content.Intent
import android.os.Build
import android.service.quicksettings.Tile
import android.service.quicksettings.TileService
import androidx.core.content.ContextCompat

class BoostTileService : TileService() {

    override fun onStartListening() {
        super.onStartListening()
        syncTileState()
    }

    override fun onClick() {
        super.onClick()
        val running = BoostState.uiState.value.isRunning
        if (running) {
            startService(Intent(this, BoostService::class.java).apply {
                action = BoostService.ACTION_STOP
            })
        } else {
            try {
                ContextCompat.startForegroundService(this, Intent(this, BoostService::class.java).apply {
                    action = BoostService.ACTION_START
                })
            } catch (_: Exception) {}
        }
        syncTileState(!running)
    }

    private fun syncTileState(overrideRunning: Boolean? = null) {
        val tile = qsTile ?: return
        val state = BoostState.uiState.value
        val active = overrideRunning ?: state.isRunning

        tile.state = if (active) Tile.STATE_ACTIVE else Tile.STATE_INACTIVE
        tile.label = "HutchBoost"
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            tile.subtitle = if (active) {
                if (state.lastPingMs > 0) "${state.lastPingMs}ms" else "Active"
            } else {
                "Off"
            }
        }
        tile.updateTile()
    }
}
