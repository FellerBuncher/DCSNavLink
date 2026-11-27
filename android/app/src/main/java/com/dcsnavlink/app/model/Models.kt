package com.dcsnavlink.app.model

import org.json.JSONArray
import org.json.JSONObject
import java.util.UUID

fun newId(): String = UUID.randomUUID().toString().substring(0, 8)

/** A stored point. Elevation is metres MSL (ground or target elevation). */
data class Waypoint(
    val id: String = newId(),
    val name: String,
    val lat: Double,
    val lon: Double,
    val elevM: Double,
    val note: String = "",
) {
    fun toJson(): JSONObject = JSONObject()
        .put("id", id).put("name", name).put("lat", lat).put("lon", lon).put("elevM", elevM).put("note", note)

    companion object {
        fun fromJson(o: JSONObject) = Waypoint(
            o.getString("id"), o.getString("name"), o.getDouble("lat"), o.getDouble("lon"),
            o.optDouble("elevM", 0.0), o.optString("note", ""),
        )
    }
}

/** An ordered list of library waypoints plus where it goes in the jet. */
data class FlightPlan(
    val id: String = newId(),
    val name: String,
    val pointIds: List<String> = emptyList(),
    /** null = use the aircraft detected in DCS */
    val moduleId: String? = null,
    val startIndex: Int? = null,
    val route: String? = null,
    val seat: String? = null,
) {
    fun toJson(): JSONObject = JSONObject()
        .put("id", id).put("name", name).put("pointIds", JSONArray(pointIds))
        .put("moduleId", moduleId ?: JSONObject.NULL)
        .put("startIndex", startIndex ?: JSONObject.NULL)
        .put("route", route ?: JSONObject.NULL)
        .put("seat", seat ?: JSONObject.NULL)

    companion object {
        fun fromJson(o: JSONObject) = FlightPlan(
            o.getString("id"), o.getString("name"),
            o.optJSONArray("pointIds")?.let { a -> List(a.length()) { a.getString(it) } } ?: emptyList(),
            o.optStringOrNull("moduleId"),
            if (o.isNull("startIndex") || !o.has("startIndex")) null else o.getInt("startIndex"),
            o.optStringOrNull("route"),
            o.optStringOrNull("seat"),
        )
    }
}

/** Capabilities of an aircraft as reported by the PC (mirrors DCSNavLink.Core ModuleInfo). */
data class ModuleInfo(
    val id: String,
    val name: String,
    val types: List<String>,
    val maxPoints: Int,
    val supportsStartIndex: Boolean,
    val minIndex: Int,
    val maxIndex: Int,
    val defaultStartIndex: Int,
    val routes: List<String>,
    /** route -> max points when lower than maxPoints (e.g. F-14 "FP" = 1) */
    val routeMaxPoints: Map<String, Int>,
    val pointBounds: GeoBounds?,
    val namedPlans: Boolean,
    val pointNameMaxLength: Int,
    val seats: List<String>,
    val preconditions: List<String>,
    val coordinateFormat: String,
) {
    /** Route used when the plan has none (the jet's first/default route). */
    fun effectiveRoute(route: String?): String? = route ?: routes.firstOrNull()

    /** Max points for that route (0 = no limit known). */
    fun maxPointsFor(route: String?): Int =
        effectiveRoute(route)?.let { r -> routeMaxPoints.entries.firstOrNull { it.key.equals(r, ignoreCase = true) }?.value } ?: maxPoints

    companion object {
        fun fromJson(o: JSONObject) = ModuleInfo(
            o.getString("id"), o.getString("name"), o.optJSONArray("types").strings(),
            o.optInt("maxPoints"), o.optBoolean("supportsStartIndex"), o.optInt("minIndex", 1), o.optInt("maxIndex"),
            o.optInt("defaultStartIndex", 1), o.optJSONArray("routes").strings(),
            o.optJSONObject("routeMaxPoints")?.let { m -> m.keys().asSequence().associateWith { m.getInt(it) } } ?: emptyMap(),
            o.optJSONObject("pointBounds")?.let {
                GeoBounds(it.getDouble("minLat"), it.getDouble("maxLat"), it.getDouble("minLon"), it.getDouble("maxLon"), it.optString("reason"))
            },
            o.optBoolean("namedPlans"),
            o.optInt("pointNameMaxLength"), o.optJSONArray("seats").strings(), o.optJSONArray("preconditions").strings(),
            o.optString("coordinateFormat", "DDM"),
        )
    }
}

/** Lat/lon box the jet's keypad can express (min inclusive, max exclusive). */
data class GeoBounds(val minLat: Double, val maxLat: Double, val minLon: Double, val maxLon: Double, val reason: String) {
    fun contains(lat: Double, lon: Double) = lat >= minLat && lat < maxLat && lon >= minLon && lon < maxLon
}

/** Problems that would make the jet reject or truncate a plan. Mirrors AircraftModuleBase.Build on the PC. */
fun FlightPlan.validate(module: ModuleInfo?, points: List<Waypoint>): List<String> {
    val issues = mutableListOf<String>()
    if (points.isEmpty()) issues += "Plan has no waypoints"
    if (module == null) return issues
    val routeMax = module.maxPointsFor(route)
    if (routeMax > 0 && points.size > routeMax) {
        val r = module.effectiveRoute(route)
        issues += if (r != null && routeMax < module.maxPoints) "Route $r holds $routeMax point${if (routeMax == 1) "" else "s"} (plan has ${points.size})"
        else "${module.name} holds max $routeMax points (plan has ${points.size})"
    }
    module.pointBounds?.let { b ->
        points.filterNot { b.contains(it.lat, it.lon) }.forEach { issues += "'${it.name}' cannot be entered: ${b.reason}" }
    }
    val start = startIndex ?: module.defaultStartIndex
    if (module.supportsStartIndex && module.maxIndex > 0 && routeMax != 1) {
        if (start < module.minIndex) issues += "Start index must be ≥ ${module.minIndex}"
        if (start + points.size - 1 > module.maxIndex) issues += "Plan runs past waypoint ${module.maxIndex}"
    }
    if (route != null && module.routes.isNotEmpty() && route !in module.routes) issues += "Route '$route' does not exist in ${module.name}"
    if (module.pointNameMaxLength > 0) points.filter { it.name.length > module.pointNameMaxLength }.forEach {
        issues += "'${it.name}' will be cut to ${module.pointNameMaxLength} characters"
    }
    return issues
}

private fun JSONArray?.strings(): List<String> = if (this == null) emptyList() else List(length()) { getString(it) }
fun JSONObject.optStringOrNull(k: String): String? = if (!has(k) || isNull(k)) null else getString(k)
