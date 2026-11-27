package com.dcsnavlink.app.ui

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ArrowDropDown
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import com.dcsnavlink.app.net.DcsState
import com.dcsnavlink.app.net.LinkState

@Composable
fun SectionCard(title: String? = null, modifier: Modifier = Modifier, content: @Composable () -> Unit) {
    Card(modifier.fillMaxWidth().padding(vertical = 6.dp), colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surface)) {
        Column(Modifier.padding(16.dp)) {
            if (title != null) {
                Text(title, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold)
                Spacer(Modifier.padding(4.dp))
            }
            content()
        }
    }
}

@Composable
fun <T> Picker(label: String, value: T, options: List<T>, display: (T) -> String, onPick: (T) -> Unit, modifier: Modifier = Modifier) {
    var open by remember { mutableStateOf(false) }
    Column(modifier) {
        Text(label, style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Box {
            OutlinedButton(onClick = { open = true }) {
                Text(display(value))
                Icon(Icons.Filled.ArrowDropDown, null)
            }
            DropdownMenu(expanded = open, onDismissRequest = { open = false }) {
                options.forEach { o -> DropdownMenuItem(text = { Text(display(o)) }, onClick = { onPick(o); open = false }) }
            }
        }
    }
}

@Composable
fun StatusDot(color: Color) {
    Box(Modifier.width(10.dp).padding(end = 0.dp)) { Text("●", color = color) }
}

@Composable
fun LinkStatusLine(link: LinkState, dcs: DcsState) {
    val (color, text) = when (link) {
        is LinkState.Connected -> when {
            dcs.inMission -> Color(0xFF3DDC84) to "${link.serverName} · ${dcs.dcsType}${if (dcs.f10) " · F10 map" else ""}"
            dcs.hookAlive -> Color(0xFFFFC107) to "${link.serverName} · DCS running, no aircraft"
            dcs.guiAlive -> Color(0xFFFF6B6B) to "${link.serverName} · DCS is running, but DCSNavLink's export script is not active. " +
                "Run the latest DCSNavLink Setup on the PC and restart the mission. Details: Saved Games\\DCS\\Logs\\dcs.log, search DCSNAVLINK."
            else -> Color(0xFFFFC107) to "${link.serverName} · waiting for DCS (start a mission; if it is running, run DCSNavLink Setup on the PC)"
        }
        is LinkState.Connecting -> Color(0xFFFFC107) to "Connecting to ${link.host}…"
        is LinkState.Failed -> Color(0xFFFF6B6B) to (link.message + if (link.retrying) " · retrying" else "")
        LinkState.Disconnected -> Color.Gray to "Not connected"
    }
    Row(verticalAlignment = Alignment.CenterVertically) {
        StatusDot(color)
        Spacer(Modifier.width(8.dp))
        Text(text, style = MaterialTheme.typography.bodyMedium)
    }
}
