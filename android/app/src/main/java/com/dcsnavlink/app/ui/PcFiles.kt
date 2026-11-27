package com.dcsnavlink.app.ui

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.RadioButton
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import com.dcsnavlink.app.net.LinkState
import kotlinx.coroutines.launch
import org.json.JSONObject
import java.text.DateFormat
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

fun defaultFileName(prefix: String) = prefix + "-" + SimpleDateFormat("yyyy-MM-dd", Locale.US).format(Date())

/**
 * Saves waypoints / plans as a file in the PC's plan-files folder (the PC writes it; pick a OneDrive / Synology
 * folder in the PC settings to sync it). [content] builds the document when the user taps Save.
 */
@Composable
fun SaveToPcDialog(vm: AppViewModel, title: String, defaultName: String, content: () -> JSONObject, onDismiss: () -> Unit) {
    val scope = rememberCoroutineScope()
    var name by remember { mutableStateOf(defaultName) }
    var busy by remember { mutableStateOf(false) }
    var error by remember { mutableStateOf<String?>(null) }
    var askOverwrite by remember { mutableStateOf(false) }
    val connected = vm.link.state.value is LinkState.Connected

    fun save(overwrite: Boolean) = scope.launch {
        busy = true; error = null
        try {
            val r = vm.link.fileRequest(JSONObject().put("t", "fileSave").put("name", name.trim()).put("overwrite", overwrite).put("content", content()))
            if (r.optBoolean("exists")) askOverwrite = true
            else { vm.toast.tryEmit("Saved '${r.optString("name")}' on the PC"); onDismiss() }
        } catch (e: Exception) { error = e.message }
        busy = false
    }

    if (askOverwrite) {
        AlertDialog(
            onDismissRequest = { askOverwrite = false },
            title = { Text("'${name.trim()}' already exists") },
            text = { Text("Replace the file on the PC? Synced copies on other PCs are replaced too.") },
            confirmButton = { TextButton({ askOverwrite = false; save(true) }) { Text("Replace") } },
            dismissButton = { TextButton({ askOverwrite = false }) { Text("Keep it, change name") } },
        )
        return
    }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(title) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (!connected) Text("Connect to the PC first.", color = MaterialTheme.colorScheme.error)
                OutlinedTextField(name, { name = it }, label = { Text("File name") }, singleLine = true, enabled = !busy)
                Text("Saved by the PC in its plan-files folder (set in the PC app's settings, e.g. a OneDrive or Synology folder).",
                    style = MaterialTheme.typography.bodySmall)
                if (busy) CircularProgressIndicator()
                error?.let { Text(it, color = MaterialTheme.colorScheme.error) }
            }
        },
        confirmButton = { TextButton({ save(false) }, enabled = connected && !busy && name.isNotBlank()) { Text("Save") } },
        dismissButton = { TextButton(onDismiss) { Text("Cancel") } },
    )
}

/** Lists files in the PC's plan-files folder and imports the chosen one. */
@Composable
fun OpenFromPcDialog(vm: AppViewModel, onDismiss: () -> Unit) {
    val scope = rememberCoroutineScope()
    var items by remember { mutableStateOf<List<JSONObject>?>(null) }
    var folder by remember { mutableStateOf("") }
    var error by remember { mutableStateOf<String?>(null) }
    var loaded by remember { mutableStateOf<Pair<String, JSONObject>?>(null) }
    var busy by remember { mutableStateOf(false) }

    LaunchedEffect(Unit) {
        try {
            val r = vm.link.fileRequest(JSONObject().put("t", "files"))
            folder = r.optString("folder")
            val a = r.optJSONArray("items")
            items = if (a == null) emptyList() else List(a.length()) { a.getJSONObject(it) }
        } catch (e: Exception) { error = e.message; items = emptyList() }
    }

    loaded?.let { (name, doc) -> ImportDialog(vm, name, doc, onDone = onDismiss, onBack = { loaded = null }); return }

    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("Open from PC") },
        text = {
            Column {
                if (folder.isNotEmpty()) Text(folder, style = MaterialTheme.typography.bodySmall)
                error?.let { Text(it, color = MaterialTheme.colorScheme.error) }
                when {
                    items == null || busy -> CircularProgressIndicator(Modifier.padding(16.dp))
                    items!!.isEmpty() -> Text("No saved files yet.", modifier = Modifier.padding(vertical = 12.dp))
                    else -> LazyColumn(Modifier.heightIn(max = 420.dp)) {
                        items(items!!) { f ->
                            Column(Modifier.fillMaxWidth().clickable {
                                busy = true; error = null
                                scope.launch {
                                    try {
                                        val r = vm.link.fileRequest(JSONObject().put("t", "fileLoad").put("name", f.getString("name")))
                                        loaded = f.getString("name") to r.getJSONObject("content")
                                    } catch (e: Exception) { error = e.message }
                                    busy = false
                                }
                            }.padding(vertical = 10.dp)) {
                                Text(f.getString("name"), style = MaterialTheme.typography.titleSmall)
                                Text(DateFormat.getDateTimeInstance(DateFormat.MEDIUM, DateFormat.SHORT).format(Date(f.optLong("modified"))) +
                                        "  ·  ${(f.optLong("size") + 1023) / 1024} KB", style = MaterialTheme.typography.bodySmall)
                            }
                            HorizontalDivider()
                        }
                    }
                }
            }
        },
        confirmButton = {},
        dismissButton = { TextButton(onDismiss) { Text("Close") } },
    )
}

@Composable
private fun ImportDialog(vm: AppViewModel, name: String, doc: JSONObject, onDone: () -> Unit, onBack: () -> Unit) {
    val summary = remember(doc) { vm.repo.describe(doc) }
    val modules = vm.link.modules.value
    var anyAircraft by remember { mutableStateOf(true) }
    var asCopies by remember { mutableStateOf(false) }
    AlertDialog(
        onDismissRequest = onBack,
        title = { Text("Import '$name'") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                Text("${summary.waypoints} waypoints, ${summary.plans} flight plans")
                if (summary.aircraftIds.isNotEmpty())
                    Text("Plans were made for: " + summary.aircraftIds.joinToString { id -> modules.firstOrNull { it.id == id }?.name ?: id },
                        style = MaterialTheme.typography.bodySmall)
                if (summary.savedBy.isNotBlank() || summary.savedAt.isNotBlank())
                    Text("Saved ${summary.savedAt.take(16).replace('T', ' ')} by ${summary.savedBy}", style = MaterialTheme.typography.bodySmall)
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Checkbox(anyAircraft, { anyAircraft = it })
                    Column {
                        Text("Use with any aircraft")
                        Text("Plans follow the aircraft you fly (aircraft, route, seat and start number are cleared). Coordinates work on every module.",
                            style = MaterialTheme.typography.bodySmall)
                    }
                }
                Row(verticalAlignment = Alignment.CenterVertically) {
                    RadioButton(!asCopies, { asCopies = false })
                    Text("Update matching items (re-open a newer version of the same file)")
                }
                Row(verticalAlignment = Alignment.CenterVertically) {
                    RadioButton(asCopies, { asCopies = true })
                    Text("Add as copies (never replaces anything)")
                }
            }
        },
        confirmButton = {
            TextButton({
                val s = vm.repo.importDocument(doc, asCopies, anyAircraft)
                vm.toast.tryEmit("Imported ${s.waypoints} waypoints and ${s.plans} plans from '$name'")
                onDone()
            }) { Text("Import") }
        },
        dismissButton = { TextButton(onBack) { Text("Back") } },
    )
}
