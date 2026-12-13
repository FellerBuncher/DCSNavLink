package com.dcsnavlink.app.ui

import android.app.Application
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import com.dcsnavlink.app.geo.CoordFormat
import com.dcsnavlink.app.model.FlightPlan
import com.dcsnavlink.app.model.ModuleInfo
import com.dcsnavlink.app.model.Prefs
import com.dcsnavlink.app.model.Repository
import com.dcsnavlink.app.model.Waypoint
import com.dcsnavlink.app.net.Discovery
import com.dcsnavlink.app.net.FoundServer
import com.dcsnavlink.app.net.Link
import com.dcsnavlink.app.net.LinkEvent
import com.dcsnavlink.app.net.LinkState
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import org.json.JSONArray
import org.json.JSONObject

enum class Tab { Connect, Capture, Waypoints, Plans, Kneeboard, Calc, Settings }

class AppViewModel(app: Application) : AndroidViewModel(app) {
    val prefs = Prefs(app)
    val repo = Repository(app)
    val link = Link()

    val tab = MutableStateFlow(Tab.Connect)
    val found = MutableStateFlow<List<FoundServer>>(emptyList())
    val scanning = MutableStateFlow(false)
    val coordFormat = MutableStateFlow(prefs.coordFormat)
    val toast = MutableSharedFlow<String>(extraBufferCapacity = 8)
    /** Entry progress shown on the Plans screen; null when idle. */
    val entry = MutableStateFlow<String?>(null)

    /** Module of the aircraft currently flown in DCS (null if none / unsupported). */
    val currentModule: StateFlow<ModuleInfo?> = combine(link.dcs, link.modules) { d, mods -> mods.firstOrNull { it.id == d.moduleId } }
        .stateIn(viewModelScope, SharingStarted.Eagerly, null)

    private var wasF10 = false
    /** Stack trace from the previous run's crash (null if none). */
    val lastCrash = MutableStateFlow<String?>(null)

    fun clearCrash() {
        com.dcsnavlink.app.CrashReport.clear(getApplication())
        lastCrash.value = null
    }
    val kneeboard = com.dcsnavlink.app.model.KneeboardStore(app)

    init {
        // once per app start: install a newer GitHub release if there is one (silent when offline)
        viewModelScope.launch(kotlinx.coroutines.Dispatchers.IO) {
            val context = getApplication<Application>()
            val current = context.packageManager.getPackageInfo(context.packageName, 0).versionName ?: return@launch
            runCatching { com.dcsnavlink.app.update.Updater.updateIfNewer(context, current) }
                .onSuccess { if (it != null) toast.tryEmit("Updating to version $it") }
                .onFailure { android.util.Log.w("DCSNavLink", "update check failed: ${it.message}") }
        }
        // kneeboard: manifest -> save + fetch missing images; chunks -> store. Runs on the link's IO thread.
        link.kneeboardHandler = { o ->
            when (o.optString("t")) {
                "kb" -> {
                    val previousKey = kneeboard.manifest.value?.key
                    val missing = kneeboard.save(o)
                    link.requestKneeboardImages(missing)
                    val m = kneeboard.manifest.value!!
                    if (m.key != previousKey) {
                        toast.tryEmit("Kneeboard synced: ${m.pages.size} pages for ${m.aircraft.ifBlank { "your aircraft" }}")
                        if (prefs.openKneeboardOnFlightStart) tab.value = Tab.Kneeboard
                    }
                }
                "kbImg" -> kneeboard.addChunk(o)
            }
        }
        viewModelScope.launch {
            link.dcs.collect { d ->
                // requirement: when DCS enters the F10 map, bring the user to the capture screen
                if (d.f10 && !wasF10 && prefs.autoCaptureOnF10) tab.value = Tab.Capture
                wasF10 = d.f10
                if (d.busy && d.total > 0) entry.value = "Entering… ${d.done}/${d.total}"
            }
        }
        viewModelScope.launch {
            link.events.collect { e ->
                when (e) {
                    is LinkEvent.Entry -> {
                        entry.value = when (e.state) {
                            "started" -> "Entering into ${e.message}… keep hands off the cockpit (~${e.etaMs / 1000 + 1}s)"
                            "done" -> null.also { toast.tryEmit(if (e.message.isBlank()) "Entry complete" else "Entry complete. Note: ${e.message}") }
                            "stopped" -> null.also { toast.tryEmit("Entry stopped") }
                            else -> null.also { toast.tryEmit("Entry failed: ${e.message}") }
                        }
                    }
                    is LinkEvent.Error -> {
                        if (entry.value == "Sending…") entry.value = null
                        toast.tryEmit(e.message)
                    }
                }
            }
        }
        com.dcsnavlink.app.CrashReport.read(app)?.let { report ->
            lastCrash.value = report
            link.pendingCrashReport = report
            link.onCrashReportSent = { toast.tryEmit("Crash report from the last run was sent to the PC log") }
            toast.tryEmit("The app crashed last time. The report is in Settings and will be sent to the PC log.")
        }
        if (prefs.autoConnect && prefs.host.isNotBlank() && prefs.password.isNotEmpty()) connect(prefs.host, prefs.port, prefs.password)
    }

    // ---------------------------------------------------------------- connection
    fun scan() = viewModelScope.launch {
        scanning.value = true
        found.value = runCatching { Discovery.scan() }.getOrDefault(emptyList())
        scanning.value = false
    }

    fun connect(host: String, port: Int, password: String) {
        prefs.host = host.trim()
        prefs.port = port
        prefs.password = password
        link.connect(host.trim(), port, password)
    }

    fun disconnect() = link.disconnect()

    // ---------------------------------------------------------------- capture
    fun setCapture(on: Boolean) = link.setCapture(on, prefs.captureHz, prefs.dcsCrosshair)

    /** Records the current F10 map centre as a new waypoint (and appends it to the selected plan). */
    fun capture(name: String?): Waypoint? {
        val cam = link.camera.value ?: return null.also { toast.tryEmit("No position from DCS yet") }
        val wp = Waypoint(name = name?.takeIf { it.isNotBlank() } ?: repo.nextWaypointName(), lat = cam.lat, lon = cam.lon, elevM = cam.elevM)
        repo.upsertWaypoint(wp)
        prefs.addCaptureToPlanId?.let { pid ->
            repo.plans.value.firstOrNull { it.id == pid }?.let { repo.upsertPlan(it.copy(pointIds = it.pointIds + wp.id)) }
        }
        toast.tryEmit("Captured ${wp.name}")
        return wp
    }

    fun setFormat(f: CoordFormat) {
        prefs.coordFormat = f
        coordFormat.value = f
    }

    // ---------------------------------------------------------------- elevation
    fun refreshElevations(ids: List<String>) = viewModelScope.launch {
        val wps = repo.waypoints.value.filter { it.id in ids }
        if (wps.isEmpty()) return@launch
        runCatching { link.elevations(wps.map { it.lat to it.lon }) }
            .onSuccess { e -> wps.forEachIndexed { i, w -> repo.upsertWaypoint(w.copy(elevM = e[i])) }; toast.tryEmit("Elevation updated for ${wps.size} point(s)") }
            .onFailure { toast.tryEmit("Elevation: ${it.message}") }
    }

    // ---------------------------------------------------------------- entry
    fun moduleFor(plan: FlightPlan): ModuleInfo? =
        plan.moduleId?.let { id -> link.modules.value.firstOrNull { it.id == id } } ?: currentModule.value

    /** Sends one or more plans to the PC, which types them into the aircraft. */
    fun enterPlans(plans: List<FlightPlan>) = viewModelScope.launch {
        if (link.state.value !is LinkState.Connected) { toast.tryEmit("Not connected to the PC"); return@launch }
        val d = link.dcs.value
        if (!d.inMission) { toast.tryEmit("DCS has no aircraft (start a mission and sit in the cockpit)"); return@launch }
        val forced = plans.mapNotNull { it.moduleId }.distinct()
        if (forced.size > 1) { toast.tryEmit("Selected plans target different aircraft"); return@launch }
        val moduleId = forced.firstOrNull()
        if (moduleId != null && moduleId != d.moduleId) {
            toast.tryEmit("Plan is for ${link.modules.value.firstOrNull { it.id == moduleId }?.name}, but you are in ${d.dcsType}")
            return@launch
        }
        if (d.moduleId == null) { toast.tryEmit("${d.dcsType} is not supported for automatic entry"); return@launch }
        val req = JSONObject()
            .put("seat", plans.firstNotNullOfOrNull { it.seat } ?: JSONObject.NULL)
            .put("extraDelayMs", prefs.extraDelayMs)
            .put("plans", JSONArray(plans.map { p ->
                JSONObject().put("name", p.name)
                    .put("startIndex", p.startIndex ?: JSONObject.NULL)
                    .put("route", p.route ?: JSONObject.NULL)
                    .put("points", JSONArray(repo.resolve(p).map {
                        JSONObject().put("name", it.name).put("lat", it.lat).put("lon", it.lon).put("elevM", it.elevM)
                    }))
            }))
        entry.value = "Sending…"
        if (!link.enter(req)) { entry.value = null; toast.tryEmit("Send failed") }
    }

    fun stopEntry() {
        link.stopEntry()
    }

    override fun onCleared() {
        link.disconnect()
    }
}
