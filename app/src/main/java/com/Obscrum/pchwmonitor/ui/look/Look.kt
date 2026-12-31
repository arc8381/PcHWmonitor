package com.Obscrum.pchwmonitor.ui.look

import android.content.Context
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Slider
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp

/** Card colours and the glass bar, shared by every screen and saved on the phone. */
object Look {
    val cards = listOf("CPU", "GPU", "RAM", "Storage", "Network", "Processes", "Fans")
    val colors = mutableStateMapOf<String, Int>()
    var glass by mutableStateOf(false)
        private set
    private var loaded = false

    private fun prefs(context: Context) = context.getSharedPreferences("look", Context.MODE_PRIVATE)

    fun load(context: Context) {
        if (loaded) return
        loaded = true
        val p = prefs(context)
        cards.forEach { if (p.contains(it)) colors[it] = p.getInt(it, 0) }
        glass = p.getBoolean("glass", false)
    }

    fun color(card: String): Color? = colors[card]?.let { Color(it) }

    fun setColor(context: Context, card: String, color: Color?) {
        if (color == null) {
            colors.remove(card)
            prefs(context).edit().remove(card).apply()
        } else {
            colors[card] = color.toArgb()
            prefs(context).edit().putInt(card, color.toArgb()).apply()
        }
    }

    fun useGlass(context: Context, on: Boolean) {
        glass = on
        prefs(context).edit().putBoolean("glass", on).apply()
    }
}

private val Presets = listOf(
    0xFFFF0000, 0xFFFF7F00, 0xFFFFFF00, 0xFF00FF00, 0xFF00FFFF, 0xFF0000FF,
    0xFF8000FF, 0xFFFF00FF, 0xFFFF0066, 0xFF008000, 0xFF000080, 0xFF800000,
).map { Color(it) }

@Composable
fun LookSettings() {
    val context = LocalContext.current
    var editing by remember { mutableStateOf(Look.cards.first()) }
    Column(Modifier.fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text("Glass navigation bar", modifier = Modifier.weight(1f))
            Switch(checked = Look.glass, onCheckedChange = { Look.useGlass(context, it) })
        }
        Text("Card colors", style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold)
        Row(Modifier.horizontalScroll(rememberScrollState())) {
            Look.cards.forEach { card ->
                TextButton(onClick = { editing = card }) {
                    Text(card, fontWeight = if (card == editing) FontWeight.Bold else FontWeight.Normal)
                }
            }
        }
        Presets.chunked(6).forEach { row ->
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                row.forEach { color ->
                    Box(
                        Modifier
                            .size(40.dp)
                            .background(color, CircleShape)
                            .border(
                                if (Look.color(editing) == color) 3.dp else 1.dp,
                                MaterialTheme.colorScheme.onSurface,
                                CircleShape,
                            )
                            .clickable { Look.setColor(context, editing, color) },
                    )
                }
            }
        }
        Text("Custom $editing color")
        val current = Look.color(editing) ?: Color(0xFF3366CC)
        listOf("R" to current.red, "G" to current.green, "B" to current.blue).forEachIndexed { i, (name, value) ->
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text("$name ${(value * 255).toInt()}", modifier = Modifier.padding(end = 12.dp))
                Slider(value = value, onValueChange = { v ->
                    val next = floatArrayOf(current.red, current.green, current.blue)
                    next[i] = v
                    Look.setColor(context, editing, Color(next[0], next[1], next[2]))
                })
            }
        }
        TextButton(onClick = { Look.setColor(context, editing, null) }) { Text("Use default for $editing") }
    }
}
