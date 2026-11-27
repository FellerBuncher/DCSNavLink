package com.dcsnavlink.app.ui

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.dcsnavlink.app.net.LinkState

@Composable
fun ConnectScreen(vm: AppViewModel) {
    val link by vm.link.state.collectAsStateWithLifecycle()
    val dcs by vm.link.dcs.collectAsStateWithLifecycle()
    val found by vm.found.collectAsStateWithLifecycle()
    val scanning by vm.scanning.collectAsStateWithLifecycle()
    val module by vm.currentModule.collectAsStateWithLifecycle()
    var host by remember { mutableStateOf(vm.prefs.host) }
    var port by remember { mutableStateOf(vm.prefs.port.toString()) }
    var pw by remember { mutableStateOf(vm.prefs.password) }
    var auto by remember { mutableStateOf(vm.prefs.autoConnect) }

    LaunchedEffect(Unit) { if (link !is LinkState.Connected) vm.scan() }

    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            androidx.compose.foundation.Image(
                androidx.compose.ui.res.painterResource(com.dcsnavlink.app.R.drawable.badge), contentDescription = null,
                modifier = Modifier.size(72.dp),
            )
            Text("DCSNavLink", style = MaterialTheme.typography.headlineMedium, modifier = Modifier.padding(start = 16.dp))
        }
        SectionCard("Status") {
            LinkStatusLine(link, dcs)
            if (link is LinkState.Connected && dcs.inMission) {
                Text(
                    if (module != null) "Automatic entry supported: ${module!!.name} (${module!!.coordinateFormat})"
                    else "${dcs.dcsType} has no automatic waypoint entry – you can still capture and plan.",
                    style = MaterialTheme.typography.bodyMedium, modifier = Modifier.padding(top = 8.dp),
                )
            }
        }

        SectionCard("PCs on this network") {
            Row(verticalAlignment = Alignment.CenterVertically) {
                OutlinedButton(onClick = { vm.scan() }, enabled = !scanning) { Text("Search") }
                if (scanning) CircularProgressIndicator(Modifier.padding(start = 12.dp).width(20.dp))
            }
            if (found.isEmpty() && !scanning) Text("None found. Check the PC app is running, both devices are on the same Wi-Fi, and Windows Firewall allows DCSNavLink (private networks).", style = MaterialTheme.typography.bodySmall, modifier = Modifier.padding(top = 8.dp))
            found.forEach { s ->
                Text("${s.name}  —  ${s.host}:${s.port}", modifier = Modifier.fillMaxWidth().clickable { host = s.host; port = s.port.toString() }.padding(vertical = 10.dp))
            }
        }

        SectionCard("Connection") {
            Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                OutlinedTextField(host, { host = it }, label = { Text("PC address") }, singleLine = true, modifier = Modifier.weight(2f))
                OutlinedTextField(port, { port = it.filter(Char::isDigit) }, label = { Text("Port") }, singleLine = true,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number), modifier = Modifier.weight(1f))
            }
            OutlinedTextField(pw, { pw = it }, label = { Text("Shared password (set in the PC app)") }, singleLine = true,
                visualTransformation = PasswordVisualTransformation(), modifier = Modifier.fillMaxWidth().padding(top = 8.dp))
            Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(top = 8.dp)) {
                Switch(auto, { auto = it; vm.prefs.autoConnect = it })
                Text("Connect automatically on start", modifier = Modifier.padding(start = 8.dp))
            }
            Row(horizontalArrangement = Arrangement.spacedBy(12.dp), modifier = Modifier.padding(top = 12.dp)) {
                Button(onClick = { vm.connect(host, port.toIntOrNull() ?: 42100, pw) }, enabled = host.isNotBlank() && pw.isNotEmpty()) { Text("Connect") }
                OutlinedButton(onClick = { vm.disconnect() }, enabled = link !is LinkState.Disconnected) { Text("Disconnect") }
            }
        }

        module?.takeIf { it.preconditions.isNotEmpty() }?.let { m ->
            SectionCard("Before entering into the ${m.name}") { m.preconditions.forEach { Text("• $it") } }
        }
    }
}
