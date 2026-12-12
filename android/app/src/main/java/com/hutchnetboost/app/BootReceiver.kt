package com.hutchnetboost.app

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import androidx.core.content.ContextCompat

class BootReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent?) {
        val act = intent?.action ?: return
        if (act == Intent.ACTION_BOOT_COMPLETED || act == Intent.ACTION_MY_PACKAGE_REPLACED) {
            if (BoostPrefs.isAutoBootEnabled(context)) {
                try {
                    val svcIntent = Intent(context, BoostService::class.java).apply {
                        action = BoostService.ACTION_START
                    }
                    ContextCompat.startForegroundService(context, svcIntent)
                } catch (_: Exception) {}
            }
        }
    }
}
