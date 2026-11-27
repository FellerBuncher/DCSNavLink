using System.Globalization;
using System.Text;

namespace DCSNavLink.Core.Mission;

/// <summary>A parsed Lua table. Keys are string or double; values are string, double, bool, LuaTable or null.</summary>
public sealed class LuaTable
{
    public Dictionary<object, object?> Map { get; } = new();

    public object? this[string key] => Map.GetValueOrDefault(key);
    public object? this[int index] => Map.GetValueOrDefault((double)index);

    public LuaTable? Table(string key) => this[key] as LuaTable;
    public string? Str(string key) => this[key] as string;
    public double? Num(string key) => this[key] as double?;
    public bool? Bool(string key) => this[key] as bool?;

    /// <summary>Values with integer keys 1..n in order (Lua array part).</summary>
    public IEnumerable<object?> Array()
    {
        for (int i = 1; Map.TryGetValue((double)i, out var v); i++) yield return v;
    }

    public IEnumerable<LuaTable> Tables() => Array().OfType<LuaTable>();
}

/// <summary>
/// Parser for the Lua table literals DCS writes (mission, dictionary, mapResource, options...):
///   name = { ["key"] = "value", [1] = 2.5, key = true, nested = { ... }, }, -- comments
/// Supports strings with escapes (incl. \ddd and backslash-newline), long strings [[...]], numbers, true/false/nil.
/// </summary>
public static class LuaParser
{
    /// <summary>Parses "name = { ... }" assignments; returns name -> value.</summary>
    public static Dictionary<string, object?> ParseAssignments(string src)
    {
        var p = new P(src);
        var result = new Dictionary<string, object?>();
        p.Skip();
        while (!p.End)
        {
            string name = p.Ident();
            p.Skip();
            p.Expect('=');
            result[name] = p.Value();
            p.Skip();
            if (!p.End && p.Peek == ';') { p.Pos++; p.Skip(); }
        }
        return result;
    }

    public static LuaTable ParseTable(string src, string name) =>
        ParseAssignments(src).GetValueOrDefault(name) as LuaTable ?? throw new FormatException($"'{name}' table not found");

    sealed class P(string s)
    {
        public int Pos;
        public bool End => Pos >= s.Length;
        public char Peek => s[Pos];

        public void Skip()
        {
            while (Pos < s.Length)
            {
                char c = s[Pos];
                if (char.IsWhiteSpace(c)) { Pos++; continue; }
                if (c == '-' && Pos + 1 < s.Length && s[Pos + 1] == '-')
                {
                    Pos += 2;
                    if (Pos + 1 < s.Length && s[Pos] == '[' && (s[Pos + 1] == '[' || s[Pos + 1] == '='))
                    {
                        int lvl = LongOpen();
                        if (lvl >= 0) { LongBody(lvl); continue; }
                    }
                    while (Pos < s.Length && s[Pos] != '\n') Pos++;
                    continue;
                }
                break;
            }
        }

        public void Expect(char c)
        {
            Skip();
            if (End || s[Pos] != c) throw Err($"expected '{c}'");
            Pos++;
        }

        FormatException Err(string m) => new($"Lua parse error at {Pos}: {m}");

        public string Ident()
        {
            Skip();
            int st = Pos;
            while (Pos < s.Length && (char.IsLetterOrDigit(s[Pos]) || s[Pos] == '_')) Pos++;
            if (st == Pos) throw Err("identifier expected");
            return s[st..Pos];
        }

        public object? Value()
        {
            Skip();
            if (End) throw Err("value expected");
            char c = s[Pos];
            if (c == '{') return Table();
            if (c == '"' || c == '\'') return Str();
            if (c == '[') { int lvl = LongOpen(); if (lvl >= 0) return LongBody(lvl); throw Err("unexpected '['"); }
            if (c == '-' || c == '.' || char.IsDigit(c)) return Num();
            string id = Ident();
            return id switch
            {
                "true" => true,
                "false" => false,
                "nil" => null,
                _ => throw Err($"unexpected '{id}'"),
            };
        }

        LuaTable Table()
        {
            var t = new LuaTable();
            Pos++; // {
            int auto = 1;
            while (true)
            {
                Skip();
                if (End) throw Err("unterminated table");
                if (s[Pos] == '}') { Pos++; return t; }
                object key;
                if (s[Pos] == '[' && LongAhead() < 0)
                {
                    Pos++;
                    key = Value() ?? throw Err("nil key");
                    Expect(']');
                    Expect('=');
                    t.Map[key] = Value();
                }
                else if (char.IsLetter(s[Pos]) || s[Pos] == '_')
                {
                    int save = Pos;
                    string id = Ident();
                    Skip();
                    if (!End && s[Pos] == '=' && (Pos + 1 >= s.Length || s[Pos + 1] != '='))
                    {
                        Pos++;
                        t.Map[id] = Value();
                    }
                    else
                    {
                        Pos = save;
                        t.Map[(double)auto++] = Value();
                    }
                }
                else t.Map[(double)auto++] = Value();
                Skip();
                if (!End && (s[Pos] == ',' || s[Pos] == ';')) Pos++;
            }
        }

        int LongAhead()
        {
            int save = Pos;
            int lvl = LongOpen();
            Pos = save;
            return lvl;
        }

        /// <summary>At '[': returns level of a long bracket "[==[" and moves past it, or -1 (position unchanged).</summary>
        int LongOpen()
        {
            int st = Pos;
            if (s[Pos] != '[') return -1;
            int p = Pos + 1, lvl = 0;
            while (p < s.Length && s[p] == '=') { lvl++; p++; }
            if (p < s.Length && s[p] == '[') { Pos = p + 1; return lvl; }
            Pos = st;
            return -1;
        }

        string LongBody(int lvl)
        {
            string close = "]" + new string('=', lvl) + "]";
            int e = s.IndexOf(close, Pos, StringComparison.Ordinal);
            if (e < 0) throw Err("unterminated long string");
            int start = Pos;
            if (start < s.Length && s[start] == '\r') start++;
            if (start < s.Length && s[start] == '\n') start++;
            string r = s[start..e];
            Pos = e + close.Length;
            return r;
        }

        string Str()
        {
            char q = s[Pos++];
            var sb = new StringBuilder();
            var bytes = new List<byte>(); // consecutive \ddd escapes are UTF-8 bytes of one character
            void Flush()
            {
                if (bytes.Count == 0) return;
                sb.Append(Encoding.UTF8.GetString(bytes.ToArray()));
                bytes.Clear();
            }
            while (true)
            {
                if (End) throw Err("unterminated string");
                char c = s[Pos++];
                bool byteEscape = c == '\\' && !End && char.IsDigit(s[Pos]);
                if (!byteEscape) Flush();
                if (c == q) return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (End) throw Err("bad escape");
                char e = s[Pos++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'a': sb.Append('\a'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'v': sb.Append('\v'); break;
                    case '\r': if (!End && s[Pos] == '\n') Pos++; sb.Append('\n'); break;
                    case '\n': sb.Append('\n'); break;
                    default:
                        if (char.IsDigit(e))
                        {
                            int v = e - '0', n = 1;
                            while (n < 3 && !End && char.IsDigit(s[Pos])) { v = v * 10 + (s[Pos++] - '0'); n++; }
                            bytes.Add((byte)v);
                        }
                        else sb.Append(e); // \" \' \\ and anything else literal
                        break;
                }
            }
        }

        double Num()
        {
            int st = Pos;
            if (s[Pos] == '-') Pos++;
            if (Pos + 1 < s.Length && s[Pos] == '0' && (s[Pos + 1] == 'x' || s[Pos + 1] == 'X'))
            {
                Pos += 2;
                int hs = Pos;
                while (Pos < s.Length && Uri.IsHexDigit(s[Pos])) Pos++;
                long hv = long.Parse(s[hs..Pos], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                return s[st] == '-' ? -hv : hv;
            }
            while (Pos < s.Length && (char.IsDigit(s[Pos]) || s[Pos] is '.' or 'e' or 'E' ||
                                      ((s[Pos] is '+' or '-') && (s[Pos - 1] is 'e' or 'E')))) Pos++;
            string t = s[st..Pos];
            if (t is "-nan" or "nan") return double.NaN;
            if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) throw Err($"bad number '{t}'");
            return d;
        }
    }
}
