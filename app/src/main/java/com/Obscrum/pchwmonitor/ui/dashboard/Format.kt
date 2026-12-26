package com.Obscrum.pchwmonitor.ui.dashboard

import java.util.Locale

/** Server values are MiB per second; show a unit that keeps small traffic visible. */
fun formatSpeed(mb: Float?): String = when {
    mb == null -> "--"
    mb >= 1f -> String.format(Locale.US, "%.1f MB/s", mb)
    else -> String.format(Locale.US, "%.0f KB/s", mb * 1024f)
}

fun shortGpuName(name: String): String =
    name.replace("(R)", "").replace("(TM)", "").removePrefix("Intel ").removeSuffix(" Graphics").trim()
