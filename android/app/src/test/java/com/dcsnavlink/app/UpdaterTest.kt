package com.dcsnavlink.app

import com.dcsnavlink.app.update.Updater
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class UpdaterTest {
    @Test fun comparesVersions() {
        assertTrue(Updater.isNewer("v0.3.0", "0.2.0"))
        assertTrue(Updater.isNewer("v0.10.0", "0.9.0"))
        assertFalse(Updater.isNewer("v0.2.0", "0.2.0"))
        assertFalse(Updater.isNewer("v0.1.9", "0.2.0"))
        assertFalse(Updater.isNewer("nightly", "0.2.0"))
    }

    @Test fun findsTheListedChecksum() {
        val hash = "a".repeat(64)
        assertEquals(hash, Updater.checksumFor("$hash  DCSNavLink.apk\r\n", "DCSNavLink.apk"))
        assertNull(Updater.checksumFor("$hash  other.apk\n", "DCSNavLink.apk"))
    }
}
