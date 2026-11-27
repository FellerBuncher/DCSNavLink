package com.dcsnavlink.app.geo

import java.util.Locale
import kotlin.math.abs
import kotlin.math.atan2
import kotlin.math.cos
import kotlin.math.cosh
import kotlin.math.floor
import kotlin.math.ln
import kotlin.math.pow
import kotlin.math.roundToLong
import kotlin.math.sin
import kotlin.math.sinh
import kotlin.math.sqrt

enum class CoordFormat(val label: String) {
    DDM3("DD°MM.mmm'"), DDM4("DD°MM.mmmm'"), DMS("DD°MM'SS\""), DMS2("DD°MM'SS.ss\""), DEC("Decimal°"), MGRS("MGRS")
}

/** Formatting and parsing of coordinates. Rounding carries correctly (59.9999' never shows as 60'). */
object Coords {
    fun hem(v: Double, lat: Boolean) = if (lat) (if (v >= 0) 'N' else 'S') else (if (v >= 0) 'E' else 'W')

    fun ddm(v: Double, lat: Boolean, dec: Int): String {
        val scale = 10.0.pow(dec)
        val units = (abs(v) * 60 * scale).roundToLong()
        val perDeg = (60 * scale).toLong()
        val deg = units / perDeg
        val minUnits = units % perDeg
        val minWhole = minUnits / scale.toLong()
        val frac = (minUnits % scale.toLong()).toString().padStart(dec, '0')
        return "${hem(v, lat)} ${deg.toString().padStart(if (lat) 2 else 3, '0')}°${minWhole.toString().padStart(2, '0')}.$frac'"
    }

    fun dms(v: Double, lat: Boolean, dec: Int): String {
        val scale = 10.0.pow(dec)
        val units = (abs(v) * 3600 * scale).roundToLong()
        val perDeg = (3600 * scale).toLong()
        val perMin = (60 * scale).toLong()
        val deg = units / perDeg
        var rem = units % perDeg
        val min = rem / perMin
        rem %= perMin
        val sec = rem / scale.toLong()
        val frac = if (dec > 0) "." + (rem % scale.toLong()).toString().padStart(dec, '0') else ""
        return "${hem(v, lat)} ${deg.toString().padStart(if (lat) 2 else 3, '0')}°${min.toString().padStart(2, '0')}'${sec.toString().padStart(2, '0')}$frac\""
    }

    fun format(lat: Double, lon: Double, f: CoordFormat): String = when (f) {
        CoordFormat.DDM3 -> ddm(lat, true, 3) + "  " + ddm(lon, false, 3)
        CoordFormat.DDM4 -> ddm(lat, true, 4) + "  " + ddm(lon, false, 4)
        CoordFormat.DMS -> dms(lat, true, 0) + "  " + dms(lon, false, 0)
        CoordFormat.DMS2 -> dms(lat, true, 2) + "  " + dms(lon, false, 2)
        CoordFormat.DEC -> String.format(Locale.US, "%.6f  %.6f", lat, lon)
        CoordFormat.MGRS -> runCatching { mgrs(lat, lon) }.getOrDefault("out of MGRS range")
    }

    fun feet(m: Double) = m * 3.28083989501312

    /** Initial great-circle course, degrees true (0..359). */
    fun courseDeg(lat1: Double, lon1: Double, lat2: Double, lon2: Double): Double {
        val p1 = Math.toRadians(lat1)
        val p2 = Math.toRadians(lat2)
        val dl = Math.toRadians(lon2 - lon1)
        val y = sin(dl) * cos(p2)
        val x = cos(p1) * sin(p2) - sin(p1) * cos(p2) * cos(dl)
        return (Math.toDegrees(atan2(y, x)) + 360) % 360
    }

    /** Great-circle distance in nautical miles (haversine, mean earth radius). */
    fun distanceNm(lat1: Double, lon1: Double, lat2: Double, lon2: Double): Double {
        val p1 = Math.toRadians(lat1)
        val p2 = Math.toRadians(lat2)
        val dp = p2 - p1
        val dl = Math.toRadians(lon2 - lon1)
        val a = sin(dp / 2).pow(2) + cos(p1) * cos(p2) * sin(dl / 2).pow(2)
        return 2 * 6371008.8 * kotlin.math.asin(sqrt(a)) / 1852.0
    }

    /**
     * Parses one latitude or longitude. Accepts decimal ("41.2058", "-41.2"), DDM ("N41 12.345", "41°12.345'N"),
     * DMS ("N 41 12 20.7", "41°12'20.7\"N"). Returns null when it cannot be understood or is out of range.
     */
    fun parseAngle(input: String, lat: Boolean): Double? {
        var s = input.trim().uppercase(Locale.US)
        if (s.isEmpty()) return null
        var sign = 1.0
        val hemChars = if (lat) "NS" else "EW"
        val neg = if (lat) 'S' else 'W'
        val first = s.first()
        val last = s.last()
        when {
            first in hemChars -> { if (first == neg) sign = -1.0; s = s.drop(1) }
            last in hemChars -> { if (last == neg) sign = -1.0; s = s.dropLast(1) }
        }
        if (s.trim().startsWith("-")) { sign = -sign; s = s.trim().drop(1) }
        val nums = Regex("""\d+(?:[.,]\d+)?""").findAll(s).map { it.value.replace(',', '.').toDouble() }.toList()
        val v = when (nums.size) {
            1 -> nums[0]
            2 -> nums[0] + nums[1] / 60.0
            3 -> nums[0] + nums[1] / 60.0 + nums[2] / 3600.0
            else -> return null
        }
        if (nums.size >= 2 && (nums[1] >= 60.0 || (nums.size == 3 && nums[2] >= 60.0))) return null
        val r = sign * v
        val max = if (lat) 90.0 else 180.0
        return if (abs(r) <= max) r else null
    }

    // ---- MGRS (WGS-84, Krüger series; same algorithm as the PC side) ----
    private const val A = 6378137.0
    private const val F = 1 / 298.257223563
    private const val K0 = 0.9996
    private const val BANDS = "CDEFGHJKLMNPQRSTUVWX"
    private const val COLS = "ABCDEFGHJKLMNPQRSTUVWXYZ"
    private const val ROWS = "ABCDEFGHJKLMNPQRSTUV"

    fun mgrs(lat: Double, lon: Double, digits: Int = 5): String {
        require(lat in -80.0..84.0)
        var zone = floor((lon + 180) / 6).toInt() + 1
        if (zone > 60) zone = 60
        if (lat >= 56 && lat < 64 && lon >= 3 && lon < 12) zone = 32
        if (lat >= 72 && lat < 84) {
            zone = when {
                lon >= 0 && lon < 9 -> 31; lon >= 9 && lon < 21 -> 33; lon >= 21 && lon < 33 -> 35; lon >= 33 && lon < 42 -> 37
                else -> zone
            }
        }
        val n = F / (2 - F)
        val a = A / (1 + n) * (1 + n * n / 4 + n.pow(4) / 64)
        val alpha = doubleArrayOf(0.0, n / 2 - 2 * n * n / 3 + 5 * n.pow(3) / 16, 13 * n * n / 48 - 3 * n.pow(3) / 5, 61 * n.pow(3) / 240)
        val phi = Math.toRadians(lat)
        val lambda = Math.toRadians(lon) - Math.toRadians(((zone - 1) * 6 - 180 + 3).toDouble())
        val e = sqrt(F * (2 - F))
        val t = sinh(atanh(sin(phi)) - e * atanh(e * sin(phi)))
        val xiP = atan2(t, cos(lambda))
        val etaP = atanh(sin(lambda) / sqrt(1 + t * t))
        var xi = xiP
        var eta = etaP
        for (j in 1..3) {
            xi += alpha[j] * sin(2 * j * xiP) * cosh(2 * j * etaP)
            eta += alpha[j] * cos(2 * j * xiP) * sinh(2 * j * etaP)
        }
        val east = 500000 + K0 * a * eta
        var north = K0 * a * xi
        if (lat < 0) north += 10000000
        val band = BANDS[minOf(floor((lat + 80) / 8).toInt(), 19)]
        val set = (zone - 1) % 6
        val col = COLS[((set % 3) * 8 + floor(east / 100000).toInt() - 1) % 24]
        val row = ROWS[(floor(north / 100000).toInt() % 20 + (if (set % 2 == 1) 5 else 0)) % 20]
        val div = 10.0.pow(5 - digits).toInt()
        val e5 = (floor(east % 100000).toInt() / div).toString().padStart(digits, '0')
        val n5 = (floor(north % 100000).toInt() / div).toString().padStart(digits, '0')
        return "${zone.toString().padStart(2, '0')}$band $col$row $e5 $n5"
    }

    private fun atanh(x: Double) = 0.5 * ln((1 + x) / (1 - x))
}
