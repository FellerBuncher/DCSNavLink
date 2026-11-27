package com.dcsnavlink.app.model

import org.json.JSONArray
import org.json.JSONObject
import java.util.Locale

/** What the kneeboard needs to bookmark and search a page. */
data class IndexedPage(
    /** Stable across re-syncs: "briefing", "route", "radios", "img-<content hash>", "plan-<plan id>". */
    val key: String,
    val title: String,
    /** Everything searchable on the page (title, source, all text and numbers of structured pages). */
    val text: String,
)

data class SearchHit(val index: Int, val page: IndexedPage, val snippet: String)

/** Search and bookmark helpers for the Kneeboard tab (pure Kotlin, unit-tested). */
object KneeboardIndex {
    fun forPcPage(p: KbPage): IndexedPage =
        IndexedPage(p.id, p.title, listOf(p.title, p.source, p.data?.let(::flatten) ?: "").joinToString(" "))

    fun forPlan(planId: String, title: String, points: List<Waypoint>, startIndex: Int): IndexedPage =
        IndexedPage("plan-$planId", title,
            title + " " + points.mapIndexed { i, w -> "#${startIndex + i} ${w.name} ${w.note}" }.joinToString(" "))

    /** All string and number values of a JSON tree, space separated. */
    fun flatten(o: Any?): String = when (o) {
        is JSONObject -> o.keys().asSequence().joinToString(" ") { flatten(o.opt(it)) }
        is JSONArray -> (0 until o.length()).joinToString(" ") { flatten(o.opt(it)) }
        null, JSONObject.NULL -> ""
        is Boolean -> ""
        else -> o.toString()
    }.trim()

    /** Every word of the query must occur (case-insensitive); title matches rank first. */
    fun search(pages: List<IndexedPage>, query: String): List<SearchHit> {
        val words = query.lowercase(Locale.ROOT).split(Regex("\\s+")).filter { it.isNotBlank() }
        if (words.isEmpty()) return emptyList()
        return pages.mapIndexedNotNull { i, p ->
            val hay = p.text.lowercase(Locale.ROOT)
            if (words.all { it in hay }) SearchHit(i, p, snippet(p.text, words.first())) else null
        }.sortedByDescending { h -> words.count { it in h.page.title.lowercase(Locale.ROOT) } }
    }

    private fun snippet(text: String, word: String): String {
        val clean = text.replace(Regex("\\s+"), " ")
        val at = clean.lowercase(Locale.ROOT).indexOf(word)
        if (at < 0) return clean.take(80)
        val from = (at - 35).coerceAtLeast(0)
        val to = (at + word.length + 45).coerceAtMost(clean.length)
        return (if (from > 0) "…" else "") + clean.substring(from, to) + (if (to < clean.length) "…" else "")
    }

    /** Bookmarked pages present in this kneeboard, in page order. */
    fun bookmarked(pages: List<IndexedPage>, bookmarks: Set<String>): List<Pair<Int, IndexedPage>> =
        pages.withIndex().filter { it.value.key in bookmarks }.map { it.index to it.value }
}
