package com.dcsnavlink.app.ui

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Color
import android.view.ViewGroup
import android.webkit.WebResourceRequest
import android.webkit.WebView
import android.webkit.WebViewClient
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Button
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.dcsnavlink.app.model.KbManifest
import com.dcsnavlink.app.model.Waypoint
import com.dcsnavlink.app.net.LinkState
import kotlinx.coroutines.launch
import org.json.JSONObject
import org.json.JSONTokener

private const val CALC_URL = "file:///android_asset/calc/index.html"

/** A destination the calculator can work out distances to. elevM is null when the source does not know it. */
data class CalcTarget(val label: String, val name: String, val lat: Double, val lon: Double, val elevM: Double?) {
    fun toJson(): JSONObject = JSONObject().put("name", name).put("lat", lat).put("lon", lon).apply { if (elevM != null) put("elevM", elevM) }
}

/** The flight calculator page (assets/calc). Held above the tabs so typed values survive switching tabs. */
@SuppressLint("SetJavaScriptEnabled")
class CalcWeb(context: Context) {
    val ready = mutableStateOf(false)
    /** Last "Fill from DCS" snapshot, the chosen waypoint and what the page reported. */
    var snapshot: JSONObject? = null
    val target = mutableStateOf<CalcTarget?>(null)
    val report = mutableStateOf("")

    val view = WebView(context).apply {
        layoutParams = ViewGroup.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT)
        setBackgroundColor(Color.parseColor("#0c1216"))
        settings.javaScriptEnabled = true
        settings.domStorageEnabled = true // remembers aircraft, loadout and edited aircraft data
        webViewClient = object : WebViewClient() {
            // the page is bundled with the app: never navigate anywhere else
            override fun shouldOverrideUrlLoading(view: WebView, request: WebResourceRequest) = true
            override fun onPageFinished(view: WebView, url: String) { ready.value = true }
        }
        loadUrl(CALC_URL)
    }

    /** Puts the last snapshot into the page; onlyLeg keeps everything but the waypoint-dependent fields. */
    fun fill(onlyLeg: Boolean) {
        val state = snapshot ?: run { report.value = "Press Fill from DCS to calculate to ${target.value?.name}."; return }
        view.evaluateJavascript("window.navlinkFill($state, ${target.value?.toJson() ?: "null"}, $onlyLeg)") { result ->
            report.value = runCatching { JSONTokener(result).nextValue() as String }.getOrDefault("The calculator could not use the data.")
        }
    }
}

/** What the calculator takes over from DCS by itself: the aircraft flown and the mission's ground wind and QNH. */
fun calcInfo(dcsType: String?, kneeboard: KbManifest?): JSONObject {
    val info = JSONObject()
    if (dcsType != null) info.put("type", dcsType)
    val weather = kneeboard?.pages?.firstOrNull { it.kind == "briefing" }?.data?.optJSONObject("weather")
    weather?.optJSONArray("winds")?.optJSONObject(0)?.let { info.put("wind", it) }
    if (weather?.has("qnhHpa") == true) info.put("qnhHpa", weather.getDouble("qnhHpa"))
    return info
}

/** Saved waypoints plus the points of the mission route (when their positions are known). */
fun calcTargets(waypoints: List<Waypoint>, kneeboard: KbManifest?): List<CalcTarget> {
    val saved = waypoints.map { CalcTarget(it.name, it.name, it.lat, it.lon, it.elevM) }
    val points = kneeboard?.pages?.firstOrNull { it.kind == "route" }?.data?.optJSONArray("points") ?: return saved
    val route = (0 until points.length()).mapNotNull { i ->
        val p = points.getJSONObject(i)
        if (!p.has("lat") || !p.has("lon")) return@mapNotNull null
        val type = p.optString("type")
        val name = p.optString("name").ifBlank { "WP ${p.optInt("n")}" }
        // a route altitude is a flying altitude; only at take-off and landing points is it the field elevation
        val elev = if (type.startsWith("TakeOff") || type.startsWith("Land")) p.optDouble("altFt") / 3.28084 else null
        CalcTarget("Route ${p.optInt("n")}: $name", name, p.getDouble("lat"), p.getDouble("lon"), elev)
    }
    return route + saved
}

@Composable
fun CalcScreen(vm: AppViewModel, web: CalcWeb) {
    val link by vm.link.state.collectAsStateWithLifecycle()
    val dcs by vm.link.dcs.collectAsStateWithLifecycle()
    val kneeboard by vm.kneeboard.manifest.collectAsStateWithLifecycle()
    val waypoints by vm.repo.waypoints.collectAsStateWithLifecycle()
    val info = calcInfo(dcs.dcsType.takeIf { dcs.inMission }, kneeboard).toString()
    val ready by web.ready
    val target by web.target
    val report by web.report
    val scope = rememberCoroutineScope()
    var busy by remember { mutableStateOf(false) }
    var menu by remember { mutableStateOf(false) }
    LaunchedEffect(web, ready, info) { if (ready) web.view.evaluateJavascript("window.navlink($info)", null) }

    Column(Modifier.fillMaxSize()) {
        Row(Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 6.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Button(
                enabled = ready && !busy && link is LinkState.Connected && dcs.inMission,
                onClick = {
                    busy = true
                    scope.launch {
                        runCatching { vm.link.aircraftState() }
                            .onSuccess { web.snapshot = it; web.fill(onlyLeg = false) }
                            .onFailure { web.report.value = it.message ?: "No answer from the PC" }
                        busy = false
                    }
                },
            ) { Text(if (busy) "Reading…" else "Fill from DCS") }
            Box(Modifier.weight(1f)) {
                OutlinedButton(onClick = { menu = true }, modifier = Modifier.fillMaxWidth()) {
                    Text(target?.label ?: "Choose waypoint", maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
                DropdownMenu(expanded = menu, onDismissRequest = { menu = false }) {
                    val targets = calcTargets(waypoints, kneeboard)
                    if (targets.isEmpty()) DropdownMenuItem(text = { Text("No waypoints yet: capture one first") }, onClick = { menu = false })
                    targets.forEach { t ->
                        DropdownMenuItem(text = { Text(t.label) }, onClick = {
                            menu = false
                            web.target.value = t
                            web.fill(onlyLeg = true)
                        })
                    }
                }
            }
        }
        if (report.isNotEmpty()) Text(report, style = MaterialTheme.typography.bodySmall, modifier = Modifier.padding(horizontal = 12.dp))
        AndroidView(
            modifier = Modifier.weight(1f).fillMaxWidth(),
            factory = { web.view.also { (it.parent as? ViewGroup)?.removeView(it) } },
        )
    }
}
