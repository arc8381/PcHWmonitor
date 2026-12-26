package com.Obscrum.pchwmonitor.ui.dashboard

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.Obscrum.pchwmonitor.domain.model.SystemStatus
import kotlinx.coroutines.delay

private val Cool = Color(0xFF2FBF71)
private val Warm = Color(0xFFF2B720)
private val Hot = Color(0xFFFF5449)
private val Blue = Color(0xFF3E91FF)

private const val SAMPLES = 120 // 60 s at one sample every 500 ms

private fun tempColor(t: Float?): Color = when {
    t == null || t < 60f -> Cool
    t < 80f -> Warm
    else -> Hot
}

private data class History(
    val cpu: List<Float> = emptyList(),
    val gpu: List<Float> = emptyList(),
    val ram: List<Float> = emptyList(),
    val net: List<Float> = emptyList(),
)

private fun List<Float>.push(v: Float?): List<Float> = if (v == null) this else (this + v).takeLast(SAMPLES)

private fun n(v: Float?, unit: String): String = if (v == null) "--" else "${v.toInt()}$unit"

private fun ghz(mhz: Float?): String =
    if (mhz == null) "--" else String.format(java.util.Locale.US, "%.2f GHz", mhz / 1000f)

@Composable
fun OneUiDashboard(
    status: SystemStatus?,
    title: String,
    connectionLabel: String,
    connected: Boolean,
    landscape: Boolean,
    modifier: Modifier = Modifier,
) {
    val latest by rememberUpdatedState(status)
    var history by remember(title) { mutableStateOf(History()) }
    LaunchedEffect(title) {
        while (true) {
            latest?.let { s ->
                history = History(
                    cpu = history.cpu.push(s.cpu?.tempC),
                    gpu = history.gpu.push(s.gpu?.tempC),
                    ram = history.ram.push(s.ram?.usagePct),
                    net = history.net.push(s.net?.downloadMbPerSec),
                )
            }
            delay(500)
        }
    }

    val view = LocalView.current
    DisposableEffect(landscape) {
        view.keepScreenOn = landscape
        onDispose { view.keepScreenOn = false }
    }

    val cpu = status?.cpu
    val gpu = status?.gpu
    val ram = status?.ram
    val disk = status?.disk
    val net = status?.net
    fun fans(prefix: String) = status?.fans.orEmpty().filter { it.label?.startsWith(prefix) == true }
    val caseFans = status?.fans.orEmpty().filter { it.label?.contains("Case") == true }
    fun gb(mb: Float?) = if (mb == null) "--" else "${(mb / 1024f).toInt()}"

    val cpuTile: @Composable (Modifier) -> Unit = { m ->
        TempTile(
            cpu?.name?.removePrefix("AMD ") ?: "CPU", cpu?.tempC, history.cpu,
            listOf(
                "Usage" to n(cpu?.usagePct, "%"), "Clock" to ghz(cpu?.clockMhz),
                "Power" to n(cpu?.powerW, " W"), "Fan" to n(fans("CPU").firstOrNull()?.rpm, " rpm"),
            ), m,
        )
    }
    val gpuTile: @Composable (Modifier) -> Unit = { m ->
        TempTile(
            gpu?.name?.let(::shortGpuName) ?: "GPU", gpu?.tempC, history.gpu,
            listOf(
                "Usage" to n(gpu?.usagePct, "%"), "Clock" to ghz(gpu?.coreClockMhz),
                "Power" to n(gpu?.powerW, " W"), "Fan" to n(fans("GPU").firstOrNull()?.rpm, " rpm"),
            ), m,
        )
    }
    val memory: @Composable (Modifier) -> Unit = { m ->
        Block("Memory", m) {
            Line("${n(ram?.usedGb, "")} of ${n(ram?.totalGb, " GB")}", n(ram?.usagePct, "%"))
            Line("Speed", n(ram?.clockMhz, " MT/s"))
            Graph(history.ram, Warm, 100f)
            Line("Graphics", "${gb(gpu?.vramUsedMb)} of ${gb(gpu?.vramTotalMb)} GB")
        }
    }
    val network: @Composable (Modifier) -> Unit = { m ->
        Block("Network", m) {
            Line("Download", formatSpeed(net?.downloadMbPerSec))
            Line("Upload", formatSpeed(net?.uploadMbPerSec))
            Graph(history.net, Blue, (history.net.maxOrNull() ?: 0f).coerceAtLeast(0.1f) * 1.2f)
        }
    }
    val storage: @Composable (Modifier) -> Unit = { m ->
        Block("Storage", m) {
            Line("Space used", n(disk?.usagePct, "%"))
            disk?.drives.orEmpty().forEach { d ->
                Text(
                    text = listOfNotNull(d.letters, d.name).joinToString("  "),
                    fontSize = 13.sp, fontWeight = FontWeight.SemiBold,
                    maxLines = 1, overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.padding(top = 8.dp),
                )
                Line("Read", formatSpeed(d.readMbPerSec))
                Line("Write", formatSpeed(d.writeMbPerSec))
            }
        }
    }
    val cooling: @Composable (Modifier) -> Unit = { m ->
        Block("Case fans", m) {
            caseFans.forEach { Line(it.label?.removeSuffix(" Case Fan") ?: "Fan", n(it.rpm, " rpm")) }
        }
    }

    val dot = if (connected) Cool else Hot
    if (landscape) {
        Column(modifier.fillMaxSize().padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Row(Modifier.fillMaxWidth().padding(horizontal = 6.dp), horizontalArrangement = Arrangement.SpaceBetween) {
                Text(title, fontSize = 20.sp, fontWeight = FontWeight.Bold)
                Text("● $connectionLabel", fontSize = 13.sp, color = dot)
            }
            Row(Modifier.fillMaxWidth().weight(1f), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                val column = Modifier.weight(1f).fillMaxHeight()
                // Each column scrolls on its own only if a small screen can't fit it.
                Column(column.verticalScroll(rememberScrollState())) { cpuTile(Modifier.fillMaxWidth()) }
                Column(column.verticalScroll(rememberScrollState())) { gpuTile(Modifier.fillMaxWidth()) }
                Column(column.verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    memory(Modifier.fillMaxWidth())
                    network(Modifier.fillMaxWidth())
                }
                Column(column.verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    storage(Modifier.fillMaxWidth())
                    cooling(Modifier.fillMaxWidth())
                }
            }
        }
    } else {
        Column(
            modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(horizontal = 16.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Column(Modifier.padding(start = 8.dp, top = 56.dp, bottom = 16.dp)) {
                Text(title, fontSize = 40.sp, fontWeight = FontWeight.Bold)
                Text("● $connectionLabel", fontSize = 15.sp, color = dot)
            }
            status?.error?.let { Text(it, color = Hot) }
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                cpuTile(Modifier.weight(1f))
                gpuTile(Modifier.weight(1f))
            }
            memory(Modifier.fillMaxWidth())
            storage(Modifier.fillMaxWidth())
            network(Modifier.fillMaxWidth())
            if (caseFans.isNotEmpty()) cooling(Modifier.fillMaxWidth())
            status?.fps?.let { f ->
                Block(f.name ?: "Frame rate", Modifier.fillMaxWidth()) {
                    Line("FPS", n(f.current, ""))
                    Line("Average", n(f.avg, ""))
                    Line("1% low", n(f.onePercentLow, ""))
                }
            }
            Column(Modifier.height(8.dp)) {}
        }
    }
}

@Composable
private fun Block(title: String, modifier: Modifier, content: @Composable ColumnScope.() -> Unit) {
    Column(
        modifier
            .background(MaterialTheme.colorScheme.surfaceContainer, RoundedCornerShape(26.dp))
            .padding(16.dp),
    ) {
        Text(
            title, fontSize = 16.sp, fontWeight = FontWeight.SemiBold,
            maxLines = 1, overflow = TextOverflow.Ellipsis,
            modifier = Modifier.padding(bottom = 6.dp),
        )
        content()
    }
}

@Composable
private fun TempTile(
    title: String,
    temp: Float?,
    points: List<Float>,
    rows: List<Pair<String, String>>,
    modifier: Modifier,
) {
    Block(title, modifier) {
        Text(n(temp, "°"), fontSize = 40.sp, fontWeight = FontWeight.Bold, color = tempColor(temp))
        Graph(points, tempColor(temp), 100f)
        rows.forEach { Line(it.first, it.second) }
    }
}

@Composable
private fun Line(label: String, value: String) {
    Row(Modifier.fillMaxWidth().padding(vertical = 3.dp), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
        Text(
            label, fontSize = 13.sp, maxLines = 1, overflow = TextOverflow.Ellipsis,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
            modifier = Modifier.weight(1f),
        )
        Text(value, fontSize = 13.sp, fontWeight = FontWeight.SemiBold, maxLines = 1)
    }
}

@Composable
private fun Graph(points: List<Float>, color: Color, max: Float) {
    Canvas(Modifier.fillMaxWidth().height(34.dp).padding(vertical = 3.dp)) {
        if (points.size < 2) return@Canvas
        val step = size.width / (SAMPLES - 1)
        val start = size.width - step * (points.size - 1)
        val line = Path()
        points.forEachIndexed { i, v ->
            val x = start + step * i
            val y = size.height * (1f - (v / max).coerceIn(0f, 1f))
            if (i == 0) line.moveTo(x, y) else line.lineTo(x, y)
        }
        drawPath(line, color, style = Stroke(width = 2.dp.toPx()))
    }
}
