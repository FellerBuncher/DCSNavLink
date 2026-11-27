using System.Globalization;
using System.Text;
using DCSNavLink.Core.Geo;

namespace DCSNavLink.Core.Modules.Aircraft;

/// <summary>
/// F-14B(U) Tomcat: waypoints through the RIO's CDNU (device 81, display list_indication(28)).
/// The CDNU must be READ between key presses (row-to-key mapping, list length, compact/expand view, WP EDIT sub-page,
/// empty-flight-plan DCS bug), so entry runs as the "F14BU" routine inside DCSNavLink.lua; this class validates the
/// plan and builds its data: per point "number,NAME,8-digit-MGRS,feet".
/// Spec, sources and licences: docs/F14BU-ENTRY-SPEC.md (logic after DCS-DTC, described not copied; codes per
/// DCS-BIOS F-14.lua; formats per the Heatblur F-14 manual). Confidence: medium (not tested in DCS).
/// </summary>
public sealed class F14BU : AircraftModuleBase, IScriptedModule
{
    public override string Id => "f14bu";
    public override string DisplayName => "F-14B(U) Tomcat (CDNU)";
    public override IReadOnlyList<string> DcsTypes { get; } = new[] { "F-14BU" };
    public override ModuleCapabilities Capabilities { get; } = new()
    {
        MaxPoints = 49, SupportsStartIndex = true, MinIndex = 51, MaxIndex = 99, DefaultStartIndex = 51,
        PointNameMaxLength = 5, CoordinateFormat = "MGRS 8",
        PointBounds = new GeoBounds(-80, 84, -180, 180, "MGRS covers 80°S to 84°N"),
        Preconditions = new[]
        {
            "CDNU powered and EGI aligned; do not touch the CDNU while the entry runs",
            "Waypoint numbers 51-99 (01-50 are the mission / MDL flight plan); an existing number is overwritten",
            "Best with a flight plan loaded at slot-in; with an empty plan the first point goes in via DIR (DCS bug workaround)",
            "Single player: either seat. Multiplayer with a human RIO: let the RIO start the entry",
        },
    };

    public string Routine => "F14BU";

    /// <summary>Not a key list: entry runs as a routine in DCSNavLink.lua (see <see cref="BuildPayload"/>).</summary>
    public override List<KeyCmd> Build(EntryRequest request, string? seat) => new();

    protected override void BuildPlan(Seq s, FlightPlan plan, int startIndex, string? seat) { }

    public string BuildPayload(EntryRequest request, string? seat)
    {
        var sb = new StringBuilder();
        var used = new HashSet<int>();
        foreach (var plan in request.Plans)
        {
            if (plan.Points.Count == 0) continue;
            int start = plan.StartIndex ?? Capabilities.DefaultStartIndex;
            if (start < Capabilities.MinIndex || start + plan.Points.Count - 1 > Capabilities.MaxIndex)
                throw new InvalidOperationException($"{DisplayName}: plan '{plan.Name}' must use waypoint numbers {Capabilities.MinIndex}-{Capabilities.MaxIndex}");
            for (int i = 0; i < plan.Points.Count; i++)
            {
                var p = plan.Points[i];
                int num = start + i;
                if (!used.Add(num)) throw new InvalidOperationException($"{DisplayName}: waypoint number {num} is used twice");
                if (p.Lat < -80 || p.Lat >= 84) throw new InvalidOperationException($"{DisplayName}: '{p.Name}' is outside MGRS coverage");
                string mgrs = Mgrs.FromLatLon(p.Lat, p.Lon).Format(4, spaces: false); // 8-digit, e.g. 38TLM12345678
                string name = new string((p.Name ?? "").ToUpperInvariant().Where(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9').Take(5).ToArray());
                int ft = Math.Max(0, CoordFormat.FeetInt(p.ElevM)); // '-' would DELETE the field on the CDNU
                if (sb.Length > 0) sb.Append(';');
                sb.Append(CultureInfo.InvariantCulture, $"{num},{name},{mgrs},{ft}");
            }
        }
        if (sb.Length == 0) throw new InvalidOperationException("nothing to enter");
        return sb.ToString();
    }

    /// <summary>~150 ms per typed character plus ~40 navigation presses per point, plus set-up.</summary>
    public int EstimateMs(string payload)
    {
        var pts = payload.Split(';');
        return 2500 + pts.Sum(p => p.Length * 200 + 9000);
    }
}
