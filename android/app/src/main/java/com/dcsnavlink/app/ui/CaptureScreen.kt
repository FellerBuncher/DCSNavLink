package com.dcsnavlink.app.ui

import android.app.Activity
import android.view.WindowManager
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.dcsnavlink.app.geo.CoordFormat
import com.dcsnavlink.app.geo.Coords
import com.dcsnavlink.app.model.FlightPlan
import java.util.Locale

/**
 * F10 capture: while this screen is open the PC streams the DCS camera position (the centre of the F10 map)
 * and shows a crosshair in the middle of the DCS screen. Pan the F10 map until the crosshair is on the target,
 * then tap CAPTURE.
 */
@Composable
fun CaptureScreen(vm: AppViewModel) {
    val cam by vm.link.camera.collectAsStateWithLifecycle()
    val dcs by vm.link.dcs.collectAsStateWithLifecycle()
    val plans by vm.repo.plans.collectAsStateWithLifecycle()
    val fmt by vm.coordFormat.collectAsStateWithLifecycle()
    var name by remember { mutableStateOf("") }
    var crosshair by remember { mutableStateOf(vm.prefs.dcsCrosshair) }
    var targetPlanId by remember { mutableStateOf(vm.prefs.addCaptureToPlanId) }
    val activity = LocalContext.current as? Activity

    DisposableEffect(crosshair) {
        vm.setCapture(true)
        activity?.window?.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        onDispose {
            vm.setCapture(false)
            activity?.window?.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        }
    }

    val f10 = cam?.f10 == true
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp), horizontalAlignment = Alignment.CenterHorizontally) {
        val (bannerColor, banner) = when {
            !dcs.hookAlive && dcs.guiAlive -> Color(0xFF5A3A3A) to
                "DCS is running, but DCSNavLink's export script is not active, so no position can be read. " +
                "Run the latest DCSNavLink Setup on the PC and restart the mission (details in Saved Games\\DCS\\Logs\\dcs.log, search DCSNAVLINK)."
            !dcs.hookAlive -> Color(0xFF5A3A3A) to "Waiting for DCS… (start a mission)"
            cam == null -> Color(0xFF5A4A2A) to "No camera data yet"
            f10 -> Color(0xFF1E4D33) to "F10 map active — pan the map so the crosshair sits on the target, then CAPTURE"
            else -> Color(0xFF5A4A2A) to "Open the F10 map in DCS (capturing the current camera position otherwise)"
        }
        Text(banner, textAlign = TextAlign.Center, modifier = Modifier.fillMaxWidth().background(bannerColor, RoundedCornerShape(8.dp)).padding(12.dp))

        // big crosshair mirroring the one shown in DCS
        Box(Modifier.widthIn(max = 420.dp).fillMaxWidth().aspectRatio(1.6f).padding(vertical = 16.dp), contentAlignment = Alignment.Center) {
            val c = if (f10) MaterialTheme.colorScheme.primary else Color.Gray
            Canvas(Modifier.fillMaxSize()) {
                val cx = size.width / 2
                val cy = size.height / 2
                val r = size.minDimension * 0.28f
                drawCircle(c, r, Offset(cx, cy), style = Stroke(4f))
                val gap = r * 0.35f
                drawLine(c, Offset(cx - r * 1.6f, cy), Offset(cx - gap, cy), 4f)
                drawLine(c, Offset(cx + gap, cy), Offset(cx + r * 1.6f, cy), 4f)
                drawLine(c, Offset(cx, cy - r * 1.6f), Offset(cx, cy - gap), 4f)
                drawLine(c, Offset(cx, cy + gap), Offset(cx, cy + r * 1.6f), 4f)
                drawCircle(c, 4f, Offset(cx, cy))
            }
        }

        cam?.let { p ->
            Text(Coords.format(p.lat, p.lon, fmt), fontFamily = FontFamily.Monospace, fontSize = 26.sp, textAlign = TextAlign.Center)
            val other = listOf(CoordFormat.DDM3, CoordFormat.DMS, CoordFormat.MGRS).filter { it != fmt }
            other.forEach { Text(Coords.format(p.lat, p.lon, it), fontFamily = FontFamily.Monospace, color = MaterialTheme.colorScheme.onSurfaceVariant) }
            Text(String.format(Locale.US, "Elevation %.0f ft  /  %.0f m", Coords.feet(p.elevM), p.elevM), modifier = Modifier.padding(top = 4.dp))
        } ?: Text("—", fontSize = 26.sp)

        Row(Modifier.fillMaxWidth().padding(top = 16.dp), horizontalArrangement = Arrangement.spacedBy(12.dp), verticalAlignment = Alignment.Bottom) {
            OutlinedTextField(name, { name = it }, label = { Text("Name (optional)") }, singleLine = true, modifier = Modifier.weight(1f))
            Picker("Also add to plan", plans.firstOrNull { it.id == targetPlanId }, listOf<FlightPlan?>(null) + plans,
                { it?.name ?: "— none —" }, { targetPlanId = it?.id; vm.prefs.addCaptureToPlanId = it?.id })
        }
        Button(
            onClick = { if (vm.capture(name) != null) name = "" },
            enabled = cam != null,
            colors = ButtonDefaults.buttonColors(containerColor = MaterialTheme.colorScheme.primary),
            modifier = Modifier.fillMaxWidth().height(72.dp).padding(top = 12.dp),
        ) { Text("CAPTURE", fontSize = 22.sp) }

        Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(top = 12.dp)) {
            Switch(crosshair, { crosshair = it; vm.prefs.dcsCrosshair = it })
            Text("Show crosshair in DCS", modifier = Modifier.padding(start = 8.dp))
        }
    }
}
