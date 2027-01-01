package com.Obscrum.pchwmonitor.ui.alerts

import android.Manifest
import android.os.Build
import android.net.Uri
import android.media.RingtoneManager
import android.content.Intent
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.Obscrum.pchwmonitor.service.TempAlarm

@Composable
fun AlertsScreen(onNeedBackground: () -> Unit, onNoAlarms: () -> Unit = {}) {
    val context = LocalContext.current
    val ask = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) {}
    val enable = {
        if (Build.VERSION.SDK_INT >= 33) ask.launch(Manifest.permission.POST_NOTIFICATIONS)
        onNeedBackground()
    }
    Column(
        Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        Text("Alerts", fontSize = 40.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(top = 40.dp, start = 16.dp))
        LimitCard("cpu", "CPU", 80, enable, onNoAlarms)
        LimitCard("gpu", "GPU", 83, enable, onNoAlarms)
        SoundCard()
        Text(
            "A permanent notification keeps " +
                "watching in the background. Swiping the app out of recent apps can stop it.",
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        OutlinedButton(
            onClick = {
                enable()
                TempAlarm.ring(context, "Test", "This is how the alarm sounds", 99)
            },
            modifier = Modifier.fillMaxWidth(),
        ) { Text("Test alarm") }
        OutlinedButton(onClick = { TempAlarm.stop() }, modifier = Modifier.fillMaxWidth()) { Text("Stop sound") }
    }
}

@Composable
private fun LimitCard(key: String, label: String, default: Int, onEnable: () -> Unit, onNoAlarms: () -> Unit) {
    val prefs = TempAlarm.prefs(LocalContext.current)
    var on by remember { mutableStateOf(prefs.getBoolean("${key}On", false)) }
    var limit by remember { mutableStateOf(prefs.getInt("${key}Limit", default)) }
    fun move(by: Int) {
        limit = (limit + by).coerceIn(40, 105)
        prefs.edit().putInt("${key}Limit", limit).apply()
    }
    Column(
        Modifier
            .fillMaxWidth()
            .background(MaterialTheme.colorScheme.surfaceContainer, RoundedCornerShape(22.dp))
            .padding(16.dp),
    ) {
        Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
            Text("$label alarm", fontSize = 18.sp, fontWeight = FontWeight.SemiBold, modifier = Modifier.weight(1f))
            Switch(checked = on, onCheckedChange = {
                on = it
                prefs.edit().putBoolean("${key}On", it).apply()
                if (it) {
                    onEnable()
                } else if (!prefs.getBoolean("cpuOn", false) && !prefs.getBoolean("gpuOn", false)) {
                    onNoAlarms()
                }
            })
        }
        Row(
            Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            FilledTonalButton(onClick = { move(-1) }) { Text("−", fontSize = 22.sp) }
            Text("$limit°C", fontSize = 40.sp, fontWeight = FontWeight.Bold)
            FilledTonalButton(onClick = { move(1) }) { Text("+", fontSize = 22.sp) }
        }
    }
}

@Composable
private fun SoundCard() {
    val context = LocalContext.current
    val prefs = TempAlarm.prefs(context)
    var sound by remember { mutableStateOf(prefs.getString("sound", null)) }
    var vibrate by remember { mutableStateOf(prefs.getBoolean("vibrate", true)) }
    var hold by remember { mutableStateOf(prefs.getInt("hold", 10)) }
    var snooze by remember { mutableStateOf(prefs.getInt("snooze", 5)) }
    val picker = rememberLauncherForActivityResult(ActivityResultContracts.StartActivityForResult()) { result ->
        @Suppress("DEPRECATION")
        val uri = result.data?.getParcelableExtra<Uri>(RingtoneManager.EXTRA_RINGTONE_PICKED_URI)
        if (uri != null) {
            sound = uri.toString()
            prefs.edit().putString("sound", sound).apply()
        }
    }
    val soundName = sound?.let { RingtoneManager.getRingtone(context, Uri.parse(it))?.getTitle(context) }
    Column(
        Modifier
            .fillMaxWidth()
            .background(MaterialTheme.colorScheme.surfaceContainer, RoundedCornerShape(22.dp))
            .padding(16.dp),
    ) {
        OutlinedButton(
            onClick = {
                picker.launch(
                    Intent(RingtoneManager.ACTION_RINGTONE_PICKER)
                        .putExtra(RingtoneManager.EXTRA_RINGTONE_TYPE, RingtoneManager.TYPE_ALARM)
                        .putExtra(RingtoneManager.EXTRA_RINGTONE_SHOW_SILENT, false),
                )
            },
            modifier = Modifier.fillMaxWidth(),
        ) { Text("Alarm sound: ${soundName ?: "System alarm"}") }
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text("Vibrate", modifier = Modifier.weight(1f))
            Switch(checked = vibrate, onCheckedChange = {
                vibrate = it
                prefs.edit().putBoolean("vibrate", it).apply()
            })
        }
        OutlinedButton(
            onClick = {
                hold = if (hold >= 30) 5 else if (hold == 5) 10 else 30
                prefs.edit().putInt("hold", hold).apply()
            },
            modifier = Modifier.fillMaxWidth(),
        ) { Text("Must stay hot for: $hold seconds") }
        OutlinedButton(
            onClick = {
                snooze = if (snooze >= 15) 1 else if (snooze == 1) 5 else 15
                prefs.edit().putInt("snooze", snooze).apply()
            },
            modifier = Modifier.fillMaxWidth(),
        ) { Text("Snooze: $snooze minutes") }
    }
}
