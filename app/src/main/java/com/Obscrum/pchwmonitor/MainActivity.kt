package com.Obscrum.pchwmonitor

import com.Obscrum.pchwmonitor.service.TempAlarm
import com.Obscrum.pchwmonitor.data.network.Presence
import android.os.Bundle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.appcompat.app.AppCompatActivity
import androidx.appcompat.app.AppCompatDelegate
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.core.os.LocaleListCompat
import androidx.lifecycle.viewmodel.compose.viewModel
import com.Obscrum.pchwmonitor.ui.navigation.AppNavHost
import com.Obscrum.pchwmonitor.ui.theme.PcHWMonitorTheme

class MainActivity : AppCompatActivity() {
    override fun onStart() {
        super.onStart()
        report(hidden = false)
    }

    override fun onStop() {
        super.onStop()
        report(hidden = true)
    }

    private fun report(hidden: Boolean) {
        val prefs = TempAlarm.prefs(this)
        fun limit(key: String, default: Int) =
            if (prefs.getBoolean("${key}On", false)) prefs.getInt("${key}Limit", default) else null
        Presence.update(hidden, limit("cpu", 80), limit("gpu", 83))
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        setContent {
            val viewModel: MonitorViewModel = viewModel()
            val settings by viewModel.settings.collectAsState()
            val customBackgroundBitmap by viewModel.customBackgroundBitmap.collectAsState()
            LaunchedEffect(settings.language) {
                applyLanguage(settings.language)
            }
            PcHWMonitorTheme(
                themeMode = settings.theme,
                paletteId = settings.themePaletteId,
                customBackgroundEnabled = settings.customBackgroundEnabled,
                customBackgroundBitmap = customBackgroundBitmap,
            ) {
                AppNavHost(viewModel = viewModel)
            }
        }
    }

    private fun applyLanguage(language: String?) {
        val current = AppCompatDelegate.getApplicationLocales().toLanguageTags()
        val target = language ?: ""
        if (target == current) return
        if (target.isEmpty()) {
            AppCompatDelegate.setApplicationLocales(LocaleListCompat.getEmptyLocaleList())
        } else {
            AppCompatDelegate.setApplicationLocales(LocaleListCompat.forLanguageTags(target))
        }
    }
}
