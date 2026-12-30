package com.Obscrum.pchwmonitor.ui.dashboard

import androidx.compose.ui.graphics.lerp
import androidx.compose.material3.LocalContentColor
import androidx.compose.runtime.CompositionLocalProvider
import android.content.Context
import androidx.compose.foundation.clickable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.ui.platform.LocalContext
import androidx.compose.foundation.Canvas
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.Alignment
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.border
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
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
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
private val Violet = Color(0xFF9B7BFF)

private const val SAMPLES = 120 // 60 s at one sample every 500 ms

private val Swatches = listOf(Cool, Color(0xFF06B6D4), Blue, Violet, Color(0xFFEC4899), Color(0xFFF97316))

/** Section name to default swatch index. */
private val Sections = listOf("CPU" to 0, "GPU" to 0, "Memory" to 3, "Download / read" to 2, "Upload / write" to 5)

/** The chosen color applies below 60 °C; warnings keep amber and red. */
private fun tempColor(t: Float?, accent: Color): Color = when {
    t == null || t < 60f -> accent
    t < 80f -> Warm
    else -> Hot
}

private data class History(
    val cpu: List<Float> = emptyList(),
    val gpu: List<Float> = emptyList(),
    val ram: List<Float> = emptyList(),
    val up: List<Float> = emptyList(),
    val net: List<Float> = emptyList(),
)

private fun List<Float>.push(v: Float?): List<Float> = if (v == null) this else (this + v).takeLast(SAMPLES)

private fun n(v: Float?, unit: String): String = if (v == null) "--" else "${v.toInt()}$unit"

private fun vram(usedMb: Float?, totalMb: Float?): String =
    if (usedMb == null || totalMb == null) "--"
    else String.format(java.util.Locale.US, "%.1f/%.0f GB", usedMb / 1024f, totalMb / 1024f)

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
                    up = history.up.push(s.net?.uploadMbPerSec),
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

    val prefs = LocalContext.current.getSharedPreferences("dashboard_colors", Context.MODE_PRIVATE)
    var picks by remember {
        mutableStateOf(Sections.associate { (name, def) -> name to prefs.getInt(name, def).coerceIn(0, Swatches.lastIndex) })
    }
    var showColors by remember { mutableStateOf(false) }
    fun accent(name: String): Color = Swatches[picks[name] ?: 0]
    val cpuColor = accent("CPU")
    val gpuColor = accent("GPU")
    val memoryColor = accent("Memory")
    val downColor = accent("Download / read")
    val upColor = accent("Upload / write")

    val cpu = status?.cpu
    val gpu = status?.gpu
    val ram = status?.ram
    val disk = status?.disk
    val net = status?.net
    fun fans(prefix: String) = status?.fans.orEmpty().filter { it.label?.startsWith(prefix) == true }
    val caseFans = status?.fans.orEmpty().filter { it.label?.contains("Case") == true }

    val cpuTile: @Composable (Modifier) -> Unit = { m ->
        TempTile(
            cpu?.name?.removePrefix("AMD ") ?: "CPU", cpu?.tempC, cpu?.usagePct, history.cpu,
            listOf(
                "Clock" to ghz(cpu?.clockMhz),
                "Power" to n(cpu?.powerW, " W"), "Fan" to n(fans("CPU").firstOrNull()?.rpm, " rpm"),
            ), m, cpuColor, cpu?.loads.orEmpty(),
        )
    }
    val gpuTile: @Composable (Modifier) -> Unit = { m ->
        TempTile(
            gpu?.name?.let(::shortGpuName) ?: "GPU", gpu?.tempC, gpu?.usagePct, history.gpu,
            listOf(
                "Clock" to ghz(gpu?.coreClockMhz),
                "Power" to n(gpu?.powerW, " W"), "VRAM" to vram(gpu?.vramUsedMb, gpu?.vramTotalMb), "Fan" to n(fans("GPU").firstOrNull()?.rpm, " rpm"),
            ), m, gpuColor,
        )
    }
    val memory: @Composable (Modifier) -> Unit = { m ->
        Block("RAM", m, memoryColor) {
            Big(n(ram?.usagePct, "%"), memoryColor, 46)
            Line("Used", "${n(ram?.usedGb?.let { kotlin.math.round(it) }, "")} of ${n(ram?.totalGb?.let { kotlin.math.round(it) }, " GB")}")
            Line("Speed", n(ram?.clockMhz, " MT/s"))
            Graph(history.ram, memoryColor, 100f)
        }
    }
    val network: @Composable (Modifier) -> Unit = { m ->
        Block("Network", m, Blue) {
            Row(Modifier.fillMaxWidth()) {
                Stat("Download", formatSpeed(net?.downloadMbPerSec), downColor, if (landscape) 16 else 32, Modifier.weight(1f))
                Stat("Upload", formatSpeed(net?.uploadMbPerSec), upColor, if (landscape) 16 else 32, Modifier.weight(1f))
            }
            Graph(history.net, downColor, (history.net.maxOrNull() ?: 0f).coerceAtLeast(0.1f) * 1.2f)
            Graph(history.up, upColor, (history.up.maxOrNull() ?: 0f).coerceAtLeast(0.1f) * 1.2f)
        }
    }
    val storage: @Composable (Modifier) -> Unit = { m ->
        Block("Storage", m, Warm) {
            Big(n(disk?.usagePct, "%"), Warm, 46)
            Line("Space used", "all disks")
            disk?.drives.orEmpty().forEach { d ->
                Text(
                    text = listOfNotNull(d.letters, d.name).joinToString("  "),
                    fontSize = 13.sp, fontWeight = FontWeight.SemiBold,
                    maxLines = 1, overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.padding(top = 8.dp),
                )
                val used = d.usedGb
                val total = d.totalGb
                if (used != null && total != null && total > 0f) {
                    val share = (used / total).coerceIn(0f, 1f)
                    Line("${used.toInt()} of ${total.toInt()} GB", "${(share * 100).toInt()}%")
                    Box(Modifier.fillMaxWidth().height(8.dp).background(Color.Gray.copy(alpha = 0.25f), RoundedCornerShape(4.dp))) {
                        Box(Modifier.fillMaxWidth(share).height(8.dp).background(if (share > 0.85f) Warm else memoryColor, RoundedCornerShape(4.dp)))
                    }
                }
                Row(Modifier.fillMaxWidth()) {
                    Stat("Read", formatSpeed(d.readMbPerSec), downColor, if (landscape) 16 else 26, Modifier.weight(1f))
                    Stat("Write", formatSpeed(d.writeMbPerSec), upColor, if (landscape) 16 else 26, Modifier.weight(1f))
                }
            }
        }
    }
    val processes: @Composable (Modifier) -> Unit = { m ->
        Block("Top processes", m) {
            disk?.procs.orEmpty().forEach { p ->
                Line(p.name.removeSuffix(".exe"), "${p.cpuPct}%  ·  ${p.memMb.toInt()} MB")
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
            Row(Modifier.fillMaxWidth().padding(horizontal = 16.dp), horizontalArrangement = Arrangement.SpaceBetween) {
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
                    processes(Modifier.fillMaxWidth())
                }
            }
        }
    } else {
        Column(
            modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(horizontal = 16.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Column(Modifier.padding(start = 16.dp, top = 56.dp, bottom = 16.dp)) {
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
            processes(Modifier.fillMaxWidth())
            if (caseFans.isNotEmpty()) cooling(Modifier.fillMaxWidth())
            status?.fps?.let { f ->
                Block(f.name ?: "Frame rate", Modifier.fillMaxWidth()) {
                    Line("FPS", n(f.current, ""))
                    Line("Average", n(f.avg, ""))
                    Line("1% low", n(f.onePercentLow, ""))
                }
            }
            Block("Colors", Modifier.fillMaxWidth()) {
                Text(
                    if (showColors) "Hide" else "Change colors",
                    fontSize = 15.sp, fontWeight = FontWeight.SemiBold,
                    color = MaterialTheme.colorScheme.primary,
                    modifier = Modifier.fillMaxWidth().clickable { showColors = !showColors }.padding(vertical = 10.dp),
                )
                if (showColors) {
                    Sections.forEach { (name, _) ->
                        Text(name, fontSize = 13.sp, modifier = Modifier.padding(top = 8.dp))
                        Row(horizontalArrangement = Arrangement.spacedBy(12.dp), modifier = Modifier.padding(top = 6.dp)) {
                            Swatches.forEachIndexed { i, color ->
                                val ring = if (picks[name] == i) MaterialTheme.colorScheme.onSurface else Color.Transparent
                                Box(
                                    Modifier.size(36.dp)
                                        .border(3.dp, ring, CircleShape)
                                        .padding(6.dp)
                                        .background(color, CircleShape)
                                        .clickable {
                                            picks = picks + (name to i)
                                            prefs.edit().putInt(name, i).apply()
                                        },
                                )
                            }
                        }
                    }
                }
            }
            Column(Modifier.height(8.dp)) {}
        }
    }
}

@Composable
private fun Block(
    title: String,
    modifier: Modifier,
    fill: Color? = null,
    content: @Composable ColumnScope.() -> Unit,
) {
    // A solid card keeps its hue, darkened so bright graphs and white text stay readable.
    val scheme = MaterialTheme.colorScheme
    val solid = fill?.let { lerp(it, Color.Black, 0.62f) }
    MaterialTheme(
        colorScheme = if (solid == null) scheme else scheme.copy(
            onSurface = Color.White,
            onSurfaceVariant = Color.White.copy(alpha = 0.75f),
        ),
        typography = MaterialTheme.typography,
    ) {
    CompositionLocalProvider(LocalContentColor provides MaterialTheme.colorScheme.onSurface) {
    Column(
        modifier
            .background(solid ?: MaterialTheme.colorScheme.surfaceContainer, RoundedCornerShape(22.dp))
            .border(1.dp, MaterialTheme.colorScheme.onSurface.copy(alpha = 0.08f), RoundedCornerShape(22.dp))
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
    }
}

@Composable
private fun TempTile(
    title: String,
    temp: Float?,
    usage: Float?,
    points: List<Float>,
    rows: List<Pair<String, String>>,
    modifier: Modifier,
    accent: Color,
    loads: List<Float> = emptyList(),
) {
    Block(title, modifier, accent) {
        Ring((usage ?: 0f) / 100f, accent) {
            Big(n(usage, "%"), MaterialTheme.colorScheme.onSurface, 34)
            Text("USAGE", fontSize = 11.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        Big(n(temp, "°C"), tempColor(temp, accent), 40)
        rows.forEach { Line(it.first, it.second) }
        Graph(points, tempColor(temp, accent), 100f)
        if (loads.isNotEmpty()) {
            val track = MaterialTheme.colorScheme.secondaryContainer
            Canvas(Modifier.fillMaxWidth().height(34.dp).padding(top = 8.dp)) {
                val gap = 2.dp.toPx()
                val width = (size.width - gap * (loads.size - 1)) / loads.size
                loads.forEachIndexed { i, load ->
                    val x = i * (width + gap)
                    val h = size.height * (load / 100f).coerceIn(0.05f, 1f)
                    drawRect(track, Offset(x, 0f), Size(width, size.height))
                    drawRect(accent, Offset(x, size.height - h), Size(width, h))
                }
            }
        }
    }
}

@Composable
private fun Big(value: String, color: Color, size: Int = 40) {
    Text(value, fontSize = size.sp, fontWeight = FontWeight.Bold, color = color, maxLines = 1)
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

@Composable
private fun Stat(label: String, value: String, color: Color, size: Int, modifier: Modifier) {
    Column(modifier.padding(vertical = 4.dp)) {
        Text(label, fontSize = 13.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Big(value, color, size)
    }
}

@Composable
private fun Ring(fraction: Float, color: Color, content: @Composable ColumnScope.() -> Unit) {
    val track = MaterialTheme.colorScheme.onSurface.copy(alpha = 0.09f)
    Box(Modifier.fillMaxWidth().padding(vertical = 6.dp), contentAlignment = Alignment.Center) {
        Canvas(Modifier.size(124.dp)) {
            val width = 10.dp.toPx()
            val arc = Size(size.width - width, size.height - width)
            val origin = Offset(width / 2, width / 2)
            val stroke = Stroke(width, cap = StrokeCap.Round)
            drawArc(track, 135f, 270f, false, origin, arc, style = stroke)
            drawArc(color, 135f, 270f * fraction.coerceIn(0f, 1f), false, origin, arc, style = stroke)
        }
        Column(horizontalAlignment = Alignment.CenterHorizontally, content = content)
    }
}
