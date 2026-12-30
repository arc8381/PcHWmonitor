package com.Obscrum.pchwmonitor.ui.alerts

import android.Manifest
import android.os.Build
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
fun AlertsScreen(onNeedBackground: () -> Unit) {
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
        LimitCard("cpu", "CPU", 80, enable)
        LimitCard("gpu", "GPU", 83, enable)
        Text(
            "Rings after 10 seconds above the limit, then waits 5 minutes. A permanent notification keeps " +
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
private fun LimitCard(key: String, label: String, default: Int, onEnable: () -> Unit) {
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
                if (it) onEnable()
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
