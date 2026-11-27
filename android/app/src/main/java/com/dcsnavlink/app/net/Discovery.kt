package com.dcsnavlink.app.net

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.NetworkInterface
import java.net.SocketTimeoutException

data class FoundServer(val name: String, val host: String, val port: Int)

/** Broadcasts "DCSNAVLINK?" on the LAN and collects "DCSNAVLINK!|name|port" replies for [timeoutMs]. */
object Discovery {
    const val PORT = 42101

    suspend fun scan(timeoutMs: Int = 1500): List<FoundServer> = withContext(Dispatchers.IO) {
        val found = linkedMapOf<String, FoundServer>()
        DatagramSocket().use { sock ->
            sock.broadcast = true
            sock.soTimeout = 300
            val probe = "DCSNAVLINK?".toByteArray()
            val targets = broadcastAddresses() + InetAddress.getByName("255.255.255.255")
            repeat(2) {
                targets.forEach { runCatching { sock.send(DatagramPacket(probe, probe.size, it, PORT)) } }
            }
            val deadline = System.currentTimeMillis() + timeoutMs
            val buf = ByteArray(512)
            while (System.currentTimeMillis() < deadline) {
                val p = DatagramPacket(buf, buf.size)
                try {
                    sock.receive(p)
                    val parts = String(p.data, 0, p.length).split('|')
                    if (parts.size >= 3 && parts[0] == "DCSNAVLINK!") {
                        val host = p.address.hostAddress ?: continue
                        found[host] = FoundServer(parts[1], host, parts[2].toIntOrNull() ?: 42100)
                    }
                } catch (_: SocketTimeoutException) {
                }
            }
        }
        found.values.toList()
    }

    private fun broadcastAddresses(): List<InetAddress> = runCatching {
        NetworkInterface.getNetworkInterfaces().toList()
            .filter { it.isUp && !it.isLoopback }
            .flatMap { it.interfaceAddresses }
            .mapNotNull { it.broadcast }
    }.getOrDefault(emptyList())
}
