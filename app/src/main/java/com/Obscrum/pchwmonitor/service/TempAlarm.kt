package com.Obscrum.pchwmonitor.service

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.content.Context
import android.content.SharedPreferences
import android.media.AudioAttributes
import android.os.Vibrator
import android.net.Uri
import android.os.Looper
import android.os.Handler
import android.media.MediaPlayer
import android.media.RingtoneManager
import android.os.Build
import android.os.SystemClock
import com.Obscrum.pchwmonitor.domain.model.SystemStatus

/** Rings like an alarm when a temperature stays above the user's limit. */
object TempAlarm {
    private const val CHANNEL = "temp_alarm_2"

    private class Watch(val key: String, val label: String, val defaultLimit: Int) {
        var hotSince = 0L
        var rangAt = 0L
    }

    private val watches = listOf(Watch("cpu", "CPU", 80), Watch("gpu", "GPU", 83))

    private var vibrator: Vibrator? = null

    fun prefs(context: Context): SharedPreferences = context.getSharedPreferences("alerts", Context.MODE_PRIVATE)

    fun check(context: Context, status: SystemStatus?) {
        val prefs = prefs(context)
        val now = SystemClock.elapsedRealtime()
        for (w in watches) {
            val temp = if (w.key == "cpu") status?.cpu?.tempC else status?.gpu?.tempC
            val limit = prefs.getInt("${w.key}Limit", w.defaultLimit)
            if (!prefs.getBoolean("${w.key}On", false) || temp == null || temp < limit) {
                w.hotSince = 0L
                continue
            }
            if (w.hotSince == 0L) w.hotSince = now
            if (now - w.hotSince >= prefs.getInt("hold", 10) * 1000L && (w.rangAt == 0L || now - w.rangAt >= prefs.getInt("snooze", 5) * 60_000L)) {
                w.rangAt = now
                ring(context, w.label, "${temp.toInt()}°C, limit $limit°C", w.key.hashCode())
            }
        }
    }

    private var player: MediaPlayer? = null

    fun stop() {
        player?.release()
        player = null
        vibrator?.cancel()
    }

    private fun play(context: Context) {
        stop()
        if (prefs(context).getBoolean("vibrate", true)) {
            @Suppress("DEPRECATION")
            val v = context.getSystemService(Context.VIBRATOR_SERVICE) as Vibrator
            vibrator = v
            @Suppress("DEPRECATION")
            v.vibrate(longArrayOf(0, 600, 400), 0, AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_ALARM).build())
        }
        val uri = prefs(context).getString("sound", null)?.let(Uri::parse)
            ?: RingtoneManager.getActualDefaultRingtoneUri(context, RingtoneManager.TYPE_ALARM)
            ?: RingtoneManager.getDefaultUri(RingtoneManager.TYPE_RINGTONE)
        player = runCatching {
            MediaPlayer().apply {
                setAudioAttributes(AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_ALARM).build())
                setDataSource(context.applicationContext, uri)
                isLooping = true
                prepare()
                start()
            }
        }.getOrNull()
        Handler(Looper.getMainLooper()).postDelayed({ stop() }, 20_000L)
    }

    fun ring(context: Context, label: String, text: String, id: Int) {
        val manager = context.getSystemService(NotificationManager::class.java)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            val channel = NotificationChannel(CHANNEL, "Temperature alarm", NotificationManager.IMPORTANCE_HIGH)
            channel.setSound(null, null)
            channel.enableVibration(true)
            manager.createNotificationChannel(channel)
        }
        @Suppress("DEPRECATION")
        val builder = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            Notification.Builder(context, CHANNEL)
        } else {
            Notification.Builder(context)
        }
        val notification = builder
            .setSmallIcon(android.R.drawable.ic_dialog_alert)
            .setContentTitle("$label is too hot")
            .setContentText("$text. Rings for 20 seconds.")
            .setCategory(Notification.CATEGORY_ALARM)
            .setAutoCancel(true)
            .build()
        play(context)
        manager.notify(id, notification)
    }
}
