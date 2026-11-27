package com.dcsnavlink.app

import android.app.Application
import androidx.compose.material3.MaterialTheme
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performTextReplacement
import androidx.test.core.app.ApplicationProvider
import com.dcsnavlink.app.model.FlightPlan
import com.dcsnavlink.app.model.Waypoint
import com.dcsnavlink.app.ui.AppViewModel
import com.dcsnavlink.app.ui.PlansScreen
import com.dcsnavlink.app.ui.WaypointsScreen
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

/** The edit / delete buttons on the Waypoints and Flight plans screens, clicked like a user would. */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34], qualifiers = "w1280dp-h800dp")
class EditDeleteUiTest {
    @get:Rule val compose = createComposeRule()

    private fun vm(): AppViewModel {
        val vm = AppViewModel(ApplicationProvider.getApplicationContext<Application>())
        vm.repo.waypoints.value.forEach { vm.repo.deleteWaypoint(it.id) }
        vm.repo.plans.value.forEach { vm.repo.deletePlan(it.id) }
        vm.repo.upsertWaypoint(Waypoint("a", "ALPHA", 41.0, 41.0, 10.0))
        vm.repo.upsertWaypoint(Waypoint("b", "BRAVO", 42.0, 42.0, 20.0))
        vm.repo.upsertPlan(FlightPlan("p", "Strike", listOf("a", "b")))
        return vm
    }

    @Test fun delete_a_waypoint_from_its_row_also_removes_it_from_plans() {
        val vm = vm()
        compose.setContent { MaterialTheme { WaypointsScreen(vm) } }
        compose.onNodeWithContentDescription("Delete ALPHA").performClick()
        compose.onNodeWithText("It is also removed from 1 flight plan(s): Strike.").assertExists()
        compose.onNodeWithText("Delete").performClick()
        compose.waitForIdle()
        assertEquals(listOf("BRAVO"), vm.repo.waypoints.value.map { it.name })
        assertEquals(listOf("b"), vm.repo.plans.value.single().pointIds)
    }

    @Test fun edit_a_waypoint_from_its_row() {
        val vm = vm()
        compose.setContent { MaterialTheme { WaypointsScreen(vm) } }
        compose.onNodeWithContentDescription("Edit BRAVO").performClick()
        compose.onNodeWithText("Edit waypoint").assertExists()
        compose.onNodeWithText("Name").performTextReplacement("BRAVO-2") // the dialog's Name field
        compose.onNodeWithText("Save").performClick()
        compose.waitForIdle()
        assertTrue(vm.repo.waypoints.value.any { it.name == "BRAVO-2" })
    }

    @Test fun edit_and_delete_flight_plans() {
        val vm = vm()
        compose.setContent { MaterialTheme { PlansScreen(vm, wide = true) } }
        // edit: opens the editor, where a plan's waypoint can be edited too
        compose.onNodeWithContentDescription("Edit Strike").performClick()
        compose.onNodeWithContentDescription("Edit ALPHA").performClick()
        compose.onNodeWithText("Edit waypoint").assertExists()
        compose.onNodeWithText("Cancel").performClick()
        // delete from the list, with confirmation; waypoints stay
        compose.onNodeWithContentDescription("Delete Strike").performClick()
        compose.onNodeWithText("Delete flight plan 'Strike'?").assertExists()
        compose.onAllNodesWithText("Delete")[0].performClick()
        compose.waitForIdle()
        assertTrue(vm.repo.plans.value.isEmpty())
        assertEquals(2, vm.repo.waypoints.value.size)
    }
}
