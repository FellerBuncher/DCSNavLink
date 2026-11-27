using System.Text;
using DCSNavLink.Core.Install;
using Xunit;

namespace DCSNavLink.Tests;

/// <summary>Export.lua must be edited, never overwritten: existing bytes untouched on install, restored exactly on uninstall.</summary>
public class ExportLuaTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "nl-export-" + Guid.NewGuid().ToString("N")[..8]);
    string Export => Path.Combine(_dir, "Scripts", "Export.lua");

    public ExportLuaTests() => Directory.CreateDirectory(Path.Combine(_dir, "Scripts"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    const string Existing =
        "local lfs=require('lfs'); dofile(lfs.writedir()..[[Scripts\\DCS-SRS\\Scripts\\DCS-SRS-AutoConnectGameGUI.lua]])\r\n" +
        "dofile(lfs.writedir()..[[Scripts\\TacviewGameExport.lua]])"; // no trailing newline on purpose

    /// <summary>The user's real Export.lua (2026-11-18) after the previous version had appended its single line.</summary>
    const string UsersExport =
        "-- Stream Deck\r\ndofile(lfs.writedir()..[[Scripts\\DCS-ExportScript\\ExportScript.lua]])\r\n" +
        "-- Raygun\r\nlocal dcsRg=require('lfs');dofile(dcsRg.writedir()..[[Scripts\\DCS-raygun.lua]])\r\n\r\n" +
        "--MOZA FFB algorighm 1.0.0.3\r\ndofile(lfs.writedir() .. [[Scripts\\MOZA\\MOZA.lua]])\r\n\r\n" +
        "--TelemFFB algorighm\r\npackage.cpath = package.cpath .. \";\"..require('lfs').writedir()..\"\\\\Scripts\\\\?.dll\"\r\nrequire(\"telemffb\")\r\n\r\n" +
        "--Tacview\r\nlocal Tacviewlfs=require('lfs');dofile(Tacviewlfs.writedir()..'Scripts/TacviewGameExport.lua')\r\n";
    const string OldSingleLine =
        "local dcsNavLinkOk, dcsNavLinkErr = pcall(function() dofile(lfs.writedir()..[[Scripts\\DCSNavLink\\DCSNavLink.lua]]) end) if not dcsNavLinkOk then log.write(\"DCSNAVLINK\", log.ERROR, tostring(dcsNavLinkErr)) end\r\n";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Install_puts_our_lines_first_and_last_keeping_everything_else_and_uninstall_restores(bool bom)
    {
        var preamble = bom ? new byte[] { 0xEF, 0xBB, 0xBF } : Array.Empty<byte>();
        var original = preamble.Concat(Encoding.UTF8.GetBytes(Existing)).ToArray();
        File.WriteAllBytes(Export, original);

        Assert.True(ExportLua.AddTo(Export));
        var after = File.ReadAllBytes(Export);
        var expected = preamble.Concat(Encoding.UTF8.GetBytes(ExportLua.Expected(Existing + "\r\n"))).ToArray();
        Assert.Equal(expected, after);                                                // BOM kept, other lines untouched
        Assert.Equal(original, File.ReadAllBytes(Export + ".dcsnavlink.bak"));       // backup of the pre-edit file

        Assert.False(ExportLua.AddTo(Export));                                        // idempotent
        Assert.Equal(after, File.ReadAllBytes(Export));

        Assert.True(ExportLua.RemoveFrom(Export));
        // only difference to the original: the newline we had to add after the last foreign line
        Assert.Equal(original.Concat(Encoding.UTF8.GetBytes("\r\n")).ToArray(), File.ReadAllBytes(Export));
    }

    [Fact]
    public void Migrates_the_old_single_last_line_in_the_users_export_lua()
    {
        File.WriteAllText(Export, UsersExport + OldSingleLine, new UTF8Encoding(false));
        Assert.True(ExportLua.AddTo(Export));
        string text = File.ReadAllText(Export);
        Assert.Equal(ExportLua.Expected(UsersExport), text);
        Assert.Contains("added by the DCSNavLink installer", text);
        Assert.True(ExportLua.IsCurrent(text));
        ExportLua.RemoveFrom(Export);
        Assert.Equal(UsersExport, File.ReadAllText(Export));                          // exactly the user's own lines
        Assert.DoesNotContain("DCSNavLink", File.ReadAllText(Export));                 // no comments or code left behind
    }

    [Fact]
    public void Removes_only_our_lines_and_keeps_lf_files_lf()
    {
        File.WriteAllText(Export, ExportLua.TopLine + "\na()\nb()\n" + ExportLua.BottomLine + "\n");
        ExportLua.RemoveFrom(Export);
        Assert.Equal("a()\nb()\n", File.ReadAllText(Export));
        ExportLua.AddTo(Export);
        Assert.Equal(ExportLua.Expected("a()\nb()\n", "\n"), File.ReadAllText(Export));
    }

    [Fact]
    public void Moves_lines_back_when_another_tool_appended_after_ours()
    {
        File.WriteAllText(Export, ExportLua.TopLine + "\r\na()\r\n" + ExportLua.BottomLine + "\r\nnewtool()\r\n");
        Assert.True(ExportLua.AddTo(Export));
        Assert.Equal(ExportLua.Expected("a()\r\nnewtool()\r\n"), File.ReadAllText(Export));
    }

    string MakeSource(string exportHook = "-- hook v2", string guiHook = "-- gui v2")
    {
        var src = Path.Combine(_dir, "src-" + Guid.NewGuid().ToString("N")[..4]);
        Directory.CreateDirectory(Path.Combine(src, "DCSNavLink"));
        Directory.CreateDirectory(Path.Combine(src, "Hooks"));
        File.WriteAllText(Path.Combine(src, "DCSNavLink", "DCSNavLink.lua"), exportHook);
        File.WriteAllText(Path.Combine(src, "Hooks", HookDeployer.GuiHookFile), guiHook);
        return src;
    }

    [Fact]
    public void Update_check_finds_and_repairs_every_kind_of_drift()
    {
        HookDeployer.Install(MakeSource("-- hook v1", "-- gui v1"), new[] { _dir }); // previous version installed
        var v2 = MakeSource();

        var check = HookDeployer.Check(v2, _dir);
        Assert.True(check.HasTrace);
        Assert.Equal(new[] { "export script file outdated: DCSNavLink.lua", "GUI hook outdated" }, check.Issues);

        // something else breaks things after install: another installer rewrites Export.lua, GUI hook deleted
        File.WriteAllText(Export, "dofile(lfs.writedir()..'Scripts/TacviewGameExport.lua')\r\n");
        File.Delete(Path.Combine(_dir, "Scripts", "Hooks", HookDeployer.GuiHookFile));
        check = HookDeployer.Check(v2, _dir);
        Assert.Contains(check.Issues, i => i.StartsWith("Export.lua has no DCSNavLink lines"));
        Assert.Contains("GUI hook missing (kneeboard / flight detection)", check.Issues);
        Assert.True(check.HasTrace); // the export hook folder is still there -> it was installed

        var report = HookDeployer.RepairInstalled(v2, new[] { _dir }, out int fixedCount);
        Assert.Equal(1, fixedCount);
        Assert.Contains(": fixed: ", report.Single());
        Assert.True(HookDeployer.Check(v2, _dir).Ok);
        Assert.Equal(ExportLua.Expected("dofile(lfs.writedir()..'Scripts/TacviewGameExport.lua')\r\n"), File.ReadAllText(Export));
        Assert.Equal("-- gui v2", File.ReadAllText(Path.Combine(_dir, "Scripts", "Hooks", HookDeployer.GuiHookFile)));

        // nothing to do the next time
        HookDeployer.RepairInstalled(v2, new[] { _dir }, out fixedCount);
        Assert.Equal(0, fixedCount);
    }

    [Fact]
    public void Start_up_check_leaves_profiles_without_dcsnavlink_alone()
    {
        File.WriteAllText(Export, "dofile('tacview')\r\n");
        var report = HookDeployer.RepairInstalled(MakeSource(), new[] { _dir }, out int fixedCount);
        Assert.Equal(0, fixedCount);
        Assert.Contains("not installed", report.Single());
        Assert.Equal("dofile('tacview')\r\n", File.ReadAllText(Export));
        Assert.False(Directory.Exists(Path.Combine(_dir, "Scripts", "DCSNavLink")));
    }

    [Fact]
    public void Creates_missing_export_lua()
    {
        Assert.True(ExportLua.AddTo(Export));
        Assert.Equal(ExportLua.Expected(""), File.ReadAllText(Export));
    }

    [Fact]
    public void Deployer_copies_hook_and_reports_edit()
    {
        // source mirrors Saved Games\DCS\Scripts: DCSNavLink\ (export hook) + Hooks\DCSNavLinkHook.lua (GUI hook)
        var src = Path.Combine(_dir, "src");
        Directory.CreateDirectory(Path.Combine(src, "DCSNavLink"));
        Directory.CreateDirectory(Path.Combine(src, "Hooks"));
        File.WriteAllText(Path.Combine(src, "DCSNavLink", "DCSNavLink.lua"), "-- hook");
        File.WriteAllText(Path.Combine(src, "Hooks", HookDeployer.GuiHookFile), "-- gui hook");
        var otherHook = Path.Combine(_dir, "Scripts", "Hooks", "SRS-hook.lua"); // someone else's hook must survive
        Directory.CreateDirectory(Path.GetDirectoryName(otherHook)!);
        File.WriteAllText(otherHook, "-- srs");
        File.WriteAllText(Export, Existing + "\r\n");

        var report = HookDeployer.Install(src, new[] { _dir });
        Assert.Contains(": fixed: ", report.Single());
        Assert.Contains("up to date", HookDeployer.Install(src, new[] { _dir }).Single()); // second run: nothing to do
        Assert.True(HookDeployer.IsInstalled(_dir));
        Assert.True(File.Exists(Path.Combine(_dir, "Scripts", "Hooks", HookDeployer.GuiHookFile)));

        HookDeployer.Uninstall(new[] { _dir });
        Assert.Equal(Existing + "\r\n", File.ReadAllText(Export));
        Assert.False(Directory.Exists(Path.Combine(_dir, "Scripts", "DCSNavLink")));
        Assert.False(File.Exists(Path.Combine(_dir, "Scripts", "Hooks", HookDeployer.GuiHookFile)));
        Assert.Equal("-- srs", File.ReadAllText(otherHook));
    }
}
