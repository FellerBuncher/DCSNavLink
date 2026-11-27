package com.dcsnavlink.app

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color as AColor
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.foundation.pager.rememberPagerState
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.unit.dp
import com.dcsnavlink.app.geo.CoordFormat
import com.dcsnavlink.app.model.KbManifest
import com.dcsnavlink.app.model.KbPage
import com.dcsnavlink.app.ui.PcPage
import kotlinx.coroutines.launch
import org.json.JSONObject
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import java.io.File
import java.nio.file.Files

/**
 * Renders every kneeboard page and swipes through them like the Kneeboard tab does, using manifests produced by
 * the real PC code (written by pc/DCSNavLink.Tests KneeboardFixtureTests into src/test/resources).
 */
@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [34], qualifiers = "w1280dp-h800dp")
class KneeboardUiTest {
    @get:Rule val compose = createComposeRule()

    private fun manifest(name: String): KbManifest =
        KbManifest.fromJson(JSONObject(javaClass.classLoader!!.getResource(name)!!.readText()))

    /** A real, large PNG (kneeboard scans are often several thousand pixels). */
    private val imageDir = Files.createTempDirectory("kbimg").toFile()
    private fun pngFor(hash: String): File {
        val f = File(imageDir, hash)
        if (!f.exists()) {
            val bmp = Bitmap.createBitmap(2480, 3508, Bitmap.Config.ARGB_8888) // A4 at 300 dpi
            Canvas(bmp).drawColor(AColor.WHITE)
            f.outputStream().use { bmp.compress(Bitmap.CompressFormat.PNG, 100, it) }
        }
        return f
    }

    private fun swipeThrough(m: KbManifest, fmt: CoordFormat) {
        val pages = m.pages
        assertTrue(pages.size >= 3)
        var go: (Int) -> Unit = {}
        compose.setContent {
            MaterialTheme {
                val pager = rememberPagerState { pages.size }
                val scope = rememberCoroutineScope()
                go = { i -> scope.launch { pager.scrollToPage(i) } }
                HorizontalPager(pager, Modifier.size(1200.dp, 760.dp)) { i ->
                    PcPage(pages[i], ::pngFor, 0, false, fmt, Color.White)
                }
            }
        }
        for (i in pages.indices) {
            compose.runOnIdle { go(i) }
            compose.waitForIdle()
            when (pages[i].kind) {
                "briefing" -> compose.onNodeWithText("Caucasus").assertExists()
                "route" -> compose.onNodeWithText("Route — Enfield").assertExists()
                "radios" -> compose.onNodeWithText("Radio 2").assertExists()
            }
        }
    }

    @Test fun single_player_kneeboard_every_tab() = swipeThrough(manifest("kb-single-player.json"), CoordFormat.DDM3)

    @Test fun server_kneeboard_without_positions_every_tab() = swipeThrough(manifest("kb-server-no-export.json"), CoordFormat.MGRS)

    @Test fun image_page_with_a_large_scan() {
        val page = KbPage("img-1", "image", "Viper card", "Kneeboard", null, "abc123", "image/png", 1)
        compose.setContent { MaterialTheme { PcPage(page, ::pngFor, 0, false, CoordFormat.DDM3, Color.White) } }
        compose.waitForIdle()
        compose.onNodeWithText("Loading", substring = true).assertDoesNotExist()
    }
}
