package com.dcsnavlink.app.ui

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.layout.heightIn
import kotlinx.coroutines.launch
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Slider
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.dcsnavlink.app.geo.CoordFormat
import org.json.JSONObject

@Composable
fun SettingsScreen(vm: AppViewModel) {
    val ctx = LocalContext.current
    val fmt by vm.coordFormat.collectAsStateWithLifecycle()
    val modules by vm.link.modules.collectAsStateWithLifecycle()
    var autoF10 by remember { mutableStateOf(vm.prefs.autoCaptureOnF10) }
    var kbAuto by remember { mutableStateOf(vm.prefs.openKneeboardOnFlightStart) }
    var dumpText by remember { mutableStateOf<String?>(null) }
    val dumpScope = androidx.compose.runtime.rememberCoroutineScope()
    var hz by remember { mutableFloatStateOf(vm.prefs.captureHz.toFloat()) }
    var delay by remember { mutableFloatStateOf(vm.prefs.extraDelayMs.toFloat()) }

    val export = rememberLauncherForActivityResult(ActivityResultContracts.CreateDocument("application/json")) { uri ->
        uri ?: return@rememberLauncherForActivityResult
        runCatching { ctx.contentResolver.openOutputStream(uri)!!.use { it.write(vm.repo.exportJson().toString(2).toByteArray()) } }
            .onSuccess { vm.toast.tryEmit("Exported") }.onFailure { vm.toast.tryEmit("Export failed: ${it.message}") }
    }
    val import = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        uri ?: return@rememberLauncherForActivityResult
        runCatching { ctx.contentResolver.openInputStream(uri)!!.use { vm.repo.importJson(JSONObject(it.readBytes().decodeToString()), replace = false) } }
            .onSuccess { vm.toast.tryEmit("Imported") }.onFailure { vm.toast.tryEmit("Import failed: ${it.message}") }
    }

    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp)) {
        Text("Settings", style = MaterialTheme.typography.headlineSmall)
        SectionCard("Display") {
            Picker("Coordinate format", fmt, CoordFormat.entries, { it.label }, vm::setFormat)
        }
        SectionCard("F10 capture") {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Switch(autoF10, { autoF10 = it; vm.prefs.autoCaptureOnF10 = it })
                Text("Jump to Capture when DCS opens the F10 map", modifier = Modifier.padding(start = 8.dp))
            }
            Text("Position updates: ${hz.toInt()} per second (lower = less work for DCS)", modifier = Modifier.padding(top = 12.dp))
            Slider(hz, { hz = it }, valueRange = 1f..10f, steps = 8, onValueChangeFinished = { vm.prefs.captureHz = hz.toInt() })
        }
        SectionCard("Kneeboard") {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Switch(kbAuto, { kbAuto = it; vm.prefs.openKneeboardOnFlightStart = it })
                Text("Open the Kneeboard when a new flight starts", modifier = Modifier.padding(start = 8.dp))
            }
        }
        SectionCard("Cockpit entry") {
            Text("Extra delay per button press: ${delay.toInt()} ms (raise if presses get missed in multiplayer or at low FPS)")
            Slider(delay, { delay = it }, valueRange = 0f..300f, steps = 11, onValueChangeFinished = { vm.prefs.extraDelayMs = delay.toInt() })
        }
        SectionCard("Data") {
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedButton({ export.launch("dcsnavlink-plans.json") }) { Text("Export waypoints & plans") }
                OutlinedButton({ import.launch(arrayOf("application/json", "text/plain", "*/*")) }) { Text("Import") }
            }
        }
        SectionCard("Diagnostics") {
            Text("Reads the raw text of every cockpit display in DCS (for troubleshooting automatic entry, e.g. the F-14B(U) CDNU). " +
                "Also saved on the PC as display-dump.txt next to the log.", style = MaterialTheme.typography.bodySmall)
            OutlinedButton(onClick = {
                dumpScope.launch {
                    dumpText = "Reading…"
                    dumpText = runCatching { vm.link.dumpDisplays() }.getOrElse { "Failed: ${it.message}" }
                }
            }, modifier = Modifier.padding(top = 8.dp)) { Text("Read cockpit displays") }
        }
        dumpText?.let { text ->
            androidx.compose.material3.AlertDialog(
                onDismissRequest = { dumpText = null },
                title = { Text("Cockpit displays") },
                text = {
                    Text(text, fontFamily = androidx.compose.ui.text.font.FontFamily.Monospace, style = MaterialTheme.typography.bodySmall,
                        modifier = Modifier.heightIn(max = 520.dp).verticalScroll(rememberScrollState()))
                },
                confirmButton = {
                    androidx.compose.material3.TextButton({
                        val send = android.content.Intent(android.content.Intent.ACTION_SEND).setType("text/plain")
                            .putExtra(android.content.Intent.EXTRA_SUBJECT, "DCSNavLink cockpit display dump")
                            .putExtra(android.content.Intent.EXTRA_TEXT, text)
                        ctx.startActivity(android.content.Intent.createChooser(send, "Share"))
                    }) { Text("Share") }
                },
                dismissButton = { androidx.compose.material3.TextButton({ dumpText = null }) { Text("Close") } },
            )
        }
        val crash by vm.lastCrash.collectAsStateWithLifecycle()
        crash?.let { report ->
            SectionCard("Crash report from the last run") {
                Text(report.lines().take(6).joinToString("\n"), style = MaterialTheme.typography.bodySmall,
                    fontFamily = androidx.compose.ui.text.font.FontFamily.Monospace)
                Text("Also written to the PC's log (tray menu > Open log) when the tablet connects.", style = MaterialTheme.typography.bodySmall)
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.padding(top = 8.dp)) {
                    OutlinedButton({
                        val send = android.content.Intent(android.content.Intent.ACTION_SEND).setType("text/plain")
                            .putExtra(android.content.Intent.EXTRA_SUBJECT, "DCSNavLink crash report")
                            .putExtra(android.content.Intent.EXTRA_TEXT, report)
                        ctx.startActivity(android.content.Intent.createChooser(send, "Share crash report"))
                    }) { Text("Share") }
                    OutlinedButton({ vm.clearCrash() }) { Text("Clear") }
                }
            }
        }
        if (modules.isNotEmpty()) SectionCard("Aircraft with automatic entry (${modules.size})") {
            modules.forEach { m ->
                Text("${m.name} — ${m.coordinateFormat}" + (if (m.routes.isNotEmpty()) ", routes ${m.routes.joinToString("/")}" else "") +
                        (if (m.supportsStartIndex) ", start #${m.minIndex}-${m.maxIndex}" else ""), style = MaterialTheme.typography.bodySmall)
            }
        }
    }
}
