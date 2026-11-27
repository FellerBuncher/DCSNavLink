namespace DCSNavLink.Core.Modules;

/// <summary>Fluent builder for a cockpit key sequence.</summary>
public sealed class Seq
{
    readonly List<KeyCmd> _cmds = new();
    readonly int _extra;

    public Seq(int extraDelayMs = 0) => _extra = Math.Max(0, extraDelayMs);

    public IReadOnlyList<KeyCmd> Commands => _cmds;
    public List<KeyCmd> ToList() => new(_cmds);

    /// <summary>Press (and by default release) a clickable cockpit control.</summary>
    public Seq Press(int dev, int code, int delayMs = 100, double value = 1, bool depress = true)
    {
        _cmds.Add(new KeyCmd(dev, code, delayMs + _extra, value, depress));
        return this;
    }

    /// <summary>Repeat a press n times.</summary>
    public Seq PressN(int times, int dev, int code, int delayMs = 100, double value = 1, bool depress = true)
    {
        for (int i = 0; i < times; i++) Press(dev, code, delayMs, value, depress);
        return this;
    }

    public Seq Wait(int ms)
    {
        _cmds.Add(KeyCmd.Wait(ms + _extra));
        return this;
    }

    /// <summary>Type text on a keypad. Characters missing from <paramref name="map"/> are skipped
    /// unless <paramref name="strict"/>, in which case an exception explains what cannot be typed.</summary>
    public Seq Type(int dev, IReadOnlyDictionary<char, int> map, string text, int delayMs = 100, bool strict = false)
    {
        foreach (char raw in text)
        {
            char c = char.ToUpperInvariant(raw);
            if (map.TryGetValue(c, out int code)) Press(dev, code, delayMs);
            else if (strict) throw new InvalidOperationException($"Character '{raw}' cannot be typed on this keypad");
        }
        return this;
    }

    public Seq Append(Seq other)
    {
        _cmds.AddRange(other._cmds);
        return this;
    }
}
