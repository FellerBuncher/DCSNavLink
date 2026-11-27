package com.dcsnavlink.app.ui

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material3.IconButton
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Checkbox
import androidx.compose.material3.ExtendedFloatingActionButton
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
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
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.foundation.layout.Box
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.dcsnavlink.app.geo.CoordFormat
import com.dcsnavlink.app.geo.Coords
import com.dcsnavlink.app.model.FlightPlan
import com.dcsnavlink.app.model.Waypoint
import java.util.Locale

@Composable
fun WaypointsScreen(vm: AppViewModel) {
    val wps by vm.repo.waypoints.collectAsStateWithLifecycle()
    val plans by vm.repo.plans.collectAsStateWithLifecycle()
    val fmt by vm.coordFormat.collectAsStateWithLifecycle()
    var selected by remember { mutableStateOf(setOf<String>()) }
    var editing by remember { mutableStateOf<Waypoint?>(null) }
    var creating by remember { mutableStateOf(false) }
    var confirmDelete by remember { mutableStateOf(false) }
    var addToPlan by remember { mutableStateOf(false) }
    var deleteOne by remember { mutableStateOf<Waypoint?>(null) }
    var saving by remember { mutableStateOf(false) }
    var opening by remember { mutableStateOf(false) }
    if (saving) {
        val ids = if (selected.isEmpty()) wps.map { it.id }.toSet() else selected
        SaveToPcDialog(vm, "Save ${ids.size} waypoints to PC", defaultFileName("waypoints"),
            { vm.repo.exportSelection(emptySet(), ids) }, { saving = false })
    }
    if (opening) OpenFromPcDialog(vm) { opening = false }

    Box(Modifier.fillMaxSize()) {
        Column(Modifier.fillMaxSize().padding(16.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Text("Waypoints (${wps.size})", style = MaterialTheme.typography.headlineSmall, modifier = Modifier.weight(1f))
                OutlinedButton(onClick = { saving = true }, enabled = wps.isNotEmpty()) { Text(if (selected.isEmpty()) "Save all to PC" else "Save ${selected.size} to PC") }
                OutlinedButton(onClick = { opening = true }) { Text("Open from PC") }
                Picker("Format", fmt, CoordFormat.entries, { it.label }, vm::setFormat)
            }
            if (selected.isNotEmpty()) Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.padding(vertical = 8.dp)) {
                OutlinedButton(onClick = { addToPlan = true }) { Text("Add ${selected.size} to plan") }
                OutlinedButton(onClick = { vm.refreshElevations(selected.toList()) }) { Text("Elevation from DCS") }
                OutlinedButton(onClick = { confirmDelete = true }) { Text("Delete") }
                TextButton(onClick = { selected = emptySet() }) { Text("Clear") }
            }
            if (wps.isEmpty()) Text("No waypoints yet. Capture them from the F10 map or add one manually.", modifier = Modifier.padding(top = 24.dp))
            LazyColumn(Modifier.fillMaxSize()) {
                items(wps, key = { it.id }) { w ->
                    Row(Modifier.fillMaxWidth().clickable { editing = w }.padding(vertical = 6.dp), verticalAlignment = Alignment.CenterVertically) {
                        Checkbox(w.id in selected, { c -> selected = if (c) selected + w.id else selected - w.id })
                        Column(Modifier.weight(1f)) {
                            Text(w.name, style = MaterialTheme.typography.titleMedium)
                            Text(Coords.format(w.lat, w.lon, fmt), fontFamily = FontFamily.Monospace, style = MaterialTheme.typography.bodySmall)
                        }
                        Text(String.format(Locale.US, "%.0f ft", Coords.feet(w.elevM)), modifier = Modifier.padding(horizontal = 8.dp))
                        IconButton({ editing = w }) { Icon(Icons.Filled.Edit, "Edit ${w.name}") }
                        IconButton({ deleteOne = w }) { Icon(Icons.Filled.Delete, "Delete ${w.name}") }
                    }
                    HorizontalDivider()
                }
            }
        }
        ExtendedFloatingActionButton(
            onClick = { creating = true }, icon = { Icon(Icons.Filled.Add, null) }, text = { Text("Manual waypoint") },
            modifier = Modifier.align(Alignment.BottomEnd).padding(16.dp),
        )
    }

    if (creating) WaypointDialog(null, vm.repo.nextWaypointName(), { vm.repo.upsertWaypoint(it); creating = false }, { creating = false })
    editing?.let { w ->
        WaypointDialog(w, w.name, { vm.repo.upsertWaypoint(it); editing = null }, { editing = null },
            onElevation = { vm.refreshElevations(listOf(w.id)); editing = null })
    }
    deleteOne?.let { w ->
        val usedIn = plans.filter { w.id in it.pointIds }
        AlertDialog(
            onDismissRequest = { deleteOne = null },
            title = { Text("Delete '${w.name}'?") },
            text = {
                Text(if (usedIn.isEmpty()) "It is not used in any flight plan."
                     else "It is also removed from ${usedIn.size} flight plan(s): ${usedIn.joinToString { it.name }}.")
            },
            confirmButton = { TextButton({ vm.repo.deleteWaypoint(w.id); selected = selected - w.id; deleteOne = null }) { Text("Delete") } },
            dismissButton = { TextButton({ deleteOne = null }) { Text("Cancel") } },
        )
    }
    if (confirmDelete) AlertDialog(
        onDismissRequest = { confirmDelete = false },
        title = { Text("Delete ${selected.size} waypoint(s)?") },
        text = { Text("They are also removed from every flight plan.") },
        confirmButton = { TextButton({ selected.forEach(vm.repo::deleteWaypoint); selected = emptySet(); confirmDelete = false }) { Text("Delete") } },
        dismissButton = { TextButton({ confirmDelete = false }) { Text("Cancel") } },
    )
    if (addToPlan) PlanPickerDialog(plans, onPick = { p ->
        val plan = p ?: FlightPlan(name = "Plan ${plans.size + 1}")
        vm.repo.upsertPlan(plan.copy(pointIds = plan.pointIds + wps.filter { it.id in selected }.map { it.id }))
        selected = emptySet()
        addToPlan = false
    }, onDismiss = { addToPlan = false })
}

@Composable
private fun PlanPickerDialog(plans: List<FlightPlan>, onPick: (FlightPlan?) -> Unit, onDismiss: () -> Unit) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("Add to flight plan") },
        text = {
            Column {
                plans.forEach { p -> Text(p.name, modifier = Modifier.fillMaxWidth().clickable { onPick(p) }.padding(vertical = 12.dp)) }
                Text("+ New plan", color = MaterialTheme.colorScheme.primary, modifier = Modifier.fillMaxWidth().clickable { onPick(null) }.padding(vertical = 12.dp))
            }
        },
        confirmButton = {},
        dismissButton = { TextButton(onDismiss) { Text("Cancel") } },
    )
}

/** Create/edit a waypoint. Lat/lon accept decimal, DDM or DMS with or without hemisphere letters. */
@Composable
fun WaypointDialog(existing: Waypoint?, defaultName: String, onSave: (Waypoint) -> Unit, onDismiss: () -> Unit, onElevation: (() -> Unit)? = null) {
    var name by remember { mutableStateOf(existing?.name ?: defaultName) }
    var lat by remember { mutableStateOf(existing?.let { Coords.ddm(it.lat, true, 4).replace("°", " ").replace("'", "") } ?: "") }
    var lon by remember { mutableStateOf(existing?.let { Coords.ddm(it.lon, false, 4).replace("°", " ").replace("'", "") } ?: "") }
    var elevFt by remember { mutableStateOf(existing?.let { String.format(Locale.US, "%.0f", Coords.feet(it.elevM)) } ?: "0") }
    var note by remember { mutableStateOf(existing?.note ?: "") }
    val pLat = Coords.parseAngle(lat, true)
    val pLon = Coords.parseAngle(lon, false)
    val pElev = elevFt.toDoubleOrNull()
    val valid = name.isNotBlank() && pLat != null && pLon != null && pElev != null

    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(if (existing == null) "New waypoint" else "Edit waypoint") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedTextField(name, { name = it }, label = { Text("Name") }, singleLine = true)
                OutlinedTextField(lat, { lat = it }, label = { Text("Latitude  (N41 12.3456 / 41.2058 / N41 12 20.7)") }, singleLine = true, isError = lat.isNotEmpty() && pLat == null)
                OutlinedTextField(lon, { lon = it }, label = { Text("Longitude (E041 47.1234 / 41.785)") }, singleLine = true, isError = lon.isNotEmpty() && pLon == null)
                if (pLat != null && pLon != null) Text(Coords.format(pLat, pLon, CoordFormat.MGRS), fontFamily = FontFamily.Monospace, style = MaterialTheme.typography.bodySmall)
                OutlinedTextField(elevFt, { elevFt = it }, label = { Text("Elevation (ft MSL)") }, singleLine = true,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number), isError = pElev == null)
                OutlinedTextField(note, { note = it }, label = { Text("Note") })
                if (onElevation != null) TextButton(onElevation) { Text("Set elevation from DCS terrain") }
            }
        },
        confirmButton = {
            TextButton(enabled = valid, onClick = {
                onSave((existing ?: Waypoint(name = name, lat = 0.0, lon = 0.0, elevM = 0.0))
                    .copy(name = name.trim(), lat = pLat!!, lon = pLon!!, elevM = pElev!! / 3.28083989501312, note = note))
            }) { Text("Save") }
        },
        dismissButton = { TextButton(onDismiss) { Text("Cancel") } },
    )
}
