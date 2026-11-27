using System.Text.Json.Nodes;
using DCSNavLink.Core.Storage;
using Xunit;

namespace DCSNavLink.Tests;

public class NavFileStoreTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "nl-files-" + Guid.NewGuid().ToString("N")[..8], "OneDrive", "DCS plans");
    public void Dispose() { try { Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(_dir))!, true); } catch { } }

    static JsonObject Doc(string wpName = "ALPHA") => new()
    {
        ["format"] = "dcsnavlink-1",
        ["waypoints"] = new JsonArray(new JsonObject { ["id"] = "a1", ["name"] = wpName, ["lat"] = 41.6, ["lon"] = 41.6, ["elevM"] = 10 }),
        ["plans"] = new JsonArray(new JsonObject { ["id"] = "p1", ["name"] = "Strike", ["pointIds"] = new JsonArray("a1"), ["moduleId"] = "f16c" }),
    };

    [Theory]
    [InlineData("../../evil", "_.._evil")]
    [InlineData(@"..\..\Windows\system32\x", "_.._Windows_system32_x")]
    [InlineData("C:\\temp\\a", "C__temp_a")]
    [InlineData("CON", "_CON")]
    [InlineData("  .hidden.  ", "hidden")]
    [InlineData("Strike: Gori 21/06", "Strike_ Gori 21_06")]
    [InlineData("plan.dcsnav.json", "plan")]
    [InlineData("", "untitled")]
    public void Names_are_sanitised_and_cannot_escape_the_folder(string input, string expected)
    {
        Assert.Equal(expected, NavFileStore.SafeName(input));
        var store = new NavFileStore(_dir);
        store.Save(input, Doc(), overwrite: true);
        Assert.True(File.Exists(Path.Combine(_dir, expected + NavFileStore.Extension)));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(_dir)!, "*", SearchOption.AllDirectories)
            .Where(f => !f.StartsWith(_dir, StringComparison.OrdinalIgnoreCase))
            .DefaultIfEmpty("none"), "none");
    }

    [Fact]
    public void Save_never_overwrites_silently_and_round_trips()
    {
        var store = new NavFileStore(_dir);
        Assert.Equal(SaveResult.Saved, store.Save("Gori strike", Doc("ALPHA"), false));
        Assert.Equal(SaveResult.Exists, store.Save("Gori strike", Doc("BRAVO"), false));
        Assert.Equal("ALPHA", (string)store.Load("Gori strike")["waypoints"]![0]!["name"]!);
        Assert.Equal(SaveResult.Saved, store.Save("Gori strike", Doc("BRAVO"), true));
        Assert.Equal("BRAVO", (string)store.Load("Gori strike")["waypoints"]![0]!["name"]!);

        var list = store.List();
        Assert.Equal("Gori strike", list.Single().Name);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp")); // no temp leftovers for the sync client
    }

    [Fact]
    public void Rejects_foreign_or_empty_documents_and_lists_only_plan_files()
    {
        var store = new NavFileStore(_dir);
        Assert.Throws<InvalidDataException>(() => store.Save("x", new JsonObject { ["format"] = "other", ["plans"] = new JsonArray() }, true));
        Assert.Throws<InvalidDataException>(() => store.Save("x", new JsonObject { ["format"] = "dcsnavlink-1" }, true));
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "notes.txt"), "hi");
        File.WriteAllText(Path.Combine(_dir, "random.json"), "{}");
        File.WriteAllText(Path.Combine(_dir, "bad" + NavFileStore.Extension), "{\"format\":\"other\"}");
        Assert.Equal(new[] { "bad" }, store.List().Select(f => f.Name));
        Assert.Throws<InvalidDataException>(() => store.Load("bad"));
        Assert.Throws<FileNotFoundException>(() => store.Load("missing"));
    }

    [Fact]
    public void Writable_check_reports_problems()
    {
        Assert.Null(NavFileStore.CheckWritable(_dir));
        Assert.NotNull(NavFileStore.CheckWritable(@"Z:\does\not\exist\" + Guid.NewGuid()));
    }
}
