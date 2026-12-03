package com.dcsnavlink.app.net

import com.dcsnavlink.app.model.ModuleInfo
import com.dcsnavlink.app.model.optStringOrNull
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeout
import org.json.JSONArray
import org.json.JSONObject
import java.io.BufferedInputStream
import java.io.BufferedOutputStream
import java.io.DataInputStream
import java.io.DataOutputStream
import java.net.InetSocketAddress
import java.net.Socket
import java.util.concurrent.ConcurrentHashMap

sealed interface LinkState {
    data object Disconnected : LinkState
    data class Connecting(val host: String) : LinkState
    data class Connected(val serverName: String, val host: String) : LinkState
    data class Failed(val message: String, val retrying: Boolean) : LinkState
}

data class DcsState(
    val hookAlive: Boolean = false,
    /** GUI hook (Scripts\Hooks) alive: DCS is running even if the export script is not. */
    val guiAlive: Boolean = false,
    val inFlight: Boolean = false,
    /** Last problem reported by the DCS hooks, if any. */
    val diag: String? = null,
    val inMission: Boolean = false,
    val dcsType: String? = null,
    val seat: String? = null,
    val moduleId: String? = null,
    val f10: Boolean = false,
    val busy: Boolean = false,
    val done: Int = 0,
    val total: Int = 0,
)

data class Camera(val lat: Double, val lon: Double, val elevM: Double, val camAltM: Double, val f10: Boolean)

sealed interface LinkEvent {
    data class Entry(val state: String, val message: String, val total: Int = 0, val etaMs: Int = 0) : LinkEvent
    data class Error(val message: String) : LinkEvent
}

/** One connection to the PC app with auto-reconnect. All socket work happens on Dispatchers.IO. */
class Link {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private var job: Job? = null
    @Volatile private var channel: SecureChannel? = null
    @Volatile private var socket: Socket? = null
    private val pendingElev = ConcurrentHashMap<String, CompletableDeferred<DoubleArray>>()
    private var lastCapture: JSONObject? = null

    val state = MutableStateFlow<LinkState>(LinkState.Disconnected)
    val dcs = MutableStateFlow(DcsState())
    val camera = MutableStateFlow<Camera?>(null)
    val modules = MutableStateFlow<List<ModuleInfo>>(emptyList())
    private val _events = MutableSharedFlow<LinkEvent>(extraBufferCapacity = 16)
    val events: SharedFlow<LinkEvent> = _events

    fun connect(host: String, port: Int, password: String) {
        disconnect()
        job = scope.launch {
            var attempt = 0
            while (isActive) {
                state.value = LinkState.Connecting(host)
                try {
                    runSession(host, port, password)
                } catch (e: AuthException) {
                    state.value = LinkState.Failed(e.message ?: "Wrong password", retrying = false)
                    return@launch
                } catch (e: Exception) {
                    if (!isActive) return@launch
                    state.value = LinkState.Failed(e.message ?: e.javaClass.simpleName, retrying = true)
                }
                closeSocket()
                dcs.value = DcsState()
                camera.value = null
                attempt++
                delay(if (attempt < 3) 2000L else 5000L)
            }
        }
    }

    fun disconnect() {
        job?.cancel()
        job = null
        closeSocket()
        state.value = LinkState.Disconnected
        dcs.value = DcsState()
        camera.value = null
    }

    private fun closeSocket() {
        runCatching { socket?.close() }
        socket = null
        channel = null
        pendingElev.values.forEach { it.cancel() }
        pendingElev.clear()
    }

    private suspend fun runSession(host: String, port: Int, password: String) {
        val s = Socket()
        socket = s
        s.tcpNoDelay = true
        s.connect(InetSocketAddress(host, port), 4000)
        s.soTimeout = 15000
        val inp = DataInputStream(BufferedInputStream(s.getInputStream()))
        val out = DataOutputStream(BufferedOutputStream(s.getOutputStream()))
        val ch = SecureChannel.clientHandshake(inp, out, password)
        channel = ch
        ch.send("""{"t":"hello","client":"android","version":1}""")
        pendingCrashReport?.let { report ->
            ch.send(JSONObject().put("t", "crash").put("text", report).toString())
            pendingCrashReport = null
            onCrashReportSent?.invoke()
        }
        lastCapture?.let { ch.send(it.toString()) } // restore capture mode after reconnect
        val pinger = scope.launch {
            while (isActive) {
                delay(5000)
                runCatching { ch.send("""{"t":"ping"}""") }
            }
        }
        try {
            while (true) handle(JSONObject(ch.receive()), host)
        } finally {
            pinger.cancel()
        }
    }

    private fun handle(o: JSONObject, host: String) {
        when (o.optString("t")) {
            "hello" -> {
                val arr = o.optJSONArray("modules") ?: JSONArray()
                modules.value = List(arr.length()) { ModuleInfo.fromJson(arr.getJSONObject(it)) }
                state.value = LinkState.Connected(o.optString("server", host), host)
            }
            "status" -> dcs.value = DcsState(
                hookAlive = o.optBoolean("hook"), guiAlive = o.optBoolean("gui"), inFlight = o.optBoolean("inFlight"),
                diag = o.optStringOrNull("diag"), inMission = o.optBoolean("dcs"), dcsType = o.optStringOrNull("type"),
                seat = o.optStringOrNull("seat"), moduleId = o.optStringOrNull("moduleId"), f10 = o.optBoolean("f10"),
                busy = o.optBoolean("busy"), done = o.optInt("done"), total = o.optInt("total"),
            )
            "cam" -> camera.value = Camera(o.getDouble("lat"), o.getDouble("lon"), o.optDouble("elev"), o.optDouble("alt"), o.optBoolean("f10"))
            "entry" -> _events.tryEmit(LinkEvent.Entry(o.optString("state"), o.optString("msg", o.optString("module")), o.optInt("total"), o.optInt("etaMs")))
            "elev" -> {
                val d = pendingElev.remove(o.optString("req")) ?: return
                if (o.has("error")) d.completeExceptionally(IllegalStateException(o.getString("error")))
                else o.getJSONArray("values").let { a -> d.complete(DoubleArray(a.length()) { a.getDouble(it) }) }
            }
            "error" -> _events.tryEmit(LinkEvent.Error(o.optString("msg")))
            "fileReply", "dumpReply", "stateReply" ->pendingFile.remove(o.optString("req"))?.complete(o)
            // kneeboard manifest and image chunks go straight to the store (on this IO thread, nothing dropped)
            "kb", "kbImg" -> kneeboardHandler?.invoke(o)
        }
    }

    private suspend fun send(o: JSONObject): Boolean = withContext(Dispatchers.IO) {
        val ch = channel ?: return@withContext false
        runCatching { ch.send(o.toString()) }.isSuccess
    }

    /** Capture mode: PC streams the F10/camera position and shows a crosshair in DCS. */
    fun setCapture(on: Boolean, hz: Int, crosshair: Boolean) {
        val msg = JSONObject().put("t", "capture").put("on", on).put("hz", hz).put("crosshair", crosshair)
        lastCapture = msg
        if (!on) camera.value = null
        scope.launch { send(msg) }
    }

    fun stopEntry() = scope.launch { send(JSONObject().put("t", "stop")) }

    /** A crash report from the previous run; sent to the PC's log once after connecting. */
    @Volatile var pendingCrashReport: String? = null
    @Volatile var onCrashReportSent: (() -> Unit)? = null

    /** Receives "kb" (manifest) and "kbImg" (image chunk) messages. Called on an IO thread. */
    @Volatile var kneeboardHandler: ((JSONObject) -> Unit)? = null

    fun requestKneeboardImages(hashes: List<String>) {
        if (hashes.isEmpty()) return
        scope.launch { send(JSONObject().put("t", "kbGet").put("hashes", JSONArray(hashes))) }
    }

    fun syncKneeboard() = scope.launch { send(JSONObject().put("t", "kbSync")) }

    private val pendingFile = ConcurrentHashMap<String, CompletableDeferred<JSONObject>>()

    /**
     * File operations in the PC's plan-files folder ("files", "fileSave", "fileLoad").
     * Returns the PC's reply; throws with the PC's message when it reports an error.
     */
    suspend fun fileRequest(msg: JSONObject): JSONObject {
        val req = java.util.UUID.randomUUID().toString().substring(0, 8)
        val d = CompletableDeferred<JSONObject>()
        pendingFile[req] = d
        if (!send(msg.put("req", req))) {
            pendingFile.remove(req)
            throw IllegalStateException("Not connected to the PC")
        }
        val reply = try { withTimeout(15000) { d.await() } } finally { pendingFile.remove(req) }
        if (!reply.optBoolean("ok")) throw IllegalStateException(reply.optString("error", "PC refused the request"))
        return reply
    }

    /** Diagnostics: raw text of every cockpit display, read by DCSNavLink's export script. */
    suspend fun dumpDisplays(): String {
        val req = java.util.UUID.randomUUID().toString().substring(0, 8)
        val d = CompletableDeferred<JSONObject>()
        pendingFile[req] = d
        if (!send(JSONObject().put("t", "dump").put("req", req))) { pendingFile.remove(req); throw IllegalStateException("Not connected to the PC") }
        val reply = try { withTimeout(15000) { d.await() } } finally { pendingFile.remove(req) }
        if (reply.has("error")) throw IllegalStateException(reply.getString("error"))
        val text = reply.optString("text")
        // also into the Android log (adb logcat -s DCSNavLinkDump) so it can be read over USB
        text.chunked(3000).forEachIndexed { i, part -> android.util.Log.i("DCSNavLinkDump", "[$i] $part") }
        return text
    }

    /** One snapshot of the aircraft flown in DCS (position, fuel, loadout, ...) for the calculator. */
    suspend fun aircraftState(): JSONObject = fileRequest(JSONObject().put("t", "state")).getJSONObject("state")

    suspend fun enter(request: JSONObject): Boolean = send(request.put("t", "enter"))

    /** Ground elevation (m) from DCS for each point. */
    suspend fun elevations(points: List<Pair<Double, Double>>): DoubleArray {
        val req = java.util.UUID.randomUUID().toString().substring(0, 8)
        val d = CompletableDeferred<DoubleArray>()
        pendingElev[req] = d
        val arr = JSONArray(points.map { JSONArray().put(it.first).put(it.second) })
        if (!send(JSONObject().put("t", "elev").put("req", req).put("points", arr))) {
            pendingElev.remove(req)
            throw IllegalStateException("Not connected")
        }
        return withTimeout(8000) { d.await() }
    }
}
