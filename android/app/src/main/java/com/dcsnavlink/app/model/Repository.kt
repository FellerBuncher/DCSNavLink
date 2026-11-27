package com.dcsnavlink.app.model

import android.content.Context
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import org.json.JSONArray
import org.json.JSONObject
import java.io.File

/** Waypoint library + flight plans, stored as one JSON file in app storage (atomic write). */
class Repository(dir: File) {
    constructor(context: Context) : this(context.filesDir)

    private val file = File(dir, "navdata.json")
    private val _waypoints = MutableStateFlow<List<Waypoint>>(emptyList())
    private val _plans = MutableStateFlow<List<FlightPlan>>(emptyList())
    val waypoints: StateFlow<List<Waypoint>> = _waypoints.asStateFlow()
    val plans: StateFlow<List<FlightPlan>> = _plans.asStateFlow()

    init { load() }

    private fun load() {
        if (!file.exists()) return
        runCatching {
            val o = JSONObject(file.readText())
            importJson(o, replace = true, persist = false)
        }
    }

    private fun save() {
        val tmp = File(file.parentFile, file.name + ".tmp")
        tmp.writeText(exportJson().toString(2))
        tmp.renameTo(file)
    }

    fun exportJson(): JSONObject = JSONObject()
        .put("format", "dcsnavlink-1")
        .put("waypoints", JSONArray(_waypoints.value.map { it.toJson() }))
        .put("plans", JSONArray(_plans.value.map { it.toJson() }))

    /** Import a file exported from another tablet. Merges by id unless [replace]. */
    fun importJson(o: JSONObject, replace: Boolean, persist: Boolean = true) {
        val wps = o.optJSONArray("waypoints")?.let { a -> List(a.length()) { Waypoint.fromJson(a.getJSONObject(it)) } } ?: emptyList()
        val fps = o.optJSONArray("plans")?.let { a -> List(a.length()) { FlightPlan.fromJson(a.getJSONObject(it)) } } ?: emptyList()
        if (replace) {
            _waypoints.value = wps
            _plans.value = fps
        } else {
            _waypoints.value = (_waypoints.value.associateBy { it.id } + wps.associateBy { it.id }).values.toList()
            _plans.value = (_plans.value.associateBy { it.id } + fps.associateBy { it.id }).values.toList()
        }
        if (persist) save()
    }

    /** A document with the chosen plans plus every waypoint they use, plus the chosen loose waypoints. */
    fun exportSelection(planIds: Set<String>, waypointIds: Set<String>): JSONObject {
        val plans = _plans.value.filter { it.id in planIds }
        val wanted = waypointIds + plans.flatMap { it.pointIds }
        val wps = _waypoints.value.filter { it.id in wanted }
        return JSONObject()
            .put("format", "dcsnavlink-1")
            .put("savedBy", android.os.Build.MODEL ?: "tablet")
            .put("waypoints", JSONArray(wps.map { it.toJson() }))
            .put("plans", JSONArray(plans.map { it.toJson() }))
    }

    data class ImportSummary(val waypoints: Int, val plans: Int, val aircraftIds: List<String>, val savedAt: String, val savedBy: String)

    fun describe(o: JSONObject): ImportSummary {
        val plans = o.optJSONArray("plans")
        val ids = if (plans == null) emptyList() else List(plans.length()) { plans.getJSONObject(it).optStringOrNull("moduleId") }.filterNotNull().distinct()
        return ImportSummary(o.optJSONArray("waypoints")?.length() ?: 0, plans?.length() ?: 0, ids, o.optString("savedAt"), o.optString("savedBy"))
    }

    /**
     * Imports a saved document.
     * [asCopies]: give everything new ids (nothing local is replaced; importing twice gives two copies).
     * Otherwise items with the same id are updated (re-opening a newer version of the same file refreshes it).
     * [anyAircraft]: drop aircraft, route, seat and start number from plans so they follow whatever aircraft you
     * fly; coordinates are aircraft-independent, so every supported module can enter them.
     */
    fun importDocument(o: JSONObject, asCopies: Boolean, anyAircraft: Boolean): ImportSummary {
        var wps = o.optJSONArray("waypoints")?.let { a -> List(a.length()) { Waypoint.fromJson(a.getJSONObject(it)) } } ?: emptyList()
        var fps = o.optJSONArray("plans")?.let { a -> List(a.length()) { FlightPlan.fromJson(a.getJSONObject(it)) } } ?: emptyList()
        if (anyAircraft) fps = fps.map { it.copy(moduleId = null, route = null, seat = null, startIndex = null) }
        if (asCopies) {
            val newIds = wps.associate { it.id to newId() }
            wps = wps.map { it.copy(id = newIds.getValue(it.id)) }
            fps = fps.map { p -> p.copy(id = newId(), pointIds = p.pointIds.mapNotNull { newIds[it] }) }
        }
        _waypoints.value = (_waypoints.value.associateBy { it.id } + wps.associateBy { it.id }).values.toList()
        _plans.value = (_plans.value.associateBy { it.id } + fps.associateBy { it.id }).values.toList()
        save()
        return describe(o)
    }

    fun upsertWaypoint(w: Waypoint) {
        val list = _waypoints.value.toMutableList()
        val i = list.indexOfFirst { it.id == w.id }
        if (i >= 0) list[i] = w else list += w
        _waypoints.value = list
        save()
    }

    fun deleteWaypoint(id: String) {
        _waypoints.value = _waypoints.value.filterNot { it.id == id }
        _plans.value = _plans.value.map { p -> p.copy(pointIds = p.pointIds.filterNot { it == id }) }
        save()
    }

    fun upsertPlan(p: FlightPlan) {
        val list = _plans.value.toMutableList()
        val i = list.indexOfFirst { it.id == p.id }
        if (i >= 0) list[i] = p else list += p
        _plans.value = list
        save()
    }

    fun deletePlan(id: String) {
        _plans.value = _plans.value.filterNot { it.id == id }
        save()
    }

    fun resolve(plan: FlightPlan): List<Waypoint> {
        val byId = _waypoints.value.associateBy { it.id }
        return plan.pointIds.mapNotNull { byId[it] }
    }

    fun nextWaypointName(): String {
        val used = _waypoints.value.map { it.name }.toSet()
        var n = _waypoints.value.size + 1
        while ("WP$n" in used) n++
        return "WP$n"
    }
}
