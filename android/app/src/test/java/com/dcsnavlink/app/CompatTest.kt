package com.dcsnavlink.app

import com.dcsnavlink.app.geo.Coords
import com.dcsnavlink.app.model.validate
import com.dcsnavlink.app.net.SecureChannel
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import java.nio.ByteBuffer
import javax.crypto.Cipher
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.SecretKeySpec

/** Vectors produced by the C# side (DCSNavLink.Core SecureChannel) — proves the two implementations interoperate. */
class CompatTest {
    private fun b(start: Int) = ByteArray(16) { (start + it).toByte() }
    private fun hex(a: ByteArray) = a.joinToString("") { "%02X".format(it) }

    @Test
    fun handshake_matches_csharp() {
        val k = SecureChannel.deriveKey("correct horse", b(0))
        assertEquals("2D0C770399689BA6BACBE7A11014F5A2F5D5925FCABEE9324C8B49E639F2C46C", hex(k))
        assertEquals("7FB97C3DEFC8811E5A675880CCCE4DD284591A41F8DD9D3DAEC04C552D49BBFF", hex(SecureChannel.mac(k, "C", b(16), b(32))))
        val c2s = SecureChannel.mac(k, "c2s", b(16), b(32))
        assertEquals("DD12C5651986449AF48BF00A69D10CDBB0E51C0F50AA798FF761AC75082596DD", hex(c2s))
        // frame #1 (counter = 1) as encrypted by C# AesGcm with nonce 00000000|uint64 BE counter
        val c = Cipher.getInstance("AES/GCM/NoPadding")
        c.init(Cipher.ENCRYPT_MODE, SecretKeySpec(c2s, "AES"), GCMParameterSpec(128, ByteBuffer.allocate(12).putInt(0).putLong(1).array()))
        assertEquals("3532F3445DE4F1C42D70EA3851BCECBFDFFC6ED294C78D0CDA2C4586", hex(c.doFinal("""{"t":"ping"}""".toByteArray())))
    }

    @Test
    fun mgrs_matches_csharp() {
        assertEquals("31N AA 66021 00000", Coords.mgrs(0.0, 0.0))
        assertEquals("31N EA 00000 00000", Coords.mgrs(0.0, 3.0))
    }

    @Test
    fun parses_common_coordinate_inputs() {
        assertEquals(41.20575, Coords.parseAngle("N41 12.345", true)!!, 1e-9)
        assertEquals(-41.20575, Coords.parseAngle("41°12.345'S", true)!!, 1e-9)
        assertEquals(41.785, Coords.parseAngle("41.785", false)!!, 1e-9)
        assertEquals(-41.0 - 12.0 / 60 - 20.7 / 3600, Coords.parseAngle("W041 12 20.7", false)!!, 1e-9)
        assertNull(Coords.parseAngle("N41 75.0", true))
        assertNull(Coords.parseAngle("N95", true))
    }

    @Test
    fun validates_route_limits_and_bounds_from_pc_json() {
        // shape exactly as the PC serialises ModuleInfo (System.Text.Json web defaults)
        val f14 = com.dcsnavlink.app.model.ModuleInfo.fromJson(org.json.JSONObject(
            """{"id":"f14","name":"F-14","types":[],"maxPoints":3,"supportsStartIndex":true,"minIndex":1,"maxIndex":3,
               "defaultStartIndex":1,"routes":["WP","FP"],"routeMaxPoints":{"WP":3,"FP":1},"pointBounds":null,
               "namedPlans":false,"pointNameMaxLength":0,"seats":[],"preconditions":[],"coordinateFormat":"DMS"}"""))
        val viggen = com.dcsnavlink.app.model.ModuleInfo.fromJson(org.json.JSONObject(
            """{"id":"ajs37","name":"AJS-37","types":[],"maxPoints":9,"supportsStartIndex":true,"minIndex":1,"maxIndex":9,
               "defaultStartIndex":1,"routes":["B","BX"],"routeMaxPoints":{},
               "pointBounds":{"minLat":0,"maxLat":90,"minLon":0,"maxLon":100,"reason":"N / 0-99E only"},
               "namedPlans":false,"pointNameMaxLength":0,"seats":[],"preconditions":[],"coordinateFormat":"DMS"}"""))
        val two = listOf(
            com.dcsnavlink.app.model.Waypoint(name = "A", lat = 42.0, lon = 42.0, elevM = 0.0),
            com.dcsnavlink.app.model.Waypoint(name = "B", lat = -33.0, lon = -70.0, elevM = 0.0),
        )
        val fp = com.dcsnavlink.app.model.FlightPlan(name = "p", route = "FP")
        org.junit.Assert.assertTrue(fp.validate(f14, two).any { it.startsWith("Route FP holds 1 point") })
        org.junit.Assert.assertTrue(fp.copy(route = null).validate(f14, two).isEmpty()) // default WP holds 3
        val issues = com.dcsnavlink.app.model.FlightPlan(name = "v").validate(viggen, two)
        assertEquals(listOf("'B' cannot be entered: N / 0-99E only"), issues)
    }

    @Test
    fun leg_course_and_distance() {
        // 1° of latitude due north = 60 NM (mean-radius sphere: 60.04)
        assertEquals(0.0, Coords.courseDeg(41.0, 41.0, 42.0, 41.0), 1e-9)
        assertEquals(60.04, Coords.distanceNm(41.0, 41.0, 42.0, 41.0), 0.01)
        assertEquals(90.0, Coords.courseDeg(0.0, 0.0, 0.0, 1.0), 1e-9)
        assertEquals(270.0, Coords.courseDeg(0.0, 1.0, 0.0, 0.0), 1e-9)
    }

    @Test
    fun ddm_carries_rounding() {
        assertEquals("N 42°00.000'", Coords.ddm(41.9999999, true, 3))
    }
}
