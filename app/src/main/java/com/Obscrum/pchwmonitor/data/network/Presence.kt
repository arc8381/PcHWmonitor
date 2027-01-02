package com.Obscrum.pchwmonitor.data.network

import java.util.concurrent.CopyOnWriteArraySet
import okhttp3.WebSocket

/** Tells the PC whether the app is on screen, and which limits to watch while it is not. */
object Presence {
    private val sockets = CopyOnWriteArraySet<WebSocket>()

    @Volatile var hidden = false
        private set

    @Volatile private var message: String? = null

    fun opened(socket: WebSocket) {
        sockets.add(socket)
        message?.let { socket.send(it) }
    }

    @Volatile private var screenOn = true
    @Volatile private var cpu: Int? = null
    @Volatile private var gpu: Int? = null

    fun update(isHidden: Boolean, cpuLimit: Int?, gpuLimit: Int?) {
        hidden = isHidden
        cpu = cpuLimit
        gpu = gpuLimit
        send()
    }

    fun screen(on: Boolean) {
        screenOn = on
        send()
    }

    private fun send() {
        // While hidden with the screen on, ask for a reading every 5 s for the notification.
        val live = if (hidden && screenOn) 5 else 0
        val text = """{"type":"watch","hidden":$hidden,"live":$live,"cpu":${cpu ?: "null"},"gpu":${gpu ?: "null"}}"""
        message = text
        sockets.forEach { if (!it.send(text)) sockets.remove(it) }
    }
}
