package com.dcsnavlink.app

import com.dcsnavlink.app.model.FlightPlan
import com.dcsnavlink.app.model.Repository
import com.dcsnavlink.app.model.Waypoint
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.nio.file.Files

/** Save-to-PC documents and importing them back (possibly on another tablet, for another aircraft). */
class RepositoryTest {
    private fun repo() = Repository(Files.createTempDirectory("nl").toFile())

    private fun seeded(): Repository {
        val r = repo()
        listOf(Waypoint("a", "ALPHA", 41.0, 41.0, 10.0), Waypoint("b", "BRAVO", 42.0, 42.0, 20.0), Waypoint("c", "LOOSE", 43.0, 43.0, 0.0))
            .forEach(r::upsertWaypoint)
        r.upsertPlan(FlightPlan("p", "Viper strike", listOf("a", "b"), moduleId = "f16c", startIndex = 5, route = null, seat = null))
        r.upsertPlan(FlightPlan("q", "Other", listOf("c")))
        return r
    }

    @Test
    fun selection_contains_plans_and_the_waypoints_they_use() {
        val doc = seeded().exportSelection(setOf("p"), emptySet())
        assertEquals("dcsnavlink-1", doc.getString("format"))
        assertEquals(1, doc.getJSONArray("plans").length())
        val names = (0 until doc.getJSONArray("waypoints").length()).map { doc.getJSONArray("waypoints").getJSONObject(it).getString("name") }.toSet()
        assertEquals(setOf("ALPHA", "BRAVO"), names)
    }

    @Test
    fun import_for_any_aircraft_clears_module_specific_fields() {
        val doc = seeded().exportSelection(setOf("p"), emptySet())
        val other = repo() // another tablet
        val s = other.importDocument(doc, asCopies = false, anyAircraft = true)
        assertEquals(2, s.waypoints)
        assertEquals(listOf("f16c"), s.aircraftIds) // summary still says what it was made for
        val p = other.plans.value.single()
        assertNull(p.moduleId); assertNull(p.startIndex); assertNull(p.route); assertNull(p.seat)
        assertEquals(listOf("ALPHA", "BRAVO"), other.resolve(p).map { it.name })
    }

    @Test
    fun import_keeping_aircraft_and_updating_same_items() {
        val src = seeded()
        val doc = src.exportSelection(setOf("p"), emptySet())
        val dst = seeded()
        dst.upsertWaypoint(Waypoint("a", "ALPHA-OLD", 0.0, 0.0, 0.0))
        dst.importDocument(doc, asCopies = false, anyAircraft = false)
        assertEquals("ALPHA", dst.waypoints.value.first { it.id == "a" }.name) // updated, not duplicated
        assertEquals(3, dst.waypoints.value.size)
        assertEquals("f16c", dst.plans.value.first { it.id == "p" }.moduleId)
        assertEquals(5, dst.plans.value.first { it.id == "p" }.startIndex)
    }

    @Test
    fun import_as_copies_never_replaces_and_remaps_ids() {
        val r = seeded()
        val doc = r.exportSelection(setOf("p"), emptySet())
        r.importDocument(doc, asCopies = true, anyAircraft = true)
        assertEquals(5, r.waypoints.value.size)
        assertEquals(3, r.plans.value.size)
        val copy = r.plans.value.last()
        assertNotEquals("p", copy.id)
        assertTrue(copy.pointIds.none { it == "a" || it == "b" })
        assertEquals(listOf("ALPHA", "BRAVO"), r.resolve(copy).map { it.name })
        assertEquals("f16c", r.plans.value.first { it.id == "p" }.moduleId) // original untouched
    }
}
