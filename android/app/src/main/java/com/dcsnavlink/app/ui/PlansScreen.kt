package com.dcsnavlink.app.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material.icons.filled.KeyboardArrowDown
import androidx.compose.material.icons.filled.KeyboardArrowUp
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Checkbox
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.dcsnavlink.app.geo.Coords
import com.dcsnavlink.app.model.FlightPlan
import com.dcsnavlink.app.model.ModuleInfo
import com.dcsnavlink.app.model.validate
import java.util.Locale

@Composable
fun PlansScreen(vm: AppViewModel, wide: Boolean) {
    val plans by vm.repo.plans.collectAsStateWithLifecycle()
    val entry by vm.entry.collectAsStateWithLifecycle()
    var selectedId by remember { mutableStateOf(plans.firstOrNull()?.id) }
    var checked by remember { mutableStateOf(setOf<String>()) }
    val selected = plans.firstOrNull { it.id == selectedId }

    Column(Modifier.fillMaxSize().padding(16.dp)) {
        entry?.let {
            Row(Modifier.fillMaxWidth().background(Color(0xFF1E4D33), RoundedCornerShape(8.dp)).padding(12.dp), verticalAlignment = Alignment.CenterVertically) {
                Text(it, modifier = Modifier.weight(1f))
                Button(onClick = vm::stopEntry) { Text("STOP") }
            }
        }
        if (wide) Row(Modifier.fillMaxSize().padding(top = 8.dp)) {
            PlanList(vm, plans, selectedId, checked, { selectedId = it }, { checked = it }, Modifier.width(if (androidx.compose.ui.platform.LocalConfiguration.current.screenWidthDp >= 1000) 360.dp else 300.dp).fillMaxHeight(), { if (selectedId == it) selectedId = null })
            Column(Modifier.weight(1f).padding(start = 16.dp)) {
                if (selected != null) PlanEditor(vm, selected, onDeleted = { selectedId = null }) else Text("Select or create a flight plan.")
            }
        } else {
            if (selected == null) PlanList(vm, plans, selectedId, checked, { selectedId = it }, { checked = it }, Modifier.fillMaxSize(), { if (selectedId == it) selectedId = null })
            else Column {
                TextButton({ selectedId = null }) { Text("← All plans") }
                PlanEditor(vm, selected, onDeleted = { selectedId = null })
            }
        }
    }
}

@Composable
@OptIn(androidx.compose.foundation.layout.ExperimentalLayoutApi::class)
private fun PlanList(
    vm: AppViewModel, plans: List<FlightPlan>, selectedId: String?, checked: Set<String>,
    onSelect: (String) -> Unit, onCheck: (Set<String>) -> Unit, modifier: Modifier,
    onDeleted: (String) -> Unit = {},
) {
    var saving by remember { mutableStateOf(false) }
    var opening by remember { mutableStateOf(false) }
    var deletePlan by remember { mutableStateOf<FlightPlan?>(null) }
    deletePlan?.let { p ->
        AlertDialog(
            onDismissRequest = { deletePlan = null },
            title = { Text("Delete flight plan '${p.name}'?") },
            text = { Text("Its ${p.pointIds.size} waypoints stay in the Waypoints list.") },
            confirmButton = {
                TextButton({ vm.repo.deletePlan(p.id); onCheck(checked - p.id); onDeleted(p.id); deletePlan = null }) { Text("Delete") }
            },
            dismissButton = { TextButton({ deletePlan = null }) { Text("Cancel") } },
        )
    }
    if (saving) {
        // checked plans (or all), each with the waypoints it uses
        val ids = if (checked.isEmpty()) plans.map { it.id }.toSet() else checked
        val single = plans.singleOrNull { it.id in ids }
        SaveToPcDialog(vm, "Save ${ids.size} flight plan${if (ids.size == 1) "" else "s"} to PC",
            single?.name ?: defaultFileName("flightplans"), { vm.repo.exportSelection(ids, emptySet()) }, { saving = false })
    }
    if (opening) OpenFromPcDialog(vm) { opening = false }
    Column(modifier) {
        Text("Flight plans", style = MaterialTheme.typography.headlineSmall)
        androidx.compose.foundation.layout.FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.padding(vertical = 8.dp)) {
            OutlinedButton(onClick = { val p = FlightPlan(name = "Plan ${plans.size + 1}"); vm.repo.upsertPlan(p); onSelect(p.id) }) { Text("New") }
            if (checked.isNotEmpty()) Button(onClick = { vm.enterPlans(plans.filter { it.id in checked }) }) { Text("Enter ${checked.size}") }
            OutlinedButton(onClick = { saving = true }, enabled = plans.isNotEmpty()) { Text(if (checked.isEmpty()) "Save all to PC" else "Save ${checked.size} to PC") }
            OutlinedButton(onClick = { opening = true }) { Text("Open from PC") }
        }
        LazyColumn {
            itemsIndexed(plans, key = { _, p -> p.id }) { _, p ->
                Row(
                    Modifier.fillMaxWidth()
                        .background(if (p.id == selectedId) MaterialTheme.colorScheme.surfaceVariant else Color.Transparent, RoundedCornerShape(6.dp))
                        .clickable { onSelect(p.id) }.padding(vertical = 4.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Checkbox(p.id in checked, { c -> onCheck(if (c) checked + p.id else checked - p.id) })
                    Column(Modifier.weight(1f)) {
                        Text(p.name, style = MaterialTheme.typography.titleMedium)
                        val target = listOfNotNull(
                            vm.link.modules.value.firstOrNull { it.id == p.moduleId }?.name ?: "current aircraft",
                            p.route?.let { "route $it" }, p.startIndex?.let { "from #$it" },
                        ).joinToString(" · ")
                        Text("${p.pointIds.size} points · $target", style = MaterialTheme.typography.bodySmall)
                    }
                    IconButton({ onSelect(p.id) }) { Icon(Icons.Filled.Edit, "Edit ${p.name}") }
                    IconButton({ deletePlan = p }) { Icon(Icons.Filled.Delete, "Delete ${p.name}") }
                }
            }
        }
    }
}

@OptIn(androidx.compose.foundation.layout.ExperimentalLayoutApi::class)
@Composable
private fun PlanEditor(vm: AppViewModel, plan: FlightPlan, onDeleted: () -> Unit) {
    val modules by vm.link.modules.collectAsStateWithLifecycle()
    val current by vm.currentModule.collectAsStateWithLifecycle()
    val fmt by vm.coordFormat.collectAsStateWithLifecycle()
    val wps by vm.repo.waypoints.collectAsStateWithLifecycle()
    val points = remember(plan, wps) { vm.repo.resolve(plan) }
    val module: ModuleInfo? = modules.firstOrNull { it.id == plan.moduleId } ?: current
    val issues = plan.validate(module, points)
    var name by remember(plan.id) { mutableStateOf(plan.name) }
    var startText by remember(plan.id) { mutableStateOf(plan.startIndex?.toString() ?: "") }
    var adding by remember { mutableStateOf(false) }
    var editingPoint by remember { mutableStateOf<com.dcsnavlink.app.model.Waypoint?>(null) }
    var confirmDelete by remember { mutableStateOf(false) }
    fun save(p: FlightPlan) = vm.repo.upsertPlan(p)

    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState())) {
        OutlinedTextField(name, { name = it; save(plan.copy(name = it)) }, label = { Text("Plan name") }, singleLine = true, modifier = Modifier.fillMaxWidth())

        // FlowRow: wraps on narrow panes (portrait tablets) instead of squeezing the fields
        androidx.compose.foundation.layout.FlowRow(horizontalArrangement = Arrangement.spacedBy(16.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.padding(top = 12.dp)) {
            Picker("Aircraft", modules.firstOrNull { it.id == plan.moduleId }, listOf<ModuleInfo?>(null) + modules,
                { it?.name ?: "Detect from DCS${current?.let { c -> " (${c.name})" } ?: ""}" },
                { save(plan.copy(moduleId = it?.id, route = null, seat = null)) })
            if (module?.routes?.isNotEmpty() == true)
                Picker("Route / sequence", plan.route, listOf<String?>(null) + module.routes,
                    { r -> (r ?: "default (${module.routes.first()})") + module.routeMaxPoints[r ?: module.routes.first()]?.let { " · max $it" }.orEmpty() },
                    { save(plan.copy(route = it)) })
            if (module?.seats?.isNotEmpty() == true)
                Picker("Seat", plan.seat, listOf<String?>(null) + module.seats, { it ?: "auto" }, { save(plan.copy(seat = it)) })
            if (module?.supportsStartIndex == true && module.maxPointsFor(plan.route) != 1)
                OutlinedTextField(startText, { t -> startText = t.filter(Char::isDigit); save(plan.copy(startIndex = startText.toIntOrNull())) },
                    label = { Text("Start #  (${module.minIndex}–${module.maxIndex})") }, placeholder = { Text("${module.defaultStartIndex}") },
                    singleLine = true, keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number), modifier = Modifier.width(150.dp))
        }

        issues.forEach { Text("⚠ $it", color = MaterialTheme.colorScheme.error, modifier = Modifier.padding(top = 6.dp)) }
        module?.let { m -> if (m.preconditions.isNotEmpty()) Text("Before entering: " + m.preconditions.joinToString("; "), style = MaterialTheme.typography.bodySmall, modifier = Modifier.padding(top = 8.dp)) }

        androidx.compose.foundation.layout.FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalArrangement = Arrangement.spacedBy(4.dp), modifier = Modifier.padding(vertical = 12.dp)) {
            Button(onClick = { vm.enterPlans(listOf(plan)) }, enabled = points.isNotEmpty()) { Text("Enter into aircraft") }
            OutlinedButton(onClick = { adding = true }) { Text("Add waypoints") }
            OutlinedButton(onClick = { vm.refreshElevations(plan.pointIds) }, enabled = points.isNotEmpty()) { Text("Elevations from DCS") }
            TextButton(onClick = { confirmDelete = true }) { Text("Delete plan") }
        }

        val start = plan.startIndex ?: module?.defaultStartIndex ?: 1
        Column(Modifier.heightIn(max = 2000.dp)) {
            points.forEachIndexed { i, w ->
                Column(Modifier.fillMaxWidth().clickable { editingPoint = w }.padding(vertical = 4.dp)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text("#${start + i}", modifier = Modifier.width(48.dp), color = MaterialTheme.colorScheme.secondary)
                    Text(w.name, style = MaterialTheme.typography.titleSmall, modifier = Modifier.weight(1f))
                    IconButton({ save(plan.copy(pointIds = plan.pointIds.move(i, i - 1))) }, enabled = i > 0) { Icon(Icons.Filled.KeyboardArrowUp, "Up") }
                    IconButton({ save(plan.copy(pointIds = plan.pointIds.move(i, i + 1))) }, enabled = i < points.size - 1) { Icon(Icons.Filled.KeyboardArrowDown, "Down") }
                    IconButton({ editingPoint = w }) { Icon(Icons.Filled.Edit, "Edit ${w.name}") }
                    IconButton({ save(plan.copy(pointIds = plan.pointIds.filterIndexed { j, _ -> j != i })) }) { Icon(Icons.Filled.Close, "Remove from plan") }
                }
                // position on its own full-width line (no wrapping into a narrow column)
                Text(Coords.format(w.lat, w.lon, fmt) + String.format(Locale.US, "   %.0f ft", Coords.feet(w.elevM)),
                    fontFamily = FontFamily.Monospace, style = MaterialTheme.typography.bodySmall, modifier = Modifier.padding(start = 48.dp))
                }
                HorizontalDivider()
            }
        }
    }

    editingPoint?.let { w ->
        // edits the waypoint itself, so every plan that uses it shows the change
        WaypointDialog(w, w.name, { vm.repo.upsertWaypoint(it); editingPoint = null }, { editingPoint = null },
            onElevation = { vm.refreshElevations(listOf(w.id)); editingPoint = null })
    }
    if (adding) AddPointsDialog(vm, onAdd = { ids -> save(plan.copy(pointIds = plan.pointIds + ids)); adding = false }, onDismiss = { adding = false })
    if (confirmDelete) AlertDialog(
        onDismissRequest = { confirmDelete = false },
        title = { Text("Delete '${plan.name}'?") }, text = { Text("Waypoints stay in the library.") },
        confirmButton = { TextButton({ vm.repo.deletePlan(plan.id); confirmDelete = false; onDeleted() }) { Text("Delete") } },
        dismissButton = { TextButton({ confirmDelete = false }) { Text("Cancel") } },
    )
}

private fun <T> List<T>.move(from: Int, to: Int): List<T> {
    if (to !in indices) return this
    val m = toMutableList()
    m.add(to, m.removeAt(from))
    return m
}

@Composable
private fun AddPointsDialog(vm: AppViewModel, onAdd: (List<String>) -> Unit, onDismiss: () -> Unit) {
    val wps by vm.repo.waypoints.collectAsStateWithLifecycle()
    var picked by remember { mutableStateOf(listOf<String>()) } // keeps tap order
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("Add waypoints (tap in order)") },
        text = {
            LazyColumn(Modifier.heightIn(max = 480.dp)) {
                itemsIndexed(wps, key = { _, w -> w.id }) { _, w ->
                    val idx = picked.indexOf(w.id)
                    Row(Modifier.fillMaxWidth().clickable { picked = if (idx >= 0) picked - w.id else picked + w.id }.padding(vertical = 8.dp),
                        verticalAlignment = Alignment.CenterVertically) {
                        Text(if (idx >= 0) "${idx + 1}" else "", modifier = Modifier.width(32.dp), color = MaterialTheme.colorScheme.primary)
                        Text(w.name)
                    }
                }
            }
        },
        confirmButton = { TextButton({ onAdd(picked) }, enabled = picked.isNotEmpty()) { Text("Add ${picked.size}") } },
        dismissButton = { TextButton(onDismiss) { Text("Cancel") } },
    )
}
