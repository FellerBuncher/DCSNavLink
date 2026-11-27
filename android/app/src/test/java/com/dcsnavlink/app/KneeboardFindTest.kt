package com.dcsnavlink.app

import android.app.Application
import androidx.compose.material3.MaterialTheme
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollTo
import androidx.compose.ui.test.performTextInput
import androidx.test.core.app.ApplicationProvider
import com.dcsnavlink.app.model.FlightPlan
import com.dcsnavlink.app.model.KbManifest
import com.dcsnavlink.app.model.KneeboardIndex
import com.dcsnavlink.app.model.Waypoint
import com.dcsnavlink.app.ui.AppViewModel
import com.dcsnavlink.app.ui.KneeboardScreen
import com.dcsnavlink.app.ui.PlansScreen
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

/** Kneeboard bookmarks + search, and the plan editor on a portrait Galaxy Tab A8 (800 x 1280 dp). */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34], qualifiers = "w800dp-h1280dp-port")
class KneeboardFindTest {
    @get:Rule val compose = createComposeRule()

    private fun fixture(name: String) = JSONObject(javaClass.classLoader!!.getResource(name)!!.readText())

    @Test fun search_finds_frequencies_waypoints_and_notes() {
        val m = KbManifest.fromJson(fixture("kb-single-player.json"))
        val pages = m.pages.map(KneeboardIndex::forPcPage) +
            KneeboardIndex.forPlan("p1", "Plan: Strike", listOf(Waypoint("a", "BRIDGE", 41.0, 41.0, 0.0, note = "SA-8 north bank")), 51)
        assertEquals("radios", KneeboardIndex.search(pages, "265.5").single().page.key)
        assertEquals("route", KneeboardIndex.search(pages, "push").first().page.key)
        assertEquals("plan-p1", KneeboardIndex.search(pages, "sa-8 north").single().page.key)
        assertTrue(KneeboardIndex.search(pages, "nothing-like-this").isEmpty())
        // bookmarks are keyed by stable ids: still valid after a re-sync of the same kneeboard
        val again = KbManifest.fromJson(fixture("kb-single-player.json")).pages.map(KneeboardIndex::forPcPage)
        assertEquals(listOf("radios"), KneeboardIndex.bookmarked(again, setOf("radios", "gone")).map { it.second.key })
    }

    @Test fun bookmark_and_search_on_the_kneeboard_screen() {
        val vm = AppViewModel(ApplicationProvider.getApplicationContext<Application>())
        vm.prefs.kneeboardBookmarks = emptySet()
        vm.kneeboard.save(fixture("kb-single-player.json"))
        compose.setContent { MaterialTheme { KneeboardScreen(vm) } }
        compose.onNodeWithContentDescription("Bookmark this page").performClick() // first page = briefing
        compose.onNodeWithText("★ Briefing").assertExists()
        assertEquals(setOf("briefing"), vm.prefs.kneeboardBookmarks)
        compose.onNodeWithContentDescription("Search the kneeboard").performClick()
        compose.onNodeWithText("Search: waypoint, frequency, callsign, image name…").performTextInput("127.5")
        compose.onAllNodesWithText("Radio presets")[0].assertExists()
        compose.onAllNodesWithText("Radio presets").fetchSemanticsNodes().size.let { assertTrue(it >= 2) } // tab + search hit
        compose.onAllNodesWithText("Radio presets")[1].performClick()
        compose.waitForIdle()
        compose.onNodeWithText("Radio 2").assertExists()
    }

    @Test fun plan_editor_shows_all_controls_on_a_portrait_tab_a8() {
        val vm = AppViewModel(ApplicationProvider.getApplicationContext<Application>())
        vm.repo.plans.value.forEach { vm.repo.deletePlan(it.id) }
        vm.repo.upsertWaypoint(Waypoint("a", "tst1", 42.0, 42.0, 100.0))
        vm.repo.upsertPlan(FlightPlan("p", "Plan 1", listOf("a")))
        compose.setContent { MaterialTheme { PlansScreen(vm, wide = true) } }
        compose.onNodeWithContentDescription("Edit Plan 1").performClick()
        for (label in listOf("Enter into aircraft", "Add waypoints", "Elevations from DCS", "Delete plan")) {
            compose.onNodeWithText(label).performScrollTo().assertIsDisplayed()
        }
    }
}
