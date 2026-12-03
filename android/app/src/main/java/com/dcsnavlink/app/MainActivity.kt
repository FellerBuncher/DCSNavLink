package com.dcsnavlink.app

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.viewModels
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Build
import androidx.compose.material.icons.filled.Create
import androidx.compose.material.icons.filled.Info
import androidx.compose.material.icons.filled.List
import androidx.compose.material.icons.filled.LocationOn
import androidx.compose.material.icons.filled.Place
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.NavigationRail
import androidx.compose.material3.NavigationRailItem
import androidx.compose.material3.Scaffold
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.dcsnavlink.app.ui.AppViewModel
import com.dcsnavlink.app.ui.CalcScreen
import com.dcsnavlink.app.ui.CalcWeb
import com.dcsnavlink.app.ui.CaptureScreen
import com.dcsnavlink.app.ui.ConnectScreen
import com.dcsnavlink.app.ui.KneeboardScreen
import com.dcsnavlink.app.ui.PlansScreen
import com.dcsnavlink.app.ui.SettingsScreen
import com.dcsnavlink.app.ui.Tab
import com.dcsnavlink.app.ui.WaypointsScreen

val Colors = darkColorScheme(
    primary = Color(0xFF3DDC84), onPrimary = Color(0xFF00210E),
    secondary = Color(0xFFFFC107), background = Color(0xFF101418), surface = Color(0xFF161B21),
    surfaceVariant = Color(0xFF222932), error = Color(0xFFFF6B6B),
)

class MainActivity : ComponentActivity() {
    private val vm: AppViewModel by viewModels()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        BuildConfigInfo.version = runCatching { packageManager.getPackageInfo(packageName, 0).versionName }.getOrNull() ?: "?"
        CrashReport.install(applicationContext)
        setContent { MaterialTheme(colorScheme = Colors) { App(vm) } }
    }
}

private data class Dest(val tab: Tab, val label: String, val icon: androidx.compose.ui.graphics.vector.ImageVector)

private val dests = listOf(
    Dest(Tab.Connect, "Link", Icons.Filled.Build),
    Dest(Tab.Capture, "Capture", Icons.Filled.LocationOn),
    Dest(Tab.Waypoints, "Waypoints", Icons.Filled.Place),
    Dest(Tab.Plans, "Flight plans", Icons.Filled.List),
    Dest(Tab.Kneeboard, "Kneeboard", Icons.Filled.Info),
    Dest(Tab.Calc, "Calc", Icons.Filled.Create),
    Dest(Tab.Settings, "Settings", Icons.Filled.Settings),
)

@Composable
fun App(vm: AppViewModel) {
    val tab by vm.tab.collectAsStateWithLifecycle()
    val snack = remember { SnackbarHostState() }
    LaunchedEffect(Unit) { vm.toast.collect { snack.showSnackbar(it) } }
    val wide = LocalConfiguration.current.screenWidthDp >= 720
    val context = LocalContext.current
    val calc = remember { lazy { CalcWeb(context) } } // created on first visit, kept afterwards

    Scaffold(
        snackbarHost = { SnackbarHost(snack) },
        bottomBar = {
            if (!wide) NavigationBar {
                dests.forEach { d ->
                    NavigationBarItem(selected = tab == d.tab, onClick = { vm.tab.value = d.tab },
                        icon = { Icon(d.icon, null) }, label = { Text(d.label) })
                }
            }
        },
    ) { pad ->
        Row(Modifier.fillMaxSize().padding(pad)) {
            if (wide) NavigationRail {
                dests.forEach { d ->
                    NavigationRailItem(selected = tab == d.tab, onClick = { vm.tab.value = d.tab },
                        icon = { Icon(d.icon, null) }, label = { Text(d.label) })
                }
            }
            Box(Modifier.weight(1f)) {
                Column(Modifier.fillMaxSize()) {
                    when (tab) {
                        Tab.Connect -> ConnectScreen(vm)
                        Tab.Capture -> CaptureScreen(vm)
                        Tab.Waypoints -> WaypointsScreen(vm)
                        Tab.Plans -> PlansScreen(vm, wide)
                        Tab.Kneeboard -> KneeboardScreen(vm)
                        Tab.Calc -> CalcScreen(vm, calc.value)
                        Tab.Settings -> SettingsScreen(vm)
                    }
                }
            }
        }
    }
}
