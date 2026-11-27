package com.dcsnavlink.app.ui

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.widthIn
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.Star
import androidx.compose.material.icons.outlined.Star
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedTextField
import com.dcsnavlink.app.model.KneeboardIndex
import android.app.Activity
import android.graphics.BitmapFactory
import android.view.WindowManager
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.calculatePan
import androidx.compose.foundation.gestures.calculateZoom
import androidx.compose.ui.input.pointer.positionChanged
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.foundation.pager.rememberPagerState
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.ScrollableTabRow
import androidx.compose.material3.Switch
import androidx.compose.material3.Tab
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.dcsnavlink.app.geo.CoordFormat
import com.dcsnavlink.app.geo.Coords
import com.dcsnavlink.app.model.KbPage
import com.dcsnavlink.app.model.Waypoint
import kotlinx.coroutines.launch
import org.json.JSONObject
import java.io.File
import java.text.DateFormat
import java.util.Date
import java.util.Locale

/** A page on the tablet kneeboard: from the PC (mission/images) or one of the user's own flight plans. */
private sealed interface KneePage {
    val title: String
    val index: com.dcsnavlink.app.model.IndexedPage
    data class Pc(val page: KbPage) : KneePage {
        override val title get() = page.title
        override val index = com.dcsnavlink.app.model.KneeboardIndex.forPcPage(page)
    }
    data class Plan(val planId: String, override val title: String, val points: List<Waypoint>, val startIndex: Int) : KneePage {
        override val index = com.dcsnavlink.app.model.KneeboardIndex.forPlan(planId, title, points, startIndex)
    }
}

@OptIn(androidx.compose.foundation.layout.ExperimentalLayoutApi::class)
@Composable
fun KneeboardScreen(vm: AppViewModel) {
    val manifest by vm.kneeboard.manifest.collectAsStateWithLifecycle()
    val imagesVersion by vm.kneeboard.imagesVersion.collectAsStateWithLifecycle()
    val plans by vm.repo.plans.collectAsStateWithLifecycle()
    vm.repo.waypoints.collectAsStateWithLifecycle().value // recompose when points change
    val current by vm.currentModule.collectAsStateWithLifecycle()
    val fmt by vm.coordFormat.collectAsStateWithLifecycle()
    var night by remember { mutableStateOf(vm.prefs.kneeboardNight) }
    val activity = LocalContext.current as? Activity
    val scope = rememberCoroutineScope()

    DisposableEffect(Unit) {
        activity?.window?.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        onDispose { activity?.window?.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON) }
    }

    // mission pages first, then the user's own plans for this aircraft
    val pages: List<KneePage> = buildList {
        manifest?.pages?.forEach { add(KneePage.Pc(it)) }
        plans.filter { it.moduleId == null || it.moduleId == current?.id }.forEach { p ->
            val pts = vm.repo.resolve(p)
            if (pts.isNotEmpty()) add(KneePage.Plan(p.id, "Plan: ${p.name}", pts, p.startIndex ?: current?.defaultStartIndex ?: 1))
        }
    }

    val fg = if (night) Color(0xFFFF8A65) else MaterialTheme.colorScheme.onBackground
    val bg = if (night) Color.Black else MaterialTheme.colorScheme.background
    val pager = rememberPagerState { pages.size }
    var bookmarks by remember { mutableStateOf(vm.prefs.kneeboardBookmarks) }
    var showBookmarks by remember { mutableStateOf(false) }
    var searching by remember { mutableStateOf(false) }
    var query by remember { mutableStateOf("") }
    val index = pages.map { it.index }
    fun goTo(i: Int) { scope.launch { pager.animateScrollToPage(i.coerceIn(0, (pages.size - 1).coerceAtLeast(0))) } }
    val currentKey = pages.getOrNull(pager.currentPage)?.index?.key

    Column(Modifier.fillMaxSize().background(bg)) {
        androidx.compose.foundation.layout.FlowRow(Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 6.dp),
            horizontalArrangement = Arrangement.spacedBy(12.dp), verticalArrangement = Arrangement.Center) {
            Column(Modifier.widthIn(min = 200.dp, max = 520.dp)) {
                Text(manifest?.let { listOf(it.mission, it.aircraft, it.unit).filter(String::isNotBlank).joinToString(" · ") } ?: "No kneeboard yet",
                    color = fg, fontWeight = FontWeight.SemiBold)
                Text(manifest?.let { "Synced " + DateFormat.getTimeInstance(DateFormat.SHORT).format(Date(it.receivedAt)) }
                    ?: "Pages arrive automatically when you start a flight in DCS", color = fg.copy(alpha = 0.7f), fontSize = 12.sp)
            }
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                // bookmark the page you are looking at
                IconButton(onClick = {
                    currentKey?.let { k -> bookmarks = if (k in bookmarks) bookmarks - k else bookmarks + k; vm.prefs.kneeboardBookmarks = bookmarks }
                }, enabled = currentKey != null) {
                    Icon(if (currentKey != null && currentKey in bookmarks) Icons.Filled.Star else Icons.Outlined.Star,
                        if (currentKey != null && currentKey in bookmarks) "Remove bookmark" else "Bookmark this page", tint = fg)
                }
                Box {
                    OutlinedButton(onClick = { showBookmarks = true }) { Text("Bookmarks (${KneeboardIndex.bookmarked(index, bookmarks).size})") }
                    DropdownMenu(expanded = showBookmarks, onDismissRequest = { showBookmarks = false }) {
                        val marked = KneeboardIndex.bookmarked(index, bookmarks)
                        if (marked.isEmpty()) DropdownMenuItem(text = { Text("No bookmarks yet: tap ☆ on a page") }, onClick = { showBookmarks = false })
                        marked.forEach { (i, p) -> DropdownMenuItem(text = { Text("★ ${p.title}") }, onClick = { showBookmarks = false; goTo(i) }) }
                    }
                }
                IconButton(onClick = { searching = !searching }) { Icon(Icons.Filled.Search, "Search the kneeboard", tint = fg) }
                Text("Night", color = fg)
                Switch(night, { night = it; vm.prefs.kneeboardNight = it })
                OutlinedButton(onClick = { vm.link.syncKneeboard() }) { Text("Sync now") }
            }
        }
        manifest?.warnings?.forEach { Text("⚠ $it", color = MaterialTheme.colorScheme.error, fontSize = 12.sp, modifier = Modifier.padding(horizontal = 12.dp)) }

        if (searching) {
            OutlinedTextField(query, { query = it }, singleLine = true, placeholder = { Text("Search: waypoint, frequency, callsign, image name…") },
                modifier = Modifier.fillMaxWidth().padding(horizontal = 12.dp))
            val hits = KneeboardIndex.search(index, query)
            if (query.isNotBlank()) Column(Modifier.fillMaxWidth().heightIn(max = 260.dp).verticalScroll(rememberScrollState()).padding(horizontal = 12.dp)) {
                if (hits.isEmpty()) Text("Nothing found", color = fg.copy(alpha = 0.7f), modifier = Modifier.padding(8.dp))
                hits.forEach { h ->
                    Column(Modifier.fillMaxWidth().clickable { goTo(h.index); searching = false }.padding(vertical = 6.dp)) {
                        Text(h.page.title, color = fg, fontWeight = FontWeight.SemiBold)
                        Text(h.snippet, color = fg.copy(alpha = 0.75f), fontSize = 12.sp, maxLines = 2)
                    }
                }
            }
        }

        if (pages.isEmpty()) {
            Text("Start a flight in DCS with the PC app running — briefing, route, radio presets and kneeboard images appear here.",
                color = fg, modifier = Modifier.padding(24.dp))
            return@Column
        }
        ScrollableTabRow(selectedTabIndex = pager.currentPage.coerceAtMost(pages.size - 1), edgePadding = 8.dp, containerColor = bg, contentColor = fg) {
            pages.forEachIndexed { i, p ->
                Tab(selected = pager.currentPage == i, onClick = { scope.launch { pager.animateScrollToPage(i) } },
                    text = { Text((if (p.index.key in bookmarks) "★ " else "") + p.title, maxLines = 1) })
            }
        }
        HorizontalPager(pager, Modifier.fillMaxSize(), key = { pages[it].title + it }) { i ->
            when (val p = pages[i]) {
                is KneePage.Plan -> PlanPage(p, fmt, fg)
                is KneePage.Pc -> PcPage(p.page, { vm.kneeboard.imageFile(it) }, imagesVersion, night, fmt, fg)
            }
        }
    }
}

/** One page from the PC, by kind. Used by the Kneeboard tab and by the UI tests. */
@Composable
internal fun PcPage(page: KbPage, imageFile: (String) -> File, imagesVersion: Int, night: Boolean, fmt: CoordFormat, fg: Color) {
    when (page.kind) {
        "image" -> page.hash?.let { ImagePage(imageFile(it), page, imagesVersion, night) }
        "briefing" -> BriefingPage(page.data ?: JSONObject(), fmt, fg)
        "route" -> RoutePage(page.data ?: JSONObject(), fmt, fg)
        "radios" -> RadiosPage(page.data ?: JSONObject(), fg)
        else -> Text("Unknown page type '${page.kind}' — update the app", color = fg, modifier = Modifier.padding(16.dp))
    }
}

@Composable
internal fun ImagePage(file: File, page: KbPage, version: Int, night: Boolean) {
    val bitmap = remember(file.path, version, file.exists()) {
        if (!file.exists()) null else runCatching {
            // decode at a size the screen can use (kneeboard scans are often 2-4k px)
            val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
            BitmapFactory.decodeFile(file.path, bounds)
            var sample = 1
            while (maxOf(bounds.outWidth, bounds.outHeight) / sample > 3000) sample *= 2
            BitmapFactory.decodeFile(file.path, BitmapFactory.Options().apply { inSampleSize = sample })?.asImageBitmap()
        }.getOrNull()
    }
    if (bitmap == null) {
        Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
            Column(horizontalAlignment = Alignment.CenterHorizontally) {
                CircularProgressIndicator()
                Text("Loading ${page.title} (${page.size / 1024} KB)…", modifier = Modifier.padding(top = 12.dp))
            }
        }
        return
    }
    var scale by remember { mutableFloatStateOf(1f) }
    var offset by remember { mutableStateOf(Offset.Zero) }
    Box(
        Modifier.fillMaxSize()
            .pointerInput(Unit) {
                // pinch to zoom, drag to pan while zoomed. A one-finger swipe at normal size is NOT consumed,
                // so the pager can still swipe to the next kneeboard page.
                awaitEachGesture {
                    awaitFirstDown(requireUnconsumed = false)
                    do {
                        val ev = awaitPointerEvent()
                        val pressed = ev.changes.count { it.pressed }
                        if (pressed > 1 || scale > 1f) {
                            scale = (scale * ev.calculateZoom()).coerceIn(1f, 6f)
                            offset = if (scale == 1f) Offset.Zero else offset + ev.calculatePan()
                            ev.changes.forEach { if (it.positionChanged()) it.consume() }
                        }
                    } while (ev.changes.any { it.pressed })
                }
            }
            .pointerInput(Unit) { detectTapGestures(onDoubleTap = { scale = if (scale > 1f) 1f else 2.5f; offset = Offset.Zero }) },
    ) {
        Image(bitmap, page.title, contentScale = ContentScale.Fit,
            modifier = Modifier.fillMaxSize().graphicsLayer {
                scaleX = scale; scaleY = scale; translationX = offset.x; translationY = offset.y
                alpha = if (night) 0.55f else 1f // dim bright scans at night
            })
    }
}

// ---------------------------------------------------------------- structured pages

@Composable
private fun PageColumn(content: @Composable () -> Unit) {
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp)) { content() }
}

@Composable
private fun H(text: String, fg: Color) =
    Text(text, color = fg, fontWeight = FontWeight.Bold, fontSize = 18.sp, modifier = Modifier.padding(top = 14.dp, bottom = 4.dp))

@Composable
private fun KV(k: String, v: String, fg: Color) {
    if (v.isBlank()) return
    Row(Modifier.padding(vertical = 2.dp)) {
        Text(k, color = fg.copy(alpha = 0.7f), modifier = Modifier.width(150.dp))
        Text(v, color = fg)
    }
}

/** Monospace table that scrolls sideways on narrow screens. */
@Composable
private fun Table(header: List<String>, rows: List<List<String>>, widths: List<Int>, fg: Color, highlight: (Int) -> Boolean = { false }) {
    Column(Modifier.horizontalScroll(rememberScrollState())) {
        Row { header.forEachIndexed { i, h -> Text(h, color = fg.copy(alpha = 0.7f), fontFamily = FontFamily.Monospace, fontSize = 13.sp, modifier = Modifier.width(widths[i].dp)) } }
        rows.forEachIndexed { r, row ->
            Row(Modifier.background(if (highlight(r)) fg.copy(alpha = 0.12f) else Color.Transparent).padding(vertical = 3.dp)) {
                row.forEachIndexed { i, c -> Text(c, color = fg, fontFamily = FontFamily.Monospace, fontSize = 15.sp, modifier = Modifier.width(widths[i].dp)) }
            }
        }
    }
}

private fun f0(d: Double) = String.format(Locale.US, "%.0f", d)
private fun f1(d: Double) = String.format(Locale.US, "%.1f", d)

@Composable
internal fun BriefingPage(d: JSONObject, fmt: CoordFormat, fg: Color) = PageColumn {
    Text(d.optString("mission"), color = fg, fontSize = 22.sp, fontWeight = FontWeight.Bold)
    KV("Map", d.optString("theatre"), fg)
    KV("Date / start", "${d.optString("date")}  ${d.optString("startTime")}", fg)
    KV("Coalition", d.optString("coalition"), fg)
    d.optJSONObject("flight")?.let { fl ->
        H("Flight ${fl.optString("group")}", fg)
        if (fl.optDouble("frequencyMHz", 0.0) > 0)
            KV("Flight freq", String.format(Locale.US, "%.3f MHz %s", fl.optDouble("frequencyMHz"), fl.optString("modulation")), fg)
        val members = fl.optJSONArray("members")
        if (members != null) Table(listOf("Callsign", "Unit", "Type", "#"),
            List(members.length()) { members.getJSONObject(it).let { m -> listOf(m.optString("callsign"), m.optString("name"), m.optString("type"), m.optString("onboard")) } },
            listOf(130, 170, 130, 50), fg) { members.getJSONObject(it).optBoolean("you") }
    }
    d.optJSONObject("bullseye")?.let { b -> H("Bullseye", fg); Text(Coords.format(b.getDouble("lat"), b.getDouble("lon"), fmt), color = fg, fontFamily = FontFamily.Monospace) }
    d.optJSONObject("weather")?.let { w ->
        H("Weather", fg)
        if (w.has("temperatureC")) KV("Temperature", "${f0(w.getDouble("temperatureC"))} °C", fg)
        if (w.has("qnhInHg")) KV("QNH", "${w.getDouble("qnhInHg")} inHg / ${f0(w.getDouble("qnhHpa"))} hPa", fg)
        w.optJSONArray("winds")?.let { ws -> for (i in 0 until ws.length()) ws.getJSONObject(i).let { x -> KV("Wind ${x.optString("level")}", "${f0(x.getDouble("fromDeg")).padStart(3, '0')}° / ${f0(x.getDouble("kts"))} kt", fg) } }
        w.optJSONObject("clouds")?.let { c -> KV("Clouds", listOf(c.optString("preset"), "base ${f0(c.optDouble("baseFt"))} ft", c.optString("precipitation")).filter(String::isNotBlank).joinToString(", "), fg) }
        if (w.has("visibilityKm")) KV("Visibility", "${w.getDouble("visibilityKm")} km", fg)
        if (w.has("fogVisibilityM")) KV("Fog", "visibility ${f0(w.getDouble("fogVisibilityM"))} m", fg)
    }
    if (d.optString("task").isNotBlank()) { H("Task", fg); Text(d.optString("task"), color = fg) }
    if (d.optString("description").isNotBlank()) { H("Situation", fg); Text(d.optString("description"), color = fg) }
}

/** Waypoint table with course (°T) and distance (NM) per leg, shared by route and plan pages. */
@Composable
private fun LegTable(rows: List<LegRow>, fmt: CoordFormat, fg: Color, extra: List<String>, extraWidths: List<Int>) {
    var total = 0.0
    val table = rows.mapIndexed { i, r ->
        val prev = rows.getOrNull(i - 1)
        val leg = if (prev?.lat != null && r.lat != null) {
            val dist = Coords.distanceNm(prev.lat, prev.lon!!, r.lat, r.lon!!)
            total += dist
            "${f0(Coords.courseDeg(prev.lat, prev.lon, r.lat, r.lon)).padStart(3, '0')}° ${f1(dist)}"
        } else "—"
        listOf(r.n, r.name, r.lat?.let { Coords.format(it, r.lon!!, fmt) } ?: "—", leg) + r.extra
    }
    Table(listOf("#", "Name", "Position", "Crs°T NM") + extra, table, listOf(44, 140, 330, 120) + extraWidths, fg)
    Spacer(Modifier.height(8.dp))
    Text("Total ${f1(total)} NM", color = fg, fontWeight = FontWeight.SemiBold)
}

private data class LegRow(val n: String, val name: String, val lat: Double?, val lon: Double?, val extra: List<String>)

@Composable
internal fun RoutePage(d: JSONObject, fmt: CoordFormat, fg: Color) = PageColumn {
    Text("Route — ${d.optString("group")}", color = fg, fontSize = 20.sp, fontWeight = FontWeight.Bold)
    val pts = d.optJSONArray("points") ?: return@PageColumn
    val rows = List(pts.length()) { i ->
        val p = pts.getJSONObject(i)
        LegRow(p.optString("n"), p.optString("name").ifBlank { p.optString("type") },
            if (p.has("lat")) p.getDouble("lat") else null, if (p.has("lon")) p.getDouble("lon") else null,
            listOf("${f0(p.optDouble("altFt"))} ${if (p.optString("altType") == "RADIO") "AGL" else "MSL"}", "${f0(p.optDouble("speedKts"))} kt", p.optString("eta")))
    }
    LegTable(rows, fmt, fg, listOf("Alt ft", "Speed", "ETA"), listOf(120, 80, 90))
}

@Composable
private fun PlanPage(p: KneePage.Plan, fmt: CoordFormat, fg: Color) = PageColumn {
    Text(p.title, color = fg, fontSize = 20.sp, fontWeight = FontWeight.Bold)
    val rows = p.points.mapIndexed { i, w -> LegRow("${p.startIndex + i}", w.name, w.lat, w.lon, listOf("${f0(Coords.feet(w.elevM))}", w.note)) }
    LegTable(rows, fmt, fg, listOf("Elev ft", "Note"), listOf(80, 260))
}

@OptIn(androidx.compose.foundation.layout.ExperimentalLayoutApi::class)
@Composable
internal fun RadiosPage(d: JSONObject, fg: Color) = PageColumn {
    val radios = d.optJSONArray("radios") ?: return@PageColumn
    // radios side by side, wrapping on narrow screens. No horizontalScroll here: each Table scrolls itself, and a
    // horizontally scrolling container inside another one crashes Compose (the kneeboard "radios tab" crash).
    androidx.compose.foundation.layout.FlowRow(horizontalArrangement = Arrangement.spacedBy(32.dp)) {
        for (i in 0 until radios.length()) {
            val r = radios.getJSONObject(i)
            Column {
                H(r.optString("name"), fg)
                val ch = r.getJSONArray("channels")
                Table(listOf("Ch", "MHz", ""), List(ch.length()) { j -> ch.getJSONObject(j).let { c -> listOf("${c.optInt("ch")}", String.format(Locale.US, "%.3f", c.optDouble("mhz")), c.optString("mod")) } },
                    listOf(40, 100, 40), fg)
            }
        }
    }
}
