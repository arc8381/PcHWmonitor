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

    fun update(isHidden: Boolean, cpuLimit: Int?, gpuLimit: Int?) {
        hidden = isHidden
        val text = """{"type":"watch","hidden":$isHidden,"cpu":${cpuLimit ?: "null"},"gpu":${gpuLimit ?: "null"}}"""
        message = text
        sockets.forEach { if (!it.send(text)) sockets.remove(it) }
    }
}
