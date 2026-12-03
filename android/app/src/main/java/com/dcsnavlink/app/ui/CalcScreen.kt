package com.dcsnavlink.app.ui

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Color
import android.view.ViewGroup
import android.webkit.WebResourceRequest
import android.webkit.WebView
import android.webkit.WebViewClient
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.viewinterop.AndroidView
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.dcsnavlink.app.model.KbManifest
import org.json.JSONObject

private const val CALC_URL = "file:///android_asset/calc/index.html"

/** The flight calculator page (assets/calc). Held above the tabs so typed values survive switching tabs. */
@SuppressLint("SetJavaScriptEnabled")
class CalcWeb(context: Context) {
    val ready = mutableStateOf(false)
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
}

/** What the calculator takes over from DCS: the aircraft flown and the mission's ground wind and QNH. */
fun calcInfo(dcsType: String?, kneeboard: KbManifest?): JSONObject {
    val info = JSONObject()
    if (dcsType != null) info.put("type", dcsType)
    val weather = kneeboard?.pages?.firstOrNull { it.kind == "briefing" }?.data?.optJSONObject("weather")
    weather?.optJSONArray("winds")?.optJSONObject(0)?.let { info.put("wind", it) }
    if (weather?.has("qnhHpa") == true) info.put("qnhHpa", weather.getDouble("qnhHpa"))
    return info
}

@Composable
fun CalcScreen(vm: AppViewModel, web: CalcWeb) {
    val dcs by vm.link.dcs.collectAsStateWithLifecycle()
    val kneeboard by vm.kneeboard.manifest.collectAsStateWithLifecycle()
    val info = calcInfo(dcs.dcsType.takeIf { dcs.inMission }, kneeboard).toString()
    val ready by web.ready
    LaunchedEffect(web, ready, info) { if (ready) web.view.evaluateJavascript("window.navlink($info)", null) }
    AndroidView(
        modifier = Modifier.fillMaxSize(),
        factory = { web.view.also { (it.parent as? ViewGroup)?.removeView(it) } },
    )
}
